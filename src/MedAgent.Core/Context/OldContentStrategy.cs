// Le strategie di compattazione di Agent Framework sono marcate sperimentali (MAAI001).
#pragma warning disable MAAI001

using MedAgent.Core.Agents;
using MedAgent.Core.Tools;
using Microsoft.Agents.AI.Compaction;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace MedAgent.Core.Context;

/// <summary>
/// Toglie dal contesto quello che serve meno (FR-041): prima i risultati vecchi degli strumenti, poi i turni
/// vecchi; mai l'ultima richiesta del medico. Le chiamate restano chiamate, con il risultato accorciato: la
/// strategia del framework le riscrive come testo del modello, e un modello piccolo si mette a imitare quel
/// testo invece di usare gli strumenti. Non chiama il modello e non tocca la conversazione salvata.
/// </summary>
internal sealed class OldContentStrategy : CompactionStrategy
{
    /// <summary>Gli ultimi gruppi di messaggi restano come sono.</summary>
    private const int Kept = 4;
    private const int KeptChars = 300;

    private readonly CompactionTrigger _resultsFit;
    private readonly CompactionTrigger _turnsFit;

    public OldContentStrategy(int resultTokens, int turnTokens)
        : base(CompactionTriggers.Always)
    {
        _resultsFit = CompactionTriggers.TokensBelow(resultTokens);
        _turnsFit = CompactionTriggers.TokensBelow(turnTokens);
    }

    protected override ValueTask<bool> CompactCoreAsync(CompactionMessageIndex index, ILogger logger, CancellationToken cancellationToken)
    {
        var changed = RemoveOldNumbers(index, out var current);
        changed |= ShortenResults(index, current, (screen, later) => screen is { } header && later.Contains(header));   // c'è una vista più nuova
        changed |= ShortenResults(index, current, (_, _) => true);
        changed |= RemoveGroups(index, _resultsFit, group => group.Kind == CompactionGroupKind.ToolCall && !Results(group).Any(result => current.Contains(result.CallId)));
        changed |= RemoveGroups(index, _turnsFit, group => group.Kind != CompactionGroupKind.System);
        return ValueTask.FromResult(changed);
    }

    /// <summary>
    /// I numeri dei controlli valgono solo nell'ultima vista del browser e nell'ultima del desktop: in quelle
    /// di prima si tolgono, così il modello non ne usa uno che adesso è un altro controllo. In
    /// <paramref name="current"/> tornano le chiamate che hanno mostrato quelle due viste.
    /// </summary>
    private static bool RemoveOldNumbers(CompactionMessageIndex index, out HashSet<string> current)
    {
        var changed = false;
        var latest = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<ScreenKind>();
        for (var i = index.Groups.Count - 1; i >= 0; i--)
        {
            changed |= Rewrite(index, i, (callId, text) =>
            {
                if (ToolOutput.FindScreen(text) is not { } screen)
                {
                    return text;
                }

                if (seen.Add(screen.Kind))
                {
                    latest.Add(callId);
                }

                return latest.Contains(callId) ? text : ToolOutput.RemoveNumbers(text, screen);
            });
        }

        current = latest;
        return changed;
    }

    private bool ShortenResults(CompactionMessageIndex index, HashSet<string> current, Func<string?, HashSet<string>, bool> isOld)
    {
        if (_resultsFit(index))
        {
            return false;
        }

        // Le viste più nuove di ogni gruppo.
        var later = new HashSet<string>[index.Groups.Count];
        var headers = new HashSet<string>(StringComparer.Ordinal);
        for (var i = index.Groups.Count - 1; i >= 0; i--)
        {
            later[i] = new HashSet<string>(headers, StringComparer.Ordinal);
            headers.UnionWith(Results(index.Groups[i]).Select(result => ToolOutput.FindScreen(Transcript.ResultText(result))?.Header).OfType<string>());
        }

        var changed = false;
        for (var i = 0; i < index.Groups.Count - 2 && !_resultsFit(index); i++)
        {
            changed |= Rewrite(index, i, (callId, text) =>
            {
                var screen = ToolOutput.FindScreen(text);
                return current.Contains(callId) || !isOld(screen?.Header, later[i]) ? text
                    : screen is { } found ? text[..(found.Start + found.Header.Length)] + "\n(tolta per fare spazio: conta la vista più nuova)"
                    : text.Length > KeptChars * 2 ? text[..KeptChars] + "…\n(il resto è stato tolto per fare spazio)"
                    : text;
            });
        }

        return changed;
    }

    private static bool RemoveGroups(CompactionMessageIndex index, CompactionTrigger fits, Func<CompactionMessageGroup, bool> canGo)
    {
        var changed = false;
        var request = index.Groups.LastOrDefault(group => !group.IsExcluded && group.Kind == CompactionGroupKind.User
            && group.Messages.SelectMany(message => message.Contents).OfType<TextContent>().Any(text => text.Text.Length > 0));
        for (var i = 0; i < index.Groups.Count - Kept && !fits(index); i++)
        {
            var group = index.Groups[i];
            if (!group.IsExcluded && group != request && canGo(group))
            {
                group.IsExcluded = true;
                changed = true;
            }
        }

        return changed;
    }

    private static IEnumerable<FunctionResultContent> Results(CompactionMessageGroup group) =>
        group.IsExcluded || group.Kind != CompactionGroupKind.ToolCall ? []
            : group.Messages.SelectMany(message => message.Contents).OfType<FunctionResultContent>();

    /// <summary>Cambia i risultati di un gruppo. Non l'ultimo: da lì l'indice riconosce i messaggi nuovi.</summary>
    private static bool Rewrite(CompactionMessageIndex index, int position, Func<string, string, string> change)
    {
        var group = index.Groups[position];
        var results = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var result in Results(group).Reverse())
        {
            var text = Transcript.ResultText(result);
            if (change(result.CallId, text) is var after && after != text)
            {
                results[result.CallId] = after;
            }
        }

        if (results.Count == 0 || position == index.Groups.Count - 1)
        {
            return false;
        }

        var messages = group.Messages.Select(message =>
        {
            var copy = message.Clone();
            copy.Contents = [.. message.Contents.Select(content =>
                content is FunctionResultContent result && results.TryGetValue(result.CallId, out var text) ? new FunctionResultContent(result.CallId, text) : content)];
            return copy;
        }).ToList();
        index.Groups.RemoveAt(position);
        index.InsertGroup(position, group.Kind, messages, group.TurnIndex);
        return true;
    }
}
