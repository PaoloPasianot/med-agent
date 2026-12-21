// PersistPartialMessagesOnCancellation è marcata sperimentale (MAAI001): è ciò che tiene nella
// conversazione il testo già scritto quando il medico preme Stop (FR-012).
#pragma warning disable MAAI001

using System.Diagnostics;
using MedAgent.Core.Configuration;
using MedAgent.Core.Context;
using MedAgent.Core.Diagnostics;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MedAgent.Core.Agents;

/// <summary>L'agente e il rischio di ciascuno dei suoi strumenti.</summary>
public sealed record AgentHandle(
    AIAgent Agent,
    IReadOnlyDictionary<string, ToolRisk> Risks,
    IReadOnlyDictionary<string, Func<IDictionary<string, object?>, string>> Describers,
    IReadOnlyDictionary<string, Func<IDictionary<string, object?>, ActionTarget?>> Targeters);

/// <summary>
/// Costruisce l'agente con Microsoft Agent Framework: <see cref="ChatClientAgent"/> sopra il client
/// del modello locale, con l'approvazione degli strumenti e la compattazione (FR-010, FR-011).
/// </summary>
public sealed class AgentFactory
{
    private readonly MedAgentOptions _options;
    private readonly IChatClient _chatClient;
    private readonly PermissionPolicy _policy;
    private readonly ContextCompaction _compaction;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger _logger;

    public AgentFactory(
        MedAgentOptions options, IChatClient chatClient, PermissionPolicy policy, ContextCompaction compaction, ILoggerFactory? loggerFactory = null)
    {
        _options = options;
        _chatClient = chatClient;
        _policy = policy;
        _compaction = compaction;
        _loggerFactory = loggerFactory ?? NullLoggerFactory.Instance;
        _logger = _loggerFactory.CreateLogger<AgentFactory>();
    }

    /// <summary>Costruisce l'agente. Con <paramref name="alwaysUseTools"/> ogni risposta è una chiamata a uno strumento, mai solo testo.</summary>
    public AgentHandle Create(IReadOnlyList<AIFunction> tools, string instructions, float? temperature = null, string? modelId = null, bool alwaysUseTools = false)
    {
        var targeters = tools.Select(tool => (tool.Name, Target: ToolMetadata.GetTargeter(tool))).Where(t => t.Target is not null)
            .ToDictionary(t => t.Name, t => t.Target!, StringComparer.Ordinal);
        var model = _compaction.Wrap(_chatClient);
        if (targeters.Count > 0)
        {
            model = new OneStepChatClient(model, targeters.Keys.ToHashSet(StringComparer.Ordinal));
        }

        if (alwaysUseTools)
        {
            // Sta sotto il ciclo degli strumenti, che dopo il primo giro toglierebbe l'obbligo.
            model = model.AsBuilder().ConfigureOptions(options => (options.ToolMode, options.AllowMultipleToolCalls) = (ChatToolMode.RequireAny, false)).Build();
        }

        var risks = tools.ToDictionary(tool => tool.Name, ToolMetadata.GetRisk, StringComparer.Ordinal);
        var inner = new ChatClientAgent(
            model,
            new ChatClientAgentOptions
            {
                Name = "MedAgent",
                ChatOptions = new ChatOptions
                {
                    Instructions = instructions,
                    Temperature = temperature,
                    ModelId = modelId,
                    Tools = _policy.Apply(tools),
                },
                PersistPartialMessagesOnCancellation = true,
            },
            _loggerFactory);

        var invoker = inner.GetService<FunctionInvokingChatClient>()
            ?? throw new InvalidOperationException("L'agente non ha il ciclo degli strumenti.");
        invoker.MaximumIterationsPerRequest = _options.Agent.MaxToolIterations;
        invoker.AllowConcurrentInvocation = false;   // uno strumento alla volta (FR-011)
        invoker.IncludeDetailedErrors = true;        // il modello sa perché uno strumento è fallito

        var agent = inner.AsBuilder()
            .Use(InvokeToolAsync)
            .UseToolApproval(new ToolApprovalAgentOptions { AutoApprovalRules = [_policy.CreateAutoApprovalRule(risks)] })
            .Build();
        var describers = tools.Select(tool => (tool.Name, Describe: ToolMetadata.GetDescriber(tool))).Where(t => t.Describe is not null)
            .ToDictionary(t => t.Name, t => t.Describe!, StringComparer.Ordinal);
        return new AgentHandle(agent, risks, describers, targeters);
    }

    /// <summary>Passa da qui ogni esecuzione di uno strumento: argomenti non validi tornano al modello
    /// come errore (FR-003) e nei log va solo il nome con la durata (FR-082).</summary>
    private async ValueTask<object?> InvokeToolAsync(
        AIAgent agent,
        FunctionInvocationContext context,
        Func<FunctionInvocationContext, CancellationToken, ValueTask<object?>> next,
        CancellationToken cancellationToken)
    {
        if (context.CallContent.Exception is { } invalid)
        {
            Log.ToolInvoked(_logger, context.Function.Name, "argomenti non validi", 0);
            return "Errore: " + invalid.Message;
        }

        var started = Stopwatch.GetTimestamp();
        var outcome = "errore";
        try
        {
            var result = await next(context, cancellationToken);
            outcome = "ok";
            return result;
        }
        catch (OperationCanceledException)
        {
            outcome = "annullato";
            throw;
        }
        finally
        {
            Log.ToolInvoked(_logger, context.Function.Name, outcome, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }
}
