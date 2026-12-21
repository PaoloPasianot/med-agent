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

        Copy("modello_id", "Model:RecordsModelId");
        Copy("py", "Tools:Python");
        if (!values.TryGetValue("py", out var python) || python.Length == 0)
        {
            return result;
        }

        var port = values.GetValueOrDefault("porta", "8000");
        var context = values.GetValueOrDefault("ctx", "8192");
        var cap = values.GetValueOrDefault("cap", "");
        List<string> arguments;
        if (File.Exists(paths.RouterScript))
        {
            // Il pacchetto con il router: i modelli si accendono e si spengono come fa lo script medagent,
            // così l'applicazione e il comando medagent non si contendono la porta.
            // "-X utf8": quel che il router dice (per esempio perché un modello non parte) arriva in
            // UTF-8 anche su Windows, dove altrimenti userebbe la codifica locale e le lettere
            // accentate si rovinerebbero.
            arguments = ["-X", "utf8", "-I", paths.RouterScript, "avvia", "--casa", paths.Home, "--porta", port, "--ctx", context, "--cap=" + cap, "--profilo", "veloce"];
            result["Model:StartCommandReturns"] = "true";
            Set("Model:StopArguments", ["-X", "utf8", "-I", paths.RouterScript, "ferma", "--casa", paths.Home, "--porta", port]);
        }
        else if (values.TryGetValue("dir_modello", out var modelDirectory) && modelDirectory.Length > 0)
        {
            // Il pacchetto di prima del router: il motore lanciato direttamente.
            arguments =
            [
                Path.Combine(paths.Home, "colibri", "c", "coli"), "serve",
                "--model", modelDirectory,
                "--ctx", context,
                "--port", port,
                "--model-id", values.GetValueOrDefault("modello_id", "medgemma"),
            ];
            if (cap.Length > 0)
            {
                arguments.Add("--cap");
                arguments.Add(cap);
            }
        }
        else
        {
            return result;
        }

        result["Model:StartCommand"] = python;
        Set("Model:StartArguments", arguments);
        return result;

        void Set(string key, List<string> list)
        {
            for (var i = 0; i < list.Count; i++)
            {
                result[string.Create(CultureInfo.InvariantCulture, $"{key}:{i}")] = list[i];
            }
        }
    }
}
