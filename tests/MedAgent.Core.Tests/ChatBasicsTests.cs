using MedAgent.Core.Agents;

namespace MedAgent.Core.Tests;

/// <summary>Funzione 002, blocco A: rifare, modificare, cercare, esportare.</summary>
[TestClass]
public sealed class ChatBasicsTests
{
    [TestMethod]
    [Description("FR-204: Rifai toglie l'ultima risposta con i suoi strumenti e richiama il modello sulla stessa domanda.")]
    public async Task Rifai_sostituisce_l_ultima_risposta()
    {
        await using var home = new TestHome();
        var file = home.WriteFile("esami.txt", "Glicemia 98");
        home.Engine.ReplyText("Buongiorno.")
            .ReplyToolCall("read_document", System.Text.Json.JsonSerializer.Serialize(new { path = file })).ReplyText("Risposta da rifare.")
            .ReplyText("Risposta nuova.");
        var conversation = await home.NewConversationAsync();
        await conversation.SendAsync("ciao").CollectAsync();
        await conversation.SendAsync("com'è la glicemia?").CollectAsync();

        var events = await conversation.RegenerateAsync().CollectAsync();

        Assert.AreEqual("Risposta nuova.", events.Text());
        CollectionAssert.AreEqual(
            (string[])["system", "user", "assistant", "user"], home.Engine.LastMessages().Select(m => m.Role).ToArray(),
            "il modello rivede la domanda, non la risposta tolta né il suo strumento");
        var transcript = conversation.GetTranscript();
        CollectionAssert.AreEqual(
            (string[])["ciao", "Buongiorno.", "com'è la glicemia?", "Risposta nuova."], transcript.Select(i => i.Text).ToArray());

        var resumed = await home.Conversations.ResumeAsync(conversation.SessionId);
        Assert.AreEqual("Risposta nuova.", resumed!.GetTranscript()[^1].Text, "la conversazione salvata è quella rifatta");
    }

    [TestMethod]
    [Description("FR-211: dopo una risposta si sa quanti token ha scritto il modello, sommando le chiamate del turno.")]
    public async Task Misura_i_token_scritti()
    {
        await using var home = new TestHome();
        var file = home.WriteFile("a.txt", "x");
        home.Engine.ReplyToolCall("read_document", System.Text.Json.JsonSerializer.Serialize(new { path = file })).ReplyText("Fatto.", completionTokens: 35);
        var conversation = await home.NewConversationAsync();

        var events = await conversation.SendAsync("leggi").CollectAsync();

        var statistics = events.OfType<TurnMeasured>().Single().Statistics;
        Assert.AreEqual(20 + 35, statistics.OutputTokens);
        Assert.IsGreaterThan(TimeSpan.Zero, statistics.ModelTime);
        Assert.IsGreaterThan(0, statistics.TokensPerSecond);
        Assert.AreEqual(0, new TurnStatistics(10, TimeSpan.Zero).TokensPerSecond);
    }

    [TestMethod]
    [Description("FR-205: Modifica sostituisce l'ultimo messaggio e la sua risposta; se era il primo, cambia anche il titolo.")]
    public async Task Modifica_sostituisce_l_ultimo_messaggio()
    {
        await using var home = new TestHome();
        home.Engine.ReplyText("Prima risposta.").ReplyText("Risposta alla domanda sbagliata.").ReplyText("Risposta giusta.").ReplyText("Da capo.");
        var conversation = await home.NewConversationAsync();
        await conversation.SendAsync("prima domanda").CollectAsync();
        await conversation.SendAsync("domanda sbaliata").CollectAsync();

        await conversation.EditLastAsync("domanda giusta").CollectAsync();

        CollectionAssert.AreEqual(
            (string[])["prima domanda", "Prima risposta.", "domanda giusta", "Risposta giusta."],
            conversation.GetTranscript().Select(i => i.Text).ToArray());
        Assert.IsFalse(home.Engine.Requests[^1].GetRawText().Contains("sbaliata", StringComparison.Ordinal));
        Assert.AreEqual("prima domanda", conversation.Title);

        await conversation.EditLastAsync("un'altra").CollectAsync();
        await conversation.EditLastAsync("tutta un'altra conversazione").CollectAsync();
        Assert.AreEqual("prima domanda", conversation.Title, "il titolo resta finché c'è il primo messaggio");

        var single = await home.NewConversationAsync();
        home.Engine.ReplyText("Uno.").ReplyText("Due.");
        await single.SendAsync("titolo vecchio").CollectAsync();
        await single.EditLastAsync("titolo nuovo").CollectAsync();
        Assert.AreEqual("titolo nuovo", single.Title);
        Assert.HasCount(2, single.GetTranscript());
    }

    [TestMethod]
    [Description("FR-206: la ricerca trova le parole nei titoli e nei messaggi, tutte, senza badare a maiuscole; non nel ragionamento né nel contesto del turno.")]
    public async Task Cerca_nelle_conversazioni()
    {
        await using var home = new TestHome();
        home.Engine.ReplyText("La creatinina della signora Bianchi è 2,31 mg/dL.", reasoning: "Rifletto sulla nefropatia.")
            .ReplyText("Il signor Rossi ha la pressione alta.");
        var first = await home.NewConversationAsync();
        await first.SendAsync("Esami di Bianchi").CollectAsync();
        var second = await home.NewConversationAsync();
        await second.SendAsync("Com'è la pressione?").CollectAsync();

        async Task<string[]> Search(string query) => [.. (await home.Sessions.SearchAsync(query)).Select(s => s.Id)];

        CollectionAssert.AreEqual((string[])[first.SessionId], await Search("creatinina"), "nel testo della risposta");
        CollectionAssert.AreEqual((string[])[first.SessionId], await Search("BIANCHI esami"), "nel titolo e nel messaggio, maiuscole comprese");
        CollectionAssert.AreEqual((string[])[second.SessionId], await Search("pressione rossi"));
        CollectionAssert.AreEqual((string[])[first.SessionId], await Search("è 2,31"), "accenti e virgole");
        Assert.IsEmpty(await Search("creatinina rossi"), "tutte le parole devono comparire nella stessa conversazione");
        Assert.IsEmpty(await Search("nefropatia"), "il ragionamento non si cerca");
        Assert.IsEmpty(await Search("turn-context"), "il contesto del turno non si cerca");
        Assert.HasCount(2, await Search("   "));
    }

    [TestMethod]
    [Description("FR-207: l'esportazione ha titolo, messaggi e strumenti con il risultato; non il ragionamento.")]
    public async Task Esporta_in_Markdown()
    {
        await using var home = new TestHome();
        var file = home.WriteFile("esami.txt", "Glicemia 98 mg/dL");
        home.Engine.ReplyToolCall("read_document", System.Text.Json.JsonSerializer.Serialize(new { path = file }), reasoning: "Pensiero privato.")
            .ReplyText("La glicemia è **98 mg/dL**.");
        var conversation = await home.NewConversationAsync();
        await conversation.SendAsync("Com'è la glicemia?").CollectAsync();

        var markdown = ConversationExporter.ToMarkdown(conversation.Title, new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero), conversation.GetTranscript());

        StringAssert.StartsWith(markdown, "# Com'è la glicemia?");
        StringAssert.Contains(markdown, "## Medico");
        StringAssert.Contains(markdown, "## MedAgent");
        StringAssert.Contains(markdown, "La glicemia è **98 mg/dL**.");
        StringAssert.Contains(markdown, "> **Leggi un documento**: `" + file + "`");
        StringAssert.Contains(markdown, "Glicemia 98 mg/dL");
        Assert.IsFalse(markdown.Contains("Pensiero privato", StringComparison.Ordinal));
        Assert.IsFalse(markdown.Contains("turn-context", StringComparison.Ordinal));
    }
}
