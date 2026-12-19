using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MedAgent.Core.Records;

/// <summary>
/// Le funzioni sul testo che servono alla scheda: numeri scritti all'italiana, date, confronto di
/// parole senza accenti. È la traduzione fedele di <c>pacchetto/scheda.py</c>: le prove la
/// confrontano con quella, caso per caso (FR-240).
/// </summary>
internal static partial class RecordText
{
    public const string NumberPattern = @"-?\d+(?:[.,]\d+)?";

    /// <summary>Il numero scritto nel testo, all'italiana (1.234,5) o con il punto decimale; <c>null</c>
    /// se non è un numero o se è ambiguo (2.310 può essere duemilatrecentodieci o due virgola trentuno).</summary>
    public static double? Number(string text)
    {
        var t = text.Trim().Replace(" ", "", StringComparison.Ordinal);
        if (ThousandsWithDecimals().IsMatch(t) || ManyThousands().IsMatch(t))
        {
            return Parse(t.Replace(".", "", StringComparison.Ordinal).Replace(',', '.'));
        }

        if (OneThousandsGroup().IsMatch(t))
        {
            return null;
        }

        return PlainNumber().IsMatch(t) ? Parse(t.Replace(',', '.')) : null;
    }

    /// <summary>Una data gg/mm/aaaa (anche con punti o trattini), o <c>null</c>.</summary>
    public static DateOnly? Date(string? text)
    {
        var match = DatePattern().Match(text ?? "");
        if (!match.Success)
        {
            return null;
        }

        var (day, month, year) = (Int(match.Groups[1].Value), Int(match.Groups[2].Value), Int(match.Groups[3].Value));
        return year is >= 1 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month)
            ? new DateOnly(year, month, day)
            : null;
    }

    public static string WithoutAccents(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c);
            }
        }

        return builder.ToString();
    }

    /// <summary>Per confrontare parole: minuscole, senza accenti, senza la vocale finale (assente, assenti).</summary>
    public static string Stem(string text) => FinalVowel().Replace(WithoutAccents(text.Trim().ToLowerInvariant()), "");

    /// <summary>Minuscole, senza accenti; parentesi, due punti e spazi ripetuti diventano uno spazio.</summary>
    public static string Plain(string text)
    {
        var s = WithoutAccents(text.ToLowerInvariant()).Replace('\u00b5', 'u').Replace('\u03bc', 'u');
        return Separators().Replace(s, " ").Trim();
    }

    /// <summary>Solo lettere e cifre: per vedere se una frase è copiata dal documento, a parte la punteggiatura.</summary>
    public static string Letters(string text) => NotLetters().Replace(WithoutAccents(text.ToLowerInvariant()), "");

    public static IEnumerable<string> Words(string text) => Word().Matches(WithoutAccents(text.ToLowerInvariant())).Select(m => m.Value);

    public static IEnumerable<string> Numbers(string text) => NumberToken().Matches(text).Select(m => m.Value.TrimEnd('.', ',', '/'));

    /// <summary>Due valori scritti in modo diverso ma uguali: "4,40" e "4.4".</summary>
    public static bool SameValue(string a, string b)
    {
        a = a.Trim().TrimEnd('.', ',', '/').Replace(" ", "", StringComparison.Ordinal);
        b = b.Trim().TrimEnd('.', ',', '/').Replace(" ", "", StringComparison.Ordinal);
        if (a == b)
        {
            return true;
        }

        var (na, nb) = (Number(a), Number(b));
        return na is not null && na == nb;
    }

    private static double? Parse(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;

    private static int Int(string text) => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1;

    [GeneratedRegex(@"\A-?\d{1,3}(\.\d{3})+,\d+\z")]
    private static partial Regex ThousandsWithDecimals();

    [GeneratedRegex(@"\A-?\d{1,3}(\.\d{3}){2,}\z")]
    private static partial Regex ManyThousands();

    [GeneratedRegex(@"\A-?\d{1,3}\.\d{3}\z")]
    private static partial Regex OneThousandsGroup();

    [GeneratedRegex(@"\A" + NumberPattern + @"\z")]
    private static partial Regex PlainNumber();

    [GeneratedRegex(@"(?<!\d)(\d{1,2})[/.\-](\d{1,2})[/.\-](\d{4})(?!\d)")]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"[aeiou]$")]
    private static partial Regex FinalVowel();

    [GeneratedRegex("[\\s()\\[\\]{}:;|=\"'\u2018\u2019\u201c\u201d]+")]
    private static partial Regex Separators();

    [GeneratedRegex(@"[^a-z0-9]+")]
    private static partial Regex NotLetters();

    [GeneratedRegex(@"[a-z]{4,}")]
    private static partial Regex Word();

    [GeneratedRegex(@"\d[\d.,/]*")]
    private static partial Regex NumberToken();
}

/// <summary>Il codice fiscale: carattere di controllo, data di nascita e sesso che contiene.</summary>
public static partial class FiscalCode
{
    private const string OddCharacters = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Omocodia = "LMNPQRSTUV";
    private const string Months = "ABCDEHLMPRST";
    private static readonly int[] OddValues =
        [1, 0, 5, 7, 9, 13, 15, 17, 19, 21, 1, 0, 5, 7, 9, 13, 15, 17, 19, 21, 2, 4, 18, 20, 11, 3, 6, 8, 12, 14, 16, 10, 22, 25, 24, 23];

    /// <summary>Ha la forma di un codice fiscale (il carattere di controllo non è guardato).</summary>
    public static bool HasShape(string code) => Shape().Match(code.ToUpperInvariant()) is { Success: true } m && m.Length == code.Length;

    /// <summary>Vero se il carattere di controllo torna.</summary>
    public static bool IsValid(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        var cf = code.ToUpperInvariant();
        if (!HasShape(cf))
        {
            return false;
        }

        var sum = 0;
        for (var i = 0; i < 15; i++)
        {
            var c = cf[i];
            sum += i % 2 == 0 ? OddValues[OddCharacters.IndexOf(c, StringComparison.Ordinal)] : char.IsAsciiDigit(c) ? c - '0' : c - 'A';
        }

        return (char)('A' + (sum % 26)) == cf[15];
    }

    /// <summary>Data di nascita e sesso scritti nel codice. Il secolo non c'è: si prende la data più
    /// recente che non sia nel futuro.</summary>
    public static (DateOnly? Birth, string Sex) Birth(string code, DateOnly today)
    {
        ArgumentNullException.ThrowIfNull(code);
        var cf = code.ToUpperInvariant();
        var digits = string.Concat((cf[6..8] + cf[9..11]).Select(c => Omocodia.IndexOf(c, StringComparison.Ordinal) is >= 0 and var i ? (char)('0' + i) : c));
        var (year2, day) = (int.Parse(digits[..2], CultureInfo.InvariantCulture), int.Parse(digits[2..], CultureInfo.InvariantCulture));
        var sex = day > 40 ? "F" : "M";
        day -= day > 40 ? 40 : 0;
        var year = today.Year - (today.Year % 100) + year2;
        var month = Months.IndexOf(cf[8], StringComparison.Ordinal) + 1;
        if (!IsDate(year, month, day))
        {
            return (null, sex);
        }

        var birth = new DateOnly(year, month, day);
        if (birth > today)
        {
            if (!IsDate(year - 100, month, day))
            {
                return (null, sex);
            }

            birth = new DateOnly(year - 100, month, day);
        }

        return (birth, sex);
    }

    /// <summary>I codici fiscali validi scritti nel testo, senza ripetizioni, nell'ordine in cui compaiono.</summary>
    public static IReadOnlyList<string> FindAll(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var found = new List<string>();
        foreach (Match match in Shape().Matches(text.ToUpperInvariant()))
        {
            if (IsValid(match.Value) && !found.Contains(match.Value))
            {
                found.Add(match.Value);
            }
        }

        return found;
    }

    internal static bool AnyShape(string text) => Shape().IsMatch(text.ToUpperInvariant());

    private static bool IsDate(int year, int month, int day) =>
        year is >= 1 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month);

    [GeneratedRegex(@"(?<![A-Z0-9])[A-Z]{6}[0-9LMNPQRSTUV]{2}[ABCDEHLMPRST][0-9LMNPQRSTUV]{2}[A-Z][0-9LMNPQRSTUV]{3}[A-Z](?![A-Z0-9])")]
    private static partial Regex Shape();
}

/// <summary>L'intervallo di riferimento scritto nel documento accanto a un esame.</summary>
/// <param name="Min">Il minimo, se c'è.</param>
/// <param name="Max">Il massimo, se c'è.</param>
/// <param name="Inclusive">Gli estremi sono compresi.</param>
public sealed partial record ReferenceRange(double? Min, double? Max, bool Inclusive)
{
    /// <summary>L'intervallo scritto in <paramref name="reference"/>; <c>null</c> dove manca o non si capisce.</summary>
    public static ReferenceRange? Parse(string reference)
    {
        ArgumentNullException.ThrowIfNull(reference);
        var r = reference.Trim().ToLowerInvariant().Replace("≤", "<=", StringComparison.Ordinal).Replace("≥", ">=", StringComparison.Ordinal);
        if (StartsFromOrBetween().IsMatch(r))
        {
            r = FromOrBetween().Replace(r, "").Replace(" e ", " - ", StringComparison.Ordinal);
        }

        r = UpTo().Replace(r, "<=");
        r = LessThan().Replace(r, "<");
        r = MoreThan().Replace(r, ">");
        var range = Range().Match(r);
        if (range.Success)
        {
            var (low, high) = (RecordText.Number(range.Groups[1].Value), RecordText.Number(range.Groups[2].Value));
            return low is not null && high is not null && low <= high ? new ReferenceRange(low, high, true) : null;
        }

        var limit = Limit().Match(r);
        if (limit.Success && RecordText.Number(limit.Groups[2].Value) is { } number)
        {
            var inclusive = limit.Groups[1].Value.EndsWith('=');
            return limit.Groups[1].Value[0] == '<' ? new ReferenceRange(null, number, inclusive) : new ReferenceRange(number, null, inclusive);
        }

        return null;
    }

    /// <summary>Il valore è fuori dall'intervallo? <c>null</c> se manca il valore o l'intervallo. È
    /// aritmetica su due numeri del documento, non un giudizio clinico.</summary>
    public static bool? IsOutside(double? value, ReferenceRange? range)
    {
        if (value is not { } v || range is null)
        {
            return null;
        }

        if (range.Min is { } min && (v < min || (v == min && !range.Inclusive)))
        {
            return true;
        }

        return range.Max is { } max && (v > max || (v == max && !range.Inclusive));
    }

    [GeneratedRegex(@"\A(da|tra)\s")]
    private static partial Regex StartsFromOrBetween();

    [GeneratedRegex(@"^(da|tra)\s+")]
    private static partial Regex FromOrBetween();

    [GeneratedRegex(@"\bfino\s+a\b")]
    private static partial Regex UpTo();

    [GeneratedRegex(@"\b(inferiore|minore)\s+(a|di)\b|\bmax\.?")]
    private static partial Regex LessThan();

    [GeneratedRegex(@"\b(superiore|maggiore|oltre)\s*(a|di)?\b|\bmin\.?")]
    private static partial Regex MoreThan();

    [GeneratedRegex(@"\A(" + RecordText.NumberPattern + @")\s*(?:-|–|—|÷|\ba\b)\s*(" + RecordText.NumberPattern + @")\z")]
    private static partial Regex Range();

    [GeneratedRegex(@"\A(<=?|>=?)\s*(?:a|di)?\s*(" + RecordText.NumberPattern + @")\z")]
    private static partial Regex Limit();
}
