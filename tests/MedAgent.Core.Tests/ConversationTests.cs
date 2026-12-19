using MedAgent.Core.Agents;
using MedAgent.Core.Diagnostics;
using MedAgent.Core.Permissions;

namespace MedAgent.Core.Tests;

[TestClass]
public sealed class ConversationTests
{
    private static string Json(string name, string value) => System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string> { [name] = value });

    [TestMethod]
    [Description("S1; FR-010, FR-014, FR-030, FR-050: il documento è letto senza conferma, la risposta arriva man mano, il contesto del turno va al modello e non all'interfaccia, la sessione è salvata.")]
    public async Task Legge_un_documento_e_risponde()
    {
        await using var home = new TestHome();
        var file = home.WriteFile("lettera.txt", "Emoglobina 11,2 g/dL");
        home.Engine.ReplyToolCall("read_document", Json("path", file), reasoning: "Leggo il file.")
            .ReplyText("L'emoglobina è 11,2 g/dL.", reasoning: "Ho il valore.", promptTokens: 900, completionTokens: 30);
        var conversation = await home.NewConversationAsync();

        var events = await conversation.SendAsync($"Quanto vale l'emoglobina in {file}?").CollectAsync();

        Assert.AreEqual(TurnOutcome.Completed, events.Outcome());
        Assert.AreEqual("L'emoglobina è 11,2 g/dL.", events.Text());
        Assert.AreEqual("Leggo il file.Ho il valore.", events.Reasoning());
        Assert.IsEmpty(events.OfType<ApprovalRequested>());
        var tool = events.OfType<ToolCompleted>().Single();
        Assert.AreEqual("Emoglobina 11,2 g/dL", tool.Result);
        Assert.IsFalse(tool.IsError);
        Assert.AreEqual("Leggi un documento", events.OfType<ToolStarted>().Single().DisplayName);
        Assert.AreEqual(930, conversation.Usage.UsedTokens);

        // Il modello ha visto il risultato dello strumento e il contesto del turno.
        var seen = home.Engine.LastMessages();
        Assert.AreEqual("tool", seen[^1].Role);
        StringAssert.Contains(seen[1].Content, "<turn-context><current-time>");
        StringAssert.Contains(seen[1].Content, home.Work);
        StringAssert.StartsWith(seen[0].Content, "Sei MedAgent");

        // L'interfaccia no.
        var transcript = conversation.GetTranscript();
        Assert.IsFalse(transcript.Any(item => item.Text.Contains("turn-context", StringComparison.Ordinal)));
        CollectionAssert.AreEqual(
            (TranscriptKind[])[TranscriptKind.User, TranscriptKind.Reasoning, TranscriptKind.Tool, TranscriptKind.Reasoning, TranscriptKind.Assistant],
            transcript.Select(item => item.Kind).ToArray());
        Assert.AreEqual("Emoglobina 11,2 g/dL", transcript[2].Result);

        var saved = (await home.Sessions.ListAsync()).Single();
        Assert.AreEqual(conversation.SessionId, saved.Id);
        StringAssert.StartsWith(saved.Title, "Quanto vale l'emoglobina");
        Assert.AreEqual(930, saved.ContextTokens);
    }

    [TestMethod]
    [Description("S2; FR-022, FR-025, FR-026: un comando chiede conferma con il comando per intero e l'avviso di rischio; senza risposta non parte; con Consenti parte.")]
    public async Task Un_comando_aspetta_la_conferma()
    {
        await using var home = new TestHome();
        var marker = Path.Combine(home.Work, "fatto.txt");
        var command = OperatingSystem.IsWindows() ? $"echo si> \"{marker}\" & ping 127.0.0.1 -n 1" : $"echo si > '{marker}' && curl --version";
        home.Engine.ReplyToolCall("shell", Json("command", command));
        var conversation = await home.NewConversationAsync();

        var asked = await conversation.SendAsync("crea il file").CollectAsync();

        Assert.AreEqual(TurnOutcome.AwaitingApproval, asked.Outcome());
        var request = asked.OfType<ApprovalRequested>().Single().Request;
        Assert.AreSame(request, conversation.PendingApproval);
        Assert.AreEqual("shell", request.ToolName);
        Assert.AreEqual("Esegui un comando", request.DisplayName);
        Assert.AreEqual(command, request.Summary);
        Assert.AreEqual(ToolRisk.Unrestricted, request.Risk);
        Assert.IsFalse(request.CanAlwaysAllow, "la shell non si autorizza per sempre");
        Assert.IsTrue(request.Warnings.Any(w => w.Contains("rete", StringComparison.Ordinal)), "il comando usa la rete");
        Assert.IsFalse(File.Exists(marker), "senza conferma non parte niente");
        Assert.HasCount(1, home.Engine.Requests);

        home.Engine.ReplyText("Fatto.");
        var done = await conversation.ResolveApprovalAsync(ApprovalDecision.AllowOnce).CollectAsync();

        Assert.AreEqual(TurnOutcome.Completed, done.Outcome());
        Assert.IsTrue(File.Exists(marker));
        Assert.AreEqual("Fatto.", done.Text());
        Assert.IsNull(conversation.PendingApproval);
    }

    [TestMethod]
    [Description("S2; FR-011, FR-024: dopo un rifiuto il comando non parte e il modello riceve di non riprovare.")]
    public async Task Un_rifiuto_torna_al_modello()
    {
        await using var home = new TestHome();
        var marker = Path.Combine(home.Work, "non-deve-esistere.txt");
        home.Engine.ReplyToolCall("shell", Json("command", $"echo no > \"{marker}\""));
        var conversation = await home.NewConversationAsync();
        await conversation.SendAsync("prova").CollectAsync();

        home.Engine.ReplyText("Va bene, non lo faccio.");
        var events = await conversation.ResolveApprovalAsync(ApprovalDecision.Deny).CollectAsync();

        Assert.IsFalse(File.Exists(marker));
        Assert.AreEqual(TurnOutcome.Completed, events.Outcome());
        var refusal = home.Engine.LastMessages()[^1];
        Assert.AreEqual("tool", refusal.Role);
        StringAssert.Contains(refusal.Content, Texts.DeniedByUser);
        Assert.IsTrue(events.OfType<ToolCompleted>().Single().IsError);
    }

    [TestMethod]
    [Description("FR-011, FR-022: in uno stesso turno si può rispondere a più conferme di fila, sì e no, e ogni comando parte una volta sola.")]
    public async Task Piu_conferme_di_fila()
    {
        await using var home = new TestHome();
        string Marker(int i) => Path.Combine(home.Work, $"fatto{i}.txt");
        for (var i = 0; i < 4; i++)
        {
            home.Engine.ReplyToolCall("shell", Json("command", $"echo x >> \"{Marker(i)}\""));
        }

        home.Engine.ReplyText("Finito.");
        var conversation = await home.NewConversationAsync();
        var events = await conversation.SendAsync("quattro comandi").CollectAsync();
        for (var i = 0; i < 4; i++)
        {
            Assert.AreEqual(TurnOutcome.AwaitingApproval, events.Outcome());
            StringAssert.Contains(conversation.PendingApproval!.Summary, $"fatto{i}");
            events = await conversation.ResolveApprovalAsync(i == 2 ? ApprovalDecision.Deny : ApprovalDecision.AllowOnce).CollectAsync();
        }

        Assert.AreEqual("Finito.", events.Text());
        CollectionAssert.AreEqual((bool[])[true, true, false, true], Enumerable.Range(0, 4).Select(i => File.Exists(Marker(i))).ToArray());
        Assert.HasCount(1, File.ReadAllLines(Marker(0)));
        CollectionAssert.AreEqual(
            (string[])["system", "user", "assistant", "tool", "assistant", "tool", "assistant", "tool", "assistant", "tool"],
            home.Engine.LastMessages().Select(m => m.Role).ToArray());
        Assert.HasCount(4, conversation.GetTranscript().Where(i => i.Kind == TranscriptKind.Tool).ToList());
    }

    [TestMethod]
    [Description("FR-011, FR-022: due strumenti chiesti nella stessa risposta si confermano uno per volta.")]
    public async Task Due_strumenti_nella_stessa_risposta()
    {
        await using var home = new TestHome();
        string Marker(int i) => Path.Combine(home.Work, $"fatto{i}.txt");
        home.Engine.ReplyChunks(
            [
                .. Enumerable.Range(0, 2).Select(i => System.Text.Json.JsonSerializer.Serialize(new
                {
                    id = "chatcmpl-1",
                    choices = new[]
                    {
                        new
                        {
                            index = 0,
                            delta = new { tool_calls = new[] { new { index = i, id = $"c{i}", type = "function", function = new { name = "shell", arguments = Json("command", $"echo x >> \"{Marker(i)}\"") } } } },
                        },
                    },
                })),
            ],
            "tool_calls").ReplyToolCall("shell", Json("command", $"echo x >> \"{Marker(2)}\"")).ReplyText("Finito.");
        var conversation = await home.NewConversationAsync();
        var events = await conversation.SendAsync("due comandi insieme").CollectAsync();
        for (var i = 0; i < 3; i++)
        {
            Assert.AreEqual(TurnOutcome.AwaitingApproval, events.Outcome());
            events = await conversation.ResolveApprovalAsync(ApprovalDecision.AllowOnce).CollectAsync();
        }

        Assert.AreEqual("Finito.", events.Text());
        Assert.IsTrue(Enumerable.Range(0, 3).All(i => File.ReadAllLines(Marker(i)).Length == 1), "ogni comando una volta sola");
    }

    [TestMethod]
    [Description("FR-022, FR-051: una conversazione ripresa con una conferma in sospeso prosegue con un messaggio nuovo, e il comando non parte.")]
    public async Task Ripresa_con_una_conferma_in_sospeso()
    {
        await using var home = new TestHome();
        var marker = Path.Combine(home.Work, "non-deve-esistere.txt");
        home.Engine.ReplyToolCall("shell", Json("command", $"echo no > \"{marker}\"")).ReplyText("Va bene.");
        var conversation = await home.NewConversationAsync();
        await conversation.SendAsync("prova").CollectAsync();

        var resumed = await home.Conversations.ResumeAsync(conversation.SessionId);
        var events = await resumed!.SendAsync("lascia stare").CollectAsync();

        Assert.AreEqual((TurnOutcome.Completed, "Va bene."), (events.Outcome(), events.Text()));
        Assert.IsFalse(File.Exists(marker));
    }

    [TestMethod]
    [Description("FR-011: un motore che ripete gli identificatori delle chiamate non fa perdere né la chiamata né il rifiuto.")]
    public async Task Identificatori_ripetuti_dal_motore()
    {
        await using var home = new TestHome();
        var file = home.WriteFile("a.txt", "contenuto");
        home.Engine.ReplyToolCall("read_document", Json("path", file), id: "call_0")
            .ReplyToolCall("shell", Json("command", "echo ciao"), id: "call_0")
            .ReplyText("Non l'ho eseguito.");
        var conversation = await home.NewConversationAsync();

        await conversation.SendAsync("leggi e poi esegui").CollectAsync();
        await conversation.ResolveApprovalAsync(ApprovalDecision.Deny).CollectAsync();

        var request = home.Engine.Requests[^1].GetProperty("messages").EnumerateArray().ToList();
        CollectionAssert.AreEqual(
            (string[])["system", "user", "assistant", "tool", "assistant", "tool"],
            request.Select(m => m.GetProperty("role").GetString()).ToArray());
        Assert.AreNotEqual(request[3].GetProperty("tool_call_id").GetString(), request[5].GetProperty("tool_call_id").GetString());
        StringAssert.Contains(request[5].GetProperty("content").GetString(), Texts.DeniedByUser);
        Assert.HasCount(2, conversation.GetTranscript().Where(i => i.Kind == TranscriptKind.Tool).ToList());
    }

    [TestMethod]
    [Description("S2; FR-022, FR-023, FR-032: Consenti sempre su write_file è salvato e la volta dopo non chiede; la conferma dice il percorso e se il file esiste.")]
    public async Task Consenti_sempre_vale_per_le_volte_dopo()
    {
        await using var home = new TestHome();
        var target = Path.Combine(home.Work, "appunti", "nota.txt");
        home.Engine.ReplyToolCall("write_file", System.Text.Json.JsonSerializer.Serialize(new { path = "appunti/nota.txt", content = "prima" }));
        var conversation = await home.NewConversationAsync();

        var asked = await conversation.SendAsync("scrivi la nota").CollectAsync();

        var request = asked.OfType<ApprovalRequested>().Single().Request;
        Assert.AreEqual(target, request.Summary);
        Assert.AreEqual("prima", request.Details);
        Assert.IsTrue(request.CanAlwaysAllow);

        home.Engine.ReplyText("Scritta.");
        await conversation.ResolveApprovalAsync(ApprovalDecision.AlwaysAllow).CollectAsync();
        Assert.AreEqual("prima", File.ReadAllText(target));
        CollectionAssert.Contains(home.Permissions.AlwaysAllowed.ToList(), "write_file");

        home.Engine.ReplyToolCall("write_file", System.Text.Json.JsonSerializer.Serialize(new { path = "appunti/nota.txt", content = "seconda" }))
            .ReplyText("Aggiornata.");
        var second = await conversation.SendAsync("aggiornala").CollectAsync();

        Assert.IsEmpty(second.OfType<ApprovalRequested>());
        Assert.AreEqual(TurnOutcome.Completed, second.Outcome());
        Assert.AreEqual("seconda", File.ReadAllText(target));
    }

    [TestMethod]
    [Description("FR-020, FR-023: in Chiedi sempre anche la lettura chiede; uno strumento con Mai è rifiutato senza disturbare il medico.")]
    public async Task Modalita_e_regola_mai()
    {
        await using var home = new TestHome(options => options.Agent.PermissionMode = PermissionMode.AskAlways);
        var file = home.WriteFile("a.txt", "contenuto");
        home.Engine.ReplyToolCall("read_document", Json("path", file));
        var conversation = await home.NewConversationAsync();

        var asked = await conversation.SendAsync("leggi").CollectAsync();
        Assert.AreEqual(TurnOutcome.AwaitingApproval, asked.Outcome());
        Assert.AreEqual(ToolRisk.ReadOnly, asked.OfType<ApprovalRequested>().Single().Request.Risk);

        home.Permissions.NeverAllow("read_document");
        home.Engine.ReplyText("Capito.").ReplyToolCall("read_document", Json("path", file)).ReplyText("Non posso leggerlo.");
        await conversation.ResolveApprovalAsync(ApprovalDecision.Deny).CollectAsync();
        var blocked = await conversation.SendAsync("riprova").CollectAsync();

        Assert.IsEmpty(blocked.OfType<ApprovalRequested>());
        Assert.AreEqual("Non posso leggerlo.", blocked.Text());
        StringAssert.Contains(home.Engine.LastMessages()[^1].Content, Texts.DeniedByRule);
    }

    [TestMethod]
    [Description("FR-003, FR-011: argomenti illeggibili e uno strumento che non esiste tornano al modello come errori; la conversazione continua.")]
    public async Task Chiamate_sbagliate_non_rompono_la_conversazione()
    {
        await using var home = new TestHome();
        home.Engine.ReplyToolCall("read_document", "{\"path\":").ReplyToolCall("apri_cartella_clinica", "{}").ReplyText("Non riesco.");
        var conversation = await home.NewConversationAsync();

        var events = await conversation.SendAsync("leggi").CollectAsync();

        Assert.AreEqual(TurnOutcome.Completed, events.Outcome());
        var results = events.OfType<ToolCompleted>().ToList();
        Assert.HasCount(2, results);
        StringAssert.Contains(results[0].Result, "JSON valido");
        StringAssert.Contains(results[1].Result, "not found");
        Assert.IsTrue(results.All(r => r.IsError));
    }

    [TestMethod]
    [Description("FR-010: dopo il numero massimo di iterazioni l'agente si ferma e lo dice; il turno dopo funziona.")]
    public async Task Si_ferma_al_limite_di_iterazioni()
    {
        await using var home = new TestHome(options => options.Agent.MaxToolIterations = 2);
        var file = home.WriteFile("a.txt", "x");
        home.Engine.ReplyToolCall("read_document", Json("path", file)).ReplyToolCall("read_document", Json("path", file))
            .ReplyToolCall("read_document", Json("path", file));
        var conversation = await home.NewConversationAsync();

        var events = await conversation.SendAsync("leggi all'infinito").CollectAsync();

        // Due giri di strumenti eseguiti; la terza richiesta di strumento resta senza esecuzione.
        Assert.HasCount(3, home.Engine.Requests);
        Assert.HasCount(2, events.OfType<ToolCompleted>().ToList());
        Assert.IsTrue(events.OfType<Notice>().Any(n => n.Message == Texts.IterationLimitReached));

        home.Engine.ReplyText("Eccomi.");
        var next = await conversation.SendAsync("basta così").CollectAsync();
        Assert.AreEqual("Eccomi.", next.Text());
    }

    [TestMethod]
    [Description("FR-013: senza risposta il medico è avvisato e l'agente non riprova da solo; Riprova richiama il modello.")]
    public async Task Risposta_vuota_e_riprova()
    {
        await using var home = new TestHome();
        home.Engine.ReplyText("", reasoning: "Penso e non concludo.");
        var conversation = await home.NewConversationAsync();

        var events = await conversation.SendAsync("ciao").CollectAsync();

        Assert.AreEqual(TurnOutcome.NoAnswer, events.Outcome());
        Assert.AreEqual(Texts.ReasoningOnlyResponse, events.OfType<Notice>().Single().Message);
        Assert.HasCount(1, home.Engine.Requests);

        home.Engine.ReplyText("Buongiorno.");
        var retried = await conversation.RetryAsync().CollectAsync();
        Assert.AreEqual("Buongiorno.", retried.Text());
        Assert.AreEqual("user", home.Engine.LastMessages()[^1].Role);
    }

    [TestMethod]
    [Description("S1.4; FR-012: lo Stop ferma la generazione e il testo già scritto resta nella conversazione salvata.")]
    public async Task Lo_stop_tiene_il_testo_parziale()
    {
        await using var home = new TestHome();
        home.Engine.ReplyHanging("Comincio a rispondere");
        var conversation = await home.NewConversationAsync();
        using var stop = new CancellationTokenSource();
        var events = new List<AgentEvent>();

        await foreach (var item in conversation.SendAsync("raccontami", stop.Token))
        {
            events.Add(item);
            if (item is TextDelta)
            {
                await stop.CancelAsync();
            }
        }

        Assert.AreEqual(TurnOutcome.Cancelled, events.Outcome());
        Assert.AreEqual("Comincio a rispondere", events.Text());
        var resumed = await home.Conversations.ResumeAsync(conversation.SessionId);
        var transcript = resumed!.GetTranscript();
        Assert.AreEqual("Comincio a rispondere", transcript.Single(i => i.Kind == TranscriptKind.Assistant).Text);
    }

    [TestMethod]
    [Description("FR-005, FR-043: il contesto superato fa spazio e riprova una volta; un altro errore finisce il turno con il suo messaggio.")]
    public async Task Contesto_superato_e_errori_del_modello()
    {
        await using var home = new TestHome();
        home.Engine.ReplyError(400, "context window", "context_length_exceeded").ReplyText("Ora ci sta.");
        var conversation = await home.NewConversationAsync();

        var events = await conversation.SendAsync("domanda").CollectAsync();

        Assert.AreEqual("Ora ci sta.", events.Text());
        Assert.IsTrue(events.OfType<Notice>().Any(n => n.Message == Texts.Compacted));

        home.Engine.ReplyError(400, "context window", "context_length_exceeded").ReplyError(400, "context window", "context_length_exceeded");
        var failed = await conversation.SendAsync("altra").CollectAsync();
        Assert.AreEqual(TurnOutcome.Failed, failed.Outcome());
        Assert.AreEqual(Texts.ModelContextExceeded, failed.OfType<Notice>().Last().Message);
    }

    [TestMethod]
    [Description("FR-040, FR-041: le soglie dell'indicatore; vicino alla soglia il medico è avvisato e il modello non riceve più i turni più vecchi, che restano nella conversazione salvata.")]
    public async Task Il_contesto_si_compatta_senza_chiamare_il_modello()
    {
        Assert.AreEqual(UsageLevel.Normal, new ContextUsage(6000, 8192).Level);
        Assert.AreEqual(UsageLevel.Warning, new ContextUsage(6200, 8192).Level);
        Assert.AreEqual(UsageLevel.Critical, new ContextUsage(7400, 8192).Level);
        Assert.AreEqual(76, new ContextUsage(6200, 8192).Percent);

        await using var home = new TestHome(options =>
        {
            options.Model.ContextTokens = 2048;
            options.Model.MaxOutputTokens = 512;
        });
        var conversation = await home.NewConversationAsync();
        var longAnswer = string.Join(' ', Enumerable.Repeat("parola", 900));
        for (var turn = 0; turn < 4; turn++)
        {
            home.Engine.ReplyText(longAnswer + " " + turn, promptTokens: 1500, completionTokens: 300);
            var events = await conversation.SendAsync("domanda numero " + turn).CollectAsync();
            Assert.AreEqual(turn == 1, events.OfType<Notice>().Any(n => n.Message == Texts.Compacted), "avviso una volta sola, al secondo turno");
        }

        Assert.HasCount(4, home.Engine.Requests, "nessuna chiamata in più al modello per compattare");
        var seen = home.Engine.LastMessages();
        Assert.IsFalse(seen.Any(m => m.Content.StartsWith("domanda numero 0", StringComparison.Ordinal)), "il primo turno non va più al modello");
        StringAssert.StartsWith(seen[^1].Content, "domanda numero 3");
        Assert.AreEqual(4, conversation.GetTranscript().Count(i => i.Kind == TranscriptKind.User), "il medico vede ancora tutto");
    }

    [TestMethod]
    [Description("FR-042: su richiesta il modello riassume e il riassunto prende il posto dei messaggi.")]
    public async Task Riassume_su_richiesta()
    {
        await using var home = new TestHome();
        var conversation = await home.NewConversationAsync();
        Assert.AreEqual(Texts.NothingToSummarize, (await conversation.SummarizeAsync().CollectAsync()).OfType<Notice>().Single().Message);

        home.Engine.ReplyText("Il paziente ha la pressione alta.").ReplyText("RIASSUNTO: pressione alta.").ReplyText("Sì.");
        await conversation.SendAsync("Com'è la pressione del signor Rossi?").CollectAsync();
        var events = await conversation.SummarizeAsync().CollectAsync();
        await conversation.SendAsync("È alta?").CollectAsync();

        Assert.AreEqual(Texts.Summarized, events.OfType<Notice>().Single().Message);
        var seen = home.Engine.LastMessages();
        Assert.IsTrue(seen.Any(m => m.Content.Contains("RIASSUNTO: pressione alta.", StringComparison.Ordinal)));
        Assert.IsFalse(seen.Any(m => m.Content.Contains("signor Rossi", StringComparison.Ordinal)), "i messaggi riassunti non tornano al modello");
    }

    [TestMethod]
    [Description("NFR-2: prompt di sistema e strumenti di base restano sotto 700 token stimati.")]
    public async Task Il_prompt_resta_corto()
    {
        await using var home = new TestHome();
        home.Engine.ReplyText("ok");
        var conversation = await home.NewConversationAsync();

        await conversation.SendAsync("ciao").CollectAsync();

        var request = home.Engine.Requests.Single();
        var characters = home.Engine.LastMessages()[0].Content.Length + request.GetProperty("tools").GetRawText().Length;
        Assert.IsLessThan(700, (int)(characters / 3.5), $"{characters} caratteri");
        Assert.AreEqual(4, request.GetProperty("tools").GetArrayLength());
    }
}
