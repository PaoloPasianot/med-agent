using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using MedAgent.Core.Configuration;

namespace MedAgent.Core.Records;

/// <summary>Qualcosa che il medico ha chiesto sulle schede e non si può fare; il messaggio è per lui.</summary>
public sealed class RecordException : Exception
{
    public RecordException()
    {
    }

    public RecordException(string message)
        : base(message)
    {
    }

    public RecordException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Windows non ha accettato i tasti (il programma di destinazione gira come amministratore?).</summary>
public sealed class KeyboardException : Exception
{
    public KeyboardException()
    {
    }

    public KeyboardException(string message)
        : base(message)
    {
    }

    public KeyboardException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Una voce da battere: i campi che un modello di battitura può usare, e la sua riga nella scheda.</summary>
public sealed record TypingEntry(int Row, string Name, string Result, string Unit = "", string Reference = "", string Date = "")
{
    internal string Field(string name) => name switch
    {
        "nome" => Name,
        "risultato" => Result,
        "unita" => Unit,
        "riferimento" => Reference,
        "data" => Date,
        _ => "",
    };
}

/// <summary>Un passo della battitura: un testo da scrivere o un tasto da premere.</summary>
public sealed record TypingStep(bool IsKey, string Value);

/// <summary>
/// Cosa si batte per ogni voce lo dice un modello di battitura: <c>{risultato}</c>, oppure
/// <c>{nome}{TAB}{risultato}{INVIO}</c> (FR-243). Traduzione di <c>pacchetto/tastiera.py</c>.
/// </summary>
public static partial class TypingTemplate
{
    public const string Default = "{risultato}";

    public static IReadOnlyList<string> Fields { get; } = ["nome", "risultato", "unita", "riferimento", "data"];

    public static IReadOnlyList<string> Keys { get; } = ["TAB", "INVIO", "GIU", "SU", "DESTRA", "SINISTRA"];

    /// <summary>Quelli proposti nella finestra; se ne può scrivere uno proprio.</summary>
    public static IReadOnlyList<(string Template, string Description)> Suggested { get; } =
    [
        ("{risultato}", "solo il risultato"),
        ("{risultato}{TAB}", "il risultato, poi Tab"),
        ("{risultato}{INVIO}", "il risultato, poi Invio"),
        ("{risultato}{GIU}", "il risultato, poi freccia giù"),
        ("{nome}{TAB}{risultato}{TAB}", "nome, Tab, risultato, Tab"),
    ];

    /// <summary>Il modello di battitura ripulito, o <see cref="RecordException"/> con il motivo.</summary>
    public static string Validate(string? template)
    {
        template = (template ?? "").Trim();
        if (template.Length == 0)
        {
            throw new RecordException("il modello di battitura è vuoto");
        }

        if (template.Length > 200)
        {
            throw new RecordException("il modello di battitura è troppo lungo");
        }

        var writesField = false;
        foreach (Match piece in Piece().Matches(template))
        {
            if (piece.Groups[3].Success)
            {
                throw new RecordException("nel modello di battitura c'è una parentesi graffa spaiata");
            }

            var name = piece.Groups[1].Value;
            if (!piece.Groups[1].Success || name.Length == 0)
            {
                continue;
            }

            if (Fields.Contains(name))
            {
                writesField = true;
            }
            else if (!Keys.Contains(name))
            {
                throw new RecordException(
                    $"{{{name}}} non esiste: i campi sono {string.Join(", ", Fields.Select(f => $"{{{f}}}"))}; i tasti {string.Join(", ", Keys.Select(k => $"{{{k}}}"))}");
            }
        }

        return writesField ? template : throw new RecordException("il modello di battitura non scrive nessun campo della scheda");
    }

    /// <summary>Cosa battere per una voce.</summary>
    public static IReadOnlyList<TypingStep> Steps(string template, TypingEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var steps = new List<TypingStep>();
        foreach (Match piece in Piece().Matches(Validate(template)))
        {
            var name = piece.Groups[1].Value;
            if (piece.Groups[1].Success && Keys.Contains(name))
            {
                steps.Add(new TypingStep(IsKey: true, name));
                continue;
            }

            var written = piece.Groups[1].Success ? OneLine(entry.Field(name)) : piece.Groups[2].Value;
            if (written.Length > 0)
            {
                steps.Add(new TypingStep(IsKey: false, written));
            }
        }

        return steps;
    }

    /// <summary>Gli stessi passi, leggibili: <c>1,48 [Tab]</c>.</summary>
    public static string Preview(string template, TypingEntry entry) =>
        string.Join(' ', Steps(template, entry).Select(step => step.IsKey ? $"[{KeyName(step.Value)}]" : step.Value));

    private static string KeyName(string key) => key switch
    {
        "TAB" => "Tab",
        "INVIO" => "Invio",
        "GIU" => "↓",
        "SU" => "↑",
        "DESTRA" => "→",
        _ => "←",
    };

    /// <summary>Un valore su una riga sola e senza caratteri di controllo: un a capo sarebbe un Invio.</summary>
    private static string OneLine(string? text) =>
        Spaces().Replace(string.Concat((text ?? "").Where(c => c >= ' ' || c is '\t' or '\n' or '\r')), " ").Trim();

    [GeneratedRegex(@"\{([^{}]*)\}|([^{}]+)|([{}])")]
    private static partial Regex Piece();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>Un tasto globale, come <c>ctrl+alt+v</c>.</summary>
public static partial class Hotkey
{
    public const int Alt = 0x0001;
    public const int Control = 0x0002;
    public const int Shift = 0x0004;
    public const int Windows = 0x0008;

    /// <summary>I modificatori e il codice del tasto di Windows, o <see cref="RecordException"/>.</summary>
    public static (int Modifiers, int VirtualKey) Parse(string combination)
    {
        ArgumentNullException.ThrowIfNull(combination);
        var modifiers = 0;
        int? key = null;
        foreach (var part in combination.ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal).Split('+'))
        {
            switch (part)
            {
                case "ctrl" or "control":
                    modifiers |= Control;
                    break;
                case "alt":
                    modifiers |= Alt;
                    break;
                case "shift" or "maiusc":
                    modifiers |= Shift;
                    break;
                case "win":
                    modifiers |= Windows;
                    break;
                default:
                    if (FunctionKey().IsMatch(part))
                    {
                        key = 0x70 + int.Parse(part[1..], CultureInfo.InvariantCulture) - 1;
                    }
                    else if (part.Length == 1 && char.IsAsciiLetterOrDigit(part[0]))
                    {
                        key = char.ToUpperInvariant(part[0]);
                    }
                    else
                    {
                        throw new RecordException($"tasto non riconosciuto: «{part}» in «{combination}»");
                    }

                    break;
            }
        }

        if (key is not { } code)
        {
            throw new RecordException($"in «{combination}» manca il tasto (una lettera, una cifra o F1-F24)");
        }

        if (modifiers == 0 && code is < 0x70 or > 0x87)
        {
            throw new RecordException($"«{combination}»: una lettera da sola non può essere un tasto globale, aggiungi ctrl o alt");
        }

        return (modifiers, code);
    }

    /// <summary><c>ctrl+alt+v</c> come lo legge una persona: Ctrl+Alt+V.</summary>
    public static string Display(string combination)
    {
        ArgumentNullException.ThrowIfNull(combination);
        return string.Join('+', combination.ToLowerInvariant().Replace(" ", "", StringComparison.Ordinal).Split('+')
            .Select(p => p.Length <= 3 && p is not ("ctrl" or "alt" or "win") ? p.ToUpperInvariant() : char.ToUpperInvariant(p[0]) + p[1..]));
    }

    [GeneratedRegex(@"^f([1-9]|1[0-9]|2[0-4])$")]
    private static partial Regex FunctionKey();
}

/// <summary>Lo strato che parla con il sistema: batte nel programma in primo piano. Nelle prove è finto.</summary>
public interface IKeyboard
{
    /// <summary>Batte il testo come caratteri, non come tasti: non dipende dalla tastiera italiana o inglese.</summary>
    void Type(string text);

    /// <summary>Preme uno dei tasti di <see cref="TypingTemplate.Keys"/>.</summary>
    void Press(string key);

    /// <summary>
    /// Aspetta che Ctrl, Alt, Maiusc e Windows siano rilasciati: tenuti giù trasformerebbero i
    /// caratteri in comandi. Falso se dopo un paio di secondi sono ancora premuti.
    /// </summary>
    bool WaitForModifiersReleased();

    /// <summary>Il programma che ha il cursore e il titolo della sua finestra; vuoti se non si sa.</summary>
    (string Program, string Title) Foreground();

    void Beep();
}

/// <summary>
/// Il registro delle scritture: una riga JSON per ogni valore che MedAgent ha battuto in un altro
/// programma, in un file per mese. Serve al medico per ricostruire cosa è stato scritto, dove e
/// quando; contiene dati del paziente e resta su questo PC, in chiaro perché lo possa leggere.
/// </summary>
public sealed class WriteLog
{
    private readonly string _directory;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();

    public WriteLog(AppPaths paths, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        paths.EnsureDataDirectory();
        _directory = paths.WriteLogDirectory;
        _time = timeProvider ?? TimeProvider.System;
    }

    public void Note(string action, params (string Name, object? Value)[] fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        var now = _time.GetLocalNow();
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
        {
            writer.WriteStartObject();
            writer.WriteString("quando", now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
            writer.WriteString("azione", action);
            foreach (var (name, value) in fields)
            {
                switch (value)
                {
                    case null:
                        writer.WriteNull(name);
                        break;
                    case bool flag:
                        writer.WriteBoolean(name, flag);
                        break;
                    default:
                        writer.WriteString(name, Convert.ToString(value, CultureInfo.InvariantCulture));
                        break;
                }
            }

            writer.WriteEndObject();
        }

        lock (_gate)
        {
            Directory.CreateDirectory(_directory);
            File.AppendAllText(
                Path.Combine(_directory, now.ToString("yyyy-MM", CultureInfo.InvariantCulture) + ".jsonl"),
                Encoding.UTF8.GetString(buffer.ToArray()) + "\n");
        }
    }
}

/// <summary>Quel che la finestra mostra della scrittura guidata.</summary>
public sealed record TypingStatus(
    string? ActiveId,
    int Index,
    int Total,
    IReadOnlyList<int> WrittenRows,
    IReadOnlyList<int> Rows,
    string Template,
    string? Program,
    string Message,
    string Outcome,
    int Version,
    bool? TitleHasPatient,
    TypingEntry? Next,
    string? NextPreview);

/// <summary>
/// La scrittura guidata (FR-243): il medico mette il cursore in un campo del gestionale e preme un
/// tasto, MedAgent scrive lì il prossimo valore della scheda come se lo battesse lui. Le regole:
/// si scrive solo dopo che il medico ha dichiarato di aver controllato il paziente; il primo
/// programma in cui si scrive diventa quello della scheda, e in un altro non si scrive; si aspetta
/// che i tasti della combinazione siano rilasciati; ogni valore scritto finisce nel registro.
/// </summary>
public sealed partial class GuidedTyping
{
    public const string OutcomeOk = "ok";
    public const string OutcomeRefused = "no";

    private readonly IKeyboard _keyboard;
    private readonly WriteLog? _log;
    private readonly Lock _gate = new();
    private readonly HashSet<int> _written = [];
    private string? _id;
    private List<TypingEntry> _entries = [];
    private string _template = TypingTemplate.Default;
    private int _index;
    private string? _program;
    private string? _patientName;
    private string? _fiscalCode;
    private string _document = "";
    private bool? _titleHasPatient;
    private string _message = "";
    private string _outcome = "";
    private int _version;

    public GuidedTyping(IKeyboard keyboard, WriteLog? log = null)
    {
        _keyboard = keyboard;
        _log = log;
    }

    /// <summary>Qualcosa è cambiato: la finestra rilegga <see cref="Status"/>. Può arrivare da un altro thread.</summary>
    public event EventHandler? Changed;

    public string? ActiveId
    {
        get
        {
            lock (_gate)
            {
                return _id;
            }
        }
    }

    /// <summary>Prepara la scrittura delle voci scelte di una scheda.</summary>
    public void Activate(
        string id, IReadOnlyList<TypingEntry> entries, string template, RecordPatient? patient, string document = "", bool patientChecked = false)
    {
        ArgumentNullException.ThrowIfNull(entries);
        lock (_gate)
        {
            if (!patientChecked)
            {
                throw new RecordException("prima conferma di aver controllato che nel gestionale sia aperto questo paziente");
            }

            if (entries.Count == 0)
            {
                throw new RecordException("non c'è nessuna voce scelta da scrivere");
            }

            template = TypingTemplate.Validate(template);
            Reset();
            (_id, _entries, _template) = (id, [.. entries], template);
            (_patientName, _fiscalCode, _document) = (patient?.Name, patient?.FiscalCode, document);
            Say(OutcomeOk, "Pronto: metti il cursore nel campo del gestionale e premi il tasto.");
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Stop(string message = "Scrittura fermata.")
    {
        lock (_gate)
        {
            Reset();
            Say("", message);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Dimentica il programma di destinazione: il prossimo in cui si scrive diventa quello nuovo.</summary>
    public void Unlock()
    {
        lock (_gate)
        {
            _program = null;
            Say(OutcomeOk, "Il prossimo programma in cui scrivi diventa quello della scheda.");
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Il prossimo valore da scrivere diventa quello della riga indicata.</summary>
    public void GoTo(int row)
    {
        lock (_gate)
        {
            var index = _entries.FindIndex(entry => entry.Row == row);
            if (index < 0)
            {
                return;
            }

            _index = index;
            Say(OutcomeOk, "");
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Il medico ha cambiato la scheda mentre scriveva (un valore corretto, una riga tolta): le
    /// voci si sostituiscono e si resta sulla stessa riga, o sulla prima che viene dopo.
    /// </summary>
    public void Update(IReadOnlyList<TypingEntry> entries, string template)
    {
        ArgumentNullException.ThrowIfNull(entries);
        lock (_gate)
        {
            if (_id is null)
            {
                return;
            }

            if (entries.Count == 0)
            {
                Reset();
                Say("", "Non ci sono più voci scelte: scrittura fermata.");
            }
            else
            {
                int? row = _index < _entries.Count ? _entries[_index].Row : null;
                (_entries, _template) = ([.. entries], TypingTemplate.Validate(template));
                var after = row is { } current ? _entries.FindIndex(entry => entry.Row >= current) : -1;
                _index = after >= 0 ? after : _entries.Count;
                Say(_outcome, _message);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Skip()
    {
        lock (_gate)
        {
            if (_id is null)
            {
                Refuse("Nessuna scheda attiva.");
            }
            else
            {
                if (_index < _entries.Count)
                {
                    _index++;
                }

                Say(OutcomeOk, _index < _entries.Count ? "Saltato." : "Finito: non ci sono altre voci.");
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Back()
    {
        lock (_gate)
        {
            if (_id is null)
            {
                Refuse("Nessuna scheda attiva.");
            }
            else
            {
                _index = Math.Max(_index - 1, 0);
                Say(OutcomeOk, "Tornato indietro di una voce.");
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Il medico ha premuto il tasto: scrive la voce corrente nel campo che ha il cursore.</summary>
    public void Press()
    {
        lock (_gate)
        {
            PressLocked();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public TypingStatus Status()
    {
        lock (_gate)
        {
            var next = _id is not null && _index < _entries.Count ? _entries[_index] : null;
            return new TypingStatus(
                _id,
                _index,
                _entries.Count,
                [.. _written.Order()],
                [.. _entries.Select(entry => entry.Row)],
                _template,
                _program,
                _message,
                _outcome,
                _version,
                _titleHasPatient,
                next,
                next is null ? null : TypingTemplate.Preview(_template, next));
        }
    }

    /// <summary>
    /// Molti gestionali mettono il nome del paziente nel titolo della finestra. Vero se nel titolo
    /// ci sono tutte le parole del nome, falso se non ce n'è nessuna, null se non si può dire. È un
    /// indizio in più per il medico, non un controllo.
    /// </summary>
    public static bool? NameInTitle(string? name, string? title)
    {
        var words = LatinWord().Matches(RecordText.WithoutAccents(name ?? "").ToLowerInvariant()).Select(m => m.Value).Where(w => w.Length >= 2).ToList();
        var inTitle = LatinWord().Matches(RecordText.WithoutAccents(title ?? "").ToLowerInvariant()).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        if (words.Count == 0 || inTitle.Count == 0)
        {
            return null;
        }

        var found = words.Count(inTitle.Contains);
        return found == words.Count ? true : found == 0 ? false : null;
    }

    private void PressLocked()
    {
        if (_id is null)
        {
            Refuse("Nessuna scheda attiva: apri una scheda nella finestra di MedAgent e premi «Inizia a scrivere».");
            return;
        }

        if (_index >= _entries.Count)
        {
            Refuse("Finito: tutte le voci scelte sono state scritte.");
            return;
        }

        if (!_keyboard.WaitForModifiersReleased())
        {
            Refuse("Rilascia i tasti e riprova.");
            return;
        }

        var (program, title) = _keyboard.Foreground();
        if (string.IsNullOrEmpty(program))
        {
            Refuse("Non riesco a capire in quale programma è il cursore (gira come amministratore?).");
            return;
        }

        if (_program is not null && program != _program)
        {
            Refuse($"Il cursore è in {program}, ma questa scheda si scrive in {_program}: clicca nel campo giusto, oppure premi «Cambia programma» nella finestra.");
            return;
        }

        var entry = _entries[_index];
        try
        {
            foreach (var step in TypingTemplate.Steps(_template, entry))
            {
                if (step.IsKey)
                {
                    _keyboard.Press(step.Value);
                }
                else
                {
                    _keyboard.Type(step.Value);
                }
            }
        }
        catch (KeyboardException e)
        {
            Refuse($"Windows ha rifiutato la scrittura ({e.Message}): il programma gira come amministratore?");
            return;
        }

        _program = program;
        _written.Add(entry.Row);
        _log?.Note(
            "scritto",
            ("documento", _document),
            ("paziente", _patientName),
            ("codice_fiscale", _fiscalCode),
            ("voce", entry.Name),
            ("battuto", TypingTemplate.Preview(_template, entry)),
            ("programma", program));
        _index++;
        _titleHasPatient = NameInTitle(_patientName, title);
        Say(OutcomeOk, $"Scritto: {entry.Name} = {entry.Result}" + (_index < _entries.Count ? "" : ". Finito: era l'ultima voce."));
    }

    private void Reset()
    {
        (_id, _entries, _template, _index) = (null, [], TypingTemplate.Default, 0);
        (_program, _patientName, _fiscalCode, _document, _titleHasPatient) = (null, null, null, "", null);
        _written.Clear();
    }

    private void Refuse(string reason)
    {
        _keyboard.Beep();
        Say(OutcomeRefused, reason);
    }

    private void Say(string outcome, string message)
    {
        (_outcome, _message) = (outcome, message);
        _version++;
    }

    [GeneratedRegex("[a-z]+")]
    private static partial Regex LatinWord();
}
