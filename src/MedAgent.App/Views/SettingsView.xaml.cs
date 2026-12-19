using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MedAgent.App.Views;

/// <summary>Le impostazioni (FR-104).</summary>
public sealed partial class SettingsView : UserControl
{
    private SettingsViewModel _viewModel = null!;

    public SettingsView() => InitializeComponent();

    public SettingsViewModel ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
        }
    }

    /// <summary>Lo stato del modello e i comandi per avviarlo e fermarlo (FR-210).</summary>
    public MainViewModel Main { get; set; } = null!;

    private void OnRemoveExtensionClick(object sender, RoutedEventArgs e) =>
        ViewModel.RemoveExtensionCommand.Execute((sender as FrameworkElement)?.DataContext as ExtensionItemViewModel);

    private void OnForgetClick(object sender, RoutedEventArgs e) =>
        ViewModel.ForgetCommand.Execute((sender as FrameworkElement)?.DataContext as PermissionRuleViewModel);
}
