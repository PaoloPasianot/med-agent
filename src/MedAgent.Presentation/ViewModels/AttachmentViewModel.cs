using CommunityToolkit.Mvvm.Input;

namespace MedAgent.Presentation.ViewModels;

/// <summary>Un documento allegato al messaggio: si vede il nome, al modello arriva il percorso (FR-253).</summary>
public sealed partial class AttachmentViewModel
{
    private readonly Action<AttachmentViewModel>? _remove;

    public AttachmentViewModel(string path, Action<AttachmentViewModel>? remove = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = path;
        Name = path[(path.TrimEnd('\\', '/').LastIndexOfAny(['\\', '/']) + 1)..];
        _remove = remove;
    }

    public string Path { get; }

    public string Name { get; }

    /// <summary>Il nome del pulsante che lo toglie, per le tecnologie assistive.</summary>
    public string RemoveName => $"Togli {Name}";

    public override string ToString() => Name;

    [RelayCommand]
    private void Remove() => _remove?.Invoke(this);
}

/// <summary>
/// Il messaggio del medico con i documenti allegati. I percorsi viaggiano in coda al testo, uno per riga:
/// il modello li legge con lo strumento dei documenti, la chat li rimostra per nome anche dopo aver
/// riaperto la conversazione (FR-253).
/// </summary>
public static class UserMessage
{
    private const string Prefix = "Documento: ";

    public static string Compose(string text, IReadOnlyCollection<string> documents)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(documents);
        text = text.Trim();
        if (documents.Count == 0)
        {
            return text;
        }

        // Senza una domanda la richiesta è quella ovvia.
        var request = text.Length > 0 ? text : documents.Count == 1 ? "Leggi questo documento." : "Leggi questi documenti.";
        return request + "\n\n" + string.Join('\n', documents.Select(path => Prefix + path));
    }

    public static (string Text, IReadOnlyList<string> Documents) Split(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var lines = message.ReplaceLineEndings("\n").Split('\n');
        var first = lines.Length;
        while (first > 0 && lines[first - 1].StartsWith(Prefix, StringComparison.Ordinal) && lines[first - 1].Length > Prefix.Length)
        {
            first--;
        }

        return first == lines.Length
            ? (message, [])
            : (string.Join('\n', lines[..first]).TrimEnd(), [.. lines[first..].Select(line => line[Prefix.Length..])]);
    }
}
