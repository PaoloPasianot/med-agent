using System.Text.Json.Serialization;
using MedAgent.Core.Permissions;

namespace MedAgent.Core.Works;

/// <summary>Quando parte un lavoro (FR-302).</summary>
public enum WorkRepeat
{
    /// <summary>Solo a mano.</summary>
    Manual,

    /// <summary>Una volta, a una data e ora.</summary>
    Once,

    Daily,

    /// <summary>In certi giorni della settimana.</summary>
    Weekly,
}

/// <summary>L'orario di un lavoro, nell'ora di questo PC.</summary>
public sealed record WorkSchedule(
    WorkRepeat Repeat = WorkRepeat.Manual, TimeOnly Time = default, DateOnly? Date = null, IReadOnlyList<DayOfWeek>? Days = null)
{
    /// <summary>La prossima volta dopo <paramref name="now"/>; <c>null</c> se non ce n'è.</summary>
    public DateTimeOffset? NextAfter(DateTimeOffset now, TimeZoneInfo zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (Repeat == WorkRepeat.Manual)
        {
            return null;
        }

        if (Repeat == WorkRepeat.Once)
        {
            return Date is { } date && At(date, zone) is var once && once > now ? once : null;
        }

        // Otto giorni bastano: lo stesso giorno della settimana prossima, se oggi l'ora è passata.
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        for (var offset = 0; offset <= 8; offset++)
        {
            var day = today.AddDays(offset);
            if (Repeat == WorkRepeat.Weekly && Days?.Contains(day.DayOfWeek) != true)
            {
                continue;
            }

            var candidate = At(day, zone);
            if (candidate > now)
            {
                return candidate;
            }
        }

        return null;
    }

    private DateTimeOffset At(DateOnly day, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(Time, DateTimeKind.Unspecified);

        // L'ora che salta con l'ora legale: la prima valida dopo.
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(1);
        }

        // L'ora che torna due volte con l'ora solare: la prima delle due.
        var utcOffset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return new DateTimeOffset(local, utcOffset);
    }
}

/// <summary>Un lavoro: che cosa fare, quando, e dove può agire da solo (FR-301).</summary>
public sealed record Work
{
    public const int DefaultMaxMinutes = 30;
    public const int DefaultMaxSteps = 60;

    public string Id { get; init; } = "";

    public string Title { get; init; } = "";

    /// <summary>La richiesta, con le parole del medico.</summary>
    public string Prompt { get; init; } = "";

    public WorkSchedule Schedule { get; init; } = new();

    /// <summary>I programmi in cui può agire da solo: nome del processo, o nome nel menu Start.</summary>
    public IReadOnlyList<string> Programs { get; init; } = [];

    /// <summary>I siti in cui può agire da solo.</summary>
    public IReadOnlyList<string> Sites { get; init; } = [];

    public int MaxMinutes { get; init; } = DefaultMaxMinutes;

    public int MaxSteps { get; init; } = DefaultMaxSteps;

    /// <summary>Se falso l'orario è sospeso; a mano parte lo stesso.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>La prossima volta che deve partire.</summary>
    public DateTimeOffset? NextDue { get; init; }
}

/// <summary>A che punto è un'esecuzione (FR-306).</summary>
public enum WorkRunState
{
    Queued,
    Running,

    /// <summary>Serve il medico: un'azione non autorizzata, o delicata.</summary>
    AwaitingDoctor,
    Completed,
    Failed,
    Cancelled,

    /// <summary>All'ora prevista non si poteva partire.</summary>
    Missed,
}

/// <summary>Com'è andata un'azione di un lavoro.</summary>
public enum WorkActionResult
{
    Done,
    Failed,

    /// <summary>Il medico ha detto no.</summary>
    Denied,
}

/// <summary>Un'azione com'è successa davvero: la scrive MedAgent, non il modello.</summary>
public sealed record WorkAction(string Text, WorkActionResult Result);

/// <summary>Un'esecuzione di un lavoro.</summary>
public sealed record WorkRun
{
    public string Id { get; init; } = "";

    public string WorkId { get; init; } = "";

    public string Title { get; init; } = "";

    public WorkRunState State { get; init; }

    /// <summary>Quando è stata messa in coda, o quando doveva partire.</summary>
    public DateTimeOffset Created { get; init; }

    public DateTimeOffset? Started { get; init; }

    public DateTimeOffset? Ended { get; init; }

    /// <summary>Gli strumenti usati finora.</summary>
    public int Steps { get; init; }

    /// <summary>Le azioni fatte senza chiedere, grazie all'autorizzazione del lavoro.</summary>
    public int AutomaticActions { get; init; }

    /// <summary>Le azioni fatte, in ordine: si confrontano con il resoconto, che lo scrive il modello (FR-306).</summary>
    public IReadOnlyList<WorkAction> Actions { get; init; } = [];

    /// <summary>L'ultima cosa fatta, in parole.</summary>
    public string LastStep { get; init; } = "";

    /// <summary>Il resoconto del modello, o il motivo per cui non è finita.</summary>
    public string Summary { get; init; } = "";

    /// <summary>La conversazione da rileggere passo per passo.</summary>
    public string? SessionId { get; init; }

    [JsonIgnore]
    public bool IsActive => State is WorkRunState.Queued or WorkRunState.Running or WorkRunState.AwaitingDoctor;
}

/// <summary>
/// Dice se un'azione di un lavoro parte senza chiedere (FR-310 … FR-312). Guarda solo l'elenco scritto
/// dal medico e quello che dichiara lo strumento: mai il testo del modello o di una pagina. Uno
/// strumento che non dice dove agisce (comandi, file, estensioni) chiede sempre.
/// </summary>
public static class WorkAuthorization
{
    // Da qui si può fare qualunque cosa, o andare in qualunque sito: l'elenco del lavoro non varrebbe più niente.
    private static readonly HashSet<string> NeverGranted = new(StringComparer.OrdinalIgnoreCase)
    {
        "cmd", "powershell", "powershell_ise", "pwsh", "windowsterminal", "wt", "openconsole", "conhost", "wsl", "bash",
        "regedit", "mmc", "taskmgr", "systemsettings", "control", "applicationframehost", "consent", "credentialuibroker", "medagent",
    };

    private static readonly HashSet<string> Browsers = new(StringComparer.OrdinalIgnoreCase)
    {
        "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "iexplore", "chromium",
    };

    public static bool Allows(Work work, ActionTarget? target)
    {
        ArgumentNullException.ThrowIfNull(work);
        return target is { IsSensitive: false, Places.Count: > 0 } && target.Places.All(place => IsGranted(work, place));
    }

    /// <summary>Perché questo programma non si può mettere nell'elenco; <c>null</c> se si può.</summary>
    public static string? WhyNotProgram(string program)
    {
        var name = NormalizeProgram(program);
        return Browsers.Contains(name)
            ? $"«{program}» è un browser: da lì si va in qualunque sito. Indica i siti; il lavoro li apre nella pagina Browser di MedAgent."
            : NeverGranted.Contains(name) ? $"«{program}» può fare qualunque cosa sul PC: un lavoro non lo usa senza chiedere." : null;
    }

    /// <summary>Un programma com'è scritto nell'elenco: senza percorso né ".exe".</summary>
    public static string NormalizeProgram(string? program)
    {
        var name = (program ?? "").Trim().Trim('"');
        name = name[(name.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }

    /// <summary>Il nome di un sito da quello che scrive il medico, anche un indirizzo intero; <c>null</c> se non lo è.</summary>
    public static string? NormalizeSite(string? site)
    {
        var text = (site ?? "").Trim().TrimEnd('.');
        if (text.Length == 0 || text.Any(char.IsWhiteSpace))
        {
            return null;
        }

        if (!Uri.TryCreate(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text, UriKind.Absolute, out var address))
        {
            return null;
        }

        // Un nome senza punto ("it", "com") autorizzerebbe mezza rete: si accetta solo questo PC.
        var host = address.IdnHost.ToLowerInvariant();
        return host.Contains('.', StringComparison.Ordinal) || Models.LoopbackGuard.IsLoopback(host) ? host : null;
    }

    private static bool IsGranted(Work work, ActionPlace place) => place.Kind switch
    {
        PlaceKind.Site => place.Name.Length > 0 && work.Sites.Select(NormalizeSite).Any(site =>
            site is not null
            && (string.Equals(place.Name, site, StringComparison.OrdinalIgnoreCase)
                || place.Name.EndsWith("." + site, StringComparison.OrdinalIgnoreCase))),
        _ => WhyNotProgram(place.Name) is null && work.Programs.Select(NormalizeProgram).Any(program =>
            program.Length > 0
            && (string.Equals(NormalizeProgram(place.Name), program, StringComparison.OrdinalIgnoreCase)
                || string.Equals(place.Alias, program, StringComparison.OrdinalIgnoreCase))),
    };
}
