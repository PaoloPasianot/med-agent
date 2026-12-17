using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedAgent.Core.Configuration;
using MedAgent.Core.Diagnostics;
using MedAgent.Core.Extensions;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;

namespace MedAgent.Presentation.ViewModels;

/// <summary>Uno strumento di base, con il suo interruttore.</summary>
public sealed partial class ToolToggleViewModel : ObservableObject
{
    private readonly SettingsWriter _writer;

    public ToolToggleViewModel(string name, bool isEnabled, SettingsWriter writer)
    {
        Name = name;
        DisplayName = Texts.ToolDisplayName(name);
        _writer = writer;
        IsEnabled = isEnabled;
    }

    public string Name { get; }

    public string DisplayName { get; }

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    partial void OnIsEnabledChanged(bool value) => _writer.SetToolEnabled(Name, value);
}

/// <summary>Un'estensione nel modulo delle impostazioni (FR-220).</summary>
public sealed partial class ExtensionItemViewModel : ObservableObject
{
    public ExtensionItemViewModel(ExtensionOptions options, ExtensionStatus? status = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        Name = options.Name;
        Command = options.Command;
        ArgumentsText = string.Join(Environment.NewLine, options.Arguments);
        EnvironmentText = string.Join(Environment.NewLine, options.Environment.Select(v => $"{v.Key}={v.Value}"));
        IsEnabled = options.Enabled;
        AlwaysAsk = options.AlwaysAsk;
        TimeoutSeconds = options.TimeoutSeconds;
        Status = !options.Enabled ? "Spenta"
            : status is null ? ""
            : status.Started ? $"Avviata: {status.ToolCount} strumenti"
            : "Non è partita";
    }

    [ObservableProperty]
    public partial string Name { get; set; }

    [ObservableProperty]
    public partial string Command { get; set; }

    /// <summary>Gli argomenti del comando, uno per riga.</summary>
    [ObservableProperty]
    public partial string ArgumentsText { get; set; }

    /// <summary>Le variabili d'ambiente, una per riga, come NOME=valore.</summary>
    [ObservableProperty]
    public partial string EnvironmentText { get; set; }

    [ObservableProperty]
    public partial bool IsEnabled { get; set; }

    /// <summary>Ogni azione chiede conferma, senza "Consenti sempre" (FR-221).</summary>
    [ObservableProperty]
    public partial bool AlwaysAsk { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; }

    public int TimeoutSeconds { get; }

    public ExtensionOptions ToOptions()
    {
        static IEnumerable<string> Lines(string text) =>
            text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var options = new ExtensionOptions
        {
            Name = Name.Trim(),
            Command = Command.Trim(),
            Enabled = IsEnabled,
            AlwaysAsk = AlwaysAsk,
            TimeoutSeconds = TimeoutSeconds,
            Arguments = [.. Lines(ArgumentsText)],
        };
        foreach (var line in Lines(EnvironmentText))
        {
            var equal = line.IndexOf('=', StringComparison.Ordinal);
            if (equal > 0)
            {
                options.Environment[line[..equal].Trim()] = line[(equal + 1)..].Trim();
            }
        }

        return options;
    }
}

/// <summary>Una scelta salvata: "sempre" o "mai" per uno strumento.</summary>
public sealed record PermissionRuleViewModel(string ToolName, string DisplayName, bool IsAlways)
{
    public bool IsNever => !IsAlways;
}

/// <summary>Le impostazioni (FR-104): modalità dei permessi, strumenti, regole salvate, modello.</summary>
public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly MedAgentOptions _options;
    private readonly SettingsWriter _writer;
    private readonly PermissionStore _permissions;
    private readonly ExtensionManager _extensionManager;

    public SettingsViewModel(
        MedAgentOptions options, SettingsWriter writer, PermissionStore permissions, AppPaths paths, ExtensionManager extensionManager)
    {
        _extensionManager = extensionManager;
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(paths);
        _options = options;
        _writer = writer;
        _permissions = permissions;
        AskAlways = options.Agent.PermissionMode == PermissionMode.AskAlways;
        DesktopControl = options.Tools.DesktopControl;
        ModelId = options.Model.ModelId;
        ModelEndpoint = options.Model.Endpoint.ToString();
        ContextTokens = options.Model.ContextTokens;
        HomeFolder = paths.Home;
        foreach (var name in BuiltInTools.Names)
        {
            Tools.Add(new ToolToggleViewModel(name, !options.Tools.Disabled.Contains(name, StringComparer.OrdinalIgnoreCase), writer));
        }

        RefreshRules();
    }

    public ObservableCollection<ToolToggleViewModel> Tools { get; } = [];

    public ObservableCollection<PermissionRuleViewModel> Rules { get; } = [];

    public ObservableCollection<ExtensionItemViewModel> Extensions { get; } = [];

    /// <summary>L'esito dell'ultimo salvataggio delle estensioni, o che cosa manca.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExtensionsMessage))]
    public partial string ExtensionsMessage { get; set; } = "";

    public bool HasExtensionsMessage => ExtensionsMessage.Length > 0;

    /// <summary>Vero: chiedi sempre. Falso: chiedi per le modifiche (FR-020).</summary>
    [ObservableProperty]
    public partial bool AskAlways { get; set; }

    /// <summary>L'agente può vedere e usare le finestre degli altri programmi (FR-221).</summary>
    [ObservableProperty]
    public partial bool DesktopControl { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoRules))]
    public partial bool HasRules { get; set; }

    public bool HasNoRules => !HasRules;

    public string ModelId { get; }

    public string ModelEndpoint { get; }

    public int ContextTokens { get; }

    public string HomeFolder { get; }

    /// <summary>Rilegge le regole salvate: nella chat ne può essere nata una nuova.</summary>
    [RelayCommand]
    private void RefreshRules()
    {
        Rules.Clear();
        foreach (var tool in _permissions.AlwaysAllowed)
        {
            Rules.Add(new PermissionRuleViewModel(tool, Texts.ToolDisplayName(tool), IsAlways: true));
        }

        foreach (var tool in _permissions.NeverAllowed)
        {
            Rules.Add(new PermissionRuleViewModel(tool, Texts.ToolDisplayName(tool), IsAlways: false));
        }

        HasRules = Rules.Count > 0;
        RefreshExtensions();
    }

    [RelayCommand]
    private void AddExtension() => Extensions.Add(new ExtensionItemViewModel(new ExtensionOptions { Name = "nuova" }));

    /// <summary>Aggiunge l'estensione che pilota il desktop (FR-221), se non c'è già.</summary>
    [RelayCommand]
    private void AddDesktopControl()
    {
        if (!Extensions.Any(e => string.Equals(e.Name.Trim(), ExtensionOptions.DesktopControlName, StringComparison.OrdinalIgnoreCase)))
        {
            Extensions.Add(new ExtensionItemViewModel(ExtensionOptions.DesktopControl()));
        }
    }

    [RelayCommand]
    private void RemoveExtension(ExtensionItemViewModel? extension)
    {
        if (extension is not null)
        {
            Extensions.Remove(extension);
        }
    }

    /// <summary>Salva le estensioni; ripartono alla prossima conversazione (FR-220).</summary>
    [RelayCommand]
    private void SaveExtensions()
    {
        var list = Extensions.Select(e => e.ToOptions()).ToList();
        if (list.Any(e => e.Name.Length == 0 || e.Command.Length == 0))
        {
            ExtensionsMessage = "Ogni estensione vuole un nome e un comando.";
            return;
        }

        var repeated = list.GroupBy(e => ExtensionManager.ToolName(e.Name, ""), StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (repeated is not null)
        {
            ExtensionsMessage = $"Due estensioni non possono avere lo stesso nome: \"{repeated.First().Name}\".";
            return;
        }

        _writer.SetExtensions(list);
        _extensionManager.RequestRestart();
        ExtensionsMessage = "Salvate. Valgono dalla prossima conversazione.";
    }

    private void RefreshExtensions()
    {
        Extensions.Clear();
        foreach (var extension in _options.Extensions)
        {
            Extensions.Add(new ExtensionItemViewModel(extension, _extensionManager.Status.FirstOrDefault(s => s.Name == extension.Name)));
        }
    }

    [RelayCommand]
    private void Forget(PermissionRuleViewModel? rule)
    {
        if (rule is not null)
        {
            _permissions.Forget(rule.ToolName);
            RefreshRules();
        }
    }

    partial void OnDesktopControlChanged(bool value)
    {
        if (_options.Tools.DesktopControl != value)
        {
            _writer.SetDesktopControl(value);
        }
    }

    partial void OnAskAlwaysChanged(bool value)
    {
        var mode = value ? PermissionMode.AskAlways : PermissionMode.AskForChanges;
        if (_options.Agent.PermissionMode != mode)
        {
            _writer.SetPermissionMode(mode);
        }
    }
}
