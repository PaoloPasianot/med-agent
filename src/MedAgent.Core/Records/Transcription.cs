using System.Text.RegularExpressions;

namespace MedAgent.Core.Records;

/// <summary>
/// Quello che il modello ha trascritto da un documento, sezione per sezione, prima di ogni controllo:
/// una riga per le voci singole, un elenco di righe per esami, diagnosi, terapie e consigli.
/// </summary>
public sealed class Transcription
{
    public string? Type { get; set; }

    public string? Date { get; set; }

    public string? Patient { get; set; }

    public string? Born { get; set; }

    public string? Facility { get; set; }

    public IList<string> Exams { get; } = [];

    public IList<string> Diagnoses { get; } = [];

    public IList<string> Therapies { get; } = [];

    public IList<string> Advice { get; } = [];
}

/// <summary>
/// Dal formato a righe che il modello scrive (<c>compiti/scheda.md</c>) alle voci, e il taglio dei
/// documenti lunghi in pezzi che stanno nel contesto del modello.
/// </summary>
public static partial class TranscriptionParser
{
    private const string Sections = "TIPO|DATA|PAZIENTE|NATO|STRUTTURA|ESAMI|DIAGNOSI|TERAPIE|CONSIGLI";

    /// <summary>La risposta del modello in voci. Tollera grassetti, punti elenco e blocchi di codice.</summary>
    public static Transcription Parse(string response)
    {
        ArgumentNullException.ThrowIfNull(response);
        var voices = new Transcription();
        string? current = null;
        foreach (var raw in LineBreak().Split(response))
        {
            var line = raw;
            if (line.Trim().StartsWith("```", StringComparison.Ordinal))
            {
                continue;
            }

            var title = Title().Match(line);
            if (title.Success)
            {
                current = title.Groups[1].Value.ToUpperInvariant();
                line = title.Groups[2].Value;
                if (ListOf(voices, current) is null)
                {
                    var value = Clean(line).Trim('*', '_', ' ');
                    Set(voices, current, value.Length == 0 || Empty().IsMatch(value) ? null : value);
                    current = null;
                    continue;
                }
            }

            if (current is null)
            {
                continue;
            }

            line = Clean(line);
            if (line.Length > 0 && !Empty().IsMatch(line))
            {
                ListOf(voices, current)!.Add(line);
            }
        }

        return voices;
    }

    /// <summary>Le voci di più pezzi dello stesso documento: per le voci singole vale il primo pezzo
    /// che le ha, gli elenchi si accodano senza righe ripetute.</summary>
    public static Transcription Merge(IEnumerable<Transcription> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var all = new Transcription();
        foreach (var part in parts)
        {
            all.Type ??= part.Type;
            all.Date ??= part.Date;
            all.Patient ??= part.Patient;
            all.Born ??= part.Born;
            all.Facility ??= part.Facility;
            Append(all.Exams, part.Exams);
            Append(all.Diagnoses, part.Diagnoses);
            Append(all.Therapies, part.Therapies);
            Append(all.Advice, part.Advice);
        }

        return all;
    }

    /// <summary>Lo stesso testo con meno caratteri: le file di spazi delle colonne diventano due
    /// spazi. Su un PC senza scheda grafica ogni token letto costa tempo.</summary>
    public static string ForModel(string text) => RunsOfSpaces().Replace(text, "  ");

    /// <summary>Il testo diviso in pezzi di al più <paramref name="maxChars"/> caratteri, tagliato tra
    /// una riga e l'altra (meglio se su una riga vuota).</summary>
    public static IReadOnlyList<string> Split(string text, int maxChars = 7000)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= maxChars)
        {
            return [text];
        }

        var pieces = new List<string>();
        var current = "";
        foreach (var line in LinesWithBreaks(text))
        {
            var block = line;
            while (block.Length > maxChars)
            {
                // Una riga sola più lunga del limite.
                pieces.Add(block[..maxChars]);
                block = block[maxChars..];
            }

            if (current.Length + block.Length > maxChars)
            {
                // Una riga vuota nella seconda metà, se c'è.
                var cut = current.LastIndexOf("\n\n", StringComparison.Ordinal);
                if (cut > 0 && cut >= maxChars / 2)
                {
                    pieces.Add(current[..cut]);
                    current = current[cut..].TrimStart('\n');
                }
                else
                {
                    pieces.Add(current);
                    current = "";
                }
            }

            current += block;
        }

        if (current.Trim().Length > 0)
        {
            pieces.Add(current);
        }

        return [.. pieces.Where(p => p.Trim().Length > 0)];
    }

    /// <summary>Le righe, ognuna con il suo a capo.</summary>
    private static IEnumerable<string> LinesWithBreaks(string text)
    {
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                yield return text[start..(i + 1)];
                start = i + 1;
            }
        }

        yield return text[start..];
    }

    private static void Append(IList<string> target, IEnumerable<string> lines)
    {
        foreach (var line in lines)
        {
            if (!target.Contains(line))
            {
                target.Add(line);
            }
        }
    }

    private static string Clean(string line)
    {
        line = line.Trim().Trim('`').Trim();
        line = Bullet().Replace(line, "");
        return line.Trim().Trim('|').Trim();
    }

    private static IList<string>? ListOf(Transcription voices, string section) => section switch
    {
        "ESAMI" => voices.Exams,
        "DIAGNOSI" => voices.Diagnoses,
        "TERAPIE" => voices.Therapies,
        "CONSIGLI" => voices.Advice,
        _ => null,
    };

    private static void Set(Transcription voices, string section, string? value)
    {
        switch (section)
        {
            case "TIPO":
                voices.Type = value;
                break;
            case "DATA":
                voices.Date = value;
                break;
            case "PAZIENTE":
                voices.Patient = value;
                break;
            case "NATO":
                voices.Born = value;
                break;
            case "STRUTTURA":
                voices.Facility = value;
                break;
        }
    }

    [GeneratedRegex(@"\r\n|[\n\r\v\f\x1c\x1d\x1e\x85\u2028\u2029]")]
    private static partial Regex LineBreak();

    [GeneratedRegex(@"^[\s#*_>-]*(" + Sections + @")[\s*_]*:[\s*_]*(.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Title();

    [GeneratedRegex(
        @"^(-+|–|—|n\.?\s?d\.?|/+|nessun[oa']?\b.*|non (indicat|present|specificat|riportat|disponibil|rilevat|applicabil)\w*.*|(sezione |voce )?(vuot|assent)[oaie]( nel documento)?)\.?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Empty();

    [GeneratedRegex(@"^(?:[-*•·]\s+|\d{1,2}[.)]\s+)")]
    private static partial Regex Bullet();

    [GeneratedRegex("[ \u00a0]{3,}")]
    private static partial Regex RunsOfSpaces();
}
