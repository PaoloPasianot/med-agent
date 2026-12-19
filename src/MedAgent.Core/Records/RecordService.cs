namespace MedAgent.Core.Records;

/// <summary>
/// Tiene insieme la coda delle schede e la scrittura guidata, con le regole che le legano: la
/// scrittura in corso segue la scheda che il medico corregge, e si ferma se il controllo del
/// paziente non è più confermato o se la scheda viene chiusa.
/// </summary>
public sealed class RecordService
{
    public RecordService(RecordWorklist worklist, IKeyboard? keyboard = null, WriteLog? log = null)
    {
        Worklist = worklist;
        Typing = keyboard is null ? null : new GuidedTyping(keyboard, log);
    }

    public RecordWorklist Worklist { get; }

    /// <summary>Null dove la scrittura con i tasti non c'è (fuori da Windows): restano i pulsanti Copia.</summary>
    public GuidedTyping? Typing { get; }

    /// <summary>Le voci scelte dal medico, come le vuole la scrittura guidata.</summary>
    public static IReadOnlyList<TypingEntry> EntriesToWrite(StoredRecord stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        var date = stored.Record.Document.Date ?? "";
        return [.. stored.Record.Exams
            .Select((exam, row) => (exam, row))
            .Where(pair => pair.exam.Chosen == true)
            .Select(pair => new TypingEntry(pair.row, pair.exam.Name, pair.exam.Result, pair.exam.Unit, pair.exam.Reference, date))];
    }

    /// <summary>Avvia la sorveglianza della cartella di arrivo e la trascrizione, che lavora solo a modello acceso.</summary>
    public void Start(Func<CancellationToken, Task<bool>> modelReady) => Worklist.Start(modelReady);

    public StoredRecord Update(string id, RecordChanges changes)
    {
        var stored = Worklist.Update(id, changes);
        if (Typing is not null && Typing.ActiveId == id)
        {
            if (!stored.PatientChecked)
            {
                Typing.Stop("Scrittura fermata: il controllo del paziente non è più confermato.");
            }
            else
            {
                Typing.Update(EntriesToWrite(stored), stored.TypingTemplate);
            }
        }

        return stored;
    }

    /// <summary>Prepara la scrittura delle voci scelte di una scheda pronta.</summary>
    public void StartTyping(string id)
    {
        if (Typing is null)
        {
            throw new RecordException("la scrittura con i tasti c'è solo su Windows: qui usa i pulsanti Copia");
        }

        var stored = Worklist.Open(id) ?? throw new RecordException("la scheda non è ancora pronta");
        var name = Worklist.List().FirstOrDefault(item => item.Id == id)?.Name ?? "";
        Typing.Activate(id, EntriesToWrite(stored), stored.TypingTemplate, stored.Record.Patient, name, stored.PatientChecked);
    }

    public bool Done(string id, bool deleteDocument)
    {
        if (Typing is not null && Typing.ActiveId == id)
        {
            Typing.Stop("");
        }

        return Worklist.Done(id, deleteDocument);
    }
}
