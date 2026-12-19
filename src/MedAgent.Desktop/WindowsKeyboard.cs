using System.IO;
using System.Runtime.InteropServices;
using MedAgent.Core.Records;

namespace MedAgent.Desktop;

/// <summary>
/// La tastiera della scrittura guidata (FR-243): batte nel programma in primo piano con le funzioni
/// di Windows, senza installare niente. Traduzione di <c>TastieraWindows</c> in pacchetto/tastiera.py.
/// </summary>
public sealed class WindowsKeyboard : IKeyboard
{
    private static readonly TimeSpan BetweenCharacters = TimeSpan.FromMilliseconds(4);
    private static readonly TimeSpan AfterKey = TimeSpan.FromMilliseconds(30);
    private static readonly TimeSpan ReleaseWait = TimeSpan.FromSeconds(2);

    // Maiusc, Ctrl, Alt e i due tasti Windows.
    private static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5B, 0x5C];

    public void Type(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            NativeInput.TypeLiteral(text, BetweenCharacters);
        }
        catch (InputRejectedException e)
        {
            throw new KeyboardException(e.Message, e);
        }
    }

    public void Press(string key)
    {
        var (virtualKey, extended) = key switch
        {
            "TAB" => ((ushort)0x09, false),
            "INVIO" => ((ushort)0x0D, false),
            "GIU" => ((ushort)0x28, true),
            "SU" => ((ushort)0x26, true),
            "DESTRA" => ((ushort)0x27, true),
            "SINISTRA" => ((ushort)0x25, true),
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, "tasto sconosciuto"),
        };
        try
        {
            NativeInput.PressKey(virtualKey, extended);
        }
        catch (InputRejectedException e)
        {
            throw new KeyboardException(e.Message, e);
        }

        // Il programma sposta il cursore prima che arrivi il resto.
        Thread.Sleep(AfterKey);
    }

    public bool WaitForModifiersReleased()
    {
        var limit = Environment.TickCount64 + (long)ReleaseWait.TotalMilliseconds;
        while (Modifiers.Any(key => (GetAsyncKeyState(key) & 0x8000) != 0))
        {
            if (Environment.TickCount64 > limit)
            {
                return false;
            }

            Thread.Sleep(20);
        }

        return true;
    }

    public (string Program, string Title) Foreground()
    {
        var window = GetForegroundWindow();
        if (window == 0)
        {
            return ("", "");
        }

        var buffer = new char[512];
        var length = GetWindowTextW(window, buffer, buffer.Length);
        var title = new string(buffer, 0, Math.Max(length, 0));
        _ = GetWindowThreadProcessId(window, out var processId);

        // Solo il permesso di chiederne il nome (PROCESS_QUERY_LIMITED_INFORMATION).
        var process = OpenProcess(0x1000, false, processId);
        if (process == 0)
        {
            return ("", title);
        }

        try
        {
            var path = new char[1024];
            var size = (uint)path.Length;
            return QueryFullProcessImageNameW(process, 0, path, ref size)
                ? (Path.GetFileName(new string(path, 0, (int)size).Replace('\\', '/')).ToLowerInvariant(), title)
                : ("", title);
        }
        finally
        {
            CloseHandle(process);
        }
    }

    public void Beep() => MessageBeep(0x30);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextW(nint window, [Out] char[] text, int count);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MessageBeep(uint type);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint flags, [Out] char[] name, ref uint size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);
}

/// <summary>
/// I tasti globali della scrittura guidata: funzionano anche quando il cursore è nel gestionale.
/// Ogni azione gira nel thread dei tasti, non in quello della finestra. I tasti che Windows non
/// concede (già usati da un altro programma) finiscono in <see cref="NotRegistered"/>.
/// </summary>
public sealed class HotkeyListener : IDisposable
{
    private const uint HotkeyMessage = 0x0312;
    private const uint QuitMessage = 0x0012;
    private const uint NoRepeat = 0x4000;

    private readonly Thread _thread;
    private readonly List<string> _notRegistered = [];
    private uint _threadId;

    public HotkeyListener(IReadOnlyDictionary<string, Action> actions)
    {
        ArgumentNullException.ThrowIfNull(actions);
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() => Run(actions, ready)) { IsBackground = true, Name = "tasti globali" };
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(5));
    }

    /// <summary>Le combinazioni rimaste senza tasto, come sono scritte nelle impostazioni.</summary>
    public IReadOnlyList<string> NotRegistered => _notRegistered;

    public void Dispose()
    {
        if (_threadId != 0)
        {
            PostThreadMessageW(_threadId, QuitMessage, 0, 0);
            _thread.Join(TimeSpan.FromSeconds(5));
        }
    }

    private void Run(IReadOnlyDictionary<string, Action> actions, ManualResetEventSlim ready)
    {
        var registered = new Dictionary<int, Action>();
        var number = 0;
        foreach (var (combination, action) in actions)
        {
            number++;
            try
            {
                var (modifiers, key) = Hotkey.Parse(combination);
                if (RegisterHotKey(0, number, (uint)modifiers | NoRepeat, (uint)key))
                {
                    registered[number] = action;
                    continue;
                }
            }
            catch (RecordException)
            {
                // Una combinazione scritta male conta come non concessa.
            }

            _notRegistered.Add(combination);
        }

        // Il primo messaggio chiesto crea la coda dei messaggi di questo thread: da qui in poi può ricevere la chiusura.
        _ = PeekMessageW(out _, 0, 0, 0, 0);
        _threadId = GetCurrentThreadId();
        ready.Set();
        while (GetMessageW(out var message, 0, 0, 0) > 0)
        {
            if (message.Id == HotkeyMessage && registered.TryGetValue((int)message.WParam, out var action))
            {
                try
                {
                    action();
                }
#pragma warning disable CA1031 // Un errore in una scrittura non deve spegnere i tasti.
                catch (Exception)
#pragma warning restore CA1031
                {
                }
            }
        }

        foreach (var id in registered.Keys)
        {
            UnregisterHotKey(0, id);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);

    [DllImport("user32.dll")]
    private static extern int GetMessageW(out Message message, nint window, uint min, uint max);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PeekMessageW(out Message message, nint window, uint min, uint max, uint remove);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessageW(uint threadId, uint message, nuint wParam, nint lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [StructLayout(LayoutKind.Sequential)]
    private struct Message
    {
        public nint Window;
        public uint Id;
        public nuint WParam;
        public nint LParam;
        public uint Time;
        public int X;
        public int Y;
    }
}
