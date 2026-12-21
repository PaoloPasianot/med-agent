using System.ComponentModel;
using MedAgent.App.Services;
using MedAgent.Core.Models;
using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Core;

namespace MedAgent.App.Views;

/// <summary>
/// La chat (FR-101, FR-108, FR-254). Qui c'è solo ciò che riguarda la tastiera, i menu, lo scorrimento, il
/// trascinamento e la posizione della casella.
/// </summary>
public sealed partial class ChatView : UserControl
{
    // Da quanto lontano dal fondo si considera che il medico stia ancora seguendo la risposta.
    private const double FollowDistance = 48;

    private ChatViewModel _viewModel = null!;
    private MainViewModel _main = null!;
    private ScrollViewer? _scroller;
    private bool _isFollowing = true;

    public ChatView() => InitializeComponent();

    public ChatViewModel ViewModel
    {
        get => _viewModel;
        set
        {
            if (_viewModel is not null)
            {
                _viewModel.PropertyChanged -= OnChatPropertyChanged;
            }

            _viewModel = value;
            _viewModel.PropertyChanged += OnChatPropertyChanged;
            Bindings.Update();
            PlaceComposer();
            FillChatMenu();
        }
    }

    /// <summary>Il modello, le richieste pronte e la cronologia: la casella e il menu della chat ci arrivano da qui.</summary>
    public MainViewModel Main
    {
        get => _main;
        set
        {
            _main = value;
            Bindings.Update();
        }
    }

    public void FocusInput() => InputBox.Focus(FocusState.Programmatic);

    private void OnChatPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(ChatViewModel.IsEmpty):
                PlaceComposer();
                break;
            case nameof(ChatViewModel.SessionId):
            case nameof(ChatViewModel.IsBusy) when ViewModel.IsBusy:
                // Una conversazione appena aperta, o una domanda appena mandata, si guarda dal fondo.
                _isFollowing = true;
                break;
        }
    }

    /// <summary>Al centro finché la chat è vuota, in fondo quando c'è una conversazione.</summary>
    private void PlaceComposer()
    {
        var empty = ViewModel.IsEmpty;
        MessagesRow.Height = new GridLength(empty ? 2 : 1, GridUnitType.Star);
        SuggestionsRow.Height = empty ? new GridLength(3, GridUnitType.Star) : GridLength.Auto;
    }

    /// <summary>Invio manda il messaggio; Maiusc+Invio va a capo.</summary>
    private void OnInputKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter)
        {
            return;
        }

        var shift = InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift).HasFlag(CoreVirtualKeyStates.Down);
        if (!shift)
        {
            e.Handled = true;
            if (ViewModel.SendCommand.CanExecute(null))
            {
                ViewModel.SendCommand.Execute(null);
            }
        }
    }

    private void OnInputGotFocus(object sender, RoutedEventArgs e) => ComposerFocus.Visibility = Visibility.Visible;

    private void OnInputLostFocus(object sender, RoutedEventArgs e) => ComposerFocus.Visibility = Visibility.Collapsed;

    private void OnMessageListLoaded(object sender, RoutedEventArgs e)
    {
        if (_scroller is null && FindScroller(MessageList) is { } scroller)
        {
            _scroller = scroller;
            _scroller.ViewChanged += OnScrolled;
            ((FrameworkElement)_scroller.Content).SizeChanged += OnConversationGrew;
        }
    }

    private void OnScrolled(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (!e.IsIntermediate)
        {
            _isFollowing = _scroller!.ScrollableHeight - _scroller.VerticalOffset <= FollowDistance;
        }
    }

    /// <summary>La conversazione resta in fondo mentre la risposta arriva, se il medico non è tornato su a rileggere.</summary>
    private void OnConversationGrew(object sender, SizeChangedEventArgs e)
    {
        if (_isFollowing)
        {
            _scroller!.ChangeView(null, _scroller.ScrollableHeight, null, disableAnimation: true);
        }
    }

    private static ScrollViewer? FindScroller(DependencyObject parent)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if ((child as ScrollViewer ?? FindScroller(child)) is { } scroller)
            {
                return scroller;
            }
        }

        return null;
    }

    private void OnCopyClick(object sender, RoutedEventArgs e) =>
        ViewModel.CopyCommand.Execute((sender as FrameworkElement)?.DataContext as ChatItemViewModel);

    private void OnRedoClick(object sender, RoutedEventArgs e) => ViewModel.RedoCommand.Execute(null);

    private void OnEditLastClick(object sender, RoutedEventArgs e)
    {
        ViewModel.EditLastCommand.Execute(null);
        FocusInput();
        InputBox.SelectionStart = InputBox.Text.Length;
    }

    /// <summary>Le azioni sulla conversazione aperta: le stesse della barra laterale, più quelle che servono mentre la si legge.</summary>
    private void FillChatMenu()
    {
        ChatMenu.Items.Add(Texts.MenuItem("ChatSummarize", "\uE8E4", ViewModel.SummarizeCommand));
        ChatMenu.Items.Add(Texts.MenuItem("ChatSaveRecipe", "\uE8F1", () => Main.SaveChatAsRecipeCommand.Execute(null)));
        ChatMenu.Items.Add(new MenuFlyoutSeparator());
        ChatMenu.Items.Add(Texts.MenuItem("ChatRename", "\uE8AC", () => Main.History.RenameCommand.Execute(Main.CurrentChat)));
        ChatMenu.Items.Add(Texts.MenuItem("ChatExport", "\uEDE1", () => Main.History.ExportCommand.Execute(Main.CurrentChat)));
        ChatMenu.Items.Add(Texts.MenuItem("ChatDelete", "\uE74D", () => Main.History.DeleteCommand.Execute(Main.CurrentChat)));
    }

    /// <summary>Il menu si riempie quando si apre: le richieste pronte sono file, e possono essere cambiate.</summary>
    private void OnRecipesMenuOpening(object? sender, object e)
    {
        Main.Recipes.RefreshCommand.Execute(null);
        RecipesMenu.Items.Clear();
        foreach (var recipe in Main.Recipes.Recipes.Where(recipe => recipe.IsValid))
        {
            var item = new MenuFlyoutItem { Text = recipe.Title };
            ToolTipService.SetToolTip(item, recipe.Description);
            item.Click += (_, _) => Main.OpenRecipeCommand.Execute(recipe);
            RecipesMenu.Items.Add(item);
        }

        if (RecipesMenu.Items.Count > 0)
        {
            RecipesMenu.Items.Add(new MenuFlyoutSeparator());
        }

        // Senza icona, come le altre: una sola icona sposterebbe a destra tutti i nomi.
        var manage = new MenuFlyoutItem { Text = Texts.Get("RecipesManage") };
        manage.Click += (_, _) => Main.CurrentPage = AppPage.Recipes;
        RecipesMenu.Items.Add(manage);
    }

    /// <summary>I modelli tra cui scegliere (FR-212) e l'accensione (FR-210).</summary>
    private void OnModelMenuOpening(object? sender, object e)
    {
        Main.RefreshModelsCommand.Execute(null);
        ModelMenu.Items.Clear();
        foreach (var model in Main.Models)
        {
            // Non RadioMenuFlyoutItem: accanto a voci con l'icona riserva due colonne vuote prima del nome.
            var item = new MenuFlyoutItem
            {
                Text = model switch
                {
                    ModelCatalog.Fast => Texts.Get("ModelFast"),
                    ModelCatalog.Clinical => Texts.Get("ModelClinical"),
                    _ => model,
                },
            };
            if (model == Main.CurrentModel)
            {
                item.Icon = new FontIcon { Glyph = "\uE73E" };
                AutomationProperties.SetName(item, item.Text + Texts.Get("ModelInUse"));
            }

            item.Click += (_, _) => Main.UseModelCommand.Execute(model);
            ModelMenu.Items.Add(item);
        }

        if (ModelMenu.Items.Count > 0)
        {
            ModelMenu.Items.Add(new MenuFlyoutSeparator());
        }

        ModelMenu.Items.Add(Main.IsModelReady
            ? Texts.MenuItem("ModelStop", "\uE7E8", Main.StopModelCommand)
            : Texts.MenuItem("ModelStart", "\uE7E8", Main.StartModelCommand));
        ModelMenu.Items.Add(Texts.MenuItem("ModelSettings", "\uE713", () => Main.CurrentPage = AppPage.Settings));
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    /// <summary>Un file trascinato sulla chat si allega al messaggio (FR-108).</summary>
    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            return;
        }

        var deferral = e.GetDeferral();
        try
        {
            foreach (var item in await e.DataView.GetStorageItemsAsync())
            {
                if (!string.IsNullOrEmpty(item.Path))
                {
                    ViewModel.AddFilePath(item.Path);
                }
            }

            FocusInput();
        }
        finally
        {
            deferral.Complete();
        }
    }
}
