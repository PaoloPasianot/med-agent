using System.Diagnostics;
using System.Text.Json.Nodes;
using MedAgent.Core.Configuration;
using MedAgent.Core.Models;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Tests;

/// <summary>
/// L'agente nativo con il router vero del pacchetto (<c>pacchetto/router.py</c>) e, al posto dei
/// modelli, il motore finto che il pacchetto usa nelle sue prove (FR-212, FR-105): la cartella di
/// MedAgent è preparata come la prepara l'installazione.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class RouterTests
{
    // Le porte dei motori rispetto a quella del router: lo scarto di CATALOGO in router.py.
    private static readonly int[] EngineOffsets = [11, 12];

    private static string? FindPython()
    {
        foreach (var name in (string[])["python3", "python"])
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo(name, "--version")
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                });
                if (process is not null && process.WaitForExit(15000) && process.ExitCode == 0)
                {
                    return name;
                }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                // Non c'è con questo nome.
            }
        }

        return null;
    }

    private static string Package()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "pacchetto", "router.py")))
        {
            directory = directory.Parent;
        }

        Assert.IsNotNull(directory, "pacchetto/router.py non si trova");
        return Path.Combine(directory.FullName, "pacchetto");
    }

    /// <summary>
    /// Una porta libera con libere anche quelle dei due motori, che il router mette a +11 e +12.
    /// Si sceglie fuori dalle porte che il sistema assegna da sé: quelle le prendono, una dopo
    /// l'altra, i motori finti delle altre prove che girano nello stesso momento, e su Windows
    /// la +11 sarebbe occupata prima che il router la usi.
    /// </summary>
    private static int FreePorts()
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            var port = Random.Shared.Next(20000, 30000);
            if (IsFree(port) && EngineOffsets.All(offset => IsFree(port + offset)))
            {
                return port;
            }
        }

        throw new InvalidOperationException("nessuna porta libera");
    }

    private static bool IsFree(int port)
    {
        try
        {
            using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
            listener.Start();
            return true;
        }
        catch (System.Net.Sockets.SocketException)
        {
            return false;
        }
    }

    private static async Task<Dictionary<string, string>> StatesAsync(HttpClient http, int port)
    {
        var state = JsonNode.Parse(await http.GetStringAsync(new Uri($"http://127.0.0.1:{port}/medagent/stato")))!;
        return state["modelli"]!.AsArray().ToDictionary(m => (string)m!["id"]!, m => (string)m!["stato"]!);
    }

    [TestMethod]
    [Timeout(300_000, CooperativeCancellation = true)]
    [Description("FR-105, FR-212: con il pacchetto che ha il router, «Avvia» accende il router e il modello veloce come fa medagent avvia; la chat riceve la risposta attraverso il router; scelto il clinico, la domanda successiva accende quel modello; «Ferma» spegne router e motori.")]
    public async Task Avvia_usa_e_spegne_i_modelli_attraverso_il_router()
    {
        if (FindPython() is not { } python)
        {
            Assert.Inconclusive("Qui non c'è Python: il router del pacchetto non si può avviare.");
            return;
        }

        var package = Package();
        var home = Directory.CreateTempSubdirectory("medagent-router-").FullName;
        var paths = new AppPaths(home);
        Directory.CreateDirectory(paths.ToolsDirectory);
        foreach (var module in (string[])["router.py", "motori.py", "hardware.py", "piano.py"])
        {
            File.Copy(Path.Combine(package, module), Path.Combine(paths.ToolsDirectory, module));
        }

        // Al posto di colibri, il motore finto del pacchetto: fa le veci di `coli serve` e `coli stop`.
        var coli = Path.Combine(Directory.CreateDirectory(Path.Combine(home, "colibri", "c")).FullName, "coli");
        File.Copy(Path.Combine(package, "prove", "motore_finto.py"), coli);
        foreach (var model in (string[])["medgemma-2-e4b", "medgemma-2-26b"])
        {
            File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(paths.ModelsDirectory, model)).FullName, "config.json"), "{}");
        }

        var port = FreePorts();
        File.WriteAllText(paths.EngineConfigJson, new JsonObject
        {
            ["modello_id"] = "medgemma-2-e4b", ["dir_modello"] = Path.Combine(paths.ModelsDirectory, "medgemma-2-e4b"),
            ["porta"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture), ["ctx"] = "8192", ["cap"] = "", ["py"] = python,
        }.ToJsonString());

        var options = MedAgentConfiguration.Load(paths);
        options.Model.StartTimeoutSeconds = 180;
        using var host = new ModelHost(options.Model, paths);
        using var http = new HttpClient();
        using var client = new LocalChatClient(options.Model) { RetryDelay = TimeSpan.Zero };
        var catalog = new ModelCatalog(paths, options);
        try
        {
            Assert.IsTrue(host.CanStart);
            Assert.IsFalse(await host.IsReadyAsync(), "prima di Avvia non risponde nessuno");
            CollectionAssert.AreEqual((string[])["veloce", "clinico"], catalog.List().Select(c => c.Id).ToArray());

            await host.StartAsync();

            Assert.IsTrue(await host.IsReadyAsync());
            var states = await StatesAsync(http, port);
            Assert.AreEqual("pronto", states["medgemma-2-e4b"], "Avvia accende il modello veloce, come medagent avvia");
            Assert.AreNotEqual("pronto", states["medgemma-2-26b"]);

            var fast = await client.GetResponseAsync("Quali valori sono fuori norma?");
            StringAssert.Contains(fast.Text, "Emoglobina", "la risposta del motore arriva attraverso il router");

            // Il medico sceglie il clinico: niente riavvii, la domanda successiva accende quel modello.
            catalog.Select("clinico");
            var clinical = await client.GetResponseAsync("E secondo il modello clinico?");
            StringAssert.Contains(clinical.Text, "Emoglobina");
            Assert.AreEqual("pronto", (await StatesAsync(http, port))["medgemma-2-26b"], "il router ha acceso il modello clinico");

            // Una scheda chiede sempre il veloce, qualunque sia il modello della chat.
            var record = await client.GetResponseAsync("trascrivi", new ChatOptions { ModelId = options.Model.RecordsModelId });
            StringAssert.Contains(record.Text, "Emoglobina");

            await host.StopAsync();

            Assert.IsFalse(await host.IsReadyAsync(), "Ferma spegne il router");

            // Un processo appena chiuso può tenere la porta ancora un istante.
            var limit = Environment.TickCount64 + 20_000;
            while (!(IsFree(port) && EngineOffsets.All(offset => IsFree(port + offset))) && Environment.TickCount64 < limit)
            {
                await Task.Delay(250);
            }

            Assert.IsTrue(IsFree(port) && EngineOffsets.All(offset => IsFree(port + offset)), "e i motori che aveva acceso");
        }
        finally
        {
            // Qualunque cosa sia successa, non restano processi accesi.
            await host.StopAsync();
            try
            {
                Directory.Delete(home, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Su Windows un file di log può restare aperto un istante: è una cartella temporanea.
            }
        }
    }

    [TestMethod]
    [Timeout(120_000, CooperativeCancellation = true)]
    [Description("FR-105: se il router non riesce ad accendere il modello, «Avvia» lo dice con il motivo dato dal router invece di aspettare.")]
    public async Task Se_il_modello_non_parte_il_motivo_arriva_al_medico()
    {
        if (FindPython() is not { } python)
        {
            Assert.Inconclusive("Qui non c'è Python: il router del pacchetto non si può avviare.");
            return;
        }

        var package = Package();
        var home = Directory.CreateTempSubdirectory("medagent-router-").FullName;
        var paths = new AppPaths(home);
        Directory.CreateDirectory(paths.ToolsDirectory);
        foreach (var module in (string[])["router.py", "motori.py", "hardware.py", "piano.py"])
        {
            File.Copy(Path.Combine(package, module), Path.Combine(paths.ToolsDirectory, module));
        }

        // Nessun modello installato: il router parte, ma non ha niente da accendere.
        var port = FreePorts();
        File.WriteAllText(paths.EngineConfigJson, new JsonObject
        {
            ["modello_id"] = "medgemma-2-e4b", ["dir_modello"] = Path.Combine(paths.ModelsDirectory, "medgemma-2-e4b"),
            ["porta"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture), ["ctx"] = "8192", ["cap"] = "", ["py"] = python,
        }.ToJsonString());
        var options = MedAgentConfiguration.Load(paths);
        using var host = new ModelHost(options.Model, paths);
        try
        {
            var failure = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => host.StartAsync());

            // Il motivo arriva com'è scritto dal router, accenti compresi.
            StringAssert.StartsWith(failure.Message, "Il modello non è partito:", failure.Message);
            StringAssert.Contains(failure.Message, "server.log");
        }
        finally
        {
            await host.StopAsync();
            try
            {
                Directory.Delete(home, recursive: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Cartella temporanea.
            }
        }
    }
}
