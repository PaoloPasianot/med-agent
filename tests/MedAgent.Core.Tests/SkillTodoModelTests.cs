using System.Text.Json;
using System.Text.Json.Nodes;
using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using MedAgent.Core.Skills;
using MedAgent.Core.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace MedAgent.Core.Tests;

/// <summary>Le skill (FR-222): elencate al modello, caricate a richiesta, assenti se la cartella è vuota.</summary>
[TestClass]
public sealed class SkillTests
{
    private static string[] ToolNames(JsonElement request) => request.TryGetProperty("tools", out var tools)
        ? [.. tools.EnumerateArray().Select(t => t.GetProperty("function").GetProperty("name").GetString()!)]
        : [];

    private static void WriteSkill(TestHome home, string folder, string text, params (string Name, string Content)[] files)
    {
        var directory = Directory.CreateDirectory(Path.Combine(home.Paths.SkillsDirectory, folder)).FullName;
        File.WriteAllText(Path.Combine(directory, "SKILL.md"), text);
        foreach (var (name, content) in files)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(directory, name))!);
            File.WriteAllText(Path.Combine(directory, name), content);
        }
    }

    private const string ShortReport = "---\nname: referto-breve\ndescription: >-\n  Scrive un referto breve\n  in tre righe.\n---\n# Referto breve\n\nScrivi tre righe, come in modelli/esempio.md.\n";

    [TestMethod]
    [Description("FR-222: senza skill non c'è niente: né strumenti né righe nel prompt. Vale anche con la cartella vuota o con solo una skill scritta male.")]
    public async Task Senza_skill_niente_strumenti_e_niente_prompt()
    {
        await using var home = new TestHome();
        Directory.CreateDirectory(home.Paths.SkillsDirectory);
        WriteSkill(home, "rotta", "senza intestazione");
        WriteSkill(home, "Nome Sbagliato", "---\nname: Nome Sbagliato\ndescription: il nome non è valido\n---\ncorpo");
        var catalog = home.Services.GetRequiredService<SkillCatalog>();
        home.Engine.ReplyText("Ciao.");

        var conversation = await home.NewConversationAsync();
        await conversation.SendAsync("ciao").CollectAsync();

        Assert.IsEmpty(catalog.List());
        Assert.IsFalse(catalog.IsEnabled);
        CollectionAssert.DoesNotContain(ToolNames(home.Engine.Requests.Single()), SkillCatalog.LoadTool);
        Assert.IsFalse(home.Engine.LastMessages()[0].Content.Contains("skill", StringComparison.OrdinalIgnoreCase));
    }

    [TestMethod]
    [Description("FR-222: al modello va l'elenco (nome e descrizione), non il testo; il testo lo carica con load_skill, un file della skill con read_skill_resource; sono strumenti di sola lettura e non c'è quello che esegue script.")]
    public async Task Elencate_e_caricate_a_richiesta()
    {
        await using var home = new TestHome();
        WriteSkill(home, "referto-breve", ShortReport, ("modelli/esempio.md", "ESEMPIO DI REFERTO"), ("fai.py", "print('ciao')"));
        WriteSkill(home, "anamnesi", "---\nname: anamnesi\ndescription: Raccoglie l'anamnesi.\n---\nChiedi età e farmaci.");
        File.WriteAllText(home.Paths.SettingsFile, """{ "segreto": "NON DA LEGGERE" }""");
        var catalog = home.Services.GetRequiredService<SkillCatalog>();
        CollectionAssert.AreEqual(
            (string[])["anamnesi|Raccoglie l'anamnesi.", "referto-breve|Scrive un referto breve in tre righe."],
            catalog.List().Select(s => $"{s.Name}|{s.Description}").ToArray(),
            string.Join(" ; ", catalog.List().Select(s => $"{s.Name}|{s.Description}")));

        home.Engine
            .ReplyToolCall(SkillCatalog.LoadTool, """{"name":"referto-breve"}""", id: "c1")
            .ReplyToolCall(SkillCatalog.ResourceTool, """{"name":"referto-breve","resource":"modelli/esempio.md"}""", id: "c2")
            .ReplyToolCall(SkillCatalog.ResourceTool, """{"name":"referto-breve","resource":"../../impostazioni.json"}""", id: "c3")
            .ReplyToolCall(SkillCatalog.LoadTool, """{"name":"non-esiste"}""", id: "c4")
            .ReplyText("Fatto.");
        var conversation = await home.NewConversationAsync();
        var events = await conversation.SendAsync("Scrivi un referto breve").CollectAsync();

        var first = home.Engine.Requests[0];
        var prompt = first.GetProperty("messages")[0].GetProperty("content").GetString()!;
        StringAssert.Contains(prompt, "- anamnesi: Raccoglie l'anamnesi.\n- referto-breve: Scrive un referto breve in tre righe.");
        StringAssert.Contains(prompt, "caricala con load_skill");
        Assert.IsFalse(prompt.Contains("Scrivi tre righe", StringComparison.Ordinal), "il testo della skill non sta nel prompt");
        var tools = ToolNames(first);
        CollectionAssert.Contains(tools, SkillCatalog.LoadTool);
        CollectionAssert.Contains(tools, SkillCatalog.ResourceTool);
        Assert.IsFalse(tools.Any(t => t.Contains("script", StringComparison.OrdinalIgnoreCase)), "gli script delle skill non si eseguono");

        Assert.IsFalse(events.OfType<ApprovalRequested>().Any(), "leggere una skill non chiede conferma");
        CollectionAssert.AreEqual(
            (string[])["Carica una skill", "Leggi un file di una skill", "Leggi un file di una skill", "Carica una skill"],
            events.OfType<ToolStarted>().Select(e => e.DisplayName).ToArray());
        var results = events.OfType<ToolCompleted>().ToDictionary(e => e.CallId, e => e);
        StringAssert.StartsWith(results["c1"].Result, "# Referto breve");
        StringAssert.Contains(results["c1"].Result, "Scrivi tre righe");
        StringAssert.Contains(results["c1"].Result, "<resource name=\"modelli/esempio.md\"/>");
        Assert.IsFalse(results["c1"].Result.Contains("available_scripts", StringComparison.Ordinal) || results["c1"].Result.Contains("fai.py", StringComparison.Ordinal));
        Assert.AreEqual("ESEMPIO DI REFERTO", results["c2"].Result);
        Assert.AreEqual("Errore: la skill referto-breve non ha un file «../../impostazioni.json».", results["c3"].Result);
        Assert.IsTrue(results["c3"].IsError);
        Assert.AreEqual("Errore: la skill «non-esiste» non esiste. Le skill sono: anamnesi, referto-breve.", results["c4"].Result);
        Assert.AreEqual(TurnOutcome.Completed, events.Outcome());
    }

    [TestMethod]
    [Description("FR-222, principio II: gli strumenti delle skill passano dai permessi di MedAgent: se il medico vuole confermare tutto, conferma anche questo.")]
    public async Task Con_Chiedi_sempre_anche_una_skill_chiede_conferma()
    {
        await using var home = new TestHome(options => options.Agent.PermissionMode = PermissionMode.AskAlways);
        WriteSkill(home, "referto-breve", ShortReport);
        home.Engine.ReplyToolCall(SkillCatalog.LoadTool, """{"name":"referto-breve"}""").ReplyText("Fatto.");
        var conversation = await home.NewConversationAsync();

        var events = await conversation.SendAsync("referto").CollectAsync();

        var request = events.OfType<ApprovalRequested>().Single().Request;
        Assert.AreEqual(SkillCatalog.LoadTool, request.ToolName);
        Assert.AreEqual("Carica una skill", request.DisplayName);
        Assert.AreEqual(ToolRisk.ReadOnly, request.Risk);
        Assert.AreEqual(TurnOutcome.AwaitingApproval, events.Outcome());
    }

    [TestMethod]
    [Description("FR-222: una skill aggiunta mentre MedAgent è aperto vale dalla conversazione successiva, senza riavviare.")]
    public async Task Una_skill_nuova_vale_dalla_conversazione_successiva()
    {
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));
        await using var home = new TestHome(services: services => services.AddSingleton<TimeProvider>(time));
        var catalog = home.Services.GetRequiredService<SkillCatalog>();
        Assert.IsFalse(catalog.IsEnabled);

        WriteSkill(home, "referto-breve", ShortReport);
        Assert.IsFalse(catalog.IsEnabled, "per un paio di secondi vale la lettura appena fatta");
        time.Advance(TimeSpan.FromSeconds(3));

        Assert.IsTrue(catalog.IsEnabled);
        Assert.HasCount(2, catalog.CreateTools());
        StringAssert.Contains(catalog.Instructions!, "- referto-breve:");
    }
}

/// <summary>Le cose da fare (FR-223): un elenco che l'agente tiene e il medico vede.</summary>
[TestClass]
public sealed class TodoTests
{
    [TestMethod]
    [Description("FR-223: le righe dell'elenco come le scrive un modello: con o senza trattino, numerate, con la casella piena o vuota; titoli e righe vuote si saltano.")]
    public void Legge_l_elenco_scritto_dal_modello()
    {
        var items = TodoList.Parse("# Piano\n\n- [ ] Leggere il referto\n- [x] Aprire la cartella\n* [X] Terza\n1. [ ] Quarta\n2) Quinta senza casella\n[✓] Sesta\n- []  Settima \r\n   \n- [ ]\nOttava");

        CollectionAssert.AreEqual(
            (string[])["Leggere il referto|False", "Aprire la cartella|True", "Terza|True", "Quarta|False", "Quinta senza casella|False", "Sesta|True", "Settima|False", "Ottava|False"],
            items.Select(i => $"{i.Text}|{i.Done}").ToArray());
        Assert.IsEmpty(TodoList.Parse(null));
        Assert.IsEmpty(TodoList.Parse("  \n\n"));
        Assert.HasCount(50, TodoList.Parse(string.Join('\n', Enumerable.Range(1, 80).Select(i => $"- [ ] voce {i}"))));
        Assert.AreEqual(301, TodoList.Parse("- [ ] " + new string('a', 900)).Single().Text.Length);
        Assert.AreEqual("Elenco aggiornato: 5 da fare, 3 fatte. Il medico lo vede.", TodoList.Summary(items));
        Assert.AreEqual("Elenco svuotato.", TodoList.Summary([]));
    }

    [TestMethod]
    [Description("FR-223: spento di partenza: nessuno strumento e nessuna riga nel prompt.")]
    public async Task Spento_di_partenza()
    {
        await using var home = new TestHome();
        home.Engine.ReplyText("Ciao.");
        var conversation = await home.NewConversationAsync();

        await conversation.SendAsync("ciao").CollectAsync();

        var request = home.Engine.Requests.Single();
        Assert.IsFalse(request.GetProperty("tools").GetRawText().Contains(TodoList.WriteTool, StringComparison.Ordinal));
        Assert.IsFalse(home.Engine.LastMessages()[0].Content.Contains("cose da fare", StringComparison.OrdinalIgnoreCase));
        Assert.IsEmpty(conversation.GetTodos());
    }

    [TestMethod]
    [Description("FR-223: acceso, l'agente scrive l'elenco senza chiedere conferma; la finestra lo riceve quando lo strumento ha finito; l'ultimo elenco resta nella conversazione anche dopo averla ripresa.")]
    public async Task L_elenco_arriva_alla_finestra_e_resta_nella_conversazione()
    {
        await using var home = new TestHome(options => options.Tools.TodoList = true);
        home.Engine
            .ReplyToolCall(TodoList.WriteTool, JsonSerializer.Serialize(new { content = "- [ ] Leggere il referto\n- [ ] Scrivere la lettera" }), id: "t1")
            .ReplyText("Comincio.")
            .ReplyToolCall(TodoList.WriteTool, JsonSerializer.Serialize(new { content = "- [x] Leggere il referto\n- [ ] Scrivere la lettera" }), id: "t2")
            .ReplyText("Letto.");
        var conversation = await home.NewConversationAsync();

        var events = await conversation.SendAsync("Leggi il referto e scrivi la lettera").CollectAsync();

        StringAssert.Contains(home.Engine.Requests[0].GetProperty("messages")[0].GetProperty("content").GetString()!, "elenco delle cose da fare con todo_write");
        Assert.IsFalse(events.OfType<ApprovalRequested>().Any());
        Assert.AreEqual("Aggiorna le cose da fare", events.OfType<ToolStarted>().Single().DisplayName);
        Assert.AreEqual("- [ ] Leggere il referto\n- [ ] Scrivere la lettera", events.OfType<ToolStarted>().Single().Arguments, "il medico vede l'elenco, non il JSON");
        Assert.AreEqual("Elenco aggiornato: 2 da fare, 0 fatte. Il medico lo vede.", events.OfType<ToolCompleted>().Single().Result);
        var updated = events.OfType<TodoUpdated>().Single();
        Assert.IsGreaterThan(events.IndexOf(events.OfType<ToolCompleted>().Single()), events.IndexOf(updated), "l'elenco vale quando lo strumento ha finito");
        CollectionAssert.AreEqual((TodoItem[])[new("Leggere il referto", false), new("Scrivere la lettera", false)], updated.Items.ToArray());
        CollectionAssert.AreEqual(updated.Items.ToArray(), conversation.GetTodos().ToArray());

        events = await conversation.SendAsync("vai avanti").CollectAsync();
        CollectionAssert.AreEqual((TodoItem[])[new("Leggere il referto", true), new("Scrivere la lettera", false)], events.OfType<TodoUpdated>().Single().Items.ToArray());

        var resumed = await home.Conversations.ResumeAsync(conversation.SessionId);
        CollectionAssert.AreEqual((TodoItem[])[new("Leggere il referto", true), new("Scrivere la lettera", false)], resumed!.GetTodos().ToArray());
    }

    [TestMethod]
    [Description("FR-223, principio II: se il medico vuole confermare tutto e rifiuta, l'elenco non cambia.")]
    public async Task Un_elenco_rifiutato_non_cambia_niente()
    {
        await using var home = new TestHome(options =>
        {
            options.Tools.TodoList = true;
            options.Agent.PermissionMode = PermissionMode.AskAlways;
        });
        home.Engine
            .ReplyToolCall(TodoList.WriteTool, JsonSerializer.Serialize(new { content = "- [ ] Una cosa" }))
            .ReplyText("Va bene, niente elenco.");
        var conversation = await home.NewConversationAsync();

        var asked = await conversation.SendAsync("fai un piano").CollectAsync();
        Assert.AreEqual(TurnOutcome.AwaitingApproval, asked.Outcome());
        Assert.IsFalse(asked.OfType<TodoUpdated>().Any());
        var denied = await conversation.ResolveApprovalAsync(ApprovalDecision.Deny).CollectAsync();

        Assert.IsFalse(denied.OfType<TodoUpdated>().Any());
        Assert.IsEmpty(conversation.GetTodos());

        home.Engine.ReplyToolCall(TodoList.WriteTool, JsonSerializer.Serialize(new { content = "- [ ] Una cosa" })).ReplyText("Fatto.");
        await conversation.SendAsync("ora sì").CollectAsync();
        var allowed = await conversation.ResolveApprovalAsync(ApprovalDecision.AllowOnce).CollectAsync();
        CollectionAssert.AreEqual((TodoItem[])[new("Una cosa", false)], allowed.OfType<TodoUpdated>().Single().Items.ToArray());
        Assert.HasCount(1, conversation.GetTodos());
    }

    [TestMethod]
    [Description("FR-223: l'interruttore delle impostazioni si salva e vale dalla conversazione successiva.")]
    public async Task L_interruttore_si_salva()
    {
        await using var home = new TestHome();
        home.Services.GetRequiredService<SettingsWriter>().SetTodoList(true);

        Assert.IsTrue(home.Options.Tools.TodoList);
        Assert.IsTrue(MedAgentConfiguration.Load(home.Paths).Tools.TodoList);
        home.Engine.ReplyText("Ciao.");
        await (await home.NewConversationAsync()).SendAsync("ciao").CollectAsync();
        StringAssert.Contains(home.Engine.Requests.Single().GetProperty("tools").GetRawText(), TodoList.WriteTool);
    }
}

/// <summary>La scelta del modello (FR-212): quali sono installati e quale si usa.</summary>
[TestClass]
public sealed class ModelCatalogTests
{
    private const long Gigabyte = 1024L * 1024 * 1024;

    private sealed class Installation : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("medagent-modelli-").FullName;

        public Installation(bool withConfig = true)
        {
            Paths = new AppPaths(Path.Combine(_root, "casa"));
            Directory.CreateDirectory(Paths.ModelsDirectory);
            foreach (var id in (string[])["medgemma-2-e4b", "medgemma-2-26b"])
            {
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(ModelDirectory(id)).FullName, "config.json"), "{}");
            }

            Directory.CreateDirectory(Path.Combine(Paths.ModelsDirectory, "scaricato-a-meta"));
            File.WriteAllText(Path.Combine(Paths.ModelsDirectory, "medgemma-2-E4B-it-UD-Q4_K_XL.gguf"), "x");
            if (withConfig)
            {
                File.WriteAllText(Paths.EngineConfigJson, new JsonObject
                {
                    ["modello_id"] = "medgemma-2-e4b", ["dir_modello"] = ModelDirectory("medgemma-2-e4b"), ["porta"] = "8011", ["ctx"] = "8192",
                    ["cap"] = "", ["py"] = Path.Combine(_root, "python", "python.exe"),
                }.ToJsonString());
            }

            Options = MedAgentConfiguration.Load(Paths);
        }

        public AppPaths Paths { get; }

        public MedAgentOptions Options { get; }

        public string ModelDirectory(string id) => Path.Combine(Paths.ModelsDirectory, id);

        public JsonObject Config() => JsonNode.Parse(File.ReadAllText(Paths.EngineConfigJson))!.AsObject();

        public void Dispose() => Directory.Delete(_root, recursive: true);
    }

    [TestMethod]
    [Description("FR-212: sono modelli le cartelle di modelli/ che contengono un modello pronto; quello in uso è segnato.")]
    public void Elenca_i_modelli_pronti()
    {
        using var installation = new Installation();
        var catalog = new ModelCatalog(installation.Paths, installation.Options);

        CollectionAssert.AreEqual(
            (string[])["medgemma-2-26b|False", "medgemma-2-e4b|True"],
            catalog.List().Select(m => $"{m.Id}|{m.IsCurrent}").ToArray());
        Assert.AreEqual(installation.ModelDirectory("medgemma-2-26b"), catalog.List()[0].Directory);
        Assert.IsTrue(catalog.CanSelect);
        Assert.IsEmpty(new ModelCatalog(new AppPaths(Path.Combine(installation.Paths.Home, "non-esiste")), new MedAgentOptions()).List());
    }

    [TestMethod]
    [Description("FR-212: scegliere un modello lo scrive nel file dell'installazione, senza toccare il resto, e cambia subito il comando di avvio; gli esperti in RAM seguono il modello e la memoria del PC, e una scelta fatta a mano si ritrova tornando indietro.")]
    public void Scegliere_un_modello_riscrive_il_file_dell_installazione()
    {
        using var installation = new Installation();
        var options = installation.Options;
        var catalog = new ModelCatalog(installation.Paths, options, () => 16 * Gigabyte);
        var python = options.Model.StartCommand;
        Assert.AreEqual("medgemma-2-e4b", options.Model.ModelId);
        Assert.IsFalse(options.Model.StartArguments.Contains("--cap"));

        catalog.Select("MEDGEMMA-2-26B");

        var config = installation.Config();
        Assert.AreEqual("medgemma-2-26b", (string)config["modello_id"]!);
        Assert.AreEqual(installation.ModelDirectory("medgemma-2-26b"), (string)config["dir_modello"]!);
        Assert.AreEqual("32", (string)config["cap"]!, "con 16 GB di RAM: 32 esperti per strato");
        Assert.AreEqual("8011", (string)config["porta"]!);
        Assert.AreEqual("8192", (string)config["ctx"]!);
        Assert.AreEqual(python, (string)config["py"]!);
        Assert.AreEqual("medgemma-2-26b", options.Model.ModelId, "vale subito, senza riaprire MedAgent");
        Assert.AreEqual(python, options.Model.StartCommand);
        var arguments = string.Join(' ', options.Model.StartArguments.Skip(1));
        Assert.AreEqual($"serve --model {installation.ModelDirectory("medgemma-2-26b")} --ctx 8192 --port 8011 --model-id medgemma-2-26b --cap 32", arguments);
        Assert.AreEqual(8011, options.Model.Port);
        CollectionAssert.AreEqual(options.Model.StartArguments.ToArray(), MedAgentConfiguration.Load(installation.Paths).Model.StartArguments.ToArray(), "riaprendo MedAgent è lo stesso");
        Assert.IsTrue(catalog.List().Single(m => m.IsCurrent).Id == "medgemma-2-26b");

        // Una scelta fatta a mano per il 26B (per esempio con MEDAGENT_CAP) non si perde cambiando modello.
        config["cap"] = "64";
        File.WriteAllText(installation.Paths.EngineConfigJson, config.ToJsonString());
        catalog.Select("medgemma-2-e4b");
        Assert.AreEqual("", (string)installation.Config()["cap"]!);
        Assert.IsFalse(options.Model.StartArguments.Contains("--cap"), "l'E4B non ha esperti da tenere in RAM");
        Assert.AreEqual("medgemma-2-e4b", options.Model.ModelId);
        catalog.Select("medgemma-2-26b");
        Assert.AreEqual("64", (string)installation.Config()["cap"]!);
        StringAssert.EndsWith(string.Join(' ', options.Model.StartArguments), "--cap 64");
    }

    [TestMethod]
    [Description("FR-212: gli esperti del 26B tenuti in RAM sono quelli che sceglie l'installazione: 128 con 32 GB, 64 con 24, 32 con 16, 16 sotto.")]
    public void Esperti_in_RAM_come_l_installazione()
    {
        using var installation = new Installation();
        foreach (var (gigabytes, expected) in ((int, string)[])[(64, "128"), (32, "128"), (30, "128"), (24, "64"), (22, "64"), (16, "32"), (14, "32"), (8, "16")])
        {
            Assert.AreEqual(expected, new ModelCatalog(installation.Paths, installation.Options, () => gigabytes * Gigabyte).DefaultCap("medgemma-2-26b"), $"{gigabytes} GB");
        }

        Assert.AreEqual("", new ModelCatalog(installation.Paths, installation.Options, () => 64 * Gigabyte).DefaultCap("medgemma-2-e4b"));
    }

    [TestMethod]
    [Description("FR-212: un modello che non c'è, o un'installazione senza il suo file, si rifiutano con il motivo e niente cambia.")]
    public void Rifiuta_quel_che_non_si_puo_scegliere()
    {
        using var installation = new Installation();
        var catalog = new ModelCatalog(installation.Paths, installation.Options);
        var before = File.ReadAllText(installation.Paths.EngineConfigJson);

        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => catalog.Select("scaricato-a-meta")).Message, "non è nella cartella dei modelli");
        Assert.AreEqual(before, File.ReadAllText(installation.Paths.EngineConfigJson));

        File.WriteAllText(installation.Paths.EngineConfigJson, "{ rotto");
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => catalog.Select("medgemma-2-26b")).Message, "non è leggibile");
        Assert.AreEqual("medgemma-2-e4b", installation.Options.Model.ModelId);

        using var bare = new Installation(withConfig: false);
        var without = new ModelCatalog(bare.Paths, bare.Options);
        Assert.IsFalse(without.CanSelect);
        Assert.HasCount(2, without.List());
        StringAssert.Contains(Assert.ThrowsExactly<InvalidOperationException>(() => without.Select("medgemma-2-26b")).Message, "Manca medagent.json");
    }
}
