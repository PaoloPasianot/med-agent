using System.Runtime.InteropServices;

namespace MedAgent.Desktop;

/// <summary>Windows non ha accettato tasti o mouse simulati.</summary>
internal sealed class InputRejectedException(int error) : InvalidOperationException($"SendInput ha dato errore {error}")
{
    public int Error { get; } = error;
}

/// <summary>Tastiera e mouse attraverso SendInput, la funzione di Windows per l'ingresso simulato.</summary>
internal static class NativeInput
{
    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;
    private const uint ExtendedKey = 0x0001;
    private const uint KeyUp = 0x0002;
    private const uint Unicode = 0x0004;
    private const uint MouseLeftDown = 0x0002;
    private const uint MouseLeftUp = 0x0004;
    private const uint MouseRightDown = 0x0008;
    private const uint MouseRightUp = 0x0010;
    private const uint MouseWheel = 0x0800;
    private const int WheelStep = 120;

    private static readonly Dictionary<string, ushort> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["enter"] = 0x0D, ["invio"] = 0x0D, ["tab"] = 0x09, ["esc"] = 0x1B, ["escape"] = 0x1B, ["space"] = 0x20, ["spazio"] = 0x20,
        ["backspace"] = 0x08, ["delete"] = 0x2E, ["del"] = 0x2E, ["canc"] = 0x2E, ["insert"] = 0x2D, ["ins"] = 0x2D,
        ["up"] = 0x26, ["down"] = 0x28, ["left"] = 0x25, ["right"] = 0x27, ["su"] = 0x26, ["giu"] = 0x28,
        ["home"] = 0x24, ["end"] = 0x23, ["fine"] = 0x23, ["pgup"] = 0x21, ["pgdn"] = 0x22, ["pageup"] = 0x21, ["pagedown"] = 0x22,
        ["ctrl"] = 0x11, ["control"] = 0x11, ["alt"] = 0x12, ["shift"] = 0x10, ["maiusc"] = 0x10,
    };

    /// <summary>Il codice del tasto, o <c>null</c> se il nome non è tra quelli conosciuti.</summary>
    public static ushort? VirtualKey(string name)
    {
        if (Keys.TryGetValue(name, out var key))
        {
            return key;
        }

        if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0]))
        {
            return char.ToUpperInvariant(name[0]);
        }

        // f1 … f12
        return name.Length is 2 or 3 && name[0] is 'f' or 'F' && int.TryParse(name.AsSpan(1), out var n) && n is >= 1 and <= 12
            ? (ushort)(0x70 + n - 1)
            : null;
    }

    /// <summary>Una combinazione scritta sempre allo stesso modo, perché "invio" ed "enter" contino uguale: shift, ctrl, alt, tasto.</summary>
    public static string Normalize(string chord)
    {
        var keys = chord.Split('+', StringSplitOptions.RemoveEmptyEntries).Select(key => key switch
        {
            "invio" => "enter",
            "escape" => "esc",
            "spazio" => "space",
            "del" or "canc" => "delete",
            "ins" => "insert",
            "su" => "up",
            "giu" => "down",
            "fine" => "end",
            "pageup" => "pgup",
            "pagedown" => "pgdn",
            "control" => "ctrl",
            "maiusc" => "shift",
            _ => key,
        });
        return string.Join('+', keys.OrderBy(key => key switch { "shift" => 0, "ctrl" => 1, "alt" => 2, _ => 3 }));
    }

    /// <summary>Preme insieme i tasti di una combinazione (ctrl+s) e li rilascia in ordine inverso.</summary>
    public static void PressChord(IReadOnlyList<ushort> keys)
    {
        var inputs = new List<Input>();
        inputs.AddRange(keys.Select(key => Key(key, 0, 0)));
        inputs.AddRange(keys.Reverse().Select(key => Key(key, 0, KeyUp)));
        Send(inputs);
    }

    /// <summary>Batte un testo carattere per carattere, com'è scritto, senza dipendere dalla tastiera.</summary>
    public static void TypeText(string text)
    {
        foreach (var c in text.ReplaceLineEndings("\n"))
        {
            if (c == '\n')
            {
                PressChord([0x0D]);
            }
            else
            {
                Send([Key(0, c, Unicode), Key(0, c, Unicode | KeyUp)]);
            }
        }
    }

    /// <summary>
    /// Batte un valore in un campo, un carattere alla volta e con una piccola pausa: così com'è
    /// scritto, senza trasformare niente in tasti (un a capo non diventa Invio).
    /// </summary>
    public static void TypeLiteral(string text, TimeSpan pause)
    {
        foreach (var c in text)
        {
            Send([Key(0, c, Unicode), Key(0, c, Unicode | KeyUp)]);
            Thread.Sleep(pause);
        }
    }

    /// <summary>Preme e rilascia un tasto come farebbe la tastiera vera, con il suo codice di scansione.</summary>
    public static void PressKey(ushort virtualKey, bool extended)
    {
        var scan = (ushort)MapVirtualKeyW(virtualKey, 0);
        var flags = extended ? ExtendedKey : 0;
        Send([Key(virtualKey, scan, flags), Key(virtualKey, scan, flags | KeyUp)]);
    }

    /// <summary>
    /// Porta il mouse in un punto, in modo che chi guarda lo veda arrivare, e preme. Falso se nel frattempo
    /// qualcuno lo ha spostato: il clic finirebbe altrove.
    /// </summary>
    public static bool Click(int x, int y, bool right = false, int times = 1)
    {
        if (!MoveTo(x, y))
        {
            return false;
        }

        for (var i = 0; i < times; i++)
        {
            Send([Mouse(right ? MouseRightDown : MouseLeftDown), Mouse(right ? MouseRightUp : MouseLeftUp)]);
        }

        return true;
    }

    /// <summary>Gira la rotella sopra un punto; scatti negativi verso il basso.</summary>
    public static bool Scroll(int x, int y, int steps)
    {
        if (!MoveTo(x, y))
        {
            return false;
        }

        Send([Mouse(MouseWheel, unchecked((uint)(steps * WheelStep)))]);
        return true;
    }

    /// <summary>Riapre, senza portarla davanti, una finestra ridotta a icona: da chiusa non mostra i suoi controlli.</summary>
    public static void Restore(nint window)
    {
        if (window != 0 && IsIconic(window))
        {
            ShowWindow(window, 4);
            Thread.Sleep(300);
        }
    }

    /// <summary>Porta davanti una finestra; falso se Windows non lo permette.</summary>
    public static bool BringToFront(nint window)
    {
        if (window == 0)
        {
            return false;
        }

        if (IsIconic(window))
        {
            ShowWindow(window, 9);   // la riapre da ridotta a icona
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (IsInFront(window))
            {
                return true;
            }

            // Windows lascia cambiare la finestra davanti solo a chi ha appena ricevuto un comando: un tasto che non esiste basta.
            Send([Key(0xE8, 0, 0), Key(0xE8, 0, KeyUp)]);
            SetForegroundWindow(window);
            for (var wait = 0; wait < 10 && !IsInFront(window); wait++)
            {
                Thread.Sleep(30);
            }
        }

        return IsInFront(window);
    }

    /// <summary>La finestra, o un suo dialogo, è quella a cui vanno i tasti.</summary>
    public static bool IsInFront(nint window)
    {
        var front = GetForegroundWindow();
        return front != 0 && (front == window || GetAncestor(front, 3) == GetAncestor(window, 3));   // stessa finestra proprietaria
    }

    public static nint Foreground() => GetForegroundWindow();

    /// <summary>Il PC è bloccato, o Windows chiede un permesso: mouse e tastiera non arrivano a nessun programma (FR-333).</summary>
    public static bool IsLocked()
    {
        var desktop = OpenInputDesktop(0, false, 0x0100);
        if (desktop == 0)
        {
            return true;
        }

        CloseDesktop(desktop);
        return false;
    }

    private static bool MoveTo(int x, int y)
    {
        const int Steps = 12;
        GetCursorPos(out var from);
        for (var i = 1; i <= Steps; i++)
        {
            SetCursorPos(from.X + ((x - from.X) * i / Steps), from.Y + ((y - from.Y) * i / Steps));
            Thread.Sleep(12);
        }

        GetCursorPos(out var now);
        return Math.Abs(now.X - x) <= 2 && Math.Abs(now.Y - y) <= 2;
    }

    private static Input Key(ushort virtualKey, ushort scan, uint flags) =>
        new() { Type = InputKeyboard, Data = new InputUnion { Keyboard = new KeyboardInput { VirtualKey = virtualKey, Scan = scan, Flags = flags } } };

    private static Input Mouse(uint flags, uint data = 0) =>
        new() { Type = InputMouse, Data = new InputUnion { Mouse = new MouseInput { Flags = flags, Data = data } } };

    private static void Send(List<Input> inputs)
    {
        if (inputs.Count > 0 && SendInput((uint)inputs.Count, [.. inputs], Marshal.SizeOf<Input>()) != inputs.Count)
        {
            // Windows scarta l'ingresso simulato verso un programma con più privilegi (avviato come amministratore).
            throw new InputRejectedException(Marshal.GetLastPInvokeError());
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, [In] Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint code, uint mapType);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out ScreenPoint point);

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint window, uint which);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")]
    private static extern nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(nint desktop);

    [StructLayout(LayoutKind.Sequential)]
    private struct ScreenPoint
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        public MouseInput Mouse;

        [FieldOffset(0)]
        public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int X;
        public int Y;
        public uint Data;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort VirtualKey;
        public ushort Scan;
        public uint Flags;
        public uint Time;
        public nint ExtraInfo;
    }
}
