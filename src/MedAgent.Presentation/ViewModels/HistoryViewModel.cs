using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Text;
using MedAgent.Core.Agents;
using MedAgent.Core.Sessions;
using MedAgent.Presentation.Services;

namespace MedAgent.Presentation.ViewModels;

/// <summary>Una conversazione nell'elenco della cronologia.</summary>
public sealed partial class SessionItemViewModel : ObservableObject
{
    public SessionItemViewModel(SessionInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        Id = info.Id;
        Title = info.Title.Length > 0 ? info.Title : "(senza titolo)";
        UpdatedAt = info.Updated.LocalDateTime;
        Updated = UpdatedAt.ToString("g", CultureInfo.CurrentCulture);
    }

    public string Id { get; }

    public DateTime UpdatedAt { get; }

    [ObservableProperty]
    public partial string Title { get; set; }

    /// <summary>Data e ora dell'ultimo messaggio, già nel formato del sistema.</summary>
    public string Updated { get; }

    /// <summary>Il nome che una tecnologia assistiva legge per questa voce dell'elenco.</summary>
    public override string ToString() => $"{Title}, {Updated}";
}

/// <summary>Le conversazioni di uno stesso periodo: "Oggi", "Ieri"… (FR-252).</summary>
public sealed class SessionGroupViewModel(string title, IEnumerable<SessionItemViewModel> sessions) : ObservableCollection<SessionItemViewModel>(sessions)
{
    public string Title { get; } = title;

    public override string ToString() => Title;

    /// <summary>In che gruppo sta una conversazione, visto il giorno di oggi.</summary>
    public static string TitleFor(DateTime updated, DateTime today) => (today.Date - updated.Date).Days switch
    {
        <= 0 => "Oggi",
        1 => "Ieri",
        <= 7 => "Ultimi 7 giorni",
        <= 30 => "Ultimi 30 giorni",
        _ => "Prima",
    };
}

/// <summary>La cronologia (FR-102): elenco, apri, rinomina, cancella, cancella tutto.</summary>
public sealed partial class HistoryViewModel : ObservableObject
{
    private readonly ISessionStore _store;
    private readonly IDialogService _dialogs;
    private readonly IConversationFactory _conversations;
    private int _refreshes;

    public HistoryViewModel(ISessionStore store, IDialogService dialogs, IConversationFactory conversations)
    {
        _store = store;
        _dialogs = dialogs;
        _conversations = conversations;
    }

    /// <summary>Le parole da cercare nei titoli e nel testo delle conversazioni (FR-206).</summary>
    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    public ObservableCollection<SessionItemViewModel> Sessions { get; } = [];

    /// <summary>Le stesse conversazioni, divise per periodo: è quello che mostra la pagina.</summary>
    public ObservableCollection<SessionGroupViewModel> Groups { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    /// <summary>Il medico ha scelto una conversazione da aprire.</summary>
    public event EventHandler<string>? OpenRequested;

    /// <summary>Una conversazione ha cambiato titolo: chi la mostra altrove si aggiorna.</summary>
    public event EventHandler<SessionItemViewModel>? Renamed;

    /// <summary>Una conversazione è stata cancellata; <c>null</c> se sono state cancellate tutte.</summary>
    public event EventHandler<string?>? Deleted;

    /// <summary>
    /// Chiamata prima di cancellare una conversazione, o tutte se <c>null</c>: la chat che la tiene aperta la
    /// chiude, altrimenti al prossimo messaggio la riscriverebbe sul disco.
    /// </summary>
    public Func<string?, Task>? Closing { get; set; }

    /// <summary>Le ultime conversazioni salvate, per la barra laterale (FR-252).</summary>
    public async Task<IReadOnlyList<SessionItemViewModel>> LatestAsync() =>
        [.. (await Task.Run(() => _store.ListAsync())).Select(info => new SessionItemViewModel(info))];

    [RelayCommand]
    private async Task RefreshAsync()
    {
        // Se nel frattempo è partita un'altra ricerca, vale l'ultima.
        var mine = ++_refreshes;
        var query = SearchText;
        var sessions = await Task.Run(() => _store.SearchAsync(query));
        if (mine != _refreshes)
        {
            return;
        }

        Sessions.Clear();
        foreach (var session in sessions)
        {
            Sessions.Add(new SessionItemViewModel(session));
        }

        ShowGroups();
    }

    private void ShowGroups()
    {
        Groups.Clear();
        foreach (var group in Sessions.GroupBy(session => SessionGroupViewModel.TitleFor(session.UpdatedAt, DateTime.Today)))
        {
            Groups.Add(new SessionGroupViewModel(group.Key, group));
        }

        IsEmpty = Sessions.Count == 0;
    }

    [RelayCommand]
    private void Open(SessionItemViewModel? session)
    {
        if (session is not null)
        {
            OpenRequested?.Invoke(this, session.Id);
        }
    }

    [RelayCommand]
    private async Task RenameAsync(SessionItemViewModel? session)
    {
        if (session is null || await _dialogs.PromptAsync("Rinomina la conversazione", session.Title) is not { } title
            || string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        await Task.Run(() => _store.RenameAsync(session.Id, title));
        session.Title = title.Trim();
        Renamed?.Invoke(this, session);
    }

    [RelayCommand]
    private async Task DeleteAsync(SessionItemViewModel? session)
    {
        if (session is null || !await _dialogs.ConfirmAsync(
                "Cancellare questa conversazione?", $"\"{session.Title}\" verrà cancellata dal disco. Non si può annullare.", "Cancella"))
        {
            return;
        }

        if (Closing is { } close)
        {
            await close(session.Id);
        }

        await Task.Run(() => _store.DeleteAsync(session.Id));

        // La richiesta può venire dalla barra laterale, che ha una voce sua per la stessa conversazione.
        if (Sessions.FirstOrDefault(s => s.Id == session.Id) is { } listed)
        {
            Sessions.Remove(listed);
            ShowGroups();
        }

        Deleted?.Invoke(this, session.Id);
    }

    /// <summary>Salva una conversazione in un file Markdown scelto dal medico (FR-207).</summary>
    [RelayCommand]
    private async Task ExportAsync(SessionItemViewModel? session)
    {
        if (session is null || await _dialogs.PickSaveFileAsync(FileName(session.Title)) is not { } path)
        {
            return;
        }

        var conversation = await Task.Run(() => _conversations.ResumeAsync(session.Id));
        if (conversation is not null)
        {
            var markdown = ConversationExporter.ToMarkdown(conversation.Title, DateTimeOffset.Now, conversation.GetTranscript());
            await File.WriteAllTextAsync(path, markdown, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
    }

    partial void OnSearchTextChanged(string value) => RefreshCommand.Execute(null);

    private static string FileName(string title)
    {
        var name = string.Concat(title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? ' ' : c)).Trim();
        return (name.Length > 60 ? name[..60].Trim() : name.Length == 0 ? "conversazione" : name) + ".md";
    }

    [RelayCommand]
    private async Task DeleteAllAsync()
    {
        if (!await _dialogs.ConfirmAsync(
                "Cancellare tutte le conversazioni?", "Tutte le conversazioni verranno cancellate dal disco. Non si può annullare.", "Cancella tutto"))
        {
            return;
        }

        if (Closing is { } close)
        {
            await close(null);
        }

        await Task.Run(() => _store.DeleteAllAsync());
        Sessions.Clear();
        ShowGroups();
        Deleted?.Invoke(this, null);
    }
}
