using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MedAgent.App.Views;

/// <summary>Tutte le conversazioni (FR-102, FR-252).</summary>
public sealed partial class HistoryView : UserControl
{
    private HistoryViewModel _viewModel = null!;

    public HistoryView() => InitializeComponent();

    public HistoryViewModel ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            GroupedSessions.Source = value.Groups;
            Bindings.Update();
        }
    }

    private void OnSessionClick(object sender, ItemClickEventArgs e) =>
        ViewModel.OpenCommand.Execute(e.ClickedItem as SessionItemViewModel);

    private void OnExportClick(object sender, RoutedEventArgs e) => ViewModel.ExportCommand.Execute(SessionOf(sender));

    private void OnRenameClick(object sender, RoutedEventArgs e) => ViewModel.RenameCommand.Execute(SessionOf(sender));

    private void OnDeleteClick(object sender, RoutedEventArgs e) => ViewModel.DeleteCommand.Execute(SessionOf(sender));

    private static SessionItemViewModel? SessionOf(object sender) => (sender as FrameworkElement)?.Tag as SessionItemViewModel;
}
