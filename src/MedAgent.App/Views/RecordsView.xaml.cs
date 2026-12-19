using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace MedAgent.App.Views;

/// <summary>Le schede dei documenti: coda, scheda da rileggere, scrittura guidata (FR-241, FR-242, FR-243).</summary>
public sealed partial class RecordsView : UserControl
{
    private RecordsViewModel _viewModel = null!;

    public RecordsView() => InitializeComponent();

    public RecordsViewModel ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
        }
    }
}
