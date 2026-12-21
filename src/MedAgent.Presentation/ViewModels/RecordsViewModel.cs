using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedAgent.Core.Configuration;
using MedAgent.Core.Records;
using MedAgent.Presentation.Services;

namespace MedAgent.Presentation.ViewModels;

/// <summary>Un documento nell'elenco delle schede.</summary>
public sealed partial class RecordItemViewModel : ObservableObject
{
    public RecordItemViewModel(WorklistItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        Id = item.Id;
        Name = item.Name;
        Update(item);
    }

    public string Id { get; }

    public string Name { get; }

    public WorklistState State { get; private set; }

    public int Version { get; private set; }

    public string? Error { get; private set; }

    /// <summary>A che punto è, in una riga: in attesa, in lettura, pronta con il paziente, errore.</summary>
    [ObservableProperty]
    public partial string Detail { get; set; } = "";

    [ObservableProperty]
    public partial bool IsReading { get; set; }

    /// <summary>C'è qualcosa che il medico deve guardare: un errore, o delle voci dubbie.</summary>
    [ObservableProperty]
    public partial bool NeedsAttention { get; set; }

    /// <summary>Il nome che una tecnologia assistiva legge per questa voce dell'elenco.</summary>
    public override string ToString() => $"{Name}: {Detail}";

    internal void Update(WorklistItem item)
    {
        (State, Version, Error) = (item.State, item.Version, item.Error);
        IsReading = item.State == WorklistState.Reading;
        NeedsAttention = item.State == WorklistState.Error || (item.State == WorklistState.Ready && item.Doubts > 0);
        Detail = item.State switch
        {
            WorklistState.Waiting => "In attesa del modello",
            WorklistState.Reading => $"Il modello lo sta leggendo: {Duration(item.Seconds ?? 0)}, {item.Lines} righe trascritte",
            WorklistState.Error => "Non si è potuto leggere",
            _ => string.Join(" · ", new[]
            {
                item.Patient ?? "paziente non trovato",
                item.Type,
                item.Date,
                item.Doubts > 0 ? $"{item.Doubts} da controllare" : null,
            }.Where(part => !string.IsNullOrEmpty(part))),
        };
    }

    internal static string Duration(int seconds) =>
        seconds < 60 ? $"{seconds} s" : $"{seconds / 60} min {seconds % 60} s";
}

/// <summary>Una riga degli esami: il medico la rilegge, la corregge scrivendoci sopra, decide se scriverla.</summary>
public sealed partial class ExamRowViewModel : ObservableObject
{
    private readonly RecordsViewModel _owner;
    private bool _loading;

    internal ExamRowViewModel(RecordsViewModel owner, int index, RecordExam exam)
    {
        _owner = owner;
        Index = index;
        Name = exam.Name;
        Load(exam);
    }

    /// <summary>La riga nella scheda.</summary>
    public int Index { get; }

    public string Name { get; }

    /// <summary>Unità e valori di riferimento, come sono scritti nel documento.</summary>
    [ObservableProperty]
    public partial string Reference { get; set; } = "";

    [ObservableProperty]
    public partial string Result { get; set; } = "";

    /// <summary>Da scrivere nel gestionale.</summary>
    [ObservableProperty]
    public partial bool Chosen { get; set; }

    /// <summary>L'esito del controllo sul testo, in parole.</summary>
    [ObservableProperty]
    public partial string CheckText { get; set; } = "";

    [ObservableProperty]
    public partial bool NeedsAttention { get; set; }

    /// <summary>Fuori dall'intervallo scritto nel documento.</summary>
    [ObservableProperty]
    public partial bool OutOfRange { get; set; }

    /// <summary>Il valore letto dal documento, se il medico lo ha corretto.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WasCorrected))]
    public partial string ReadResult { get; set; } = "";

    public bool WasCorrected => ReadResult.Length > 0;

    /// <summary>È il prossimo valore che la scrittura guidata scriverà.</summary>
    [ObservableProperty]
    public partial bool IsNext { get; set; }

    /// <summary>Già scritto nel gestionale in questa sessione di scrittura.</summary>
    [ObservableProperty]
    public partial bool IsWritten { get; set; }

    /// <summary>La scrittura guidata è attiva su questa scheda: si può scegliere da quale riga ripartire.</summary>
    [ObservableProperty]
    public partial bool CanWriteFromHere { get; set; }

    public string AccessibleName => $"Risultato di {Name}";

    public string ChosenName => $"Scrivi {Name} nel gestionale";

    internal void Load(RecordExam exam)
    {
        _loading = true;
        try
        {
            Result = exam.Result;
            Chosen = exam.Chosen == true;
            Reference = string.Join(" · ", new[] { exam.Unit, exam.Reference.Length > 0 ? $"rif. {exam.Reference}" : "" }.Where(p => p.Length > 0));
            OutOfRange = exam.OutOfRange == true;
            ReadResult = exam.Corrected == true ? $"letto: {exam.ReadResult}" : "";
            (CheckText, NeedsAttention) = exam switch
            {
                { Corrected: true } => ("Hai corretto tu questo valore.", false),
                { Check: RecordCheck.Missing } => ("Questo valore nel documento non c'è.", true),
                { Check: RecordCheck.Check } => ("Il valore c'è nel documento, ma non subito dopo questo nome.", true),
                { Suspect: true } => ("Valore molto lontano dall'intervallo: forse l'OCR ha perso una virgola.", true),
                _ => ("Ritrovato nel documento.", false),
            };
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnResultChanged(string value)
    {
        if (!_loading)
        {
            _owner.Change(new ExamChange(Index, Result: value));
        }
    }

    partial void OnChosenChanged(bool value)
    {
        if (!_loading)
        {
            _owner.Change(new ExamChange(Index, Chosen: value));
        }
    }

    [RelayCommand]
    private void Copy() => _owner.CopyText(Result, $"{Name} {Result}");

    /// <summary>Il prossimo valore che la scrittura guidata scrive diventa questo.</summary>
    [RelayCommand]
    private void WriteFromHere() => _owner.GoTo(Index);
}

/// <summary>Una diagnosi, una terapia o un consiglio: si rilegge e si copia, non si scrive da sola.</summary>
public sealed partial class StatementRowViewModel : ObservableObject
{
    private readonly RecordsViewModel _owner;

    internal StatementRowViewModel(RecordsViewModel owner, string text, string check, bool suspended = false)
    {
        _owner = owner;
        Text = text;
        IsSuspended = suspended;
        (CheckText, NeedsAttention) = check switch
        {
            RecordCheck.Missing => ("Contiene parole o numeri che nel documento non ci sono.", true),
            RecordCheck.Check => ("Non è copiata alla lettera dal documento.", true),
            _ => ("Ritrovata nel documento.", false),
        };
    }

    public string Text { get; }

    public string CheckText { get; }

    public bool NeedsAttention { get; }

    /// <summary>Un farmaco sospeso: sta nell'elenco, ma non è una terapia in corso.</summary>
    public bool IsSuspended { get; }

    [RelayCommand]
    private void Copy() => _owner.CopyText(Text, Text);
}

/// <summary>
/// Le schede dei documenti (FR-241, FR-242, FR-243): la coda della cartella di arrivo, la scheda da
/// rileggere e correggere, e la scrittura guidata nel gestionale.
/// </summary>
public sealed partial class RecordsViewModel : ObservableObject, IDisposable
{
    private readonly RecordService _service;
    private readonly IDialogService _dialogs;
    private readonly IClipboardService _clipboard;
    private readonly ILauncherService _launcher;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private bool _loading;
    private int _loadedVersion = -1;

    public RecordsViewModel(
        RecordService service, IDialogService dialogs, IClipboardService clipboard, ILauncherService launcher, MedAgentOptions options)
    {
        ArgumentNullException.ThrowIfNull(service);
        ArgumentNullException.ThrowIfNull(options);
        _service = service;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _launcher = launcher;
        InboxPath = service.Worklist.Inbox;
        (WriteKey, SkipKey, BackKey) = (Hotkey.Display(options.Typing.WriteKey), Hotkey.Display(options.Typing.SkipKey), Hotkey.Display(options.Typing.BackKey));
        service.Worklist.Changed += OnWorklistChanged;
        if (service.Typing is not null)
        {
            service.Typing.Changed += OnTypingChanged;
        }

        RefreshList();
        RefreshTyping();
    }

    public ObservableCollection<RecordItemViewModel> Items { get; } = [];

    public ObservableCollection<string> Warnings { get; } = [];

    public ObservableCollection<string> Doubts { get; } = [];

    public ObservableCollection<ExamRowViewModel> Exams { get; } = [];

    public ObservableCollection<StatementRowViewModel> Diagnoses { get; } = [];

    public ObservableCollection<StatementRowViewModel> Therapies { get; } = [];

    public ObservableCollection<StatementRowViewModel> Advice { get; } = [];

    /// <summary>I modelli di battitura proposti; se ne può scrivere uno proprio.</summary>
    public IReadOnlyList<string> SuggestedTemplates { get; } = [.. Core.Records.TypingTemplate.Suggested.Select(s => s.Template)];

    /// <summary>La cartella sorvegliata: quel che il medico salva lì entra in coda da solo.</summary>
    public string InboxPath { get; }

    public string WriteKey { get; }

    public string SkipKey { get; }

    public string BackKey { get; }

    /// <summary>La scrittura con un tasto c'è (solo su Windows); altrimenti restano i pulsanti Copia.</summary>
    public bool CanType => _service.Typing is not null;

    public bool CannotType => !CanType;

    public string TypingHelp =>
        $"Metti il cursore nel campo del gestionale e premi {WriteKey}: MedAgent scrive il valore. {SkipKey} salta una voce, {BackKey} torna indietro.";

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand), nameof(OpenDocumentCommand))]
    public partial RecordItemViewModel? SelectedItem { get; set; }

    /// <summary>C'è una scheda pronta aperta.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    [NotifyCanExecuteChangedFor(nameof(DoneAndDeleteCommand), nameof(DoneAndKeepCommand), nameof(CopyChosenCommand), nameof(StartTypingCommand))]
    public partial bool ShowRecord { get; set; }

    /// <summary>Il documento scelto è in attesa o in lettura.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    public partial bool ShowWaiting { get; set; }

    /// <summary>Il documento scelto non si è potuto leggere.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    public partial bool ShowFailure { get; set; }

    /// <summary>Niente di scelto: si spiega come funziona.</summary>
    public bool ShowPlaceholder => !ShowRecord && !ShowWaiting && !ShowFailure;

    [ObservableProperty]
    public partial string WaitingText { get; set; } = "";

    [ObservableProperty]
    public partial string FailureText { get; set; } = "";

    [ObservableProperty]
    public partial string DocumentLine { get; set; } = "";

    [ObservableProperty]
    public partial string PatientLine { get; set; } = "";

    [ObservableProperty]
    public partial string FiscalCodeLine { get; set; } = "";

    [ObservableProperty]
    public partial string DocumentText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChecks))]
    public partial bool HasWarnings { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasChecks), nameof(ChecksTitle))]
    public partial bool HasDoubts { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChecksTitle))]
    public partial string DoubtsTitle { get; set; } = "";

    /// <summary>Voci da controllare e avvisi stanno in un riquadro solo, in cima alla scheda (FR-256).</summary>
    public bool HasChecks => HasDoubts || HasWarnings;

    public string ChecksTitle => HasDoubts ? DoubtsTitle : "Avvisi";

    [ObservableProperty]
    public partial bool HasExams { get; set; }

    [ObservableProperty]
    public partial bool HasDiagnoses { get; set; }

    [ObservableProperty]
    public partial bool HasTherapies { get; set; }

    [ObservableProperty]
    public partial bool HasAdvice { get; set; }

    /// <summary>Nel documento non si è trovato niente da riportare.</summary>
    [ObservableProperty]
    public partial bool IsRecordEmpty { get; set; }

    /// <summary>"Ho controllato: nel gestionale è aperto questo paziente". Senza, non si scrive.</summary>
    [ObservableProperty]
    public partial bool PatientChecked { get; set; }

    /// <summary>Cosa si batte per ogni esame.</summary>
    [ObservableProperty]
    public partial string TypingTemplate { get; set; } = Core.Records.TypingTemplate.Default;

    /// <summary>Un esempio di quel che verrà battuto con il modello scelto.</summary>
    [ObservableProperty]
    public partial string TemplatePreview { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = "";

    public bool HasError => ErrorMessage.Length > 0;

    /// <summary>L'ultima cosa fatta, per esempio "Copiato: 3 esami".</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    public partial string StatusMessage { get; set; } = "";

    public bool HasStatus => StatusMessage.Length > 0;

    /// <summary>La scrittura guidata è attiva su questa scheda.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartTyping))]
    [NotifyCanExecuteChangedFor(nameof(StartTypingCommand), nameof(StopTypingCommand), nameof(SkipCommand), nameof(BackCommand), nameof(ChangeProgramCommand))]
    public partial bool IsTyping { get; set; }

    public bool CanStartTyping => CanType && !IsTyping;

    /// <summary>Quel che la scrittura guidata ha da dire: pronto, scritto, rifiutato e perché.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTypingInfo), nameof(ShowTypingRefusal))]
    public partial string TypingMessage { get; set; } = "";

    /// <summary>L'ultimo tasto è stato rifiutato.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTypingInfo), nameof(ShowTypingRefusal))]
    public partial bool TypingRefused { get; set; }

    public bool ShowTypingInfo => TypingMessage.Length > 0 && !TypingRefused;

    public bool ShowTypingRefusal => TypingMessage.Length > 0 && TypingRefused;

    /// <summary>"2 di 5 · Glicemia → 92 [Tab]".</summary>
    [ObservableProperty]
    public partial string TypingProgress { get; set; } = "";

    /// <summary>In quale programma si sta scrivendo, e se il titolo della finestra ha il nome del paziente.</summary>
    [ObservableProperty]
    public partial string TypingProgram { get; set; } = "";

    /// <summary>Il titolo della finestra di destinazione non contiene il nome di questo paziente.</summary>
    [ObservableProperty]
    public partial bool TitleMismatch { get; set; }

    /// <summary>I tasti globali che Windows non ha concesso (già usati da un altro programma).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHotkeyWarning))]
    public partial string HotkeyWarning { get; set; } = "";

    public bool HasHotkeyWarning => HotkeyWarning.Length > 0;

    public void Dispose()
    {
        _service.Worklist.Changed -= OnWorklistChanged;
        if (_service.Typing is not null)
        {
            _service.Typing.Changed -= OnTypingChanged;
        }
    }

    /// <summary>Rilegge l'elenco e, se serve, la scheda aperta. Lo chiamano gli eventi della coda.</summary>
    [RelayCommand]
    private void Refresh() => RefreshList();

    [RelayCommand]
    private async Task AddDocumentsAsync()
    {
        var files = await _dialogs.PickFilesAsync();
        var errors = new List<string>();
        RecordItemViewModel? last = null;
        foreach (var file in files)
        {
            try
            {
                var item = await Task.Run(() => _service.Worklist.Add(file));
                RefreshList();
                last = Items.FirstOrDefault(i => i.Id == item.Id) ?? last;
            }
            catch (RecordException e)
            {
                errors.Add($"{Path.GetFileName(file)}: {e.Message}");
            }
        }

        if (last is not null)
        {
            SelectedItem = last;
        }

        ErrorMessage = string.Join("\n", errors);
    }

    [RelayCommand]
    private void OpenInbox() => _launcher.Open(InboxPath);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void OpenDocument()
    {
        if (SelectedItem is { } item && _service.Worklist.List().FirstOrDefault(i => i.Id == item.Id) is { } current)
        {
            _launcher.Open(current.Path);
        }
    }

    private bool HasSelection() => SelectedItem is not null;

    [RelayCommand(CanExecute = nameof(CanRetry))]
    private void Retry() => Try(() => _service.Worklist.Retry(SelectedItem!.Id));

    private bool CanRetry() => SelectedItem?.State == WorklistState.Error;

    [RelayCommand(CanExecute = nameof(ShowRecord))]
    private void CopyChosen()
    {
        var chosen = Exams.Where(exam => exam.Chosen).ToList();
        if (chosen.Count == 0 || SelectedItem is null || _service.Worklist.Open(SelectedItem.Id) is not { } stored)
        {
            StatusMessage = "Non c'è nessun esame scelto da copiare.";
            return;
        }

        var date = stored.Record.Document.Date;
        var lines = chosen.Select(row => stored.Record.Exams[row.Index]).Select(e =>
            $"{e.Name}: {e.Result}{(e.Unit.Length > 0 ? " " + e.Unit : "")}{(e.Reference.Length > 0 ? $" (rif. {e.Reference})" : "")}{(e.OutOfRange == true ? " *" : "")}");
        CopyText((string.IsNullOrEmpty(date) ? "" : $"Esami del {date}\n") + string.Join("\n", lines), chosen.Count == 1 ? "1 esame" : $"{chosen.Count} esami");
    }

    [RelayCommand(CanExecute = nameof(ShowRecord))]
    private Task DoneAndDeleteAsync() => DoneAsync(deleteDocument: true);

    [RelayCommand(CanExecute = nameof(ShowRecord))]
    private Task DoneAndKeepAsync() => DoneAsync(deleteDocument: false);

    [RelayCommand(CanExecute = nameof(CanStartTypingNow))]
    private void StartTyping() => Try(() => _service.StartTyping(SelectedItem!.Id));

    private bool CanStartTypingNow() => ShowRecord && CanStartTyping;

    [RelayCommand(CanExecute = nameof(IsTyping))]
    private void StopTyping() => _service.Typing?.Stop();

    [RelayCommand(CanExecute = nameof(IsTyping))]
    private void Skip() => _service.Typing?.Skip();

    [RelayCommand(CanExecute = nameof(IsTyping))]
    private void Back() => _service.Typing?.Back();

    /// <summary>Il prossimo programma in cui si scrive diventa quello della scheda.</summary>
    [RelayCommand(CanExecute = nameof(IsTyping))]
    private void ChangeProgram() => _service.Typing?.Unlock();

    internal void GoTo(int row)
    {
        if (IsTyping)
        {
            _service.Typing?.GoTo(row);
        }
    }

    internal void CopyText(string text, string what)
    {
        _clipboard.SetText(text);
        StatusMessage = $"Copiato: {what}";
    }

    /// <summary>Una modifica del medico a una riga: si salva subito; se non va, la riga torna com'era e si dice perché.</summary>
    internal void Change(ExamChange change) => Update(new RecordChanges(Exams: [change]));

    partial void OnSelectedItemChanged(RecordItemViewModel? value)
    {
        (ErrorMessage, StatusMessage) = ("", "");
        _loadedVersion = -1;
        LoadSelected();
        RefreshTyping();
    }

    partial void OnPatientCheckedChanged(bool value)
    {
        if (!_loading)
        {
            Update(new RecordChanges(PatientChecked: value));
        }
    }

    partial void OnTypingTemplateChanged(string value)
    {
        if (!_loading && !string.IsNullOrWhiteSpace(value))
        {
            Update(new RecordChanges(TypingTemplate: value));
        }
    }

    private async Task DoneAsync(bool deleteDocument)
    {
        if (SelectedItem is not { } item)
        {
            return;
        }

        var confirmed = deleteDocument
            ? await _dialogs.ConfirmAsync(
                "Cancellare scheda e documento?",
                $"La scheda viene cancellata, e anche il file «{item.Name}» dalla cartella di arrivo. Non si può annullare.",
                "Cancella")
            : await _dialogs.ConfirmAsync(
                "Togliere la scheda dall'elenco?",
                $"La scheda viene cancellata. Il file «{item.Name}» resta nella cartella di arrivo e non verrà riletto.",
                "Togli");
        if (confirmed)
        {
            Try(() => _service.Done(item.Id, deleteDocument));
        }
    }

    private void Update(RecordChanges changes)
    {
        if (SelectedItem is not { } item)
        {
            return;
        }

        try
        {
            var stored = _service.Update(item.Id, changes);
            ErrorMessage = "";
            Show(stored);
        }
        catch (RecordException e)
        {
            ErrorMessage = Sentence(e.Message);
            _loadedVersion = -1;
            LoadSelected();
        }
    }

    private void Try(Action action)
    {
        try
        {
            action();
            ErrorMessage = "";
        }
        catch (RecordException e)
        {
            ErrorMessage = Sentence(e.Message);
        }
    }

    private static string Sentence(string message) =>
        message.Length == 0 ? message : char.ToUpper(message[0], CultureInfo.CurrentCulture) + message[1..] + (message.EndsWith('.') ? "" : ".");

    private void OnWorklistChanged(object? sender, EventArgs e) => OnUi(RefreshList);

    private void OnTypingChanged(object? sender, EventArgs e) => OnUi(RefreshTyping);

    /// <summary>Gli eventi della coda e dei tasti globali arrivano da altri thread: qui si torna su quello della finestra.</summary>
    private void OnUi(Action action)
    {
        if (_context is null || SynchronizationContext.Current == _context)
        {
            action();
        }
        else
        {
            _context.Post(_ => action(), null);
        }
    }

    private void RefreshList()
    {
        var items = _service.Worklist.List();
        var selected = SelectedItem?.Id;
        foreach (var gone in Items.Where(existing => items.All(item => item.Id != existing.Id)).ToList())
        {
            Items.Remove(gone);
        }

        for (var i = 0; i < items.Count; i++)
        {
            var existing = Items.FirstOrDefault(item => item.Id == items[i].Id);
            if (existing is null)
            {
                Items.Insert(Math.Min(i, Items.Count), new RecordItemViewModel(items[i]));
            }
            else
            {
                existing.Update(items[i]);
            }
        }

        IsEmpty = Items.Count == 0;
        if (selected is not null && Items.All(item => item.Id != selected))
        {
            SelectedItem = null;
        }
        else
        {
            LoadSelected();
        }

        RetryCommand.NotifyCanExecuteChanged();
    }

    /// <summary>Mostra il documento scelto: la scheda se è pronta, altrimenti a che punto è.</summary>
    private void LoadSelected()
    {
        var item = SelectedItem;
        ShowWaiting = item is { State: WorklistState.Waiting or WorklistState.Reading };
        ShowFailure = item is { State: WorklistState.Error };
        WaitingText = item is null ? "" : item.Detail;
        FailureText = item?.Error is { Length: > 0 } error ? Sentence(error) : "";
        if (item is not { State: WorklistState.Ready })
        {
            ShowRecord = false;
            return;
        }

        if (item.Version == _loadedVersion && ShowRecord)
        {
            return;
        }

        try
        {
            if (_service.Worklist.Open(item.Id) is { } stored)
            {
                _loadedVersion = item.Version;
                Show(stored);
                ShowRecord = true;
                return;
            }
        }
        catch (RecordException e)
        {
            ErrorMessage = Sentence(e.Message);
        }

        ShowRecord = false;
    }

    private void Show(StoredRecord stored)
    {
        _loading = true;
        try
        {
            var record = stored.Record;
            var (document, patient) = (record.Document, record.Patient);
            DocumentLine = string.Join(" · ", new[] { document.Type, document.Date, document.Facility }.Where(p => !string.IsNullOrEmpty(p)));
            var born = patient.Sex switch { "F" => "nata il", "M" => "nato il", _ => "nato/a il" };
            PatientLine = (patient.Name ?? "Paziente non trovato")
                + (string.IsNullOrEmpty(patient.Born) ? ", data di nascita non trovata" : $", {born} {patient.Born}");
            FiscalCodeLine = string.IsNullOrEmpty(patient.FiscalCode)
                ? "Codice fiscale non trovato"
                : $"Codice fiscale {patient.FiscalCode} (carattere di controllo corretto)";
            DocumentText = stored.Text;
            Replace(Warnings, record.Warnings);
            HasWarnings = Warnings.Count > 0;
            var doubts = RecordBuilder.ToCheck(record);
            Replace(Doubts, doubts.Select(d => $"{d.Section}: {d.Item} — {d.Reason}"));
            HasDoubts = Doubts.Count > 0;
            DoubtsTitle = Doubts.Count == 1 ? "1 voce da controllare per prima" : $"{Doubts.Count} voci da controllare per prime";

            if (Exams.Count == record.Exams.Count && Exams.Select(e => e.Name).SequenceEqual(record.Exams.Select(e => e.Name)))
            {
                // La stessa scheda, con un valore cambiato: le righe restano, così il cursore non salta.
                for (var i = 0; i < Exams.Count; i++)
                {
                    Exams[i].Load(record.Exams[i]);
                }
            }
            else
            {
                Exams.Clear();
                for (var i = 0; i < record.Exams.Count; i++)
                {
                    Exams.Add(new ExamRowViewModel(this, i, record.Exams[i]));
                }
            }

            Replace(Diagnoses, record.Diagnoses.Select(d => new StatementRowViewModel(this, d.Text, d.Check)));
            Replace(Therapies, record.Therapies.Select(t => new StatementRowViewModel(
                this, t.Drug + (t.Dosage.Length > 0 ? ": " + t.Dosage : ""), t.Check, t.Suspended)));
            Replace(Advice, record.Advice.Select(a => new StatementRowViewModel(this, a.Text, a.Check)));
            (HasExams, HasDiagnoses, HasTherapies, HasAdvice) = (Exams.Count > 0, Diagnoses.Count > 0, Therapies.Count > 0, Advice.Count > 0);
            IsRecordEmpty = !(HasExams || HasDiagnoses || HasTherapies || HasAdvice);
            PatientChecked = stored.PatientChecked;
            TypingTemplate = stored.TypingTemplate;
            TemplatePreview = RecordService.EntriesToWrite(stored) is [var example, ..]
                ? $"Per esempio: {Core.Records.TypingTemplate.Preview(stored.TypingTemplate, example)}"
                : "";
        }
        finally
        {
            _loading = false;
        }

        if (SelectedItem is { } item && _service.Worklist.List().FirstOrDefault(i => i.Id == item.Id) is { } current)
        {
            _loadedVersion = current.Version;
        }

        MarkTypingRows(_service.Typing?.Status());
    }

    private void RefreshTyping()
    {
        var status = _service.Typing?.Status();
        IsTyping = status?.ActiveId is { } active && active == SelectedItem?.Id;
        // Un messaggio vale per la scheda in scrittura; a scrittura ferma, per chi guarda.
        var mine = status is not null && (status.ActiveId is null || IsTyping);
        TypingMessage = mine ? status!.Message : "";
        TypingRefused = mine && status!.Outcome == GuidedTyping.OutcomeRefused;
        if (IsTyping && status is not null)
        {
            TypingProgress = status.Next is { } next
                ? $"{status.Index + 1} di {status.Total} · {next.Name}  →  {status.NextPreview}"
                : $"{status.WrittenRows.Count} valori scritti";
            TitleMismatch = status.TitleHasPatient == false;
            TypingProgram = status.Program is null
                ? $"Metti il cursore nel campo e premi {WriteKey}. Il primo programma in cui scrivi diventa quello della scheda."
                : $"Scrive in {status.Program}."
                    + status.TitleHasPatient switch
                    {
                        true => " Il titolo della finestra contiene il nome del paziente.",
                        false => " ATTENZIONE: nel titolo della finestra non c'è il nome di questo paziente.",
                        _ => "",
                    };
        }
        else
        {
            (TypingProgress, TypingProgram, TitleMismatch) = ("", "", false);
        }

        MarkTypingRows(status);
    }

    private void MarkTypingRows(TypingStatus? status)
    {
        var active = status is not null && IsTyping;
        foreach (var row in Exams)
        {
            row.CanWriteFromHere = active && status!.Rows.Contains(row.Index);
            row.IsNext = active && status!.Next?.Row == row.Index;
            row.IsWritten = active && status!.WrittenRows.Contains(row.Index);
        }
    }

    private static void Replace<T>(ObservableCollection<T> target, IEnumerable<T> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }
}
