using MedAgent.Cli;
using MedAgent.Core.Configuration;
using MedAgent.Core.Models;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace MedAgent.Core.Tests;

/// <summary>La riga di comando, con l'ingresso e l'uscita di una console finta e il motore finto (FR-090).</summary>
[TestClass]
[DoNotParallelize]
public sealed class CliTests
{
    private sealed class NoInterrupt : IInterrupt
    {
        public CancellationTokenSource BeginTurn() => new();

        public void EndTurn()
        {
        }
    }

    private sealed record Result(int ExitCode, string Output, string Error);

    private static async Task<Result> RunAsync(TestHome home, string input, params string[] args)
    {
        Directory.CreateDirectory(home.Paths.Home);
        File.WriteAllText(home.Paths.SettingsFile, $$"""{ "Model": { "Port": {{home.Engine.Port}}, "MaxRetries": 0 } }""");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var previous = Environment.CurrentDirectory;
        Environment.CurrentDirectory = home.Work;
        try
        {
            var app = new CliApp(home.Paths, new StringReader(input), output, error, new NoInterrupt(), services =>
                services.AddSingleton<IChatClient>(provider =>
                    new LocalChatClient(provider.GetRequiredService<MedAgentOptions>().Model) { RetryDelay = TimeSpan.Zero }));
            var exitCode = await app.RunAsync(args);
            return new Result(exitCode, output.ToString(), error.ToString());
        }
        finally
        {
            Environment.CurrentDirectory = previous;
        }
    }

    [TestMethod]
    [Description("FR-090, S2: chiedi mostra il comando e l'avviso, aspetta la risposta da tastiera ed esegue solo dopo il sì.")]
    public async Task Chiedi_con_conferma_da_tastiera()
    {
        await using var home = new TestHome();
        var marker = Path.Combine(home.Work, "fatto.txt");
        var command = OperatingSystem.IsWindows() ? $"echo si> \"{marker}\"" : $"echo si > '{marker}'";
        home.Engine.ReplyToolCall("shell", System.Text.Json.JsonSerializer.Serialize(new { command }), reasoning: "Serve un comando.")
            .ReplyText("File creato.");

        var result = await RunAsync(home, "s\n", "chiedi", "crea il file fatto.txt");

        Assert.AreEqual(0, result.ExitCode, result.Error);
        StringAssert.Contains(result.Output, "Ragionamento: Serve un comando.");
        StringAssert.Contains(result.Output, "MedAgent vuole: Esegui un comando");
        StringAssert.Contains(result.Output, "  " + command);
        StringAssert.Contains(result.Output, "Consenti? [s] sì, questa volta  [n] no: ");
        Assert.IsFalse(result.Output.Contains("[a] sì, sempre", StringComparison.Ordinal), "per la shell non c'è \"sempre\"");
        StringAssert.Contains(result.Output, "File creato.");
        Assert.IsTrue(File.Exists(marker));
    }

    [TestMethod]
    [Description("FR-090, S2: senza una risposta chiara (qui: fine dell'ingresso) il comando non parte.")]
    public async Task Senza_risposta_non_parte_niente()
    {
        await using var home = new TestHome();
        var marker = Path.Combine(home.Work, "no.txt");
        home.Engine.ReplyToolCall("shell", System.Text.Json.JsonSerializer.Serialize(new { command = $"echo no > \"{marker}\"" }))
            .ReplyText("Non l'ho fatto.");

        var result = await RunAsync(home, "", "chiedi", "--non-salvare", "prova");

        Assert.IsFalse(File.Exists(marker));
        StringAssert.Contains(result.Output, "Non l'ho fatto.");
        Assert.IsEmpty(await home.Sessions.ListAsync(), "--non-salvare non lascia la conversazione");
    }

    [TestMethod]
    [Description("FR-090, S3: chat con più righe e /esci; poi l'elenco, la ripresa e la pulizia delle sessioni.")]
    public async Task Chat_ed_elenco_delle_sessioni()
    {
        await using var home = new TestHome();
        home.Engine.ReplyText("Buongiorno dottore.").ReplyText("Sono le nove.");

        var chat = await RunAsync(home, "buongiorno\n\n/boh\nche ore sono?\n/esci\nquesta riga non si legge\n", "chat");

        Assert.AreEqual(0, chat.ExitCode, chat.Error);
        StringAssert.Contains(chat.Output, "Buongiorno dottore.");
        StringAssert.Contains(chat.Output, "Sono le nove.");
        StringAssert.Contains(chat.Output, "Comandi: /esci");
        Assert.HasCount(2, home.Engine.Requests);

        var list = await RunAsync(home, "", "sessioni", "elenca");
        var id = (await home.Sessions.ListAsync()).Single().Id;
        StringAssert.Contains(list.Output, id);
        StringAssert.Contains(list.Output, "buongiorno");

        home.Engine.ReplyText("Certo.");
        var resumed = await RunAsync(home, "ancora una cosa\n", "chat", "--riprendi", id);
        StringAssert.Contains(resumed.Output, "> buongiorno");
        StringAssert.Contains(resumed.Output, "Sono le nove.");
        Assert.IsTrue(home.Engine.LastMessages().Any(m => m.Content.StartsWith("che ore sono?", StringComparison.Ordinal)));

        Assert.AreEqual(1, (await RunAsync(home, "", "chat", "--riprendi", "non-esiste")).ExitCode);
        Assert.AreEqual(0, (await RunAsync(home, "", "sessioni", "pulisci")).ExitCode);
        StringAssert.Contains((await RunAsync(home, "", "sessioni", "elenca")).Output, "Nessuna conversazione salvata.");
    }

    [TestMethod]
    [Description("FR-090, S5: la ricetta del pacchetto gira dalla riga di comando, senza strumenti; una ricetta sbagliata dice che cosa manca.")]
    public async Task Ricetta_dalla_riga_di_comando()
    {
        await using var home = new TestHome();
        Directory.CreateDirectory(home.Paths.RecipesDirectory);
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "MedAgent.slnx")))
        {
            root = Path.GetDirectoryName(root)!;
        }

        File.Copy(Path.Combine(root, "pacchetto", "ricette", "analizza-referto.yaml"), Path.Combine(home.Paths.RecipesDirectory, "analizza-referto.yaml"));
        home.Engine.ReplyText("1. Emoglobina bassa.");

        var result = await RunAsync(home, "", "ricetta", "analizza-referto", "testo=Emoglobina 9,8 g/dL (12-16)");

        Assert.AreEqual(0, result.ExitCode, result.Error);
        StringAssert.Contains(result.Output, "1. Emoglobina bassa.");
        var request = home.Engine.Requests.Single();
        Assert.IsFalse(request.TryGetProperty("tools", out _));
        StringAssert.Contains(home.Engine.LastMessages()[^1].Content, "Emoglobina 9,8 g/dL (12-16)");
        StringAssert.Contains(home.Engine.LastMessages()[0].Content, "Compito: analisi di un referto");

        var missing = await RunAsync(home, "", "ricetta", "analizza-referto");
        Assert.AreEqual(1, missing.ExitCode);
        StringAssert.Contains(missing.Error, "vuole il parametro \"testo\"");
        Assert.AreEqual(2, (await RunAsync(home, "", "ricetta", "analizza-referto", "senza-uguale")).ExitCode);
    }

    [TestMethod]
    [Description("FR-090, S4, FR-080: stato dice se il modello è acceso; a modello spento la chat lo dice invece di un errore di rete; una configurazione sbagliata è spiegata.")]
    public async Task Stato_e_modello_spento()
    {
        await using var home = new TestHome();
        var on = await RunAsync(home, "", "stato");
        Assert.AreEqual(0, on.ExitCode);
        StringAssert.Contains(on.Output, "attivo su http://127.0.0.1:");

        File.WriteAllText(home.Paths.SettingsFile, $$"""{ "Model": { "Port": {{FakeEngine.FreePort()}} } }""");
        using var output = new StringWriter();
        using var error = new StringWriter();
        var off = new CliApp(home.Paths, new StringReader("ciao\n"), output, error, new NoInterrupt());
        Assert.AreEqual(1, await off.RunAsync(["stato"]));
        StringAssert.Contains(output.ToString(), "Modello spento");
        Assert.AreEqual(1, await off.RunAsync(["chat"]));
        StringAssert.Contains(error.ToString(), "Il modello è spento. Avvialo con: medagent avvia");

        File.WriteAllText(home.Paths.SettingsFile, """{ "Model": { "Host": "8.8.8.8" } }""");
        Assert.AreEqual(2, await off.RunAsync(["stato"]));
        StringAssert.Contains(error.ToString(), "deve stare su questo PC");
    }
}
