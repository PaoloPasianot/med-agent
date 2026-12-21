using System.Text;
using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Sessions;

namespace MedAgent.Core.Tests;

[TestClass]
public sealed class SessionTests
{
    private const string Secret = "Bianchi Maria, creatinina 2,31";

    [TestMethod]
    [Description("S3; FR-050, FR-051: le conversazioni si ritrovano dalla più recente, si riprendono con tutto il loro contenuto e si rinominano.")]
    public async Task Ritrova_e_riprende_le_conversazioni()
    {
        await using var home = new TestHome();
        home.Engine.ReplyText("Prima risposta.").ReplyText("Seconda risposta.").ReplyText("Terza risposta.");
        var first = await home.NewConversationAsync();
        await first.SendAsync("Prima domanda del mattino").CollectAsync();
        await Task.Delay(20);
        var second = await home.NewConversationAsync();
        await second.SendAsync("Seconda domanda, più recente").CollectAsync();

        var list = await home.Sessions.ListAsync();
        CollectionAssert.AreEqual((string[])[second.SessionId, first.SessionId], list.Select(s => s.Id).ToArray());
        Assert.AreEqual("Prima domanda del mattino", list[1].Title);
        Assert.AreEqual(home.Work, list[1].WorkingDirectory);

        var resumed = await home.Conversations.ResumeAsync(first.SessionId);
        Assert.IsNotNull(resumed);
        CollectionAssert.AreEqual(first.GetTranscript().ToList(), resumed.GetTranscript().ToList());
        await resumed.SendAsync("E poi?").CollectAsync();
        Assert.IsTrue(home.Engine.LastMessages().Any(m => m.Content.StartsWith("Prima domanda del mattino", StringComparison.Ordinal)));
        Assert.AreEqual(first.SessionId, (await home.Sessions.ListAsync())[0].Id, "la ripresa aggiorna la stessa sessione");

        await home.Sessions.RenameAsync(first.SessionId, "  Rossi, esami  ");
        Assert.AreEqual("Rossi, esami", (await home.Sessions.ListAsync())[0].Title);
        Assert.IsNull(await home.Conversations.ResumeAsync("non-esiste"));
    }

    [TestMethod]
    [Description("S3; FR-052: dopo la cancellazione il contenuto non è più nel file delle sessioni; Cancella tutto toglie anche lo stato del prompt del motore.")]
    public async Task La_cancellazione_toglie_il_contenuto_dal_disco()
    {
        await using var home = new TestHome();
        home.Engine.ReplyText("Risposta su " + Secret).ReplyText("Altra risposta.");
        var conversation = await home.NewConversationAsync();
        await conversation.SendAsync("Dimmi di " + Secret).CollectAsync();
        var other = await home.NewConversationAsync();
        await other.SendAsync("Un'altra conversazione").CollectAsync();
        if (!OperatingSystem.IsWindows())
        {
            Assert.IsTrue(DiskContains(home, Secret), "prima della cancellazione il contenuto c'è");
        }

        await home.Sessions.DeleteAsync(conversation.SessionId);

        Assert.IsFalse(DiskContains(home, Secret), "il contenuto cancellato non deve restare nel file");
        Assert.AreEqual(other.SessionId, (await home.Sessions.ListAsync()).Single().Id);

        Directory.CreateDirectory(home.Paths.EngineCacheDirectory);
        File.WriteAllText(Path.Combine(home.Paths.EngineCacheDirectory, "prompt.g4kv"), "stato");
        await home.Sessions.DeleteAllAsync();

        Assert.IsEmpty(await home.Sessions.ListAsync());
        Assert.IsEmpty(Directory.GetFiles(home.Paths.EngineCacheDirectory));
        Assert.IsFalse(DiskContains(home, "Un'altra conversazione"));
    }

    [TestMethod]
    [Description("FR-050: la cartella dei dati e il file delle sessioni sono leggibili solo dall'utente.")]
    public async Task I_dati_sono_riservati_all_utente()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Su Windows la cartella del profilo è già dell'utente.");
            return;
        }

        await using var home = new TestHome();
        home.Engine.ReplyText("ok");
        await (await home.NewConversationAsync()).SendAsync("ciao").CollectAsync();

        Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(home.Paths.DataDirectory));
        Assert.AreEqual(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(home.Paths.SessionsDatabase));
    }

    [TestMethod]
    [Description("FR-054: una conversazione non salvata non lascia niente sul disco.")]
    public async Task Una_conversazione_non_salvata_non_lascia_tracce()
    {
        await using var home = new TestHome();
        home.Engine.ReplyText("Risposta.");
        var conversation = await home.NewConversationAsync(new ConversationRequest(WorkingDirectory: home.Work, Persist: false));

        await conversation.SendAsync("Dimmi di " + Secret).CollectAsync();

        Assert.IsEmpty(await home.Sessions.ListAsync());
        Assert.IsFalse(DiskContains(home, Secret));
    }

    [TestMethod]
    [Description("Una cartella di lavoro vuota vale come assente: su Linux .NET dà un percorso vuoto per una cartella Documenti che non c'è.")]
    public async Task Una_cartella_di_lavoro_vuota_vale_come_assente()
    {
        await using var home = new TestHome();
        var conversation = await home.NewConversationAsync(new ConversationRequest(WorkingDirectory: "", Persist: false));

        Assert.AreEqual(Path.GetFullPath(Environment.CurrentDirectory), conversation.WorkingDirectory);
        Assert.IsTrue(Path.IsPathFullyQualified(AppPaths.DocumentsFolder()));
    }

    [TestMethod]
    [Description("FR-053: il contenuto protetto si rilegge; il primo byte dice come è stato protetto; un formato sconosciuto è un errore chiaro.")]
    public void Protegge_e_rilegge_il_contenuto()
    {
        var protector = new SessionProtector();
        var data = Encoding.UTF8.GetBytes(Secret);

        var stored = protector.Protect(data);

        CollectionAssert.AreEqual(data, protector.Unprotect(stored));
        Assert.AreEqual(OperatingSystem.IsWindows() ? 1 : 0, stored[0]);
        if (OperatingSystem.IsWindows())
        {
            Assert.IsFalse(Encoding.UTF8.GetString(stored).Contains("Bianchi", StringComparison.Ordinal), "su Windows il contenuto è cifrato");
        }
        else
        {
            Assert.ThrowsExactly<System.Security.Cryptography.CryptographicException>(() => protector.Unprotect([1, 2, 3]));
        }

        Assert.ThrowsExactly<System.Security.Cryptography.CryptographicException>(() => protector.Unprotect([9, 2, 3]));
    }

    [TestMethod]
    [Description("FR-082, NFR-3: i log di una conversazione con strumenti non contengono né i messaggi, né gli argomenti, né i risultati.")]
    public async Task I_log_non_contengono_la_conversazione()
    {
        await using var home = new TestHome();
        var file = home.WriteFile("lettera.txt", "Diagnosi: " + Secret);
        home.Engine.ReplyToolCall("read_document", System.Text.Json.JsonSerializer.Serialize(new { path = file }))
            .ReplyToolCall("shell", "{\"command\":\"echo comando-segreto\"}")
            .ReplyText("Nel documento: " + Secret);
        var conversation = await home.NewConversationAsync();
        await conversation.SendAsync("Leggi la lettera della signora Bianchi").CollectAsync();
        await conversation.ResolveApprovalAsync(Permissions.ApprovalDecision.Deny).CollectAsync();
        await home.Services.DisposeAsync();

        var logs = string.Concat(Directory.GetFiles(home.Paths.LogDirectory, "*.log").Select(File.ReadAllText));

        StringAssert.Contains(logs, "read_document");
        StringAssert.Contains(logs, "Conferma per shell: Deny");
        foreach (var forbidden in (string[])["Bianchi", "creatinina", "lettera.txt", "comando-segreto", "Nel documento"])
        {
            Assert.IsFalse(logs.Contains(forbidden, StringComparison.Ordinal), $"nei log non deve comparire \"{forbidden}\"");
        }
    }

    [TestMethod]
    [Description("FR-082: i log più vecchi di 14 giorni sono cancellati all'avvio.")]
    public void I_log_vecchi_sono_cancellati()
    {
        var directory = Directory.CreateTempSubdirectory("medagent-log-").FullName;
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));
        File.WriteAllText(Path.Combine(directory, "agente-20261201.log"), "vecchio");
        File.WriteAllText(Path.Combine(directory, "agente-20261210.log"), "recente");
        File.WriteAllText(Path.Combine(directory, "server.log"), "del motore");

        using var provider = new Diagnostics.FileLoggerProvider(directory, time);

        CollectionAssert.AreEquivalent(
            (string[])["agente-20261210.log", "server.log"], Directory.GetFiles(directory).Select(Path.GetFileName).ToArray());
    }

    private static bool DiskContains(TestHome home, string text)
    {
        var needle = Encoding.UTF8.GetBytes(text);
        return Directory.EnumerateFiles(home.Paths.Home, "*", SearchOption.AllDirectories)
            .Where(file => !file.StartsWith(home.Paths.LogDirectory, StringComparison.Ordinal))
            .Any(file => File.ReadAllBytes(file).AsSpan().IndexOf(needle) >= 0);
    }
}
