using System.Text;
using MedAgent.Core.Configuration;
using MedAgent.Core.Models;
using MedAgent.Core.Records;
using MedAgent.Core.Sessions;
using MedAgent.Core.Tools;

namespace MedAgent.Core.Tests;

/// <summary>La coda dei documenti e delle loro schede (FR-241, FR-242), con una trascrizione finta al posto del modello.</summary>
[TestClass]
public sealed class RecordWorklistTests
{
    private const string Report = "Paziente: VERDI ANNA\nGlicemia   92   mg/dL   70 - 100\nCreatinina   1,48   mg/dL   0,70 - 1,20\n";

    private const string Answer = "TIPO: esami di laboratorio\nDATA: 03/11/2026\nPAZIENTE: VERDI ANNA\nESAMI:\n"
        + "Glicemia | 92 | mg/dL | 70 - 100\nCreatinina | 1,48 | mg/dL | 0,70 - 1,20\nColesterolo | 245 | mg/dL | < 200\nDIAGNOSI:\nDiabete mellito";

    /// <summary>La trascrizione senza modello: la scheda si ricava dal testo del file e da una risposta fissa.</summary>
    private sealed class FakeExtractor : IRecordExtractor
    {
        public List<string> Asked { get; } = [];

        public Func<string, CancellationToken, Task>? Before { get; set; }

        public async Task<ExtractedRecord> ExtractAsync(string path, Action<int>? onLines = null, CancellationToken cancellationToken = default)
        {
            Asked.Add(Path.GetFileName(path));
            if (Before is not null)
            {
                await Before(path, cancellationToken);
            }

            var text = await File.ReadAllTextAsync(path, cancellationToken);
            onLines?.Invoke(7);
            var record = RecordBuilder.Compose(TranscriptionParser.Parse(Answer), text, "testo");
            record.Document.File = Path.GetFileName(path);
            return new ExtractedRecord(record, text);
        }
    }

    /// <summary>Una protezione riconoscibile: quel che passa di qui non si legge più come testo.</summary>
    private sealed class XorProtector : ISessionProtector
    {
        public byte[] Protect(byte[] data) => [.. data.Select(b => (byte)(b ^ 0x5A))];

        public byte[] Unprotect(byte[] data) => Protect(data);
    }

    private sealed class Desk : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("medagent-coda-").FullName;

        public Desk()
        {
            Paths = new AppPaths(Path.Combine(_root, "casa"));
            Worklist = Open();
        }

        public AppPaths Paths { get; }

        public FakeExtractor Extractor { get; } = new();

        public RecordWorklist Worklist { get; private set; }

        public string Outside => Directory.CreateDirectory(Path.Combine(_root, "fuori")).FullName;

        public RecordWorklist Open() => new(Paths, Extractor, new XorProtector(), new WriteLog(Paths));

        public RecordWorklist Reopen()
        {
            Worklist.Dispose();
            return Worklist = Open();
        }

        /// <summary>Un documento salvato nella cartella di arrivo e visto fermo per due giri.</summary>
        public WorklistItem Drop(string name, string content = Report)
        {
            File.WriteAllText(Path.Combine(Worklist.Inbox, name), content);
            Assert.IsEmpty(Worklist.Scan(), "al primo giro il file potrebbe essere ancora in scrittura");
            return Worklist.Scan().Single();
        }

        public async Task<WorklistItem> ReadyAsync(string name = "esami.txt")
        {
            var item = Drop(name);
            Assert.IsTrue(await Worklist.WorkAsync());
            return Worklist.List().Single(i => i.Id == item.Id);
        }

        public void Dispose()
        {
            Worklist.Dispose();
            Directory.Delete(_root, recursive: true);
        }
    }

    [TestMethod]
    [Description("FR-241: un file entra in coda quando ha smesso di cambiare; i file ancora in scrittura, nascosti, vuoti o che non sono documenti non entrano mai.")]
    public void Un_documento_salvato_nella_cartella_entra_in_coda()
    {
        using var desk = new Desk();
        var inbox = desk.Worklist.Inbox;
        Assert.AreEqual(desk.Paths.InboxDirectory, inbox);
        foreach (var ignored in (string[])[".nascosto", "~$lettera.docx", "referto.pdf.crdownload", "stampa.tmp", "desktop.ini", "collegamento.lnk", "scarico.PART"])
        {
            File.WriteAllText(Path.Combine(inbox, ignored), "x");
        }

        File.WriteAllText(Path.Combine(inbox, "vuoto.pdf"), "");
        File.WriteAllText(Path.Combine(inbox, "esami.txt"), Report);
        Directory.CreateDirectory(Path.Combine(inbox, "sottocartella"));

        Assert.IsEmpty(desk.Worklist.Scan());
        var added = desk.Worklist.Scan();

        Assert.AreEqual("esami.txt", added.Single().Name);
        Assert.AreEqual(WorklistState.Waiting, added[0].State);
        Assert.IsEmpty(desk.Worklist.Scan(), "lo stesso file non entra due volte");
        Assert.HasCount(1, desk.Worklist.List());

        // Il file cambia (una stampa che continua): è un documento nuovo, ma solo quando torna fermo.
        File.AppendAllText(Path.Combine(inbox, "esami.txt"), "Sodio 140 mmol/L\n");
        Assert.IsEmpty(desk.Worklist.Scan());
        Assert.HasCount(1, desk.Worklist.Scan());
    }

    [TestMethod]
    [Description("FR-241: un documento scelto dalla finestra è copiato nella cartella di arrivo senza sovrascrivere ed entra subito in coda; uno vuoto o troppo grande è rifiutato.")]
    public void Un_documento_scelto_dalla_finestra()
    {
        using var desk = new Desk();
        var source = Path.Combine(desk.Outside, "esami.txt");
        File.WriteAllText(source, Report);

        var first = desk.Worklist.Add(source);
        var second = desk.Worklist.Add(source);

        Assert.AreEqual("esami.txt", first.Name);
        Assert.AreEqual("esami (2).txt", second.Name);
        Assert.AreEqual(WorklistState.Waiting, first.State);
        Assert.AreEqual(Report, File.ReadAllText(Path.Combine(desk.Worklist.Inbox, "esami (2).txt")));
        Assert.IsTrue(File.Exists(source), "l'originale resta dov'era");
        Assert.HasCount(2, desk.Worklist.List());
        Assert.IsEmpty(desk.Worklist.Scan());
        Assert.IsEmpty(desk.Worklist.Scan(), "quel che è già in coda non rientra dalla cartella");

        // Scelto direttamente dalla cartella di arrivo: resta dov'è, una volta sola.
        var inside = desk.Worklist.Add(Path.Combine(desk.Worklist.Inbox, "esami.txt"));
        Assert.AreEqual(first.Id, inside.Id);
        Assert.HasCount(2, desk.Worklist.List());

        var temporary = Path.Combine(desk.Outside, "stampa.tmp");
        File.WriteAllText(temporary, Report);
        Assert.AreEqual("documento-stampa.tmp", desk.Worklist.Add(temporary).Name);

        var empty = Path.Combine(desk.Outside, "vuoto.pdf");
        File.WriteAllText(empty, "");
        Assert.AreEqual("il file è vuoto", Assert.ThrowsExactly<RecordException>(() => desk.Worklist.Add(empty)).Message);
        var huge = Path.Combine(desk.Outside, "enorme.pdf");
        using (var stream = File.Create(huge))
        {
            stream.SetLength(RecordWorklist.MaxAddedBytes + 1);
        }

        StringAssert.Contains(Assert.ThrowsExactly<RecordException>(() => desk.Worklist.Add(huge)).Message, "troppo grande");
        Assert.ThrowsExactly<RecordException>(() => desk.Worklist.Add(Path.Combine(desk.Outside, "manca.pdf")));
    }

    [TestMethod]
    [Description("FR-241, FR-242: i documenti si trascrivono uno alla volta, dal più vecchio; la scheda pronta ha paziente, voci e dubbi, e di partenza sono scelte solo le voci ritrovate nel documento.")]
    public async Task Trascrive_e_prepara_la_scheda()
    {
        using var desk = new Desk();
        var first = desk.Drop("primo.txt");
        var second = desk.Drop("secondo.txt");
        var changes = 0;
        desk.Worklist.Changed += (_, _) => changes++;

        Assert.IsTrue(await desk.Worklist.WorkAsync());

        CollectionAssert.AreEqual((string[])["primo.txt"], desk.Extractor.Asked);
        var items = desk.Worklist.List();
        CollectionAssert.AreEqual((string[])[second.Id, first.Id], items.Select(i => i.Id).ToArray(), "la più recente in alto");
        var ready = items[1];
        Assert.AreEqual(WorklistState.Ready, ready.State);
        Assert.AreEqual(WorklistState.Waiting, items[0].State);
        Assert.AreEqual("VERDI ANNA", ready.Patient);
        Assert.AreEqual("esami di laboratorio", ready.Type);
        Assert.AreEqual("03/11/2026", ready.Date);
        Assert.AreEqual(4, ready.Items);
        Assert.AreEqual(7, ready.Lines);
        Assert.IsNotNull(ready.Seconds);
        Assert.IsGreaterThan(first.Version, ready.Version);
        Assert.IsGreaterThanOrEqualTo(2, changes, "la finestra sa quando inizia e quando finisce");

        var stored = desk.Worklist.Open(ready.Id)!;
        Assert.AreEqual(Report, stored.Text);
        Assert.AreEqual(TypingTemplate.Default, stored.TypingTemplate);
        Assert.IsFalse(stored.PatientChecked);
        CollectionAssert.AreEqual(
            (object[])[("Glicemia", true), ("Creatinina", true), ("Colesterolo", false)],
            stored.Record.Exams.Select(e => (object)(e.Name, e.Chosen == true)).ToArray());
        Assert.AreEqual(RecordBuilder.ToCheck(stored.Record).Count, ready.Doubts);
        Assert.IsGreaterThan(0, ready.Doubts);
        Assert.IsNull(desk.Worklist.Open(second.Id), "una scheda non ancora pronta non si apre");

        Assert.IsTrue(await desk.Worklist.WorkAsync());
        Assert.IsFalse(await desk.Worklist.WorkAsync(), "non c'è altro da fare");
        Assert.IsTrue(desk.Worklist.List().All(i => i.State == WorklistState.Ready));
    }

    [TestMethod]
    [Description("FR-241: con il modello spento il documento torna in attesa e si riproverà; non è un errore del documento.")]
    public async Task Con_il_modello_spento_il_documento_aspetta()
    {
        using var desk = new Desk();
        var item = desk.Drop("esami.txt");
        desk.Extractor.Before = (_, _) => throw new ModelException(ModelErrorKind.Unreachable);

        Assert.IsFalse(await desk.Worklist.WorkAsync());

        var waiting = desk.Worklist.List().Single();
        Assert.AreEqual(WorklistState.Waiting, waiting.State);
        Assert.IsNull(waiting.Error);
        Assert.IsGreaterThan(item.Version, waiting.Version);

        desk.Extractor.Before = null;
        Assert.IsTrue(await desk.Worklist.WorkAsync());
        Assert.AreEqual(WorklistState.Ready, desk.Worklist.List().Single().State);
    }

    [TestMethod]
    [Description("FR-241: un documento che non si legge va in errore con il motivo, senza fermare la coda, e si può riprovare; un errore imprevisto non porta il suo testo nell'elenco.")]
    public async Task Un_documento_illeggibile_non_ferma_la_coda()
    {
        using var desk = new Desk();
        var broken = desk.Drop("rotto.pdf");
        var good = desk.Drop("esami.txt");
        desk.Extractor.Before = (path, _) => path.EndsWith("rotto.pdf", StringComparison.Ordinal)
            ? throw new DocumentReadException($"{path}: il documento non contiene testo")
            : Task.CompletedTask;

        Assert.IsTrue(await desk.Worklist.WorkAsync());
        Assert.IsTrue(await desk.Worklist.WorkAsync());

        var items = desk.Worklist.List();
        var failed = items.Single(i => i.Id == broken.Id);
        Assert.AreEqual(WorklistState.Error, failed.State);
        Assert.AreEqual("il documento non contiene testo", failed.Error);
        Assert.AreEqual(WorklistState.Ready, items.Single(i => i.Id == good.Id).State);
        Assert.IsNull(desk.Worklist.Open(broken.Id));
        Assert.ThrowsExactly<RecordException>(() => desk.Worklist.Retry(good.Id));

        desk.Extractor.Before = (_, _) => throw new InvalidOperationException("dati di VERDI ANNA");
        desk.Worklist.Retry(broken.Id);
        Assert.AreEqual(WorklistState.Waiting, desk.Worklist.List().Single(i => i.Id == broken.Id).State);
        Assert.IsTrue(await desk.Worklist.WorkAsync());
        Assert.AreEqual("errore imprevisto (InvalidOperationException)", desk.Worklist.List().Single(i => i.Id == broken.Id).Error);

        desk.Extractor.Before = (_, _) => throw new ModelException(ModelErrorKind.ContextExceeded);
        desk.Worklist.Retry(broken.Id);
        Assert.IsTrue(await desk.Worklist.WorkAsync());
        Assert.AreEqual(Diagnostics.Texts.ModelContextExceeded, desk.Worklist.List().Single(i => i.Id == broken.Id).Error);
    }

    [TestMethod]
    [Description("FR-242: il medico corregge un valore (resta quello letto, i dubbi si ricontano), sceglie le voci, conferma il paziente, cambia il modello di battitura; una modifica sbagliata non salva niente.")]
    public async Task Le_correzioni_del_medico()
    {
        using var desk = new Desk();
        var item = await desk.ReadyAsync();
        var id = item.Id;

        var stored = desk.Worklist.Update(id, new RecordChanges(
            Exams: [new ExamChange(2, Result: "  95 \n"), new ExamChange(0, Chosen: false), new ExamChange(2, Chosen: true)],
            PatientChecked: true,
            TypingTemplate: " {risultato}{TAB} "));

        var corrected = stored.Record.Exams[2];
        Assert.AreEqual("95", corrected.Result);
        Assert.AreEqual("245", corrected.ReadResult);
        Assert.AreEqual(true, corrected.Corrected);
        Assert.AreEqual(95d, corrected.Value);
        Assert.AreEqual(false, corrected.OutOfRange);
        Assert.AreEqual(true, corrected.Chosen);
        Assert.AreEqual(false, stored.Record.Exams[0].Chosen);
        Assert.IsTrue(stored.PatientChecked);
        Assert.AreEqual("{risultato}{TAB}", stored.TypingTemplate);
        var after = desk.Worklist.List().Single();
        Assert.AreEqual(item.Doubts - 1, after.Doubts, "una voce corretta dal medico non è più un dubbio");
        Assert.IsGreaterThan(item.Version, after.Version);

        foreach (var (wrong, message) in ((RecordChanges, string)[])
                 [
                     (new RecordChanges(Exams: [new ExamChange(0, Result: "1"), new ExamChange(9, Result: "1")]), "riga inesistente"),
                     (new RecordChanges(Exams: [new ExamChange(-1, Chosen: true)]), "riga inesistente"),
                     (new RecordChanges(Exams: [new ExamChange(1, Result: "   ")]), "il risultato non può essere vuoto né più lungo di 60 caratteri"),
                     (new RecordChanges(Exams: [new ExamChange(1, Result: new string('9', 61))]), "il risultato non può essere vuoto né più lungo di 60 caratteri"),
                     (new RecordChanges(PatientChecked: false, TypingTemplate: "{TAB}"), "il modello di battitura non scrive nessun campo della scheda"),
                 ])
        {
            Assert.AreEqual(message, Assert.ThrowsExactly<RecordException>(() => desk.Worklist.Update(id, wrong)).Message);
        }

        var unchanged = desk.Worklist.Open(id)!;
        Assert.AreEqual("92", unchanged.Record.Exams[0].Result, "una modifica rifiutata non lascia niente a metà");
        Assert.IsTrue(unchanged.PatientChecked);
        Assert.AreEqual(after.Version, desk.Worklist.List().Single().Version);

        var waiting = desk.Drop("altro.txt");
        Assert.AreEqual("la scheda non è ancora pronta", Assert.ThrowsExactly<RecordException>(() => desk.Worklist.Update(waiting.Id, new RecordChanges())).Message);
        Assert.ThrowsExactly<RecordException>(() => desk.Worklist.Update("000000000000", new RecordChanges()));
    }

    [TestMethod]
    [Description("FR-242: «Fatto» cancella la scheda; il documento solo se il medico lo chiede. Se resta, la coda ricorda di non rileggerlo, senza tenere dati del paziente; quando sparisce dalla cartella lo dimentica.")]
    public async Task Fatto_cancella_la_scheda()
    {
        using var desk = new Desk();
        var kept = await desk.ReadyAsync("resta.txt");
        var removed = await desk.ReadyAsync("via.txt");
        var files = Directory.GetFiles(desk.Paths.RecordsDirectory);
        Assert.HasCount(3, files, "l'elenco e una scheda per documento");

        Assert.IsTrue(desk.Worklist.Done(removed.Id, deleteDocument: true));
        Assert.IsFalse(desk.Worklist.Done(kept.Id, deleteDocument: false));

        Assert.IsFalse(File.Exists(Path.Combine(desk.Worklist.Inbox, "via.txt")));
        Assert.IsTrue(File.Exists(Path.Combine(desk.Worklist.Inbox, "resta.txt")));
        Assert.IsEmpty(desk.Worklist.List());
        Assert.HasCount(1, Directory.GetFiles(desk.Paths.RecordsDirectory), "resta solo l'elenco");
        Assert.ThrowsExactly<RecordException>(() => desk.Worklist.Open(kept.Id));
        Assert.IsEmpty(desk.Worklist.Scan());
        Assert.IsEmpty(desk.Worklist.Scan(), "il documento rimasto non rientra in coda");
        var index = Encoding.UTF8.GetString(new XorProtector().Unprotect(File.ReadAllBytes(Directory.GetFiles(desk.Paths.RecordsDirectory).Single())));
        StringAssert.Contains(index, "resta.txt");
        Assert.IsFalse(index.Contains("VERDI", StringComparison.Ordinal), "di un documento fatto non restano dati del paziente");
        Assert.IsFalse(index.Contains("via.txt", StringComparison.Ordinal));

        var log = File.ReadAllText(Directory.GetFiles(desk.Paths.WriteLogDirectory).Single());
        StringAssert.Contains(log, "\"azione\":\"fatto\",\"documento\":\"via.txt\",\"documento_cancellato\":true");
        StringAssert.Contains(log, "\"documento\":\"resta.txt\",\"documento_cancellato\":false");

        // Dopo una riapertura continua a non rileggerlo; tolto dalla cartella, lo dimentica.
        var reopened = desk.Reopen();
        Assert.IsEmpty(reopened.Scan());
        Assert.IsEmpty(reopened.Scan());
        File.Delete(Path.Combine(reopened.Inbox, "resta.txt"));
        reopened.Scan();
        index = Encoding.UTF8.GetString(new XorProtector().Unprotect(File.ReadAllBytes(Directory.GetFiles(desk.Paths.RecordsDirectory).Single())));
        Assert.IsFalse(index.Contains("resta.txt", StringComparison.Ordinal));
    }

    [TestMethod]
    [Description("FR-242, principio I: elenco e schede passano dalla protezione dei dati (DPAPI su Windows): sul disco il nome del paziente e i valori non si leggono; dopo una riapertura le schede ci sono ancora e una lettura interrotta riparte.")]
    public async Task Sul_disco_protette_e_ritrovate_alla_riapertura()
    {
        using var desk = new Desk();
        var ready = await desk.ReadyAsync();
        desk.Worklist.Update(ready.Id, new RecordChanges(PatientChecked: true));
        var interrupted = desk.Drop("interrotto.txt");
        // Senza questa opzione il resto della prova girerebbe dentro il ciclo della coda, che poi aspetterebbe se stesso.
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        desk.Extractor.Before = async (_, token) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        };
        desk.Worklist.Start(pause: TimeSpan.FromMilliseconds(20));
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(WorklistState.Reading, desk.Worklist.List().Single(i => i.Id == interrupted.Id).State);

        foreach (var file in Directory.GetFiles(desk.Paths.RecordsDirectory))
        {
            var raw = Encoding.UTF8.GetString(File.ReadAllBytes(file));
            Assert.IsFalse(raw.Contains("VERDI", StringComparison.Ordinal) || raw.Contains("Glicemia", StringComparison.Ordinal), Path.GetFileName(file));
        }

        desk.Extractor.Before = null;
        var reopened = desk.Reopen();

        var items = reopened.List();
        Assert.AreEqual(WorklistState.Waiting, items.Single(i => i.Id == interrupted.Id).State, "la lettura interrotta riparte");
        var again = items.Single(i => i.Id == ready.Id);
        Assert.AreEqual(WorklistState.Ready, again.State);
        Assert.AreEqual("VERDI ANNA", again.Patient);
        var stored = reopened.Open(ready.Id)!;
        Assert.IsTrue(stored.PatientChecked);
        Assert.AreEqual("Creatinina", stored.Record.Exams[1].Name);
        Assert.AreEqual(Report, stored.Text);
    }

    [TestMethod]
    [Description("FR-241: avviata, la coda lavora da sola: un documento salvato nella cartella diventa una scheda senza toccare niente; finché il modello è spento resta in attesa e il documento non viene nemmeno letto.")]
    public async Task Avviata_lavora_da_sola()
    {
        using var desk = new Desk();
        var modelOn = false;
        desk.Worklist.Start(_ => Task.FromResult(modelOn), TimeSpan.FromMilliseconds(20));

        File.WriteAllText(Path.Combine(desk.Worklist.Inbox, "esami.txt"), Report);
        await WaitAsync(() => desk.Worklist.List().Count == 1);
        await Task.Delay(150);
        Assert.AreEqual(WorklistState.Waiting, desk.Worklist.List().Single().State);
        Assert.IsEmpty(desk.Extractor.Asked);

        modelOn = true;
        await WaitAsync(() => desk.Worklist.List().Single().State == WorklistState.Ready);
        Assert.AreEqual("VERDI ANNA", desk.Worklist.List().Single().Patient);
    }

    [TestMethod]
    [Description("FR-243: la scrittura parte solo con il paziente confermato, segue le correzioni della scheda, si ferma se la conferma viene tolta o la scheda è chiusa; senza tastiera (fuori da Windows) si dice di usare Copia.")]
    public async Task La_scrittura_segue_la_scheda()
    {
        using var desk = new Desk();
        var id = (await desk.ReadyAsync()).Id;
        var keyboard = new RecordingKeyboard();
        var service = new RecordService(desk.Worklist, keyboard);
        var typing = service.Typing!;

        StringAssert.StartsWith(Assert.ThrowsExactly<RecordException>(() => service.StartTyping(id)).Message, "prima conferma di aver controllato");
        Assert.IsNull(typing.ActiveId);

        service.Update(id, new RecordChanges(PatientChecked: true, TypingTemplate: "{nome}{TAB}{risultato}{INVIO}"));
        service.StartTyping(id);
        Assert.AreEqual(id, typing.ActiveId);
        CollectionAssert.AreEqual((int[])[0, 1], typing.Status().Rows.ToArray(), "solo le voci scelte: quella non ritrovata nel documento no");

        typing.Press();
        CollectionAssert.AreEqual((string[])["Glicemia", "<TAB>", "92", "<INVIO>"], keyboard.Typed);

        // Il medico corregge la riga che sta per essere scritta e aggiunge quella che mancava.
        service.Update(id, new RecordChanges(Exams: [new ExamChange(1, Result: "1,5"), new ExamChange(2, Chosen: true)]));
        Assert.AreEqual(3, typing.Status().Total);
        typing.Press();
        CollectionAssert.AreEqual((string[])["Creatinina", "<TAB>", "1,5", "<INVIO>"], keyboard.Typed.Skip(4).ToArray());

        service.Update(id, new RecordChanges(PatientChecked: false));
        Assert.IsNull(typing.ActiveId);
        StringAssert.Contains(typing.Status().Message, "il controllo del paziente non è più confermato");
        typing.Press();
        Assert.HasCount(8, keyboard.Typed, "a scrittura ferma il tasto non scrive");

        service.Update(id, new RecordChanges(PatientChecked: true));
        service.StartTyping(id);
        Assert.IsTrue(File.Exists(Path.Combine(desk.Worklist.Inbox, "esami.txt")));
        service.Done(id, deleteDocument: true);
        Assert.IsNull(typing.ActiveId);
        Assert.IsEmpty(desk.Worklist.List());

        var other = (await desk.ReadyAsync("altro.txt")).Id;
        var withoutKeyboard = new RecordService(desk.Worklist);
        Assert.IsNull(withoutKeyboard.Typing);
        StringAssert.Contains(Assert.ThrowsExactly<RecordException>(() => withoutKeyboard.StartTyping(other)).Message, "solo su Windows");
        Assert.IsFalse(withoutKeyboard.Done(other, deleteDocument: false));
    }

    private sealed class RecordingKeyboard : IKeyboard
    {
        public List<string> Typed { get; } = [];

        public void Type(string text) => Typed.Add(text);

        public void Press(string key) => Typed.Add($"<{key}>");

        public bool WaitForModifiersReleased() => true;

        public (string Program, string Title) Foreground() => ("gestionale.exe", "Cartella di Verdi Anna");

        public void Beep()
        {
        }
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        var limit = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.IsLessThan(limit, DateTime.UtcNow, "la coda non ha fatto quel che doveva entro dieci secondi");
            await Task.Delay(20);
        }
    }
}
