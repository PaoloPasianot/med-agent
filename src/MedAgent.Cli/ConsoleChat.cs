using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using Microsoft.Extensions.DependencyInjection;

namespace MedAgent.Cli;

/// <summary>Una conversazione nel terminale: la risposta man mano, le conferme da tastiera (FR-090).</summary>
internal sealed class ConsoleChat
{
    private const string Dim = "\u001b[2m";
    private const string Reset = "\u001b[0m";

    private readonly IServiceProvider _services;
    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly TextWriter _error;
    private readonly IInterrupt _interrupt;
    private readonly bool _showReasoning;
    private readonly bool _color;

    public ConsoleChat(IServiceProvider services, TextReader input, TextWriter output, TextWriter error, IInterrupt interrupt)
    {
        _services = services;
        _input = input;
        _output = output;
        _error = error;
        _interrupt = interrupt;
        // La variabile del pacchetto: MEDAGENT_PENSIERO=no nasconde il ragionamento.
        _showReasoning = !string.Equals(Environment.GetEnvironmentVariable("MEDAGENT_PENSIERO"), "no", StringComparison.OrdinalIgnoreCase);
        _color = ReferenceEquals(output, Console.Out) && !Console.IsOutputRedirected;
    }

    /// <summary>La chat: una riga alla volta fino a <c>/esci</c> o alla fine dell'ingresso.</summary>
    public async Task<int> RunAsync(string? resumeId, IConversation? conversation, bool greet, CancellationToken cancellation)
    {
        if (!await EnsureModelAsync(cancellation))
        {
            return 1;
        }

        var factory = _services.GetRequiredService<IConversationFactory>();
        if (resumeId is not null)
        {
            conversation = await factory.ResumeAsync(resumeId, cancellation);
            if (conversation is null)
            {
                await _error.WriteLineAsync($"La conversazione \"{resumeId}\" non esiste.");
                return 1;
            }

            foreach (var item in conversation.GetTranscript().Where(i => i.Kind is TranscriptKind.User or TranscriptKind.Assistant))
            {
                await _output.WriteLineAsync((item.Kind == TranscriptKind.User ? "> " : "") + item.Text);
            }
        }

        conversation ??= await factory.CreateAsync(cancellationToken: cancellation);
        if (greet)
        {
            await _output.WriteLineAsync("MedAgent. Scrivi una domanda; /esci per uscire, /nuova, /riassumi, /modo. Ctrl+C ferma la risposta.");
        }

        while (true)
        {
            await _output.WriteAsync("> ");
            var line = (await _input.ReadLineAsync(cancellation))?.Trim();
            switch (line)
            {
                case null or "/esci" or "/exit":
                    return 0;
                case "":
                    continue;
                case "/nuova":
                    conversation = await factory.CreateAsync(cancellationToken: cancellation);
                    await _output.WriteLineAsync("Nuova conversazione.");
                    continue;
                case "/riassumi":
                    await RunTurnAsync(conversation, c => conversation.SummarizeAsync(c));
                    continue;
                case "/modo":
                    conversation = await ToggleModeAsync(factory, cancellation);
                    continue;
                case ['/', ..]:
                    await _output.WriteLineAsync("Comandi: /esci, /nuova, /riassumi, /modo.");
                    continue;
                default:
                    var outcome = await RunTurnAsync(conversation, c => conversation.SendAsync(line, c));
                    if (outcome == TurnOutcome.NoAnswer && await AskAsync("Riprovo? [s/n] ") == "s")
                    {
                        await RunTurnAsync(conversation, c => conversation.RetryAsync(c));
                    }

                    continue;
            }
        }
    }

    /// <summary>Una domanda sola, poi il programma finisce.</summary>
    public async Task<int> RunOnceAsync(IConversation conversation, string text, CancellationToken cancellation)
    {
        if (!await EnsureModelAsync(cancellation))
        {
            return 1;
        }

        var outcome = await RunTurnAsync(conversation, c => conversation.SendAsync(text, c));
        return outcome is TurnOutcome.Completed ? 0 : 1;
    }

    /// <summary>Un turno fino alla fine, comprese le conferme che servono lungo la strada.</summary>
    private async Task<TurnOutcome> RunTurnAsync(IConversation conversation, Func<CancellationToken, IAsyncEnumerable<AgentEvent>> start)
    {
        var next = start;
        while (true)
        {
            var outcome = TurnOutcome.Completed;
            var writing = Writing.Nothing;
            using (var turn = _interrupt.BeginTurn())
            {
                try
                {
                    await foreach (var item in next(turn.Token))
                    {
                        writing = await RenderAsync(item, writing);
                        if (item is TurnCompleted completed)
                        {
                            outcome = completed.Outcome;
                        }
                    }
                }
                finally
                {
                    _interrupt.EndTurn();
                }
            }

            if (outcome != TurnOutcome.AwaitingApproval || conversation.PendingApproval is not { } request)
            {
                return outcome;
            }

            var decision = await AskApprovalAsync(request);
            next = c => conversation.ResolveApprovalAsync(decision, c);
        }
    }

    private async Task<Writing> RenderAsync(AgentEvent item, Writing writing)
    {
        async Task<Writing> SwitchAsync(Writing to)
        {
            if (writing != to && writing != Writing.Nothing)
            {
                await _output.WriteLineAsync(writing == Writing.Reasoning && _color ? Reset : "");
            }

            return to;
        }

        switch (item)
        {
            case ReasoningDelta reasoning when _showReasoning:
                if (writing != Writing.Reasoning)
                {
                    await SwitchAsync(Writing.Reasoning);
                    await _output.WriteAsync((_color ? Dim : "") + "Ragionamento: ");
                }

                await _output.WriteAsync(reasoning.Text);
                return Writing.Reasoning;
            case TextDelta text:
                await SwitchAsync(Writing.Answer);
                await _output.WriteAsync(text.Text);
                return Writing.Answer;
            case ToolStarted tool:
                await SwitchAsync(Writing.Nothing);
                await _output.WriteLineAsync($"[{tool.DisplayName}] {tool.Arguments}");
                return Writing.Nothing;
            case ToolCompleted tool when tool.IsError:
                await _output.WriteLineAsync("  " + FirstLine(tool.Result));
                return Writing.Nothing;
            case Notice notice:
                await SwitchAsync(Writing.Nothing);
                await _error.WriteLineAsync((notice.Kind == NoticeKind.Error ? "Errore: " : "Nota: ") + notice.Message);
                return Writing.Nothing;
            case TurnCompleted:
                await SwitchAsync(Writing.Nothing);
                return Writing.Nothing;
            default:
                return writing;
        }
    }

    private async Task<ApprovalDecision> AskApprovalAsync(ApprovalRequest request)
    {
        await _output.WriteLineAsync($"MedAgent vuole: {request.DisplayName}");
        await _output.WriteLineAsync("  " + request.Summary);
        if (request.Details.Length > 0)
        {
            await _output.WriteLineAsync("  ---");
            foreach (var line in request.Details.Split('\n'))
            {
                await _output.WriteLineAsync("  " + line);
            }

            await _output.WriteLineAsync("  ---");
        }

        foreach (var warning in request.Warnings)
        {
            await _output.WriteLineAsync("  ! " + warning);
        }

        var choices = request.CanAlwaysAllow ? "[s] sì, questa volta  [a] sì, sempre  [n] no" : "[s] sì, questa volta  [n] no";
        // Senza una risposta chiara non parte niente.
        return await AskAsync($"Consenti? {choices}: ") switch
        {
            "s" or "si" or "sì" => ApprovalDecision.AllowOnce,
            "a" or "sempre" when request.CanAlwaysAllow => ApprovalDecision.AlwaysAllow,
            _ => ApprovalDecision.Deny,
        };
    }

    private async Task<string> AskAsync(string prompt)
    {
        await _output.WriteAsync(prompt);
        return (await _input.ReadLineAsync())?.Trim().ToLowerInvariant() ?? "";
    }

    private async Task<IConversation> ToggleModeAsync(IConversationFactory factory, CancellationToken cancellation)
    {
        var options = _services.GetRequiredService<MedAgentOptions>();
        var mode = options.Agent.PermissionMode == PermissionMode.AskForChanges ? PermissionMode.AskAlways : PermissionMode.AskForChanges;
        _services.GetRequiredService<SettingsWriter>().SetPermissionMode(mode);
        await _output.WriteLineAsync(mode == PermissionMode.AskAlways
            ? "Modalità: chiedi sempre. Vale per la nuova conversazione che comincia ora."
            : "Modalità: chiedi per le modifiche. Vale per la nuova conversazione che comincia ora.");
        return await factory.CreateAsync(cancellationToken: cancellation);
    }

    private async Task<bool> EnsureModelAsync(CancellationToken cancellation)
    {
        var host = _services.GetRequiredService<IModelHost>();
        if (await host.IsReadyAsync(cancellation))
        {
            return true;
        }

        if (!host.CanStart)
        {
            await _error.WriteLineAsync("Il modello è spento. Avvialo con: medagent avvia");
            return false;
        }

        await _error.WriteLineAsync("Avvio il modello (dopo l'accensione del PC la prima volta può volerci qualche minuto)...");
        await host.StartAsync(cancellation);
        await _error.WriteLineAsync("Modello pronto.");
        return true;
    }

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', 2)[0].Trim();
        return line.Length > 200 ? line[..200] + "…" : line;
    }

    private enum Writing
    {
        Nothing,
        Reasoning,
        Answer,
    }
}
