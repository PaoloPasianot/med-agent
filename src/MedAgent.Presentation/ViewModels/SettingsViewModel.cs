using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedAgent.Core.Configuration;
using MedAgent.Core.Diagnostics;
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

    public SettingsViewModel(MedAgentOptions options, SettingsWriter writer, PermissionStore permissions, AppPaths paths)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(paths);
        _options = options;
        _writer = writer;
        _permissions = permissions;
        AskAlways = options.Agent.PermissionMode == PermissionMode.AskAlways;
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

    /// <summary>Vero: chiedi sempre. Falso: chiedi per le modifiche (FR-020).</summary>
    [ObservableProperty]
    public partial bool AskAlways { get; set; }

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

    partial void OnAskAlwaysChanged(bool value)
    {
        var mode = value ? PermissionMode.AskAlways : PermissionMode.AskForChanges;
        if (_options.Agent.PermissionMode != mode)
        {
            _writer.SetPermissionMode(mode);
        }
    }
}
