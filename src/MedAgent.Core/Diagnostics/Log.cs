using Microsoft.Extensions.Logging;

namespace MedAgent.Core.Diagnostics;

/// <summary>
/// I messaggi di log dell'agente. Contengono solo eventi e numeri: mai il testo dei messaggi, gli
/// argomenti o i risultati degli strumenti (FR-082).
/// </summary>
internal static partial class Log
{
    [LoggerMessage(1, LogLevel.Information, "Richiesta al modello {ModelId}: {MessageCount} messaggi, {ToolCount} strumenti")]
    public static partial void ModelRequest(ILogger logger, string modelId, int messageCount, int toolCount);

    [LoggerMessage(2, LogLevel.Warning, "Il modello non risponde (tentativo {Attempt} di {MaxAttempts}): {Reason}")]
    public static partial void ModelRetry(ILogger logger, int attempt, int maxAttempts, string reason);

    [LoggerMessage(3, LogLevel.Error, "Errore del modello: {Kind}")]
    public static partial void ModelError(ILogger logger, string kind);

    [LoggerMessage(4, LogLevel.Information, "Strumento {ToolName}: {Outcome} in {ElapsedMs} ms")]
    public static partial void ToolInvoked(ILogger logger, string toolName, string outcome, long elapsedMs);

    [LoggerMessage(5, LogLevel.Information, "Conferma per {ToolName}: {Decision}")]
    public static partial void ApprovalDecided(ILogger logger, string toolName, string decision);

    [LoggerMessage(6, LogLevel.Warning, "Il file dei permessi era illeggibile: messo da parte come {Backup}")]
    public static partial void PermissionsCorrupted(ILogger logger, string backup);

    [LoggerMessage(7, LogLevel.Information, "Sessione {SessionId}: {Operation}")]
    public static partial void SessionOperation(ILogger logger, string sessionId, string operation);

    [LoggerMessage(8, LogLevel.Warning, "L'estensione {Extension} non è partita: {Reason}")]
    public static partial void ExtensionFailed(ILogger logger, string extension, string reason);

    [LoggerMessage(9, LogLevel.Information, "Estensione {Extension}: {ToolCount} strumenti")]
    public static partial void ExtensionStarted(ILogger logger, string extension, int toolCount);

    [LoggerMessage(10, LogLevel.Information, "Motore: {State}")]
    public static partial void EngineState(ILogger logger, string state);

    [LoggerMessage(11, LogLevel.Information, "Contesto compattato: da {Before} a {After} messaggi")]
    public static partial void ContextCompacted(ILogger logger, int before, int after);

    [LoggerMessage(12, LogLevel.Warning, "L'estensione {Extension} non può impostare la variabile {Variable}")]
    public static partial void EnvironmentVariableBlocked(ILogger logger, string extension, string variable);

    [LoggerMessage(13, LogLevel.Warning, "Schede: un documento non è stato letto ({Reason})")]
    public static partial void RecordFailed(ILogger logger, string reason);

    [LoggerMessage(14, LogLevel.Information, "Lavoro {WorkId}: avviato")]
    public static partial void WorkStarted(ILogger logger, string workId);

    [LoggerMessage(15, LogLevel.Information, "Lavoro {WorkId}: {State}")]
    public static partial void WorkEnded(ILogger logger, string workId, Works.WorkRunState state);
}
