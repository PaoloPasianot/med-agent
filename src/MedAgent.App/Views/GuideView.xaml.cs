using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace MedAgent.App.Views;

/// <summary>La guida (FR-250): che cosa fa MedAgent e dove, con un pulsante per ogni pagina.</summary>
public sealed partial class GuideView : UserControl
{
    private MainViewModel _viewModel = null!;

    public GuideView() => InitializeComponent();

    public MainViewModel ViewModel
    {
        get => _viewModel;
        set
        {
            _viewModel = value;
            Bindings.Update();
        }
    }
}
