using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MedAgent.App.Views;

/// <summary>La cronologia (FR-102).</summary>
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
            Bindings.Update();
        }
    }

    private void OnSessionClick(object sender, ItemClickEventArgs e) =>
        ViewModel.OpenCommand.Execute(e.ClickedItem as SessionItemViewModel);

    private void OnExportClick(object sender, RoutedEventArgs e) =>
        ViewModel.ExportCommand.Execute((sender as FrameworkElement)?.DataContext as SessionItemViewModel);

    private void OnRenameClick(object sender, RoutedEventArgs e) =>
        ViewModel.RenameCommand.Execute((sender as FrameworkElement)?.DataContext as SessionItemViewModel);

    private void OnDeleteClick(object sender, RoutedEventArgs e) =>
        ViewModel.DeleteCommand.Execute((sender as FrameworkElement)?.DataContext as SessionItemViewModel);
}
