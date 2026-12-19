using MedAgent.Core.Diagnostics;

namespace MedAgent.Core.Models;

/// <summary>Che cosa è andato storto con il modello (FR-005).</summary>
public enum ModelErrorKind
{
    /// <summary>Il motore non è raggiungibile: spento, o la connessione è caduta.</summary>
    Unreachable,

    /// <summary>La conversazione non entra nel contesto del modello.</summary>
    ContextExceeded,

    /// <summary>Il motore ha risposto con un errore suo (5xx, o un errore a metà risposta).</summary>
    ServerError,

    /// <summary>Il motore ha rifiutato la richiesta (4xx).</summary>
    BadRequest,
}

/// <summary>Un errore del modello, con un messaggio in italiano per il medico.</summary>
public sealed class ModelException : Exception
{
    public ModelException()
        : this(ModelErrorKind.ServerError)
    {
    }

    public ModelException(string message)
        : base(message)
    {
    }

    public ModelException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public ModelException(ModelErrorKind kind, string? detail = null, Exception? innerException = null)
        : base(Describe(kind), innerException)
    {
        Kind = kind;
        Detail = detail;
    }

    public ModelErrorKind Kind { get; }

    /// <summary>Il testo dell'errore del motore, se c'è. Non va nei log.</summary>
    public string? Detail { get; }

    /// <summary>Vale la pena riprovare da soli, se non è ancora arrivato niente?</summary>
    public bool IsTransient => Kind is ModelErrorKind.Unreachable or ModelErrorKind.ServerError;

    private static string Describe(ModelErrorKind kind) => kind switch
    {
        ModelErrorKind.Unreachable => Texts.ModelUnreachable,
        ModelErrorKind.ContextExceeded => Texts.ModelContextExceeded,
        ModelErrorKind.BadRequest => Texts.ModelBadRequest,
        _ => Texts.ModelServerError,
    };
}
