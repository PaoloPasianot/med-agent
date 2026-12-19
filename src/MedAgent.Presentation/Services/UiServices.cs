using System.Threading.Channels;
using MedAgent.Core.Agents;

namespace MedAgent.Presentation.Services;

/// <summary>Le domande che un ViewModel fa al medico attraverso l'interfaccia.</summary>
public interface IDialogService
{
    /// <summary>Chiede conferma di un'azione che non si può annullare.</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText);

    /// <summary>Chiede un testo (per rinominare); <c>null</c> se il medico annulla.</summary>
    Task<string?> PromptAsync(string title, string initialText);

    /// <summary>Fa scegliere un file; <c>null</c> se il medico annulla.</summary>
    Task<string?> PickFileAsync();

    /// <summary>Fa scegliere uno o più file (FR-202); nessuno se il medico annulla.</summary>
    Task<IReadOnlyList<string>> PickFilesAsync();

    /// <summary>Fa scegliere dove salvare un file Markdown (FR-207); <c>null</c> se il medico annulla.</summary>
    Task<string?> PickSaveFileAsync(string suggestedName);
}

/// <summary>Apre un file o una cartella con il programma che Windows usa di solito (FR-242).</summary>
public interface ILauncherService
{
    void Open(string path);
}

/// <summary>I programmi installati, con il nome del menu Start (FR-330).</summary>
public interface IProgramCatalog
{
    IReadOnlyList<string> Names();
}

/// <summary>Il profilo del browser di MedAgent (FR-322).</summary>
public interface IBrowserProfile
{
    /// <summary>Cancella accessi, cookie, cronologia e copie delle pagine (FR-324).</summary>
    Task ClearAsync();
}

/// <summary>Gli appunti di Windows (FR-203).</summary>
public interface IClipboardService
{
    void SetText(string text);
}

/// <summary>
/// Porta gli eventi di un turno dall'agente all'interfaccia. L'agente lavora su un thread del pool
/// (lettura di file, processi, database), così la finestra resta reattiva; gli eventi arrivano a chi
/// li aspetta, cioè sul thread dell'interfaccia.
/// </summary>
public static class EventPump
{
    public static async Task RunAsync(
        Func<CancellationToken, IAsyncEnumerable<AgentEvent>> start, Action<AgentEvent> onEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(start);
        ArgumentNullException.ThrowIfNull(onEvent);
        var channel = Channel.CreateUnbounded<AgentEvent>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        var producer = Task.Run(
            async () =>
            {
                try
                {
                    await foreach (var item in start(cancellationToken).ConfigureAwait(false))
                    {
                        channel.Writer.TryWrite(item);
                    }
                }
                finally
                {
                    channel.Writer.TryComplete();
                }
            },
            CancellationToken.None);

        // L'annullamento passa dall'agente, che chiude il turno con i suoi eventi: qui si legge fino in fondo.
        await foreach (var item in channel.Reader.ReadAllAsync(CancellationToken.None))
        {
            onEvent(item);
        }

        await producer;
    }
}
