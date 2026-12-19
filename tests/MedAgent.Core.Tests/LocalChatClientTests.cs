using System.Text.Json;
using MedAgent.Core.Configuration;
using MedAgent.Core.Models;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Tests;

[TestClass]
public sealed class LocalChatClientTests
{
    private static LocalChatClient Client(FakeEngine engine, int maxRetries = 2) =>
        new(new ModelOptions { Port = engine.Port, MaxRetries = maxRetries }) { RetryDelay = TimeSpan.Zero };

    private static async Task<List<ChatResponseUpdate>> StreamAsync(LocalChatClient client, params ChatMessage[] messages)
    {
        var updates = new List<ChatResponseUpdate>();
        await foreach (var update in client.GetStreamingResponseAsync(messages))
        {
            updates.Add(update);
        }

        return updates;
    }

    [TestMethod]
    [Description("FR-001: un indirizzo che non è di loopback ferma il client prima di ogni connessione.")]
    public void Rifiuta_un_indirizzo_non_locale()
    {
        foreach (var host in (string[])["example.com", "192.168.1.10", "10.0.0.1", "0.0.0.0", ""])
        {
            Assert.ThrowsExactly<InvalidOperationException>(() => new LocalChatClient(new ModelOptions { Host = host }), host);
        }

        foreach (var host in (string[])["127.0.0.1", "localhost", "127.0.0.5", "::1"])
        {
            Assert.IsTrue(LoopbackGuard.IsLoopback(host), host);
        }
    }

    [TestMethod]
    [Description("FR-002, FR-004: testo e ragionamento arrivano separati, anche con <think> spezzato tra due pezzi; l'uso dei token è letto.")]
    public async Task Separa_il_ragionamento_dalla_risposta()
    {
        await using var engine = new FakeEngine();
        engine.ReplyChunks(
        [
            FakeEngine.Delta(new { reasoning_content = "Devo leggere. " }),
            FakeEngine.Delta(new { content = "<thi" }),
            FakeEngine.Delta(new { content = "nk>ancora un pensiero</th" }),
            FakeEngine.Delta(new { content = "ink>Il valore è " }),
            FakeEngine.Delta(new { content = "11,2 g/dL." }),
        ], promptTokens: 321, completionTokens: 12);
        using var client = Client(engine);

        var updates = await StreamAsync(client, new ChatMessage(ChatRole.User, "ciao"));

        var text = string.Concat(updates.SelectMany(u => u.Contents).OfType<TextContent>().Select(c => c.Text));
        var reasoning = string.Concat(updates.SelectMany(u => u.Contents).OfType<TextReasoningContent>().Select(c => c.Text));
        Assert.AreEqual("Il valore è 11,2 g/dL.", text);
        Assert.AreEqual("Devo leggere. ancora un pensiero", reasoning);
        var usage = updates.SelectMany(u => u.Contents).OfType<UsageContent>().Single().Details;
        Assert.AreEqual(333, usage.TotalTokenCount);
        Assert.AreEqual(ChatFinishReason.Stop, updates[^1].FinishReason);
    }

    [TestMethod]
    [Description("FR-002, FR-006, FR-035: la richiesta chiede l'uso dei token, ha il limite di token, gli strumenti in ordine di nome e non rimanda il ragionamento.")]
    public async Task Scrive_la_richiesta_nel_formato_del_motore()
    {
        await using var engine = new FakeEngine();
        engine.ReplyText("ok");
        using var client = Client(engine);
        var options = new ChatOptions
        {
            Instructions = "ISTRUZIONI",
            Tools = [AIFunctionFactory.Create((string path) => path, "zeta", "ultimo"), AIFunctionFactory.Create((string path) => path, "alfa", "primo")],
        };
        ChatMessage[] messages =
        [
            new(ChatRole.User, "prima domanda"),
            new(ChatRole.Assistant, [new TextReasoningContent("pensiero segreto"), new TextContent("prima risposta")]),
            new(ChatRole.User, "seconda domanda"),
        ];

        await client.GetResponseAsync(messages, options);

        var request = engine.Requests.Single();
        Assert.IsTrue(request.GetProperty("stream").GetBoolean());
        Assert.IsTrue(request.GetProperty("stream_options").GetProperty("include_usage").GetBoolean());
        Assert.AreEqual(2048, request.GetProperty("max_tokens").GetInt32());
        Assert.IsFalse(request.TryGetProperty("temperature", out _));
        CollectionAssert.AreEqual(
            (string[])["alfa", "zeta"],
            request.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("function").GetProperty("name").GetString()).ToArray());
        CollectionAssert.AreEqual(
            ((string, string)[])[("system", "ISTRUZIONI"), ("user", "prima domanda"), ("assistant", "prima risposta"), ("user", "seconda domanda")],
            engine.LastMessages().ToArray());
        Assert.IsFalse(request.GetRawText().Contains("pensiero segreto", StringComparison.Ordinal));
    }

    [TestMethod]
    [Description("FR-003: argomenti vuoti, in un blocco di codice o codificati due volte si leggono; il prefisso functions. sparisce; il resto è un errore per il modello.")]
    [DataRow("", "{}", null)]
    [DataRow("{\"path\":\"a.pdf\"}", "{\"path\":\"a.pdf\"}", null)]
    [DataRow("```json\n{\"path\":\"a.pdf\"}\n```", "{\"path\":\"a.pdf\"}", null)]
    [DataRow("\"{\\\"path\\\":\\\"a.pdf\\\"}\"", "{\"path\":\"a.pdf\"}", null)]
    [DataRow("{\"path\":", "{}", "JSON valido")]
    [DataRow("[1,2]", "{}", "oggetto JSON")]
    public async Task Ripara_gli_argomenti_degli_strumenti(string raw, string expected, string? error)
    {
        await using var engine = new FakeEngine();
        engine.ReplyToolCall("functions.read_document", raw);
        using var client = Client(engine);

        var updates = await StreamAsync(client, new ChatMessage(ChatRole.User, "leggi"));

        var call = updates.SelectMany(u => u.Contents).OfType<FunctionCallContent>().Single();
        Assert.AreEqual("read_document", call.Name);
        Assert.AreEqual(expected, JsonSerializer.Serialize(call.Arguments));
        Assert.AreEqual(ChatFinishReason.ToolCalls, updates[^1].FinishReason);
        if (error is null)
        {
            Assert.IsNull(call.Exception);
        }
        else
        {
            StringAssert.Contains(call.Exception?.Message, error);
        }
    }

    [TestMethod]
    [Description("FR-005: se il motore è spento si riprova il numero di volte configurato e poi l'errore dice che il modello non risponde.")]
    public async Task Motore_spento_dopo_i_tentativi()
    {
        using var client = new LocalChatClient(new ModelOptions { Port = FakeEngine.FreePort(), MaxRetries = 2 }) { RetryDelay = TimeSpan.Zero };

        var error = await Assert.ThrowsExactlyAsync<ModelException>(() => client.GetResponseAsync("ciao"));

        Assert.AreEqual(ModelErrorKind.Unreachable, error.Kind);
        StringAssert.Contains(error.Message, "spento");
    }

    [TestMethod]
    [Description("FR-005: un errore del server prima del primo token viene riprovato; un contesto superato no.")]
    public async Task Riprova_solo_gli_errori_transitori()
    {
        await using var engine = new FakeEngine();
        engine.ReplyError(503, "occupato").ReplyText("eccomi");
        using var client = Client(engine);

        var response = await client.GetResponseAsync("ciao");

        Assert.AreEqual("eccomi", response.Text);
        Assert.HasCount(2, engine.Requests);

        engine.ReplyError(400, "This request exceeds the context window.", "context_length_exceeded").ReplyText("non deve arrivare");
        var error = await Assert.ThrowsExactlyAsync<ModelException>(() => client.GetResponseAsync("ciao"));
        Assert.AreEqual(ModelErrorKind.ContextExceeded, error.Kind);
        Assert.HasCount(3, engine.Requests);
        Assert.AreEqual(1, engine.RepliesLeft);
    }

    [TestMethod]
    [Description("FR-005: un errore a metà risposta non viene riprovato e il testo già arrivato resta a chi ascolta.")]
    public async Task Errore_a_meta_risposta()
    {
        await using var engine = new FakeEngine();
        engine.ReplyChunks([FakeEngine.Delta(new { content = "inizio" }), "{\"error\":{\"message\":\"il motore si è fermato\",\"code\":null}}"]);
        using var client = Client(engine);
        var received = "";

        var error = await Assert.ThrowsExactlyAsync<ModelException>(async () =>
        {
            await foreach (var update in client.GetStreamingResponseAsync("ciao"))
            {
                received += update.Text;
            }
        });

        Assert.AreEqual(ModelErrorKind.ServerError, error.Kind);
        Assert.AreEqual("inizio", received);
        Assert.HasCount(1, engine.Requests);
    }

    [TestMethod]
    [Description("FR-011: una chiamata rimasta senza risultato e un risultato senza chiamata non vengono mandati al motore.")]
    public async Task Non_manda_chiamate_orfane()
    {
        await using var engine = new FakeEngine();
        engine.ReplyText("ok");
        using var client = Client(engine);
        ChatMessage[] messages =
        [
            new(ChatRole.User, "leggi"),
            new(ChatRole.Assistant, [new FunctionCallContent("c1", "read_document", new Dictionary<string, object?> { ["path"] = "a" })]),
            new(ChatRole.Tool, [new FunctionResultContent("c1", "testo")]),
            new(ChatRole.Assistant, [new FunctionCallContent("orfana", "read_document")]),
            new(ChatRole.Tool, [new FunctionResultContent("senza-chiamata", "boh")]),
            new(ChatRole.User, "e poi?"),
        ];

        await client.GetResponseAsync(messages);

        var roles = engine.Requests.Single().GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("role").GetString()).ToArray();
        CollectionAssert.AreEqual((string[])["user", "assistant", "tool", "user"], roles);
        Assert.IsFalse(engine.Requests.Single().GetRawText().Contains("orfana", StringComparison.Ordinal));
    }
}
