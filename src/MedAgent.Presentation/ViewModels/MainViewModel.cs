using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedAgent.Core.Models;
using MedAgent.Core.Sessions;

namespace MedAgent.Presentation.ViewModels;

/// <summary>Le pagine della finestra (FR-100).</summary>
public enum AppPage
{
    Chat,
    Works,
    Records,
    Browser,
    History,
    Recipes,
    Settings,
    Guide,
}

/// <summary>La finestra: navigazione tra le pagine e stato del modello (FR-100, FR-105).</summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>Quante conversazioni stanno nella barra laterale; le altre si trovano nella pagina con tutte.</summary>
    public const int RecentCount = 8;

    private readonly IModelHost _model;
    private readonly ModelCatalog _models;
    private IReadOnlyList<SessionItemViewModel> _latest = [];

    public MainViewModel(
        IModelHost model,
        ChatViewModel chat,
        HistoryViewModel history,
        RecipesViewModel recipes,
        SettingsViewModel settings,
        RecordsViewModel records,
        WorksViewModel works,
        ModelCatalog models)
    {
        _models = models;
        RefreshModels();
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(recipes);
        ArgumentNullException.ThrowIfNull(works);
        _model = model;
        Chat = chat;
        History = history;
        Recipes = recipes;
        Settings = settings;
        Records = records;
        Works = works;
        works.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(WorksViewModel.IsRunning) or nameof(WorksViewModel.HasPendingApproval))
            {
                OnPropertyChanged(nameof(ShowWorkRunning));
                OnPropertyChanged(nameof(ShowWorkWaiting));
            }
        };
        chat.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(ChatViewModel.HasPendingApproval))
            {
                OnPropertyChanged(nameof(ShowChatWaiting));
            }
            else if (e.PropertyName is nameof(ChatViewModel.SessionId) or nameof(ChatViewModel.Title))
            {
                ShowRecentChats();
                OnPropertyChanged(nameof(CurrentChat));
            }
        };
        chat.ConversationSaved += (_, _) => RefreshRecentChatsCommand.Execute(null);
        history.Renamed += (_, session) =>
        {
            if (session.Id == chat.SessionId)
            {
                chat.Rename(session.Title);
            }

            RefreshRecentChatsCommand.Execute(null);
        };
        history.Closing = async sessionId =>
        {
            if (sessionId is null || sessionId == chat.SessionId)
            {
                await chat.CloseAsync();
            }

            chat.Forget(sessionId);
        };
        history.Deleted += (_, _) => RefreshRecentChatsCommand.Execute(null);

        // Com'è andato un lavoro si rilegge nella chat, passo per passo (FR-306).
        works.OpenRequested += async (_, sessionId) =>
        {
            await chat.LoadSessionAsync(sessionId);
            CurrentPage = AppPage.Chat;
        };

        history.OpenRequested += async (_, sessionId) =>
        {
            await chat.LoadSessionAsync(sessionId);
            CurrentPage = AppPage.Chat;
        };
        // Una ricetta nuova può nascere dalla conversazione aperta nella chat (FR-231).
        recipes.CurrentConversation = () => chat.Items.FirstOrDefault(i => i.Kind == ChatItemKind.User) is { } first
            ? (chat.Title, first.Text)
            : null;
        recipes.RunRequested += async (_, rendered) =>
        {
            CurrentPage = AppPage.Chat;
            await chat.StartRecipeAsync(rendered);
        };
    }

    public ChatViewModel Chat { get; }

    public HistoryViewModel History { get; }

    public RecipesViewModel Recipes { get; }

    public SettingsViewModel Settings { get; }

    /// <summary>Le schede dei documenti (FR-241).</summary>
    public RecordsViewModel Records { get; }

    /// <summary>I lavori (FR-301).</summary>
    public WorksViewModel Works { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowWorkRunning), nameof(ShowWorkWaiting), nameof(ShowChatWaiting))]
    [NotifyPropertyChangedFor(nameof(ShowModelStoppedBar), nameof(ShowModelStartingBar))]
    public partial AppPage CurrentPage { get; set; }

    /// <summary>
    /// Le conversazioni nella barra laterale (FR-252): quella aperta, anche se non è ancora salvata, e le
    /// ultime. Cambia solo se cambia che cosa si vede, così la barra non si ricostruisce a ogni messaggio.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<SessionItemViewModel> RecentChats { get; set; } = [];

    /// <summary>La conversazione aperta nella chat, com'è nella barra laterale; <c>null</c> in una chat nuova.</summary>
    public SessionItemViewModel? CurrentChat => RecentChats.FirstOrDefault(session => session.Id == Chat.SessionId);

    [RelayCommand]
    private async Task RefreshRecentChatsAsync()
    {
        _latest = await History.LatestAsync();
        ShowRecentChats();
    }

    private void ShowRecentChats()
    {
        var works = Works.SessionIds();
        var recent = _latest.Where(session => !works.Contains(session.Id)).Take(RecentCount).ToList();
        if (Chat.SessionId.Length > 0 && recent.All(session => session.Id != Chat.SessionId))
        {
            recent.Insert(0, _latest.FirstOrDefault(session => session.Id == Chat.SessionId)
                ?? new SessionItemViewModel(new SessionInfo(Chat.SessionId, Chat.Title, DateTimeOffset.Now, DateTimeOffset.Now, "", 0)));
        }

        if (!recent.Select(session => (session.Id, session.Title)).SequenceEqual(RecentChats.Select(session => (session.Id, session.Title))))
        {
            RecentChats = recent;
        }
    }

    /// <summary>Una chat vuota. Mentre l'agente risponde si resta sulla sua: fermarlo è una scelta del medico.</summary>
    [RelayCommand]
    private void NewChat()
    {
        if (Chat.NewConversationCommand.CanExecute(null))
        {
            Chat.NewConversationCommand.Execute(null);
        }

        CurrentPage = AppPage.Chat;
    }

    /// <summary>Apre una conversazione della barra laterale; se è già quella aperta, solo la sua pagina.</summary>
    [RelayCommand]
    private async Task OpenChatAsync(SessionItemViewModel? session)
    {
        if (session is null)
        {
            return;
        }

        if (session.Id != Chat.SessionId)
        {
            await Chat.LoadSessionAsync(session.Id);
        }

        CurrentPage = AppPage.Chat;
    }

    /// <summary>Fa della conversazione aperta una richiesta pronta (FR-231), dal menu della chat.</summary>
    [RelayCommand]
    private void SaveChatAsRecipe()
    {
        CurrentPage = AppPage.Recipes;
        Recipes.NewFromConversationCommand.Execute(null);
    }

    /// <summary>
    /// Una richiesta pronta scelta dalla casella del messaggio: se non ha niente da riempire parte subito,
    /// altrimenti si apre il suo modulo.
    /// </summary>
    [RelayCommand]
    private void OpenRecipe(RecipeItemViewModel? recipe)
    {
        CurrentPage = AppPage.Recipes;
        Recipes.CancelEditCommand.Execute(null);
        Recipes.SelectedRecipe = Recipes.Recipes.FirstOrDefault(r => r.Name == recipe?.Name);
        if (Recipes.HasSelection && Recipes.Parameters.Count == 0)
        {
            Recipes.RunCommand.Execute(null);
        }
    }

    /// <summary>Cambia il modello della chat dal menu della casella (FR-212).</summary>
    [RelayCommand]
    private void UseModel(string? model)
    {
        SelectedModel = model;
        if (SwitchModelCommand.CanExecute(null))
        {
            SwitchModelCommand.Execute(null);
        }
    }

    /// <summary>La barra "un lavoro sta usando il PC": su ogni pagina tranne quella dei lavori, che lo mostra da sé.</summary>
    public bool ShowWorkRunning => Works.IsUsingPc && CurrentPage != AppPage.Works;

    /// <summary>La barra "un lavoro chiede il permesso": si consente o si nega da lì, da qualunque pagina.</summary>
    public bool ShowWorkWaiting => Works.HasPendingApproval && CurrentPage != AppPage.Works;

    /// <summary>
    /// La barra "la chat chiede il permesso": la chat può usare il browser o un programma mentre il medico
    /// guarda un'altra pagina, e la sua richiesta non deve restare nascosta.
    /// </summary>
    public bool ShowChatWaiting => Chat.HasPendingApproval && CurrentPage != AppPage.Chat;

    [RelayCommand]
    private void ShowWorks() => CurrentPage = AppPage.Works;

    [RelayCommand]
    private void ShowChat() => CurrentPage = AppPage.Chat;

    /// <summary>La prima pagina: la guida al primo avvio, poi la chat (FR-250).</summary>
    public AppPage StartPage => Settings.GuideShown ? AppPage.Chat : AppPage.Guide;

    /// <summary>I pulsanti della guida: il nome della pagina da aprire.</summary>
    [RelayCommand]
    private void OpenPage(string page) => CurrentPage = Enum.Parse<AppPage>(page);

    /// <summary>Vero finché non si sa che il modello risponde: la barra dell'avviso resta nascosta al primo controllo.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowModelStopped), nameof(IsModelStopped), nameof(ShowModelStoppedBar))]
    [NotifyCanExecuteChangedFor(nameof(StopModelCommand), nameof(StartModelCommand))]
    public partial bool IsModelReady { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowModelStopped), nameof(ShowModelStoppedBar), nameof(ShowModelStartingBar))]
    [NotifyCanExecuteChangedFor(nameof(StartModelCommand), nameof(StopModelCommand))]
    public partial bool IsModelStarting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModelError))]
    public partial string ModelError { get; set; } = "";

    /// <summary>Il modello è spento: nella chat lo dice la casella del messaggio, con il pulsante Avvia (FR-105).</summary>
    public bool ShowModelStopped => !IsModelReady && !IsModelStarting;

    /// <summary>Lo stesso avviso in cima alle altre pagine che senza modello non vanno avanti (FR-255).</summary>
    public bool ShowModelStoppedBar => ShowModelStopped && NeedsModel(CurrentPage);

    public bool ShowModelStartingBar => IsModelStarting && NeedsModel(CurrentPage);

    private static bool NeedsModel(AppPage page) => page is AppPage.Works or AppPage.Records or AppPage.Recipes;

    public bool HasModelError => ModelError.Length > 0;

    public bool IsModelStopped => !IsModelReady;

    public bool CanStartModel => _model.CanStart;

    /// <summary>I modelli tra cui la chat può scegliere: «veloce», «clinico» (FR-212).</summary>
    public ObservableCollection<string> Models { get; } = [];

    /// <summary>Il modello scelto nell'elenco; diventa quello della chat con <see cref="SwitchModelCommand"/>.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SwitchModelCommand))]
    public partial string? SelectedModel { get; set; }

    /// <summary>Il modello che la chat usa adesso.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SwitchModelCommand))]
    [NotifyPropertyChangedFor(nameof(ModelLabel))]
    public partial string CurrentModel { get; set; } = "";

    /// <summary>Il modello in uso, com'è scritto nella casella del messaggio: «Veloce», «Clinico».</summary>
    public string ModelLabel => LabelFor(CurrentModel.Length > 0 ? CurrentModel : Settings?.ModelId ?? "");

    /// <summary>Il nome di un modello per il medico; di uno che non conosciamo, il suo.</summary>
    public static string LabelFor(string model) => model switch
    {
        ModelCatalog.Fast or ModelCatalog.FastModel => "Veloce",
        ModelCatalog.Clinical or ModelCatalog.ClinicalModel => "Clinico",
        "" => "Modello",
        "medgemma" => "MedGemma",
        _ => model,
    };

    /// <summary>C'è più di un modello tra cui scegliere.</summary>
    [ObservableProperty]
    public partial bool HasModelChoice { get; set; }

    /// <summary>Rilegge quali modelli ci sono; la finestra lo chiama quando si aprono le impostazioni.</summary>
    [RelayCommand]
    private void RefreshModels()
    {
        var choices = _models.List();
        var ids = choices.Select(choice => choice.Id).ToList();
        if (!ids.SequenceEqual(Models))
        {
            Models.Clear();
            foreach (var id in ids)
            {
                Models.Add(id);
            }
        }

        CurrentModel = choices.FirstOrDefault(choice => choice.IsCurrent)?.Id ?? "";
        HasModelChoice = Models.Count > 1;
        if (SelectedModel is null || !Models.Contains(SelectedModel))
        {
            SelectedModel = CurrentModel.Length > 0 ? CurrentModel : null;
        }
    }

    /// <summary>
    /// Da adesso la chat usa il modello scelto (FR-212). Non si ferma e non si riavvia niente: il
    /// router accende il modello alla prima domanda, che per questo può farsi aspettare.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSwitchModel))]
    private void SwitchModel()
    {
        if (SelectedModel is not { } chosen)
        {
            return;
        }

        try
        {
            _models.Select(chosen);
            Settings.ModelId = chosen;
            ModelError = "";
        }
        catch (InvalidOperationException e)
        {
            ModelError = e.Message;
        }

        RefreshModels();
    }

    private bool CanSwitchModel() =>
        SelectedModel is { Length: > 0 } chosen && !string.Equals(chosen, CurrentModel, StringComparison.OrdinalIgnoreCase);

    /// <summary>Controlla se il modello risponde; la finestra lo chiama all'apertura e poi ogni pochi secondi.</summary>
    [RelayCommand]
    private async Task RefreshModelStatusAsync()
    {
        if (!IsModelStarting)
        {
            IsModelReady = await Task.Run(() => _model.IsReadyAsync());
        }
    }

    [RelayCommand(CanExecute = nameof(CanStartNow))]
    private async Task StartModelAsync()
    {
        IsModelStarting = true;
        ModelError = "";
        try
        {
            await Task.Run(() => _model.StartAsync());
            IsModelReady = true;
        }
        catch (Exception e) when (e is InvalidOperationException or TimeoutException)
        {
            ModelError = e.Message;
        }
        finally
        {
            IsModelStarting = false;
        }
    }

    private bool CanStartNow() => !IsModelStarting && !IsModelReady && _model.CanStart;

    /// <summary>Ferma il modello, per liberare la memoria del PC (FR-210).</summary>
    [RelayCommand(CanExecute = nameof(CanStopNow))]
    private async Task StopModelAsync()
    {
        Chat.StopCommand.Execute(null);
        await Task.Run(() => _model.StopAsync());
        IsModelReady = await Task.Run(() => _model.IsReadyAsync());
    }

    private bool CanStopNow() => IsModelReady && !IsModelStarting;

    partial void OnCurrentPageChanged(AppPage value)
    {
        switch (value)
        {
            case AppPage.Works:
                Works.RefreshCommand.Execute(null);
                break;
            case AppPage.Records:
                Records.RefreshCommand.Execute(null);
                break;
            case AppPage.History:
                History.RefreshCommand.Execute(null);
                break;
            case AppPage.Recipes:
                Recipes.RefreshCommand.Execute(null);
                break;
            case AppPage.Guide:
                Settings.MarkGuideShown();
                break;
            case AppPage.Settings:
                Settings.RefreshRulesCommand.Execute(null);
                Settings.RefreshSkillsCommand.Execute(null);
                RefreshModels();
                break;
        }
    }
}
