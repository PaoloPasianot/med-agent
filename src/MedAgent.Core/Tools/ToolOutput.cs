using System.Globalization;
using System.Text;
using MedAgent.Core.Diagnostics;

namespace MedAgent.Core.Tools;

/// <summary>Prepara il risultato di uno strumento per il modello (FR-034, FR-036).</summary>
public static class ToolOutput
{
    /// <summary>Quanta parte del limite va all'inizio del testo; il resto alla fine.</summary>
    private const double HeadShare = 0.7;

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
