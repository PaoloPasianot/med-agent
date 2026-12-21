using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Browser;

/// <summary>
/// Gli strumenti con cui l'agente usa le pagine web (FR-320). Guardare non chiede conferma; aprire e agire
/// sì, e la richiesta dice in parole quale controllo di quale sito. Un'azione vale solo se il controllo è
/// ancora quello descritto nella richiesta: lo ricontrolla lo script nello stesso istante in cui agisce.
/// </summary>
public sealed partial class BrowserTools
{
    public const string OpenTool = "browser_open";
    public const string LookTool = "browser_look";
    public const string ActTool = "browser_act";

    private const string Type = "type";
    private const string Select = "select";
    private const string Enter = "enter";
    private const string Click = "click";
    private static readonly string Script = ReadScript();

    private readonly IBrowserHost _host;
    private readonly int _maxChars;
    private readonly SameAction _same = new();
    private PageView? _page;

    public BrowserTools(IBrowserHost host, int maxChars)
    {
        _host = host;
        _maxChars = maxChars;
    }

    /// <summary>Quanto si aspetta al massimo che una pagina smetta di cambiare.</summary>
    internal TimeSpan SettleLimit { get; set; } = TimeSpan.FromSeconds(10);

    public IReadOnlyList<AIFunction> Create() =>
    [
        AIFunctionFactory.Create(OpenAsync, Options(OpenTool,
            "Apre una pagina web e la mostra.", ToolRisk.Unrestricted, DescribeOpen, TargetOfOpen)),
        AIFunctionFactory.Create(LookAsync, Options(LookTool,
            "Mostra la pagina aperta nel browser; i controlli che si possono usare hanno un numero.", ToolRisk.ReadOnly)),
        AIFunctionFactory.Create(ActAsync, Options(ActTool,
            "Usa un controllo visto con browser_look. action: click; type con il testo in text (sostituisce quello che c'è); "
            + "select con la scelta in text; enter per premere Invio.", ToolRisk.Unrestricted, DescribeAct, TargetOfAct)),
    ];

    private static AIFunctionFactoryOptions Options(
        string name, string description, ToolRisk risk, Func<IDictionary<string, object?>, string>? describe = null,
        Func<IDictionary<string, object?>, ActionTarget?>? target = null) => new()
        {
            Name = name,
            Description = description,
            AdditionalProperties = ToolMetadata.ForRisk(risk, describe, target),
            ExcludeResultSchema = true,
        };

    // ------------------------------------------------------------------ aprire e guardare

    private async Task<string> OpenAsync(
        [Description("L'indirizzo, per esempio https://www.sito.it")] string url, CancellationToken cancellationToken = default)
    {
        if (ParseAddress(url) is not { } address)
        {
            return RefusedAddress(url);
        }

        try
        {
            await _host.OpenAsync(address, cancellationToken);
            return await ShowAsync(1, cancellationToken);
        }
        catch (BrowserException e)
        {
            return "Errore: " + e.Message;
        }
    }

    private async Task<string> LookAsync(
        [Description("Quale parte, se la pagina è lunga")] int part = 1, CancellationToken cancellationToken = default)
    {
        if (_host.Address is null)
        {
            return "Errore: nessuna pagina aperta. Aprine una con browser_open.";
        }

        try
        {
            return await ShowAsync(part, cancellationToken);
        }
        catch (BrowserException e)
        {
            return "Errore: " + e.Message;
        }
    }

    private async Task<string> ShowAsync(int part, CancellationToken cancellationToken)
    {
        await SettleAsync(cancellationToken);
        var page = await ReadAsync(cancellationToken);
        var notices = await _host.TakeNoticesAsync(cancellationToken);
        var text = new StringBuilder();
        foreach (var notice in notices)
        {
            text.Append(notice).Append('\n');
        }

        text.Append(ToolOutput.PageHeader(page.Title, AddressWithoutQuery(page.Url))).Append('\n');
        if (page.Type == "application/pdf")
        {
            return text.Append("È un documento PDF, non una pagina. Si legge con read_document dopo averlo scaricato.").ToString();
        }

        return text.Append(ToolOutput.Part(page.Lines, part, _maxChars, LookTool, "(la pagina è vuota)")).ToString();
    }

    private async Task<PageView> ReadAsync(CancellationToken cancellationToken)
    {
        var page = await RunAsync(new PageCommand("guarda"), BrowserJsonContext.Default.PageView, cancellationToken)
            ?? throw new BrowserException("la pagina non si lascia leggere.");
        if (_page is null || !IsSame(_page, page))
        {
            _same.Reset();
        }

        _page = page;
        return page;
    }

    private static bool IsSame(PageView before, PageView after) =>
        before.Url == after.Url && before.Title == after.Title && before.Lines.SequenceEqual(after.Lines);

    /// <summary>Aspetta che la pagina abbia finito di caricarsi e di cambiare.</summary>
    private async Task SettleAsync(CancellationToken cancellationToken)
    {
        var started = Stopwatch.GetTimestamp();
        do
        {
            await Task.Delay(120, cancellationToken);
            if (await RunAsync(new PageCommand("stato"), BrowserJsonContext.Default.PageState, cancellationToken) is { Ready: true, Quiet: >= 400 })
            {
                return;
            }
        }
        while (Stopwatch.GetElapsedTime(started) < SettleLimit);
    }

    // ------------------------------------------------------------------ agire

    private async Task<string> ActAsync(
        [Description("Il numero del controllo")] int id,
        [Description("click, type, select, enter")] string action,
        [Description("Il testo da scrivere o la scelta")] string? text = null,
        CancellationToken cancellationToken = default)
    {
        var verb = Verb(action);
        if (verb is null)
        {
            return $"Errore: action \"{action}\" non esiste. Usa click, type, select oppure enter.";
        }

        if (verb is Type or Select && text is null)
        {
            return $"Errore: con {verb} serve text.";
        }

        if (_page is not { } page || page.Items.FirstOrDefault(item => item.Id == id) is not { } control)
        {
            return Missing(id);
        }

        verb = VerbOn(control, verb);
        var what = $"{id} {verb} {Label(control)} {text}";
        if (_same.Refuse(what) is { } already)
        {
            return already;
        }

        try
        {
            var result = await RunAsync(
                new PageCommand("agisci") { Id = id, Action = verb, Text = text ?? "", Host = page.Host, Expected = control },
                BrowserJsonContext.Default.ActResult, cancellationToken);
            if (result is not { Done: true })
            {
                return Problem(result, control);
            }

            var label = Label(control);
            verb = result.Selected ? Select : verb;
            if (verb == Type)
            {
                await SettleAsync(cancellationToken);
                if (result.Same == false || (result.Value ?? "") != Shorten(text!))
                {
                    return $"Scritto in {label}; adesso contiene: «{result.Value}». Controlla che sia giusto.";
                }

                return _same.Happened(what, result.Before == result.Value)
                    ? ToolOutput.Written(label, result.Before, text!)
                    : ToolOutput.AlreadyWritten(label, text!);
            }

            var done = verb switch
            {
                Select => $"Scelto «{result.Value}» in {label}.",
                Enter => $"Premuto Invio in {label}.",
                _ => $"Clic su {label}.",
            };
            var shown = await ShowAsync(1, cancellationToken);
            var hasNotices = ToolOutput.FindScreen(shown) is { Start: > 0 };   // un file scaricato, una domanda della pagina
            return _same.Happened(what, !hasNotices && IsSame(page, _page))
                ? done + " Adesso:\n" + shown
                : done + " Nella pagina non è cambiato niente.";
        }
        catch (BrowserException e)
        {
            return "Errore: " + e.Message;
        }
    }

    private static string Problem(ActResult? result, PageControl control) => result?.Error switch
    {
        "disabled" => $"Errore: {Label(control)} non si può usare adesso.",
        "covered" => $"Errore: davanti a {Label(control)} c'è una finestra: «{result.By}». Guarda la pagina con browser_look e occupati prima di quella.",
        "notext" => $"Errore: in {Label(control)} non si scrive.",
        "toolong" => $"Errore: in {Label(control)} ci stanno {result.Max} caratteri.",
        "noselect" => $"Errore: {Label(control)} non è un elenco con le scelte: usa click.",
        "nochoice" => $"Errore: scelta non trovata in {Label(control)}. Le scelte sono: {string.Join("; ", result.Choices ?? [])}.",
        _ => "Errore: la pagina è cambiata. Guardala di nuovo con browser_look.",
    };

    private static string Missing(int? id) => $"Errore: il controllo {id} non c'è. Guarda la pagina con browser_look e usa uno dei numeri che vedi.";

    // ------------------------------------------------------------------ dire che cosa si farà, e dove

    private static string DescribeOpen(IDictionary<string, object?> arguments) =>
        $"Aprire nel browser {ParseAddress(arguments.Text("url"))?.AbsoluteUri ?? arguments.Text("url")}";

    private static ActionTarget? TargetOfOpen(IDictionary<string, object?> arguments)
    {
        var url = arguments.Text("url");
        return ParseAddress(url) is { } address
            ? new ActionTarget([Site(address)], "Apri la pagina", IsSensitive: false)
            : new ActionTarget([], url, IsSensitive: true) { Refusal = RefusedAddress(url) };
    }

    private string DescribeAct(IDictionary<string, object?> arguments)
    {
        var control = Find(arguments);
        var verb = Verb(arguments.Text("action"));
        verb = control is null ? verb : VerbOn(control, verb);
        var label = control is null ? $"controllo {arguments.Text("id")} (non più presente)" : Label(control);
        var where = _host.Address is { } address ? $", nella pagina {address.IdnHost}" : "";
        var leads = control is not null && Destination(control, verb) is { } destination
            && !string.Equals(destination.IdnHost, _host.Address?.IdnHost, StringComparison.OrdinalIgnoreCase)
                ? $" (porta a {(destination.IdnHost.Length > 0 ? destination.IdnHost : destination.Scheme)})"
                : "";
        return verb switch
        {
            Type => $"Scrivere \"{arguments.Text("text")}\" in {label}{where}",
            Select => $"Scegliere \"{arguments.Text("text")}\" in {label}{where}",
            Enter => $"Premere Invio in {label}{where}{leads}",
            _ => $"Clic su {label}{where}{leads}",
        };
    }

    /// <summary>
    /// Il sito di adesso e quello a cui porta l'azione (FR-323), con il nome del controllo che decide se è
    /// delicata (FR-311). Se il controllo non c'è più non si disturba il medico: lo si dice al modello.
    /// </summary>
    private ActionTarget? TargetOfAct(IDictionary<string, object?> arguments)
    {
        var verb = Verb(arguments.Text("action"));
        if (_host.Address is not { } address)
        {
            return new ActionTarget([], "", IsSensitive: true) { Refusal = "Nessuna pagina aperta. Aprine una con browser_open." };
        }

        if (Find(arguments) is not { } control || !string.Equals(_page?.Host, address.IdnHost, StringComparison.OrdinalIgnoreCase) || verb is null)
        {
            return new ActionTarget([Site(address)], "", IsSensitive: true)
            {
                Refusal = verb is null ? "action può essere: click, type, select, enter." : Missing(arguments.Number("id")),
            };
        }

        verb = VerbOn(control, verb);
        List<ActionPlace> places = [Site(address)];
        var sensitive = SensitiveActions.IsSensitive(control.Names);
        if (Destination(control, verb) is { } destination)
        {
            places.Add(Site(destination));
            sensitive |= !IsWeb(destination);
        }

        // Invio manda il modulo: conta il pulsante che lo manda, salvo in una casella di ricerca.
        if (verb == Enter && !control.Search && !SearchWords().IsMatch(SensitiveActions.Simplify(control.Names)))
        {
            sensitive |= SensitiveActions.IsSensitive(control.EnterNames);
        }

        return new ActionTarget(places, control.Name, sensitive);
    }

    private static Uri? Destination(PageControl control, string? verb) =>
        (verb switch { Click => control.Destination, Enter => control.EnterDestination, _ => null }) is { } address
        && Uri.TryCreate(address, UriKind.Absolute, out var destination) ? destination : null;

    /// <summary>Invio su un pulsante, un collegamento o una riga è un clic, come da tastiera.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(verb))]
    private static string? VerbOn(PageControl control, string? verb) =>
        verb == Enter && control.Kind is not ("casella" or "elenco" or "spunta" or "scelta") ? Click : verb;

    private PageControl? Find(IDictionary<string, object?> arguments)
    {
        var id = arguments.Number("id");
        return _page?.Items.FirstOrDefault(item => item.Id == id);
    }

    private static ActionPlace Site(Uri address) => new(PlaceKind.Site, address.IdnHost.ToLowerInvariant());

    private static string Label(PageControl control) => control.Kind + (control.Name.Length > 0 ? $" «{control.Name}»" : " senza nome");

    private static string? Verb(string? action) => action?.Trim().ToLowerInvariant() switch
    {
        "click" or "clic" => Click,
        "type" or "scrivi" => Type,
        "select" or "scegli" => Select,
        "enter" or "invio" => Enter,
        _ => null,
    };

    // ------------------------------------------------------------------ gli indirizzi

    /// <summary>Un indirizzo che il browser può aprire: <c>https</c>, o <c>http</c> su questo PC (FR-323).</summary>
    public static Uri? ParseAddress(string? url)
    {
        var text = (url ?? "").Trim();
        if (text.Length == 0)
        {
            return null;
        }

        var complete = text.Contains("://", StringComparison.Ordinal) || text.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ? text : "https://" + text;
        return Uri.TryCreate(complete, UriKind.Absolute, out var address) && IsWeb(address) && address.UserInfo.Length == 0 ? address : null;
    }

    public static bool IsWeb(Uri address)
    {
        ArgumentNullException.ThrowIfNull(address);
        return address.Scheme == Uri.UriSchemeHttps || (address.Scheme == Uri.UriSchemeHttp && LoopbackGuard.IsLoopback(address.IdnHost));
    }

    private static string RefusedAddress(string? url) => $"Errore: \"{url}\" non si può aprire. Serve un indirizzo https, come https://www.sito.it.";

    private static string AddressWithoutQuery(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var address) ? address.GetLeftPart(UriPartial.Path) : url;

    private static string Shorten(string text)
    {
        var line = string.Join(' ', text.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        return line.Length > 200 ? line[..200] + "…" : line;
    }

    // ------------------------------------------------------------------ lo script

    private async Task<T?> RunAsync<T>(PageCommand command, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type, CancellationToken cancellationToken)
        where T : class
    {
        var json = await _host.RunAsync(
            string.Concat(Script, "(", JsonSerializer.Serialize(command, BrowserJsonContext.Default.PageCommand), ")"), cancellationToken);
        try
        {
            return JsonSerializer.Deserialize(json, type);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ReadScript()
    {
        using var stream = typeof(BrowserTools).Assembly.GetManifestResourceStream("MedAgent.Core.Browser.pagina.js")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().TrimEnd();
    }

    [GeneratedRegex(@"\b(?:cerca|cercare|ricerca|trova|filtra|search|find|filter)\b", RegexOptions.CultureInvariant)]
    private static partial Regex SearchWords();
}

/// <summary>Che cosa deve fare lo script nella pagina.</summary>
internal sealed record PageCommand([property: JsonPropertyName("fai")] string Do)
{
    public int Id { get; init; }

    public string Action { get; init; } = "";

    public string Text { get; init; } = "";

    public string Host { get; init; } = "";

    public PageControl? Expected { get; init; }
}

/// <summary>La pagina com'era quando la si è guardata.</summary>
internal sealed record PageView(string Url, string Host, string Title, string Type, IReadOnlyList<string> Lines, IReadOnlyList<PageControl> Items);

/// <summary>Un controllo della pagina.</summary>
/// <param name="Id">Il numero che vede il modello.</param>
/// <param name="Kind">Casella, pulsante, collegamento…</param>
/// <param name="Name">Il nome che si legge.</param>
/// <param name="Names">Tutti i nomi, anche quelli per i lettori di schermo: decidono se è delicato.</param>
/// <param name="Destination">Dove porta un clic, se si sa.</param>
/// <param name="EnterNames">I nomi del pulsante che Invio farebbe scattare.</param>
/// <param name="EnterDestination">Dove manda Invio.</param>
/// <param name="Search">È una casella di ricerca.</param>
internal sealed record PageControl(
    int Id, string? Kind, string Name, string Names, string? Destination, string? EnterNames, string? EnterDestination, bool Search);

internal sealed record PageState(bool Ready, double Quiet);

internal sealed record ActResult(bool Done, string? Error, string? Value, bool? Same, string? By, int? Max, IReadOnlyList<string>? Choices, bool Selected, string? Before);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(PageCommand))]
[JsonSerializable(typeof(PageView))]
[JsonSerializable(typeof(PageState))]
[JsonSerializable(typeof(ActResult))]
internal sealed partial class BrowserJsonContext : JsonSerializerContext;
