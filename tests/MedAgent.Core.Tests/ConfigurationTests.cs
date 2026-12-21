using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using Microsoft.Extensions.Options;

namespace MedAgent.Core.Tests;

[TestClass]
[DoNotParallelize]
public sealed class ConfigurationTests
{
    private static AppPaths NewHome() => new(Directory.CreateTempSubdirectory("medagent-config-").FullName);

    [TestMethod]
    [Description("FR-080: la configurazione del motore scritta dall'installazione di Windows diventa porta, modello, contesto e comando di avvio.")]
    public void Legge_la_configurazione_del_motore_di_Windows()
    {
        var paths = NewHome();
        File.WriteAllText(paths.EngineConfigJson, """
            { "py": "C:\\Python312\\python.exe", "porta": 8123, "modello_id": "medgemma-2-e4b", "dir_modello": "C:\\medagent\\modelli\\e4b", "ctx": 16384, "cap": "avx2" }
            """);

        var options = MedAgentConfiguration.Load(paths);

        Assert.AreEqual(8123, options.Model.Port);
        Assert.AreEqual("medgemma-2-e4b", options.Model.ModelId);
        Assert.AreEqual(16384, options.Model.ContextTokens);
        Assert.AreEqual("C:\\Python312\\python.exe", options.Model.StartCommand);
        CollectionAssert.AreEqual(
            (string[])[Path.Combine(paths.Home, "colibri", "c", "coli"), "serve", "--model", "C:\\medagent\\modelli\\e4b", "--ctx", "16384", "--port", "8123", "--model-id", "medgemma-2-e4b", "--cap", "avx2"],
            options.Model.StartArguments.ToArray());
        Assert.AreEqual(new Uri("http://127.0.0.1:8123/v1/"), options.Model.Endpoint);
        Assert.IsFalse(options.Model.StartCommandReturns, "senza router il motore resta acceso finché gira");
        Assert.IsEmpty(options.Model.StopArguments);
    }

    [TestMethod]
    [Description("FR-080, FR-212: se il pacchetto ha il router dei modelli, l'agente li accende e li spegne come fa lo script medagent (router.py avvia e ferma), non lanciando il motore sulla porta del router; le schede chiedono sempre il modello veloce.")]
    public void Con_il_router_i_modelli_passano_da_lui()
    {
        var paths = NewHome();
        Directory.CreateDirectory(paths.ToolsDirectory);
        File.WriteAllText(paths.RouterScript, "# router");
        File.WriteAllText(paths.EngineConfigJson, """
            { "py": "C:\\Python312\\python.exe", "porta": "8123", "modello_id": "medgemma-2-e4b", "dir_modello": "C:\\medagent\\modelli\\medgemma-2-e4b", "ctx": "8192", "cap": "" }
            """);

        var model = MedAgentConfiguration.Load(paths).Model;

        Assert.AreEqual("C:\\Python312\\python.exe", model.StartCommand);
        CollectionAssert.AreEqual(
            (string[])["-X", "utf8", "-I", paths.RouterScript, "avvia", "--casa", paths.Home, "--porta", "8123", "--ctx", "8192", "--cap=", "--profilo", "veloce"],
            model.StartArguments.ToArray());
        Assert.IsTrue(model.StartCommandReturns, "router.py avvia torna quando il modello è pronto");
        CollectionAssert.AreEqual((string[])["-X", "utf8", "-I", paths.RouterScript, "ferma", "--casa", paths.Home, "--porta", "8123"], model.StopArguments.ToArray());
        Assert.AreEqual("medgemma-2-e4b", model.ModelId);
        Assert.AreEqual("medgemma-2-e4b", model.RecordsModelId);

        File.WriteAllText(paths.EngineConfigJson, File.ReadAllText(paths.EngineConfigJson).Replace("\"cap\": \"\"", "\"cap\": \"64\"", StringComparison.Ordinal));
        CollectionAssert.Contains(MedAgentConfiguration.Load(paths).Model.StartArguments.ToArray(), "--cap=64");
    }

    [TestMethod]
    [Description("FR-080: su Linux e macOS la configurazione è un file di variabili di shell; le impostazioni del medico e le variabili d'ambiente vincono, in quest'ordine.")]
    public void Compone_le_fonti_nell_ordine_giusto()
    {
        var paths = NewHome();
        File.WriteAllText(paths.EngineConfigShell, "# scritto da installa.sh\nPORTA=\"8001\"\nCTX=\"8192\"\nMODELLO_ID=\"medgemma-2-e4b\"\nDIR_MODELLO=\"/home/m/modelli/e4b\"\nPY=\"python3\"\n");
        File.WriteAllText(paths.SettingsFile, """{ "Agent": { "PermissionMode": "AskAlways", "MaxToolIterations": 4 }, "Tools": { "Disabled": ["shell"] } }""");
        Environment.SetEnvironmentVariable("MEDAGENT_Agent__MaxToolIterations", "6");
        Environment.SetEnvironmentVariable("MEDAGENT_RETE", "si");
        try
        {
            var options = MedAgentConfiguration.Load(paths);

            Assert.AreEqual(8001, options.Model.Port);
            Assert.AreEqual("python3", options.Model.StartCommand);
            Assert.AreEqual(PermissionMode.AskAlways, options.Agent.PermissionMode);
            Assert.AreEqual(6, options.Agent.MaxToolIterations);
            Assert.IsTrue(options.Tools.NetworkEnabled);
            CollectionAssert.AreEqual((string[])["shell"], options.Tools.Disabled.ToArray());
        }
        finally
        {
            Environment.SetEnvironmentVariable("MEDAGENT_Agent__MaxToolIterations", null);
            Environment.SetEnvironmentVariable("MEDAGENT_RETE", null);
        }
    }

    [TestMethod]
    [Description("FR-001, FR-080: un valore sbagliato è nominato nell'errore; un modello fuori dal PC ferma l'avvio.")]
    public void Un_valore_sbagliato_e_nominato()
    {
        var paths = NewHome();
        File.WriteAllText(paths.SettingsFile, """{ "Model": { "Host": "modelli.esempio.it", "MaxOutputTokens": 99999 }, "Agent": { "MaxToolIterations": 0 } }""");

        var error = Assert.ThrowsExactly<OptionsValidationException>(() => MedAgentConfiguration.Load(paths));

        var message = string.Join("\n", error.Failures);
        StringAssert.Contains(message, "Model:Host = \"modelli.esempio.it\"");
        StringAssert.Contains(message, "deve stare su questo PC");
        StringAssert.Contains(message, "Model:MaxOutputTokens = 99999");
        StringAssert.Contains(message, "Agent:MaxToolIterations = 0");
    }

    [TestMethod]
    [Description("NFR-4: file di configurazione rovinati non impediscono l'avvio: valgono i valori predefiniti.")]
    public void I_file_rovinati_non_fermano_l_avvio()
    {
        var paths = NewHome();
        File.WriteAllText(paths.EngineConfigJson, "{ \"porta\": ");
        File.WriteAllText(paths.SettingsFile, "non è json");

        var options = MedAgentConfiguration.Load(paths);

        Assert.AreEqual(8000, options.Model.Port);
        Assert.AreEqual(PermissionMode.AskForChanges, options.Agent.PermissionMode, "la modalità predefinita chiede per le modifiche");
        Assert.IsFalse(options.Tools.NetworkEnabled);
    }

    [TestMethod]
    [Description("FR-104: le scelte fatte dall'interfaccia sono salvate e rilette, senza perdere il resto del file.")]
    public void Salva_le_scelte_del_medico()
    {
        var paths = NewHome();
        File.WriteAllText(paths.SettingsFile, """{ "Model": { "Temperature": 0.3 } }""");
        var options = MedAgentConfiguration.Load(paths);

        var writer = new SettingsWriter(paths, options);
        writer.SetPermissionMode(PermissionMode.AskAlways);
        writer.SetToolEnabled("shell", false);

        Assert.AreEqual(PermissionMode.AskAlways, options.Agent.PermissionMode);
        var reloaded = MedAgentConfiguration.Load(paths);
        Assert.AreEqual(PermissionMode.AskAlways, reloaded.Agent.PermissionMode);
        Assert.AreEqual(0.3f, reloaded.Model.Temperature);
        CollectionAssert.AreEqual((string[])["shell"], reloaded.Tools.Disabled.ToArray());

        new SettingsWriter(paths, reloaded).SetToolEnabled("shell", true);
        Assert.IsEmpty(MedAgentConfiguration.Load(paths).Tools.Disabled);

        // FR-250: la guida vista resta vista.
        Assert.IsFalse(reloaded.Guide.Shown);
        new SettingsWriter(paths, reloaded).SetGuideShown();
        Assert.IsTrue(reloaded.Guide.Shown);
        Assert.IsTrue(MedAgentConfiguration.Load(paths).Guide.Shown);
        Assert.AreEqual(0.3f, MedAgentConfiguration.Load(paths).Model.Temperature);
    }

    [TestMethod]
    [Description("FR-014: il prompt di sistema viene dal file, con le istruzioni del medico e quelle delle estensioni in ordine di nome; è identico a ogni costruzione.")]
    public void Compone_il_prompt_di_sistema()
    {
        var paths = NewHome();
        var builder = new SystemPromptBuilder(new AgentOptions(), paths);
        StringAssert.StartsWith(builder.Build(), "Sei MedAgent");

        Directory.CreateDirectory(Path.GetDirectoryName(paths.DefaultSystemPromptFile)!);
        File.WriteAllText(paths.DefaultSystemPromptFile, "Prompt dello studio.\n");
        File.WriteAllText(paths.DefaultPersonalInstructionsFile, "Dammi del tu.");
        var extensions = new Dictionary<string, string> { ["windows"] = "Usa click con cautela.", ["agenda"] = "Leggi l'agenda." };

        var prompt = builder.Build(extensions);

        Assert.AreEqual(
            "Prompt dello studio.\n\n# Istruzioni del medico\n\nDammi del tu.\n\n# Estensioni\n\n## agenda\n\nLeggi l'agenda.\n\n## windows\n\nUsa click con cautela.",
            prompt);
        Assert.AreEqual(prompt, builder.Build(extensions));
        Assert.AreEqual(
            "<turn-context><current-time>17/12/2026 09:05 +01:00</current-time><working-directory>C:\\Referti</working-directory></turn-context>",
            SystemPromptBuilder.TurnContext(new DateTimeOffset(2026, 12, 17, 9, 5, 30, TimeSpan.FromHours(1)), "C:\\Referti"));
    }

    [TestMethod]
    [Description("S4; FR-083: l'agente sa se il motore risponde; senza comando di avvio lo dice; un motore che muore subito è un errore chiaro.")]
    public async Task Stato_e_avvio_del_motore()
    {
        var paths = NewHome();
        await using var engine = new FakeEngine();
        using var ready = new ModelHost(new ModelOptions { Port = engine.Port }, paths);
        Assert.IsTrue(await ready.IsReadyAsync());
        Assert.IsFalse(ready.CanStart);
        await ready.StartAsync();

        using var off = new ModelHost(new ModelOptions { Port = FakeEngine.FreePort() }, paths);
        Assert.IsFalse(await off.IsReadyAsync());
        StringAssert.Contains((await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => off.StartAsync())).Message, "manca il comando");

        if (!OperatingSystem.IsWindows())
        {
            var dying = new ModelOptions { Port = FakeEngine.FreePort(), StartCommand = "/bin/sh", StartArguments = ["-c", "echo 'modello non trovato' >&2; exit 1"] };
            using var host = new ModelHost(dying, paths) { PollInterval = TimeSpan.FromMilliseconds(50) };
            StringAssert.Contains((await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => host.StartAsync())).Message, "non è partito");
            StringAssert.Contains(File.ReadAllText(Path.Combine(paths.LogDirectory, "server.log")), "modello non trovato");
        }
    }
}
