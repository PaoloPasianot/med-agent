using System.Text.RegularExpressions;

namespace MedAgent.Core.Tools;

/// <summary>
/// Riconosce i comandi rischiosi, per dirlo nella richiesta di conferma (FR-025). Non decide: la
/// conferma del medico c'è comunque; l'avviso la rende informata e toglie "Consenti sempre".
/// </summary>
public static partial class CommandRiskAnalyzer
{
    private const string NetworkWarning = "Usa la rete: i dati potrebbero uscire dal PC.";

    private static readonly (Regex Pattern, string Warning)[] Rules =
    [
        (RecursiveDelete(), "Cancella file o cartelle in modo ricorsivo."),
        (Format(), "Formatta o riscrive un disco."),
        (DownloadAndRun(), "Scarica qualcosa dalla rete e lo esegue."),
        (Network(), NetworkWarning),
        (SystemChange(), "Modifica il sistema (registro, servizi, utenti, avvio, permessi)."),
        (Elevation(), "Chiede i privilegi di amministratore."),
        (Encoded(), "Contiene un comando codificato, che non si può leggere."),
    ];

    /// <summary>Gli avvisi per questo comando; vuoto se non c'è niente da segnalare.</summary>
    public static IReadOnlyList<string> Analyze(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return [];
        }

        var warnings = new List<string>();
        foreach (var (pattern, warning) in Rules)
        {
            if (pattern.IsMatch(command))
            {
                warnings.Add(warning);
            }
        }

        // Un client HTTP che parla solo con questo PC (il motore locale) non porta dati fuori.
        if (!warnings.Contains(NetworkWarning) && HttpClientTool().IsMatch(command) && !OnlyLoopbackUrls(command))
        {
            warnings.Add(NetworkWarning);
        }

        return warnings;
    }

    [GeneratedRegex(@"\brm\s+(-[a-z]*\s+)*-[a-z]*[rf]|\b(rd|rmdir)\s+(/q\s+)?/s|\bdel\s+.*(/s|/q)|Remove-Item\b.*-Recurse|\bshred\b|\bfind\b.*-delete", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RecursiveDelete();

    [GeneratedRegex(@"\bformat(\.com)?\s+[a-z]:|\bmkfs(\.|\b)|\bdd\s+.*\bof=|\bdiskpart\b|Clear-Disk|Format-Volume", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Format();

    [GeneratedRegex(@"(curl|wget|iwr|irm|Invoke-WebRequest|Invoke-RestMethod)\b.*\|\s*(ba|z|k)?sh\b|(iwr|irm|Invoke-WebRequest|Invoke-RestMethod|DownloadString)\b.*\b(iex|Invoke-Expression)\b|\b(iex|Invoke-Expression)\b.*(iwr|irm|DownloadString)|\bbitsadmin\b|certutil\s+.*-urlcache", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DownloadAndRun();

    [GeneratedRegex(@"\b(ssh|scp|sftp|ftp|telnet|nc|ncat|netcat|rsync|Start-BitsTransfer|Test-NetConnection|nslookup|ping)(\.exe)?\b|https?://(?!(127\.0\.0\.1|localhost|\[::1\])([:/\s""']|$))|\bnet\s+use\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Network();

    [GeneratedRegex(@"\b(curl|wget|iwr|irm|Invoke-WebRequest|Invoke-RestMethod)(\.exe)?\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HttpClientTool();

    [GeneratedRegex(@"https?://", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AnyUrl();

    /// <summary>Vero se il comando nomina almeno un URL e tutti puntano a questo PC (gli altri li ha già visti la regola della rete).</summary>
    private static bool OnlyLoopbackUrls(string command) => AnyUrl().IsMatch(command);

    [GeneratedRegex(@"\breg(\.exe)?\s+(add|delete|import)\b|\bsc(\.exe)?\s+(create|config|delete|stop)\b|\bschtasks\b|\bnet\s+(user|localgroup)\b|\bbcdedit\b|Set-ExecutionPolicy|\bcrontab\b|\bsystemctl\s+(enable|disable|stop|mask)\b|\bchmod\s+(-R\s+)?777\b|\bchown\s+-R\b|\bicacls\b|\btakeown\b|\bshutdown\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SystemChange();

    [GeneratedRegex(@"\bsudo\b|\brunas\b|Start-Process\b.*-Verb\s+RunAs", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Elevation();

    [GeneratedRegex(@"-enc(odedcommand)?\s+[A-Za-z0-9+/=]{16,}|base64\s+(-d|--decode)\b.*\|\s*(ba)?sh", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Encoded();
}
