using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml;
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

    /// <summary>
    /// Una casella che si può scrivere non mostra il testo ricevuto prima di comparire: scegliere la voce
    /// dell'elenco, quando c'è, lo fa vedere.
    /// </summary>
    private void OnTemplateBoxSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is ComboBox { SelectedItem: null } box && ViewModel.SuggestedTemplates.Contains(ViewModel.TypingTemplate))
        {
            box.SelectedItem = ViewModel.TypingTemplate;
        }
    }
}
