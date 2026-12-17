using System.Globalization;
using System.Text.RegularExpressions;

namespace MedAgent.Core.Records;

/// <summary>Il testo del documento, preparato per cercarci le voci della scheda.</summary>
internal sealed partial class DocumentText
{
    private readonly string _plain;
    private readonly string _letters;
    private readonly HashSet<string> _words;
    private readonly HashSet<string> _numbers;

    public DocumentText(string text)
    {
        _plain = RecordText.Plain(text);
        _letters = RecordText.Letters(text);
        _words = [.. RecordText.Words(text)];
        _numbers = [.. RecordText.Numbers(text)];
    }

    /// <summary>Esito e segno del laboratorio. Ok se nel documento il risultato è il primo valore dopo
    /// il nome dell'esame; da controllare se il valore c'è ma non accanto a quel nome; assente se
    /// quel valore nel documento non c'è.</summary>
    public (string Check, string Sign) Exam(string name, string result)
    {
        if (result.Length == 0)
        {
            return (RecordCheck.Missing, "");
        }

        // Il nome intero; se nel documento va a capo a metà, le sue prime parole.
        var words = RecordText.Plain(name).Replace('*', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        for (var count = words.Length; count > 0; count--)
        {
            var start = string.Join(' ', words.Take(count));
            if (start.Length >= 3 && After(start, result) is { } sign)
            {
                return (RecordCheck.Ok, sign);
            }
        }

        var r = RecordText.Plain(result);
        var present = StartsWithNumber().IsMatch(r)
            ? Token().Matches(_plain).Any(token => RecordText.SameValue(token.Value, r))
            : r.Length > 0 && _plain.Contains(r, StringComparison.Ordinal);
        return (present ? RecordCheck.Check : RecordCheck.Missing, "");
    }

    /// <summary>Ok se la frase è copiata dal documento; da controllare se è riscritta con parole e
    /// numeri del documento; assente se contiene parole o numeri che nel documento non ci sono.</summary>
    public string Phrase(string phrase)
    {
        if (phrase.Trim().Length == 0)
        {
            return RecordCheck.Missing;
        }

        if (_letters.Contains(RecordText.Letters(phrase), StringComparison.Ordinal))
        {
            return RecordCheck.Ok;
        }

        return RecordText.Words(phrase).All(_words.Contains) && RecordText.Numbers(phrase).All(_numbers.Contains)
            ? RecordCheck.Check
            : RecordCheck.Missing;
    }

    /// <summary>Se dopo un punto in cui è scritto il nome il primo valore che segue è il risultato: il
    /// segno che il laboratorio ha messo accanto al valore ("" se non c'è). Altrimenti <c>null</c>.</summary>
    private string? After(string name, string result, int within = 70)
    {
        var numeric = StartsWithNumber().IsMatch(result);
        foreach (Match match in Regex.Matches(_plain, "(?<![a-z0-9])" + Regex.Escape(name) + "(?![a-z0-9])"))
        {
            var end = match.Index + match.Length;
            var following = _plain.Substring(end, Math.Min(within, _plain.Length - end));
            Match found;
            if (numeric)
            {
                // Un asterisco prima del valore non conta.
                found = Token().Match(following.Replace('*', ' '));
                if (!found.Success || !RecordText.SameValue(found.Value, result))
                {
                    continue;
                }
            }
            else
            {
                found = Regex.Match(following, @"\A[\W]*" + Regex.Escape(RecordText.Plain(result)) + "(?![a-z0-9])");
                if (!found.Success)
                {
                    continue;
                }
            }

            var sign = SignAfter().Match(following[(found.Index + found.Length)..]);
            return sign.Success ? sign.Groups[1].Value : "";
        }

        return null;
    }

    [GeneratedRegex(@"\A[<>]?\s?\d")]
    private static partial Regex StartsWithNumber();

    [GeneratedRegex(@"(?<![\w.,/])[<>]?\s?\d[\d.,/]*")]
    private static partial Regex Token();

    [GeneratedRegex(@"\A\s?(\*+|[\u2191\u2193]+)")]
    private static partial Regex SignAfter();
}

/// <summary>
/// Dalle voci trascritte dal modello alla scheda, controllando ogni voce sul testo del documento,
/// senza modello (FR-240): un valore deve stare accanto al nome del suo esame, una diagnosi o un
/// farmaco devono essere scritti nel documento; il codice fiscale si cerca nel testo e si
/// controlla; "fuori intervallo" si calcola dal valore e dall'intervallo scritti nel documento.
/// </summary>
public static partial class RecordBuilder
{
    public static DocumentRecord Compose(
        Transcription voices, string text, string format = "", IEnumerable<string>? notes = null, bool ocr = false, DateOnly? today = null)
    {
        ArgumentNullException.ThrowIfNull(voices);
        ArgumentNullException.ThrowIfNull(text);
        var day = today ?? DateOnly.FromDateTime(DateTime.Today);
        var t = new DocumentText(text);
        var record = new DocumentRecord
        {
            Document = new RecordDocument { Format = format, Ocr = ocr, Type = voices.Type, Date = voices.Date, Facility = voices.Facility },
            Patient = new RecordPatient { Name = voices.Patient, Born = voices.Born },
            Warnings = [.. notes ?? []],
        };
        var (document, patient, warnings) = (record.Document, record.Patient, record.Warnings);

        document.DateIso = Iso(RecordText.Date(document.Date));
        if (!string.IsNullOrEmpty(document.Date) && t.Phrase(document.Date) != RecordCheck.Ok)
        {
            warnings.Add($"la data del documento ({document.Date}) non è scritta così nel documento: controllala");
        }

        if (!string.IsNullOrEmpty(patient.Name) && t.Phrase(patient.Name) == RecordCheck.Missing)
        {
            warnings.Add($"il nome del paziente ({patient.Name}) non è scritto così nel documento: controllalo");
        }

        if (string.IsNullOrEmpty(patient.Name))
        {
            warnings.Add("nel documento non ho trovato il nome del paziente");
        }

        // Il codice fiscale non lo trascrive il modello: si cerca nel testo e si controlla.
        var born = RecordText.Date(patient.Born);
        patient.BornIso = Iso(born);
        var codes = FiscalCode.FindAll(text);
        var coherent = codes.Where(code => born is not null && FiscalCode.Birth(code, day).Birth == born).ToList();
        var candidates = coherent.Count > 0 ? coherent : [.. codes];
        if (candidates.Count > 0)
        {
            var chosen = candidates[0];
            patient.FiscalCode = chosen;
            var (birth, sex) = FiscalCode.Birth(chosen, day);
            patient.Sex = sex;
            if (candidates.Distinct(StringComparer.Ordinal).Count() > 1)
            {
                warnings.Add("nel documento ci sono più codici fiscali (" + string.Join(", ", codes) + "): controlla quale è del paziente");
            }

            if (born is not null && birth is not null && birth != born)
            {
                warnings.Add($"la data di nascita trascritta ({patient.Born}) non è quella del codice fiscale {chosen} "
                    + $"({Italian(birth.Value)}): controlla che il documento sia di un solo paziente");
            }
            else if (born is null && birth is not null)
            {
                patient.Born = Italian(birth.Value);
                patient.BornIso = Iso(birth);
                warnings.Add("la data di nascita viene dal codice fiscale: nel documento non l'ho trovata");
            }
        }
        else
        {
            warnings.Add(MentionsFiscalCode().IsMatch(text) && FiscalCode.AnyShape(text)
                ? "nel documento c'è un codice fiscale che non supera il controllo: forse è scritto male"
                : "nel documento non c'è il codice fiscale: il paziente va riconosciuto da nome e data di nascita");
            if (!string.IsNullOrEmpty(patient.Born) && t.Phrase(patient.Born) != RecordCheck.Ok)
            {
                warnings.Add($"la data di nascita ({patient.Born}) non è scritta così nel documento: controllala");
            }
        }

        foreach (var line in voices.Exams)
        {
            var exam = ParseExam(line);
            (exam.Check, var sign) = t.Exam(exam.Name, exam.Result);

            // Il segno del laboratorio, trascritto o ritrovato nel testo.
            exam.Sign = exam.Sign.Length > 0 ? exam.Sign : sign;
            if (exam.OutOfRange is null && exam.Sign.Length > 0)
            {
                // Segnato dal laboratorio, anche se l'intervallo non si calcola.
                exam.OutOfRange = true;
            }

            // Con l'OCR una virgola persa moltiplica il valore per dieci o per cento.
            var limits = ReferenceRange.Parse(exam.Reference);
            exam.Suspect = ocr && exam.Value is { } value && limits is not null
                && ((limits.Max is { } max && max != 0 && value >= 5 * max) || (limits.Min is { } min && min != 0 && value * 5 <= min));
            record.Exams.Add(exam);
        }

        foreach (var line in voices.Diagnoses)
        {
            record.Diagnoses.Add(new RecordStatement { Text = line, Check = t.Phrase(line) });
        }

        foreach (var line in voices.Therapies)
        {
            var therapy = ParseTherapy(line);
            var checks = new List<string> { t.Phrase(therapy.Drug) };
            if (therapy.Dosage.Length > 0)
            {
                checks.Add(t.Phrase(therapy.Dosage));
            }

            therapy.Check = checks.Contains(RecordCheck.Missing) ? RecordCheck.Missing
                : checks.Contains(RecordCheck.Check) ? RecordCheck.Check
                : RecordCheck.Ok;
            record.Therapies.Add(therapy);
        }

        foreach (var line in voices.Advice)
        {
            record.Advice.Add(new RecordStatement { Text = line, Check = t.Phrase(line) });
        }

        if (ocr && record.Exams.Count > 0)
        {
            warnings.Add("il testo viene da una scansione: confronta ogni numero con l'originale, il controllo sul testo non vede gli errori dell'OCR");
        }

        return record;
    }

    /// <summary>Il medico ha corretto a mano il risultato di un esame: resta quello letto dal
    /// documento, e numero e "fuori intervallo" si ricalcolano dal valore nuovo (FR-242).</summary>
    public static RecordExam CorrectExam(RecordExam exam, string result)
    {
        ArgumentNullException.ThrowIfNull(exam);
        ArgumentNullException.ThrowIfNull(result);
        result = Whitespace().Replace(result, " ").Trim();
        exam.ReadResult ??= exam.Result;
        exam.Result = result;
        exam.Corrected = result != exam.ReadResult;
        exam.Value = RecordText.Number(result);
        exam.OutOfRange = ReferenceRange.IsOutside(exam.Value, ReferenceRange.Parse(exam.Reference));
        if (exam.OutOfRange is null && exam.Sign.Length > 0 && exam.Corrected != true)
        {
            exam.OutOfRange = true;
        }

        exam.Suspect = exam.Corrected != true && exam.Suspect;
        return exam;
    }

    /// <summary>Le voci che il medico deve guardare prima delle altre.</summary>
    public static IReadOnlyList<RecordDoubt> ToCheck(DocumentRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var doubts = new List<RecordDoubt>();
        foreach (var exam in record.Exams)
        {
            var name = $"{exam.Name} = {exam.Result} {exam.Unit}".Trim();
            if (exam.Corrected == true)
            {
                continue;   // l'ha già guardato e corretto il medico
            }

            if (exam.Check == RecordCheck.Missing)
            {
                doubts.Add(new RecordDoubt("esame", name, "questo valore nel documento non c'è"));
            }
            else if (exam.Check == RecordCheck.Check)
            {
                doubts.Add(new RecordDoubt("esame", name, "il valore c'è nel documento, ma non subito dopo questo nome"));
            }
            else if (exam.Suspect)
            {
                doubts.Add(new RecordDoubt("esame", name, "valore molto lontano dall'intervallo: forse l'OCR ha perso una virgola"));
            }
        }

        void Add(string section, string text, string check)
        {
            if (check == RecordCheck.Missing)
            {
                doubts.Add(new RecordDoubt(section, text, "contiene parole o numeri che nel documento non ci sono"));
            }
            else if (check == RecordCheck.Check)
            {
                doubts.Add(new RecordDoubt(section, text, "non è copiata alla lettera dal documento"));
            }
        }

        foreach (var diagnosis in record.Diagnoses)
        {
            Add("diagnosi", diagnosis.Text, diagnosis.Check);
        }

        foreach (var therapy in record.Therapies)
        {
            Add("terapia", $"{therapy.Drug} | {therapy.Dosage}".TrimEnd(' ', '|'), therapy.Check);
        }

        foreach (var advice in record.Advice)
        {
            Add("consiglio", advice.Text, advice.Check);
        }

        return doubts;
    }

    internal static RecordExam ParseExam(string line)
    {
        var fields = line.Split('|').Select(field => field.Trim()).ToList();
        while (fields.Count < 4)
        {
            fields.Add("");
        }

        var (name, result, unit, reference) = (fields[0], fields[1], fields[2], fields[3]);
        var sign = "";
        unit = Dash().IsMatch(unit) ? "" : unit;
        reference = Dash().IsMatch(reference) ? "" : reference;

        // Il segno del laboratorio: asterischi e frecce; H e L solo dopo un numero e quando l'unità
        // sta nella sua colonna ("131 L | mmol/L"), perché da sole "1,5 L" sono litri.
        var marked = TrailingSign().Match(result);
        if (!marked.Success && unit.Length > 0)
        {
            marked = LetterSign().Match(result);
        }

        if (marked.Success)
        {
            (result, sign) = (marked.Groups[1].Value, marked.Groups[2].Value);
        }

        if (unit.Length == 0 && ValueAndUnit().Match(result) is { Success: true } split)
        {
            // "68 kg" in una colonna sola.
            (result, unit) = (split.Groups[1].Value, split.Groups[2].Value);
        }

        if (LeadingStars().Match(unit) is { Success: true } stars)
        {
            // Il segno del laboratorio finito nella colonna dell'unità.
            sign = sign.Length > 0 ? sign : stars.Groups[1].Value;
            unit = stars.Groups[2].Value;
        }

        if (unit.Length > 0 && string.Equals(unit, result, StringComparison.OrdinalIgnoreCase) && RecordText.Number(result) is null)
        {
            // "assente | assente": il modello ha ripetuto il risultato dove l'unità non c'è.
            unit = "";
        }

        var value = RecordText.Number(result);
        var outside = ReferenceRange.IsOutside(value, ReferenceRange.Parse(reference));
        if (outside is null && value is null && reference.Length > 0 && result.Length > 0 && RecordText.Stem(result) == RecordText.Stem(reference))
        {
            // "assente" con riferimento "assenti".
            outside = false;
        }

        return new RecordExam { Name = name, Result = result, Unit = unit, Reference = reference, Sign = sign, Value = value, OutOfRange = outside };
    }

    internal static RecordTherapy ParseTherapy(string line)
    {
        var fields = line.Split('|').Select(field => field.Trim()).ToList();
        return new RecordTherapy
        {
            Drug = fields[0],
            Dosage = string.Join(" | ", fields.Skip(1).Where(field => !Dash().IsMatch(field))),
            Suspended = Suspended().IsMatch(line),
        };
    }

    private static string? Iso(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Italian(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(-+|–|—|n\.?\s?d\.?|/+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Dash();

    [GeneratedRegex(@"^(.*?\S)\s*(\*+|[↑↓]+)$")]
    private static partial Regex TrailingSign();

    [GeneratedRegex(@"^(.*?\d)\s+(H|L|\((?:alto|basso|H|L)\))$")]
    private static partial Regex LetterSign();

    [GeneratedRegex(@"^([<>]?\s?-?\d[\d.,/]*)\s+([^\d\s*].*)$")]
    private static partial Regex ValueAndUnit();

    [GeneratedRegex(@"\A(\*+)\s*(.*)$")]
    private static partial Regex LeadingStars();

    [GeneratedRegex(@"\b(sospes[oaie]|sospender[e]|sospensione|interrott[oaie]|interromper[e]|stop|non (più )?assumere)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Suspended();

    [GeneratedRegex(@"codice\s+fiscale|\bc\.?\s?f\.?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MentionsFiscalCode();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
