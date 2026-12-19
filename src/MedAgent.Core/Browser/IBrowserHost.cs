namespace MedAgent.Core.Browser;

/// <summary>
/// Il browser dentro MedAgent (FR-320). Lo offre l'applicazione per Windows con WebView2; il nucleo sa
/// solo aprire un indirizzo ed eseguire lo script che legge la pagina e ne usa i controlli.
/// </summary>
public interface IBrowserHost
{
    /// <summary>L'indirizzo della pagina aperta adesso, o <c>null</c>. Si può leggere da ogni thread.</summary>
    Uri? Address { get; }

    /// <summary>Apre un indirizzo e torna quando la pagina ha risposto.</summary>
    /// <exception cref="BrowserException">La pagina non si apre; il messaggio è per il medico e per il modello.</exception>
    Task OpenAsync(Uri address, CancellationToken cancellationToken = default);

    /// <summary>Esegue uno script nella pagina e ne restituisce il risultato in JSON.</summary>
    Task<string> RunAsync(string script, CancellationToken cancellationToken = default);

    /// <summary>
    /// Che cosa è successo intorno alla pagina dall'ultima volta, in parole: un file scaricato, un avviso della
    /// pagina. Aspetta i download in corso.
    /// </summary>
    Task<IReadOnlyList<string>> TakeNoticesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Il browser non può fare quello che gli è stato chiesto.</summary>
public sealed class BrowserException : Exception
{
    public BrowserException(string message)
        : base(message)
    {
    }

    public BrowserException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public BrowserException()
    {
    }
}
