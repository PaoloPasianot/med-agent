using MedAgent.Presentation.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;
using Microsoft.Windows.Storage.Pickers;

namespace MedAgent.App.Services;

/// <summary>Le finestre di dialogo di Windows per i ViewModel: conferma, testo, scelta di un file.</summary>
public sealed class DialogService : IDialogService
{
    private readonly ResourceLoader _resources = new();
    private Window? _window;

    /// <summary>La finestra a cui appartengono i dialoghi.</summary>
    public void Attach(Window window) => _window = window;

    public async Task<bool> ConfirmAsync(string title, string message, string confirmText)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = Root(),
            Title = title,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = confirmText,
            CloseButtonText = _resources.GetString("DialogCancel"),
            // Il pulsante predefinito è quello che non cancella niente.
            DefaultButton = ContentDialogButton.Close,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    public async Task<string?> PromptAsync(string title, string initialText)
    {
        var box = new TextBox { Text = initialText, SelectionStart = 0, SelectionLength = initialText.Length };
        var dialog = new ContentDialog
        {
            XamlRoot = Root(),
            Title = title,
            Content = box,
            PrimaryButtonText = _resources.GetString("DialogOk"),
            CloseButtonText = _resources.GetString("DialogCancel"),
            DefaultButton = ContentDialogButton.Primary,
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary ? box.Text : null;
    }

    public async Task<string?> PickFileAsync()
    {
        var window = _window ?? throw new InvalidOperationException("La finestra non è ancora stata collegata.");
        var picker = new FileOpenPicker(window.AppWindow.Id) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        var file = await picker.PickSingleFileAsync();
        return file?.Path;
    }

    public async Task<IReadOnlyList<string>> PickFilesAsync()
    {
        var picker = new FileOpenPicker(Window().AppWindow.Id) { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
        var files = await picker.PickMultipleFilesAsync();
        return [.. files.Select(file => file.Path)];
    }

    public async Task<string?> PickSaveFileAsync(string suggestedName)
    {
        var picker = new FileSavePicker(Window().AppWindow.Id)
        {
            SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(suggestedName),
            DefaultFileExtension = ".md",
        };
        picker.FileTypeChoices.Add("Markdown", [".md"]);
        var file = await picker.PickSaveFileAsync();
        return file?.Path;
    }

    private Window Window() => _window ?? throw new InvalidOperationException("La finestra non è ancora stata collegata.");

    private XamlRoot Root() =>
        _window?.Content?.XamlRoot ?? throw new InvalidOperationException("La finestra non è ancora stata collegata.");
}
