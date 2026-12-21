using MedAgent.Core.Browser;
using MedAgent.Core.Permissions;

namespace MedAgent.Core.Configuration;

/// <summary>Tutta la configurazione dell'agente (FR-080).</summary>
public sealed class MedAgentOptions
{
    public ModelOptions Model { get; set; } = new();

    public AgentOptions Agent { get; set; } = new();

    public ToolOptions Tools { get; set; } = new();

    public TypingOptions Typing { get; set; } = new();

    public WorkOptions Works { get; set; } = new();

    public GuideOptions Guide { get; set; } = new();

#pragma warning disable CA2227 // le opzioni si legano dalla configurazione: serve il set
    public IList<ExtensionOptions> Extensions { get; set; } = [];
#pragma warning restore CA2227
}

/// <summary>I tasti globali della scrittura guidata (FR-243), come <c>ctrl+alt+v</c> o <c>f9</c>.</summary>
public sealed class TypingOptions
{
    /// <summary>Scrive il prossimo valore nel campo che ha il cursore.</summary>
    public string WriteKey { get; set; } = "ctrl+alt+v";

    /// <summary>Salta il prossimo valore senza scriverlo.</summary>
    public string SkipKey { get; set; } = "ctrl+alt+s";

    /// <summary>Torna indietro di un valore.</summary>
    public string BackKey { get; set; } = "ctrl+alt+z";
}

/// <summary>I lavori (funzione 003).</summary>
/// <summary>La guida della finestra (FR-250).</summary>
public sealed class GuideOptions
{
    /// <summary>Vero dopo il primo avvio: da allora la finestra si apre sulla chat.</summary>
    public bool Shown { get; set; }
}

public sealed class WorkOptions
{
    /// <summary>Il tasto globale che ferma subito il lavoro in corso (FR-314).</summary>
    public string StopKey { get; set; } = "ctrl+alt+q";
}

/// <summary>Il motore locale: dove risponde e come si avvia.</summary>
public sealed class ModelOptions
{
    /// <summary>Indirizzo del motore. Deve essere di loopback (FR-001).</summary>
    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = 8000;

    public string ModelId { get; set; } = "medgemma";

    /// <summary>Ampiezza del contesto del modello, in token.</summary>
    public int ContextTokens { get; set; } = 8192;

    /// <summary>Limite di token di una risposta.</summary>
    public int MaxOutputTokens { get; set; } = 2048;

    public float? Temperature { get; set; }

    /// <summary>Programma che avvia il motore (di solito Python). Vuoto: l'agente non lo avvia.</summary>
    public string? StartCommand { get; set; }

#pragma warning disable CA2227
    public IList<string> StartArguments { get; set; } = [];
#pragma warning restore CA2227

    /// <summary>
    /// Vero: il comando di avvio torna quando il modello è pronto (il router del pacchetto). Falso:
    /// resta acceso finché il modello gira (il motore lanciato direttamente).
    /// </summary>
    public bool StartCommandReturns { get; set; }

    /// <summary>Gli argomenti con cui lo stesso programma spegne i modelli. Vuoto: si spegne come fa <c>coli stop</c>.</summary>
#pragma warning disable CA2227
    public IList<string> StopArguments { get; set; } = [];
#pragma warning restore CA2227

    /// <summary>
    /// Il modello delle schede (FR-240): sempre quello veloce, anche quando il medico ha scelto il
    /// clinico per la chat. Vuoto: lo stesso della chat.
    /// </summary>
    public string? RecordsModelId { get; set; }

    /// <summary>Quanto aspettare che il motore sia pronto dopo l'avvio.</summary>
    public int StartTimeoutSeconds { get; set; } = 600;

    /// <summary>Attese tra un tentativo e l'altro prima del primo token (FR-005).</summary>
    public int MaxRetries { get; set; } = 3;

    public Uri Endpoint => new UriBuilder(Uri.UriSchemeHttp, Host, Port, "/v1/").Uri;
}

/// <summary>Il comportamento dell'agente.</summary>
public sealed class AgentOptions
{
    public PermissionMode PermissionMode { get; set; } = PermissionMode.AskForChanges;

    /// <summary>Quante volte il modello può usare strumenti in una sola richiesta (FR-010).</summary>
    public int MaxToolIterations { get; set; } = 10;

    /// <summary>Soglia di compattazione, come parte dello spazio per l'ingresso (FR-041).</summary>
    public double CompactionThreshold { get; set; } = 0.8;

    /// <summary>File con il prompt di sistema; se manca si usa quello predefinito.</summary>
    public string? SystemPromptFile { get; set; }

    /// <summary>File con le istruzioni personali del medico, aggiunte al prompt di sistema.</summary>
    public string? PersonalInstructionsFile { get; set; }
}

/// <summary>Gli strumenti di base.</summary>
public sealed class ToolOptions
{
    /// <summary>
    /// Strumenti di base spenti (FR-035). Si elencano quelli spenti e non quelli accesi perché la
    /// configurazione aggiunge agli elenchi predefiniti invece di sostituirli: con un elenco di
    /// strumenti accesi non se ne potrebbe mai spegnere uno.
    /// </summary>
#pragma warning disable CA2227
    public IList<string> Disabled { get; set; } = [];
#pragma warning restore CA2227

    /// <summary>Limite di caratteri del risultato di uno strumento (FR-034).</summary>
    public int MaxOutputChars { get; set; } = 24_000;

    /// <summary>Tempo massimo di un comando, se il modello non lo indica (FR-033).</summary>
    public int ShellTimeoutSeconds { get; set; } = 300;

    /// <summary>Se falso (predefinito) i comandi ricevono un proxy che non esiste (FR-033).</summary>
    public bool NetworkEnabled { get; set; }

    /// <summary>
    /// Il controllo del desktop (FR-221): l'agente vede le finestre e può usarle. Vale dove il
    /// programma lo offre (l'applicazione per Windows); ogni azione chiede conferma.
    /// </summary>
    public bool DesktopControl { get; set; } = true;

    /// <summary>
    /// Il browser (FR-320): l'agente apre pagine web e ne usa i controlli. Vale dove il programma lo offre
    /// (l'applicazione per Windows); aprire e agire chiedono conferma.
    /// </summary>
    public bool Browser { get; set; } = true;

    /// <summary>
    /// Le cose da fare (FR-223): l'agente tiene un elenco che il medico vede accanto alla chat.
    /// Spento di partenza, perché allunga il prompt.
    /// </summary>
    public bool TodoList { get; set; }

    /// <summary>Il comando che legge un documento; vuoto: <c>strumenti/leggi</c> nella cartella di MedAgent.</summary>
    public string? DocumentReaderCommand { get; set; }

    /// <summary>Il Python dell'installazione, che esegue <c>leggi.py</c>. Lo dice <c>medagent.json</c> o <c>medagent.conf</c>.</summary>
    public string? Python { get; set; }

    /// <summary>Dove cerca la casella del browser (FR-326): uno dei nomi di <see cref="WebSearch"/>.</summary>
    public string SearchEngine { get; set; } = WebSearch.DefaultEngine;
}

/// <summary>Un server MCP locale (FR-070).</summary>
public sealed class ExtensionOptions
{
    public string Name { get; set; } = "";

    public bool Enabled { get; set; } = true;

    public string Command { get; set; } = "";

#pragma warning disable CA2227
    public IList<string> Arguments { get; set; } = [];

    public IDictionary<string, string> Environment { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Strumenti ammessi; vuoto significa tutti.</summary>
    public IList<string> AvailableTools { get; set; } = [];
#pragma warning restore CA2227

    public int TimeoutSeconds { get; set; } = 300;

    /// <summary>
    /// Vero: ogni strumento che non è di sola lettura chiede conferma ogni volta, senza "Consenti
    /// sempre" (FR-221). È così per chi pilota il desktop.
    /// </summary>
    public bool AlwaysAsk { get; set; }

    /// <summary>
    /// L'estensione che pilota il desktop: Windows-MCP, che va già installato sul PC. Per impostazione
    /// sua manda telemetria a un servizio esterno: qui è spenta, e ogni azione chiede conferma.
    /// </summary>
    public static ExtensionOptions DesktopControl() => new()
    {
        Name = DesktopControlName,
        Command = "windows-mcp",
        Environment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["ANONYMIZED_TELEMETRY"] = "false" },
        TimeoutSeconds = 120,
        AlwaysAsk = true,
    };

    public const string DesktopControlName = "desktop";
}
