using MedAgent.Core.Permissions;

namespace MedAgent.Core.Agents;

/// <summary>Un fatto accaduto durante un turno, per l'interfaccia.</summary>
public abstract record AgentEvent;

/// <summary>Un pezzo della risposta.</summary>
public sealed record TextDelta(string Text) : AgentEvent;

/// <summary>Un pezzo del ragionamento del modello (FR-002).</summary>
public sealed record ReasoningDelta(string Text) : AgentEvent;

/// <summary>L'agente sta usando uno strumento.</summary>
public sealed record ToolStarted(string CallId, string ToolName, string DisplayName, string Arguments) : AgentEvent;

/// <summary>Lo strumento ha finito.</summary>
public sealed record ToolCompleted(string CallId, string Result, bool IsError) : AgentEvent;

/// <summary>L'agente ha riscritto l'elenco delle cose da fare (FR-223).</summary>
public sealed record TodoUpdated(IReadOnlyList<Tools.TodoItem> Items) : AgentEvent;

/// <summary>Serve la conferma del medico: il turno riprende con <c>ResolveApprovalAsync</c> (FR-022).</summary>
public sealed record ApprovalRequested(ApprovalRequest Request) : AgentEvent;

/// <summary>Il contesto occupato dopo l'ultima richiesta al modello (FR-040).</summary>
public sealed record UsageUpdated(ContextUsage Usage) : AgentEvent;

/// <summary>Quanto ha scritto il modello in questo turno e in quanto tempo, strumenti esclusi (FR-211).</summary>
public sealed record TurnStatistics(int OutputTokens, TimeSpan ModelTime)
{
    public double TokensPerSecond => ModelTime.TotalSeconds > 0 ? OutputTokens / ModelTime.TotalSeconds : 0;
}

/// <summary>Un avviso per il medico.</summary>
public sealed record Notice(NoticeKind Kind, string Message) : AgentEvent;

/// <summary>Le misure del turno appena finito (FR-211).</summary>
public sealed record TurnMeasured(TurnStatistics Statistics) : AgentEvent;

/// <summary>Il turno è finito.</summary>
public sealed record TurnCompleted(TurnOutcome Outcome) : AgentEvent;

public enum NoticeKind
{
    Information,
    Warning,
    Error,
}

public enum TurnOutcome
{
    /// <summary>Il modello ha risposto.</summary>
    Completed,

    /// <summary>In attesa della conferma del medico.</summary>
    AwaitingApproval,

    /// <summary>Interrotto dal medico.</summary>
    Cancelled,

    /// <summary>Il modello non ha scritto una risposta: si può riprovare (FR-013).</summary>
    NoAnswer,

    /// <summary>Errore del modello.</summary>
    Failed,
}

/// <summary>Quello che il medico vede prima di decidere (FR-026).</summary>
/// <param name="RequestId">Identificatore della richiesta.</param>
/// <param name="ToolName">Nome dello strumento per il modello.</param>
/// <param name="DisplayName">Nome dello strumento per il medico.</param>
/// <param name="Summary">La cosa principale: il comando, il percorso.</param>
/// <param name="Details">Il resto degli argomenti, per intero.</param>
/// <param name="Risk">Quanto può fare lo strumento.</param>
/// <param name="Warnings">Perché questa chiamata è rischiosa (FR-025).</param>
/// <param name="CanAlwaysAllow">Si può offrire "Consenti sempre".</param>
/// <param name="Target">Dove agisce, se lo strumento lo sa dire: serve ai lavori (FR-310).</param>
public sealed record ApprovalRequest(
    string RequestId,
    string ToolName,
    string DisplayName,
    string Summary,
    string Details,
    ToolRisk Risk,
    IReadOnlyList<string> Warnings,
    bool CanAlwaysAllow,
    ActionTarget? Target = null);

public enum UsageLevel
{
    Normal,
    Warning,
    Critical,
}

/// <summary>Il contesto occupato (FR-040): soglie al 75% e al 90%.</summary>
public sealed record ContextUsage(int UsedTokens, int ContextTokens)
{
    public const double WarningThreshold = 0.75;
    public const double CriticalThreshold = 0.90;

    public double Fraction => ContextTokens <= 0 ? 0 : Math.Clamp((double)UsedTokens / ContextTokens, 0, 1);

    public int Percent => (int)Math.Round(Fraction * 100);

    public UsageLevel Level => Fraction switch
    {
        >= CriticalThreshold => UsageLevel.Critical,
        >= WarningThreshold => UsageLevel.Warning,
        _ => UsageLevel.Normal,
    };
}

/// <summary>Una voce della conversazione, come la mostra l'interfaccia.</summary>
/// <param name="Kind">Chi parla.</param>
/// <param name="Text">Il testo; per uno strumento, i suoi argomenti.</param>
/// <param name="Title">Per uno strumento, il suo nome per il medico.</param>
/// <param name="CallId">Per uno strumento, l'identificatore della chiamata.</param>
/// <param name="Result">Per uno strumento, il risultato.</param>
/// <param name="IsError">Lo strumento è fallito o è stato rifiutato.</param>
public sealed record TranscriptItem(
    TranscriptKind Kind, string Text, string? Title = null, string? CallId = null, string? Result = null, bool IsError = false);

public enum TranscriptKind
{
    User,
    Assistant,
    Reasoning,
    Tool,
}
