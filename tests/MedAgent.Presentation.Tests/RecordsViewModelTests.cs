using MedAgent.Core.Configuration;
using MedAgent.Core.Records;
using MedAgent.Core.Sessions;
using MedAgent.Core.Tools;
using MedAgent.Presentation.Services;
using MedAgent.Presentation.ViewModels;

namespace MedAgent.Presentation.Tests;

/// <summary>La pagina delle schede (FR-241, FR-242, FR-243): coda, scheda da rileggere, scrittura guidata.</summary>
[TestClass]
public sealed class RecordsViewModelTests
{
    private const string Report = "Paziente: VERDI ANNA nata il 14/02/1943 CF VRDNNA43B54X000O\nGlicemia   92   mg/dL   70 - 100\n"
        + "Creatinina   1,48   mg/dL   0,70 - 1,20\nDiagnosi: diabete mellito tipo 2\n";

    private const string Answer = "TIPO: esami di laboratorio\nDATA: 03/11/2026\nPAZIENTE: VERDI ANNA\nNATO: 14/02/1943\nSTRUTTURA: Laboratorio San Giusto\n"
        + "ESAMI:\nGlicemia | 92 | mg/dL | 70 - 100\nCreatinina | 1,48 | mg/dL | 0,70 - 1,20\nColesterolo | 245 | mg/dL | < 200\n"
        + "DIAGNOSI:\ndiabete mellito tipo 2\nTERAPIE:\nMetformina 500 mg | 1 compressa due volte al giorno\nCONSIGLI:\ncontrollo tra tre mesi";

    private sealed class FakeExtractor : IRecordExtractor
    {
        public Exception? Failure { get; set; }

        public async Task<ExtractedRecord> ExtractAsync(string path, Action<int>? onLines = null, CancellationToken cancellationToken = default)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            var text = await File.ReadAllTextAsync(path, cancellationToken);
            var record = RecordBuilder.Compose(TranscriptionParser.Parse(Answer), text, "testo", today: new DateOnly(2026, 12, 17));
            record.Document.File = Path.GetFileName(path);
            return new ExtractedRecord(record, text);
        }
    }

    private sealed class FakeKeyboard : IKeyboard
    {
        public List<string> Typed { get; } = [];

        public string Program { get; set; } = "gestionale.exe";

        public string Title { get; set; } = "Cartella di Verdi Anna";

        public void Type(string text) => Typed.Add(text);

        public void Press(string key) => Typed.Add($"<{key}>");

        public bool WaitForModifiersReleased() => true;

        public (string Program, string Title) Foreground() => (Program, Title);

        public void Beep()
        {
        }
    }

    private sealed class FakeDialogs : IDialogService
    {
        public bool Confirm { get; set; } = true;

        public IReadOnlyList<string> Files { get; set; } = [];

        public List<string> Asked { get; } = [];

        public Task<bool> ConfirmAsync(string title, string message, string confirmText)
        {
            Asked.Add($"{title} | {message} | {confirmText}");
            return Task.FromResult(Confirm);
        }

        public Task<string?> PromptAsync(string title, string initialText) => Task.FromResult<string?>(null);

        public Task<string?> PickFileAsync() => Task.FromResult<string?>(null);

        public Task<IReadOnlyList<string>> PickFilesAsync() => Task.FromResult(Files);

        public Task<string?> PickSaveFileAsync(string suggestedName) => Task.FromResult<string?>(null);
    }

    private sealed class FakeClipboard : IClipboardService
    {
        public string? Text { get; private set; }

        public void SetText(string text) => Text = text;
    }

    private sealed class FakeLauncher : ILauncherService
    {
        public List<string> Opened { get; } = [];

        public void Open(string path) => Opened.Add(path);
    }

    /// <summary>Un thread dell'interfaccia finto: quel che gli viene affidato gira solo quando lo si chiede.</summary>
    private sealed class QueuedContext : SynchronizationContext
    {
        private readonly Queue<(SendOrPostCallback Callback, object? State)> _posted = new();

        public int Pending
        {
            get
            {
                lock (_posted)
                {
                    return _posted.Count;
                }
            }
        }

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (_posted)
            {
                _posted.Enqueue((d, state));
            }
        }

        public void Pump()
        {
            while (true)
            {
                (SendOrPostCallback Callback, object? State) item;
                lock (_posted)
                {
                    if (!_posted.TryDequeue(out item))
                    {
                        return;
                    }
                }

                item.Callback(item.State);
            }
        }
    }

    private sealed class Fixture : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("medagent-schede-").FullName;

        public Fixture(bool withKeyboard = true)
        {
            Paths = new AppPaths(Path.Combine(_root, "casa"));
            Worklist = new RecordWorklist(Paths, Extractor, new SessionProtector(), new WriteLog(Paths));
            Service = new RecordService(Worklist, withKeyboard ? Keyboard : null);
            ViewModel = new RecordsViewModel(Service, Dialogs, Clipboard, Launcher, new MedAgentOptions());
        }

        public AppPaths Paths { get; }

        public FakeExtractor Extractor { get; } = new();

        public FakeKeyboard Keyboard { get; } = new();

        public FakeDialogs Dialogs { get; } = new();

        public FakeClipboard Clipboard { get; } = new();

        public FakeLauncher Launcher { get; } = new();

        public RecordWorklist Worklist { get; }

        public RecordService Service { get; }

        public RecordsViewModel ViewModel { get; }

        public string Outside(string name, string content = Report)
        {
            var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "fuori")).FullName, name);
            File.WriteAllText(path, content);
            return path;
        }

        /// <summary>Un documento scelto dalla finestra, trascritto e aperto.</summary>
        public async Task<RecordItemViewModel> ReadyAsync(string name = "esami.txt")
        {
            Dialogs.Files = [Outside(name)];
            await ViewModel.AddDocumentsCommand.ExecuteAsync(null);
            Assert.IsTrue(await Worklist.WorkAsync());
            return ViewModel.SelectedItem!;
        }

        public void Dispose()
        {
            ViewModel.Dispose();
            Worklist.Dispose();
            Directory.Delete(_root, recursive: true);
        }
    }

    [TestMethod]
    [Description("FR-241, FR-242: un documento scelto compare in attesa e, trascritto, diventa la scheda aperta: paziente, codice fiscale, voci con l'esito del controllo, dubbi in evidenza, testo letto.")]
    public async Task Dal_documento_alla_scheda_da_rileggere()
    {
        using var f = new Fixture();
        var vm = f.ViewModel;
        Assert.IsTrue(vm.IsEmpty);
        Assert.IsTrue(vm.ShowPlaceholder);
        Assert.AreEqual(f.Paths.InboxDirectory, vm.InboxPath);
        Assert.IsFalse(vm.CopyChosenCommand.CanExecute(null));

        f.Dialogs.Files = [f.Outside("esami.txt"), f.Outside("vuoto.pdf", "")];
        await vm.AddDocumentsCommand.ExecuteAsync(null);

        Assert.IsFalse(vm.IsEmpty);
        var item = vm.Items.Single();
        Assert.AreSame(item, vm.SelectedItem, "il documento appena aggiunto è quello mostrato");
        Assert.AreEqual("esami.txt", item.Name);
        Assert.AreEqual("In attesa del modello", item.Detail);
        Assert.AreEqual("esami.txt: In attesa del modello", item.ToString(), "è il nome che legge una tecnologia assistiva");
        Assert.AreEqual("vuoto.pdf: il file è vuoto", vm.ErrorMessage);
        Assert.IsTrue(vm.ShowWaiting);
        Assert.IsFalse(vm.ShowRecord || vm.ShowPlaceholder || vm.ShowFailure);

        Assert.IsTrue(await f.Worklist.WorkAsync());

        Assert.AreSame(item, vm.Items.Single(), "la voce dell'elenco resta la stessa: la selezione non salta");
        Assert.AreEqual("VERDI ANNA · esami di laboratorio · 03/11/2026 · 3 da controllare", item.Detail);
        Assert.IsTrue(item.NeedsAttention);
        Assert.IsTrue(vm.ShowRecord);
        Assert.IsFalse(vm.ShowWaiting);
        Assert.AreEqual("VERDI ANNA, nata il 14/02/1943", vm.PatientLine);
        Assert.AreEqual("Codice fiscale VRDNNA43B54X000O (carattere di controllo corretto)", vm.FiscalCodeLine);
        Assert.AreEqual("esami di laboratorio · 03/11/2026 · Laboratorio San Giusto", vm.DocumentLine);
        Assert.AreEqual(Report, vm.DocumentText);
        CollectionAssert.AreEqual(
            (string[])["Glicemia|92|True|False", "Creatinina|1,48|True|False", "Colesterolo|245|False|True"],
            vm.Exams.Select(e => $"{e.Name}|{e.Result}|{e.Chosen}|{e.NeedsAttention}").ToArray());
        Assert.AreEqual("mg/dL · rif. 70 - 100", vm.Exams[0].Reference);
        Assert.AreEqual("Ritrovato nel documento.", vm.Exams[0].CheckText);
        Assert.IsTrue(vm.Exams[1].OutOfRange);
        Assert.AreEqual("Questo valore nel documento non c'è.", vm.Exams[2].CheckText);
        Assert.AreEqual("diabete mellito tipo 2", vm.Diagnoses.Single().Text);
        Assert.IsFalse(vm.Diagnoses[0].NeedsAttention);
        Assert.AreEqual("Metformina 500 mg: 1 compressa due volte al giorno", vm.Therapies.Single().Text);
        Assert.IsTrue(vm.Therapies[0].NeedsAttention, "una terapia che nel documento non c'è va segnalata");
        Assert.IsTrue(vm.HasExams && vm.HasDiagnoses && vm.HasTherapies && vm.HasAdvice);
        Assert.IsFalse(vm.IsRecordEmpty);
        Assert.IsTrue(vm.HasDoubts);
        Assert.AreEqual(RecordBuilder.ToCheck(f.Worklist.Open(item.Id)!.Record).Count, vm.Doubts.Count);
        StringAssert.Contains(vm.Doubts[0], "Colesterolo = 245 mg/dL");
        Assert.IsFalse(vm.PatientChecked);
        Assert.AreEqual("{risultato}", vm.TypingTemplate);
        Assert.AreEqual("Per esempio: 92", vm.TemplatePreview);

        // Passare a nessun documento e tornare: la scheda si ritrova com'era.
        vm.SelectedItem = null;
        Assert.IsTrue(vm.ShowPlaceholder);
        vm.SelectedItem = item;
        Assert.IsTrue(vm.ShowRecord);
        Assert.HasCount(3, vm.Exams);
    }

    [TestMethod]
    [Description("FR-242: scrivere sopra un risultato lo corregge e lo salva (resta quello letto, il dubbio sparisce); una correzione sbagliata è rifiutata, si dice perché e la riga torna com'era; scelte, conferma del paziente e modello di battitura si salvano subito.")]
    public async Task Correggere_scegliere_confermare()
    {
        using var f = new Fixture();
        var item = await f.ReadyAsync();
        var vm = f.ViewModel;
        var doubts = vm.Doubts.Count;
        var cholesterol = vm.Exams[2];

        cholesterol.Result = " 195 ";

        Assert.AreEqual("195", cholesterol.Result, "il valore salvato torna nella casella ripulito");
        Assert.AreEqual("letto: 245", cholesterol.ReadResult);
        Assert.IsTrue(cholesterol.WasCorrected);
        Assert.AreEqual("Hai corretto tu questo valore.", cholesterol.CheckText);
        Assert.IsFalse(cholesterol.NeedsAttention);
        Assert.HasCount(doubts - 1, vm.Doubts);
        Assert.AreSame(cholesterol, vm.Exams[2], "le righe restano le stesse: il cursore non salta");
        Assert.AreEqual("195", f.Worklist.Open(item.Id)!.Record.Exams[2].Result);
        Assert.AreEqual("VERDI ANNA · esami di laboratorio · 03/11/2026 · 2 da controllare", item.Detail);

        vm.Exams[0].Result = "   ";
        Assert.AreEqual("Il risultato non può essere vuoto né più lungo di 60 caratteri.", vm.ErrorMessage);
        Assert.AreEqual("92", vm.Exams[0].Result);
        Assert.AreEqual("92", f.Worklist.Open(item.Id)!.Record.Exams[0].Result);

        vm.Exams[0].Chosen = false;
        cholesterol.Chosen = true;
        vm.PatientChecked = true;
        vm.TypingTemplate = "{nome}{TAB}{risultato}{INVIO}";
        Assert.AreEqual("", vm.ErrorMessage);
        var stored = f.Worklist.Open(item.Id)!;
        CollectionAssert.AreEqual((bool?[])[false, true, true], stored.Record.Exams.Select(e => e.Chosen).ToArray());
        Assert.IsTrue(stored.PatientChecked);
        Assert.AreEqual("{nome}{TAB}{risultato}{INVIO}", stored.TypingTemplate);
        Assert.AreEqual("Per esempio: Creatinina [Tab] 1,48 [Invio]", vm.TemplatePreview);

        vm.TypingTemplate = "{TAB}";
        Assert.AreEqual("Il modello di battitura non scrive nessun campo della scheda.", vm.ErrorMessage);
        Assert.AreEqual("{nome}{TAB}{risultato}{INVIO}", vm.TypingTemplate, "un modello sbagliato non resta nella casella");
        Assert.AreEqual("{nome}{TAB}{risultato}{INVIO}", f.Worklist.Open(item.Id)!.TypingTemplate);
    }

    [TestMethod]
    [Description("FR-242: Copia mette negli appunti un valore, una voce o gli esami scelti nel formato da incollare, e lo dice.")]
    public async Task Copiare_valori_e_voci()
    {
        using var f = new Fixture();
        await f.ReadyAsync();
        var vm = f.ViewModel;

        vm.Exams[1].CopyCommand.Execute(null);
        Assert.AreEqual("1,48", f.Clipboard.Text);
        Assert.AreEqual("Copiato: Creatinina 1,48", vm.StatusMessage);

        vm.Therapies[0].CopyCommand.Execute(null);
        Assert.AreEqual("Metformina 500 mg: 1 compressa due volte al giorno", f.Clipboard.Text);

        Assert.IsTrue(vm.CopyChosenCommand.CanExecute(null));
        vm.CopyChosenCommand.Execute(null);
        Assert.AreEqual("Esami del 03/11/2026\nGlicemia: 92 mg/dL (rif. 70 - 100)\nCreatinina: 1,48 mg/dL (rif. 0,70 - 1,20) *", f.Clipboard.Text);
        Assert.AreEqual("Copiato: 2 esami", vm.StatusMessage);

        vm.Exams[0].Chosen = false;
        vm.Exams[1].Chosen = false;
        vm.CopyChosenCommand.Execute(null);
        Assert.AreEqual("Non c'è nessun esame scelto da copiare.", vm.StatusMessage);
    }

    [TestMethod]
    [Description("FR-243: la scrittura parte solo dopo la conferma del paziente; la pagina mostra il prossimo valore, le righe scritte, il programma di destinazione e l'avviso se il titolo della finestra non ha il nome del paziente; un tasto rifiutato si vede come avviso.")]
    public async Task Scrittura_guidata_dalla_pagina()
    {
        using var f = new Fixture();
        var item = await f.ReadyAsync();
        var vm = f.ViewModel;
        var typing = f.Service.Typing!;
        Assert.IsTrue(vm.CanType);
        Assert.IsTrue(vm.StartTypingCommand.CanExecute(null));
        Assert.IsFalse(vm.StopTypingCommand.CanExecute(null));
        StringAssert.Contains(vm.TypingHelp, "premi Ctrl+Alt+V");
        StringAssert.Contains(vm.TypingHelp, "Ctrl+Alt+S salta");

        vm.StartTypingCommand.Execute(null);
        Assert.AreEqual("Prima conferma di aver controllato che nel gestionale sia aperto questo paziente.", vm.ErrorMessage);
        Assert.IsFalse(vm.IsTyping);

        vm.PatientChecked = true;
        vm.TypingTemplate = "{risultato}{TAB}";
        vm.StartTypingCommand.Execute(null);

        Assert.AreEqual("", vm.ErrorMessage);
        Assert.IsTrue(vm.IsTyping);
        Assert.IsFalse(vm.StartTypingCommand.CanExecute(null));
        Assert.IsTrue(vm.StopTypingCommand.CanExecute(null) && vm.SkipCommand.CanExecute(null) && vm.BackCommand.CanExecute(null));
        Assert.IsTrue(vm.ShowTypingInfo);
        StringAssert.StartsWith(vm.TypingMessage, "Pronto:");
        Assert.AreEqual("1 di 2 · Glicemia  →  92 [Tab]", vm.TypingProgress);
        StringAssert.Contains(vm.TypingProgram, "Il primo programma in cui scrivi diventa quello della scheda");
        CollectionAssert.AreEqual((bool[])[true, false, false], vm.Exams.Select(e => e.IsNext).ToArray());
        CollectionAssert.AreEqual((bool[])[true, true, false], vm.Exams.Select(e => e.CanWriteFromHere).ToArray());

        // Il medico preme il tasto globale con il cursore nel gestionale.
        typing.Press();

        CollectionAssert.AreEqual((string[])["92", "<TAB>"], f.Keyboard.Typed);
        Assert.IsTrue(vm.Exams[0].IsWritten);
        Assert.IsTrue(vm.Exams[1].IsNext);
        Assert.AreEqual("Scritto: Glicemia = 92", vm.TypingMessage);
        Assert.AreEqual("2 di 2 · Creatinina  →  1,48 [Tab]", vm.TypingProgress);
        Assert.AreEqual("Scrive in gestionale.exe. Il titolo della finestra contiene il nome del paziente.", vm.TypingProgram);
        Assert.IsFalse(vm.TitleMismatch);

        // Il cursore finisce in un altro programma: non si scrive, e si vede.
        f.Keyboard.Program = "winword.exe";
        typing.Press();
        Assert.HasCount(2, f.Keyboard.Typed);
        Assert.IsTrue(vm.ShowTypingRefusal);
        Assert.IsFalse(vm.ShowTypingInfo);
        StringAssert.Contains(vm.TypingMessage, "Il cursore è in winword.exe");

        vm.ChangeProgramCommand.Execute(null);
        f.Keyboard.Title = "Documento1 - Word";
        typing.Press();
        Assert.HasCount(4, f.Keyboard.Typed);
        Assert.IsTrue(vm.TitleMismatch);
        StringAssert.Contains(vm.TypingProgram, "ATTENZIONE: nel titolo della finestra non c'è il nome di questo paziente");
        Assert.AreEqual("2 valori scritti", vm.TypingProgress);

        vm.Exams[0].WriteFromHereCommand.Execute(null);
        Assert.IsTrue(vm.Exams[0].IsNext);
        vm.SkipCommand.Execute(null);
        Assert.IsTrue(vm.Exams[1].IsNext);
        vm.BackCommand.Execute(null);
        Assert.IsTrue(vm.Exams[0].IsNext);

        // Guardando un altro documento la scrittura di questo non si confonde con quello.
        var other = await f.ReadyAsync("altro.txt");
        Assert.AreNotSame(item, other);
        Assert.IsFalse(vm.IsTyping);
        Assert.AreEqual("", vm.TypingProgress);
        Assert.IsFalse(vm.Exams.Any(e => e.IsNext || e.IsWritten));
        vm.SelectedItem = item;
        Assert.IsTrue(vm.IsTyping);

        vm.StopTypingCommand.Execute(null);
        Assert.IsFalse(vm.IsTyping);
        Assert.AreEqual("Scrittura fermata.", vm.TypingMessage);
        Assert.IsFalse(vm.Exams.Any(e => e.IsNext || e.IsWritten || e.CanWriteFromHere));
        typing.Press();
        Assert.HasCount(4, f.Keyboard.Typed);
    }

    [TestMethod]
    [Description("FR-243: dove la tastiera non c'è (fuori da Windows) la scrittura non si può avviare e restano i pulsanti Copia.")]
    public async Task Senza_tastiera_restano_i_pulsanti_Copia()
    {
        using var f = new Fixture(withKeyboard: false);
        await f.ReadyAsync();

        Assert.IsFalse(f.ViewModel.CanType);
        Assert.IsTrue(f.ViewModel.CannotType);
        Assert.IsFalse(f.ViewModel.StartTypingCommand.CanExecute(null));
        Assert.IsTrue(f.ViewModel.CopyChosenCommand.CanExecute(null));
    }

    [TestMethod]
    [Description("FR-242: «Fatto» chiede conferma dicendo cosa succede al file; annullando non cambia niente; confermando la scheda sparisce e il documento resta o viene cancellato secondo il pulsante.")]
    public async Task Fatto_con_conferma()
    {
        using var f = new Fixture();
        var vm = f.ViewModel;
        var kept = await f.ReadyAsync("resta.txt");
        var file = Path.Combine(vm.InboxPath, "resta.txt");

        f.Dialogs.Confirm = false;
        await vm.DoneAndDeleteCommand.ExecuteAsync(null);
        Assert.HasCount(1, vm.Items);
        Assert.IsTrue(File.Exists(file));
        StringAssert.StartsWith(f.Dialogs.Asked.Single(), "Cancellare scheda e documento? | La scheda viene cancellata, e anche il file «resta.txt»");

        f.Dialogs.Confirm = true;
        await vm.DoneAndKeepCommand.ExecuteAsync(null);
        Assert.IsTrue(vm.IsEmpty);
        Assert.IsNull(vm.SelectedItem);
        Assert.IsTrue(vm.ShowPlaceholder);
        Assert.IsTrue(File.Exists(file));
        StringAssert.Contains(f.Dialogs.Asked[1], "resta nella cartella di arrivo e non verrà riletto");
        Assert.IsFalse(vm.DoneAndKeepCommand.CanExecute(null));

        await f.ReadyAsync("via.txt");
        await vm.DoneAndDeleteCommand.ExecuteAsync(null);
        Assert.IsTrue(vm.IsEmpty);
        Assert.IsFalse(File.Exists(Path.Combine(vm.InboxPath, "via.txt")));
        Assert.IsFalse(f.Worklist.List().Any(i => i.Id == kept.Id));
    }

    [TestMethod]
    [Description("FR-241: un documento che non si legge è mostrato con il motivo e si può riprovare; cartella di arrivo e documento si aprono con il programma di Windows.")]
    public async Task Errore_riprova_e_apri()
    {
        using var f = new Fixture();
        var vm = f.ViewModel;
        f.Extractor.Failure = new DocumentReadException("il documento non contiene testo");
        f.Dialogs.Files = [f.Outside("rotto.pdf")];
        await vm.AddDocumentsCommand.ExecuteAsync(null);
        Assert.IsFalse(vm.RetryCommand.CanExecute(null));

        Assert.IsTrue(await f.Worklist.WorkAsync());

        var item = vm.SelectedItem!;
        Assert.AreEqual("Non si è potuto leggere", item.Detail);
        Assert.IsTrue(item.NeedsAttention);
        Assert.IsTrue(vm.ShowFailure);
        Assert.AreEqual("Il documento non contiene testo.", vm.FailureText);
        Assert.IsTrue(vm.RetryCommand.CanExecute(null));

        f.Extractor.Failure = null;
        vm.RetryCommand.Execute(null);
        Assert.IsTrue(vm.ShowWaiting);
        Assert.IsFalse(vm.RetryCommand.CanExecute(null));
        Assert.IsTrue(await f.Worklist.WorkAsync());
        Assert.IsTrue(vm.ShowRecord);

        vm.OpenInboxCommand.Execute(null);
        vm.OpenDocumentCommand.Execute(null);
        CollectionAssert.AreEqual((string[])[vm.InboxPath, Path.Combine(vm.InboxPath, "rotto.pdf")], f.Launcher.Opened);
    }

    [TestMethod]
    [Description("FR-100: la coda e i tasti globali lavorano su altri thread; la pagina cambia solo sul thread della finestra.")]
    public async Task I_cambiamenti_arrivano_sul_thread_della_finestra()
    {
        var before = SynchronizationContext.Current;
        var ui = new QueuedContext();
        SynchronizationContext.SetSynchronizationContext(ui);
        try
        {
            using var f = new Fixture();
            var vm = f.ViewModel;
            var source = f.Outside("esami.txt");

            // Come fa il ciclo della coda: da un thread che non è quello della finestra.
            await Task.Run(() => f.Worklist.Add(source)).ConfigureAwait(false);

            Assert.IsEmpty(vm.Items, "niente tocca l'elenco fuori dal thread della finestra");
            Assert.IsGreaterThan(0, ui.Pending);
            ui.Pump();
            Assert.HasCount(1, vm.Items);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
    }
}
