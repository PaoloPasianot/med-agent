using System.Runtime.InteropServices;

namespace MedAgent.Desktop;

/// <summary>Chiama il medico quando è in un altro programma: la finestra lampeggia nella barra delle applicazioni.</summary>
public static class TaskbarAlert
{
    // Pulsante nella barra delle applicazioni, finché la finestra non torna davanti.
    private const uint TrayUntilForeground = 0x2 | 0xC;

    public static void Flash(nint window)
    {
        var info = new FlashInfo { Size = (uint)Marshal.SizeOf<FlashInfo>(), Window = window, Flags = TrayUntilForeground, Count = 5 };
        FlashWindowEx(ref info);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FlashInfo
    {
        public uint Size;
        public nint Window;
        public uint Flags;
        public uint Count;
        public uint Timeout;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool FlashWindowEx(ref FlashInfo info);
}
