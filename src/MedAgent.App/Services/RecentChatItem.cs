using System.Windows.Input;
using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;

namespace MedAgent.App.Services;

/// <summary>
/// Una conversazione nella barra laterale (FR-252): il titolo su una riga e, quando ci si passa sopra o la si
/// raggiunge con la tastiera, il pulsante con le azioni. Le stesse azioni si aprono con il tasto destro.
/// <para>
/// La voce si usa, non si eredita: di una classe derivata scritta solo in C# XAML non conosce il tipo, e quando
/// viene scelta non riesce ad applicarle lo stile (l'applicazione si chiudeva alla prima risposta).
/// </para>
/// </summary>
public sealed class RecentChatItem
{
    private readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _more;
    private readonly string _moreName;
    private bool _isPointerOver;

    public RecentChatItem(SessionItemViewModel session, HistoryViewModel history)
    {
        Session = session;
        _moreName = Texts.Get("ChatActions");
        var menu = new MenuFlyout();
        menu.Items.Add(Texts.MenuItem("ChatRename", "\uE8AC", () => history.RenameCommand.Execute(Session)));
        menu.Items.Add(Texts.MenuItem("ChatExport", "\uEDE1", () => history.ExportCommand.Execute(Session)));
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(Texts.MenuItem("ChatDelete", "\uE74D", () => history.DeleteCommand.Execute(Session)));
        menu.Closed += (_, _) => ShowMore();
        _more = new Button
        {
            Style = (Style)Application.Current.Resources["IconButtonStyle"],
            Width = 28,
            Height = 28,
            MinHeight = 28,
            Opacity = 0,
            Content = new FontIcon { Glyph = "\uE712", FontSize = 14 },
            Flyout = menu,
        };
        _more.GotFocus += (_, _) => ShowMore();
        _more.LostFocus += (_, _) => ShowMore();
        ToolTipService.SetToolTip(_more, _moreName);
        Grid.SetColumn(_more, 1);

        var row = new Grid { Height = 32, ColumnSpacing = 4 };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(_title);
        row.Children.Add(_more);
        Item = new NavigationViewItem
        {
            Content = row,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            ContextFlyout = menu,
            Tag = this,
        };
        Item.PointerEntered += (_, _) => PointerIsOver(true);
        Item.PointerExited += (_, _) => PointerIsOver(false);
        Item.PointerCanceled += (_, _) => PointerIsOver(false);
        ShowTitle();
    }

    /// <summary>La voce da mettere nella barra laterale; il suo Tag riporta qui.</summary>
    public NavigationViewItem Item { get; }

    public SessionItemViewModel Session
    {
        get;
        set
        {
            field = value;
            if (Item is not null)
            {
                ShowTitle();
            }
        }
    }

    private void ShowTitle()
    {
        _title.Text = Session.Title;
        ToolTipService.SetToolTip(Item, Session.Title);
        AutomationProperties.SetName(Item, Session.Title);
        AutomationProperties.SetName(_more, $"{_moreName}: {Session.Title}");
    }

    private void PointerIsOver(bool value)
    {
        _isPointerOver = value;
        ShowMore();
    }

    private void ShowMore() => _more.Opacity = _isPointerOver || _more.FocusState != FocusState.Unfocused || _more.Flyout.IsOpen ? 1 : 0;
}

/// <summary>I testi dell'interfaccia per i controlli creati dal codice.</summary>
internal static class Texts
{
    private static readonly ResourceLoader Loader = new();

    public static string Get(string name) => Loader.GetString(name);

    public static MenuFlyoutItem MenuItem(string textName, string glyph, Action action)
    {
        var item = new MenuFlyoutItem { Text = Get(textName), Icon = new FontIcon { Glyph = glyph } };
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>Una voce che si spegne da sola quando il comando non si può dare.</summary>
    public static MenuFlyoutItem MenuItem(string textName, string glyph, ICommand command) =>
        new() { Text = Get(textName), Icon = new FontIcon { Glyph = glyph }, Command = command };
}
