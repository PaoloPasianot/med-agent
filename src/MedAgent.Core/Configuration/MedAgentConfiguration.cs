using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace MedAgent.Core.Configuration;

/// <summary>Compone la configurazione: motore, impostazioni del medico, variabili d'ambiente (FR-080).</summary>
public static class MedAgentConfiguration
{
    public const string EnvironmentPrefix = "MEDAGENT_";

    public static IConfigurationRoot Build(AppPaths paths)
    {
        var builder = new ConfigurationBuilder()
            .AddInMemoryCollection(EngineConfigReader.Read(paths));
        if (IsReadableJson(paths.SettingsFile))
        {
            builder.AddJsonFile(paths.SettingsFile, optional: true, reloadOnChange: false);
        }

        builder.AddEnvironmentVariables(EnvironmentPrefix);
        return builder.Build();
    }

    /// <summary>Legge le opzioni e le controlla; un valore sbagliato è nominato nell'errore.</summary>
    public static MedAgentOptions Load(AppPaths paths)
    {
        var configuration = Build(paths);
        var options = new MedAgentOptions();
        configuration.Bind(options);

        // La variabile storica del pacchetto: MEDAGENT_RETE=si riapre la rete ai comandi.
        if (string.Equals(Environment.GetEnvironmentVariable("MEDAGENT_RETE"), "si", StringComparison.OrdinalIgnoreCase))
        {
            options.Tools.NetworkEnabled = true;
        }

        var result = new MedAgentOptionsValidator().Validate(null, options);
        if (result.Failed)
        {
            throw new OptionsValidationException(nameof(MedAgentOptions), typeof(MedAgentOptions), result.Failures);
        }

        return options;
    }

    // Un file di impostazioni rovinato non impedisce l'avvio (NFR-4).
    private static bool IsReadableJson(string file)
    {
        if (!File.Exists(file))
        {
            return false;
        }

        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            return true;
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException)
        {
            return false;
        }
    }
}
