using System.Text.RegularExpressions;

namespace MedAgent.Core.Browser;

/// <summary>Che cosa fare di quello che il medico ha scritto: un indirizzo da aprire, oppure perché no.</summary>
public sealed record AddressEntry(Uri? Address, string Refusal);

/// <summary>
/// La casella del browser (FR-326): un indirizzo si apre, le parole si cercano. Cerca solo il medico. Quello che
/// non può essere una ricerca voluta (un file del PC, un codice fiscale, un testo incollato) non esce dal PC.
/// </summary>
public static partial class WebSearch
{
    /// <summary>Il motore di partenza: non costruisce un profilo di chi cerca.</summary>
    public const string DefaultEngine = "DuckDuckGo";

    private const int LongestSearch = 200;

    private static readonly (string Name, string Address)[] Known =
    [
        (DefaultEngine, "https://duckduckgo.com/?q="),
        ("Google", "https://www.google.com/search?q="),
        ("Bing", "https://www.bing.com/search?q="),
    ];

    public static IReadOnlyList<string> Engines { get; } = [.. Known.Select(engine => engine.Name)];

    /// <summary>Il motore con quel nome; se la configurazione ne chiede uno che non c'è, quello di partenza.</summary>
    public static string EngineOrDefault(string? name) =>
        Engines.FirstOrDefault(engine => string.Equals(engine, name, StringComparison.OrdinalIgnoreCase)) ?? DefaultEngine;

    public static AddressEntry Resolve(string? text, string? engine)
    {
        var entry = (text ?? "").Trim();
        if (entry.Length == 0)
        {
            return new AddressEntry(null, "");
        }

        if (LocalFile().IsMatch(entry))
        {
            return new AddressEntry(null, "Questo è un file del PC: aprilo dalla chat o dalle Schede. Non è stato cercato in rete.");
        }

        if (Scheme().IsMatch(entry))
        {
            return BrowserTools.ParseAddress(entry) is { } complete
                ? new AddressEntry(complete, "")
                : new AddressEntry(null, "Si aprono solo indirizzi https, come https://www.sito.it.");
        }

        if (Host().IsMatch(entry) && BrowserTools.ParseAddress(entry) is { } address)
        {
            return new AddressEntry(address, "");
        }

        if (FiscalCode().IsMatch(entry))
        {
            return new AddressEntry(null, "Qui dentro c'è un codice fiscale: non è stato cercato in rete.");
        }

        if (entry.Length > LongestSearch)
        {
            return new AddressEntry(null, "È troppo lungo per una ricerca: se è un testo incollato per sbaglio, non è uscito dal PC.");
        }

        var chosen = EngineOrDefault(engine);
        return new AddressEntry(new Uri(Known.First(known => known.Name == chosen).Address + Uri.EscapeDataString(entry)), "");
    }

    /// <summary>Un percorso, o il nome di un documento da solo: spesso è il nome del paziente.</summary>
    [GeneratedRegex(@"^([a-z]:[\\/]|\\\\|file:|[^/]*\.(pdf|docx?|odt|rtf|txt|csv|xlsx?|xml|p7m|jpe?g|png|tiff?)$)", RegexOptions.IgnoreCase)]
    private static partial Regex LocalFile();

    [GeneratedRegex(@"^([a-z][a-z0-9+.-]*://\S*$|about:)", RegexOptions.IgnoreCase)]
    private static partial Regex Scheme();

    /// <summary>Un sito scritto senza https: ha un punto e finisce con lettere; oppure questo PC, o quattro numeri.</summary>
    [GeneratedRegex(@"^(([\p{L}\d_-]+\.)+\p{L}{2,}|localhost|\d{1,3}(\.\d{1,3}){3})(:\d{1,5})?([/?#]\S*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Host();

    /// <summary>Anche con le lettere che sostituiscono i numeri quando due persone avrebbero lo stesso codice.</summary>
    [GeneratedRegex(@"(?<![a-z0-9])[a-z]{6}[0-9lmnpqrstuv]{2}[abcdehlmprst][0-9lmnpqrstuv]{2}[a-z][0-9lmnpqrstuv]{3}[a-z](?![a-z0-9])", RegexOptions.IgnoreCase)]
    private static partial Regex FiscalCode();
}
