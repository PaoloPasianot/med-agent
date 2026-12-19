using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Models;

/// <summary>
/// Un'azione su una pagina o su una finestra alla volta. Un modello può chiederne diverse in una sola risposta,
/// ma i numeri dei controlli valgono per quello che ha visto: dopo la prima azione lo stesso numero può essere
/// un altro controllo, diverso anche da quello che il medico ha appena approvato. Quelle in più si scartano: il
/// modello vede com'è andata la prima e decide la successiva.
/// </summary>
internal sealed class OneStepChatClient(IChatClient inner, IReadOnlySet<string> actions) : DelegatingChatClient(inner)
{
    public override async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
        await GetStreamingResponseAsync(messages, options, cancellationToken).ToChatResponseAsync(cancellationToken);

    public override async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var calls = 0;
        var acted = false;
        await foreach (var update in base.GetStreamingResponseAsync(messages, options, cancellationToken))
        {
            for (var i = 0; i < update.Contents.Count; i++)
            {
                if (update.Contents[i] is FunctionCallContent call)
                {
                    var isAction = actions.Contains(call.Name);
                    if (calls++ > 0 && (acted || isAction))
                    {
                        update.Contents.RemoveAt(i--);
                    }

                    acted |= isAction;
                }
            }

            yield return update;
        }
    }
}
