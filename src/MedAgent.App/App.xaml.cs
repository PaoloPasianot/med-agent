using MedAgent.App.Services;
using MedAgent.Core;
using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Presentation.Services;
using MedAgent.Presentation.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.UI.Xaml;

namespace MedAgent.App;

/// <summary>L'applicazione: legge la configurazione, costruisce i servizi e apre la finestra.</summary>
public partial class App : Application
{
    private ServiceProvider? _services;
    private Window? _window;

    public App()
    {
        // L'interfaccia è in italiano anche su un Windows in un'altra lingua: senza questo i testi
        // che scrive WinUI (Impostazioni, i pulsanti della finestra) seguirebbero la lingua di Windows.
        Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = "it-IT";
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var paths = AppPaths.FromEnvironment();
        MedAgentOptions options;
        string? configurationError = null;
        try
        {
            options = MedAgentConfiguration.Load(paths);
        }
        catch (OptionsValidationException e)
        {
            // Una configurazione sbagliata non impedisce di aprire la finestra: lo dice, con i valori predefiniti.
            configurationError = string.Join(Environment.NewLine, e.Failures);
            options = new MedAgentOptions();
        }

        var dialogs = new DialogService();
        var services = new ServiceCollection();
        services.AddMedAgent(paths, options);
        services.AddSingleton<IDialogService>(dialogs);
        // Il controllo del desktop: gli strumenti con cui l'agente vede e usa gli altri programmi.
        services.AddSingleton<MedAgent.Core.Tools.IToolSource>(new MedAgent.Desktop.DesktopToolSource(options.Tools));
        services.AddSingleton<IClipboardService, ClipboardService>();
        services.AddSingleton<ILauncherService, LauncherService>();
        // La scrittura guidata: la tastiera di Windows con cui le schede si scrivono nel gestionale.
        services.AddSingleton<MedAgent.Core.Records.IKeyboard, MedAgent.Desktop.WindowsKeyboard>();
        services.AddSingleton<RecordsViewModel>();
        // I tasti globali: li chiude il contenitore dei servizi, con tutto il resto.
        services.AddSingleton(provider =>
        {
            var typing = provider.GetRequiredService<MedAgent.Core.Records.RecordService>().Typing!;
            return new MedAgent.Desktop.HotkeyListener(new Dictionary<string, Action>
            {
                [options.Typing.WriteKey] = typing.Press,
                [options.Typing.SkipKey] = typing.Skip,
                [options.Typing.BackKey] = typing.Back,
            });
        });
        services.AddSingleton(provider => new ChatViewModel(
            provider.GetRequiredService<IConversationFactory>(), workingDirectory: null, dialogs, provider.GetRequiredService<IClipboardService>()));
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<RecipesViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
        _services = services.BuildServiceProvider();

        var window = new MainWindow(_services.GetRequiredService<MainViewModel>(), configurationError);
        dialogs.Attach(window);
        StartRecords(_services);
        window.Closed += OnWindowClosed;
        _window = window;
        window.Activate();
    }

    /// <summary>
    /// Le schede lavorano da sole: la cartella di arrivo è sorvegliata, i documenti si trascrivono a
    /// modello acceso, e i tasti globali della scrittura guidata funzionano anche con il cursore nel gestionale.
    /// </summary>
    private static void StartRecords(ServiceProvider services)
    {
        var records = services.GetRequiredService<MedAgent.Core.Records.RecordService>();
        var model = services.GetRequiredService<MedAgent.Core.Models.IModelHost>();
        records.Start(model.IsReadyAsync);
        if (records.Typing is null)
        {
            return;
        }

        var hotkeys = services.GetRequiredService<MedAgent.Desktop.HotkeyListener>();
        if (hotkeys.NotRegistered.Count > 0)
        {
            var keys = string.Join(", ", hotkeys.NotRegistered.Select(MedAgent.Core.Records.Hotkey.Display));
            services.GetRequiredService<RecordsViewModel>().HotkeyWarning =
                $"Windows non concede {keys}: è già usato da un altro programma. Si può cambiare nel file impostazioni.json, alla voce Typing.";
        }
    }

    private void OnWindowClosed(object sender, WindowEventArgs args)
    {
        // Chiude le estensioni avviate e i file aperti.
        _services?.Dispose();
        _services = null;
    }
}
