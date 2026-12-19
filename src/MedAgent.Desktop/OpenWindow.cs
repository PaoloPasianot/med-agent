using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace MedAgent.Desktop;

/// <summary>Una finestra aperta, con il programma a cui appartiene davvero.</summary>
/// <param name="Element">La finestra nell'albero di accessibilità.</param>
/// <param name="Handle">Il suo identificatore per Windows.</param>
/// <param name="Title">Il titolo.</param>
/// <param name="Process">Il nome del processo: è quello che conta per l'autorizzazione di un lavoro.</param>
/// <param name="Alias">Il nome che il medico legge nel menu Start, se si sa.</param>
internal sealed record OpenWindow(AutomationElement Element, nint Handle, string Title, string Process, string? Alias)
{
    private const int Cloaked = 14;

    public static List<OpenWindow> All()
    {
        var windows = new List<OpenWindow>();
        foreach (AutomationElement element in AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition))
        {
            if (From(element) is { Title.Length: > 0 } window && !window.IsHidden && !window.IsOwn)
            {
                windows.Add(window);
            }
        }

        return windows;
    }

    /// <summary>La finestra con quel titolo: uguale, altrimenti che lo contiene, altrimenti del programma con quel nome.</summary>
    public static OpenWindow? Find(string? title)
    {
        var wanted = (title ?? "").Trim();
        if (wanted.Length == 0)
        {
            return null;
        }

        var windows = All();
        return windows.Find(w => string.Equals(w.Title, wanted, StringComparison.OrdinalIgnoreCase))
            ?? windows.Find(w => w.Title.Contains(wanted, StringComparison.OrdinalIgnoreCase))
            ?? windows.Find(w => string.Equals(w.Process, wanted, StringComparison.OrdinalIgnoreCase)
                || string.Equals(w.Alias, wanted, StringComparison.OrdinalIgnoreCase));
    }

    public static OpenWindow? FromHandle(nint handle) =>
        handle == 0 ? null : Uia.Read(() => AutomationElement.FromHandle(handle)) is { } element ? From(element) : null;

    /// <summary>I menu e gli elenchi aperti dal programma: per Windows sono finestre a parte, senza titolo.</summary>
    public IEnumerable<AutomationElement> Popups()
    {
        var process = Uia.Read(() => Element.Current.ProcessId);
        foreach (AutomationElement element in AutomationElement.RootElement.FindAll(
                     TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, process)))
        {
            if (Uia.Read(() => element.Current) is { } current && (nint)current.NativeWindowHandle != Handle && !current.IsOffscreen
                && (current.ControlType == ControlType.Menu || current.ClassName is "#32768"
                    || (current.ClassName ?? "").Contains("Popup", StringComparison.OrdinalIgnoreCase)))
            {
                yield return element;
            }
        }
    }

    public bool IsOpen => Handle != 0 && IsWindow(Handle) && IsWindowVisible(Handle);

    private bool IsOwn => string.Equals(Process, "MedAgent", StringComparison.OrdinalIgnoreCase);

    // Il desktop, e le app sospese che Windows tiene aperte ma invisibili.
    private bool IsHidden => Title == "Program Manager"
        || (Handle != 0 && DwmGetWindowAttribute(Handle, Cloaked, out var cloaked, sizeof(int)) == 0 && cloaked != 0);

    private static OpenWindow? From(AutomationElement element)
    {
        if (Uia.Read(() => element.Current.Name) is not { } title)
        {
            return null;
        }

        var handle = (nint)Uia.Read(() => element.Current.NativeWindowHandle);
        var processId = Uia.Read(() => element.Current.ProcessId);
        var process = ProcessName(processId);
        if (string.Equals(process, "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase))
        {
            // Le app dello Store stanno in una cornice di Windows: il programma vero è quello che c'è dentro.
            var inside = Uia.Read(() => element.FindFirst(
                TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "Windows.UI.Core.CoreWindow")));
            if (inside is not null && Uia.Read(() => inside.Current.ProcessId) is var id and not 0)
            {
                processId = id;
                process = ProcessName(id);
            }
        }

        return new OpenWindow(element, handle, title.Trim(), process, InstalledApp.NameOf(processId));
    }

    private static string ProcessName(int processId)
    {
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return "?";
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint window, int attribute, out int value, int size);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(nint window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(nint window);
}

/// <summary>Letture dall'albero di accessibilità: un controllo può sparire mentre lo si legge, allora non c'è.</summary>
internal static class Uia
{
    public static T? Read<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or COMException or ArgumentException or TimeoutException)
        {
            return default;
        }
    }
}
