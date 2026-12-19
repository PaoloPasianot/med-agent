using CommunityToolkit.Mvvm.ComponentModel;
using MedAgent.Core.Agents;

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
        Text = text;
        Title = title ?? "";
        CallId = callId;
    }

    public ChatItemKind Kind { get; }

    /// <summary>Per uno strumento, il suo nome per il medico.</summary>
    public string Title { get; }

    public string? CallId { get; }

    /// <summary>Il testo; per uno strumento, i suoi argomenti.</summary>
    [ObservableProperty]
    public partial string Text { get; set; }

    /// <summary>Per uno strumento, il risultato.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasResult))]
    public partial string Result { get; set; } = "";

    [ObservableProperty]
    public partial bool IsError { get; set; }

    /// <summary>Lo strumento sta ancora lavorando.</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    /// <summary>La gravità di un avviso.</summary>
    public NoticeKind Severity { get; init; }

    public bool HasResult => Result.Length > 0;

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
}
