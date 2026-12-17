using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedAgent.Core.Models;

namespace MedAgent.Presentation.ViewModels;

/// <summary>Le pagine della finestra (FR-100).</summary>
public enum AppPage
{
    Chat,
    Records,
    History,
    Recipes,
    Settings,
}

/// <summary>La finestra: navigazione tra le pagine e stato del modello (FR-100, FR-105).</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly IModelHost _model;

    public MainViewModel(
        IModelHost model, ChatViewModel chat, HistoryViewModel history, RecipesViewModel recipes, SettingsViewModel settings, RecordsViewModel records)
    {
        ArgumentNullException.ThrowIfNull(chat);
        ArgumentNullException.ThrowIfNull(history);
        ArgumentNullException.ThrowIfNull(recipes);
        _model = model;
        Chat = chat;
        History = history;
        Recipes = recipes;
        Settings = settings;
        Records = records;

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

    [ObservableProperty]
    public partial AppPage CurrentPage { get; set; }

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
            case AppPage.Records:
                Records.RefreshCommand.Execute(null);
                break;
            case AppPage.History:
                History.RefreshCommand.Execute(null);
                break;
            case AppPage.Recipes:
                Recipes.RefreshCommand.Execute(null);
                break;
            case AppPage.Settings:
                Settings.RefreshRulesCommand.Execute(null);
                break;
        }
    }
}
