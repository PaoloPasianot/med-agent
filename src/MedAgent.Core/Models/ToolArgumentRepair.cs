using System.Text.Json;

namespace MedAgent.Core.Models;

/// <summary>
/// Legge gli argomenti di una chiamata a uno strumento come li scrive un modello piccolo:
/// vuoti, dentro un blocco di codice, o codificati due volte (FR-003).
/// </summary>
internal static class ToolArgumentRepair
{
    private const int MaxUnwrap = 3;

    /// <summary>Toglie il prefisso che alcuni modelli mettono al nome dello strumento.</summary>
    public static string NormalizeName(string name)
    {
        foreach (var prefix in (ReadOnlySpan<string>)["functions.", "functions:"])
        {
            if (name.StartsWith(prefix, StringComparison.Ordinal))
            {
                return name[prefix.Length..];
            }
        }

        return name;
    }

    /// <summary>Gli argomenti come dizionario, oppure <c>null</c> e il motivo per cui non si leggono.</summary>
    public static IDictionary<string, object?>? Parse(string? raw, out string? error)
    {
        error = null;
        var text = StripCodeFence(raw?.Trim() ?? "");
        if (text.Length == 0)
        {
            return new Dictionary<string, object?>();
        }

        try
        {
            for (var level = 0; level <= MaxUnwrap; level++)
            {
                using var document = JsonDocument.Parse(text);
                var root = document.RootElement;
                if (root.ValueKind == JsonValueKind.Object)
                {
                    var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
                    foreach (var property in root.EnumerateObject())
                    {
                        arguments[property.Name] = property.Value.Clone();
                    }

                    return arguments;
                }

                if (root.ValueKind != JsonValueKind.String)
                {
                    error = "Gli argomenti dello strumento devono essere un oggetto JSON, per esempio {\"path\": \"...\"}.";
                    return null;
                }

                // Una stringa che contiene JSON: argomenti codificati due volte.
                text = root.GetString() ?? "";
            }
        }
        catch (JsonException)
        {
            // Sotto: il messaggio per il modello.
        }

        error = "Gli argomenti dello strumento non sono JSON valido. Correggili e riprova con un solo oggetto JSON.";
        return null;
    }

    private static string StripCodeFence(string text)
    {
        if (!text.StartsWith("```", StringComparison.Ordinal))
        {
            return text;
        }

        var firstLineEnd = text.IndexOf('\n', StringComparison.Ordinal);
        var lastFence = text.LastIndexOf("```", StringComparison.Ordinal);
        return firstLineEnd > 0 && lastFence > firstLineEnd ? text[(firstLineEnd + 1)..lastFence].Trim() : text;
    }
}
