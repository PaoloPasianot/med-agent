using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Permissions;
using MedAgent.Core.Recipes;
using MedAgent.Presentation.Services;

namespace MedAgent.Presentation.ViewModels;

/// <summary>Una cosa da fare dell'elenco dell'agente.</summary>
public sealed class TodoItemViewModel(string text, bool done)
{
    public string Text { get; } = text;

    public bool Done { get; } = done;

    /// <summary>Il nome che una tecnologia assistiva legge: dice anche se è fatta.</summary>
    public string AccessibleName => Done ? $"Fatta: {Text}" : $"Da fare: {Text}";
}

/// <summary>La chat (FR-101, FR-108): messaggi in arrivo, conferme, Stop, contesto.</summary>
public sealed partial class ChatViewModel : ObservableObject, IDisposable
{
    private readonly IConversationFactory _factory;
    private readonly string _workingDirectory;
    private readonly IDialogService? _dialogs;
    private readonly IClipboardService? _clipboard;

    // Le conversazioni lasciate con una richiesta di permesso aperta: la richiesta vive solo in memoria, e
    // chi passa a un'altra conversazione deve ritrovarla quando torna.
    private readonly Dictionary<string, IConversation> _waitingForDoctor = new(StringComparer.Ordinal);
    private Task _running = Task.CompletedTask;
    private IConversation? _conversation;
    private CancellationTokenSource? _turn;
    private ChatItemViewModel? _answer;
    private ChatItemViewModel? _reasoning;

    public ChatViewModel(
        IConversationFactory factory, string? workingDirectory = null, IDialogService? dialogs = null, IClipboardService? clipboard = null)
    {
        _factory = factory;
        _dialogs = dialogs;
        _clipboard = clipboard;
        _workingDirectory = workingDirectory ?? AppPaths.DocumentsFolder();
    }

    public ObservableCollection<ChatItemViewModel> Items { get; } = [];

    /// <summary>I documenti allegati al messaggio che si sta scrivendo (FR-253).</summary>
    public ObservableCollection<AttachmentViewModel> Attachments { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial bool HasAttachments { get; set; }

    /// <summary>La conversazione aperta; vuoto in una chat nuova. Serve alla barra laterale per segnarla (FR-252).</summary>
    [ObservableProperty]
    public partial string SessionId { get; set; } = "";

    /// <summary>Le cose da fare che l'agente si è scritto per questa conversazione (FR-223).</summary>
    public ObservableCollection<TodoItemViewModel> Todos { get; } = [];

    [ObservableProperty]
    public partial bool HasTodos { get; set; }

    /// <summary>"2 di 5 fatte".</summary>
    [ObservableProperty]
    public partial string TodosSummary { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand))]
    public partial string InputText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SendCommand), nameof(StopCommand), nameof(NewConversationCommand), nameof(RetryCommand), nameof(SummarizeCommand))]
    [NotifyCanExecuteChangedFor(nameof(RegenerateCommand), nameof(EditLastCommand), nameof(AttachCommand))]
    [NotifyCanExecuteChangedFor(nameof(AllowOnceCommand), nameof(AlwaysAllowCommand), nameof(DenyCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }

    /// <summary>Nella casella c'è <i>Invia</i>; mentre l'agente lavora al suo posto c'è <i>Stop</i>.</summary>
    public bool IsIdle => !IsBusy;

    /// <summary>L'agente lavora e per ora non c'è niente che si muove: la chat lo dice (FR-101).</summary>
    [ObservableProperty]
    public partial bool IsWaiting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPendingApproval))]
    [NotifyCanExecuteChangedFor(nameof(SendCommand), nameof(AllowOnceCommand), nameof(AlwaysAllowCommand), nameof(DenyCommand))]
    [NotifyCanExecuteChangedFor(nameof(RegenerateCommand), nameof(EditLastCommand))]
    public partial ApprovalViewModel? PendingApproval { get; set; }

    /// <summary>Il medico sta riscrivendo il suo ultimo messaggio: all'invio lo sostituisce (FR-205).</summary>
    [ObservableProperty]
    public partial bool IsEditingLast { get; set; }

    /// <summary>Il modello non ha risposto: si può riprovare (FR-013).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RetryCommand))]
    public partial bool CanRetry { get; set; }

    [ObservableProperty]
    public partial string Title { get; set; } = "";

    /// <summary>Token scritti e velocità dell'ultima risposta (FR-211); vuoto finché non ce n'è una.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LastTurnText))]
    public partial string LastTurnInfo { get; set; } = "";

    public string LastTurnText => LastTurnInfo.Length == 0 ? "" : $"Ultima risposta: {LastTurnInfo}.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsageText), nameof(HasUsage))]
    public partial int UsagePercent { get; set; }

    public bool HasUsage => UsagePercent > 0;

    /// <summary>"Memoria della conversazione: 42%".</summary>
    public string UsageText => $"Memoria della conversazione: {UsagePercent}%";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUsageWarning), nameof(IsUsageCritical), nameof(IsUsageHigh))]
    public partial UsageLevel UsageLevel { get; set; }

    public bool HasPendingApproval => PendingApproval is not null;

    public bool IsUsageWarning => UsageLevel == UsageLevel.Warning;

    public bool IsUsageCritical => UsageLevel == UsageLevel.Critical;

    /// <summary>Oltre il 75% la chat propone di riassumere (FR-254).</summary>
    public bool IsUsageHigh => UsageLevel != UsageLevel.Normal;

    public bool IsEmpty => Items.Count == 0;

    public bool HasConversation => !IsEmpty;

    /// <summary>Scatta quando una conversazione è stata salvata: la cronologia si aggiorna.</summary>
    public event EventHandler? ConversationSaved;

    public void Dispose() => _turn?.Dispose();

    /// <summary>Apre una conversazione salvata (FR-102).</summary>
    public async Task LoadSessionAsync(string sessionId)
    {
        if (IsBusy)
        {
            return;
        }

        KeepIfWaiting();
        var conversation = _waitingForDoctor.Remove(sessionId, out var waiting) ? waiting : await Task.Run(() => _factory.ResumeAsync(sessionId));
        if (conversation is null)
        {
            AddNotice(NoticeKind.Warning, "Questa conversazione non esiste più.");
            return;
        }

        Show(conversation);
    }

    /// <summary>
    /// Chiude la conversazione aperta, fermando la risposta se sta arrivando. Serve prima di cancellarla: un
    /// turno in corso, finendo, la salverebbe di nuovo.
    /// </summary>
    public async Task CloseAsync()
    {
        if (IsBusy)
        {
            _turn?.Cancel();
            await _running;
        }

        PendingApproval = null;
        NewConversation();
    }

    /// <summary>Una conversazione cancellata non aspetta più nessuno; <c>null</c> per tutte.</summary>
    public void Forget(string? sessionId)
    {
        if (sessionId is null)
        {
            _waitingForDoctor.Clear();
        }
        else
        {
            _waitingForDoctor.Remove(sessionId);
        }
    }

    private void KeepIfWaiting()
    {
        if (PendingApproval is not null && _conversation is { } conversation)
        {
            _waitingForDoctor[conversation.SessionId] = conversation;
        }
    }

    /// <summary>Avvia una ricetta in una conversazione nuova (FR-103).</summary>
    public async Task StartRecipeAsync(RenderedRecipe rendered)
    {
        ArgumentNullException.ThrowIfNull(rendered);
        if (IsBusy)
        {
            return;
        }

        KeepIfWaiting();
        var recipe = rendered.Recipe;
        var conversation = await Task.Run(() => _factory.CreateAsync(new ConversationRequest(
            _workingDirectory, rendered.Instructions, recipe.UseTools, recipe.Temperature, Persist: true, Title: recipe.Title)));
        Show(conversation);
        if (rendered.Prompt is { Length: > 0 } prompt)
        {
            Items.Add(new ChatItemViewModel(ChatItemKind.User, prompt.Trim()));
            NotifyItems();
            await RunAsync(token => conversation.SendAsync(prompt, token));
        }
    }

    /// <summary>Un file trascinato sulla chat, o scelto con Allega, si aggiunge al messaggio (FR-108, FR-202).</summary>
    public void AddFilePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Attachments.Any(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            Attachments.Add(new AttachmentViewModel(path, RemoveAttachment));
            HasAttachments = true;
        }
    }

    private void RemoveAttachment(AttachmentViewModel attachment)
    {
        Attachments.Remove(attachment);
        HasAttachments = Attachments.Count > 0;
    }

    private void ClearDraft()
    {
        InputText = "";
        Attachments.Clear();
        HasAttachments = false;
    }

    /// <summary>La conversazione aperta ha cambiato titolo nella barra laterale o nella cronologia.</summary>
    public void Rename(string title)
    {
        _conversation?.Rename(title);
        Title = title;
    }

    [RelayCommand(CanExecute = nameof(CanSend))]
    private async Task SendAsync()
    {
        var text = UserMessage.Compose(InputText, [.. Attachments.Select(a => a.Path)]);
        ClearDraft();
        var conversation = _conversation ??= await Task.Run(() => _factory.CreateAsync(new ConversationRequest(_workingDirectory)));
        SessionId = conversation.SessionId;
        if (Title.Length == 0)
        {
            // La risposta può farsi aspettare: la conversazione ha un nome da subito.
            Title = ConversationService.MakeTitle(text);
        }

        var replacing = IsEditingLast;
        IsEditingLast = false;
        if (replacing)
        {
            RemoveFromLastUserItem(includingItem: true);
        }

        Items.Add(new ChatItemViewModel(ChatItemKind.User, text));
        NotifyItems();
        await RunAsync(replacing ? token => conversation.EditLastAsync(text, token) : token => conversation.SendAsync(text, token));
    }

    /// <summary>Fa scegliere dei file e ne mette i percorsi nel messaggio (FR-202).</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task AttachAsync()
    {
        if (_dialogs is null)
        {
            return;
        }

        foreach (var path in await _dialogs.PickFilesAsync())
        {
            AddFilePath(path);
        }
    }

    /// <summary>Copia negli appunti il testo di una voce, com'è stato scritto (FR-203).</summary>
    [RelayCommand]
    private void Copy(ChatItemViewModel? item)
    {
        if (item is not null)
        {
            _clipboard?.SetText(item.Kind == ChatItemKind.Tool ? item.Result : item.Text);
        }
    }

    /// <summary>Toglie l'ultima risposta e richiama il modello sulla stessa domanda (FR-204).</summary>
    [RelayCommand(CanExecute = nameof(CanRework))]
    private Task RegenerateAsync()
    {
        var conversation = _conversation!;
        IsEditingLast = false;
        RemoveFromLastUserItem(includingItem: false);
        return RunAsync(conversation.RegenerateAsync);
    }

    /// <summary>Riporta l'ultimo messaggio nella casella, per correggerlo (FR-205).</summary>
    [RelayCommand(CanExecute = nameof(CanRework))]
    private void EditLast()
    {
        if (Items.LastOrDefault(i => i.Kind == ChatItemKind.User) is { } last)
        {
            ClearDraft();
            InputText = last.Text;
            foreach (var document in last.Documents)
            {
                AddFilePath(document.Path);
            }

            IsEditingLast = true;
        }
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditingLast = false;
        ClearDraft();
    }

    /// <summary>
    /// Rifà l'ultima risposta; se il modello non aveva risposto, lo richiama sullo stesso messaggio. È il
    /// pulsante sotto l'ultima risposta, o nell'avviso che ne ha preso il posto (FR-254).
    /// </summary>
    [RelayCommand]
    private Task RedoAsync() => CanRetryNow() ? RetryAsync() : CanRework() ? RegenerateAsync() : Task.CompletedTask;

    private bool CanRework() => !IsBusy && PendingApproval is null && _conversation is not null && Items.Any(i => i.Kind == ChatItemKind.User);

    private void RemoveFromLastUserItem(bool includingItem)
    {
        var index = -1;
        for (var i = Items.Count - 1; i >= 0 && index < 0; i--)
        {
            index = Items[i].Kind == ChatItemKind.User ? i : -1;
        }

        if (index < 0)
        {
            return;
        }

        for (var i = Items.Count - 1; i >= (includingItem ? index : index + 1); i--)
        {
            Items.RemoveAt(i);
        }
    }

    /// <summary>Correggi e Rifai stanno sotto il messaggio a cui si riferiscono, e solo sull'ultimo (FR-254).</summary>
    private void MarkLastItems()
    {
        var rework = CanRework();
        var question = rework ? Items.LastOrDefault(i => i.Kind == ChatItemKind.User) : null;
        var after = question is null ? [] : Items.Skip(Items.IndexOf(question) + 1).ToList();
        var answer = after.LastOrDefault(i => i is { Kind: ChatItemKind.Assistant } or { Kind: ChatItemKind.Notice, Severity: not NoticeKind.Information })
            ?? after.LastOrDefault(i => i.Kind == ChatItemKind.Notice);
        // Copia sta sotto la risposta finita, non sotto ogni frase detta tra uno strumento e l'altro.
        var last = !IsBusy;
        foreach (var item in Items.Reverse())
        {
            item.CanEdit = ReferenceEquals(item, question);
            item.CanRedo = ReferenceEquals(item, answer);
            item.IsFinalAnswer = item.Kind == ChatItemKind.Assistant && last;
            last = item.Kind switch { ChatItemKind.User => true, ChatItemKind.Assistant => false, _ => last };
        }
    }

    private void NotifyItems()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(HasConversation));
        MarkLastItems();
    }

    partial void OnIsBusyChanged(bool value)
    {
        MarkLastItems();
        ShowWaiting();
    }

    private void ShowWaiting() => IsWaiting = IsBusy && _answer is null && Items.LastOrDefault() is not { IsRunning: true };

    partial void OnPendingApprovalChanged(ApprovalViewModel? value) => MarkLastItems();

    private bool CanSend() => !IsBusy && PendingApproval is null && (HasAttachments || !string.IsNullOrWhiteSpace(InputText));

    [RelayCommand(CanExecute = nameof(IsBusy))]
    private void Stop() => _turn?.Cancel();

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private void NewConversation()
    {
        KeepIfWaiting();
        _conversation = null;
        SessionId = "";
        if (IsEditingLast)
        {
            ClearDraft();
        }

        Items.Clear();
        ShowTodos([]);
        PendingApproval = null;
        CanRetry = false;
        IsEditingLast = false;
        LastTurnInfo = "";
        Title = "";
        UsagePercent = 0;
        UsageLevel = UsageLevel.Normal;
        NotifyItems();
    }

    [RelayCommand(CanExecute = nameof(CanRetryNow))]
    private Task RetryAsync() => _conversation is { } conversation ? RunAsync(conversation.RetryAsync) : Task.CompletedTask;

    private bool CanRetryNow() => !IsBusy && CanRetry;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private Task SummarizeAsync() => _conversation is { } conversation ? RunAsync(conversation.SummarizeAsync, reload: true) : Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanDecide))]
    private Task AllowOnceAsync() => DecideAsync(ApprovalDecision.AllowOnce);

    [RelayCommand(CanExecute = nameof(CanAlwaysAllow))]
    private Task AlwaysAllowAsync() => DecideAsync(ApprovalDecision.AlwaysAllow);

    [RelayCommand(CanExecute = nameof(CanDecide))]
    private Task DenyAsync() => DecideAsync(ApprovalDecision.Deny);

    private bool CanDecide() => !IsBusy && PendingApproval is not null;

    private bool CanAlwaysAllow() => CanDecide() && PendingApproval!.CanAlwaysAllow;

    private Task DecideAsync(ApprovalDecision decision)
    {
        var conversation = _conversation!;
        PendingApproval = null;
        return RunAsync(token => conversation.ResolveApprovalAsync(decision, token));
    }

    private void Show(IConversation conversation)
    {
        _conversation = conversation;
        SessionId = conversation.SessionId;
        if (IsEditingLast)
        {
            IsEditingLast = false;
            ClearDraft();
        }

        Items.Clear();
        foreach (var item in conversation.GetTranscript())
        {
            Items.Add(ChatItemViewModel.FromTranscript(item));
        }

        Title = conversation.Title;
        PendingApproval = conversation.PendingApproval is { } request ? new ApprovalViewModel(request) : null;
        CanRetry = false;
        LastTurnInfo = "";
        ShowUsage(conversation.Usage);
        ShowTodos(conversation.GetTodos());
        NotifyItems();
    }

    private Task RunAsync(Func<CancellationToken, IAsyncEnumerable<AgentEvent>> start, bool reload = false) => _running = RunTurnAsync(start, reload);

    private async Task RunTurnAsync(Func<CancellationToken, IAsyncEnumerable<AgentEvent>> start, bool reload)
    {
        _answer = null;
        _reasoning = null;
        IsBusy = true;
        CanRetry = false;
        using var turn = _turn = new CancellationTokenSource();
        try
        {
            await EventPump.RunAsync(start, Apply, turn.Token);
        }
        finally
        {
            _turn = null;
            IsBusy = false;
            foreach (var running in Items.Where(i => i.IsRunning))
            {
                running.IsRunning = false;
            }
        }

        if (_conversation is { } conversation)
        {
            Title = conversation.Title;
            if (reload)
            {
                var notices = Items.Where(i => i.Kind == ChatItemKind.Notice).TakeLast(1).ToList();
                Show(conversation);
                notices.ForEach(Items.Add);
            }
        }

        RegenerateCommand.NotifyCanExecuteChanged();
        EditLastCommand.NotifyCanExecuteChanged();
        MarkLastItems();
        ConversationSaved?.Invoke(this, EventArgs.Empty);
    }

    private void Apply(AgentEvent item)
    {
        switch (item)
        {
            case TextDelta text:
                EndReasoning();
                if (_answer is null)
                {
                    Items.Add(_answer = new ChatItemViewModel(ChatItemKind.Assistant));
                }

                _answer.Text += text.Text;
                break;
            case ReasoningDelta reasoning:
                _answer = null;
                if (_reasoning is null)
                {
                    Items.Add(_reasoning = new ChatItemViewModel(ChatItemKind.Reasoning) { IsRunning = true });
                }

                _reasoning.Text += reasoning.Text;
                break;
            case ToolStarted tool:
                _answer = null;
                EndReasoning();
                Items.Add(new ChatItemViewModel(ChatItemKind.Tool, tool.Arguments, tool.DisplayName, tool.CallId) { IsRunning = true });
                break;
            case ToolCompleted tool:
                if (Items.LastOrDefault(i => i.CallId == tool.CallId) is { } card)
                {
                    card.Result = tool.Result;
                    card.IsError = tool.IsError;
                    card.IsRunning = false;
                }

                break;
            case TodoUpdated todos:
                ShowTodos(todos.Items);
                break;
            case ApprovalRequested approval:
                PendingApproval = new ApprovalViewModel(approval.Request);
                break;
            case UsageUpdated usage:
                ShowUsage(usage.Usage);
                break;
            case TurnMeasured measured:
                var statistics = measured.Statistics;
                LastTurnInfo = string.Create(CultureInfo.CurrentCulture,
                    $"{statistics.OutputTokens} token in {statistics.ModelTime.TotalSeconds:0} s ({statistics.TokensPerSecond:0.0} al secondo)");
                break;
            case Notice notice:
                AddNotice(notice.Kind, notice.Message);
                break;
            case TurnCompleted completed:
                CanRetry = completed.Outcome == TurnOutcome.NoAnswer;

                // Rifare o modificare un messaggio può togliere l'elenco che era stato scritto dopo.
                if (_conversation is { } current)
                {
                    ShowTodos(current.GetTodos());
                }

                break;
        }

        ShowWaiting();
    }

    private void EndReasoning()
    {
        if (_reasoning is { } reasoning)
        {
            reasoning.IsRunning = false;
            _reasoning = null;
        }
    }

    private void AddNotice(NoticeKind kind, string message)
    {
        _answer = null;
        EndReasoning();
        Items.Add(new ChatItemViewModel(ChatItemKind.Notice, message) { Severity = kind });
        NotifyItems();
    }

    private void ShowTodos(IReadOnlyList<MedAgent.Core.Tools.TodoItem> items)
    {
        if (!Todos.Select(t => (t.Text, t.Done)).SequenceEqual(items.Select(i => (i.Text, i.Done))))
        {
            Todos.Clear();
            foreach (var item in items)
            {
                Todos.Add(new TodoItemViewModel(item.Text, item.Done));
            }
        }

        HasTodos = Todos.Count > 0;
        var done = Todos.Count(t => t.Done);
        TodosSummary = Todos.Count == 0 ? "" : $"{done} di {Todos.Count} fatte";
    }

    private void ShowUsage(ContextUsage usage)
    {
        UsagePercent = usage.Percent;
        UsageLevel = usage.Level;
    }
}
