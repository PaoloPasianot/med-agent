using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MedAgent.Presentation.Markdown;

public enum MarkdownBlockKind
{
    Paragraph,
    Heading,
    ListItem,
    CodeBlock,
    Quote,
    Table,
    Rule,
}

/// <summary>Un tratto di testo con il suo stile.</summary>
public sealed record MarkdownInline(string Text, bool Bold = false, bool Italic = false, bool Code = false);

/// <summary>Un blocco di una risposta: un paragrafo, un titolo, una voce di elenco, una tabella…</summary>
/// <param name="Kind">Che blocco è.</param>
/// <param name="Inlines">Il testo, a tratti.</param>
/// <param name="Level">Per un titolo, da 1 a 6; per una voce di elenco, il rientro da 0.</param>
/// <param name="Marker">Per una voce di elenco: "•" oppure "1.".</param>
/// <param name="Rows">Per una tabella: le righe, cella per cella, senza la riga dei trattini.</param>
public sealed record MarkdownBlock(
    MarkdownBlockKind Kind,
    IReadOnlyList<MarkdownInline> Inlines,
    int Level = 0,
    string? Marker = null,
    IReadOnlyList<IReadOnlyList<string>>? Rows = null)
{
    /// <summary>Il testo del blocco senza stili.</summary>
    public string PlainText => string.Concat(Inlines.Select(i => i.Text));
}

/// <summary>
/// Legge il Markdown che scrivono i modelli (FR-201): titoli, grassetto, corsivo, codice, elenchi,
/// citazioni, tabelle. Un segno lasciato aperto resta testo: mentre la risposta arriva non salta niente.
/// </summary>
public static partial class MarkdownParser
{
    public static IReadOnlyList<MarkdownBlock> Parse(string? text)
    {
        var blocks = new List<MarkdownBlock>();
        var lines = (text ?? "").ReplaceLineEndings("\n").Split('\n');
        var paragraph = new List<string>();

        void FlushParagraph()
        {
            if (paragraph.Count > 0)
            {
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Paragraph, ParseInlines(string.Join('\n', paragraph))));
                paragraph.Clear();
            }
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var trimmed = line.Trim();
            if (trimmed.StartsWith("```", StringComparison.Ordinal))
            {
                // Un blocco di codice; se non è ancora chiuso (la risposta sta arrivando) arriva fino in fondo.
                FlushParagraph();
                var code = new List<string>();
                for (i++; i < lines.Length && !lines[i].Trim().StartsWith("```", StringComparison.Ordinal); i++)
                {
                    code.Add(lines[i]);
                }

                blocks.Add(new MarkdownBlock(MarkdownBlockKind.CodeBlock, [new MarkdownInline(string.Join('\n', code), Code: true)]));
            }
            else if (trimmed.Length == 0)
            {
                FlushParagraph();
            }
            else if (Heading().Match(trimmed) is { Success: true } heading)
            {
                FlushParagraph();
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Heading, ParseInlines(heading.Groups[2].Value.TrimEnd('#', ' ')), heading.Groups[1].Length));
            }
            else if (Rule().IsMatch(trimmed))
            {
                FlushParagraph();
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Rule, []));
            }
            else if (ListItem().Match(line) is { Success: true } item)
            {
                FlushParagraph();
                var marker = char.IsDigit(item.Groups[2].Value[0]) ? item.Groups[2].Value.TrimEnd(')', '.') + "." : "•";
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.ListItem, ParseInlines(item.Groups[3].Value), item.Groups[1].Value.Replace("\t", "  ", StringComparison.Ordinal).Length / 2, marker));
            }
            else if (trimmed.StartsWith('>'))
            {
                FlushParagraph();
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Quote, ParseInlines(trimmed[1..].TrimStart())));
            }
            else if (trimmed.StartsWith('|') && trimmed.Count(c => c == '|') >= 2)
            {
                FlushParagraph();
                var rows = new List<IReadOnlyList<string>>();
                for (; i < lines.Length && lines[i].Trim().StartsWith('|'); i++)
                {
                    var cells = lines[i].Trim().Trim('|').Split('|').Select(c => c.Trim()).ToList();
                    if (!cells.All(c => TableDivider().IsMatch(c)))
                    {
                        rows.Add([.. cells.Select(c => string.Concat(ParseInlines(c).Select(part => part.Text)))]);
                    }
                }

                i--;
                blocks.Add(new MarkdownBlock(MarkdownBlockKind.Table, [], Rows: rows));
            }
            else if (blocks.Count > 0 && paragraph.Count == 0 && line.StartsWith(' ') && blocks[^1].Kind == MarkdownBlockKind.ListItem)
            {
                // Una riga rientrata sotto una voce di elenco la continua.
                var previous = blocks[^1];
                blocks[^1] = previous with { Inlines = [.. previous.Inlines, new MarkdownInline(" "), .. ParseInlines(trimmed)] };
            }
            else
            {
                paragraph.Add(trimmed);
            }
        }

        FlushParagraph();
        return blocks;
    }

    /// <summary>Una tabella come testo a colonne allineate, per un carattere a larghezza fissa.</summary>
    public static string FormatTable(IReadOnlyList<IReadOnlyList<string>> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var columns = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        var widths = Enumerable.Range(0, columns).Select(c => rows.Max(r => c < r.Count ? new StringInfo(r[c]).LengthInTextElements : 0)).ToArray();
        var text = new StringBuilder();
        for (var r = 0; r < rows.Count; r++)
        {
            var cells = Enumerable.Range(0, columns).Select(c => (c < rows[r].Count ? rows[r][c] : "").PadRight(widths[c]));
            text.Append(string.Join("  ", cells).TrimEnd());
            if (r == 0 && rows.Count > 1)
            {
                text.Append('\n').Append(string.Join("  ", widths.Select(w => new string('─', Math.Max(w, 1)))));
            }

            if (r < rows.Count - 1)
            {
                text.Append('\n');
            }
        }

        return text.ToString();
    }

    /// <summary>Grassetto, corsivo, codice e collegamenti dentro una riga.</summary>
    public static IReadOnlyList<MarkdownInline> ParseInlines(string text)
    {
        var result = new List<MarkdownInline>();
        Scan(text ?? "", bold: false, italic: false, result);
        return Merge(result);
    }

    private static void Scan(string text, bool bold, bool italic, List<MarkdownInline> result)
    {
        var plain = new StringBuilder();
        void Flush()
        {
            if (plain.Length > 0)
            {
                result.Add(new MarkdownInline(plain.ToString(), bold, italic));
                plain.Clear();
            }
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\\' && i + 1 < text.Length && "*_`[]\\#|>".Contains(text[i + 1], StringComparison.Ordinal))
            {
                plain.Append(text[++i]);
            }
            else if (c == '`' && text.IndexOf('`', i + 1) is var end and > 0)
            {
                Flush();
                result.Add(new MarkdownInline(text[(i + 1)..end], bold, italic, Code: true));
                i = end;
            }
            else if ((c is '*' or '_') && i + 2 < text.Length && text[i + 1] == c && text[i + 2] == c
                && text.IndexOf(new string(c, 3), i + 3, StringComparison.Ordinal) is var triple and > 0 && triple > i + 3)
            {
                // Tre segni: grassetto e corsivo insieme.
                Flush();
                Scan(text[(i + 3)..triple], bold: true, italic: true, result);
                i = triple + 2;
            }
            else if ((c is '*' or '_') && i + 1 < text.Length && text[i + 1] == c
                && text.IndexOf(new string(c, 2), i + 2, StringComparison.Ordinal) is var close and > 0 && close > i + 2)
            {
                Flush();
                Scan(text[(i + 2)..close], bold: true, italic, result);
                i = close + 1;
            }
            else if ((c is '*' or '_') && IsOpening(text, i) && FindClosing(text, i) is var single and > 0)
            {
                Flush();
                Scan(text[(i + 1)..single], bold, italic: true, result);
                i = single;
            }
            else if (c == '[' && Link().Match(text, i) is { Success: true } link && link.Index == i)
            {
                // Un collegamento non si apre (niente rete): si mostra il testo con l'indirizzo accanto.
                var label = link.Groups[1].Value;
                var address = link.Groups[2].Value;
                plain.Append(label == address ? label : $"{label} ({address})");
                i += link.Length - 1;
            }
            else
            {
                plain.Append(c);
            }
        }

        Flush();
    }

    // Un asterisco apre il corsivo solo se è attaccato a una parola: "2 * 3" e "a_b" restano come sono.
    private static bool IsOpening(string text, int index) =>
        index + 1 < text.Length && !char.IsWhiteSpace(text[index + 1]) && text[index + 1] != text[index]
        && (text[index] == '*' || index == 0 || !char.IsLetterOrDigit(text[index - 1]));

    private static int FindClosing(string text, int open)
    {
        for (var i = open + 2; i < text.Length; i++)
        {
            if (text[i] == text[open] && !char.IsWhiteSpace(text[i - 1])
                && (text[open] == '*' || i + 1 == text.Length || !char.IsLetterOrDigit(text[i + 1])))
            {
                return i;
            }
        }

        return -1;
    }

    private static List<MarkdownInline> Merge(List<MarkdownInline> parts)
    {
        var merged = new List<MarkdownInline>();
        foreach (var part in parts)
        {
            if (merged.Count > 0 && merged[^1] is var last && (last.Bold, last.Italic, last.Code) == (part.Bold, part.Italic, part.Code))
            {
                merged[^1] = last with { Text = last.Text + part.Text };
            }
            else
            {
                merged.Add(part);
            }
        }

        return merged;
    }

    [GeneratedRegex(@"^(#{1,6})\s+(.+)$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^(-{3,}|\*{3,}|_{3,})$")]
    private static partial Regex Rule();

    [GeneratedRegex(@"^(\s*)([-*+]|\d{1,3}[.)])\s+(.*)$")]
    private static partial Regex ListItem();

    [GeneratedRegex(@"^:?-{2,}:?$")]
    private static partial Regex TableDivider();

    [GeneratedRegex(@"\[([^\]]+)\]\(([^)\s]+)\)")]
    private static partial Regex Link();
}
