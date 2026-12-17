using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace MedAgent.App.Views;

/// <summary>Le ricette (FR-103).</summary>
public sealed partial class RecipesView : UserControl
{
    private RecipesViewModel _viewModel = null!;

    public RecipesView() => InitializeComponent();

    public RecipesViewModel ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
        }
    }
}
