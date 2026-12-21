using System.Text.Json;
using MedAgent.Core.Agents;
using MedAgent.Core.Browser;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using MedAgent.Core.Works;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace MedAgent.Core.Tests;

/// <summary>Gli strumenti del browser senza browser: che cosa chiedono, che cosa rifiutano, dove agiscono.
/// Lo script dentro una pagina vera si prova in MedAgent.Desktop.Tests, con WebView2.</summary>
[TestClass]
public sealed class BrowserToolsTests
{
    private sealed class FakeHost : IBrowserHost
    {
        public Uri? Address { get; set; }

        public List<string> Opened { get; } = [];

        public List<JsonElement> Commands { get; } = [];

        public List<string> Notices { get; } = [];

        public string Page { get; set; } = """{"url":"https://portale.it/","host":"portale.it","title":"Portale","type":"text/html","lines":[],"items":[]}""";

        public string Result { get; set; } = """{"done":true}""";

        public Task OpenAsync(Uri address, CancellationToken cancellationToken = default)
        {
            Opened.Add(address.AbsoluteUri);
            Address = address;
            return Task.CompletedTask;
        }

        public Task<string> RunAsync(string script, CancellationToken cancellationToken = default)
        {
            var command = JsonDocument.Parse(script[(script.LastIndexOf("})(", StringComparison.Ordinal) + 3)..^1]).RootElement;
            switch (command.GetProperty("fai").GetString())
            {
                case "stato":
                    return Task.FromResult("""{"ready":true,"quiet":1000}""");
                case "guarda":
                    return Task.FromResult(Page);
                default:
                    Commands.Add(command);
                    return Task.FromResult(Result);
            }
        }

        public Task<IReadOnlyList<string>> TakeNoticesAsync(CancellationToken cancellationToken = default)
        {
            IReadOnlyList<string> notices = [.. Notices];
            Notices.Clear();
            return Task.FromResult(notices);
        }
    }

    private const string Form = """
        {"url":"https://portale.it/esami?chiave=segreta","host":"portale.it","title":"Esami","type":"text/html",
         "lines":["# Esami","[1] casella «Cognome»","[2] pulsante «Cerca»","[3] pulsante «Invia richiesta»","[4] collegamento «Guida»","[5] pulsante senza nome","[6] casella «Note»","[7] collegamento «Scrivici»"],
         "items":[
          {"id":1,"kind":"casella","name":"Cognome","names":"Cognome","destination":null,"enterNames":"Cerca","enterDestination":"https://portale.it/cerca","search":false},
          {"id":2,"kind":"pulsante","name":"Cerca","names":"Cerca","destination":"https://portale.it/cerca","enterNames":null,"enterDestination":null,"search":false},
          {"id":3,"kind":"pulsante","name":"Avanti","names":"Avanti / Invia richiesta","destination":null,"enterNames":null,"enterDestination":null,"search":false},
          {"id":4,"kind":"collegamento","name":"Guida","names":"Guida","destination":"https://altrove.com/guida","enterNames":null,"enterDestination":null,"search":false},
          {"id":5,"kind":"pulsante","name":"","names":"","destination":null,"enterNames":null,"enterDestination":null,"search":false},
          {"id":6,"kind":"casella","name":"Note","names":"Note","destination":null,"enterNames":"Firma e invia","enterDestination":"https://portale.it/firma","search":false},
          {"id":7,"kind":"collegamento","name":"Scrivici","names":"Scrivici","destination":"mailto:a@portale.it","enterNames":null,"enterDestination":null,"search":false}]}
        """;

    private static async Task<string> CallAsync(IReadOnlyList<AIFunction> tools, string name, Dictionary<string, object?> arguments) =>
        (await tools.Single(t => t.Name == name).InvokeAsync(new AIFunctionArguments(arguments)))?.ToString() ?? "";

    private static ActionTarget Target(IReadOnlyList<AIFunction> tools, string name, Dictionary<string, object?> arguments) =>
        ToolMetadata.GetTargeter(tools.Single(t => t.Name == name))!(arguments)!;

    [TestMethod]
    [Description("FR-323: si aprono solo pagine https, e http su questo PC; il resto è rifiutato prima di chiedere al medico.")]
    public async Task Apre_solo_indirizzi_sicuri()
    {
        var host = new FakeHost();
        var tools = new BrowserTools(host, 6000).Create();
        foreach (var bad in (string[])["", "http://sito.it", "file:///C:/dati.txt", "javascript:alert(1)", "about:blank", "ftp://sito.it", "data:text/html,x", "https://utente:chiave@sito.it", "edge://settings"])
        {
            var arguments = new Dictionary<string, object?> { ["url"] = bad };
            Assert.IsNotNull(Target(tools, BrowserTools.OpenTool, arguments).Refusal, bad);
            StringAssert.StartsWith(await CallAsync(tools, BrowserTools.OpenTool, arguments), "Errore:", bad);
        }

        Assert.IsEmpty(host.Opened);
        var good = new Dictionary<string, object?> { ["url"] = "www.Portale.it/accesso" };
        var target = Target(tools, BrowserTools.OpenTool, good);
        Assert.AreEqual((PlaceKind.Site, "www.portale.it"), (target.Places.Single().Kind, target.Places.Single().Name));
        Assert.IsFalse(target.IsSensitive);
        Assert.AreEqual(
            "Aprire nel browser https://www.portale.it/accesso", ToolMetadata.GetDescriber(tools.Single(t => t.Name == BrowserTools.OpenTool))!(good));
        StringAssert.StartsWith(await CallAsync(tools, BrowserTools.OpenTool, good), "Pagina: Portale — https://portale.it/");
        await CallAsync(tools, BrowserTools.OpenTool, new() { ["url"] = "http://localhost:8080/prova" });
        CollectionAssert.AreEqual((string[])["https://www.portale.it/accesso", "http://localhost:8080/prova"], host.Opened);
        CollectionAssert.AreEqual(
            (ToolRisk[])[ToolRisk.Unrestricted, ToolRisk.ReadOnly, ToolRisk.Unrestricted], tools.Select(ToolMetadata.GetRisk).ToArray());
    }

    [TestMethod]
    [Description("FR-310, FR-311, FR-323: dove agisce e se è delicato lo dice il controllo, con tutti i suoi nomi, la destinazione e il pulsante che Invio farebbe scattare.")]
    public async Task Dice_dove_agisce()
    {
        var host = new FakeHost { Page = Form, Address = new Uri("https://portale.it/esami?chiave=segreta") };
        var tools = new BrowserTools(host, 6000).Create();
        var look = await CallAsync(tools, BrowserTools.LookTool, []);
        StringAssert.StartsWith(look, "Pagina: Esami — https://portale.it/esami\n# Esami\n[1] casella «Cognome»");
        Assert.IsFalse(look.Contains("segreta", StringComparison.Ordinal), "la parte dopo il punto interrogativo può contenere chiavi");

        var work = new Work { Sites = ["portale.it"] };
        (bool Allowed, string Description) Act(int id, string action, string? text = null)
        {
            var arguments = new Dictionary<string, object?> { ["id"] = id, ["action"] = action, ["text"] = text };
            return (WorkAuthorization.Allows(work, Target(tools, BrowserTools.ActTool, arguments)),
                ToolMetadata.GetDescriber(tools.Single(t => t.Name == BrowserTools.ActTool))!(arguments));
        }

        Assert.AreEqual((true, "Scrivere \"Rossi\" in casella «Cognome», nella pagina portale.it"), Act(1, "type", "Rossi"));
        Assert.AreEqual((true, "Premere Invio in casella «Cognome», nella pagina portale.it"), Act(1, "enter"));
        Assert.AreEqual((true, "Clic su pulsante «Cerca», nella pagina portale.it"), Act(2, "click"));
        Assert.IsFalse(Act(3, "click").Allowed, "il nome nascosto dice «Invia richiesta»");
        Assert.AreEqual((false, "Clic su collegamento «Guida», nella pagina portale.it (porta a altrove.com)"), Act(4, "click"));
        Assert.IsFalse(Act(5, "click").Allowed, "un pulsante senza nome non si sa che cosa fa");
        Assert.IsTrue(Act(6, "type", "stabile").Allowed);
        Assert.IsFalse(Act(6, "enter").Allowed, "Invio farebbe scattare «Firma e invia»");
        Assert.IsFalse(Act(7, "click").Allowed, "apre un altro programma");

        // Il medico, o un reindirizzamento, ha cambiato sito dopo l'ultima occhiata.
        Assert.IsNull(Target(tools, BrowserTools.ActTool, new() { ["id"] = 2, ["action"] = "click" }).Refusal);
        host.Address = new Uri("https://altrove.com/");
        Assert.IsNotNull(Target(tools, BrowserTools.ActTool, new() { ["id"] = 2, ["action"] = "click" }).Refusal);
        Assert.IsFalse(Act(2, "click").Allowed);
    }

    [TestMethod]
    [Description("FR-320: lo script riceve il controllo com'era nella richiesta; i suoi rifiuti tornano in parole.")]
    public async Task Usa_un_controllo()
    {
        var host = new FakeHost { Page = Form, Address = new Uri("https://portale.it/esami") };
        var tools = new BrowserTools(host, 6000).Create();
        StringAssert.StartsWith(await CallAsync(tools, BrowserTools.ActTool, new() { ["id"] = 1, ["action"] = "click" }), "Errore: il controllo 1 non c'è");
        await CallAsync(tools, BrowserTools.LookTool, []);

        host.Result = """{"done":true,"value":"Rossi","same":true}""";
        Assert.AreEqual("Scritto in casella «Cognome».", await CallAsync(tools, BrowserTools.ActTool, new() { ["id"] = 1, ["action"] = "type", ["text"] = "Rossi" }));
        var command = host.Commands.Single();
        Assert.AreEqual("portale.it", command.GetProperty("host").GetString());
        Assert.AreEqual("Cognome", command.GetProperty("expected").GetProperty("names").GetString());

        host.Result = """{"done":true}""";
        host.Notices.Add("Scaricato: C:\\arrivo\\referto.pdf");
        StringAssert.StartsWith(
            await CallAsync(tools, BrowserTools.ActTool, new() { ["id"] = 2, ["action"] = "click" }),
            "Clic su pulsante «Cerca». Adesso:\nScaricato: C:\\arrivo\\referto.pdf\nPagina: Esami");

        foreach (var (result, message) in ((string, string)[])[
            ("""{"error":"changed"}""", "la pagina è cambiata"), ("""{"error":"covered","by":"Accetta i cookie"}""", "c'è una finestra: «Accetta i cookie»"),
            ("""{"error":"nochoice","choices":["M","F"]}""", "M; F"), ("null", "la pagina è cambiata")])
        {
            host.Result = result;
            var answer = await CallAsync(tools, BrowserTools.ActTool, new() { ["id"] = 2, ["action"] = "click" });
            StringAssert.StartsWith(answer, "Errore:");
            StringAssert.Contains(answer, message);
        }

        StringAssert.Contains(await CallAsync(tools, BrowserTools.ActTool, new() { ["id"] = 1, ["action"] = "type" }), "serve text");
        StringAssert.Contains(await CallAsync(tools, BrowserTools.ActTool, new() { ["id"] = 1, ["action"] = "balla" }), "non esiste");
    }

    [TestMethod]
    [Description("FR-320: una pagina lunga si mostra a parti che stanno nel contesto, senza spezzare le righe.")]
    public async Task Una_pagina_lunga_a_parti()
    {
        var lines = Enumerable.Range(0, 300).Select(i => $"riga numero {i}").ToList();
        var parts = ToolOutput.Split(lines, 1000);
        Assert.IsTrue(parts.All(part => part.Length <= 1000));
        CollectionAssert.AreEqual(lines, parts.SelectMany(part => part.Split('\n')).ToList());
        Assert.AreEqual("(vuota)", ToolOutput.Part([], 1, 1000, BrowserTools.LookTool, "(vuota)"));

        var host = new FakeHost
        {
            Address = new Uri("https://portale.it/"),
            Page = JsonSerializer.Serialize(new { url = "https://portale.it/", host = "portale.it", title = "", type = "text/html", lines, items = Array.Empty<object>() }),
        };
        var tools = new BrowserTools(host, 1000).Create();
        StringAssert.EndsWith(await CallAsync(tools, BrowserTools.LookTool, []), $"(parte 1 di {parts.Count}; il seguito con browser_look, part 2)");
        StringAssert.EndsWith(await CallAsync(tools, BrowserTools.LookTool, new() { ["part"] = 99 }), $"(parte {parts.Count} di {parts.Count})");
    }

    [TestMethod]
    [Description("FR-310, FR-320: in un lavoro il sito autorizzato si usa da solo; un controllo che non c'è torna al modello senza chiedere al medico.")]
    public async Task In_una_conversazione()
    {
        var host = new FakeHost { Page = Form };
        await using var home = new TestHome(services: services =>
        {
            services.AddSingleton<IBrowserHost>(host);
            services.AddSingleton<IToolSource, BrowserToolSource>();
        });
        home.Engine.ReplyToolCall("browser_open", """{"url":"https://portale.it/esami"}""")
            .ReplyToolCall("browser_act", """{"id":99,"action":"click"}""")
            .ReplyToolCall("browser_act", """{"id":2,"action":"click"}""")
            .ReplyText("Fatto.");
        var conversation = await home.NewConversationAsync();

        var events = await conversation.SendAsync("apri il portale").CollectAsync();
        Assert.AreEqual("Aprire nel browser https://portale.it/esami", conversation.PendingApproval!.Summary);
        Assert.AreEqual("portale.it", conversation.PendingApproval.Target!.Places.Single().Name);
        Assert.IsFalse(conversation.PendingApproval.CanAlwaysAllow);
        Assert.AreEqual(TurnOutcome.AwaitingApproval, events.Outcome());

        await conversation.ResolveApprovalAsync(ApprovalDecision.AllowOnce).CollectAsync();
        Assert.AreEqual("Clic su pulsante «Cerca», nella pagina portale.it", conversation.PendingApproval?.Summary, "il controllo 99 non arriva al medico");
        StringAssert.Contains(home.Engine.LastMessages()[^1].Content, "il controllo 99 non c'è");
        var done = await conversation.ResolveApprovalAsync(ApprovalDecision.AllowOnce).CollectAsync();
        Assert.AreEqual("Fatto.", done.Text());
        Assert.HasCount(1, host.Commands);

        home.Options.Tools.Browser = false;
        home.Engine.ReplyText("Ciao.");
        await (await home.NewConversationAsync()).SendAsync("ciao").CollectAsync();
        Assert.IsFalse(home.Engine.Requests[^1].GetProperty("tools").GetRawText().Contains("browser_open", StringComparison.Ordinal));
    }
}
