using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedAgent.Core.Configuration;
using MedAgent.Core.Permissions;
using MedAgent.Core.Records;
using MedAgent.Core.Works;
using MedAgent.Presentation.Services;

namespace MedAgent.Presentation.ViewModels;

/// <summary>Un lavoro nell'elenco (FR-301).</summary>
public sealed class WorkItemViewModel
{
    public WorkItemViewModel(Work work)
    {
        ArgumentNullException.ThrowIfNull(work);
        Work = work;
    }

    public Work Work { get; }

    public string Title => Work.Title;

    /// <summary>Quando parte, in parole.</summary>
    public string ScheduleText => WorkText.Schedule(Work);

    public override string ToString() => Title;
}

/// <summary>Un'esecuzione, com'è andata (FR-306).</summary>
public sealed class WorkRunViewModel
{
    public WorkRunViewModel(WorkRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        Run = run;
    }

    public WorkRun Run { get; }

    public string Header => $"{WorkText.State(Run.State)} · {WorkText.Moment(Run.Started ?? Run.Created)}{Duration}";

    public string Summary => Run.IsActive ? Run.LastStep : Run.Summary;

    public bool HasSummary => Summary.Length > 0;

    /// <summary>Quante cose ha fatto, e quante senza chiedere: il medico deve poterlo vedere.</summary>
    public string Counts => Run.Steps == 0 ? "" : Run.AutomaticActions switch
    {
        0 => $"{Run.Steps} passi, nessuna azione senza chiedere",
        1 => $"{Run.Steps} passi, un'azione senza chiedere",
        var actions => $"{Run.Steps} passi, {actions} azioni senza chiedere",
    };

    public bool HasCounts => Run.Steps > 0;

    /// <summary>Le azioni dal registro di MedAgent: il resoconto lo scrive il modello, e può sbagliare.</summary>
    public string Actions => string.Join('\n', Run.Actions.Select((action, i) => $"{i + 1}. {action.Text}" + action.Result switch
    {
        WorkActionResult.Done => "",
        WorkActionResult.Failed => " (non riuscito)",
        _ => " (negato da te)",
    }));

    public bool HasActions => Run.Actions.Count > 0;

    public string ActionsHeader => Run.Actions.Count(action => action.Result == WorkActionResult.Done) switch
    {
        0 => "Azioni fatte davvero: nessuna",
        var count => $"Azioni fatte davvero: {count}",
    };

    public bool CanOpen => Run.SessionId is not null && !Run.IsActive;

    private string Duration => Run is { Started: { } started, Ended: { } ended }
        ? (ended - started).TotalMinutes is >= 1 and var minutes ? $", {minutes:0} min" : ", meno di un minuto"
        : "";
}

/// <summary>Un giorno della settimana da scegliere.</summary>
public sealed partial class DayChoiceViewModel : ObservableObject
{
    public DayChoiceViewModel(DayOfWeek day)
    {
        Day = day;
        var names = WorkText.Italian.DateTimeFormat;
        Name = names.GetDayName(day);
        ShortName = names.GetAbbreviatedDayName(day);
    }

    public DayOfWeek Day { get; }

    public string Name { get; }

    public string ShortName { get; }

    /// <summary>È un <c>bool?</c> perché così lo vuole la casella di spunta.</summary>
    [ObservableProperty]
    public partial bool? IsChosen { get; set; } = false;
}

/// <summary>La pagina dei lavori (FR-301 … FR-314): l'elenco, il modulo, le esecuzioni, la richiesta che aspetta il medico.</summary>
public sealed partial class WorksViewModel : ObservableObject, IDisposable
{
    private const int MaxSuggestions = 12;

    private readonly WorkEngine _engine;
    private readonly IDialogService _dialogs;
    private readonly IProgramCatalog _programs;
    private readonly SynchronizationContext? _context = SynchronizationContext.Current;
    private Work _edited = new();
    private IReadOnlyList<string> _programNames = [];
    private int _refreshing;

    public WorksViewModel(WorkEngine engine, IDialogService dialogs, IProgramCatalog programs, MedAgentOptions options)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(options);
        _engine = engine;
        _dialogs = dialogs;
        _programs = programs;
        StopKey = Hotkey.Display(options.Works.StopKey);
        engine.Changed += OnEngineChanged;
        Refresh();
    }

    /// <summary>Il medico vuole rileggere la conversazione di un'esecuzione.</summary>
    public event EventHandler<string>? OpenRequested;

    /// <summary>Un lavoro si è appena fermato ad aspettare il medico.</summary>
    public event EventHandler? DoctorNeeded;

    public ObservableCollection<WorkItemViewModel> Works { get; } = [];

    /// <summary>Le esecuzioni del lavoro scelto, la più recente per prima.</summary>
    public ObservableCollection<WorkRunViewModel> Runs { get; } = [];

    /// <summary>Il tasto globale che ferma tutto (FR-314).</summary>
    public string StopKey { get; }

    /// <summary>Perché il tasto di stop non c'è, se Windows non lo concede.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStopKeyWarning))]
    public partial string StopKeyWarning { get; set; } = "";

    public bool HasStopKeyWarning => StopKeyWarning.Length > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(SelectedTitle), nameof(SelectedPrompt), nameof(SelectedPlaces), nameof(SelectedSchedule))]
    [NotifyCanExecuteChangedFor(nameof(EditCommand), nameof(DeleteCommand), nameof(RunNowCommand))]
    public partial WorkItemViewModel? SelectedWork { get; set; }

    public bool HasSelection => SelectedWork is not null;

    public string SelectedTitle => SelectedWork?.Title ?? "";

    public string SelectedPrompt => SelectedWork?.Work.Prompt ?? "";

    public string SelectedSchedule => SelectedWork is { } item ? WorkText.ScheduleAndNext(item.Work) : "";

    /// <summary>Dove il lavoro agisce senza chiedere, in parole.</summary>
    public string SelectedPlaces => SelectedWork is { } item ? WorkText.Places(item.Work) : "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoRuns))]
    public partial bool HasRuns { get; set; }

    public bool HasNoRuns => !HasRuns;

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    /// <summary>Un'altra finestra di MedAgent tiene i lavori: qui non partono.</summary>
    [ObservableProperty]
    public partial bool IsOtherWindowOwner { get; set; }

    // ------------------------------------------------------------------ il lavoro in corso

    /// <summary>Manca il modello clinico: i lavori si possono scrivere ma non partono (FR-317).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunNowCommand))]
    public partial bool IsBlocked { get; set; }

    /// <summary>Un lavoro sta girando: mouse e tastiera possono muoversi da soli.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUsingPc))]
    [NotifyCanExecuteChangedFor(nameof(StopCommand))]
    public partial bool IsRunning { get; set; }

    /// <summary>Falso mentre aspetta il medico: lì mouse e tastiera stanno fermi.</summary>
    public bool IsUsingPc => IsRunning && !HasPendingApproval;

    [ObservableProperty]
    public partial string RunningText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingApproval), nameof(IsUsingPc))]
    [NotifyCanExecuteChangedFor(nameof(AllowCommand), nameof(DenyCommand))]
    public partial ApprovalViewModel? PendingApproval { get; set; }

    public bool HasPendingApproval => PendingApproval is not null;

    // ------------------------------------------------------------------ il modulo

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBrowsing))]
    public partial bool IsEditing { get; set; }

    public bool IsBrowsing => !IsEditing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = "";

    public bool HasError => ErrorMessage.Length > 0;

    [ObservableProperty]
    public partial string EditTitle { get; set; } = "";

    [ObservableProperty]
    public partial string EditPrompt { get; set; } = "";

    /// <summary>Le scelte di quando parte, nell'ordine di <see cref="WorkRepeat"/>.</summary>
    public IReadOnlyList<string> RepeatChoices { get; } = ["Solo quando lo avvio io", "Una volta", "Ogni giorno", "In certi giorni della settimana"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTime), nameof(HasDate), nameof(HasDays))]
    public partial int EditRepeatIndex { get; set; }

    public bool HasTime => EditRepeatIndex > 0;

    public bool HasDate => EditRepeatIndex == (int)WorkRepeat.Once;

    public bool HasDays => EditRepeatIndex == (int)WorkRepeat.Weekly;

    [ObservableProperty]
    public partial TimeSpan EditTime { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset? EditDate { get; set; }

    public IReadOnlyList<DayChoiceViewModel> EditDays { get; } =
        [.. Enumerable.Range(1, 7).Select(day => new DayChoiceViewModel((DayOfWeek)(day % 7)))];

    /// <summary>I programmi in cui agisce da solo, uno per riga.</summary>
    [ObservableProperty]
    public partial string EditPrograms { get; set; } = "";

    /// <summary>I siti in cui agisce da solo, uno per riga.</summary>
    [ObservableProperty]
    public partial string EditSites { get; set; } = "";

    [ObservableProperty]
    public partial double EditMaxMinutes { get; set; } = Work.DefaultMaxMinutes;

    [ObservableProperty]
    public partial double EditMaxSteps { get; set; } = Work.DefaultMaxSteps;

    [ObservableProperty]
    public partial bool EditEnabled { get; set; } = true;

    /// <summary>Che cosa il medico sta cercando nel menu Start.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddProgramCommand))]
    public partial string ProgramSearch { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<string> ProgramSuggestions { get; set; } = [];

    [RelayCommand]
    private Task NewAsync() => EditAsync(new Work());

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private Task EditAsync() => EditAsync(SelectedWork!.Work);

    private async Task EditAsync(Work work)
    {
        _edited = work;
        (EditTitle, EditPrompt, ErrorMessage, ProgramSearch) = (work.Title, work.Prompt, "", "");
        EditRepeatIndex = (int)work.Schedule.Repeat;
        EditTime = work.Schedule.Repeat == WorkRepeat.Manual ? new TimeSpan(8, 0, 0) : work.Schedule.Time.ToTimeSpan();
        EditDate = work.Schedule.Date is { } date ? new DateTimeOffset(date.ToDateTime(TimeOnly.MinValue)) : DateTimeOffset.Now.Date;
        foreach (var day in EditDays)
        {
            day.IsChosen = work.Schedule.Days?.Contains(day.Day) ?? day.Day is not (DayOfWeek.Saturday or DayOfWeek.Sunday);
        }

        EditPrograms = string.Join(Environment.NewLine, work.Programs);
        EditSites = string.Join(Environment.NewLine, work.Sites);
        (EditMaxMinutes, EditMaxSteps, EditEnabled) = (work.MaxMinutes, work.MaxSteps, work.Enabled);
        IsEditing = true;
        _programNames = await Task.Run(_programs.Names);
    }

    partial void OnProgramSearchChanged(string value)
    {
        // Scorrendo i suggerimenti con le frecce la casella prende il nome scelto: l'elenco deve restare com'è.
        if (!ProgramSuggestions.Contains(value))
        {
            var wanted = SensitiveActions.Simplify(value);
            ProgramSuggestions = wanted.Length == 0 ? [] :
                [.. _programNames.Where(name => SensitiveActions.Simplify(name).Contains(wanted, StringComparison.Ordinal)).Take(MaxSuggestions)];
        }
    }

    /// <summary>Aggiunge il programma all'elenco del lavoro, se un lavoro lo può usare da solo.</summary>
    [RelayCommand(CanExecute = nameof(CanAddProgram))]
    private void AddProgram()
    {
        var name = ProgramSearch.Trim();
        if (WorkAuthorization.WhyNotProgram(name) is { } why)
        {
            ErrorMessage = why;
            return;
        }

        var programs = Lines(EditPrograms);
        if (!programs.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            EditPrograms = string.Join(Environment.NewLine, programs.Append(name));
        }

        (ProgramSearch, ErrorMessage) = ("", "");
    }

    private bool CanAddProgram() => !string.IsNullOrWhiteSpace(ProgramSearch);

    [RelayCommand]
    private void Save()
    {
        var repeat = (WorkRepeat)Math.Max(EditRepeatIndex, 0);
        var work = _edited with
        {
            Title = EditTitle,
            Prompt = EditPrompt,
            Schedule = new WorkSchedule(
                repeat,
                repeat == WorkRepeat.Manual ? default : new TimeOnly(EditTime.Hours, EditTime.Minutes),
                repeat == WorkRepeat.Once && EditDate is { } date ? DateOnly.FromDateTime(date.LocalDateTime) : null,
                repeat == WorkRepeat.Weekly ? [.. EditDays.Where(day => day.IsChosen == true).Select(day => day.Day)] : null),
            Programs = Lines(EditPrograms),
            Sites = Lines(EditSites),

            // Una casella numerica svuotata vale "non un numero": resta il valore di prima.
            MaxMinutes = double.IsNaN(EditMaxMinutes) ? _edited.MaxMinutes : (int)EditMaxMinutes,
            MaxSteps = double.IsNaN(EditMaxSteps) ? _edited.MaxSteps : (int)EditMaxSteps,
            Enabled = EditEnabled,
        };
        if (_engine.Validate(work) is { } error)
        {
            ErrorMessage = error;
            return;
        }

        var saved = _engine.Save(work);
        IsEditing = false;
        Refresh();
        SelectedWork = Works.FirstOrDefault(item => item.Work.Id == saved.Id);
    }

    [RelayCommand]
    private void CancelEdit() => (IsEditing, ErrorMessage) = (false, "");

    private static string[] Lines(string text) =>
        text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // ------------------------------------------------------------------ eseguire, fermare, rispondere

    [RelayCommand(CanExecute = nameof(CanRunNow))]
    private void RunNow() => _engine.RunNow(SelectedWork!.Work.Id);

    private bool CanRunNow() => HasSelection && !IsBlocked && !Runs.Any(run => run.Run.IsActive);

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop() => _engine.StopAll();

    [RelayCommand(CanExecute = nameof(HasPendingApproval))]
    private void Allow() => _engine.Decide(PendingApproval!.Request.RequestId, allow: true);

    [RelayCommand(CanExecute = nameof(HasPendingApproval))]
    private void Deny() => _engine.Decide(PendingApproval!.Request.RequestId, allow: false);

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteAsync()
    {
        var work = SelectedWork!.Work;
        if (!await _dialogs.ConfirmAsync(
                "Cancellare il lavoro?", $"«{work.Title}», le sue esecuzioni e le loro conversazioni si cancellano per sempre.", "Cancella"))
        {
            return;
        }

        try
        {
            await _engine.DeleteAsync(work.Id);
            ErrorMessage = "";
        }
        catch (InvalidOperationException e)
        {
            ErrorMessage = e.Message;
        }
    }

    [RelayCommand]
    private void OpenRun(WorkRunViewModel? run)
    {
        if (run is { CanOpen: true })
        {
            OpenRequested?.Invoke(this, run.Run.SessionId!);
        }
    }

    // ------------------------------------------------------------------ il motore cambia da un altro thread

    private void OnEngineChanged(object? sender, EventArgs e)
    {
        if (_context is null)
        {
            Refresh();
        }
        else if (Interlocked.Exchange(ref _refreshing, 1) == 0)
        {
            _context.Post(_ => Refresh(), null);
        }
    }

    [RelayCommand]
    private void Refresh()
    {
        Interlocked.Exchange(ref _refreshing, 0);
        IsBlocked = !_engine.CanWork;
        var selected = SelectedWork?.Work;
        var works = _engine.Works.OrderBy(work => work.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (!works.SequenceEqual(Works.Select(item => item.Work)))
        {
            Works.Clear();
            foreach (var work in works)
            {
                Works.Add(new WorkItemViewModel(work));
            }

            SelectedWork = Works.FirstOrDefault(item => item.Work.Id == selected?.Id) ?? Works.FirstOrDefault();
        }

        IsEmpty = Works.Count == 0;
        RefreshRuns();
        var active = _engine.Runs.LastOrDefault(run => run.State is WorkRunState.Running or WorkRunState.AwaitingDoctor)
            ?? _engine.Runs.LastOrDefault(run => run.IsActive);
        IsRunning = active is not null;
        RunningText = active is null ? "" : $"«{active.Title}»: {(active.LastStep.Length > 0 ? active.LastStep : WorkText.State(active.State))}";
        var pending = _engine.PendingApproval;
        if (pending?.RequestId != PendingApproval?.Request.RequestId)
        {
            PendingApproval = pending is null ? null : new ApprovalViewModel(pending);
            if (pending is not null)
            {
                DoctorNeeded?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    /// Le conversazioni scritte dai lavori: si rileggono dalla pagina dei lavori e dalla cronologia, e non
    /// riempiono la barra laterale (FR-252).
    /// </summary>
    public IReadOnlySet<string> SessionIds() => _engine.Runs.Select(run => run.SessionId).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>Dice se i lavori partono da questa finestra; si chiama dopo l'avvio del motore.</summary>
    public void CheckOwner() => IsOtherWindowOwner = !_engine.IsOwner;

    private void RefreshRuns()
    {
        var runs = SelectedWork is { } item ? _engine.Runs.Where(run => run.WorkId == item.Work.Id).Take(50).ToList() : [];
        if (!runs.SequenceEqual(Runs.Select(run => run.Run)))
        {
            Runs.Clear();
            foreach (var run in runs)
            {
                Runs.Add(new WorkRunViewModel(run));
            }
        }

        HasRuns = Runs.Count > 0;
        RunNowCommand.NotifyCanExecuteChanged();
    }

    partial void OnSelectedWorkChanged(WorkItemViewModel? value) => RefreshRuns();

    public void Dispose() => _engine.Changed -= OnEngineChanged;
}

/// <summary>I lavori in parole, per il medico.</summary>
internal static class WorkText
{
    public static CultureInfo Italian { get; } = CultureInfo.GetCultureInfo("it-IT");

    public static string State(WorkRunState state) => state switch
    {
        WorkRunState.Queued => "In coda",
        WorkRunState.Running => "In corso",
        WorkRunState.AwaitingDoctor => "Aspetta te",
        WorkRunState.Completed => "Finito",
        WorkRunState.Failed => "Non riuscito",
        WorkRunState.Cancelled => "Fermato",
        _ => "Saltato",
    };

    public static string Moment(DateTimeOffset moment) => moment.ToLocalTime().ToString("ddd d MMMM, HH:mm", Italian);

    public static string Schedule(Work work)
    {
        var schedule = work.Schedule;
        var time = schedule.Time.ToString("HH:mm", Italian);
        var text = schedule.Repeat switch
        {
            WorkRepeat.Once => $"Il {schedule.Date?.ToString("d MMMM yyyy", Italian)} alle {time}",
            WorkRepeat.Daily => $"Ogni giorno alle {time}",
            WorkRepeat.Weekly => $"{string.Join(", ", (schedule.Days ?? []).OrderBy(day => ((int)day + 6) % 7).Select(Italian.DateTimeFormat.GetAbbreviatedDayName))} alle {time}",
            _ => "Parte solo a mano",
        };
        return work.Enabled || schedule.Repeat == WorkRepeat.Manual ? text : text + " (sospeso)";
    }

    public static string ScheduleAndNext(Work work) =>
        work.NextDue is { } next ? $"{Schedule(work)}. La prossima volta: {Moment(next)}." : Schedule(work) + ".";

    public static string Places(Work work)
    {
        var places = work.Programs.Concat(work.Sites).ToList();
        return places.Count == 0
            ? "Chiede conferma per ogni azione."
            : $"Agisce da solo in: {string.Join(", ", places)}. Per inviare, firmare, emettere, cancellare o pagare si ferma e aspetta te.";
    }
}
