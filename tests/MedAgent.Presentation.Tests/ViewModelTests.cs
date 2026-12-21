using MedAgent.Core;
using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using MedAgent.Core.Recipes;
using MedAgent.Core.Sessions;
using MedAgent.Core.Tests;
using MedAgent.Presentation.Services;
using MedAgent.Presentation.ViewModels;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace MedAgent.Presentation.Tests;

/// <summary>I ViewModel con i servizi veri, il motore finto e le finestre di dialogo finte.</summary>
[TestClass]
public sealed class ViewModelTests
{
    private sealed class FakeDialogs : IDialogService
    {
        public bool Confirm { get; set; } = true;

        public string? PromptAnswer { get; set; }

        public string? FileAnswer { get; set; }

        public List<string> Asked { get; } = [];

        public Task<bool> ConfirmAsync(string title, string message, string confirmText)
        {
            Asked.Add(title);
            return Task.FromResult(Confirm);
        }

        public Task<string?> PromptAsync(string title, string initialText) => Task.FromResult(PromptAnswer);

        public Task<string?> PickFileAsync() => Task.FromResult(FileAnswer);

        public IReadOnlyList<string> FilesAnswer { get; set; } = [];

        public string? SaveAnswer { get; set; }

        public Task<IReadOnlyList<string>> PickFilesAsync() => Task.FromResult(FilesAnswer);

        public Task<string?> PickSaveFileAsync(string suggestedName)
        {
            Asked.Add("salva:" + suggestedName);
            return Task.FromResult(SaveAnswer);
        }
    }

    private sealed class FakeClipboard : IClipboardService
    {
        public string? Text { get; private set; }

        public void SetText(string text) => Text = text;
    }

    private sealed class FakeLauncher : ILauncherService
    {
        public List<string> Opened { get; } = [];

        public void Open(string path) => Opened.Add(path);
    }

    private sealed class FakePrograms : IProgramCatalog
    {
        public IReadOnlyList<string> Names() => ["Blocco note", "Calcolatrice", "Gestionale di prova", "Google Chrome"];
    }

    private sealed class FakeBrowserProfile : IBrowserProfile
    {
        public int Cleared { get; private set; }

        public Task ClearAsync()
        {
            Cleared++;
            return Task.CompletedTask;
        }
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly ServiceProvider _services;

        public Fixture(Action<IServiceCollection>? configure = null)
        {
            Root = Directory.CreateTempSubdirectory("medagent-vm-").FullName;
            Paths = new AppPaths(Path.Combine(Root, "casa"));
            Work = Directory.CreateDirectory(Path.Combine(Root, "lavoro")).FullName;
            Options = new MedAgentOptions();
            Options.Model.Port = Engine.Port;
            Options.Model.MaxRetries = 0;
            var services = new ServiceCollection();
            services.AddMedAgent(Paths, Options);
            services.AddSingleton<IChatClient>(_ => new LocalChatClient(Options.Model) { RetryDelay = TimeSpan.Zero });
            configure?.Invoke(services);
            _services = services.BuildServiceProvider();
            Chat = new ChatViewModel(Get<IConversationFactory>(), Work, Dialogs, Clipboard);
            History = new HistoryViewModel(Get<ISessionStore>(), Dialogs, Get<IConversationFactory>());
            Recipes = new RecipesViewModel(Get<RecipeCatalog>(), Dialogs);
            Settings = new SettingsViewModel(
                Options, Get<SettingsWriter>(), Get<PermissionStore>(), Paths, Get<MedAgent.Core.Extensions.ExtensionManager>(),
                Get<MedAgent.Core.Skills.SkillCatalog>(), Launcher, Browser, Dialogs);
            Records = new RecordsViewModel(Get<MedAgent.Core.Records.RecordService>(), Dialogs, Clipboard, Launcher, Options);
            Works = new WorksViewModel(Get<MedAgent.Core.Works.WorkEngine>(), Dialogs, new FakePrograms(), Options);
            Main = new MainViewModel(Get<IModelHost>(), Chat, History, Recipes, Settings, Records, Works, Get<ModelCatalog>());
        }

        public string Root { get; }

        public string Work { get; }

        public AppPaths Paths { get; }

        public MedAgentOptions Options { get; }

        public FakeEngine Engine { get; } = new();

        public FakeDialogs Dialogs { get; } = new();

        public FakeClipboard Clipboard { get; } = new();

        public ChatViewModel Chat { get; }

        public HistoryViewModel History { get; }

        public RecipesViewModel Recipes { get; }

        public SettingsViewModel Settings { get; }

        public RecordsViewModel Records { get; }

        public FakeLauncher Launcher { get; } = new();

        public FakeBrowserProfile Browser { get; } = new();

        public WorksViewModel Works { get; }

        public MainViewModel Main { get; }

        public T Get<T>()
            where T : notnull => _services.GetRequiredService<T>();

        public async ValueTask DisposeAsync()
        {
            Chat.Dispose();
            Records.Dispose();
            Works.Dispose();
            await _services.DisposeAsync();
            await Engine.DisposeAsync();
        }
    }

    private static string Kinds(ChatViewModel chat) => string.Join(",", chat.Items.Select(i => i.Kind));

    [TestMethod]
    [Description("FR-101: una domanda con uno strumento: voci nell'ordine giusto, scheda dello strumento con risultato, contesto aggiornato, comandi disponibili al momento giusto.")]
    public async Task Chat_con_uno_strumento()
    {
        await using var f = new Fixture();
        var file = Path.Combine(f.Work, "esami.txt");
        File.WriteAllText(file, "Glicemia 98 mg/dL");
        f.Engine.ReplyToolCall("read_document", System.Text.Json.JsonSerializer.Serialize(new { path = file }), reasoning: "Leggo.")
            .ReplyText("La glicemia è 98 mg/dL.", promptTokens: 6200, completionTokens: 100);
        Assert.IsTrue(f.Chat.IsEmpty);
        Assert.IsFalse(f.Chat.SendCommand.CanExecute(null), "senza testo non si manda");
        var saved = 0;
        f.Chat.ConversationSaved += (_, _) => saved++;

        f.Chat.InputText = "  Com'è la glicemia?  ";
        Assert.IsTrue(f.Chat.SendCommand.CanExecute(null));
        await f.Chat.SendCommand.ExecuteAsync(null);

        Assert.AreEqual("User,Reasoning,Tool,Assistant", Kinds(f.Chat));
        Assert.AreEqual("Com'è la glicemia?", f.Chat.Items[0].Text);
        Assert.AreEqual("", f.Chat.InputText);
        var tool = f.Chat.Items[2];
        Assert.AreEqual("Leggi un documento", tool.Title);
        Assert.AreEqual(file, tool.Text);
        Assert.AreEqual("Glicemia 98 mg/dL", tool.Result);
        Assert.IsTrue(tool.HasResult);
        Assert.IsFalse(tool.IsRunning);
        Assert.AreEqual("La glicemia è 98 mg/dL.", f.Chat.Items[3].Text);
        Assert.AreEqual(77, f.Chat.UsagePercent);
        StringAssert.StartsWith(f.Chat.LastTurnInfo, "120 token in ", "FR-211: token scritti e tempo dell'ultima risposta");
        StringAssert.EndsWith(f.Chat.LastTurnInfo, "al secondo)");
        Assert.IsTrue(f.Chat.IsUsageWarning);
        Assert.AreEqual("Com'è la glicemia?", f.Chat.Title);
        Assert.IsFalse(f.Chat.IsBusy);
        Assert.IsFalse(f.Chat.StopCommand.CanExecute(null));
        Assert.AreEqual(1, saved);
    }

    [TestMethod]
    [Description("FR-101, FR-022: la conferma compare nella chat; finché c'è non si manda altro; Consenti sempre non è disponibile per la shell; il rifiuto prosegue il turno.")]
    public async Task Conferma_nella_chat()
    {
        await using var f = new Fixture();
        var marker = Path.Combine(f.Work, "no.txt");
        f.Engine.ReplyToolCall("shell", System.Text.Json.JsonSerializer.Serialize(new { command = $"echo x > \"{marker}\" && curl esempio.it" }));
        f.Chat.InputText = "fai";
        await f.Chat.SendCommand.ExecuteAsync(null);

        var approval = f.Chat.PendingApproval;
        Assert.IsNotNull(approval);
        Assert.IsTrue(f.Chat.HasPendingApproval);
        Assert.AreEqual("Esegui un comando", approval.DisplayName);
        StringAssert.Contains(approval.Summary, "curl esempio.it");
        Assert.IsTrue(approval.HasWarnings);
        Assert.IsTrue(approval.IsUnrestricted);
        f.Chat.InputText = "altro";
        Assert.IsFalse(f.Chat.SendCommand.CanExecute(null), "prima si risponde alla richiesta");
        Assert.IsTrue(f.Chat.AllowOnceCommand.CanExecute(null));
        Assert.IsFalse(f.Chat.AlwaysAllowCommand.CanExecute(null));
        Assert.IsFalse(f.Chat.NewConversationCommand.CanExecute(null) && f.Chat.IsBusy);

        f.Engine.ReplyText("Non l'ho fatto.");
        await f.Chat.DenyCommand.ExecuteAsync(null);

        Assert.IsNull(f.Chat.PendingApproval);
        Assert.IsFalse(File.Exists(marker));
        Assert.AreEqual("User,Tool,Assistant", Kinds(f.Chat));
        Assert.IsTrue(f.Chat.Items[1].IsError);
        Assert.IsTrue(f.Chat.SendCommand.CanExecute(null));
    }

    [TestMethod]
    [Description("FR-101: la richiesta della chat compare nella barra in alto quando il medico guarda un'altra pagina, e da lì si consente.")]
    public async Task La_richiesta_della_chat_si_vede_da_ogni_pagina()
    {
        await using var f = new Fixture();
        var marker = Path.Combine(f.Work, "si.txt");
        var command = OperatingSystem.IsWindows() ? $"echo si> \"{marker}\"" : $"echo si > '{marker}'";
        f.Engine.ReplyToolCall("shell", System.Text.Json.JsonSerializer.Serialize(new { command }));
        var changed = new List<string?>();
        f.Main.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        f.Main.CurrentPage = AppPage.Browser;
        Assert.IsFalse(f.Main.ShowChatWaiting);

        f.Chat.InputText = "fai";
        await f.Chat.SendCommand.ExecuteAsync(null);

        Assert.IsTrue(f.Chat.HasPendingApproval);
        Assert.IsTrue(f.Main.ShowChatWaiting);
        Assert.Contains(nameof(MainViewModel.ShowChatWaiting), changed);
        f.Main.ShowChatCommand.Execute(null);
        Assert.AreEqual(AppPage.Chat, f.Main.CurrentPage);
        Assert.IsFalse(f.Main.ShowChatWaiting, "la chat mostra già la richiesta");
        f.Main.CurrentPage = AppPage.Records;
        Assert.IsTrue(f.Main.ShowChatWaiting);

        f.Engine.ReplyText("Fatto.");
        await f.Chat.AllowOnceCommand.ExecuteAsync(null);

        Assert.IsFalse(f.Main.ShowChatWaiting);
        Assert.IsTrue(File.Exists(marker));
        Assert.AreEqual(AppPage.Records, f.Main.CurrentPage, "il permesso si dà senza cambiare pagina");
    }

    [TestMethod]
    [Description("FR-250: al primo avvio la finestra apre la guida, che lo ricorda in impostazioni.json; i suoi pulsanti aprono le pagine.")]
    public async Task La_guida_si_apre_al_primo_avvio()
    {
        await using var f = new Fixture();
        Assert.AreEqual(AppPage.Guide, f.Main.StartPage);
        Assert.IsFalse(File.Exists(f.Paths.SettingsFile) && File.ReadAllText(f.Paths.SettingsFile).Contains("\"Guide\"", StringComparison.Ordinal));

        f.Main.CurrentPage = f.Main.StartPage;

        Assert.IsTrue(f.Options.Guide.Shown);
        StringAssert.Contains(File.ReadAllText(f.Paths.SettingsFile), "\"Guide\"");
        Assert.AreEqual(AppPage.Chat, f.Main.StartPage, "dal secondo avvio si parte dalla chat");
        foreach (var page in (string[])["Records", "Works", "Browser", "Recipes", "History", "Settings", "Chat"])
        {
            f.Main.OpenPageCommand.Execute(page);
            Assert.AreEqual(Enum.Parse<AppPage>(page), f.Main.CurrentPage);
        }
    }

    [TestMethod]
    [Description("FR-101, FR-012, FR-013: Stop ferma la risposta e lascia il testo; una risposta vuota accende Riprova; un errore del modello è un avviso nella chat.")]
    public async Task Stop_riprova_ed_errori()
    {
        await using var f = new Fixture();
        f.Engine.ReplyHanging("Sto scrivendo");
        f.Chat.InputText = "racconta";
        var sending = f.Chat.SendCommand.ExecuteAsync(null);
        for (var i = 0; i < 200 && !f.Chat.Items.Any(item => item.Kind == ChatItemKind.Assistant); i++)
        {
            await Task.Delay(20);
        }

        Assert.IsTrue(f.Chat.IsBusy);
        Assert.IsTrue(f.Chat.StopCommand.CanExecute(null));
        f.Chat.StopCommand.Execute(null);
        await sending;

        Assert.IsFalse(f.Chat.IsBusy);
        Assert.AreEqual("User,Assistant,Notice", Kinds(f.Chat));
        Assert.AreEqual("Sto scrivendo", f.Chat.Items[1].Text);

        f.Engine.ReplyText("", reasoning: "Mah.").ReplyText("Eccomi.");
        f.Chat.InputText = "ci sei?";
        await f.Chat.SendCommand.ExecuteAsync(null);
        Assert.IsTrue(f.Chat.CanRetry);
        Assert.IsTrue(f.Chat.RetryCommand.CanExecute(null));
        await f.Chat.RetryCommand.ExecuteAsync(null);
        Assert.IsFalse(f.Chat.CanRetry);
        Assert.AreEqual("Eccomi.", f.Chat.Items[^1].Text);

        f.Engine.ReplyError(400, "richiesta non valida");
        f.Chat.InputText = "ancora";
        await f.Chat.SendCommand.ExecuteAsync(null);
        var notice = f.Chat.Items[^1];
        Assert.AreEqual(ChatItemKind.Notice, notice.Kind);
        Assert.AreEqual(NoticeKind.Error, notice.Severity);
    }

    [TestMethod]
    [Description("FR-108, FR-253: un file trascinato si allega al messaggio e si può togliere; al modello arriva il percorso, la chat mostra il nome, anche dopo aver riaperto la conversazione.")]
    public async Task Trascina_un_file()
    {
        await using var f = new Fixture();

        f.Chat.InputText = "Riassumi";
        f.Chat.AddFilePath(@"C:\Referti\esami.pdf");
        f.Chat.AddFilePath(@"C:\Referti\lettera di dimissione.pdf");
        f.Chat.AddFilePath(@"c:\referti\ESAMI.pdf");
        CollectionAssert.AreEqual((string[])["esami.pdf", "lettera di dimissione.pdf"], f.Chat.Attachments.Select(a => a.Name).ToArray(), "lo stesso file una volta sola");
        Assert.AreEqual("Riassumi", f.Chat.InputText, "il testo del medico non si tocca");

        f.Chat.Attachments[0].RemoveCommand.Execute(null);
        Assert.AreEqual("lettera di dimissione.pdf", f.Chat.Attachments.Single().Name);

        f.Engine.ReplyText("Fatto.");
        await f.Chat.SendCommand.ExecuteAsync(null);
        Assert.IsFalse(f.Chat.HasAttachments);
        StringAssert.Contains(f.Engine.Requests[^1].GetRawText(), "lettera di dimissione.pdf");
        var question = f.Chat.Items[0];
        Assert.AreEqual("Riassumi", question.Text);
        Assert.AreEqual(@"C:\Referti\lettera di dimissione.pdf", question.Documents.Single().Path);
        Assert.AreEqual("Riassumi", f.Chat.Title, "il percorso non finisce nel titolo");

        var id = f.Chat.SessionId;
        f.Main.NewChatCommand.Execute(null);
        await f.Chat.LoadSessionAsync(id);
        Assert.AreEqual("Riassumi", f.Chat.Items[0].Text);
        Assert.AreEqual("lettera di dimissione.pdf", f.Chat.Items[0].Documents.Single().Name);
    }

    [TestMethod]
    [Description("FR-253: con il solo documento la richiesta è quella ovvia; un messaggio senza allegati resta com'è, anche se parla di documenti.")]
    [DataRow("", new[] { "a.pdf" }, "Leggi questo documento.")]
    [DataRow("  ", new[] { "a.pdf", "b.pdf" }, "Leggi questi documenti.")]
    [DataRow("Confronta\ni due", new[] { "a.pdf", "b.pdf" }, "Confronta\ni due")]
    [DataRow("Documento: che cos'è?\nDimmelo", new string[0], "Documento: che cos'è?\nDimmelo")]
    public void Messaggio_con_documenti(string text, string[] documents, string expected)
    {
        var (read, found) = UserMessage.Split(UserMessage.Compose(text, documents));

        Assert.AreEqual(expected, read);
        CollectionAssert.AreEqual(documents, found.ToArray());
    }

    [TestMethod]
    [Description("FR-101: la riga di uno strumento dice il nome del file o l'inizio del comando; i parametri scritti per il modello stanno solo nel dettaglio.")]
    public void Riga_di_uno_strumento()
    {
        static string Row(string tool, string text) =>
            new ChatItemViewModel(ChatItemKind.Tool, text, MedAgent.Core.Diagnostics.Texts.ToolDisplayName(tool)).Summary;

        var folder = Path.Combine(Path.GetTempPath(), "arrivo");
        Assert.AreEqual("esami.pdf", Row("read_document", Path.Combine(folder, "esami.pdf")));
        Assert.AreEqual("arrivo", Row("list_directory", folder + Path.DirectorySeparatorChar));
        Assert.AreEqual("dir", Row("shell", "dir\necho fatto"));
        var command = Path.Combine(folder, "converti.exe") + " esami.pdf";
        Assert.AreEqual(command, Row("shell", command), "di un comando non si taglia niente");
        Assert.AreEqual("", Row("browser_act", "{\"id\":5}"));
        Assert.AreEqual("", Row("todo_write", "- [x] Leggere\n- [ ] Scrivere"));
    }

    [TestMethod]
    [Description("FR-252: la barra laterale mostra la conversazione appena comincia, con il suo titolo; poi le ultime; rinominare e cancellare da lì vale anche per la chat aperta.")]
    public async Task Conversazioni_nella_barra()
    {
        await using var f = new Fixture();
        await f.Main.RefreshRecentChatsCommand.ExecuteAsync(null);
        Assert.IsEmpty(f.Main.RecentChats);
        Assert.IsNull(f.Main.CurrentChat);

        f.Engine.ReplyHanging("Sto scrivendo");
        f.Chat.InputText = "Prima conversazione";
        var sending = f.Chat.SendCommand.ExecuteAsync(null);
        await Until(() => f.Chat.Items.Count == 2);
        Assert.AreEqual("Prima conversazione", f.Main.CurrentChat?.Title, "si vede mentre la risposta sta ancora arrivando");
        var opened = f.Chat.SessionId;
        f.Main.NewChatCommand.Execute(null);
        Assert.AreEqual(opened, f.Chat.SessionId, "con la risposta in corso la conversazione resta quella");
        f.Chat.StopCommand.Execute(null);
        await sending;

        f.Main.NewChatCommand.Execute(null);
        Assert.IsNull(f.Main.CurrentChat);
        f.Engine.ReplyText("Seconda risposta.");
        f.Chat.InputText = "Seconda conversazione";
        await f.Chat.SendCommand.ExecuteAsync(null);
        await Until(() => f.Main.RecentChats.Count == 2);
        CollectionAssert.AreEqual((string[])["Seconda conversazione", "Prima conversazione"], f.Main.RecentChats.Select(s => s.Title).ToArray());

        f.Main.CurrentPage = AppPage.Records;
        f.Dialogs.PromptAnswer = "Rossi, controllo";
        await f.History.RenameCommand.ExecuteAsync(f.Main.CurrentChat);
        Assert.AreEqual("Rossi, controllo", f.Chat.Title);
        await Until(() => f.Main.CurrentChat?.Title == "Rossi, controllo");

        await f.Main.OpenChatCommand.ExecuteAsync(f.Main.RecentChats[1]);
        Assert.AreEqual(opened, f.Chat.SessionId);
        Assert.AreEqual(AppPage.Chat, f.Main.CurrentPage);

        await f.History.DeleteCommand.ExecuteAsync(f.Main.CurrentChat);
        Assert.IsTrue(f.Chat.IsEmpty, "la chat che si cancella si chiude");
        await Until(() => f.Main.RecentChats.Count == 1);
        Assert.AreEqual("Rossi, controllo", f.Main.RecentChats.Single().Title);
    }

    [TestMethod]
    [Description("FR-252: cancellare la conversazione che sta rispondendo la ferma, e non torna sul disco.")]
    public async Task Cancella_durante_una_risposta()
    {
        await using var f = new Fixture();
        f.Engine.ReplyHanging("Sto scrivendo");
        f.Chat.InputText = "da cancellare";
        var sending = f.Chat.SendCommand.ExecuteAsync(null);
        await Until(() => f.Chat.Items.Count == 2);

        await f.History.DeleteCommand.ExecuteAsync(f.Main.CurrentChat);
        await sending;

        Assert.IsFalse(f.Chat.IsBusy);
        Assert.IsTrue(f.Chat.IsEmpty);
        Assert.IsEmpty(await f.Get<ISessionStore>().ListAsync());
        await Until(() => f.Main.RecentChats.Count == 0);
    }

    [TestMethod]
    [Description("FR-255, FR-022: una richiesta di permesso lasciata per aprire un'altra conversazione si ritrova tornando indietro.")]
    public async Task Il_permesso_si_ritrova()
    {
        await using var f = new Fixture();
        f.Engine.ReplyToolCall("write_file", System.Text.Json.JsonSerializer.Serialize(new { path = Path.Combine(f.Work, "nota.txt"), content = "ciao" }));
        f.Chat.InputText = "scrivi";
        await f.Chat.SendCommand.ExecuteAsync(null);
        Assert.IsTrue(f.Chat.HasPendingApproval);
        var id = f.Chat.SessionId;

        f.Main.NewChatCommand.Execute(null);
        Assert.IsFalse(f.Chat.HasPendingApproval);
        await f.Chat.LoadSessionAsync(id);
        Assert.IsTrue(f.Chat.HasPendingApproval);

        f.Engine.ReplyText("Scritto.");
        await f.Chat.AllowOnceCommand.ExecuteAsync(null);
        Assert.AreEqual("ciao", File.ReadAllText(Path.Combine(f.Work, "nota.txt")));
        Assert.AreEqual("Scritto.", f.Chat.Items[^1].Text);
    }

    [TestMethod]
    [Description("FR-254: Copia sta sotto ogni risposta finita; Correggi e Rifai solo sull'ultimo scambio, e non mentre l'agente lavora.")]
    public async Task Azioni_sotto_i_messaggi()
    {
        await using var f = new Fixture();
        f.Engine.ReplyText("Prima.").ReplyText("Seconda.").ReplyText("Seconda rifatta.");
        foreach (var question in (string[])["uno", "due"])
        {
            f.Chat.InputText = question;
            await f.Chat.SendCommand.ExecuteAsync(null);
        }

        CollectionAssert.AreEqual((bool[])[false, false, true, false], f.Chat.Items.Select(i => i.CanEdit).ToArray());
        CollectionAssert.AreEqual((bool[])[false, false, false, true], f.Chat.Items.Select(i => i.CanRedo).ToArray());
        CollectionAssert.AreEqual((bool[])[false, true, false, true], f.Chat.Items.Select(i => i.IsFinalAnswer).ToArray());

        await f.Chat.RedoCommand.ExecuteAsync(null);
        Assert.AreEqual("Seconda rifatta.", f.Chat.Items[^1].Text);

        f.Engine.ReplyHanging("Sto scrivendo");
        f.Chat.InputText = "tre";
        var sending = f.Chat.SendCommand.ExecuteAsync(null);
        await Until(() => f.Chat.Items.Count == 6);
        Assert.IsFalse(f.Chat.Items.Any(i => i.CanEdit || i.CanRedo));
        Assert.IsFalse(f.Chat.Items[^1].IsFinalAnswer, "la risposta non è finita");
        f.Chat.StopCommand.Execute(null);
        await sending;
    }

    [TestMethod]
    [Description("FR-252: le conversazioni si dividono per periodo.")]
    [DataRow(0, "Oggi")]
    [DataRow(1, "Ieri")]
    [DataRow(2, "Ultimi 7 giorni")]
    [DataRow(7, "Ultimi 7 giorni")]
    [DataRow(8, "Ultimi 30 giorni")]
    [DataRow(31, "Prima")]
    public void Periodi_delle_conversazioni(int daysAgo, string expected)
    {
        var now = new DateTime(2026, 12, 21, 0, 5, 0);
        Assert.AreEqual(expected, SessionGroupViewModel.TitleFor(now.Date.AddDays(-daysAgo).AddHours(23), now));
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(20);
        }

        Assert.IsTrue(condition(), "la condizione attesa non è arrivata in quattro secondi");
    }

    [TestMethod]
    [Description("FR-102, FR-100: la cronologia elenca, apre nella chat, rinomina e cancella solo dopo la conferma.")]
    public async Task Cronologia()
    {
        await using var f = new Fixture();
        f.Engine.ReplyText("Prima risposta.").ReplyText("Seconda risposta.");
        f.Chat.InputText = "Prima conversazione";
        await f.Chat.SendCommand.ExecuteAsync(null);
        f.Chat.NewConversationCommand.Execute(null);
        Assert.IsTrue(f.Chat.IsEmpty);
        f.Chat.InputText = "Seconda conversazione";
        await f.Chat.SendCommand.ExecuteAsync(null);

        // La pagina della cronologia si aggiorna da sé quando la si apre; qui la prova lo fa a mano,
        // partendo da un'altra pagina, per vedere poi il ritorno alla chat.
        f.Main.CurrentPage = AppPage.Settings;
        await f.History.RefreshCommand.ExecuteAsync(null);

        Assert.IsFalse(f.History.IsEmpty);
        CollectionAssert.AreEqual((string[])["Seconda conversazione", "Prima conversazione"], f.History.Sessions.Select(s => s.Title).ToArray());

        var first = f.History.Sessions[1];
        f.History.OpenCommand.Execute(first);
        for (var i = 0; i < 200 && f.Main.CurrentPage != AppPage.Chat; i++)
        {
            await Task.Delay(20);
        }

        Assert.AreEqual(AppPage.Chat, f.Main.CurrentPage);
        Assert.AreEqual("User,Assistant", Kinds(f.Chat));
        Assert.AreEqual("Prima risposta.", f.Chat.Items[1].Text);

        f.Dialogs.PromptAnswer = "Rossi, controllo";
        await f.History.RenameCommand.ExecuteAsync(first);
        Assert.AreEqual("Rossi, controllo", first.Title);

        f.Dialogs.Confirm = false;
        await f.History.DeleteCommand.ExecuteAsync(first);
        Assert.HasCount(2, f.History.Sessions, "senza conferma non si cancella");
        f.Dialogs.Confirm = true;
        await f.History.DeleteCommand.ExecuteAsync(first);
        Assert.HasCount(1, await f.Get<ISessionStore>().ListAsync());
        await f.History.DeleteAllCommand.ExecuteAsync(null);
        Assert.IsTrue(f.History.IsEmpty);
        Assert.IsEmpty(await f.Get<ISessionStore>().ListAsync());
        Assert.HasCount(3, f.Dialogs.Asked);
    }

    [TestMethod]
    [Description("FR-103, S5: le ricette con il modulo dei parametri; una ricetta sbagliata resta in elenco con il suo errore; l'avvio apre la chat con la risposta.")]
    public async Task Ricette()
    {
        await using var f = new Fixture();
        Directory.CreateDirectory(f.Paths.RecipesDirectory);
        File.WriteAllText(Path.Combine(f.Paths.RecipesDirectory, "analizza.yaml"), """
            title: Analizza referto
            description: Segnala i valori fuori norma.
            prompt: "Referto:\n{{ referto }}\nStile: {{ stile }}"
            parameters:
              - key: referto
                input_type: file
                description: Il referto
              - key: stile
                input_type: select
                requirement: optional
                default: breve
                options: [breve, completo]
            extensions: []
            """);
        File.WriteAllText(Path.Combine(f.Paths.RecipesDirectory, "rotta.yaml"), "title: Rotta\n");
        var file = Path.Combine(f.Work, "referto.txt");
        File.WriteAllText(file, "Emoglobina 9,8");

        f.Main.CurrentPage = AppPage.Recipes;

        Assert.IsFalse(f.Recipes.IsEmpty);
        CollectionAssert.AreEqual((string[])["Analizza referto", "rotta"], f.Recipes.Recipes.Select(r => r.Title).ToArray());
        Assert.IsFalse(f.Recipes.Recipes[1].IsValid);
        StringAssert.Contains(f.Recipes.Recipes[1].Description, "manca \"description\"");
        Assert.IsFalse(f.Recipes.RunCommand.CanExecute(null));

        f.Recipes.SelectedRecipe = f.Recipes.Recipes[0];
        Assert.IsTrue(f.Recipes.HasSelection);
        var (referto, stile) = (f.Recipes.Parameters[0], f.Recipes.Parameters[1]);
        Assert.IsTrue(referto.IsFile && referto.IsRequired);
        Assert.IsTrue(stile.IsSelect && !stile.IsRequired);
        Assert.AreEqual("breve", stile.Value);

        await f.Recipes.RunCommand.ExecuteAsync(null);
        Assert.AreEqual("Manca: Il referto", f.Recipes.ErrorMessage);

        f.Dialogs.FileAnswer = file;
        await referto.BrowseCommand.ExecuteAsync(null);
        Assert.AreEqual(file, referto.Value);
        f.Engine.ReplyText("Emoglobina bassa.");
        await f.Recipes.RunCommand.ExecuteAsync(null);
        for (var i = 0; i < 200 && (f.Chat.IsBusy || f.Chat.Items.Count < 2); i++)
        {
            await Task.Delay(20);
        }

        Assert.AreEqual(AppPage.Chat, f.Main.CurrentPage);
        Assert.AreEqual("Analizza referto", f.Chat.Title);
        Assert.AreEqual("Referto:\nEmoglobina 9,8\nStile: breve", f.Chat.Items[0].Text);
        Assert.AreEqual("Emoglobina bassa.", f.Chat.Items[^1].Text);
        Assert.IsFalse(f.Engine.Requests.Single().TryGetProperty("tools", out _));
    }

    [TestMethod]
    [Description("FR-104: modalità dei permessi e strumenti si cambiano e restano salvati; le regole salvate si vedono e si dimenticano.")]
    public async Task Impostazioni()
    {
        await using var f = new Fixture();
        Assert.IsFalse(f.Settings.AskAlways);
        CollectionAssert.AreEqual(
            (string[])["Elenca una cartella", "Leggi un documento", "Esegui un comando", "Scrivi un file"],
            f.Settings.Tools.Select(t => t.DisplayName).ToArray());
        Assert.IsTrue(f.Settings.Tools.All(t => t.IsEnabled));
        StringAssert.StartsWith(f.Settings.ModelEndpoint, "http://127.0.0.1:");

        f.Settings.AskAlways = true;
        f.Settings.Tools.Single(t => t.Name == "shell").IsEnabled = false;

        var reloaded = MedAgentConfiguration.Load(f.Paths);
        Assert.AreEqual(PermissionMode.AskAlways, reloaded.Agent.PermissionMode);
        CollectionAssert.AreEqual((string[])["shell"], reloaded.Tools.Disabled.ToArray());

        Assert.IsFalse(f.Settings.HasRules);
        f.Get<PermissionStore>().AlwaysAllow("write_file");
        f.Get<PermissionStore>().NeverAllow("windows__click");
        f.Main.CurrentPage = AppPage.Settings;
        Assert.IsTrue(f.Settings.HasRules);
        Assert.AreEqual("Scrivi un file", f.Settings.Rules[0].DisplayName);
        Assert.IsTrue(f.Settings.Rules[0].IsAlways);
        Assert.IsFalse(f.Settings.Rules[1].IsAlways);

        f.Settings.ForgetCommand.Execute(f.Settings.Rules[0]);
        Assert.HasCount(1, f.Settings.Rules);
        Assert.IsFalse(f.Get<PermissionStore>().IsAlwaysAllowed("write_file"));
    }

    [TestMethod]
    [Description("FR-202 … FR-205: Allega aggiunge i documenti al messaggio; Copia mette la risposta negli appunti; Rifai e Modifica sostituiscono l'ultima risposta e l'ultimo messaggio.")]
    public async Task Allega_copia_rifai_modifica()
    {
        await using var f = new Fixture();
        Assert.IsFalse(f.Chat.RegenerateCommand.CanExecute(null), "senza conversazione non c'è niente da rifare");
        f.Dialogs.FilesAnswer = [@"C:\Referti\esami.pdf", @"C:\Referti\lettera di dimissione.pdf"];
        f.Chat.InputText = "Confronta";
        await f.Chat.AttachCommand.ExecuteAsync(null);
        CollectionAssert.AreEqual((string[])["esami.pdf", "lettera di dimissione.pdf"], f.Chat.Attachments.Select(a => a.Name).ToArray());
        Assert.AreEqual("Confronta", f.Chat.InputText);
        f.Chat.CancelEditCommand.Execute(null);
        Assert.IsFalse(f.Chat.HasAttachments);

        f.Engine.ReplyText("Prima **risposta**.").ReplyText("Risposta rifatta.").ReplyText("Risposta alla domanda corretta.");
        f.Chat.InputText = "domanda con un erore";
        await f.Chat.SendCommand.ExecuteAsync(null);
        f.Chat.CopyCommand.Execute(f.Chat.Items[^1]);
        Assert.AreEqual("Prima **risposta**.", f.Clipboard.Text, "si copia il testo com'è stato scritto");

        Assert.IsTrue(f.Chat.RegenerateCommand.CanExecute(null));
        await f.Chat.RegenerateCommand.ExecuteAsync(null);
        Assert.AreEqual("User,Assistant", Kinds(f.Chat));
        Assert.AreEqual("Risposta rifatta.", f.Chat.Items[1].Text);

        f.Chat.EditLastCommand.Execute(null);
        Assert.IsTrue(f.Chat.IsEditingLast);
        Assert.AreEqual("domanda con un erore", f.Chat.InputText);
        f.Chat.CancelEditCommand.Execute(null);
        Assert.IsFalse(f.Chat.IsEditingLast);
        Assert.AreEqual("", f.Chat.InputText);

        f.Chat.EditLastCommand.Execute(null);
        f.Chat.InputText = "domanda con un errore";
        await f.Chat.SendCommand.ExecuteAsync(null);
        Assert.AreEqual("User,Assistant", Kinds(f.Chat));
        Assert.AreEqual("domanda con un errore", f.Chat.Items[0].Text);
        Assert.AreEqual("Risposta alla domanda corretta.", f.Chat.Items[1].Text);
        Assert.IsFalse(f.Chat.IsEditingLast);
        Assert.AreEqual("domanda con un errore", f.Chat.Title);
        Assert.IsFalse(f.Engine.Requests[^1].GetRawText().Contains("erore", StringComparison.Ordinal));
    }

    [TestMethod]
    [Description("FR-206, FR-207: la casella di ricerca filtra la cronologia mentre si scrive; Esporta salva la conversazione nel file scelto.")]
    public async Task Cerca_ed_esporta()
    {
        await using var f = new Fixture();
        f.Engine.ReplyText("La creatinina è 2,31 mg/dL.").ReplyText("La pressione è alta.");
        f.Chat.InputText = "Esami di Bianchi";
        await f.Chat.SendCommand.ExecuteAsync(null);
        f.Chat.NewConversationCommand.Execute(null);
        f.Chat.InputText = "Pressione di Rossi";
        await f.Chat.SendCommand.ExecuteAsync(null);
        await f.History.RefreshCommand.ExecuteAsync(null);
        Assert.HasCount(2, f.History.Sessions);

        f.History.SearchText = "creatinina";
        for (var i = 0; i < 200 && f.History.Sessions.Count != 1; i++)
        {
            await Task.Delay(20);
        }

        Assert.AreEqual("Esami di Bianchi", f.History.Sessions.Single().Title);

        var target = Path.Combine(f.Work, "esportata.md");
        f.Dialogs.SaveAnswer = target;
        await f.History.ExportCommand.ExecuteAsync(f.History.Sessions[0]);
        CollectionAssert.Contains(f.Dialogs.Asked, "salva:Esami di Bianchi.md");
        var saved = await File.ReadAllTextAsync(target);
        StringAssert.Contains(saved, "# Esami di Bianchi");
        StringAssert.Contains(saved, "La creatinina è 2,31 mg/dL.");
    }

    [TestMethod]
    [Description("FR-230, FR-231: l'editor crea una ricetta i cui parametri nascono dalle variabili scritte, la salva, la riapre e la cancella; una ricetta può partire dalla conversazione aperta.")]
    public async Task Editor_delle_ricette()
    {
        await using var f = new Fixture();
        f.Main.CurrentPage = AppPage.Recipes;
        f.Recipes.NewRecipeCommand.Execute(null);
        Assert.IsTrue(f.Recipes.IsEditing);

        f.Recipes.EditTitle = "Lettera di dimissione: riassunto";
        f.Recipes.SaveEditCommand.Execute(null);
        StringAssert.Contains(f.Recipes.ErrorMessage, "manca \"description\"");
        Assert.IsTrue(f.Recipes.IsEditing, "con un errore l'editor resta aperto");

        f.Recipes.EditDescription = "Riassume una lettera.";
        f.Recipes.EditPrompt = "Riassumi in {{ righe }} righe:\n{{ lettera }}";
        CollectionAssert.AreEqual((string[])["lettera", "righe"], f.Recipes.EditParameters.Select(p => p.Key).ToArray());
        f.Recipes.EditParameters[0].IsFile = true;
        f.Recipes.EditParameters[0].Description = "La lettera";
        f.Recipes.EditParameters[1].DefaultValue = "5";
        f.Recipes.EditPrompt = "Riassumi in {{ righe }} righe:\n{{ lettera }}\nGrazie.";
        Assert.IsTrue(f.Recipes.EditParameters[0].IsFile, "correggere il testo non cancella quanto già scritto sui parametri");
        f.Recipes.SaveEditCommand.Execute(null);

        Assert.IsFalse(f.Recipes.IsEditing, f.Recipes.ErrorMessage);
        var saved = f.Recipes.Recipes.Single();
        Assert.AreEqual("lettera-di-dimissione-riassunto", saved.Name);
        Assert.AreSame(saved, f.Recipes.SelectedRecipe);
        Assert.IsTrue(f.Recipes.Parameters[0].IsFile);
        Assert.AreEqual("5", f.Recipes.Parameters[1].Value);

        f.Recipes.EditSelectedCommand.Execute(null);
        Assert.AreEqual("Riassume una lettera.", f.Recipes.EditDescription);
        Assert.AreEqual("La lettera", f.Recipes.EditParameters[0].Description);
        f.Recipes.EditPrompt = "Riassumi:\n{{ lettera }}";
        Assert.HasCount(1, f.Recipes.EditParameters);
        f.Recipes.SaveEditCommand.Execute(null);
        Assert.HasCount(1, f.Recipes.Recipes, "modificare non crea un'altra ricetta");
        Assert.HasCount(1, f.Recipes.Parameters);

        f.Recipes.NewFromConversationCommand.Execute(null);
        StringAssert.Contains(f.Recipes.ErrorMessage, "non c'è una conversazione");
        f.Engine.ReplyText("Fatto.");
        f.Chat.InputText = "Elenca i farmaci della lettera";
        await f.Chat.SendCommand.ExecuteAsync(null);
        f.Recipes.NewFromConversationCommand.Execute(null);
        Assert.IsTrue(f.Recipes.IsEditing);
        Assert.AreEqual("Elenca i farmaci della lettera", f.Recipes.EditPrompt);
        Assert.AreEqual("Elenca i farmaci della lettera", f.Recipes.EditTitle);
        f.Recipes.CancelEditCommand.Execute(null);

        f.Recipes.SelectedRecipe = f.Recipes.Recipes[0];
        await f.Recipes.DeleteSelectedCommand.ExecuteAsync(null);
        Assert.IsTrue(f.Recipes.IsEmpty);
    }

    [TestMethod]
    [Description("FR-220, FR-221: dalle impostazioni si aggiunge, corregge e toglie un'estensione; quella del desktop nasce con la telemetria spenta e la conferma a ogni azione; un nome mancante o ripetuto è spiegato.")]
    public async Task Estensioni_dalle_impostazioni()
    {
        await using var f = new Fixture();
        Assert.IsEmpty(f.Settings.Extensions);

        f.Settings.AddDesktopControlCommand.Execute(null);
        f.Settings.AddDesktopControlCommand.Execute(null);
        var desktop = f.Settings.Extensions.Single();
        Assert.AreEqual(("desktop", "windows-mcp", true, "ANONYMIZED_TELEMETRY=false"), (desktop.Name, desktop.Command, desktop.AlwaysAsk, desktop.EnvironmentText));

        f.Settings.AddExtensionCommand.Execute(null);
        var added = f.Settings.Extensions[1];
        added.Name = "Desktop";
        f.Settings.SaveExtensionsCommand.Execute(null);
        StringAssert.Contains(f.Settings.ExtensionsMessage, "nome e un comando");
        added.Command = "python";
        f.Settings.SaveExtensionsCommand.Execute(null);
        StringAssert.Contains(f.Settings.ExtensionsMessage, "stesso nome");
        Assert.IsEmpty(MedAgentConfiguration.Load(f.Paths).Extensions, "finché c'è un errore non si salva niente");

        added.Name = "agenda";
        added.ArgumentsText = "server.py\n--porta\n 8123 ";
        added.EnvironmentText = "CARTELLA=C:\\Agenda\nriga senza uguale";
        added.IsEnabled = false;
        f.Settings.SaveExtensionsCommand.Execute(null);

        StringAssert.StartsWith(f.Settings.ExtensionsMessage, "Salvate.");
        var saved = MedAgentConfiguration.Load(f.Paths).Extensions;
        Assert.HasCount(2, saved);
        CollectionAssert.AreEqual((string[])["server.py", "--porta", "8123"], saved[1].Arguments.ToArray());
        Assert.AreEqual("C:\\Agenda", saved[1].Environment["CARTELLA"]);
        Assert.HasCount(1, saved[1].Environment);
        Assert.IsFalse(saved[1].Enabled);
        Assert.IsTrue(saved[0].AlwaysAsk);

        f.Settings.RemoveExtensionCommand.Execute(f.Settings.Extensions[0]);
        f.Settings.SaveExtensionsCommand.Execute(null);
        f.Main.CurrentPage = AppPage.Settings;
        Assert.AreEqual("agenda", f.Settings.Extensions.Single().Name);
        Assert.AreEqual("Spenta", f.Settings.Extensions[0].Status);
    }

    private sealed class FakeModelHost : IModelHost
    {
        public bool Ready { get; set; }

        public Exception? StartFailure { get; set; }

        public bool CanStart { get; set; } = true;

        public Task<bool> IsReadyAsync(CancellationToken cancellationToken = default) => Task.FromResult(Ready);

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            if (StartFailure is not null)
            {
                throw StartFailure;
            }

            Calls.Add("avvia " + (Model?.Invoke() ?? ""));
            Ready = true;
            return Task.CompletedTask;
        }

        /// <summary>Quale modello è configurato nel momento in cui si avvia.</summary>
        public Func<string>? Model { get; set; }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            Ready = false;
            Calls.Add("ferma");
            return Task.CompletedTask;
        }

        /// <summary>Che cosa è stato chiesto al motore, in ordine.</summary>
        public List<string> Calls { get; } = [];
    }

    [TestMethod]
    [Description("FR-223: l'elenco delle cose da fare dell'agente compare accanto alla chat, si aggiorna, sparisce con una chat nuova e si ritrova riaprendo la conversazione.")]
    public async Task Cose_da_fare_accanto_alla_chat()
    {
        await using var f = new Fixture();
        f.Options.Tools.TodoList = true;
        f.Engine
            .ReplyToolCall("todo_write", System.Text.Json.JsonSerializer.Serialize(new { content = "- [ ] Leggere il referto\n- [ ] Scrivere la lettera" }))
            .ReplyText("Comincio.")
            .ReplyToolCall("todo_write", System.Text.Json.JsonSerializer.Serialize(new { content = "- [x] Leggere il referto\n- [ ] Scrivere la lettera" }))
            .ReplyText("Letto.");
        Assert.IsFalse(f.Chat.HasTodos);

        f.Chat.InputText = "Leggi il referto e scrivi la lettera";
        await f.Chat.SendCommand.ExecuteAsync(null);

        Assert.IsTrue(f.Chat.HasTodos);
        Assert.AreEqual("0 di 2 fatte", f.Chat.TodosSummary);
        CollectionAssert.AreEqual((string[])["Da fare: Leggere il referto", "Da fare: Scrivere la lettera"], f.Chat.Todos.Select(t => t.AccessibleName).ToArray());
        var card = f.Chat.Items.Single(i => i.Kind == ChatItemKind.Tool);
        Assert.AreEqual("Aggiorna le cose da fare", card.Title);

        f.Chat.InputText = "vai avanti";
        await f.Chat.SendCommand.ExecuteAsync(null);
        Assert.AreEqual("1 di 2 fatte", f.Chat.TodosSummary);
        CollectionAssert.AreEqual((bool[])[true, false], f.Chat.Todos.Select(t => t.Done).ToArray());
        Assert.AreEqual("Fatta: Leggere il referto", f.Chat.Todos[0].AccessibleName);

        f.Chat.NewConversationCommand.Execute(null);
        Assert.IsFalse(f.Chat.HasTodos);
        Assert.IsEmpty(f.Chat.Todos);
        Assert.AreEqual("", f.Chat.TodosSummary);

        var saved = (await f.Get<ISessionStore>().SearchAsync("")).Single();
        await f.Chat.LoadSessionAsync(saved.Id);
        Assert.AreEqual("1 di 2 fatte", f.Chat.TodosSummary);
        Assert.HasCount(2, f.Chat.Todos);
    }

    [TestMethod]
    [Description("FR-222, FR-223: nelle impostazioni si accende l'elenco delle cose da fare, si vedono le skill installate e si apre la loro cartella.")]
    public async Task Impostazioni_skill_e_cose_da_fare()
    {
        await using var f = new Fixture();
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));
        using var catalog = new MedAgent.Core.Skills.SkillCatalog(f.Paths, f.Options, f.Get<IChatClient>(), timeProvider: time);
        var settings = new SettingsViewModel(
            f.Options, f.Get<SettingsWriter>(), f.Get<PermissionStore>(), f.Paths, f.Get<MedAgent.Core.Extensions.ExtensionManager>(), catalog, f.Launcher, f.Browser, f.Dialogs);
        Assert.IsFalse(settings.TodoList, "spento di partenza");
        Assert.IsTrue(settings.HasNoSkills);
        Assert.AreEqual(Path.Combine(f.Paths.Home, "skills"), settings.SkillsFolder);

        settings.TodoList = true;
        Assert.IsTrue(f.Options.Tools.TodoList);
        Assert.IsTrue(MedAgentConfiguration.Load(f.Paths).Tools.TodoList, "la scelta è salvata");

        // Con l'elenco già acceso la finestra deve riaprirsi: prima qui c'era un errore, e l'applicazione si chiudeva all'avvio.
        var reopened = new SettingsViewModel(
            f.Options, f.Get<SettingsWriter>(), f.Get<PermissionStore>(), f.Paths, f.Get<MedAgent.Core.Extensions.ExtensionManager>(), catalog, f.Launcher, f.Browser, f.Dialogs);
        Assert.IsTrue(reopened.TodoList);

        settings.OpenSkillsFolderCommand.Execute(null);
        Assert.IsTrue(Directory.Exists(settings.SkillsFolder), "la cartella nasce quando serve");
        CollectionAssert.AreEqual((string[])[settings.SkillsFolder], f.Launcher.Opened);

        var skill = Directory.CreateDirectory(Path.Combine(settings.SkillsFolder, "referto-breve")).FullName;
        File.WriteAllText(Path.Combine(skill, "SKILL.md"), "---\nname: referto-breve\ndescription: Scrive un referto breve.\n---\nTre righe.");
        time.Advance(TimeSpan.FromSeconds(5));
        settings.RefreshSkillsCommand.Execute(null);

        Assert.IsTrue(settings.HasSkills);
        CollectionAssert.AreEqual((string[])["referto-breve: Scrive un referto breve."], settings.Skills.ToArray());
    }

    [TestMethod]
    [Description("FR-326: il motore di ricerca si sceglie dalle impostazioni e si ritrova; il valore vuoto che l'elenco manda chiudendosi non cambia niente.")]
    public async Task Motore_di_ricerca()
    {
        await using var f = new Fixture();
        Assert.AreEqual("DuckDuckGo", f.Settings.SearchEngine);

        f.Settings.SearchEngine = "Google";
        Assert.AreEqual("Google", f.Options.Tools.SearchEngine);
        Assert.AreEqual("Google", MedAgentConfiguration.Load(f.Paths).Tools.SearchEngine, "la scelta è salvata");

        f.Settings.SearchEngine = null!;
        Assert.AreEqual("Google", f.Options.Tools.SearchEngine);
    }

    [TestMethod]
    [Description("FR-212: con il router e il modello clinico installato la chat può scegliere tra veloce e clinico; il cambio non ferma e non riavvia niente e vale dalla domanda successiva. Con il solo veloce la scelta non compare.")]
    public async Task Scelta_del_modello()
    {
        await using var f = new Fixture();
        var host = new FakeModelHost { Ready = true };
        var catalog = new ModelCatalog(f.Paths, f.Options);
        var main = new MainViewModel(host, f.Chat, f.History, f.Recipes, f.Settings, f.Records, f.Works, catalog);
        Assert.IsFalse(main.HasModelChoice, "senza router non c'è niente da scegliere");

        void Model(string id) =>
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(f.Paths.ModelsDirectory, id)).FullName, "config.json"), "{}");

        Directory.CreateDirectory(f.Paths.ToolsDirectory);
        File.WriteAllText(f.Paths.RouterScript, "# router");
        Model("medgemma-2-e4b");
        main.RefreshModelsCommand.Execute(null);
        Assert.IsFalse(main.HasModelChoice, "con il solo modello veloce la scelta non compare");
        Assert.AreEqual("veloce", main.CurrentModel);

        Model("medgemma-2-26b");
        main.CurrentPage = AppPage.Settings;      // aprire le impostazioni rilegge quali modelli ci sono
        Assert.IsTrue(main.HasModelChoice);
        CollectionAssert.AreEqual((string[])["veloce", "clinico"], main.Models.ToArray());
        Assert.AreEqual("veloce", main.SelectedModel);
        Assert.IsFalse(main.SwitchModelCommand.CanExecute(null), "è già quello in uso");

        main.SelectedModel = "clinico";
        Assert.IsTrue(main.SwitchModelCommand.CanExecute(null));
        main.SwitchModelCommand.Execute(null);

        Assert.IsEmpty(host.Calls, "non si ferma e non si riavvia niente: il modello lo accende il router");
        Assert.AreEqual("clinico", main.CurrentModel);
        Assert.AreEqual("clinico", f.Settings.ModelId);
        Assert.AreEqual("", main.ModelError);
        Assert.IsFalse(main.SwitchModelCommand.CanExecute(null));

        f.Engine.ReplyText("Risposta clinica.");
        f.Chat.InputText = "una domanda clinica";
        await f.Chat.SendCommand.ExecuteAsync(null);
        Assert.AreEqual("clinico", f.Engine.Requests[^1].GetProperty("model").GetString(), "dalla domanda successiva la chat chiede il clinico");

        // Dal menu della casella basta una scelta sola, e il nome in uso si legge lì.
        Assert.AreEqual("Clinico", main.ModelLabel);
        main.UseModelCommand.Execute("veloce");
        Assert.AreEqual("veloce", main.CurrentModel);
        Assert.AreEqual("Veloce", main.ModelLabel);
        Assert.AreEqual("veloce", f.Options.Model.ModelId);
    }

    [TestMethod]
    [Description("S4; FR-105: a modello spento la finestra mostra l'avviso con Avvia; dopo l'avvio l'avviso sparisce; se l'avvio fallisce il motivo è mostrato.")]
    public async Task Stato_del_modello()
    {
        await using var f = new Fixture();
        var host = new FakeModelHost();
        var main = new MainViewModel(host, f.Chat, f.History, f.Recipes, f.Settings, f.Records, f.Works, f.Get<ModelCatalog>());
        Assert.IsFalse(main.ShowModelStopped, "prima del primo controllo niente avviso");

        await main.RefreshModelStatusCommand.ExecuteAsync(null);
        Assert.IsTrue(main.ShowModelStopped);
        Assert.IsTrue(main.StartModelCommand.CanExecute(null));

        // FR-255: nella chat lo dice la casella; in cima alla pagina solo dove senza modello non si va avanti.
        foreach (var (page, shown) in ((AppPage, bool)[])[(AppPage.Chat, false), (AppPage.Works, true), (AppPage.Records, true), (AppPage.Recipes, true), (AppPage.Guide, false), (AppPage.Settings, false)])
        {
            main.CurrentPage = page;
            Assert.AreEqual(shown, main.ShowModelStoppedBar, page.ToString());
        }

        host.StartFailure = new InvalidOperationException("Il modello non è partito (dettagli in server.log).");
        await main.StartModelCommand.ExecuteAsync(null);
        Assert.IsTrue(main.HasModelError);
        StringAssert.Contains(main.ModelError, "non è partito");
        Assert.IsTrue(main.ShowModelStopped);

        host.StartFailure = null;
        await main.StartModelCommand.ExecuteAsync(null);
        Assert.IsTrue(main.IsModelReady);
        Assert.IsFalse(main.ShowModelStopped);
        Assert.IsFalse(main.HasModelError);

        // FR-210: a modello acceso si può fermare, e Avvia non serve.
        Assert.IsFalse(main.StartModelCommand.CanExecute(null));
        Assert.IsTrue(main.StopModelCommand.CanExecute(null));
        await main.StopModelCommand.ExecuteAsync(null);
        Assert.IsTrue(main.IsModelStopped);
        Assert.IsFalse(main.StopModelCommand.CanExecute(null));
        Assert.IsTrue(main.StartModelCommand.CanExecute(null));

        host.CanStart = false;
        Assert.IsFalse(new MainViewModel(host, f.Chat, f.History, f.Recipes, f.Settings, f.Records, f.Works, f.Get<ModelCatalog>()).StartModelCommand.CanExecute(null));
    }

    /// <summary>Uno strumento che dice dove agisce, come quelli del mouse e del browser.</summary>
    private sealed class PlaceTools : MedAgent.Core.Tools.IToolSource
    {
        public string Name => "finto";

        public bool IsEnabled => true;

        public string? Instructions => null;

        public string? DisabledNote => null;

        public IReadOnlyList<AIFunction> CreateTools() =>
        [
            AIFunctionFactory.Create(
                (string place, string control) => "fatto",
                new AIFunctionFactoryOptions
                {
                    Name = "usa",
                    AdditionalProperties = MedAgent.Core.Tools.ToolMetadata.ForRisk(
                        ToolRisk.Unrestricted,
                        arguments => $"Clic su {arguments["control"]} in {arguments["place"]}",
                        arguments => new ActionTarget(
                            [new ActionPlace(PlaceKind.Program, arguments["place"]!.ToString()!)],
                            arguments["control"]!.ToString()!,
                            SensitiveActions.IsSensitive(arguments["control"]!.ToString()))),
                }),
        ];
    }

    [TestMethod]
    [Description("FR-301, FR-302, FR-310: si scrive un lavoro con orario, programmi e siti; gli errori si leggono nel modulo; si modifica e si cancella con conferma.")]
    public async Task Crea_e_modifica_un_lavoro()
    {
        await using var f = new Fixture();
        var works = f.Works;
        Assert.IsTrue(works.IsEmpty);
        Assert.IsTrue(works.IsBlocked, "senza modello clinico i lavori si scrivono ma non partono");
        Assert.IsFalse(works.EditCommand.CanExecute(null));

        await works.NewCommand.ExecuteAsync(null);
        Assert.IsTrue(works.IsEditing);
        works.SaveCommand.Execute(null);
        Assert.AreEqual("Manca il titolo.", works.ErrorMessage);

        works.EditTitle = "Esami della notte";
        works.EditPrompt = "Apri il gestionale e riporta gli esami arrivati.";
        works.EditRepeatIndex = 3;
        Assert.IsTrue(works.HasTime);
        Assert.IsTrue(works.HasDays);
        Assert.IsFalse(works.HasDate);
        works.EditTime = new TimeSpan(7, 30, 0);
        foreach (var day in works.EditDays)
        {
            day.IsChosen = day.Day is DayOfWeek.Monday or DayOfWeek.Sunday;
        }

        // I programmi si cercano per nome; un browser no, perché da lì si andrebbe ovunque.
        works.ProgramSearch = "gest";
        CollectionAssert.AreEqual((string[])["Gestionale di prova"], works.ProgramSuggestions.ToArray());
        works.ProgramSearch = "Gestionale di prova";
        CollectionAssert.AreEqual((string[])["Gestionale di prova"], works.ProgramSuggestions.ToArray(), "scegliere un suggerimento non cambia l'elenco");
        works.AddProgramCommand.Execute(null);
        Assert.AreEqual("Gestionale di prova", works.EditPrograms);
        Assert.AreEqual("", works.ProgramSearch);
        works.ProgramSearch = "chrome.exe";
        works.AddProgramCommand.Execute(null);
        StringAssert.Contains(works.ErrorMessage, "è un browser");
        Assert.AreEqual("Gestionale di prova", works.EditPrograms);
        works.ProgramSearch = "";

        works.EditSites = "non un sito";
        works.SaveCommand.Execute(null);
        StringAssert.Contains(works.ErrorMessage, "non è un sito");
        works.EditSites = "https://portale.esempio.it/accesso\r\nreferti.esempio.it\r\n";
        works.EditMaxMinutes = double.NaN;
        works.SaveCommand.Execute(null);
        Assert.IsFalse(works.IsEditing, works.ErrorMessage);

        var saved = works.SelectedWork!.Work;
        Assert.AreEqual("lun, dom alle 07:30", works.SelectedWork.ScheduleText);
        CollectionAssert.AreEqual((string[])["portale.esempio.it", "referti.esempio.it"], saved.Sites.ToArray());
        Assert.AreEqual(MedAgent.Core.Works.Work.DefaultMaxMinutes, saved.MaxMinutes);
        StringAssert.Contains(works.SelectedPlaces, "Gestionale di prova, portale.esempio.it, referti.esempio.it");
        StringAssert.Contains(works.SelectedSchedule, "La prossima volta: ");

        await works.EditCommand.ExecuteAsync(null);
        Assert.AreEqual(new TimeSpan(7, 30, 0), works.EditTime);
        CollectionAssert.AreEqual((DayOfWeek[])[DayOfWeek.Monday, DayOfWeek.Sunday], works.EditDays.Where(d => d.IsChosen == true).Select(d => d.Day).ToArray());
        works.EditTitle = "Esami del mattino";
        works.EditRepeatIndex = 0;
        works.SaveCommand.Execute(null);
        Assert.HasCount(1, works.Works);
        Assert.AreEqual("Parte solo a mano", works.SelectedWork!.ScheduleText);

        f.Dialogs.Confirm = false;
        await works.DeleteCommand.ExecuteAsync(null);
        Assert.HasCount(1, works.Works);
        f.Dialogs.Confirm = true;
        await works.DeleteCommand.ExecuteAsync(null);
        Assert.IsTrue(works.IsEmpty);
        Assert.IsNull(works.SelectedWork);
    }

    [TestMethod]
    [Description("FR-306, FR-310, FR-311: il lavoro va da solo dove può, si ferma e chiama il medico per un'azione delicata, e alla fine si rilegge nella chat.")]
    public async Task Esegue_un_lavoro_e_chiama_il_medico()
    {
        await using var f = new Fixture(services => services.AddSingleton<MedAgent.Core.Tools.IToolSource>(new PlaceTools()));
        var works = f.Works;
        var called = 0;
        works.DoctorNeeded += (_, _) => called++;
        var engine = f.Get<MedAgent.Core.Works.WorkEngine>();
        engine.Save(new MedAgent.Core.Works.Work { Title = "Richiesta", Prompt = "Scrivi la richiesta.", Programs = ["gestionale"] });
        Assert.IsTrue(works.HasSelection);
        Assert.IsFalse(works.RunNowCommand.CanExecute(null), "manca il modello clinico");
        f.Options.Model.ModelId = ModelCatalog.ClinicalModel;
        works.RefreshCommand.Execute(null);
        Assert.IsFalse(works.IsBlocked);
        Assert.IsTrue(works.RunNowCommand.CanExecute(null));
        f.Engine.ReplyText("pronto");
        f.Engine.ReplyToolCall("usa", """{"place":"gestionale","control":"Salva"}""");
        f.Engine.ReplyToolCall("usa", """{"place":"gestionale","control":"Invia"}""");
        for (var i = 0; i < 2; i++)
        {
            f.Engine.ReplyToolCall("work_finish", """{"complete":true,"report":"Ho salvato la bozza e inviato la richiesta."}""");
        }

        _ = await f.Get<IChatClient>().GetResponseAsync("ci sei?");

        works.RunNowCommand.Execute(null);
        Assert.IsTrue(works.IsRunning);
        Assert.IsTrue(f.Main.ShowWorkRunning);
        var execution = engine.ExecuteNextAsync();
        for (var i = 0; i < 1000 && !works.HasPendingApproval && !execution.IsCompleted; i++)
        {
            await Task.Delay(10);
        }

        Assert.IsTrue(works.HasPendingApproval, works.Runs[0].Summary);
        Assert.AreEqual("Clic su Invia in gestionale", works.PendingApproval!.Summary);
        Assert.AreEqual(1, called);
        Assert.IsTrue(f.Main.ShowWorkWaiting);
        Assert.IsFalse(f.Main.ShowWorkRunning);
        f.Main.ShowWorksCommand.Execute(null);
        Assert.IsFalse(f.Main.ShowWorkWaiting, "la pagina dei lavori mostra già la richiesta");

        works.AllowCommand.Execute(null);
        await execution;
        Assert.IsFalse(works.HasPendingApproval);
        Assert.IsFalse(works.IsRunning);
        var run = works.Runs.Single();
        StringAssert.StartsWith(run.Header, "Finito · ");
        Assert.AreEqual("Ho salvato la bozza e inviato la richiesta.", run.Summary);
        Assert.AreEqual("2 passi, un'azione senza chiedere", run.Counts);
        Assert.AreEqual("Azioni fatte davvero: 2", run.ActionsHeader);
        Assert.AreEqual("1. Clic su Salva in gestionale\n2. Clic su Invia in gestionale", run.Actions);

        works.OpenRunCommand.Execute(run);
        for (var i = 0; i < 500 && f.Main.CurrentPage != AppPage.Chat; i++)
        {
            await Task.Delay(10);
        }

        Assert.AreEqual(AppPage.Chat, f.Main.CurrentPage);
        Assert.AreEqual("Scrivi la richiesta.", f.Chat.Items[0].Text);
    }

    [TestMethod]
    [Description("FR-320, FR-324: il browser si spegne dalle impostazioni, e i suoi dati si cancellano solo dopo la conferma.")]
    public async Task Impostazioni_del_browser()
    {
        await using var f = new Fixture();
        Assert.IsTrue(f.Settings.Browser);
        f.Settings.Browser = false;
        Assert.IsFalse(MedAgentConfiguration.Load(f.Paths).Tools.Browser);

        f.Dialogs.Confirm = false;
        await f.Settings.ClearBrowserDataCommand.ExecuteAsync(null);
        Assert.AreEqual(0, f.Browser.Cleared);
        f.Dialogs.Confirm = true;
        await f.Settings.ClearBrowserDataCommand.ExecuteAsync(null);
        Assert.AreEqual(1, f.Browser.Cleared);
        Assert.AreEqual("Dati di navigazione cancellati.", f.Settings.BrowserDataMessage);
    }
}
