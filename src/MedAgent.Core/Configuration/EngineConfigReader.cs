using System.Globalization;
using System.Text.Json;

namespace MedAgent.Core.Configuration;

/// <summary>
/// Legge la configurazione del motore scritta dall'installazione: <c>medagent.json</c> su Windows,
/// <c>medagent.conf</c> (variabili di shell) su Linux e macOS. Restituisce chiavi di configurazione.
/// </summary>
public static class EngineConfigReader
{
    public static IDictionary<string, string?> Read(AppPaths paths)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (File.Exists(paths.EngineConfigJson))
        {
            ReadJson(paths.EngineConfigJson, values);
        }
        else if (File.Exists(paths.EngineConfigShell))
        {
            ReadShell(paths.EngineConfigShell, values);
        }

        return Map(values, paths);
    }

    private static void ReadJson(string file, Dictionary<string, string> values)
    {
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var property in document.RootElement.EnumerateObject())
            {
                values[property.Name] = property.Value.ValueKind == JsonValueKind.String
                    ? property.Value.GetString() ?? ""
                    : property.Value.GetRawText();
            }
        }
        catch (Exception e) when (e is JsonException or IOException or InvalidOperationException)
        {
            // Un file rovinato non impedisce l'avvio (NFR-4): valgono i valori predefiniti.
        }
    }

    private static void ReadShell(string file, Dictionary<string, string> values)
    {
        foreach (var line in File.ReadLines(file))
        {
            var text = line.Trim();
            var equal = text.IndexOf('=', StringComparison.Ordinal);
            if (equal <= 0 || text.StartsWith('#'))
            {
                continue;
            }

            values[text[..equal].Trim()] = text[(equal + 1)..].Trim().Trim('"', '\'');
        }
    }

    private static Dictionary<string, string?> Map(Dictionary<string, string> values, AppPaths paths)
    {
        var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        void Copy(string from, string to)
        {
            if (values.TryGetValue(from, out var value) && value.Length > 0)
            {
                result[to] = value;
            }
        }

        Copy("porta", "Model:Port");
        Copy("ctx", "Model:ContextTokens");
        Copy("modello_id", "Model:ModelId");

        // Il comando che avvia il motore, come lo compone lo script medagent.
        if (values.TryGetValue("py", out var python) && values.TryGetValue("dir_modello", out var modelDirectory)
            && python.Length > 0 && modelDirectory.Length > 0)
        {
            var arguments = new List<string>
            {
                Path.Combine(paths.Home, "colibri", "c", "coli"), "serve",
                "--model", modelDirectory,
                "--ctx", values.GetValueOrDefault("ctx", "8192"),
                "--port", values.GetValueOrDefault("porta", "8000"),
                "--model-id", values.GetValueOrDefault("modello_id", "medgemma"),
            };
            if (values.TryGetValue("cap", out var cap) && cap.Length > 0)
            {
                arguments.Add("--cap");
                arguments.Add(cap);
            }

            result["Model:StartCommand"] = python;
            for (var i = 0; i < arguments.Count; i++)
            {
                result[string.Create(CultureInfo.InvariantCulture, $"Model:StartArguments:{i}")] = arguments[i];
            }
        }

        return result;
    }
}
