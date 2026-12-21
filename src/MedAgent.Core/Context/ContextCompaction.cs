// Le strategie di compattazione di Agent Framework sono marcate sperimentali (MAAI001): le usiamo
// solo da questo file, così un cambio dell'API tocca un punto solo (plan.md §2 e §8).
#pragma warning disable MAAI001

using System.Runtime.CompilerServices;
using MedAgent.Core.Configuration;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Context;

/// <summary>Fa spazio nel contesto (FR-041 … FR-043).</summary>
public sealed class ContextCompaction
{
    private const string SummaryPrompt = """
        Riassumi in italiano la conversazione qui sopra tra un medico e il suo assistente.
        Riporta: cosa ha chiesto il medico, quali documenti sono stati letti e i dati importanti che contengono
        (nomi, valori, date, esattamente come scritti), cosa è stato fatto e cosa resta da fare.
        Non aggiungere nulla che non sia nella conversazione. Scrivi solo il riassunto.
        """;

    private readonly ModelOptions _model;
    private readonly AgentOptions _agent;

    public ContextCompaction(ModelOptions model, AgentOptions agent)
    {
        _model = model;
        _agent = agent;
    }

    /// <summary>
    /// Il client del modello da dare all'agente: a ogni richiesta, anche in mezzo a un turno che usa molti
    /// strumenti, se la conversazione supera la soglia ne manda una più corta, senza chiamare il modello
    /// per accorciarla. La conversazione salvata resta intera: cambia solo ciò che vede il modello.
    /// </summary>
    public IChatClient Wrap(IChatClient client) => new CompactingChatClient(client, CreateStrategy(
        _model.ContextTokens - _model.MaxOutputTokens, Math.Min(0.5, _agent.CompactionThreshold), _agent.CompactionThreshold));

    /// <summary>Riduce la conversazione salvata, dopo che il motore ha risposto "contesto superato" (FR-043).</summary>
    public async Task<List<ChatMessage>> ShrinkAsync(IEnumerable<ChatMessage> messages, CancellationToken cancellationToken)
    {
        // Metà dello spazio: l'errore dice che la stima dei token era troppo ottimista.
        var strategy = CreateStrategy(Math.Max(1024, _model.ContextTokens / 2) - Math.Min(_model.MaxOutputTokens, _model.ContextTokens / 8), 0.3, 0.5);
        return [.. await CompactionProvider.CompactAsync(strategy, messages, cancellationToken: cancellationToken)];
    }

    /// <summary>Il modello riassume la conversazione; il riassunto prende il posto dei messaggi (FR-042).</summary>
    public static async Task<List<ChatMessage>> SummarizeAsync(
        IChatClient chatClient, IEnumerable<ChatMessage> messages, CancellationToken cancellationToken)
    {
        var strategy = new SummarizationCompactionStrategy(chatClient, CompactionTriggers.Always, minimumPreservedGroups: 0, SummaryPrompt);
        return [.. await CompactionProvider.CompactAsync(strategy, messages, cancellationToken: cancellationToken)];
    }

    private sealed class CompactingChatClient(IChatClient inner, CompactionStrategy strategy) : DelegatingChatClient(inner)
    {
        public override async Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            await base.GetResponseAsync(await CompactionProvider.CompactAsync(strategy, messages, cancellationToken: cancellationToken), options, cancellationToken);

        public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            var sent = await CompactionProvider.CompactAsync(strategy, messages, cancellationToken: cancellationToken);
            await foreach (var update in base.GetStreamingResponseAsync(sent, options, cancellationToken))
            {
                yield return update;
            }
        }
    }

    private static OldContentStrategy CreateStrategy(int inputTokens, double results, double turns) => new((int)(inputTokens * results), (int)(inputTokens * turns));
}
