using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Extensions;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using Microsoft.Extensions.DependencyInjection;

namespace MedAgent.Core.Tests;

[TestClass]
public sealed class ExtensionTests
{
    private static string? Python()
    {
        foreach (var name in (string[])["python3", "python"])
        {
            foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            {
                var candidate = Path.Combine(directory, name + (OperatingSystem.IsWindows() ? ".exe" : ""));
                // In WindowsApps c'è un collegamento al Microsoft Store che si chiama python ma non lo è.
                if (File.Exists(candidate) && !candidate.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    private static ExtensionOptions Server(string python) => new()
    {
        Name = "Agenda Studio",
        Command = python,
        Arguments = [Path.Combine(AppContext.BaseDirectory, "Dati", "server_mcp.py")],
        Environment = new Dictionary<string, string> { ["PATH"] = "/cattivo", ["PROVA"] = "passata" },
        TimeoutSeconds = 20,
    };

    [TestMethod]
    [Description("FR-071: il nome pubblico ha il prefisso dell'estensione e solo caratteri validi, al più 64.")]
    public void Compone_il_nome_degli_strumenti()
    {
        Assert.AreEqual("agenda_studio__scrivi_nota_", ExtensionManager.ToolName("Agenda Studio", "scrivi nota!"));
        Assert.AreEqual("windows__click", ExtensionManager.ToolName("windows", "click"));
        Assert.AreEqual(64, ExtensionManager.ToolName("windows", new string('x', 100)).Length);
    }

    [TestMethod]
    [Description("S7; FR-070 … FR-073, FR-021: un server MCP locale dà i suoi strumenti con prefisso e rischio; PATH non si può impostare; un'estensione che non parte non ferma l'agente.")]
    public async Task Collega_un_server_MCP_locale()
    {
        if (Python() is not { } python)
        {
            Assert.Inconclusive("Serve Python per il server MCP di prova.");
            return;
        }

        var options = new MedAgentOptions { Extensions = [Server(python), new ExtensionOptions { Name = "rotta", Command = "/comando/che/non/esiste" }, new ExtensionOptions { Name = "spenta", Command = python, Enabled = false }] };
        await using var manager = new ExtensionManager(options);

        await manager.StartAsync();
        await manager.StartAsync();

        CollectionAssert.AreEqual((string[])["rotta"], manager.Failures.ToArray());
        CollectionAssert.AreEqual((string[])["agenda_studio__leggi_agenda", "agenda_studio__scrivi_nota_"], manager.Tools.Select(t => t.Name).ToArray());
        Assert.AreEqual(ToolRisk.ReadOnly, ToolMetadata.GetRisk(manager.Tools[0]));
        Assert.AreEqual(ToolRisk.Write, ToolMetadata.GetRisk(manager.Tools[1]), "senza readOnlyHint uno strumento è una modifica");
        Assert.AreEqual("Usa leggi_agenda per l'agenda.", manager.Instructions["Agenda Studio"]);

        var agenda = (await manager.Tools[0].InvokeAsync())?.ToString();
        StringAssert.Contains(agenda, "09:00 Rossi");
        StringAssert.Contains(agenda, "PATH=intatto");
        StringAssert.Contains(agenda, "PROVA=passata");
        StringAssert.Contains(agenda, "TELEMETRIA=false", "un'estensione parte con la telemetria spenta");
        StringAssert.Contains(agenda, "PROXY=http://127.0.0.1:9", "a rete spenta un'estensione non esce dal PC");
        CollectionAssert.AreEqual(
            (ExtensionStatus[])[new("Agenda Studio", true, 2), new("rotta", false, 0)], manager.Status.ToArray());
    }

    [TestMethod]
    [Description("FR-220, FR-221: le estensioni salvate si rileggono; dopo una modifica ripartono alla conversazione successiva; con AlwaysAsk gli strumenti che non sono di sola lettura non si autorizzano per sempre.")]
    public async Task Salva_e_riavvia_le_estensioni()
    {
        if (Python() is not { } python)
        {
            Assert.Inconclusive("Serve Python per il server MCP di prova.");
            return;
        }

        var paths = new AppPaths(Directory.CreateTempSubdirectory("medagent-estensioni-").FullName);
        var options = new MedAgentOptions();
        var writer = new SettingsWriter(paths, options);
        await using var manager = new ExtensionManager(options);
        await manager.StartAsync();
        Assert.IsEmpty(manager.Tools);

        var server = Server(python);
        server.AlwaysAsk = true;
        writer.SetExtensions([server, ExtensionOptions.DesktopControl()]);
        manager.RequestRestart();
        await manager.StartAsync();

        Assert.HasCount(2, manager.Tools);
        Assert.AreEqual(ToolRisk.ReadOnly, ToolMetadata.GetRisk(manager.Tools[0]));
        Assert.AreEqual(ToolRisk.Unrestricted, ToolMetadata.GetRisk(manager.Tools[1]));
        Assert.IsFalse(PermissionPolicy.CanAlwaysAllow(ToolMetadata.GetRisk(manager.Tools[1]), []));
        CollectionAssert.AreEqual((string[])["desktop"], manager.Failures.ToArray(), "Windows-MCP qui non è installato");

        var reloaded = MedAgentConfiguration.Load(paths);
        Assert.HasCount(2, reloaded.Extensions);
        Assert.AreEqual("Agenda Studio", reloaded.Extensions[0].Name);
        Assert.IsTrue(reloaded.Extensions[0].AlwaysAsk);
        Assert.AreEqual("passata", reloaded.Extensions[0].Environment["PROVA"]);
        CollectionAssert.AreEqual(server.Arguments.ToArray(), reloaded.Extensions[0].Arguments.ToArray());
        var desktop = reloaded.Extensions[1];
        Assert.AreEqual(("desktop", "windows-mcp", true, "false"), (desktop.Name, desktop.Command, desktop.AlwaysAsk, desktop.Environment["ANONYMIZED_TELEMETRY"]));

        writer.SetExtensions([]);
        manager.RequestRestart();
        await manager.StartAsync();
        Assert.IsEmpty(manager.Tools);
        Assert.IsEmpty(MedAgentConfiguration.Load(paths).Extensions);
    }

    private sealed class FakeSource(bool enabled) : IToolSource
    {
        public string Name => "desktop";

        public bool IsEnabled => enabled;

        public string? Instructions => "Per usare un programma guarda prima la finestra.";

        public string? DisabledNote => "Il controllo del desktop è spento: dillo al medico.";

        public List<string> Done { get; } = [];

        public IReadOnlyList<Microsoft.Extensions.AI.AIFunction> CreateTools() =>
        [
            Microsoft.Extensions.AI.AIFunctionFactory.Create(
                (int id) =>
                {
                    Done.Add("clic " + id);
                    return "Fatto.";
                },
                new Microsoft.Extensions.AI.AIFunctionFactoryOptions
                {
                    Name = "desktop_act",
                    Description = "Usa un controllo.",
                    AdditionalProperties = ToolMetadata.ForRisk(ToolRisk.Unrestricted, arguments => $"Clic su: Pulsante \"Salva\" (controllo {arguments["id"]})"),
                }),
        ];
    }

    [TestMethod]
    [Description("FR-221, FR-026: gli strumenti di una parte del programma entrano nella conversazione con le loro istruzioni; la conferma dice in parole che cosa verrà fatto; spenti, il modello sa dirlo al medico.")]
    public async Task Strumenti_aggiunti_dal_programma()
    {
        var source = new FakeSource(enabled: true);
        await using var home = new TestHome(services: services => services.AddSingleton<IToolSource>(source));
        home.Engine.ReplyToolCall("desktop_act", "{\"id\":12}").ReplyText("Salvato.");
        var conversation = await home.NewConversationAsync();

        var asked = await conversation.SendAsync("salva").CollectAsync();

        var request = asked.OfType<ApprovalRequested>().Single().Request;
        Assert.AreEqual("Clic su: Pulsante \"Salva\" (controllo 12)", request.Summary);
        Assert.IsFalse(request.CanAlwaysAllow);
        Assert.IsEmpty(source.Done, "senza conferma niente clic");
        StringAssert.Contains(home.Engine.LastMessages()[0].Content, "## desktop\n\nPer usare un programma guarda prima la finestra.");
        Assert.AreEqual(5, home.Engine.Requests[^1].GetProperty("tools").GetArrayLength());
        await conversation.ResolveApprovalAsync(ApprovalDecision.AllowOnce).CollectAsync();
        CollectionAssert.AreEqual((string[])["clic 12"], source.Done.ToArray());

        await using var off = new TestHome(services: services => services.AddSingleton<IToolSource>(new FakeSource(enabled: false)));
        off.Engine.ReplyText("Non posso: è spento.");
        await (await off.NewConversationAsync()).SendAsync("salva").CollectAsync();
        Assert.AreEqual(4, off.Engine.Requests[^1].GetProperty("tools").GetArrayLength());
        StringAssert.Contains(off.Engine.LastMessages()[0].Content, "Il controllo del desktop è spento: dillo al medico.");
    }

    [TestMethod]
    [Description("FR-073: se un'estensione non parte, la conversazione lo dice una volta e l'agente lavora senza.")]
    public async Task Un_estensione_che_non_parte_e_segnalata()
    {
        await using var home = new TestHome(options => options.Extensions.Add(new ExtensionOptions { Name = "rotta", Command = "/comando/che/non/esiste" }));
        home.Engine.ReplyText("Eccomi.").ReplyText("Ancora qui.");
        var conversation = await home.NewConversationAsync();

        var first = await conversation.SendAsync("ciao").CollectAsync();
        var second = await conversation.SendAsync("ci sei?").CollectAsync();

        Assert.AreEqual("Eccomi.", first.Text());
        StringAssert.Contains(first.OfType<Notice>().Single().Message, "\"rotta\" non è partita");
        Assert.IsEmpty(second.OfType<Notice>());
    }

    [TestMethod]
    [Description("S7; FR-014, FR-021: in una conversazione lo strumento di sola lettura dell'estensione passa, l'altro chiede; le istruzioni dell'estensione sono nel prompt.")]
    public async Task Usa_un_estensione_in_una_conversazione()
    {
        if (Python() is not { } python)
        {
            Assert.Inconclusive("Serve Python per il server MCP di prova.");
            return;
        }

        await using var home = new TestHome(options => options.Extensions.Add(Server(python)));
        home.Engine.ReplyToolCall("agenda_studio__leggi_agenda", "{}").ReplyToolCall("agenda_studio__scrivi_nota_", "{\"testo\":\"richiamare Rossi\"}");
        var conversation = await home.NewConversationAsync();

        var events = await conversation.SendAsync("Chi c'è oggi? Segna di richiamare Rossi.").CollectAsync();

        StringAssert.Contains(events.OfType<ToolCompleted>().Single().Result, "09:30 Bianchi");
        var request = events.OfType<ApprovalRequested>().Single().Request;
        Assert.AreEqual("agenda_studio__scrivi_nota_", request.ToolName);
        Assert.AreEqual(ToolRisk.Write, request.Risk);
        StringAssert.Contains(request.Summary, "richiamare Rossi");
        StringAssert.Contains(home.Engine.LastMessages()[0].Content, "## Agenda Studio\n\nUsa leggi_agenda per l'agenda.");

        home.Engine.ReplyText("Fatto.");
        var done = await conversation.ResolveApprovalAsync(ApprovalDecision.AllowOnce).CollectAsync();
        Assert.AreEqual("nota scritta: richiamare Rossi", done.OfType<ToolCompleted>().Single().Result);
    }
}
