using System.Globalization;
using System.Text.Json;

namespace MedAgent.Core.Tools;

/// <summary>Legge gli argomenti di una chiamata prima che parta: servono a dire in parole che cosa farà.</summary>
public static class ToolArguments
{
    public static string Text(this IDictionary<string, object?> arguments, string name)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        return arguments.TryGetValue(name, out var value)
            ? value switch
            {
                null => "",
                JsonElement { ValueKind: JsonValueKind.String } element => element.GetString() ?? "",
                JsonElement element => element.GetRawText(),
                _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
            }
            : "";
    }

    public static int? Number(this IDictionary<string, object?> arguments, string name) =>
        int.TryParse(arguments.Text(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;
}
