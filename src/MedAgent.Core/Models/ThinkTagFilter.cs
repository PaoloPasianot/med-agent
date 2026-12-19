using System.Text;

namespace MedAgent.Core.Models;

/// <summary>
/// Separa dal testo in arrivo il ragionamento scritto tra <c>&lt;think&gt;</c> e <c>&lt;/think&gt;</c>,
/// anche quando un tag è spezzato tra due pezzi del flusso (FR-002).
/// </summary>
internal sealed class ThinkTagFilter
{
    private const string Open = "<think>";
    private const string Close = "</think>";

    private readonly StringBuilder _pending = new();
    private bool _insideThinking;

    /// <summary>Riceve un pezzo di testo e restituisce i segmenti pronti: testo o ragionamento.</summary>
    public IReadOnlyList<(string Text, bool IsReasoning)> Feed(string chunk)
    {
        _pending.Append(chunk);
        var segments = new List<(string, bool)>();
        while (true)
        {
            var tag = _insideThinking ? Close : Open;
            var text = _pending.ToString();
            var index = text.IndexOf(tag, StringComparison.Ordinal);
            if (index >= 0)
            {
                Add(segments, text[..index]);
                _pending.Clear().Append(text[(index + tag.Length)..]);
                _insideThinking = !_insideThinking;
                continue;
            }

            // In coda può esserci l'inizio di un tag: resta in attesa del pezzo successivo.
            var keep = PartialTagLength(text, tag);
            Add(segments, text[..^keep]);
            _pending.Clear().Append(text[^keep..]);
            return segments;
        }
    }

    /// <summary>A fine flusso: quello che era rimasto in attesa.</summary>
    public IReadOnlyList<(string Text, bool IsReasoning)> Flush()
    {
        var segments = new List<(string, bool)>();
        Add(segments, _pending.ToString());
        _pending.Clear();
        return segments;
    }

    private static int PartialTagLength(string text, string tag)
    {
        for (var length = Math.Min(tag.Length - 1, text.Length); length > 0; length--)
        {
            if (text.EndsWith(tag[..length], StringComparison.Ordinal))
            {
                return length;
            }
        }

        return 0;
    }

    private void Add(List<(string, bool)> segments, string text)
    {
        if (text.Length > 0)
        {
            segments.Add((text, _insideThinking));
        }
    }
}
