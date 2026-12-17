using System.Text;
using System.Text.Json;
using MedAgent.Core.Tools;

namespace MedAgent.Core.Sessions;

/// <summary>Il testo dei messaggi dentro lo stato salvato di una conversazione, per la ricerca (FR-206).</summary>
internal static class SessionText
{
    /// <summary>I testi scritti dal medico e dal modello; non il ragionamento né il contesto del turno.</summary>
    public static string Extract(string stateJson)
    {
        using var document = JsonDocument.Parse(stateJson);
        var text = new StringBuilder();
        Collect(document.RootElement, text);
        return text.ToString();
    }

    private static void Collect(JsonElement element, StringBuilder text)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                if (element.TryGetProperty("$type", out var type) && type.ValueKind == JsonValueKind.String && type.GetString() == "text"
                    && element.TryGetProperty("text", out var value) && value.ValueKind == JsonValueKind.String && !IsHidden(element))
                {
                    text.AppendLine(value.GetString());
                }

                foreach (var property in element.EnumerateObject())
                {
                    Collect(property.Value, text);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    Collect(item, text);
                }

                break;
            case JsonValueKind.String when LooksLikeJson(element.GetString()):
                // Agent Framework può salvare parti dello stato come JSON dentro una stringa.
                try
                {
                    using var nested = JsonDocument.Parse(element.GetString()!);
                    Collect(nested.RootElement, text);
                }
                catch (JsonException)
                {
                    // Era solo un testo che cominciava con una parentesi.
                }

                break;
        }
    }

    private static bool LooksLikeJson(string? value) => value is { Length: > 1 } && value[0] is '{' or '[';

    private static bool IsHidden(JsonElement content) =>
        content.TryGetProperty("additionalProperties", out var properties) && properties.ValueKind == JsonValueKind.Object
        && properties.TryGetProperty(ToolMetadata.HiddenKey, out var hidden) && hidden.ValueKind == JsonValueKind.True;
}
