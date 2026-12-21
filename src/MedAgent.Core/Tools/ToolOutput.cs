using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MedAgent.Core.Configuration;
using MedAgent.Core.Diagnostics;

namespace MedAgent.Core.Tools;

/// <summary>Da dove viene una vista con i controlli numerati.</summary>
public enum ScreenKind
{
    Page,
    Window,
}

/// <summary>Una vista dentro il risultato di uno strumento: la riga che dice di che cosa è, e dove comincia.</summary>
public readonly record struct ScreenPart(ScreenKind Kind, string Header, int Start);

/// <summary>Prepara il risultato di uno strumento per il modello (FR-034, FR-036).</summary>
public static partial class ToolOutput
{
    /// <summary>La riga sopra una pagina web.</summary>
    public static string PageHeader(string title, string address) => $"Pagina: {OneLine(title, "(senza titolo)")} — {address}";

    /// <summary>La riga sopra una finestra.</summary>
    public static string WindowHeader(string title) => $"Finestra \"{OneLine(title, "")}\":";

    /// <summary>La pagina o la finestra mostrata in un risultato; <c>null</c> se non ce n'è.</summary>
    public static ScreenPart? FindScreen(string result)
    {
        var found = ScreenHeader().Match(result ?? "");
        return found.Success ? new ScreenPart(found.Value[0] == 'P' ? ScreenKind.Page : ScreenKind.Window, found.Value, found.Index) : null;
    }

    /// <summary>La stessa vista senza i numeri dei controlli.</summary>
    public static string RemoveNumbers(string result, ScreenPart screen)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result[..screen.Start] + ControlNumber().Replace(result[screen.Start..], "- ");
    }

    /// <summary>
    /// Che cosa c'è adesso in una casella. Se c'era altro lo si dice: un modello piccolo scrive cognome, nome e
    /// data uno dopo l'altro nella stessa casella, e non si accorge che ogni volta cancella quello di prima.
    /// </summary>
    public static string Written(string control, string? before, string now) =>
        string.IsNullOrWhiteSpace(before) || OneLine(before, "") == OneLine(now, "")
            ? $"Scritto in {control}."
            : $"Scritto in {control}. Adesso contiene solo «{Cut(now)}»: ha preso il posto di «{Cut(before)}».";

    /// <summary>La casella conteneva già quel testo: riscriverlo non serve, e il modello deve passare ad altro.</summary>
    public static string AlreadyWritten(string control, string text) =>
        $"In {control} c'era già scritto «{Cut(text)}»: non è cambiato niente. Passa all'azione che viene dopo.";

    private static string Cut(string text) => OneLine(text, "") is { Length: > 60 } line ? line[..60] + "…" : OneLine(text, "");

    private static string OneLine(string text, string empty)
    {
        var line = string.Join(' ', RemoveInvisibleTags(text).Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        return line.Length > 0 ? line : empty;
    }

    [GeneratedRegex("^(?:Pagina: .+|Finestra \".*\":)$", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ScreenHeader();

    [GeneratedRegex(@"^\s*\[\d+\] ", RegexOptions.Multiline | RegexOptions.CultureInvariant)]
    private static partial Regex ControlNumber();

    /// <summary>Quanta parte del limite va all'inizio del testo; il resto alla fine.</summary>
    private const double HeadShare = 0.7;

    /// <summary>
    /// Quanto testo di una pagina o di una finestra si mostra per volta: si guarda molte volte in un lavoro, e
    /// ogni volta deve stare in un quarto del contesto (tre caratteri per token, per prudenza).
    /// </summary>
    public static int ScreenLimit(MedAgentOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return Math.Clamp(options.Model.ContextTokens * 3 / 4, 2000, Math.Max(2000, options.Tools.MaxOutputChars));
    }

    /// <summary>Divide quello che c'è in una pagina o in una finestra in parti che stanno nel contesto, senza spezzare le righe.</summary>
    public static IReadOnlyList<string> Split(IReadOnlyList<string> lines, int maxChars)
    {
        ArgumentNullException.ThrowIfNull(lines);
        List<string> parts = [];
        var current = new StringBuilder();
        foreach (var full in lines)
        {
            var line = full.Length > maxChars ? full[..maxChars] + "…" : full;
            if (current.Length > 0 && current.Length + line.Length + 1 > maxChars)
            {
                parts.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0)
            {
                current.Append('\n');
            }

            current.Append(line);
        }

        if (current.Length > 0)
        {
            parts.Add(current.ToString());
        }

        return parts;
    }

    /// <summary>Una parte, con in fondo come chiedere la successiva; <paramref name="empty"/> se non c'è niente da mostrare.</summary>
    public static string Part(IReadOnlyList<string> lines, int part, int maxChars, string tool, string empty)
    {
        var parts = Split(lines, maxChars);
        if (parts.Count == 0)
        {
            return empty;
        }

        var shown = Math.Clamp(part, 1, parts.Count);
        var text = RemoveInvisibleTags(parts[shown - 1]);
        return parts.Count == 1 ? text
            : shown == parts.Count ? string.Create(CultureInfo.InvariantCulture, $"{text}\n(parte {shown} di {parts.Count})")
            : string.Create(CultureInfo.InvariantCulture, $"{text}\n(parte {shown} di {parts.Count}; il seguito con {tool}, part {shown + 1})");
    }

    /// <summary>Toglie i caratteri invisibili e accorcia il testo al limite, tenendo inizio e fine.</summary>
    public static string Prepare(string? text, int maxChars)
    {
        var clean = RemoveInvisibleTags(text ?? "").Trim();
        if (clean.Length == 0)
        {
            return Texts.EmptyToolOutput;
        }

        if (clean.Length <= maxChars)
        {
            return clean;
        }

        var head = (int)(maxChars * HeadShare);
        var tail = maxChars - head;
        var removed = clean.Length - maxChars;
        return string.Create(CultureInfo.InvariantCulture,
            $"{clean[..head]}\n\n[… {removed} caratteri tolti qui: il testo intero ne ha {clean.Length} …]\n\n{clean[^tail..]}");
    }

    /// <summary>
    /// Toglie i caratteri "tag" di Unicode (U+E0000–U+E007F): non si vedono, ma un modello li legge,
    /// e servono a nascondere istruzioni dentro un testo.
    /// </summary>
    public static string RemoveInvisibleTags(string text)
    {
        StringBuilder? builder = null;
        var start = 0;
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (char.IsHighSurrogate(text[i]) && char.IsLowSurrogate(text[i + 1])
                && char.ConvertToUtf32(text[i], text[i + 1]) is >= 0xE0000 and <= 0xE007F)
            {
                builder ??= new StringBuilder(text.Length);
                builder.Append(text, start, i - start);
                start = i + 2;
                i++;
            }
        }

        return builder is null ? text : builder.Append(text, start, text.Length - start).ToString();
    }
}
