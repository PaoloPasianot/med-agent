using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MedAgent.App.Views;

/// <summary>I lavori: elenco, modulo, esecuzioni, richiesta di conferma (FR-301 … FR-314).</summary>
public sealed partial class WorksView : UserControl
{
    private WorksViewModel _viewModel = null!;

    public WorksView() => InitializeComponent();

    public WorksViewModel ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
        }
    }

    private void OnOpenRunClick(object sender, RoutedEventArgs e) =>
        ViewModel.OpenRunCommand.Execute((sender as FrameworkElement)?.DataContext as WorkRunViewModel);
}
