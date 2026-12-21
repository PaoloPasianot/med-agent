using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedAgent.Core.Models;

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
    private readonly IModelHost _model;
    private readonly ModelCatalog _models;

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
        };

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
    public partial AppPage CurrentPage { get; set; }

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
    [NotifyPropertyChangedFor(nameof(ShowModelStopped), nameof(IsModelStopped))]
    [NotifyCanExecuteChangedFor(nameof(StopModelCommand), nameof(StartModelCommand))]
    public partial bool IsModelReady { get; set; } = true;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowModelStopped))]
    [NotifyCanExecuteChangedFor(nameof(StartModelCommand), nameof(StopModelCommand))]
    public partial bool IsModelStarting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasModelError))]
    public partial string ModelError { get; set; } = "";

    /// <summary>La barra "Il modello è spento" con il pulsante Avvia (FR-105).</summary>
    public bool ShowModelStopped => !IsModelReady && !IsModelStarting;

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
    public partial string CurrentModel { get; set; } = "";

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
