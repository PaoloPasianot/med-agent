using System.ComponentModel;
using MedAgent.App.Services;
using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace MedAgent.App;

/// <summary>La finestra: barra del titolo, barra laterale con le ultime conversazioni, pagine (FR-100, FR-252).</summary>
public sealed partial class MainWindow : Window
{
    private const int PreferredWidth = 1200;
    private const int PreferredHeight = 820;

    private static readonly TimeSpan ModelCheckInterval = TimeSpan.FromSeconds(5);

    private readonly DispatcherTimer _modelTimer = new() { Interval = ModelCheckInterval };

    private readonly BrowserHost _browser;

    // Le voci della barra laterale per le conversazioni recenti, per identificatore.
    private readonly Dictionary<string, RecentChatItem> _recent = new(StringComparer.Ordinal);

    public MainWindow(MainViewModel viewModel, BrowserHost browser, string? configurationError)
    {
        ViewModel = viewModel;
        _browser = browser;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        ResizeToScreen();

        ChatPage.Main = viewModel;
        ChatPage.ViewModel = viewModel.Chat;
        WorksPage.ViewModel = viewModel.Works;
        BrowserPage.Host = browser;
        BrowserPage.Show(false);
        RecordsPage.ViewModel = viewModel.Records;
        HistoryPage.ViewModel = viewModel.History;
        RecipesPage.ViewModel = viewModel.Recipes;
        SettingsPage.Main = viewModel;
        SettingsPage.ViewModel = viewModel.Settings;
        GuidePage.ViewModel = viewModel;

        if (configurationError is not null)
        {
            ConfigurationErrorBar.Message = configurationError;
            ConfigurationErrorBar.Visibility = Visibility.Visible;
            ConfigurationErrorBar.IsOpen = true;
        }

        // Al primo avvio la guida, poi la chat (FR-250).
        viewModel.CurrentPage = viewModel.StartPage;
        ShowPage(viewModel.CurrentPage);
        ShowRecentChats();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        viewModel.Chat.PropertyChanged += OnChatPropertyChanged;
        viewModel.RefreshRecentChatsCommand.Execute(null);

        // Il medico può essere in un altro programma: la finestra lampeggia nella barra delle applicazioni.
        viewModel.Works.DoctorNeeded += OnDoctorNeeded;
        browser.DoctorNeeded += OnDoctorNeeded;

        // Lo stato del modello: subito, e poi ogni pochi secondi finché la finestra è aperta.
        _modelTimer.Tick += OnModelTimerTick;
        _modelTimer.Start();
        viewModel.RefreshModelStatusCommand.Execute(null);
        Closed += OnClosed;
    }

    public MainViewModel ViewModel { get; }

    /// <summary>La misura è in punti dello schermo: senza la scala, su uno schermo al 150% la finestra nascerebbe stretta.</summary>
    private void ResizeToScreen()
    {
        var scale = MedAgent.Desktop.WindowScale.Of(WinRT.Interop.WindowNative.GetWindowHandle(this));
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        AppWindow.Resize(new Windows.Graphics.SizeInt32(
            Math.Min((int)(PreferredWidth * scale), area.Width), Math.Min((int)(PreferredHeight * scale), area.Height)));
    }

    private void OnDoctorNeeded(object? sender, EventArgs e) =>
        MedAgent.Desktop.TaskbarAlert.Flash(WinRT.Interop.WindowNative.GetWindowHandle(this));

    private void OnModelTimerTick(object? sender, object e) => ViewModel.RefreshModelStatusCommand.Execute(null);

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _modelTimer.Stop();
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Chat.PropertyChanged -= OnChatPropertyChanged;
        ViewModel.Works.DoctorNeeded -= OnDoctorNeeded;
        _browser.DoctorNeeded -= OnDoctorNeeded;
        ViewModel.Chat.StopCommand.Execute(null);
        _browser.Close();
    }

    private void OnPaneToggleRequested(TitleBar sender, object args) => Navigation.IsPaneOpen = !Navigation.IsPaneOpen;

    /// <summary>A barra chiusa restano le icone delle pagine: le conversazioni, che un'icona non ce l'hanno, si nascondono.</summary>
    private void OnPaneOpening(NavigationView sender, object args) => ShowRecentItems(true);

    private void OnPaneClosing(NavigationView sender, NavigationViewPaneClosingEventArgs args) => ShowRecentItems(false);

    private void ShowRecentItems(bool visible)
    {
        foreach (var item in _recent.Values)
        {
            item.Item.Visibility = ToVisibility(visible);
        }
    }

    private void OnNewChatKey(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        StartNewChat();
    }

    private void StartNewChat()
    {
        if (ViewModel.Chat.IsIdle)
        {
            ViewModel.NewChatCommand.Execute(null);
            ChatPage.FocusInput();
        }
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        // Quando è la pagina a cambiare la voce scelta, qui non c'è più niente da fare.
        if (args.SelectedItem is null || ReferenceEquals(args.SelectedItem, ItemFor(ViewModel.CurrentPage)))
        {
            return;
        }

        if (args.IsSettingsSelected)
        {
            ViewModel.CurrentPage = AppPage.Settings;
        }
        else if (args.SelectedItem is NavigationViewItem { Tag: RecentChatItem recent })
        {
            ViewModel.OpenChatCommand.Execute(recent.Session);
        }
        else if (ReferenceEquals(args.SelectedItem, NewChatItem))
        {
            StartNewChat();
        }
        else if (args.SelectedItem is NavigationViewItem { Tag: string tag } && Enum.TryParse<AppPage>(tag, out var page))
        {
            ViewModel.CurrentPage = page;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(MainViewModel.CurrentPage):
                ShowPage(ViewModel.CurrentPage);
                break;
            case nameof(MainViewModel.RecentChats) or nameof(MainViewModel.CurrentChat):
                ShowRecentChats();
                break;
        }
    }

    private void OnChatPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ChatViewModel.IsBusy))
        {
            EnableChats();
        }
    }

    /// <summary>Mostra una pagina e allinea la voce scelta nel menu (anche quando la pagina cambia dal codice).</summary>
    private void ShowPage(AppPage page)
    {
        ChatPage.Visibility = ToVisibility(page == AppPage.Chat);
        WorksPage.Visibility = ToVisibility(page == AppPage.Works);
        BrowserPage.Show(page == AppPage.Browser);
        RecordsPage.Visibility = ToVisibility(page == AppPage.Records);
        HistoryPage.Visibility = ToVisibility(page == AppPage.History);
        RecipesPage.Visibility = ToVisibility(page == AppPage.Recipes);
        SettingsPage.Visibility = ToVisibility(page == AppPage.Settings);
        GuidePage.Visibility = ToVisibility(page == AppPage.Guide);
        SelectItem();
    }

    private void SelectItem()
    {
        var item = ItemFor(ViewModel.CurrentPage);
        if (!ReferenceEquals(Navigation.SelectedItem, item))
        {
            Navigation.SelectedItem = item;
        }
    }

    private object ItemFor(AppPage page) => page switch
    {
        AppPage.Works => WorksItem,
        AppPage.Browser => BrowserItem,
        AppPage.Records => RecordsItem,
        AppPage.History => HistoryItem,
        AppPage.Recipes => RecipesItem,
        AppPage.Settings => Navigation.SettingsItem,
        AppPage.Guide => GuideItem,
        _ => _recent.TryGetValue(ViewModel.Chat.SessionId, out var open) ? open.Item : NewChatItem,
    };

    /// <summary>
    /// Allinea la barra laterale alle ultime conversazioni (FR-252): le voci che restano non si ricreano, così
    /// quella su cui sta il mouse o la tastiera non sfarfalla.
    /// </summary>
    private void ShowRecentChats()
    {
        var sessions = ViewModel.RecentChats;
        foreach (var gone in _recent.Keys.Except(sessions.Select(session => session.Id)).ToList())
        {
            Navigation.MenuItems.Remove(_recent[gone].Item);
            _recent.Remove(gone);
        }

        var index = Navigation.MenuItems.IndexOf(RecentHeader) + 1;
        foreach (var session in sessions)
        {
            if (!_recent.TryGetValue(session.Id, out var item))
            {
                item = _recent[session.Id] = new RecentChatItem(session, ViewModel.History);
                item.Item.Visibility = ToVisibility(Navigation.IsPaneOpen);
            }

            item.Session = session;
            if (Navigation.MenuItems.IndexOf(item.Item) != index)
            {
                Navigation.MenuItems.Remove(item.Item);
                Navigation.MenuItems.Insert(index, item.Item);
            }

            index++;
        }

        RecentHeader.Visibility = ToVisibility(sessions.Count > 0);
        EnableChats();
        SelectItem();
    }

    /// <summary>Mentre l'agente risponde si può guardare ogni pagina, ma la conversazione resta quella: prima finisce, o si ferma.</summary>
    private void EnableChats()
    {
        var idle = ViewModel.Chat.IsIdle;
        NewChatItem.IsEnabled = idle || ViewModel.Chat.SessionId.Length == 0;
        foreach (var (id, item) in _recent)
        {
            item.Item.IsEnabled = idle || id == ViewModel.Chat.SessionId;
        }
    }

    private static Visibility ToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
}
