using CommunityToolkit.Mvvm.ComponentModel;
using MedAgent.Core.Agents;
using MedAgent.Core.Diagnostics;
using MedAgent.Core.Tools;

namespace MedAgent.Presentation.ViewModels;

/// <summary>Che cosa mostra una voce della chat.</summary>
public enum ChatItemKind
{
    User,
    Assistant,
    Reasoning,
    Tool,
    Notice,
}

/// <summary>Una voce della chat: un messaggio, il ragionamento, uno strumento usato, un avviso (FR-101).</summary>
public sealed partial class ChatItemViewModel : ObservableObject
{
    public ChatItemViewModel(ChatItemKind kind, string text = "", string? title = null, string? callId = null)
    {
        Kind = kind;
        (Text, Documents) = kind == ChatItemKind.User ? WithDocuments(text) : (text, []);
        Title = title ?? "";
        CallId = callId;
    }

    public ChatItemKind Kind { get; }

    /// <summary>Per uno strumento, il suo nome per il medico.</summary>
    public string Title { get; }

    public string? CallId { get; }

    /// <summary>I documenti allegati a un messaggio del medico (FR-253).</summary>
    public IReadOnlyList<AttachmentViewModel> Documents { get; }

    public bool HasDocuments => Documents.Count > 0;

    /// <summary>Il testo; per uno strumento, i suoi argomenti.</summary>
    [ObservableProperty]
    public partial string Text { get; set; }

    /// <summary>Per uno strumento, il risultato.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    public partial string Result { get; set; } = "";

    [ObservableProperty]
    public partial bool IsError { get; set; }

    /// <summary>Lo strumento sta ancora lavorando, o il ragionamento sta ancora arrivando.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReasoningTitle))]
    public partial bool IsRunning { get; set; }

    /// <summary>È l'ultimo messaggio del medico, e adesso si può correggere (FR-205).</summary>
    [ObservableProperty]
    public partial bool CanEdit { get; set; }

    /// <summary>È l'ultima risposta, o l'avviso al suo posto, e adesso si può rifare (FR-204).</summary>
    [ObservableProperty]
    public partial bool CanRedo { get; set; }

    /// <summary>È la risposta che chiude un turno: sotto ha i pulsanti Copia e, se è l'ultima, Rifai.</summary>
    [ObservableProperty]
    public partial bool IsFinalAnswer { get; set; }

    /// <summary>La gravità di un avviso.</summary>
    public NoticeKind Severity { get; init; }

    public bool HasResult => Result.Length > 0;

    /// <summary>
    /// Per uno strumento, quello che serve a riconoscerlo su una riga: il nome del file, l'inizio del comando.
    /// Il resto è nel dettaglio, che si apre.
    /// </summary>
    public string Summary
    {
        get
        {
            // Un elenco di parametri non dice niente al medico, e le cose da fare sono già sopra la casella.
            if (Text.StartsWith('{') || Text.StartsWith("- [", StringComparison.Ordinal))
            {
                return "";
            }

            var line = Text.Split('\n', 2)[0].Trim();
            var isPath = Title != Texts.ToolDisplayName(BuiltInTools.Shell) && Path.IsPathFullyQualified(line);
            var name = isPath ? Path.GetFileName(Path.TrimEndingDirectorySeparator(line)) : "";
            return name.Length > 0 ? name : line;
        }
    }

    public string ReasoningTitle => IsRunning ? "Sta ragionando…" : "Ragionamento";

    /// <summary>Il nome che una tecnologia assistiva legge per questa voce dell'elenco.</summary>
    public override string ToString() => Kind switch
    {
        ChatItemKind.Tool => $"{Title}: {Text}",
        ChatItemKind.Reasoning => ReasoningTitle,
        _ => Text,
    };

    public static ChatItemViewModel FromTranscript(TranscriptItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var kind = item.Kind switch
        {
            TranscriptKind.User => ChatItemKind.User,
            TranscriptKind.Reasoning => ChatItemKind.Reasoning,
            TranscriptKind.Tool => ChatItemKind.Tool,
            _ => ChatItemKind.Assistant,
        };
        return new ChatItemViewModel(kind, item.Text, item.Title, item.CallId) { Result = item.Result ?? "", IsError = item.IsError };
    }

    private static (string Text, IReadOnlyList<AttachmentViewModel> Documents) WithDocuments(string message)
    {
        var (text, documents) = UserMessage.Split(message);
        return (text, [.. documents.Select(path => new AttachmentViewModel(path))]);
    }
}
