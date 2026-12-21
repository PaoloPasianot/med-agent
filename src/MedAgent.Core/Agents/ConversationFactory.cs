using System.Text.Json;
using MedAgent.Core.Configuration;
using MedAgent.Core.Context;
using MedAgent.Core.Extensions;
using MedAgent.Core.Permissions;
using MedAgent.Core.Sessions;
using MedAgent.Core.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MedAgent.Core.Agents;

/// <summary>Come deve nascere una conversazione.</summary>
/// <param name="WorkingDirectory">La cartella di lavoro; se manca o è vuota, quella corrente.</param>
/// <param name="ExtraInstructions">Istruzioni aggiunte al prompt di sistema (le ricette).</param>
/// <param name="UseTools">Falso: nessuno strumento (FR-064).</param>
/// <param name="Temperature">La temperatura, se la ricetta la fissa.</param>
/// <param name="Persist">Falso: la conversazione non viene salvata (FR-054).</param>
/// <param name="Title">Il titolo; se manca, le prime parole del primo messaggio.</param>
/// <param name="FinishTool">
/// Lo strumento con cui il modello dice di aver finito. Con questo ogni risposta deve usare uno strumento: un
/// modello piccolo altrimenti racconta le azioni invece di farle. Vale finché la conversazione è aperta, non quando si riprende.
/// </param>
/// <param name="Model">Il modello da usare; se manca, quello della chat. Anche questo non vale quando si riprende.</param>
public sealed record ConversationRequest(
    string? WorkingDirectory = null,
    string? ExtraInstructions = null,
    bool UseTools = true,
    float? Temperature = null,
    bool Persist = true,
    string? Title = null,
    AIFunction? FinishTool = null,
    string? Model = null);

/// <summary>Crea e riprende le conversazioni.</summary>
public interface IConversationFactory
{
    Task<IConversation> CreateAsync(ConversationRequest? request = null, CancellationToken cancellationToken = default);

    /// <summary>Riprende una conversazione salvata; <c>null</c> se non esiste più.</summary>
    Task<IConversation?> ResumeAsync(string sessionId, CancellationToken cancellationToken = default);
}

/// <inheritdoc cref="IConversationFactory"/>
public sealed class ConversationFactory : IConversationFactory
{
    private const string SettingsKey = "medagent.conversazione";

    private readonly MedAgentOptions _options;
    private readonly AgentFactory _agents;
    private readonly SystemPromptBuilder _prompts;
    private readonly ExtensionManager _extensions;
    private readonly PermissionStore _permissions;
    private readonly ContextCompaction _compaction;
    private readonly IDocumentReader _reader;
    private readonly IChatClient _chatClient;
    private readonly ISessionStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly IReadOnlyList<IToolSource> _sources;

    public ConversationFactory(
        MedAgentOptions options,
        AgentFactory agents,
        SystemPromptBuilder prompts,
        ExtensionManager extensions,
        PermissionStore permissions,
        ContextCompaction compaction,
        IDocumentReader reader,
        IChatClient chatClient,
        ISessionStore store,
        TimeProvider? timeProvider = null,
        ILogger<ConversationFactory>? logger = null,
        IEnumerable<IToolSource>? toolSources = null)
    {
        _sources = [.. toolSources ?? []];
        _options = options;
        _agents = agents;
        _prompts = prompts;
        _extensions = extensions;
        _permissions = permissions;
        _compaction = compaction;
        _reader = reader;
        _chatClient = chatClient;
        _store = store;
        _time = timeProvider ?? TimeProvider.System;
        _logger = logger ?? NullLogger<ConversationFactory>.Instance;
    }

    public async Task<IConversation> CreateAsync(ConversationRequest? request = null, CancellationToken cancellationToken = default)
    {
        request ??= new ConversationRequest();
        var now = _time.GetLocalNow();
        var info = new SessionInfo(
            SessionStore.NewId(now), request.Title ?? "", now, now,
            Path.GetFullPath(string.IsNullOrWhiteSpace(request.WorkingDirectory) ? Environment.CurrentDirectory : request.WorkingDirectory), 0);
        var settings = new ConversationSettings(request.ExtraInstructions, request.UseTools, request.Temperature);
        return await BuildAsync(info, settings, state: null, request.Persist, request, cancellationToken);
    }

    public async Task<IConversation?> ResumeAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var record = await _store.LoadAsync(sessionId, cancellationToken);
        if (record is null)
        {
            return null;
        }

        using var state = JsonDocument.Parse(record.StateJson);
        return await BuildAsync(record.Info, settings: null, state.RootElement.Clone(), persist: true, request: null, cancellationToken);
    }

    private async Task<IConversation> BuildAsync(
        SessionInfo info, ConversationSettings? settings, JsonElement? state, bool persist, ConversationRequest? request, CancellationToken cancellationToken)
    {
        await _extensions.StartAsync(cancellationToken);

        // Per riprendere una sessione servono le sue impostazioni, che stanno nel suo stato:
        // si legge lo stato con un agente provvisorio senza strumenti.
        if (state is { } saved && settings is null)
        {
            var probe = _agents.Create([], "");
            var probed = await probe.Agent.DeserializeSessionAsync(saved, cancellationToken: cancellationToken);
            settings = probed.StateBag.TryGetValue<ConversationSettings>(SettingsKey, out var stored, CoreJsonContext.Default.Options) && stored is not null
                ? stored
                : new ConversationSettings(null, true, null);
        }

        settings ??= new ConversationSettings(null, true, null);
        var tools = new BuiltInTools(_options.Tools, _reader, () => info.WorkingDirectory);
        IReadOnlyList<AIFunction> functions = settings.UseTools
            ? [.. tools.Create(), .. _extensions.Tools, .. _sources.Where(s => s.IsEnabled).SelectMany(s => s.CreateTools())]
            : [];
        var notes = new Dictionary<string, string>(_extensions.Instructions, StringComparer.Ordinal);
        foreach (var source in _sources)
        {
            if ((source.IsEnabled ? source.Instructions : source.DisabledNote) is { Length: > 0 } note)
            {
                notes[source.Name] = note;
            }
        }

        var instructions = _prompts.Build(settings.UseTools ? notes : null);
        if (!string.IsNullOrWhiteSpace(settings.ExtraInstructions))
        {
            instructions += "\n\n" + settings.ExtraInstructions.Trim();
        }

        var handle = request?.FinishTool is { } finish
            ? _agents.Create([.. functions, finish], instructions, settings.Temperature, request.Model, alwaysUseTools: true)
            : _agents.Create(functions, instructions, settings.Temperature, request?.Model);
        AgentSession session = state is { } json
            ? await handle.Agent.DeserializeSessionAsync(json, cancellationToken: cancellationToken)
            : await handle.Agent.CreateSessionAsync(cancellationToken);
        session.StateBag.SetValue(SettingsKey, settings, CoreJsonContext.Default.Options);

        return new ConversationService(new ConversationContext(
            handle, session, info, tools, _permissions, _options, _compaction, _chatClient,
            persist ? _store : null, _time, _logger,
            settings.UseTools ? [.. _extensions.Failures] : []));
    }
}

/// <summary>Le scelte di una conversazione che devono sopravvivere al salvataggio.</summary>
internal sealed record ConversationSettings(string? ExtraInstructions, bool UseTools, float? Temperature);
