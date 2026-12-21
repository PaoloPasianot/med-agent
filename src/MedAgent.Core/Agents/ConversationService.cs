using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using MedAgent.Core.Configuration;
using MedAgent.Core.Context;
using MedAgent.Core.Diagnostics;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using MedAgent.Core.Sessions;
using MedAgent.Core.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace MedAgent.Core.Agents;

/// <summary>Una conversazione con l'agente.</summary>
public interface IConversation
{
    string SessionId { get; }

    string Title { get; }

    string WorkingDirectory { get; }

    /// <summary>Cambia il titolo della conversazione aperta: il prossimo salvataggio non deve rimettere quello di prima.</summary>
    void Rename(string title);

    /// <summary>La richiesta in attesa della risposta del medico, se c'è.</summary>
    ApprovalRequest? PendingApproval { get; }

    ContextUsage Usage { get; }

    /// <summary>La conversazione com'è salvata, per mostrarla.</summary>
    IReadOnlyList<TranscriptItem> GetTranscript();

    /// <summary>Le cose da fare com'è adesso l'elenco dell'agente (FR-223); vuoto se non ne tiene uno.</summary>
    IReadOnlyList<Tools.TodoItem> GetTodos();

    /// <summary>Manda un messaggio del medico; gli eventi arrivano man mano.</summary>
    IAsyncEnumerable<AgentEvent> SendAsync(string text, CancellationToken cancellationToken = default);

    /// <summary>Risponde alla richiesta in attesa e fa proseguire il turno (FR-022).</summary>
    IAsyncEnumerable<AgentEvent> ResolveApprovalAsync(ApprovalDecision decision, CancellationToken cancellationToken = default);

    /// <summary>Richiama il modello sull'ultimo messaggio, dopo una risposta vuota (FR-013).</summary>
    IAsyncEnumerable<AgentEvent> RetryAsync(CancellationToken cancellationToken = default);

    /// <summary>Fa riassumere la conversazione al modello (FR-042).</summary>
    IAsyncEnumerable<AgentEvent> SummarizeAsync(CancellationToken cancellationToken = default);

    /// <summary>Toglie l'ultima risposta e richiama il modello sulla stessa domanda (FR-204).</summary>
    IAsyncEnumerable<AgentEvent> RegenerateAsync(CancellationToken cancellationToken = default);

    /// <summary>Sostituisce l'ultimo messaggio del medico, e la sua risposta, con un testo nuovo (FR-205).</summary>
    IAsyncEnumerable<AgentEvent> EditLastAsync(string text, CancellationToken cancellationToken = default);
}

/// <summary>Quello che serve a una conversazione; lo prepara <see cref="ConversationFactory"/>.</summary>
internal sealed record ConversationContext(
    AgentHandle Handle,
    AgentSession Session,
    SessionInfo Info,
    BuiltInTools Tools,
    PermissionStore Permissions,
    MedAgentOptions Options,
    ContextCompaction Compaction,
    IChatClient ChatClient,
    ISessionStore? Store,
    TimeProvider Time,
    ILogger Logger,
    IReadOnlyList<string> ExtensionFailures);

/// <inheritdoc cref="IConversation"/>
public sealed class ConversationService : IConversation
{
    /// <summary>Quante richieste di fila l'agente può rifiutare da solo prima di fermarsi.</summary>
    private const int MaxAutomaticRejections = 5;
    private const int MaxTitleLength = 60;

    private readonly ConversationContext _context;
    private readonly AIAgent _agent;
    private readonly AgentSession _session;

    // Gli elenchi di cose da fare che l'agente sta scrivendo: valgono quando lo strumento ha finito,
    // anche se in mezzo c'è stata la conferma del medico.
    private readonly Dictionary<string, string> _todoWrites = new(StringComparer.Ordinal);
    private SessionInfo _info;
    private ToolApprovalRequestContent? _pending;
    private bool _compactionNoticed;
    private bool _failuresNoticed;

    internal ConversationService(ConversationContext context)
    {
        _context = context;
        _agent = context.Handle.Agent;
        _session = context.Session;
        _info = context.Info;
        Usage = new ContextUsage(context.Info.ContextTokens, context.Options.Model.ContextTokens);
    }

    public string SessionId => _info.Id;

    public string Title => _info.Title;

    public string WorkingDirectory => _info.WorkingDirectory;

    public void Rename(string title)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        _info = _info with { Title = title.Trim() };
    }

    public ApprovalRequest? PendingApproval { get; private set; }

    public ContextUsage Usage { get; private set; }

    public IReadOnlyList<TranscriptItem> GetTranscript() =>
        _session.TryGetInMemoryChatHistory(out var history) && history is not null ? Transcript.Build(history) : [];

    public IReadOnlyList<Tools.TodoItem> GetTodos() =>
        _session.TryGetInMemoryChatHistory(out var history) && history is not null ? Transcript.Todos(history) : [];

    public IAsyncEnumerable<AgentEvent> SendAsync(string text, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        if (_info.Title.Length == 0)
        {
            _info = _info with { Title = MakeTitle(text) };
        }

        // Data, ora e cartella in coda al messaggio: il modello le vede, l'interfaccia no (FR-014).
        var turnContext = new TextContent(SystemPromptBuilder.TurnContext(_context.Time.GetLocalNow(), _info.WorkingDirectory))
        {
            AdditionalProperties = new AdditionalPropertiesDictionary { [ToolMetadata.HiddenKey] = true },
        };
        return RunAsync([new ChatMessage(ChatRole.User, [new TextContent(text.Trim()), turnContext])], cancellationToken);
    }

    public IAsyncEnumerable<AgentEvent> ResolveApprovalAsync(ApprovalDecision decision, CancellationToken cancellationToken = default)
    {
        if (_pending is not { } request || PendingApproval is not { } described)
        {
            throw new InvalidOperationException("Non c'è nessuna richiesta in attesa.");
        }

        Log.ApprovalDecided(_context.Logger, described.ToolName, decision.ToString());
        var approved = decision != ApprovalDecision.Deny;
        if (decision == ApprovalDecision.AlwaysAllow && described.CanAlwaysAllow)
        {
            _context.Permissions.AlwaysAllow(described.ToolName);
        }

        var response = request.CreateResponse(approved, approved ? null : Texts.DeniedByUser);
        return RunAsync([new ChatMessage(ChatRole.User, [response])], cancellationToken);
    }

    public IAsyncEnumerable<AgentEvent> RetryAsync(CancellationToken cancellationToken = default) => RunAsync([], cancellationToken);

    public IAsyncEnumerable<AgentEvent> RegenerateAsync(CancellationToken cancellationToken = default)
    {
        RemoveFromLastUserMessage(includingMessage: false);
        return RunAsync([], cancellationToken);
    }

    public IAsyncEnumerable<AgentEvent> EditLastAsync(string text, CancellationToken cancellationToken = default)
    {
        if (RemoveFromLastUserMessage(includingMessage: true) == 0)
        {
            // Era il primo messaggio: il titolo si rifà dal testo nuovo.
            _info = _info with { Title = "" };
        }

        return SendAsync(text, cancellationToken);
    }

    public async IAsyncEnumerable<AgentEvent> SummarizeAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        foreach (var result in await SummarizeCoreAsync(cancellationToken))
        {
            yield return result;
        }
    }

    /// <summary>Il titolo di una conversazione dal suo primo messaggio.</summary>
    public static string MakeTitle(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var line = text.Trim().Split('\n', 2)[0].Trim();
        if (line.Length <= MaxTitleLength)
        {
            return line;
        }

        var cut = line.LastIndexOf(' ', MaxTitleLength);
        return line[..(cut > MaxTitleLength / 2 ? cut : MaxTitleLength)] + "…";
    }

    private async Task<IReadOnlyList<AgentEvent>> SummarizeCoreAsync(CancellationToken cancellationToken)
    {
        if (!_session.TryGetInMemoryChatHistory(out var history) || history is null || history.Count < 2)
        {
            return [new Notice(NoticeKind.Information, Texts.NothingToSummarize), new TurnCompleted(TurnOutcome.Completed)];
        }

        try
        {
            var summarized = await ContextCompaction.SummarizeAsync(_context.ChatClient, history, cancellationToken);
            Log.ContextCompacted(_context.Logger, history.Count, summarized.Count);
            _session.SetInMemoryChatHistory(summarized);
            Usage = Usage with { UsedTokens = 0 };
            await SaveAsync();
            return [new Notice(NoticeKind.Information, Texts.Summarized), new UsageUpdated(Usage), new TurnCompleted(TurnOutcome.Completed)];
        }
        catch (ModelException e)
        {
            return [new Notice(NoticeKind.Error, e.Message), new TurnCompleted(TurnOutcome.Failed)];
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return [new Notice(NoticeKind.Information, Texts.Cancelled), new TurnCompleted(TurnOutcome.Cancelled)];
        }
    }

    private async IAsyncEnumerable<AgentEvent> RunAsync(
        IReadOnlyList<ChatMessage> input, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        _pending = null;
        PendingApproval = null;
        RemoveApprovals(settledOnly: input.Any(message => message.Contents.OfType<ToolApprovalResponseContent>().Any()));

        // Un'estensione che non è partita: l'agente lavora senza, e il medico lo sa (FR-073).
        if (!_failuresNoticed && _context.ExtensionFailures.Count > 0)
        {
            _failuresNoticed = true;
            yield return new Notice(NoticeKind.Warning, Texts.ExtensionsFailed(_context.ExtensionFailures));
        }

        // Vicino alla soglia la prossima richiesta sarà compattata: il medico lo deve sapere (FR-041).
        if (!_compactionNoticed && Usage.Fraction >= _context.Options.Agent.CompactionThreshold)
        {
            _compactionNoticed = true;
            yield return new Notice(NoticeKind.Information, Texts.Compacted);
        }

        var next = input;
        var answered = false;
        var reasoned = false;
        var retriedAfterOverflow = false;

        // Il tempo del modello: l'orologio si ferma mentre lavora uno strumento o si aspetta il medico.
        long outputTokens = 0;
        var modelTime = TimeSpan.Zero;
        for (var rejections = 0; ; rejections++)
        {
            ChatFinishReason? finish = null;
            ToolApprovalRequestContent? request = null;
            ModelException? failure = null;
            var cancelled = false;
            var modelStarted = Stopwatch.GetTimestamp();

            var updates = _agent.RunStreamingAsync(next, _session, cancellationToken: cancellationToken).GetAsyncEnumerator(cancellationToken);
            try
            {
                while (true)
                {
                    AgentResponseUpdate update;
                    try
                    {
                        if (!await updates.MoveNextAsync())
                        {
                            break;
                        }

                        update = updates.Current;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        cancelled = true;
                        break;
                    }
                    catch (ModelException e)
                    {
                        failure = e;
                        break;
                    }

                    finish = update.FinishReason ?? finish;
                    foreach (var content in update.Contents)
                    {
                        switch (content)
                        {
                            case TextContent { Text.Length: > 0 } text:
                                answered = true;
                                yield return new TextDelta(text.Text);
                                break;
                            case TextReasoningContent { Text.Length: > 0 } reasoning:
                                reasoned = true;
                                yield return new ReasoningDelta(reasoning.Text);
                                break;
                            case FunctionCallContent call:
                                modelTime += Stopwatch.GetElapsedTime(modelStarted);
                                modelStarted = Stopwatch.GetTimestamp();
                                if (call.Name == Tools.TodoList.WriteTool)
                                {
                                    _todoWrites[call.CallId] = Transcript.Argument(call, Tools.TodoList.ContentArgument);
                                }

                                yield return new ToolStarted(call.CallId, call.Name, Texts.ToolDisplayName(call.Name), Transcript.DescribeArguments(call));
                                break;
                            case FunctionResultContent result:
                                // La risposta che conta è quella scritta dopo l'ultimo strumento.
                                answered = false;
                                modelStarted = Stopwatch.GetTimestamp();
                                var output = Transcript.ResultText(result);
                                yield return new ToolCompleted(result.CallId, output, Transcript.IsError(output));
                                if (_todoWrites.Remove(result.CallId, out var todo) && !Transcript.IsError(output))
                                {
                                    yield return new TodoUpdated(Tools.TodoList.Parse(todo));
                                }

                                break;
                            case ToolApprovalRequestContent approval:
                                request = approval;
                                break;
                            case UsageContent usage:
                                var used = usage.Details.TotalTokenCount
                                    ?? (usage.Details.InputTokenCount ?? 0) + (usage.Details.OutputTokenCount ?? 0);
                                Usage = Usage with { UsedTokens = (int)Math.Min(used, int.MaxValue) };
                                outputTokens += usage.Details.OutputTokenCount ?? 0;
                                break;
                        }
                    }
                }
            }
            finally
            {
                await updates.DisposeAsync();
            }

            if (request is null)
            {
                modelTime += Stopwatch.GetElapsedTime(modelStarted);
            }

            if (cancelled)
            {
                await SaveAsync();
                yield return new Notice(NoticeKind.Information, Texts.Cancelled);
                yield return new TurnCompleted(TurnOutcome.Cancelled);
                yield break;
            }

            if (failure is { Kind: ModelErrorKind.ContextExceeded } && !retriedAfterOverflow)
            {
                // Si fa spazio e si riprova una volta sola (FR-043).
                retriedAfterOverflow = true;
                await ShrinkHistoryAsync(cancellationToken);
                yield return new Notice(NoticeKind.Warning, Texts.Compacted);
                continue;
            }

            if (failure is not null)
            {
                await SaveAsync();
                yield return new Notice(NoticeKind.Error, failure.Message);
                yield return new TurnCompleted(TurnOutcome.Failed);
                yield break;
            }

            if (request is not null)
            {
                var call = request.ToolCall as FunctionCallContent;
                var refusal = AutomaticRefusal(call);
                if (refusal is not null && rejections < MaxAutomaticRejections)
                {
                    RemoveApprovals(settledOnly: true);
                    next = [new ChatMessage(ChatRole.User, [request.CreateResponse(false, refusal)])];
                    continue;
                }

                _pending = request;
                PendingApproval = Describe(request, call);
                await SaveAsync();
                yield return new ApprovalRequested(PendingApproval);
                yield return new TurnCompleted(TurnOutcome.AwaitingApproval);
                yield break;
            }

            yield return new UsageUpdated(Usage);
            var outcome = TurnOutcome.Completed;
            if (finish == ChatFinishReason.ToolCalls)
            {
                yield return new Notice(NoticeKind.Warning, Texts.IterationLimitReached);
            }
            else if (!answered)
            {
                outcome = TurnOutcome.NoAnswer;
                yield return new Notice(NoticeKind.Warning, reasoned ? Texts.ReasoningOnlyResponse : Texts.EmptyResponse);
            }
            else if (finish == ChatFinishReason.Length)
            {
                yield return new Notice(NoticeKind.Warning, Texts.ResponseTruncated);
            }

            await SaveAsync();
            if (outputTokens > 0)
            {
                yield return new TurnMeasured(new TurnStatistics((int)Math.Min(outputTokens, int.MaxValue), modelTime));
            }

            yield return new TurnCompleted(outcome);
            yield break;
        }
    }

    /// <summary>
    /// Toglie dalla conversazione le richieste di conferma già risolte, con le loro risposte: lo strumento e il
    /// suo risultato restano. Serve perché Agent Framework accetta ogni risposta una volta sola: al giro dopo la
    /// scarta, la richiesta resta senza risposta e la seconda conferma di uno stesso turno fallirebbe. Se il medico
    /// scrive altro invece di rispondere (o riprende una conversazione rimasta lì) cadono anche quelle in sospeso.
    /// </summary>
    private void RemoveApprovals(bool settledOnly)
    {
        if (!_session.TryGetInMemoryChatHistory(out var history) || history is null)
        {
            return;
        }

        var settled = history.SelectMany(message => message.Contents).OfType<FunctionResultContent>().Select(result => result.CallId)
            .ToHashSet(StringComparer.Ordinal);
        bool IsOver(AIContent content) => content switch
        {
            ToolApprovalRequestContent request => !settledOnly || settled.Contains(request.ToolCall.CallId),
            ToolApprovalResponseContent response => !settledOnly || settled.Contains(response.ToolCall.CallId),
            _ => false,
        };
        if (!history.Any(message => message.Contents.Any(IsOver)))
        {
            return;
        }

        List<ChatMessage> kept = [];
        foreach (var message in history)
        {
            if (!message.Contents.Any(IsOver))
            {
                kept.Add(message);
                continue;
            }

            var copy = message.Clone();
            copy.Contents = [.. message.Contents.Where(content => !IsOver(content))];
            if (copy.Contents.Count > 0)
            {
                kept.Add(copy);
            }
        }

        _session.SetInMemoryChatHistory(kept);
    }

    /// <summary>Toglie dalla conversazione quello che segue l'ultimo messaggio scritto dal medico (e, se
    /// richiesto, anche quel messaggio). Restituisce quanti messaggi restano, o -1 se non c'era niente da togliere.</summary>
    private int RemoveFromLastUserMessage(bool includingMessage)
    {
        _pending = null;
        PendingApproval = null;
        if (!_session.TryGetInMemoryChatHistory(out var history) || history is null)
        {
            return -1;
        }

        // Un messaggio del medico ha del testo da mostrare; le risposte alle conferme no.
        var index = history.FindLastIndex(message => message.Role == ChatRole.User
            && message.Contents.OfType<TextContent>().Any(text => !ToolMetadata.IsHidden(text) && text.Text.Length > 0));
        if (index < 0)
        {
            return -1;
        }

        var keep = includingMessage ? index : index + 1;
        history.RemoveRange(keep, history.Count - keep);
        _session.SetInMemoryChatHistory(history);
        return keep;
    }

    /// <summary>Le richieste a cui non serve il medico: argomenti illeggibili (FR-003), strumento bloccato con "Mai"
    /// (FR-023), azione che si sa già impossibile.</summary>
    private string? AutomaticRefusal(FunctionCallContent? call) => call switch
    {
        null => Texts.DeniedByRule,
        { Exception: { } invalid } => invalid.Message,
        _ when _context.Permissions.IsNeverAllowed(call.Name) => Texts.DeniedByRule,
        _ => Target(call)?.Refusal,
    };

    /// <summary>Dove agisce la chiamata, se lo strumento lo sa dire (FR-310).</summary>
    private ActionTarget? Target(FunctionCallContent? call) =>
        call is not null && _context.Handle.Targeters.TryGetValue(call.Name, out var target)
            ? target(call.Arguments ?? new Dictionary<string, object?>())
            : null;

    private ApprovalRequest Describe(ToolApprovalRequestContent request, FunctionCallContent? call)
    {
        var name = call?.Name ?? "";
        var risk = _context.Handle.Risks.GetValueOrDefault(name, ToolRisk.Write);
        IReadOnlyList<string> warnings = [];
        var summary = call is null ? "" : Transcript.DescribeArguments(call);
        var details = "";
        switch (name)
        {
            case BuiltInTools.Shell:
                warnings = CommandRiskAnalyzer.Analyze(summary);
                break;
            case BuiltInTools.WriteFile:
                // Il percorso risolto, e se il file c'è già: è quello che verrà scritto (FR-032).
                var path = _context.Tools.ResolvePath(summary);
                summary = File.Exists(path) ? path + " (esiste già: verrà sostituito)" : path;
                details = Transcript.Argument(call!, "content");
                break;
            default:
                // Uno strumento che sa dire in parole che cosa farà (il controllo del desktop).
                if (call is not null && _context.Handle.Describers.TryGetValue(name, out var describe))
                {
                    details = summary;
                    summary = describe(call.Arguments ?? new Dictionary<string, object?>());
                }

                break;
        }

        return new ApprovalRequest(
            request.RequestId, name, Texts.ToolDisplayName(name), summary, details, risk, warnings,
            PermissionPolicy.CanAlwaysAllow(risk, warnings),
            Target(call));
    }

    private async Task ShrinkHistoryAsync(CancellationToken cancellationToken)
    {
        if (_session.TryGetInMemoryChatHistory(out var history) && history is { Count: > 0 })
        {
            var smaller = await _context.Compaction.ShrinkAsync(history, cancellationToken);
            Log.ContextCompacted(_context.Logger, history.Count, smaller.Count);
            _session.SetInMemoryChatHistory(smaller);
        }
    }

    /// <summary>Salva dopo ogni turno, anche interrotto (FR-050). Non si annulla: il salvataggio deve finire.</summary>
    private async Task SaveAsync()
    {
        if (_context.Store is null)
        {
            return;
        }

        _info = _info with { Updated = _context.Time.GetLocalNow(), ContextTokens = Usage.UsedTokens };
        JsonElement state = await _agent.SerializeSessionAsync(_session);
        await _context.Store.SaveAsync(new SessionRecord(_info, state.GetRawText()));
        Log.SessionOperation(_context.Logger, _info.Id, "salvata");
    }
}
