using System.Globalization;
using System.Text.RegularExpressions;

namespace MedAgent.Core.Recipes;

/// <summary>
/// I modelli delle ricette: <c>{{ nome }}</c> con i filtri <c>indent(n)</c>, <c>trim</c>,
/// <c>upper</c>, <c>lower</c> (FR-061). È la parte della sintassi Jinja che le ricette usano.
/// </summary>
public static partial class TemplateRenderer
{
    /// <summary>I nomi delle variabili usate nel modello.</summary>
    public static IReadOnlySet<string> FindVariables(string? template)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in Expression().Matches(template ?? ""))
        {
            names.Add(match.Groups["name"].Value);
        }

        return names;
    }

    /// <summary>Sostituisce le variabili. Una variabile senza valore o un filtro sconosciuto sono errori.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string> values) =>
        Expression().Replace(template, match =>
        {
            var name = match.Groups["name"].Value;
            if (!values.TryGetValue(name, out var value))
            {
                throw new RecipeException($"Il parametro \"{name}\" non ha un valore.");
            }

            foreach (Capture filter in match.Groups["filter"].Captures)
            {
                value = Apply(filter.Value.Trim(), value);
            }

            return value;
        });

    private static string Apply(string filter, string value)
    {
        var indent = IndentFilter().Match(filter);
        if (indent.Success)
        {
            // Come in Jinja: rientra tutte le righe tranne la prima.
            var spaces = new string(' ', int.Parse(indent.Groups[1].Value, CultureInfo.InvariantCulture));
            return value.ReplaceLineEndings("\n").Replace("\n", "\n" + spaces, StringComparison.Ordinal);
        }

        return filter switch
        {
            "trim" => value.Trim(),
            "upper" => value.ToUpper(CultureInfo.CurrentCulture),
            "lower" => value.ToLower(CultureInfo.CurrentCulture),
            _ => throw new RecipeException($"Il filtro \"{filter}\" non è tra quelli che MedAgent conosce (indent, trim, upper, lower)."),
        };
    }

    [GeneratedRegex(@"\{\{\s*(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*(?:\|\s*(?<filter>[a-z]+(?:\(\s*\d+\s*\))?)\s*)*\}\}")]
    private static partial Regex Expression();

    [GeneratedRegex(@"^indent\(\s*(\d+)\s*\)$")]
    private static partial Regex IndentFilter();
}
