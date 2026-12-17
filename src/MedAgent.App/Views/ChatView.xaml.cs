using System.Collections.Specialized;
using MedAgent.Presentation.ViewModels;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.Core;

namespace MedAgent.App.Views;

/// <summary>La chat (FR-101, FR-108). Qui c'è solo ciò che riguarda la tastiera, lo scorrimento e il trascinamento.</summary>
public sealed partial class ChatView : UserControl
{
    private ChatViewModel _viewModel = null!;

    public ChatView() => InitializeComponent();

    public ChatViewModel ViewModel
    {
        get => _viewModel;
        set
        {
            if (_viewModel is not null)
            {
                _viewModel.Items.CollectionChanged -= OnItemsChanged;
            }

            _viewModel = value;
            _viewModel.Items.CollectionChanged += OnItemsChanged;
            Bindings.Update();
        }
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

    /// <summary>La conversazione resta sull'ultima voce mentre la risposta arriva.</summary>
    private void OnItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add && ViewModel.Items.Count > 0)
        {
            MessageList.ScrollIntoView(ViewModel.Items[^1]);
        }
    }

    private void OnCopyClick(object sender, RoutedEventArgs e) =>
        ViewModel.CopyCommand.Execute((sender as FrameworkElement)?.DataContext as ChatItemViewModel);

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
    }

    /// <summary>Un file trascinato sulla chat: il suo percorso entra nel messaggio (FR-108).</summary>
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

            InputBox.Focus(FocusState.Programmatic);
        }
        finally
        {
            deferral.Complete();
        }
    }
}
