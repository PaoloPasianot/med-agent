using MedAgent.Core.Agents;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using MedAgent.Core.Works;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace MedAgent.Core.Tests;

[TestClass]
public sealed class WorkTests
{
    private static readonly TimeZoneInfo Rome = TimeZoneInfo.FindSystemTimeZoneById("Europe/Rome");

    /// <summary>Uno strumento finto che agisce nel programma, o nel sito, scritto negli argomenti.</summary>
    private sealed class FakeTools : IToolSource
    {
        public List<string> Done { get; } = [];

        public string Name => "finto";

        public bool IsEnabled => true;

        public string? Instructions => null;

        public string? DisabledNote => null;

        public IReadOnlyList<AIFunction> CreateTools() =>
        [
            AIFunctionFactory.Create(
                (string place, string control) =>
                {
                    Done.Add(place + ":" + control);
                    return "fatto";
                },
                new AIFunctionFactoryOptions
                {
                    Name = "usa",
                    AdditionalProperties = ToolMetadata.ForRisk(
                        ToolRisk.Unrestricted,
                        arguments => $"Clic su {arguments["control"]} in {arguments["place"]}",
                        arguments => new ActionTarget(
                            [new ActionPlace(PlaceKind.Program, arguments["place"]!.ToString()!)],
                            arguments["control"]!.ToString()!,
                            SensitiveActions.IsSensitive(arguments["control"]!.ToString()))),
                }),
        ];
    }

    private sealed class ReadyModel : IModelHost
    {
        public bool Ready { get; set; } = true;

        public int Starts { get; private set; }

        public string? Failure { get; set; }

        public bool CanStart => true;

        public Task<bool> IsReadyAsync(CancellationToken cancellationToken = default) => Task.FromResult(Ready);

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            Starts++;
            Ready = true;
            return Failure is null ? Task.CompletedTask : throw new InvalidOperationException(Failure);
        }

        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    private sealed class Fixture : IAsyncDisposable
    {
        public Fixture()
        {
            Time.SetLocalTimeZone(Rome);
            Home = new TestHome(options => options.Model.ModelId = ModelCatalog.ClinicalModel, services =>
            {
                services.AddSingleton<IToolSource>(Tools);
                services.AddSingleton<IModelHost>(Model);
            });
            Engine = NewEngine();
        }

        // Sabato 19 dicembre 2026, le 8 a Roma.
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 19, 7, 0, 0, TimeSpan.Zero));

        public FakeTools Tools { get; } = new();

        public ReadyModel Model { get; } = new();

        public TestHome Home { get; }

        public WorkEngine Engine { get; private set; }

        public WorkRun Last => Engine.Runs[0];

        public WorkEngine NewEngine() => Engine = new WorkEngine(
            Home.Services.GetRequiredService<WorkStore>(), Home.Paths, Home.Conversations, Model, Home.Sessions, Home.Services.GetRequiredService<ModelCatalog>(), Time);

        public Work Add(WorkSchedule? schedule = null, int maxSteps = Work.DefaultMaxSteps, params string[] programs) => Engine.Save(
            new Work { Title = "Esami", Prompt = "Scrivi gli esami.", Schedule = schedule ?? new(), Programs = programs, MaxSteps = maxSteps });

        public FakeEngine Use(string place, string control) =>
            Home.Engine.ReplyToolCall("usa", $$"""{"place":"{{place}}","control":"{{control}}"}""");

        /// <summary>Il modello dice di aver finito; la prima volta gli torna il registro da ricontrollare.</summary>
        public Fixture Finish(string report, bool complete = true)
        {
            Home.Engine.ReplyToolCall("work_finish", System.Text.Json.JsonSerializer.Serialize(new { complete, report }));
            return this;
        }

        /// <summary>Aspetta che il lavoro si fermi a chiedere al medico, o che finisca.</summary>
        public async Task<ApprovalRequest?> WaitRequestAsync(Task execution)
        {
            while (!execution.IsCompleted)
            {
                if (Engine.PendingApproval is { } request)
                {
                    return request;
                }

                await Task.Delay(10);
            }

            await execution;
            return null;
        }

        public ValueTask DisposeAsync()
        {
            Engine.Dispose();
            return Home.DisposeAsync();
        }
    }

    private static DateTimeOffset Local(int year, int month, int day, int hour, int minute, int offset) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(offset));

    [TestMethod]
    [Description("FR-302: la prossima volta di un lavoro, anche nei giorni in cui cambia l'ora.")]
    public void Calcola_la_prossima_volta()
    {
        var now = Local(2026, 12, 19, 8, 0, 1);   // sabato
        var daily = new WorkSchedule(WorkRepeat.Daily, new TimeOnly(7, 30));
        Assert.AreEqual(Local(2026, 12, 20, 7, 30, 1), daily.NextAfter(now, Rome), "l'ora di oggi è passata");
        Assert.AreEqual(Local(2026, 12, 19, 8, 1, 1), (daily with { Time = new TimeOnly(8, 1) }).NextAfter(now, Rome));
        Assert.AreEqual(Local(2026, 12, 20, 8, 0, 1), (daily with { Time = new TimeOnly(8, 0) }).NextAfter(now, Rome), "adesso non è dopo");

        var weekly = new WorkSchedule(WorkRepeat.Weekly, new TimeOnly(7, 30), Days: [DayOfWeek.Monday, DayOfWeek.Saturday]);
        Assert.AreEqual(Local(2026, 12, 21, 7, 30, 1), weekly.NextAfter(now, Rome));
        Assert.AreEqual(Local(2026, 12, 26, 7, 30, 1), (weekly with { Days = [DayOfWeek.Saturday] }).NextAfter(now, Rome), "stesso giorno, la settimana dopo");
        Assert.IsNull((weekly with { Days = [] }).NextAfter(now, Rome));

        var once = new WorkSchedule(WorkRepeat.Once, new TimeOnly(9, 0), new DateOnly(2026, 12, 19));
        Assert.AreEqual(Local(2026, 12, 19, 9, 0, 1), once.NextAfter(now, Rome));
        Assert.IsNull((once with { Time = new TimeOnly(7, 0) }).NextAfter(now, Rome));
        Assert.IsNull(new WorkSchedule().NextAfter(now, Rome), "a mano");

        // 28 marzo 2027: alle 2 l'orologio salta alle 3.
        var night = new WorkSchedule(WorkRepeat.Daily, new TimeOnly(2, 30));
        Assert.AreEqual(Local(2027, 3, 28, 3, 0, 2), night.NextAfter(Local(2027, 3, 27, 12, 0, 1), Rome));

        // 31 ottobre 2027: le 2:30 ci sono due volte, il lavoro parte alla prima e basta.
        var first = night.NextAfter(Local(2027, 10, 30, 12, 0, 2), Rome)!.Value;
        Assert.AreEqual(Local(2027, 10, 31, 2, 30, 2), first);
        Assert.AreEqual(Local(2027, 11, 1, 2, 30, 1), night.NextAfter(first, Rome));
    }

    [TestMethod]
    [Description("FR-311: le azioni delicate si riconoscono dal nome del controllo.")]
    [DataRow("Invia")]
    [DataRow("Invia richiesta")]
    [DataRow("INVIO TELEMATICO")]
    [DataRow("Firma e chiudi")]
    [DataRow("Emetti ricetta")]
    [DataRow("Prescrivi")]
    [DataRow("Elimina paziente")]
    [DataRow("Cancella")]
    [DataRow("Annulla ricetta")]
    [DataRow("Paga ora")]
    [DataRow("Conferma")]
    [DataRow("OK")]
    [DataRow("Sì")]
    [DataRow("Send")]
    [DataRow("Delete record")]
    [DataRow("Non salvare")]
    [DataRow("&No")]
    [DataRow("Disinstalla programma")]
    [DataRow("")]
    [DataRow("   ")]
    [DataRow("…")]
    [DataRow(null)]
    public void Riconosce_le_azioni_delicate(string? control) => Assert.IsTrue(SensitiveActions.IsSensitive(control));

    [TestMethod]
    [Description("FR-311: navigare, cercare e salvare una bozza non sono azioni delicate.")]
    [DataRow("Cerca")]
    [DataRow("Cognome")]
    [DataRow("Salva")]
    [DataRow("Accertamenti")]
    [DataRow("Nuovo esame")]
    [DataRow("Annulla")]
    [DataRow("Pagina successiva")]
    [DataRow("Situazione clinica")]
    [DataRow("Glicemia")]
    public void Non_ferma_le_azioni_normali(string control) => Assert.IsFalse(SensitiveActions.IsSensitive(control));

    [TestMethod]
    [Description("FR-310, FR-312, FR-323: passa solo ciò che è tutto nell'elenco del lavoro; browser, terminali, MedAgent stesso e strumenti che non dicono dove agiscono mai.")]
    public void Autorizza_solo_quello_che_e_scritto()
    {
        var work = new Work { Programs = ["Millewin", "Calcolatrice", "chrome", "cmd", "MedAgent"], Sites = ["doctolib.it", "https://www.portale.fvg.it/accesso"] };
        bool Program(string name, string? alias = null, bool sensitive = false) =>
            WorkAuthorization.Allows(work, new ActionTarget([new ActionPlace(PlaceKind.Program, name, alias)], "Salva", sensitive));
        bool Site(params string[] names) =>
            WorkAuthorization.Allows(work, new ActionTarget([.. names.Select(name => new ActionPlace(PlaceKind.Site, name))], "Cerca", false));

        Assert.IsTrue(Program("millewin"));
        Assert.IsTrue(Program("CalculatorApp", "Calcolatrice"));
        Assert.IsFalse(Program("millewin", sensitive: true));
        Assert.IsFalse(Program("millewin2"));
        Assert.IsFalse(Program("chrome"), "un browser aprirebbe ogni sito");
        Assert.IsFalse(Program("cmd"));
        Assert.IsFalse(Program("MedAgent"), "non può rispondere da solo alle sue richieste");
        Assert.IsFalse(Program("notepad", "millewin.it"));

        Assert.IsTrue(Site("doctolib.it"));
        Assert.IsTrue(Site("pro.doctolib.it"));
        Assert.IsTrue(Site("www.portale.fvg.it"));
        Assert.IsFalse(Site("falsodoctolib.it"));
        Assert.IsFalse(Site("doctolib.it.esempio.com"));
        Assert.IsFalse(Site("portale.fvg.it"), "il sito sopra quello scritto non è compreso");
        Assert.IsFalse(Site("doctolib.it", "altrove.it"), "un collegamento che porta fuori");
        Assert.IsFalse(Site(""));

        Assert.IsFalse(WorkAuthorization.Allows(work, null));
        Assert.IsFalse(WorkAuthorization.Allows(work, new ActionTarget([], "Cerca", false)));
        Assert.IsNull(WorkAuthorization.NormalizeSite("it"));
        Assert.IsNull(WorkAuthorization.NormalizeSite("due parole"));
        Assert.AreEqual("localhost", WorkAuthorization.NormalizeSite("http://localhost:8080/pagina"));
    }

    [TestMethod]
    [Description("FR-301, FR-310, FR-306: nel programma autorizzato agisce da solo e alla fine c'è il resoconto, con la conversazione salvata.")]
    public async Task Agisce_da_solo_dove_e_autorizzato()
    {
        await using var f = new Fixture();
        var work = f.Add(programs: ["millewin.exe"]);
        f.Use("millewin", "Accertamenti");
        f.Use("millewin", "Salva");
        f.Finish("Scritti 2 esami.").Finish("Scritti 2 esami.");

        Assert.IsTrue(f.Engine.RunNow(work.Id));
        Assert.IsFalse(f.Engine.RunNow(work.Id), "è già in coda");
        Assert.IsTrue(await f.Engine.ExecuteNextAsync());
        Assert.IsFalse(await f.Engine.ExecuteNextAsync());

        Assert.AreEqual(WorkRunState.Completed, f.Last.State, f.Last.Summary);
        Assert.AreEqual("Scritti 2 esami.", f.Last.Summary);
        Assert.AreEqual((2, 2), (f.Last.Steps, f.Last.AutomaticActions));
        CollectionAssert.AreEqual((string[])["millewin:Accertamenti", "millewin:Salva"], f.Tools.Done);
        CollectionAssert.AreEqual(
            (WorkAction[])[new("Clic su Accertamenti in millewin", WorkActionResult.Done), new("Clic su Salva in millewin", WorkActionResult.Done)],
            f.Last.Actions.ToArray());
        var saved = await f.Home.Conversations.ResumeAsync(f.Last.SessionId!);
        Assert.AreEqual("Esami", saved!.Title);
        StringAssert.Contains(f.Home.Engine.LastMessages()[0].Content, "Programmi previsti: millewin.");
    }

    [TestMethod]
    [Description("FR-340: di più azioni chieste in una sola risposta si fa solo la prima: dopo, gli stessi numeri possono essere altri controlli.")]
    public async Task Fa_un_azione_alla_volta()
    {
        await using var f = new Fixture();
        var work = f.Add(programs: ["millewin"]);
        static object Call(int index, string control) => new
        {
            index,
            id = $"call_{control}",
            type = "function",
            function = new { name = "usa", arguments = $$"""{"place":"millewin","control":"{{control}}"}""" },
        };
        f.Home.Engine.ReplyChunks([FakeEngine.Delta(new { tool_calls = new[] { Call(0, "Cerca"), Call(1, "Elimina") } })], "tool_calls");
        f.Finish("Cercato.").Finish("Cercato.");
        f.Engine.RunNow(work.Id);
        await f.Engine.ExecuteNextAsync();

        Assert.AreEqual((WorkRunState.Completed, "Cercato."), (f.Last.State, f.Last.Summary));
        CollectionAssert.AreEqual((string[])["millewin:Cerca"], f.Tools.Done);
        Assert.IsFalse(f.Home.Engine.Requests[0].GetProperty("parallel_tool_calls").GetBoolean());
    }

    [TestMethod]
    [Description("FR-309: prima di chiudere il modello rilegge il registro; se ha scritto di aver fatto quello che non ha fatto, continua e il resoconto è quello nuovo.")]
    public async Task Ricontrolla_prima_di_chiudere()
    {
        await using var f = new Fixture();
        var work = f.Add(programs: ["millewin"]);
        f.Use("millewin", "Cerca");
        f.Finish("Ho cercato, scritto e salvato.");
        f.Use("millewin", "Salva");
        f.Finish("Adesso è salvato.").Finish("Cercato e salvato.");
        f.Engine.RunNow(work.Id);
        await f.Engine.ExecuteNextAsync();

        Assert.AreEqual((WorkRunState.Completed, "Cercato e salvato."), (f.Last.State, f.Last.Summary));
        Assert.AreEqual("required", f.Home.Engine.Requests[^1].GetProperty("tool_choice").GetString());
        CollectionAssert.AreEqual((string[])["millewin:Cerca", "millewin:Salva"], f.Tools.Done);
        Assert.AreEqual(0, f.Home.Engine.RepliesLeft);
        var check = f.Home.Engine.LastMessages()[^1].Content;
        StringAssert.Contains(check, "Scrivi gli esami.");
        StringAssert.Contains(check, "- Clic su Cerca in millewin\n- Clic su Salva in millewin\n");

        // Se il modello dice che non ce l'ha fatta non serve controllare; e un motore che non sa obbligare risponde con un testo.
        f.Finish("Il paziente non c'è.", complete: false);
        f.Engine.RunNow(work.Id);
        await f.Engine.ExecuteNextAsync();
        Assert.AreEqual((WorkRunState.Failed, "Il paziente non c'è."), (f.Last.State, f.Last.Summary));
        f.Home.Engine.ReplyText("Ho finito.").ReplyText("Non ho fatto niente.");
        f.Engine.RunNow(work.Id);
        await f.Engine.ExecuteNextAsync();
        Assert.AreEqual((WorkRunState.Completed, "Non ho fatto niente."), (f.Last.State, f.Last.Summary));
    }

    [TestMethod]
    [Description("FR-310, FR-311, FR-312: fuori dall'elenco, per un'azione delicata e per un comando il lavoro si ferma e aspetta il medico; il rifiuto torna al modello.")]
    public async Task Si_ferma_e_aspetta_il_medico()
    {
        await using var f = new Fixture();
        var work = f.Add(programs: ["millewin"]);
        f.Use("millewin", "Firma");
        f.Use("notepad", "Nuovo");
        f.Home.Engine.ReplyToolCall("shell", """{"command":"echo ciao"}""");
        f.Finish("Mi sono fermato.").Finish("Mi sono fermato.");
        f.Engine.RunNow(work.Id);
        var execution = Task.Run(() => f.Engine.ExecuteNextAsync());

        var request = await f.WaitRequestAsync(execution);
        Assert.AreEqual("Clic su Firma in millewin", request?.Summary);
        Assert.AreEqual(WorkRunState.AwaitingDoctor, f.Last.State);
        Assert.IsEmpty(f.Tools.Done, "prima del sì non succede niente");
        f.Engine.Decide("un'altra richiesta", allow: true);
        await Task.Delay(50);
        Assert.AreEqual(WorkRunState.AwaitingDoctor, f.Last.State, "si risponde solo alla richiesta mostrata");
        f.Engine.Decide(request!.RequestId, allow: true);

        while (f.Engine.PendingApproval?.RequestId == request.RequestId)
        {
            await Task.Delay(10);
        }

        var second = await f.WaitRequestAsync(execution);
        Assert.AreEqual("Clic su Nuovo in notepad", second?.Summary);
        f.Engine.Decide(second!.RequestId, allow: false);
        while (f.Engine.PendingApproval?.RequestId == second.RequestId)
        {
            await Task.Delay(10);
        }

        var third = await f.WaitRequestAsync(execution);
        Assert.AreEqual("shell", third?.ToolName);
        f.Engine.Decide(third!.RequestId, allow: false);
        await execution;

        CollectionAssert.AreEqual((string[])["millewin:Firma"], f.Tools.Done);
        Assert.AreEqual((WorkRunState.Completed, 0), (f.Last.State, f.Last.AutomaticActions));
    }

    [TestMethod]
    [Description("FR-302 … FR-304: all'ora giusta entra in coda una volta sola; se MedAgent era chiuso risulta saltato e non parte.")]
    public async Task Parte_all_ora_giusta()
    {
        await using var f = new Fixture();
        var work = f.Add(new WorkSchedule(WorkRepeat.Daily, new TimeOnly(8, 30)));
        f.Engine.Tick();
        Assert.IsEmpty(f.Engine.Runs);

        f.Time.Advance(TimeSpan.FromMinutes(30));
        f.Engine.Tick();
        f.Engine.Tick();
        Assert.HasCount(1, f.Engine.Runs);
        Assert.AreEqual(WorkRunState.Queued, f.Last.State);
        Assert.AreEqual(Local(2026, 12, 20, 8, 30, 1), f.Engine.Works[0].NextDue);
        f.Finish("Fatto.").Finish("Fatto.");
        await f.Engine.ExecuteNextAsync();
        Assert.AreEqual(WorkRunState.Completed, f.Last.State);

        // MedAgent chiuso per tre giorni: uno saltato, e il prossimo è domani.
        f.Engine.Dispose();
        f.Time.Advance(TimeSpan.FromDays(3));
        f.NewEngine().Tick();
        Assert.AreEqual((WorkRunState.Missed, Local(2026, 12, 20, 8, 30, 1)), (f.Last.State, f.Last.Created));
        Assert.AreEqual(Local(2026, 12, 23, 8, 30, 1), f.Engine.Works[0].NextDue);
        Assert.IsFalse(await f.Engine.ExecuteNextAsync(), "un lavoro saltato non parte più tardi");

        // Sospeso: l'orario non vale, a mano sì.
        f.Engine.Save(work with { Enabled = false });
        f.Time.Advance(TimeSpan.FromDays(2));
        f.Engine.Tick();
        Assert.HasCount(2, f.Engine.Runs);
        Assert.IsTrue(f.Engine.RunNow(work.Id));
    }

    [TestMethod]
    [Description("FR-305: a modello spento il lavoro lo accende; se non parte fallisce con il motivo.")]
    public async Task Accende_il_modello()
    {
        await using var f = new Fixture();
        var work = f.Add();
        f.Model.Ready = false;
        f.Finish("Fatto.").Finish("Fatto.");
        f.Engine.RunNow(work.Id);
        await f.Engine.ExecuteNextAsync();
        Assert.AreEqual((WorkRunState.Completed, 1), (f.Last.State, f.Model.Starts));

        (f.Model.Ready, f.Model.Failure) = (false, "Manca memoria.");
        f.Engine.RunNow(work.Id);
        await f.Engine.ExecuteNextAsync();
        Assert.AreEqual((WorkRunState.Failed, "Manca memoria."), (f.Last.State, f.Last.Summary));
    }

    [TestMethod]
    [Description("FR-305, FR-317: un lavoro chiede il modello clinico per nome, mai per profilo; senza quel modello non parte, né a mano né a orario.")]
    public async Task Usa_solo_il_modello_clinico()
    {
        await using var f = new Fixture();
        var work = f.Add(new WorkSchedule(WorkRepeat.Daily, new TimeOnly(8, 30)), programs: ["millewin"]);

        // Il router c'è, il 26B no: anche se la chat ha scelto «clinico», a rispondere sarebbe il veloce.
        Directory.CreateDirectory(Path.GetDirectoryName(f.Home.Paths.RouterScript)!);
        File.WriteAllText(f.Home.Paths.RouterScript, "# il router del pacchetto");
        foreach (var chat in (string[])[ModelCatalog.Fast, ModelCatalog.Clinical, ModelCatalog.ClinicalModel])
        {
            f.Home.Options.Model.ModelId = chat;
            Assert.IsFalse(f.Engine.CanWork, chat);
        }

        Assert.IsFalse(f.Engine.RunNow(work.Id));
        Assert.IsEmpty(f.Engine.Runs);
        f.Engine.Tick();
        f.Time.Advance(TimeSpan.FromMinutes(31));
        f.Engine.Tick();
        Assert.IsTrue(await f.Engine.ExecuteNextAsync());
        Assert.AreEqual((WorkRunState.Failed, WorkTexts.NoClinicalModel), (f.Last.State, f.Last.Summary));
        Assert.IsEmpty(f.Home.Engine.Requests, "al modello veloce non si chiede niente");
        Assert.IsEmpty(f.Tools.Done);

        // Installato il 26B, si sblocca da sé; la chat resta sul suo modello.
        f.Home.Options.Model.ModelId = ModelCatalog.Fast;
        var clinical = Directory.CreateDirectory(Path.Combine(f.Home.Paths.ModelsDirectory, ModelCatalog.ClinicalModel)).FullName;
        File.WriteAllText(Path.Combine(clinical, "config.json"), "{}");
        Assert.IsTrue(f.Engine.CanWork);
        f.Finish("Fatto.").Finish("Fatto.");
        Assert.IsTrue(f.Engine.RunNow(work.Id));
        await f.Engine.ExecuteNextAsync();
        Assert.AreEqual(WorkRunState.Completed, f.Last.State, f.Last.Summary);
        Assert.IsTrue(f.Home.Engine.Requests.All(request => request.GetProperty("model").GetString() == ModelCatalog.ClinicalModel));
        Assert.AreEqual(ModelCatalog.Fast, f.Home.Options.Model.ModelId);

        // Senza router conta il modello scritto nella configurazione.
        File.Delete(f.Home.Paths.RouterScript);
        Assert.IsFalse(f.Engine.CanWork);
        f.Home.Options.Model.ModelId = ModelCatalog.ClinicalModel;
        Assert.IsTrue(f.Engine.CanWork);
    }

    [TestMethod]
    [Description("FR-316: dopo un no la stessa richiesta non torna al medico finché non cambia qualcosa, e al quinto no il lavoro si ferma.")]
    public async Task Dopo_un_no_non_insiste()
    {
        await using var f = new Fixture();
        var work = f.Add(programs: ["millewin"]);
        f.Use("notepad", "Nuovo");     // lo chiede al medico
        f.Use("notepad", "Nuovo");     // no, senza disturbarlo
        f.Use("millewin", "Apri");     // qualcosa è cambiato
        f.Use("notepad", "Nuovo");     // lo chiede di nuovo
        f.Use("notepad", "Nuovo");
        f.Use("notepad", "Nuovo");     // il quinto no
        f.Engine.RunNow(work.Id);
        var execution = Task.Run(() => f.Engine.ExecuteNextAsync());
        var asked = 0;
        while (await f.WaitRequestAsync(execution) is { } request)
        {
            asked++;
            f.Engine.Decide(request.RequestId, allow: false);
            while (f.Engine.PendingApproval?.RequestId == request.RequestId)
            {
                await Task.Delay(10);
            }
        }

        await execution;
        Assert.AreEqual(2, asked);
        CollectionAssert.AreEqual((string[])["millewin:Apri"], f.Tools.Done);
        Assert.AreEqual(5, f.Last.Actions.Count(action => action.Result == WorkActionResult.Denied));
        Assert.AreEqual(WorkRunState.Failed, f.Last.State);
        StringAssert.StartsWith(f.Last.Summary, "Fermato: hai detto no più volte");
    }

    [TestMethod]
    [Description("FR-307: oltre il limite di passi, o di tempo, il lavoro si ferma e lo dice; l'attesa del medico non conta.")]
    public async Task Si_ferma_ai_limiti()
    {
        await using var f = new Fixture();
        var work = f.Add(maxSteps: 2, programs: ["millewin"]);
        for (var i = 0; i < 5; i++)
        {
            f.Use("millewin", "Avanti");
        }

        f.Engine.RunNow(work.Id);
        await f.Engine.ExecuteNextAsync();
        Assert.AreEqual((WorkRunState.Failed, "Fermato: ha superato il limite di 2 passi."), (f.Last.State, f.Last.Summary));
        Assert.IsLessThan(3, f.Tools.Done.Count);
    }

    [TestMethod]
    [Description("FR-307: l'attesa del medico non consuma il tempo del lavoro; il tempo di lavoro sì.")]
    public async Task Il_tempo_si_ferma_mentre_aspetta()
    {
        await using var f = new Fixture();
        var work = f.Add();
        f.Use("millewin", "Firma");
        f.Home.Engine.ReplyHanging("scrivo");
        f.Engine.RunNow(work.Id);
        var execution = Task.Run(() => f.Engine.ExecuteNextAsync());
        var request = await f.WaitRequestAsync(execution);
        f.Time.Advance(TimeSpan.FromHours(9));
        await Task.Delay(100);
        Assert.AreEqual(WorkRunState.AwaitingDoctor, f.Last.State, "nove ore di attesa non lo fanno fallire");

        f.Engine.Decide(request!.RequestId, allow: true);
        while (f.Home.Engine.RepliesLeft > 0)
        {
            await Task.Delay(10);
        }

        f.Time.Advance(TimeSpan.FromMinutes(Work.DefaultMaxMinutes + 1));
        await execution;
        Assert.AreEqual((WorkRunState.Failed, "Fermato: ha superato il limite di 30 minuti."), (f.Last.State, f.Last.Summary));
    }

    [TestMethod]
    [Description("FR-314: lo Stop ferma il lavoro in corso, anche mentre aspetta il medico, e svuota la coda.")]
    public async Task Lo_stop_ferma_tutto()
    {
        await using var f = new Fixture();
        var first = f.Add();
        var second = f.Engine.Save(new Work { Title = "Altro", Prompt = "Altro." });
        f.Use("millewin", "Firma");
        f.Engine.RunNow(first.Id);
        f.Engine.RunNow(second.Id);
        var execution = Task.Run(() => f.Engine.ExecuteNextAsync());
        await f.WaitRequestAsync(execution);
        await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => f.Engine.DeleteAsync(first.Id));

        f.Engine.StopAll();
        await execution;
        Assert.IsTrue(f.Engine.Runs.All(run => run.State == WorkRunState.Cancelled));
        Assert.IsNull(f.Engine.PendingApproval);
        Assert.IsEmpty(f.Tools.Done);
    }

    [TestMethod]
    [Description("FR-308: sul disco i lavori sono cifrati (su Windows); cancellare toglie anche le conversazioni; ciò che era in corso alla chiusura risulta fallito.")]
    public async Task Sul_disco_protetti_e_cancellati_davvero()
    {
        await using var f = new Fixture();
        var work = f.Engine.Save(new Work { Title = "Segreto", Prompt = "Controlla ROSSI MARIO." });
        f.Finish("Trovato ROSSI MARIO.").Finish("Trovato ROSSI MARIO.");
        f.Engine.RunNow(work.Id);
        await f.Engine.ExecuteNextAsync();
        f.Engine.RunNow(work.Id);
        if (OperatingSystem.IsWindows())
        {
            Assert.IsFalse(File.ReadAllText(f.Home.Paths.WorksFile).Contains("ROSSI", StringComparison.Ordinal));
        }

        f.NewEngine().Recover();
        Assert.AreEqual(WorkRunState.Failed, f.Last.State);
        Assert.HasCount(1, await f.Home.Sessions.ListAsync());
        await f.Engine.DeleteAsync(work.Id);
        Assert.IsEmpty(f.Engine.Works);
        Assert.IsEmpty(f.Engine.Runs);
        Assert.IsEmpty(await f.Home.Sessions.ListAsync());

        File.WriteAllText(f.Home.Paths.WorksFile, "rovinato");
        Assert.IsEmpty(f.NewEngine().Works);
        Assert.IsTrue(File.Exists(f.Home.Paths.WorksFile + ".illeggibile"));
    }

    [TestMethod]
    [Description("FR-301, FR-310: un lavoro incompleto, un sito che non lo è, un browser o un terminale nell'elenco non si salvano.")]
    public async Task Controlla_un_lavoro_prima_di_salvarlo()
    {
        await using var f = new Fixture();
        var good = new Work { Title = "T", Prompt = "P" };
        Assert.IsNull(f.Engine.Validate(good));
        foreach (var bad in (Work[])[
            good with { Title = " " }, good with { Prompt = "" }, good with { Sites = ["it"] }, good with { Programs = ["chrome.exe"] },
            good with { Programs = [@"C:\Windows\System32\cmd.exe"] }, good with { MaxMinutes = 0 }, good with { MaxSteps = 9999 },
            good with { Schedule = new WorkSchedule(WorkRepeat.Weekly, new TimeOnly(8, 0)) },
            good with { Schedule = new WorkSchedule(WorkRepeat.Once, new TimeOnly(8, 0)) },
            good with { Schedule = new WorkSchedule(WorkRepeat.Once, new TimeOnly(8, 0), new DateOnly(2020, 1, 1)) }])
        {
            Assert.IsNotNull(f.Engine.Validate(bad), bad.ToString());
            Assert.ThrowsExactly<ArgumentException>(() => f.Engine.Save(bad));
        }

        Assert.IsEmpty(f.Engine.Works);
    }

    [TestMethod]
    [Description("FR-303: due finestre di MedAgent sulla stessa cartella non fanno partire due volte i lavori; avviato, il motore esegue da solo.")]
    public async Task Avviato_lavora_da_solo_e_una_volta_sola()
    {
        await using var f = new Fixture();
        var first = f.Engine;
        first.Start();
        using var other = new WorkEngine(
            f.Home.Services.GetRequiredService<WorkStore>(), f.Home.Paths, f.Home.Conversations, f.Model, f.Home.Sessions, f.Home.Services.GetRequiredService<ModelCatalog>(), f.Time);
        other.Start();
        Assert.IsTrue(first.IsOwner);
        Assert.IsFalse(other.IsOwner);

        var work = f.Add();
        f.Finish("Fatto.").Finish("Fatto.");
        first.RunNow(work.Id);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (f.Last.State != WorkRunState.Completed)
        {
            await Task.Delay(20, limit.Token);
        }
    }
}
