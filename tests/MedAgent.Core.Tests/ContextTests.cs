using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Context;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace MedAgent.Core.Tests;

[TestClass]
public sealed class ContextTests
{
    /// <summary>Uno strumento finto che mostra ogni volta la stessa finestra, con i controlli numerati.</summary>
    private sealed class FakeScreen : IToolSource
    {
        private int _shown;

        public string Name => "schermo";

        public bool IsEnabled => true;

        public string? Instructions => null;

        public string? DisabledNote => null;

        public IReadOnlyList<AIFunction> CreateTools() =>
        [
            AIFunctionFactory.Create(
                (string window) => $"{ToolOutput.WindowHeader(window)}\n[1] Pulsante \"Vista {++_shown}\"\n[2] Casella \"{new string('x', 3000)}\"",
                new AIFunctionFactoryOptions { Name = "guarda", AdditionalProperties = ToolMetadata.ForRisk(ToolRisk.ReadOnly) }),
        ];
    }

    private static List<ChatMessage> Conversation(params (string Name, string Result)[] calls)
    {
        List<ChatMessage> messages = [new(ChatRole.User, "Vecchia domanda"), new(ChatRole.Assistant, "Vecchia risposta"), new(ChatRole.User, "Scrivi la glicemia di Rossi")];
        foreach (var (i, (name, result)) in calls.Index())
        {
            messages.Add(new ChatMessage(ChatRole.Assistant, [new FunctionCallContent($"c{i}", name, new Dictionary<string, object?>())]));
            messages.Add(new ChatMessage(ChatRole.Tool, [new FunctionResultContent($"c{i}", result)]));
        }

        return messages;
    }

    private static string Window(string title, int size) => $"Clic. Adesso:\n{ToolOutput.WindowHeader(title)}\n  [7] Pulsante \"Salva\"\n{new string('x', size)}";

    private static async Task<List<string>> ShrinkAsync(int context, List<ChatMessage> messages)
    {
        var compaction = new ContextCompaction(new ModelOptions { ContextTokens = context, MaxOutputTokens = 512 }, new AgentOptions());
        var shrunk = await compaction.ShrinkAsync(messages, CancellationToken.None);
        return [.. shrunk.SelectMany(m => m.Contents).Select(c => c switch
        {
            TextContent text => text.Text,
            FunctionResultContent result => Transcript.ResultText(result),
            FunctionCallContent call => call.Name,
            _ => "?",
        })];
    }

    [TestMethod]
    [Description("FR-341: c'è posto per tutto: cambiano solo le viste superate, che perdono i numeri dei controlli.")]
    public async Task I_numeri_valgono_solo_nell_ultima_vista()
    {
        var seen = await ShrinkAsync(100_000, Conversation(
            ("desktop_look", Window("Cartella", 10)), ("browser_look", "Pagina: Esami — https://lab.it/\n[3] pulsante «Apri»"), ("desktop_act", Window("Cartella", 10)), ("shell", "[1] non è una vista")));
        Assert.HasCount(3 + 8, seen);
        StringAssert.Contains(seen[4], "- Pulsante \"Salva\"");
        StringAssert.Contains(seen[6], "[3] pulsante", "la vista del browser è ancora l'ultima");
        StringAssert.Contains(seen[8], "[7] Pulsante \"Salva\"");
        Assert.AreEqual("[1] non è una vista", seen[10]);
    }

    [TestMethod]
    [Description("FR-344: senza posto si accorciano prima le viste superate, poi i risultati vecchi; le chiamate restano chiamate e l'ultima richiesta non si perde mai.")]
    public async Task Fa_posto_senza_perdere_la_richiesta()
    {
        var calls = Enumerable.Range(0, 12).Select(i => i == 0
            ? ("browser_open", $"Pagina: Esami — https://lab.it/\nEmoglobina 12,4\n{new string('x', 1500)}")
            : ("desktop_act", Window("Cartella", 1500))).ToArray();
        var seen = await ShrinkAsync(8192, Conversation(calls));
        CollectionAssert.Contains(seen, "Scrivi la glicemia di Rossi");
        StringAssert.Contains(string.Join('\n', seen), "Emoglobina 12,4", "l'ultima pagina web resta intera");
        Assert.IsGreaterThan(1500, seen[^1].Length, "l'ultima finestra resta intera");
        StringAssert.Contains(string.Join('\n', seen), "conta la vista più nuova");
        Assert.DoesNotContain("Tool Calls", string.Join('\n', seen));
        Assert.IsLessThan(7000, seen.Sum(s => s.Length));

        var tight = await ShrinkAsync(2048, Conversation(calls));
        CollectionAssert.Contains(tight, "Scrivi la glicemia di Rossi");
        CollectionAssert.DoesNotContain(tight, "Vecchia domanda");
    }

    [TestMethod]
    [Description("FR-344: il posto si fa anche in mezzo a un turno, tra uno strumento e l'altro, senza aspettare l'errore del motore.")]
    public async Task Fa_posto_anche_in_mezzo_a_un_turno()
    {
        await using var home = new TestHome(services: services => services.AddSingleton<IToolSource>(new FakeScreen()));
        for (var i = 0; i < 9; i++)
        {
            home.Engine.ReplyToolCall("guarda", """{"window":"Cartella"}""");
        }

        home.Engine.ReplyText("Visto.");
        var conversation = await home.Conversations.CreateAsync();
        await foreach (var _ in conversation.SendAsync("Guarda nove volte"))
        {
        }

        Assert.AreEqual(0, home.Engine.RepliesLeft);
        var last = home.Engine.LastMessages();
        Assert.IsTrue(last.Any(m => m.Role == "user" && m.Content.Contains("Guarda nove volte", StringComparison.Ordinal)));
        StringAssert.Contains(last[^1].Content, "[1] Pulsante \"Vista 9\"");
        Assert.IsLessThan(20_000, last.Sum(m => m.Content.Length));
        Assert.HasCount(9, conversation.GetTranscript().Where(item => item.Result?.Contains("[1] Pulsante", StringComparison.Ordinal) == true).ToList());
    }

    [TestMethod]
    [Description("FR-342: la stessa azione, se non ha cambiato niente, non si ripete.")]
    public void Non_ripete_un_azione_inutile()
    {
        var same = new SameAction();
        Assert.IsNull(same.Refuse("clic"));
        Assert.IsTrue(same.Happened("clic", isUnchanged: false));
        Assert.IsNull(same.Refuse("clic"), "ha cambiato qualcosa: si può rifare");
        Assert.IsFalse(same.Happened("clic", isUnchanged: true));
        StringAssert.StartsWith(same.Refuse("clic"), "Errore:");
        Assert.IsNull(same.Refuse("doppio clic"));
    }
}
