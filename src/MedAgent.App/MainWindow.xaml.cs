using System.ComponentModel;
using MedAgent.App.Services;
using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MedAgent.App;

/// <summary>La finestra: barra del titolo, stato del modello, navigazione tra le pagine (FR-100, FR-105).</summary>
public sealed partial class MainWindow : Window
{
    private static readonly TimeSpan ModelCheckInterval = TimeSpan.FromSeconds(5);

    private readonly DispatcherTimer _modelTimer = new() { Interval = ModelCheckInterval };

    private readonly BrowserHost _browser;

    public MainWindow(MainViewModel viewModel, BrowserHost browser, string? configurationError)
    {
        ViewModel = viewModel;
        _browser = browser;
        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.Resize(new Windows.Graphics.SizeInt32(1100, 760));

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
            ConfigurationErrorBar.IsOpen = true;
        }

        // Al primo avvio la guida, poi la chat (FR-250).
        viewModel.CurrentPage = viewModel.StartPage;
        ShowPage(viewModel.CurrentPage);
        viewModel.PropertyChanged += OnViewModelPropertyChanged;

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

    private void OnDoctorNeeded(object? sender, EventArgs e) =>
        MedAgent.Desktop.TaskbarAlert.Flash(WinRT.Interop.WindowNative.GetWindowHandle(this));

    private void OnModelTimerTick(object? sender, object e) => ViewModel.RefreshModelStatusCommand.Execute(null);

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _modelTimer.Stop();
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
        ViewModel.Works.DoctorNeeded -= OnDoctorNeeded;
        _browser.DoctorNeeded -= OnDoctorNeeded;
        ViewModel.Chat.StopCommand.Execute(null);
        _browser.Close();
    }

    private void OnNavigationSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.IsSettingsSelected)
        {
            ViewModel.CurrentPage = AppPage.Settings;
        }
        else if (args.SelectedItem is NavigationViewItem { Tag: string tag } && Enum.TryParse<AppPage>(tag, out var page))
        {
            ViewModel.CurrentPage = page;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentPage))
        {
            ShowPage(ViewModel.CurrentPage);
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
        object item = page switch
        {
            AppPage.Works => WorksItem,
            AppPage.Browser => BrowserItem,
            AppPage.Records => RecordsItem,
            AppPage.History => HistoryItem,
            AppPage.Recipes => RecipesItem,
            AppPage.Settings => Navigation.SettingsItem,
            AppPage.Guide => GuideItem,
            _ => ChatItem,
        };
        if (!ReferenceEquals(Navigation.SelectedItem, item))
        {
            Navigation.SelectedItem = item;
        }
    }

    private static Visibility ToVisibility(bool value) => value ? Visibility.Visible : Visibility.Collapsed;
}
