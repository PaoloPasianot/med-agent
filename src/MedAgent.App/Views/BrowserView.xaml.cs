using MedAgent.App.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace MedAgent.App.Views;

/// <summary>Il browser di MedAgent (FR-320): la stessa pagina per il medico e per l'agente.</summary>
public sealed partial class BrowserView : UserControl
{
    private BrowserHost _host = null!;

    public BrowserView() => InitializeComponent();

    public BrowserHost Host
    {
        get => _host;
        set
        {
            _host = value;
            _host.Attach(Stage);
            Bindings.Update();
        }
    }

    /// <summary>
    /// Nascosta, la pagina resta al suo posto e trasparente: se sparisse davvero perderebbe le sue misure, e
    /// l'agente non la potrebbe usare mentre il medico guarda un'altra pagina di MedAgent.
    /// </summary>
    public void Show(bool visible)
    {
        Opacity = visible ? 1 : 0;
        IsHitTestVisible = visible;
        IsEnabled = visible;
        Toolbar.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        // Trasparente non basta per chi usa un lettore di schermo: la spiegazione si leggerebbe da ogni pagina.
        StartPanel.Visibility = Toolbar.Visibility;
        if (visible)
        {
            Host.RefreshSearchNote();
            if (Host.HasNoPage)
            {
                // Dopo che la pagina si è disposta: una casella ancora nascosta non prende il cursore.
                DispatcherQueue.TryEnqueue(() => SearchBox.Focus(FocusState.Programmatic));
            }
        }
    }

    private void OnAddressKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == Windows.System.VirtualKey.Enter && Host.GoCommand.CanExecute(null))
        {
            e.Handled = true;
            Host.GoCommand.Execute(null);
        }
    }
}
