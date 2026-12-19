using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MedAgent.Core.Permissions;

/// <summary>Dove agisce un'azione: un programma di questo PC o un sito.</summary>
public enum PlaceKind
{
    Program,
    Site,
}

/// <summary>Un programma (il nome del processo) o un sito (il nome dell'host).</summary>
/// <param name="Kind">Programma o sito.</param>
/// <param name="Name">Il nome con cui lo si riconosce.</param>
/// <param name="Alias">Per un programma, il nome che il medico legge nel menu Start, se è noto.</param>
public sealed record ActionPlace(PlaceKind Kind, string Name, string? Alias = null);

/// <summary>
/// Dove e su che cosa agisce una chiamata, detto dallo strumento e non dal modello: è quello che
/// decide se un lavoro può procedere senza chiedere (FR-310).
/// </summary>
/// <param name="Places">Tutti i posti toccati: per un collegamento, il sito di adesso e quello a cui porta.</param>
/// <param name="Control">Il nome del controllo.</param>
/// <param name="IsSensitive">Invia, firma, emette, cancella, paga, conferma; o non si sa che cosa fa (FR-311).</param>
public sealed record ActionTarget(IReadOnlyList<ActionPlace> Places, string Control, bool IsSensitive)
{
    /// <summary>
    /// Perché l'azione non si può fare, se lo si sa già (il controllo non c'è più, l'indirizzo non è valido):
    /// torna al modello senza chiedere niente al medico.
    /// </summary>
    public string? Refusal { get; init; }
}

/// <summary>
/// Riconosce dal nome di un controllo le azioni che in un lavoro chiedono sempre il medico (FR-311).
/// Sbaglia volentieri per prudenza: un filtro «Cancella» chiederà conferma anche se è innocuo.
/// </summary>
public static partial class SensitiveActions
{
    public static bool IsSensitive(string? controlName)
    {
        var name = Simplify(controlName);
        return !name.Any(char.IsLetterOrDigit) || Words().IsMatch(name);
    }

    /// <summary>Lo stesso testo, a parte maiuscole, accenti e spazi.</summary>
    public static bool SameText(string? one, string? other) => Simplify(one) == Simplify(other);

    /// <summary>Minuscole, senza accenti e con gli spazi normali: "Sì" e "SI" sono la stessa parola.</summary>
    public static string Simplify(string? text)
    {
        var simple = new StringBuilder();
        foreach (var c in (text ?? "").Normalize(NormalizationForm.FormD))
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(c);
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.Format)
            {
                continue;
            }

            simple.Append(char.IsWhiteSpace(c) ? ' ' : char.ToLowerInvariant(c));
        }

        return simple.ToString().Trim();
    }

    [GeneratedRegex(
        @"\b(?:invi(?:a|are|o)|rispondi|inoltr\w*|sped\w+|trasmett\w*|trasmission\w*|firm(?:a|are|o)|emett\w*|emission\w*|prescriv\w*"
        + @"|cancell\w*|elimin\w*|rimuov\w*|svuot\w*|sovrascriv\w*|annulla(?:re)?\s+\w+|disdi\w*|revoc\w*|prenot\w*"
        + @"|pag(?:a|are|amento|amenti)|acquist\w*|compra(?:re)?|ordina\s+ora|bonific\w*"
        + @"|conferm\w*|accett\w*|approv\w*|autorizz\w*|acconsent\w*|consent\w*|pubblic\w*|condivid\w*|(?:dis)?installa\w*|ok|okay|si|no|non\s+salvare"
        + @"|send|reply|forward|submit|sign|issue|prescribe|delete|remove|discard|overwrite|erase|pay|payment|buy|purchase|checkout"
        + @"|confirm|accept|agree|approve|authorize|allow|publish|post|share|(?:un)?install|yes|don.?t\s+save)\b",
        RegexOptions.CultureInvariant)]
    private static partial Regex Words();
}
