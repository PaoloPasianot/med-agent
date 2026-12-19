using MedAgent.Presentation.Services;
using Windows.ApplicationModel.DataTransfer;

namespace MedAgent.App.Services;

/// <summary>Gli appunti di Windows (FR-203).</summary>
public sealed class ClipboardService : IClipboardService
{
    public void SetText(string text)
    {
        var package = new DataPackage();
        package.SetText(text ?? "");
        Clipboard.SetContent(package);
    }
}
