using System.Runtime.InteropServices;

namespace MedAgent.Desktop;

/// <summary>La scala dello schermo su cui sta una finestra: 1 al 100%, 1,5 al 150%.</summary>
public static class WindowScale
{
    private const double StandardDpi = 96;

    public static double Of(nint window) => GetDpiForWindow(window) is > 0 and var dpi ? dpi / StandardDpi : 1;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint window);
}
