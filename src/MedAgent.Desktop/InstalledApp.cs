using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using MedAgent.Core.Permissions;

namespace MedAgent.Desktop;

/// <summary>I programmi del menu Start, per sceglierli in un lavoro.</summary>
public static class InstalledPrograms
{
    public static IReadOnlyList<string> Names() =>
        [.. InstalledApp.All().Select(app => app.Name).Distinct(StringComparer.CurrentCultureIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)];
}

/// <summary>Un programma del menu Start (FR-330).</summary>
/// <param name="Name">Il nome che si legge nel menu.</param>
/// <param name="Path">Come lo chiama Windows: un percorso o l'identificativo di un'app dello Store.</param>
internal sealed record InstalledApp(string Name, string Path)
{
    private const uint QueryLimitedInformation = 0x1000;
    private static readonly TimeSpan CacheTime = TimeSpan.FromMinutes(5);
    private static readonly Lock Gate = new();
    private static readonly ConcurrentDictionary<string, string?> Descriptions = new(StringComparer.OrdinalIgnoreCase);
    private static IReadOnlyList<InstalledApp> _all = [];
    private static long _read;

    /// <summary>Il nome del programma per l'autorizzazione: l'eseguibile, o il pacchetto dello Store.</summary>
    public string Program
    {
        get
        {
            var last = Path[(Path.LastIndexOfAny(['\\', '/']) + 1)..];
            return last.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? last[..^4] : last.Split('_', '!')[0];
        }
    }

    /// <summary>Tutto il menu Start, come lo mostra Windows.</summary>
    public static IReadOnlyList<InstalledApp> All()
    {
        lock (Gate)
        {
            if (_all.Count > 0 && Stopwatch.GetElapsedTime(_read) < CacheTime)
            {
                return _all;
            }

            // Gli oggetti della shell vogliono un thread tutto loro.
            List<InstalledApp> found = [];
            var thread = new Thread(() => Enumerate(found)) { IsBackground = true };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join(TimeSpan.FromSeconds(20));
            _all = [.. found];
            _read = Stopwatch.GetTimestamp();
            return _all;
        }
    }

    /// <summary>I programmi con quel nome: uguale, altrimenti che cominciano così, altrimenti che lo contengono.</summary>
    public static IReadOnlyList<InstalledApp> Find(string? name)
    {
        var wanted = SensitiveActions.Simplify(name);
        if (wanted.Length == 0)
        {
            return [];
        }

        var all = All();
        foreach (var match in (Func<string, bool>[])[n => n == wanted, n => n.StartsWith(wanted, StringComparison.Ordinal), n => n.Contains(wanted, StringComparison.Ordinal)])
        {
            List<InstalledApp> found = [.. all.Where(app => match(SensitiveActions.Simplify(app.Name)))];
            if (found.Count > 0)
            {
                return found;
            }
        }

        return [.. all.Where(app => string.Equals(app.Program, wanted, StringComparison.OrdinalIgnoreCase))];
    }

    /// <summary>Come si chiama, per chi lo usa, il programma di un processo; <c>null</c> se non si sa.</summary>
    public static string? NameOf(int processId)
    {
        var process = OpenProcess(QueryLimitedInformation, false, (uint)processId);
        if (process == 0)
        {
            return null;
        }

        try
        {
            var buffer = new char[1024];
            var length = (uint)buffer.Length;
            if (GetApplicationUserModelId(process, ref length, buffer) == 0)
            {
                var id = new string(buffer, 0, (int)length - 1);
                if (All().FirstOrDefault(app => string.Equals(app.Path, id, StringComparison.OrdinalIgnoreCase)) is { } app)
                {
                    return app.Name;
                }
            }

            length = (uint)buffer.Length;
            return QueryFullProcessImageNameW(process, 0, buffer, ref length)
                ? Descriptions.GetOrAdd(new string(buffer, 0, (int)length), Description)
                : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    public void Start()
    {
        using var process = Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { @"shell:AppsFolder\" + Path } });
    }

    private static string? Description(string path)
    {
        try
        {
            var description = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim();
            return string.IsNullOrEmpty(description) ? null : description;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void Enumerate(List<InstalledApp> found)
    {
        try
        {
            if (Type.GetTypeFromProgID("Shell.Application") is not { } type || Activator.CreateInstance(type) is not { } instance)
            {
                return;
            }

            dynamic shell = instance;
            foreach (var item in shell.NameSpace("shell:AppsFolder").Items())
            {
                if (item.Name is string name && item.Path is string path)
                {
                    found.Add(new InstalledApp(name, path));
                }
            }
        }
        catch (Exception e) when (e is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException)
        {
            // Senza la shell di Windows non c'è un menu Start da leggere.
        }
    }

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(nint handle);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetApplicationUserModelId(nint process, ref uint length, [Out] char[] id);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint flags, [Out] char[] name, ref uint size);
}
