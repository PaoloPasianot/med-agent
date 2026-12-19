using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MedAgent.Core.Configuration;
using MedAgent.Core.Diagnostics;
using MedAgent.Core.Models;
using MedAgent.Core.Sessions;
using MedAgent.Core.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MedAgent.Core.Records;

/// <summary>A che punto è un documento della coda.</summary>
public enum WorklistState
{
    /// <summary>Aspetta il suo turno (o che il modello sia acceso).</summary>
    Waiting,

    /// <summary>Il modello lo sta trascrivendo.</summary>
    Reading,

    /// <summary>La scheda è pronta da rileggere.</summary>
    Ready,

    /// <summary>Non si è potuto leggere; <see cref="WorklistItem.Error"/> dice perché.</summary>
    Error,

    /// <summary>Il medico ha finito, ma il documento è rimasto nella cartella: si ricorda solo di non rileggerlo.</summary>
    Done,
}

/// <summary>Un documento della coda, come lo mostra l'elenco.</summary>
public sealed class WorklistItem
{
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public string Path { get; set; } = "";

    public long Size { get; set; }

    /// <summary>L'ultima modifica del file, in secondi: con la dimensione dice se è lo stesso file.</summary>
    public long Modified { get; set; }

    public WorklistState State { get; set; }

    public string? Error { get; set; }

    public DateTimeOffset Added { get; set; }

    public DateTimeOffset? Started { get; set; }

    /// <summary>Quanto è durata la trascrizione, o da quanto dura se è in corso.</summary>
    public int? Seconds { get; set; }

    /// <summary>Le righe trascritte finora dal modello.</summary>
    public int Lines { get; set; }

    /// <summary>Cresce a ogni cambiamento: chi mostra la voce capisce se deve rileggerla.</summary>
    public int Version { get; set; } = 1;

    public string? Patient { get; set; }

    public string? Type { get; set; }

    public string? Date { get; set; }

    public int Items { get; set; }

    /// <summary>Le voci che il medico deve guardare per prime.</summary>
    public int Doubts { get; set; }

    internal WorklistItem Clone() => (WorklistItem)MemberwiseClone();
}

/// <summary>Una scheda pronta, con quel che il medico ha deciso finora.</summary>
public sealed class StoredRecord
{
    public DocumentRecord Record { get; set; } = new();

    /// <summary>Il testo letto dal documento, da tenere accanto alla scheda.</summary>
    public string Text { get; set; } = "";

    public string TypingTemplate { get; set; } = Records.TypingTemplate.Default;

    /// <summary>Il medico ha dichiarato che nel gestionale è aperto questo paziente.</summary>
    public bool PatientChecked { get; set; }
}

/// <summary>Una modifica del medico a una riga degli esami.</summary>
public sealed record ExamChange(int Index, string? Result = null, bool? Chosen = null);

/// <summary>Le modifiche del medico a una scheda: solo quel che è indicato cambia.</summary>
public sealed record RecordChanges(IReadOnlyList<ExamChange>? Exams = null, bool? PatientChecked = null, string? TypingTemplate = null);

/// <summary>
/// La coda dei documenti e delle loro schede (FR-241, FR-242). Il medico salva (o stampa in PDF) un
/// documento nella cartella di arrivo; la coda se ne accorge, lo fa trascrivere al modello, uno
/// alla volta, e tiene la scheda finché il medico non ha finito. "Fatto" cancella la scheda e, se
/// il medico vuole, il documento. Sul disco: l'elenco e un file per scheda, cifrati come le
/// sessioni; sono dati dei pazienti e spariscono con "Fatto". Traduzione di <c>pacchetto/coda.py</c>.
/// </summary>
public sealed partial class RecordWorklist : IDisposable
{
    public const long MaxAddedBytes = 50L * 1024 * 1024;
    private const int MaxResultLength = 60;

    private readonly string _directory;
    private readonly IRecordExtractor _extractor;
    private readonly ISessionProtector _protector;
    private readonly WriteLog? _log;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly List<Task> _loops = [];
    private readonly List<WorklistItem> _items;
    private Dictionary<string, (long Size, long Modified)> _seen = new(StringComparer.Ordinal);
    private DateTimeOffset _lastProgress;

    public RecordWorklist(
        AppPaths paths,
        IRecordExtractor extractor,
        ISessionProtector protector,
        WriteLog? log = null,
        ILogger<RecordWorklist>? logger = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _extractor = extractor;
        _protector = protector;
        _log = log;
        _logger = logger ?? NullLogger<RecordWorklist>.Instance;
        _time = timeProvider ?? TimeProvider.System;
        paths.EnsureDataDirectory();
        _directory = paths.RecordsDirectory;
        Inbox = paths.InboxDirectory;
        Directory.CreateDirectory(_directory);
        Directory.CreateDirectory(Inbox);
        _items = LoadIndex();
        foreach (var item in _items.Where(item => item.State == WorklistState.Reading))
        {
            // Una lettura interrotta dallo spegnimento riparte.
            (item.State, item.Started) = (WorklistState.Waiting, null);
        }

        SaveIndex();
    }

    /// <summary>L'elenco è cambiato. Può arrivare da un altro thread.</summary>
    public event EventHandler? Changed;

    /// <summary>La cartella sorvegliata.</summary>
    public string Inbox { get; }

    /// <summary>Le voci da mostrare, la più recente in alto.</summary>
    public IReadOnlyList<WorklistItem> List()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            return [.. _items
                .Where(item => item.State != WorklistState.Done)
                .OrderByDescending(item => item.Added)
                .Select(item =>
                {
                    var copy = item.Clone();
                    if (copy is { State: WorklistState.Reading, Started: { } started })
                    {
                        copy.Seconds = (int)(now - started).TotalSeconds;
                    }

                    return copy;
                })];
        }
    }

    /// <summary>
    /// Un giro sulla cartella di arrivo: i file nuovi che hanno smesso di cambiare entrano in coda.
    /// Restituisce le voci aggiunte.
    /// </summary>
    public IReadOnlyList<WorklistItem> Scan()
    {
        var present = new Dictionary<string, (long Size, long Modified)>(StringComparer.Ordinal);
        try
        {
            foreach (var file in new DirectoryInfo(Inbox).EnumerateFiles().OrderBy(file => file.Name, StringComparer.Ordinal))
            {
                if (Ignored().IsMatch(file.Name) || file.Length == 0)
                {
                    continue;
                }

                present[file.FullName] = (file.Length, Seconds(file.LastWriteTimeUtc));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }

        var added = new List<WorklistItem>();
        lock (_gate)
        {
            var known = _items.Select(item => (item.Path, item.Size, item.Modified)).ToHashSet();
            foreach (var (path, (size, modified)) in present)
            {
                if (known.Contains((path, size, modified)))
                {
                    continue;
                }

                // Fermo da un giro: chi lo scriveva ha finito.
                if (_seen.TryGetValue(path, out var before) && before == (size, modified))
                {
                    added.Add(AddItem(path, size, modified).Clone());
                }
            }

            _seen = present;

            // Un documento già fatto e poi tolto dalla cartella non serve più ricordarlo.
            var removed = _items.RemoveAll(item => item.State == WorklistState.Done && !present.ContainsKey(item.Path));
            if (added.Count == 0 && removed == 0)
            {
                return added;
            }

            SaveIndex();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return added;
    }

    /// <summary>
    /// Un documento scelto dalla finestra: viene copiato nella cartella di arrivo, senza
    /// sovrascrivere, ed entra subito in coda.
    /// </summary>
    public WorklistItem Add(string sourcePath)
    {
        var source = new FileInfo(sourcePath);
        if (!source.Exists)
        {
            throw new RecordException("il file non c'è più");
        }

        if (source.Length == 0)
        {
            throw new RecordException("il file è vuoto");
        }

        if (source.Length > MaxAddedBytes)
        {
            throw new RecordException("il file è troppo grande (più di 50 MB)");
        }

        WorklistItem item;
        lock (_gate)
        {
            string target;
            if (string.Equals(Path.GetFullPath(source.DirectoryName ?? ""), Path.GetFullPath(Inbox), PathComparison))
            {
                // È già nella cartella di arrivo: entra in coda così com'è.
                target = source.FullName;
                var size = source.Length;
                var modified = Seconds(source.LastWriteTimeUtc);
                var known = _items.FirstOrDefault(i => i.Path == target && i.Size == size && i.Modified == modified && i.State != WorklistState.Done);
                if (known is not null)
                {
                    return known.Clone();
                }
            }
            else
            {
                target = FreeName(SafeName(source.Name));
                try
                {
                    File.Copy(source.FullName, target);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new RecordException("non riesco a copiare il file nella cartella di arrivo", e);
                }
            }

            var copy = new FileInfo(target);
            _items.RemoveAll(i => i.Path == target && i.State == WorklistState.Done);
            item = AddItem(target, copy.Length, Seconds(copy.LastWriteTimeUtc)).Clone();
            SaveIndex();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return item;
    }

    /// <summary>
    /// Trascrive il prossimo documento in attesa. Vero se ha lavorato (anche con un errore), falso
    /// se non c'era niente da fare o il modello è spento.
    /// </summary>
    public async Task<bool> WorkAsync(CancellationToken cancellationToken = default)
    {
        WorklistItem? item;
        lock (_gate)
        {
            item = _items.Where(i => i.State == WorklistState.Waiting).OrderBy(i => i.Added).FirstOrDefault();
            if (item is null)
            {
                return false;
            }

            (item.State, item.Started, item.Lines, item.Error) = (WorklistState.Reading, _time.GetUtcNow(), 0, null);
            item.Version++;
            SaveIndex();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        var worked = await ExtractAsync(item, cancellationToken);
        Changed?.Invoke(this, EventArgs.Empty);
        return worked;
    }

    /// <summary>
    /// Due cicli: uno guarda la cartella (così un documento nuovo compare subito, anche mentre se
    /// ne sta leggendo un altro), uno trascrive, e solo quando il modello è acceso.
    /// </summary>
    public void Start(Func<CancellationToken, Task<bool>>? modelReady = null, TimeSpan? pause = null)
    {
        var wait = pause ?? TimeSpan.FromSeconds(2);
        Scan();
        _loops.Add(Task.Run(() => WatchAsync(wait, _stop.Token)));
        _loops.Add(Task.Run(() => TranscribeAsync(modelReady, wait, _stop.Token)));
    }

    /// <summary>Una scheda pronta, o null se il documento non è (ancora) pronto.</summary>
    public StoredRecord? Open(string id)
    {
        lock (_gate)
        {
            return Find(id).State == WorklistState.Ready ? LoadRecord(id) : null;
        }
    }

    /// <summary>Le modifiche del medico. <see cref="RecordException"/> se qualcosa non va: niente viene salvato.</summary>
    public StoredRecord Update(string id, RecordChanges changes)
    {
        ArgumentNullException.ThrowIfNull(changes);
        StoredRecord stored;
        lock (_gate)
        {
            var item = Find(id);
            if (item.State != WorklistState.Ready)
            {
                throw new RecordException("la scheda non è ancora pronta");
            }

            stored = LoadRecord(id);
            var exams = stored.Record.Exams;
            foreach (var change in changes.Exams ?? [])
            {
                if (change.Index < 0 || change.Index >= exams.Count)
                {
                    throw new RecordException("riga inesistente");
                }

                if (change.Result is not null)
                {
                    var result = Spaces().Replace(change.Result, " ").Trim();
                    if (result.Length is 0 or > MaxResultLength)
                    {
                        throw new RecordException("il risultato non può essere vuoto né più lungo di 60 caratteri");
                    }

                    RecordBuilder.CorrectExam(exams[change.Index], result);
                }

                if (change.Chosen is { } chosen)
                {
                    exams[change.Index].Chosen = chosen;
                }
            }

            if (changes.PatientChecked is { } patientChecked)
            {
                stored.PatientChecked = patientChecked;
            }

            if (changes.TypingTemplate is not null)
            {
                stored.TypingTemplate = TypingTemplate.Validate(changes.TypingTemplate);
            }

            SaveRecord(id, stored);
            item.Doubts = RecordBuilder.ToCheck(stored.Record).Count;
            item.Version++;
            SaveIndex();
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return stored;
    }

    /// <summary>Rimette in attesa un documento andato in errore.</summary>
    public void Retry(string id)
    {
        lock (_gate)
        {
            var item = Find(id);
            if (item.State != WorklistState.Error)
            {
                throw new RecordException("si può riprovare solo un documento andato in errore");
            }

            (item.State, item.Error) = (WorklistState.Waiting, null);
            item.Version++;
            SaveIndex();
        }

        _wake.Release();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Il medico ha finito: la scheda si cancella. Il documento si cancella solo se lo chiede e solo
    /// se sta nella cartella di arrivo; se resta, la coda ricorda di non rileggerlo. Vero se il
    /// documento è stato cancellato.
    /// </summary>
    public bool Done(string id, bool deleteDocument)
    {
        bool deleted;
        lock (_gate)
        {
            var item = Find(id);
            DeleteFile(RecordFile(id));
            var inside = string.Equals(Path.GetDirectoryName(Path.GetFullPath(item.Path)), Path.GetFullPath(Inbox), PathComparison);
            deleted = false;
            if (deleteDocument && inside && File.Exists(item.Path))
            {
                try
                {
                    File.Delete(item.Path);
                    deleted = true;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new RecordException("non riesco a cancellare il documento: è aperto in un altro programma?", e);
                }
            }

            if (deleted || !File.Exists(item.Path))
            {
                _items.Remove(item);
            }
            else
            {
                // Resta solo quanto basta a non rimetterlo in coda: niente dati del paziente.
                (item.Patient, item.Type, item.Date, item.Error) = (null, null, null, null);
                item.State = WorklistState.Done;
            }

            SaveIndex();
            _log?.Note("fatto", ("documento", item.Name), ("documento_cancellato", deleted));
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return deleted;
    }

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            Task.WaitAll([.. _loops], TimeSpan.FromSeconds(5));
        }
        catch (AggregateException)
        {
            // I cicli si chiudono con l'annullamento.
        }

        _stop.Dispose();
        _wake.Dispose();
    }

    private static StringComparison PathComparison =>
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static long Seconds(DateTime utc) => new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds();

    private static string SafeName(string name)
    {
        name = Unsafe().Replace(Path.GetFileName(name.Replace('\\', '/')), "_").Trim(' ', '.');
        if (name.Length == 0)
        {
            name = "documento";
        }

        return Ignored().IsMatch(name) ? "documento-" + name.TrimStart('.', '~', '$') : name;
    }

    private static void DeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Resterà un file che nessuno legge più; non è un motivo per fermare il medico.
        }
    }

    private string FreeName(string name)
    {
        var (stem, extension) = (Path.GetFileNameWithoutExtension(name), Path.GetExtension(name));
        var target = Path.Combine(Inbox, name);
        for (var n = 2; File.Exists(target); n++)
        {
            target = Path.Combine(Inbox, string.Create(CultureInfo.InvariantCulture, $"{stem} ({n}){extension}"));
        }

        return target;
    }

    private async Task<bool> ExtractAsync(WorklistItem item, CancellationToken cancellationToken)
    {
        ExtractedRecord extracted;
        try
        {
            extracted = await _extractor.ExtractAsync(item.Path, lines => Progress(item, lines), cancellationToken);
        }
        catch (Exception e) when (e is OperationCanceledException || e is ModelException { Kind: ModelErrorKind.Unreachable })
        {
            // Il modello è spento, o MedAgent si sta chiudendo: il documento torna in attesa.
            lock (_gate)
            {
                if (_items.Contains(item) && item.State == WorklistState.Reading)
                {
                    (item.State, item.Started) = (WorklistState.Waiting, null);
                    item.Version++;
                    SaveIndex();
                }
            }

            return false;
        }
#pragma warning disable CA1031 // Un documento che non si legge non deve fermare la coda.
        catch (Exception e)
#pragma warning restore CA1031
        {
            lock (_gate)
            {
                if (_items.Contains(item) && item.State == WorklistState.Reading)
                {
                    var reason = e is DocumentReadException or ModelException or RecordException
                        ? e.Message
                        : $"errore imprevisto ({e.GetType().Name})";
                    (item.State, item.Started) = (WorklistState.Error, null);
                    item.Error = reason.Replace(item.Path + ": ", "", StringComparison.Ordinal);
                    item.Version++;
                    SaveIndex();
                }
            }

            Log.RecordFailed(_logger, e.GetType().Name);
            return true;
        }

        lock (_gate)
        {
            // Tolto dalla coda mentre si leggeva.
            if (!_items.Contains(item) || item.State != WorklistState.Reading)
            {
                return true;
            }

            var record = extracted.Record;
            foreach (var exam in record.Exams)
            {
                // Di partenza si scrivono solo le voci ritrovate nel documento.
                exam.Chosen = exam.Check == RecordCheck.Ok && !exam.Suspect;
            }

            SaveRecord(item.Id, new StoredRecord { Record = record, Text = extracted.Text });
            item.Seconds = item.Started is { } started ? (int)(_time.GetUtcNow() - started).TotalSeconds : null;
            (item.State, item.Started) = (WorklistState.Ready, null);
            (item.Patient, item.Type, item.Date) = (record.Patient.Name, record.Document.Type, record.Document.Date);
            item.Items = record.Exams.Count + record.Diagnoses.Count + record.Therapies.Count + record.Advice.Count;
            item.Doubts = RecordBuilder.ToCheck(record).Count;
            item.Version++;
            SaveIndex();
        }

        return true;
    }

    private void Progress(WorklistItem item, int lines)
    {
        bool tell;
        lock (_gate)
        {
            item.Lines = lines;
            var now = _time.GetUtcNow();
            tell = now - _lastProgress >= TimeSpan.FromSeconds(1);
            if (tell)
            {
                _lastProgress = now;
            }
        }

        if (tell)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task WatchAsync(TimeSpan pause, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(pause, _time, cancellationToken);
                if (Scan().Count > 0)
                {
                    _wake.Release();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // MedAgent si chiude.
        }
    }

    private async Task TranscribeAsync(Func<CancellationToken, Task<bool>>? modelReady, TimeSpan pause, CancellationToken cancellationToken)
    {
        try
        {
            while (true)
            {
                var worked = false;
                try
                {
                    // Senza documenti in attesa non si disturba nemmeno il modello per chiedergli se è acceso.
                    worked = HasWaiting() && (modelReady is null || await modelReady(cancellationToken)) && await WorkAsync(cancellationToken);
                }
#pragma warning disable CA1031 // Il ciclo deve sopravvivere a qualunque errore: riproverà al prossimo giro.
                catch (Exception e) when (e is not OperationCanceledException)
#pragma warning restore CA1031
                {
                    Log.RecordFailed(_logger, e.GetType().Name);
                }

                if (!worked)
                {
                    await _wake.WaitAsync(pause, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // MedAgent si chiude.
        }
    }

    private bool HasWaiting()
    {
        lock (_gate)
        {
            return _items.Exists(item => item.State == WorklistState.Waiting);
        }
    }

    private WorklistItem AddItem(string path, long size, long modified)
    {
        var item = new WorklistItem
        {
            Id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6)),
            Name = Path.GetFileName(path),
            Path = path,
            Size = size,
            Modified = modified,
            State = WorklistState.Waiting,
            Added = _time.GetUtcNow(),
        };
        _items.Add(item);
        if (!_stop.IsCancellationRequested)
        {
            _wake.Release();
        }

        return item;
    }

    private WorklistItem Find(string id) =>
        _items.FirstOrDefault(item => item.Id == id && item.State != WorklistState.Done)
        ?? throw new RecordException("questo documento non è più in coda");

    private string RecordFile(string id) => Path.Combine(_directory, id + ".scheda");

    private string IndexFile => Path.Combine(_directory, "indice");

    private List<WorklistItem> LoadIndex()
    {
        try
        {
            if (File.Exists(IndexFile))
            {
                var json = _protector.Unprotect(File.ReadAllBytes(IndexFile));
                return JsonSerializer.Deserialize(json, WorklistJsonContext.Default.ListWorklistItem) ?? [];
            }
        }
        catch (Exception e) when (e is IOException or JsonException or CryptographicException or UnauthorizedAccessException)
        {
            // Un elenco illeggibile non blocca MedAgent: i documenti ancora nella cartella rientrano in coda.
            Log.RecordFailed(_logger, e.GetType().Name);
        }

        return [];
    }

    private void SaveIndex() =>
        WriteProtected(IndexFile, JsonSerializer.SerializeToUtf8Bytes(_items, WorklistJsonContext.Default.ListWorklistItem));

    private StoredRecord LoadRecord(string id)
    {
        try
        {
            var json = _protector.Unprotect(File.ReadAllBytes(RecordFile(id)));
            return JsonSerializer.Deserialize(json, WorklistJsonContext.Default.StoredRecord) ?? throw new JsonException();
        }
        catch (Exception e) when (e is IOException or JsonException or CryptographicException or UnauthorizedAccessException)
        {
            throw new RecordException("la scheda non si legge più: usa «Fatto» e rimetti il documento nella cartella di arrivo", e);
        }
    }

    private void SaveRecord(string id, StoredRecord record) =>
        WriteProtected(RecordFile(id), JsonSerializer.SerializeToUtf8Bytes(record, WorklistJsonContext.Default.StoredRecord));

    /// <summary>O il file vecchio o quello nuovo, mai uno a metà.</summary>
    private void WriteProtected(string path, byte[] json)
    {
        var temporary = path + ".nuovo";
        File.WriteAllBytes(temporary, _protector.Protect(json));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>File che un programma sta ancora scrivendo, o che non sono documenti.</summary>
    [GeneratedRegex(@"^(\.|~\$)|\.(crdownload|part|partial|download|tmp|temp|lnk|ini)$", RegexOptions.IgnoreCase)]
    private static partial Regex Ignored();

    [GeneratedRegex("""[\x00-\x1f<>:"/\\|?*]""")]
    private static partial Regex Unsafe();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(List<WorklistItem>))]
[JsonSerializable(typeof(StoredRecord))]
internal sealed partial class WorklistJsonContext : JsonSerializerContext;
