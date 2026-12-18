using MedAgent.Core;
using MedAgent.Core.Agents;
using MedAgent.Core.Configuration;
using MedAgent.Core.Models;
using MedAgent.Core.Permissions;
using MedAgent.Core.Recipes;
using MedAgent.Core.Sessions;
using MedAgent.Core.Tests;
using MedAgent.Presentation.Services;
using MedAgent.Presentation.ViewModels;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace MedAgent.Presentation.Tests;

/// <summary>I ViewModel con i servizi veri, il motore finto e le finestre di dialogo finte.</summary>
[TestClass]
public sealed class ViewModelTests
{
    private sealed class FakeDialogs : IDialogService
    {
        public bool Confirm { get; set; } = true;

        public string? PromptAnswer { get; set; }

        public string? FileAnswer { get; set; }

        public List<string> Asked { get; } = [];

        public Task<bool> ConfirmAsync(string title, string message, string confirmText)
        {
            Asked.Add(title);
            return Task.FromResult(Confirm);
        }

        public Task<string?> PromptAsync(string title, string initialText) => Task.FromResult(PromptAnswer);

        public Task<string?> PickFileAsync() => Task.FromResult(FileAnswer);

        public IReadOnlyList<string> FilesAnswer { get; set; } = [];

        public string? SaveAnswer { get; set; }

        public Task<IReadOnlyList<string>> PickFilesAsync() => Task.FromResult(FilesAnswer);

        public Task<string?> PickSaveFileAsync(string suggestedName)
        {
            Asked.Add("salva:" + suggestedName);
            return Task.FromResult(SaveAnswer);
        }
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

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly ServiceProvider _services;

        public Fixture()
        {
            Root = Directory.CreateTempSubdirectory("medagent-vm-").FullName;
            Paths = new AppPaths(Path.Combine(Root, "casa"));
            Work = Directory.CreateDirectory(Path.Combine(Root, "lavoro")).FullName;
            Options = new MedAgentOptions();
            Options.Model.Port = Engine.Port;
            Options.Model.MaxRetries = 0;
            var services = new ServiceCollection();
            services.AddMedAgent(Paths, Options);
            services.AddSingleton<IChatClient>(_ => new LocalChatClient(Options.Model) { RetryDelay = TimeSpan.Zero });
            _services = services.BuildServiceProvider();
            Chat = new ChatViewModel(Get<IConversationFactory>(), Work, Dialogs, Clipboard);
            History = new HistoryViewModel(Get<ISessionStore>(), Dialogs, Get<IConversationFactory>());
            Recipes = new RecipesViewModel(Get<RecipeCatalog>(), Dialogs);
            Settings = new SettingsViewModel(
                Options, Get<SettingsWriter>(), Get<PermissionStore>(), Paths, Get<MedAgent.Core.Extensions.ExtensionManager>(),
                Get<MedAgent.Core.Skills.SkillCatalog>(), Launcher);
            Records = new RecordsViewModel(Get<MedAgent.Core.Records.RecordService>(), Dialogs, Clipboard, Launcher, Options);
            Main = new MainViewModel(Get<IModelHost>(), Chat, History, Recipes, Settings, Records, Get<ModelCatalog>());
        }

        public string Root { get; }

        public string Work { get; }

        public AppPaths Paths { get; }

        public MedAgentOptions Options { get; }

        public FakeEngine Engine { get; } = new();

        public FakeDialogs Dialogs { get; } = new();

        public FakeClipboard Clipboard { get; } = new();

        public ChatViewModel Chat { get; }

        public HistoryViewModel History { get; }

        public RecipesViewModel Recipes { get; }

        public SettingsViewModel Settings { get; }

        public RecordsViewModel Records { get; }

        public FakeLauncher Launcher { get; } = new();

        public MainViewModel Main { get; }

        public T Get<T>()
            where T : notnull => _services.GetRequiredService<T>();

        public async ValueTask DisposeAsync()
        {
            Chat.Dispose();
            Records.Dispose();
            await _services.DisposeAsync();
            await Engine.DisposeAsync();
        }
    }

    private static string Kinds(ChatViewModel chat) => string.Join(",", chat.Items.Select(i => i.Kind));

    [TestMethod]
    [Description("FR-101: una domanda con uno strumento: voci nell'ordine giusto, scheda dello strumento con risultato, contesto aggiornato, comandi disponibili al momento giusto.")]
    public async Task Chat_con_uno_strumento()
    {
        await using var f = new Fixture();
        var file = Path.Combine(f.Work, "esami.txt");
        File.WriteAllText(file, "Glicemia 98 mg/dL");
        f.Engine.ReplyToolCall("read_document", System.Text.Json.JsonSerializer.Serialize(new { path = file }), reasoning: "Leggo.")
            .ReplyText("La glicemia è 98 mg/dL.", promptTokens: 6200, completionTokens: 100);
        Assert.IsTrue(f.Chat.IsEmpty);
        Assert.IsFalse(f.Chat.SendCommand.CanExecute(null), "senza testo non si manda");
        var saved = 0;
        f.Chat.ConversationSaved += (_, _) => saved++;

        f.Chat.InputText = "  Com'è la glicemia?  ";
        Assert.IsTrue(f.Chat.SendCommand.CanExecute(null));
        await f.Chat.SendCommand.ExecuteAsync(null);

        Assert.AreEqual("User,Reasoning,Tool,Assistant", Kinds(f.Chat));
        Assert.AreEqual("Com'è la glicemia?", f.Chat.Items[0].Text);
        Assert.AreEqual("", f.Chat.InputText);
        var tool = f.Chat.Items[2];
        Assert.AreEqual("Leggi un documento", tool.Title);
        Assert.AreEqual(file, tool.Text);
        Assert.AreEqual("Glicemia 98 mg/dL", tool.Result);
        Assert.IsTrue(tool.HasResult);
        Assert.IsFalse(tool.IsRunning);
        Assert.AreEqual("La glicemia è 98 mg/dL.", f.Chat.Items[3].Text);
        Assert.AreEqual(77, f.Chat.UsagePercent);
        StringAssert.StartsWith(f.Chat.LastTurnInfo, "120 token in ", "FR-211: token scritti e tempo dell'ultima risposta");
        StringAssert.EndsWith(f.Chat.LastTurnInfo, "al secondo)");
        Assert.IsTrue(f.Chat.IsUsageWarning);
        Assert.AreEqual("Com'è la glicemia?", f.Chat.Title);
        Assert.IsFalse(f.Chat.IsBusy);
        Assert.IsFalse(f.Chat.StopCommand.CanExecute(null));
        Assert.AreEqual(1, saved);
    }

    [TestMethod]
    [Description("FR-101, FR-022: la conferma compare nella chat; finché c'è non si manda altro; Consenti sempre non è disponibile per la shell; il rifiuto prosegue il turno.")]
    public async Task Conferma_nella_chat()
    {
        await using var f = new Fixture();
        var marker = Path.Combine(f.Work, "no.txt");
        f.Engine.ReplyToolCall("shell", System.Text.Json.JsonSerializer.Serialize(new { command = $"echo x > \"{marker}\" && curl esempio.it" }));
        f.Chat.InputText = "fai";
        await f.Chat.SendCommand.ExecuteAsync(null);

        var approval = f.Chat.PendingApproval;
        Assert.IsNotNull(approval);
        Assert.IsTrue(f.Chat.HasPendingApproval);
        Assert.AreEqual("Esegui un comando", approval.DisplayName);
        StringAssert.Contains(approval.Summary, "curl esempio.it");
        Assert.IsTrue(approval.HasWarnings);
        Assert.IsTrue(approval.IsUnrestricted);
        f.Chat.InputText = "altro";
        Assert.IsFalse(f.Chat.SendCommand.CanExecute(null), "prima si risponde alla richiesta");
        Assert.IsTrue(f.Chat.AllowOnceCommand.CanExecute(null));
        Assert.IsFalse(f.Chat.AlwaysAllowCommand.CanExecute(null));
        Assert.IsFalse(f.Chat.NewConversationCommand.CanExecute(null) && f.Chat.IsBusy);

        f.Engine.ReplyText("Non l'ho fatto.");
        await f.Chat.DenyCommand.ExecuteAsync(null);

        Assert.IsNull(f.Chat.PendingApproval);
        Assert.IsFalse(File.Exists(marker));
        Assert.AreEqual("User,Tool,Assistant", Kinds(f.Chat));
        Assert.IsTrue(f.Chat.Items[1].IsError);
        Assert.IsTrue(f.Chat.SendCommand.CanExecute(null));
    }

    [TestMethod]
    [Description("FR-101, FR-012, FR-013: Stop ferma la risposta e lascia il testo; una risposta vuota accende Riprova; un errore del modello è un avviso nella chat.")]
    public async Task Stop_riprova_ed_errori()
    {
        await using var f = new Fixture();
        f.Engine.ReplyHanging("Sto scrivendo");
        f.Chat.InputText = "racconta";
        var sending = f.Chat.SendCommand.ExecuteAsync(null);
        for (var i = 0; i < 200 && !f.Chat.Items.Any(item => item.Kind == ChatItemKind.Assistant); i++)
        {
            await Task.Delay(20);
        }

        Assert.IsTrue(f.Chat.IsBusy);
        Assert.IsTrue(f.Chat.StopCommand.CanExecute(null));
        f.Chat.StopCommand.Execute(null);
        await sending;

        Assert.IsFalse(f.Chat.IsBusy);
        Assert.AreEqual("User,Assistant,Notice", Kinds(f.Chat));
        Assert.AreEqual("Sto scrivendo", f.Chat.Items[1].Text);

        f.Engine.ReplyText("", reasoning: "Mah.").ReplyText("Eccomi.");
        f.Chat.InputText = "ci sei?";
        await f.Chat.SendCommand.ExecuteAsync(null);
        Assert.IsTrue(f.Chat.CanRetry);
        Assert.IsTrue(f.Chat.RetryCommand.CanExecute(null));
        await f.Chat.RetryCommand.ExecuteAsync(null);
        Assert.IsFalse(f.Chat.CanRetry);
        Assert.AreEqual("Eccomi.", f.Chat.Items[^1].Text);

        f.Engine.ReplyError(400, "richiesta non valida");
        f.Chat.InputText = "ancora";
        await f.Chat.SendCommand.ExecuteAsync(null);
        var notice = f.Chat.Items[^1];
        Assert.AreEqual(ChatItemKind.Notice, notice.Kind);
        Assert.AreEqual(NoticeKind.Error, notice.Severity);
    }

    [TestMethod]
    [Description("FR-108: il percorso di un file trascinato entra nel messaggio, tra virgolette se ha spazi.")]
    public async Task Trascina_un_file()
    {
        await using var f = new Fixture();

        f.Chat.AddFilePath(@"C:\Referti\esami.pdf");
        f.Chat.InputText = "Riassumi";
        f.Chat.AddFilePath(@"C:\Referti\lettera di dimissione.pdf");

        Assert.AreEqual("Riassumi \"C:\\Referti\\lettera di dimissione.pdf\"", f.Chat.InputText);
        Assert.IsTrue(f.Chat.SendCommand.CanExecute(null));
    }

    [TestMethod]
    [Description("FR-102, FR-100: la cronologia elenca, apre nella chat, rinomina e cancella solo dopo la conferma.")]
    public async Task Cronologia()
    {
        await using var f = new Fixture();
        f.Engine.ReplyText("Prima risposta.").ReplyText("Seconda risposta.");
        f.Chat.InputText = "Prima conversazione";
        await f.Chat.SendCommand.ExecuteAsync(null);
        f.Chat.NewConversationCommand.Execute(null);
        Assert.IsTrue(f.Chat.IsEmpty);
        f.Chat.InputText = "Seconda conversazione";
        await f.Chat.SendCommand.ExecuteAsync(null);

        // La pagina della cronologia si aggiorna da sé quando la si apre; qui la prova lo fa a mano,
        // partendo da un'altra pagina, per vedere poi il ritorno alla chat.
        f.Main.CurrentPage = AppPage.Settings;
        await f.History.RefreshCommand.ExecuteAsync(null);

        Assert.IsFalse(f.History.IsEmpty);
        CollectionAssert.AreEqual((string[])["Seconda conversazione", "Prima conversazione"], f.History.Sessions.Select(s => s.Title).ToArray());

        var first = f.History.Sessions[1];
        f.History.OpenCommand.Execute(first);
        for (var i = 0; i < 200 && f.Main.CurrentPage != AppPage.Chat; i++)
        {
            await Task.Delay(20);
        }

        Assert.AreEqual(AppPage.Chat, f.Main.CurrentPage);
        Assert.AreEqual("User,Assistant", Kinds(f.Chat));
        Assert.AreEqual("Prima risposta.", f.Chat.Items[1].Text);

        f.Dialogs.PromptAnswer = "Rossi, controllo";
        await f.History.RenameCommand.ExecuteAsync(first);
        Assert.AreEqual("Rossi, controllo", first.Title);

        f.Dialogs.Confirm = false;
        await f.History.DeleteCommand.ExecuteAsync(first);
        Assert.HasCount(2, f.History.Sessions, "senza conferma non si cancella");
        f.Dialogs.Confirm = true;
        await f.History.DeleteCommand.ExecuteAsync(first);
        Assert.HasCount(1, await f.Get<ISessionStore>().ListAsync());
        await f.History.DeleteAllCommand.ExecuteAsync(null);
        Assert.IsTrue(f.History.IsEmpty);
        Assert.IsEmpty(await f.Get<ISessionStore>().ListAsync());
        Assert.HasCount(3, f.Dialogs.Asked);
    }

    [TestMethod]
    [Description("FR-103, S5: le ricette con il modulo dei parametri; una ricetta sbagliata resta in elenco con il suo errore; l'avvio apre la chat con la risposta.")]
    public async Task Ricette()
    {
        await using var f = new Fixture();
        Directory.CreateDirectory(f.Paths.RecipesDirectory);
        File.WriteAllText(Path.Combine(f.Paths.RecipesDirectory, "analizza.yaml"), """
            title: Analizza referto
            description: Segnala i valori fuori norma.
            prompt: "Referto:\n{{ referto }}\nStile: {{ stile }}"
            parameters:
              - key: referto
                input_type: file
                description: Il referto
              - key: stile
                input_type: select
                requirement: optional
                default: breve
                options: [breve, completo]
            extensions: []
            """);
        File.WriteAllText(Path.Combine(f.Paths.RecipesDirectory, "rotta.yaml"), "title: Rotta\n");
        var file = Path.Combine(f.Work, "referto.txt");
        File.WriteAllText(file, "Emoglobina 9,8");

        f.Main.CurrentPage = AppPage.Recipes;

        Assert.IsFalse(f.Recipes.IsEmpty);
        CollectionAssert.AreEqual((string[])["Analizza referto", "rotta"], f.Recipes.Recipes.Select(r => r.Title).ToArray());
        Assert.IsFalse(f.Recipes.Recipes[1].IsValid);
        StringAssert.Contains(f.Recipes.Recipes[1].Description, "manca \"description\"");
        Assert.IsFalse(f.Recipes.RunCommand.CanExecute(null));

        f.Recipes.SelectedRecipe = f.Recipes.Recipes[0];
        Assert.IsTrue(f.Recipes.HasSelection);
        var (referto, stile) = (f.Recipes.Parameters[0], f.Recipes.Parameters[1]);
        Assert.IsTrue(referto.IsFile && referto.IsRequired);
        Assert.IsTrue(stile.IsSelect && !stile.IsRequired);
        Assert.AreEqual("breve", stile.Value);

        await f.Recipes.RunCommand.ExecuteAsync(null);
        Assert.AreEqual("Manca: Il referto", f.Recipes.ErrorMessage);

        f.Dialogs.FileAnswer = file;
        await referto.BrowseCommand.ExecuteAsync(null);
        Assert.AreEqual(file, referto.Value);
        f.Engine.ReplyText("Emoglobina bassa.");
        await f.Recipes.RunCommand.ExecuteAsync(null);
        for (var i = 0; i < 200 && (f.Chat.IsBusy || f.Chat.Items.Count < 2); i++)
        {
            await Task.Delay(20);
        }

        Assert.AreEqual(AppPage.Chat, f.Main.CurrentPage);
        Assert.AreEqual("Analizza referto", f.Chat.Title);
        Assert.AreEqual("Referto:\nEmoglobina 9,8\nStile: breve", f.Chat.Items[0].Text);
        Assert.AreEqual("Emoglobina bassa.", f.Chat.Items[^1].Text);
        Assert.IsFalse(f.Engine.Requests.Single().TryGetProperty("tools", out _));
    }

    [TestMethod]
    [Description("FR-104: modalità dei permessi e strumenti si cambiano e restano salvati; le regole salvate si vedono e si dimenticano.")]
    public async Task Impostazioni()
    {
        await using var f = new Fixture();
        Assert.IsFalse(f.Settings.AskAlways);
        CollectionAssert.AreEqual(
            (string[])["Elenca una cartella", "Leggi un documento", "Esegui un comando", "Scrivi un file"],
            f.Settings.Tools.Select(t => t.DisplayName).ToArray());
        Assert.IsTrue(f.Settings.Tools.All(t => t.IsEnabled));
        StringAssert.StartsWith(f.Settings.ModelEndpoint, "http://127.0.0.1:");

        f.Settings.AskAlways = true;
        f.Settings.Tools.Single(t => t.Name == "shell").IsEnabled = false;

        var reloaded = MedAgentConfiguration.Load(f.Paths);
        Assert.AreEqual(PermissionMode.AskAlways, reloaded.Agent.PermissionMode);
        CollectionAssert.AreEqual((string[])["shell"], reloaded.Tools.Disabled.ToArray());

        Assert.IsFalse(f.Settings.HasRules);
        f.Get<PermissionStore>().AlwaysAllow("write_file");
        f.Get<PermissionStore>().NeverAllow("windows__click");
        f.Main.CurrentPage = AppPage.Settings;
        Assert.IsTrue(f.Settings.HasRules);
        Assert.AreEqual("Scrivi un file", f.Settings.Rules[0].DisplayName);
        Assert.IsTrue(f.Settings.Rules[0].IsAlways);
        Assert.IsFalse(f.Settings.Rules[1].IsAlways);

        f.Settings.ForgetCommand.Execute(f.Settings.Rules[0]);
        Assert.HasCount(1, f.Settings.Rules);
        Assert.IsFalse(f.Get<PermissionStore>().IsAlwaysAllowed("write_file"));
    }

    [TestMethod]
    [Description("FR-202 … FR-205: Allega mette i percorsi nel messaggio; Copia mette la risposta negli appunti; Rifai e Modifica sostituiscono l'ultima risposta e l'ultimo messaggio.")]
    public async Task Allega_copia_rifai_modifica()
    {
        await using var f = new Fixture();
        Assert.IsFalse(f.Chat.RegenerateCommand.CanExecute(null), "senza conversazione non c'è niente da rifare");
        f.Dialogs.FilesAnswer = [@"C:\Referti\esami.pdf", @"C:\Referti\lettera di dimissione.pdf"];
        f.Chat.InputText = "Confronta";
        await f.Chat.AttachCommand.ExecuteAsync(null);
        Assert.AreEqual("Confronta C:\\Referti\\esami.pdf \"C:\\Referti\\lettera di dimissione.pdf\"", f.Chat.InputText);

        f.Engine.ReplyText("Prima **risposta**.").ReplyText("Risposta rifatta.").ReplyText("Risposta alla domanda corretta.");
        f.Chat.InputText = "domanda con un erore";
        await f.Chat.SendCommand.ExecuteAsync(null);
        f.Chat.CopyCommand.Execute(f.Chat.Items[^1]);
        Assert.AreEqual("Prima **risposta**.", f.Clipboard.Text, "si copia il testo com'è stato scritto");

        Assert.IsTrue(f.Chat.RegenerateCommand.CanExecute(null));
        await f.Chat.RegenerateCommand.ExecuteAsync(null);
        Assert.AreEqual("User,Assistant", Kinds(f.Chat));
        Assert.AreEqual("Risposta rifatta.", f.Chat.Items[1].Text);

        f.Chat.EditLastCommand.Execute(null);
        Assert.IsTrue(f.Chat.IsEditingLast);
        Assert.AreEqual("domanda con un erore", f.Chat.InputText);
        f.Chat.CancelEditCommand.Execute(null);
        Assert.IsFalse(f.Chat.IsEditingLast);
        Assert.AreEqual("", f.Chat.InputText);

        f.Chat.EditLastCommand.Execute(null);
        f.Chat.InputText = "domanda con un errore";
        await f.Chat.SendCommand.ExecuteAsync(null);
        Assert.AreEqual("User,Assistant", Kinds(f.Chat));
        Assert.AreEqual("domanda con un errore", f.Chat.Items[0].Text);
        Assert.AreEqual("Risposta alla domanda corretta.", f.Chat.Items[1].Text);
        Assert.IsFalse(f.Chat.IsEditingLast);
        Assert.AreEqual("domanda con un errore", f.Chat.Title);
        Assert.IsFalse(f.Engine.Requests[^1].GetRawText().Contains("erore", StringComparison.Ordinal));
    }

    [TestMethod]
    [Description("FR-206, FR-207: la casella di ricerca filtra la cronologia mentre si scrive; Esporta salva la conversazione nel file scelto.")]
    public async Task Cerca_ed_esporta()
    {
        await using var f = new Fixture();
        f.Engine.ReplyText("La creatinina è 2,31 mg/dL.").ReplyText("La pressione è alta.");
        f.Chat.InputText = "Esami di Bianchi";
        await f.Chat.SendCommand.ExecuteAsync(null);
        f.Chat.NewConversationCommand.Execute(null);
        f.Chat.InputText = "Pressione di Rossi";
        await f.Chat.SendCommand.ExecuteAsync(null);
        await f.History.RefreshCommand.ExecuteAsync(null);
        Assert.HasCount(2, f.History.Sessions);

        f.History.SearchText = "creatinina";
        for (var i = 0; i < 200 && f.History.Sessions.Count != 1; i++)
        {
            await Task.Delay(20);
        }

        Assert.AreEqual("Esami di Bianchi", f.History.Sessions.Single().Title);

        var target = Path.Combine(f.Work, "esportata.md");
        f.Dialogs.SaveAnswer = target;
        await f.History.ExportCommand.ExecuteAsync(f.History.Sessions[0]);
        CollectionAssert.Contains(f.Dialogs.Asked, "salva:Esami di Bianchi.md");
        var saved = await File.ReadAllTextAsync(target);
        StringAssert.Contains(saved, "# Esami di Bianchi");
        StringAssert.Contains(saved, "La creatinina è 2,31 mg/dL.");
    }

    [TestMethod]
    [Description("FR-230, FR-231: l'editor crea una ricetta i cui parametri nascono dalle variabili scritte, la salva, la riapre e la cancella; una ricetta può partire dalla conversazione aperta.")]
    public async Task Editor_delle_ricette()
    {
        await using var f = new Fixture();
        f.Main.CurrentPage = AppPage.Recipes;
        f.Recipes.NewRecipeCommand.Execute(null);
        Assert.IsTrue(f.Recipes.IsEditing);

        f.Recipes.EditTitle = "Lettera di dimissione: riassunto";
        f.Recipes.SaveEditCommand.Execute(null);
        StringAssert.Contains(f.Recipes.ErrorMessage, "manca \"description\"");
        Assert.IsTrue(f.Recipes.IsEditing, "con un errore l'editor resta aperto");

        f.Recipes.EditDescription = "Riassume una lettera.";
        f.Recipes.EditPrompt = "Riassumi in {{ righe }} righe:\n{{ lettera }}";
        CollectionAssert.AreEqual((string[])["lettera", "righe"], f.Recipes.EditParameters.Select(p => p.Key).ToArray());
        f.Recipes.EditParameters[0].IsFile = true;
        f.Recipes.EditParameters[0].Description = "La lettera";
        f.Recipes.EditParameters[1].DefaultValue = "5";
        f.Recipes.EditPrompt = "Riassumi in {{ righe }} righe:\n{{ lettera }}\nGrazie.";
        Assert.IsTrue(f.Recipes.EditParameters[0].IsFile, "correggere il testo non cancella quanto già scritto sui parametri");
        f.Recipes.SaveEditCommand.Execute(null);

        Assert.IsFalse(f.Recipes.IsEditing, f.Recipes.ErrorMessage);
        var saved = f.Recipes.Recipes.Single();
        Assert.AreEqual("lettera-di-dimissione-riassunto", saved.Name);
        Assert.AreSame(saved, f.Recipes.SelectedRecipe);
        Assert.IsTrue(f.Recipes.Parameters[0].IsFile);
        Assert.AreEqual("5", f.Recipes.Parameters[1].Value);

        f.Recipes.EditSelectedCommand.Execute(null);
        Assert.AreEqual("Riassume una lettera.", f.Recipes.EditDescription);
        Assert.AreEqual("La lettera", f.Recipes.EditParameters[0].Description);
        f.Recipes.EditPrompt = "Riassumi:\n{{ lettera }}";
        Assert.HasCount(1, f.Recipes.EditParameters);
        f.Recipes.SaveEditCommand.Execute(null);
        Assert.HasCount(1, f.Recipes.Recipes, "modificare non crea un'altra ricetta");
        Assert.HasCount(1, f.Recipes.Parameters);

        f.Recipes.NewFromConversationCommand.Execute(null);
        StringAssert.Contains(f.Recipes.ErrorMessage, "non c'è una conversazione");
        f.Engine.ReplyText("Fatto.");
        f.Chat.InputText = "Elenca i farmaci della lettera";
        await f.Chat.SendCommand.ExecuteAsync(null);
        f.Recipes.NewFromConversationCommand.Execute(null);
        Assert.IsTrue(f.Recipes.IsEditing);
        Assert.AreEqual("Elenca i farmaci della lettera", f.Recipes.EditPrompt);
        Assert.AreEqual("Elenca i farmaci della lettera", f.Recipes.EditTitle);
        f.Recipes.CancelEditCommand.Execute(null);

        f.Recipes.SelectedRecipe = f.Recipes.Recipes[0];
        await f.Recipes.DeleteSelectedCommand.ExecuteAsync(null);
        Assert.IsTrue(f.Recipes.IsEmpty);
    }

    [TestMethod]
    [Description("FR-220, FR-221: dalle impostazioni si aggiunge, corregge e toglie un'estensione; quella del desktop nasce con la telemetria spenta e la conferma a ogni azione; un nome mancante o ripetuto è spiegato.")]
    public async Task Estensioni_dalle_impostazioni()
    {
        await using var f = new Fixture();
        Assert.IsEmpty(f.Settings.Extensions);

        f.Settings.AddDesktopControlCommand.Execute(null);
        f.Settings.AddDesktopControlCommand.Execute(null);
        var desktop = f.Settings.Extensions.Single();
        Assert.AreEqual(("desktop", "windows-mcp", true, "ANONYMIZED_TELEMETRY=false"), (desktop.Name, desktop.Command, desktop.AlwaysAsk, desktop.EnvironmentText));

        f.Settings.AddExtensionCommand.Execute(null);
        var added = f.Settings.Extensions[1];
        added.Name = "Desktop";
        f.Settings.SaveExtensionsCommand.Execute(null);
        StringAssert.Contains(f.Settings.ExtensionsMessage, "nome e un comando");
        added.Command = "python";
        f.Settings.SaveExtensionsCommand.Execute(null);
        StringAssert.Contains(f.Settings.ExtensionsMessage, "stesso nome");
        Assert.IsEmpty(MedAgentConfiguration.Load(f.Paths).Extensions, "finché c'è un errore non si salva niente");

        added.Name = "agenda";
        added.ArgumentsText = "server.py\n--porta\n 8123 ";
        added.EnvironmentText = "CARTELLA=C:\\Agenda\nriga senza uguale";
        added.IsEnabled = false;
        f.Settings.SaveExtensionsCommand.Execute(null);

        StringAssert.StartsWith(f.Settings.ExtensionsMessage, "Salvate.");
        var saved = MedAgentConfiguration.Load(f.Paths).Extensions;
        Assert.HasCount(2, saved);
        CollectionAssert.AreEqual((string[])["server.py", "--porta", "8123"], saved[1].Arguments.ToArray());
        Assert.AreEqual("C:\\Agenda", saved[1].Environment["CARTELLA"]);
        Assert.HasCount(1, saved[1].Environment);
        Assert.IsFalse(saved[1].Enabled);
        Assert.IsTrue(saved[0].AlwaysAsk);

        f.Settings.RemoveExtensionCommand.Execute(f.Settings.Extensions[0]);
        f.Settings.SaveExtensionsCommand.Execute(null);
        f.Main.CurrentPage = AppPage.Settings;
        Assert.AreEqual("agenda", f.Settings.Extensions.Single().Name);
        Assert.AreEqual("Spenta", f.Settings.Extensions[0].Status);
    }

    private sealed class FakeModelHost : IModelHost
    {
        public bool Ready { get; set; }

        public Exception? StartFailure { get; set; }

        public bool CanStart { get; set; } = true;

        public Task<bool> IsReadyAsync(CancellationToken cancellationToken = default) => Task.FromResult(Ready);

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            if (StartFailure is not null)
            {
                throw StartFailure;
            }

            Calls.Add("avvia " + (Model?.Invoke() ?? ""));
            Ready = true;
            return Task.CompletedTask;
        }

        /// <summary>Quale modello è configurato nel momento in cui si avvia.</summary>
        public Func<string>? Model { get; set; }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            Ready = false;
            Calls.Add("ferma");
            return Task.CompletedTask;
        }

        /// <summary>Che cosa è stato chiesto al motore, in ordine.</summary>
        public List<string> Calls { get; } = [];
    }

    [TestMethod]
    [Description("FR-223: l'elenco delle cose da fare dell'agente compare accanto alla chat, si aggiorna, sparisce con una chat nuova e si ritrova riaprendo la conversazione.")]
    public async Task Cose_da_fare_accanto_alla_chat()
    {
        await using var f = new Fixture();
        f.Options.Tools.TodoList = true;
        f.Engine
            .ReplyToolCall("todo_write", System.Text.Json.JsonSerializer.Serialize(new { content = "- [ ] Leggere il referto\n- [ ] Scrivere la lettera" }))
            .ReplyText("Comincio.")
            .ReplyToolCall("todo_write", System.Text.Json.JsonSerializer.Serialize(new { content = "- [x] Leggere il referto\n- [ ] Scrivere la lettera" }))
            .ReplyText("Letto.");
        Assert.IsFalse(f.Chat.HasTodos);

        f.Chat.InputText = "Leggi il referto e scrivi la lettera";
        await f.Chat.SendCommand.ExecuteAsync(null);

        Assert.IsTrue(f.Chat.HasTodos);
        Assert.AreEqual("0 di 2 fatte", f.Chat.TodosSummary);
        CollectionAssert.AreEqual((string[])["Da fare: Leggere il referto", "Da fare: Scrivere la lettera"], f.Chat.Todos.Select(t => t.AccessibleName).ToArray());
        var card = f.Chat.Items.Single(i => i.Kind == ChatItemKind.Tool);
        Assert.AreEqual("Aggiorna le cose da fare", card.Title);

        f.Chat.InputText = "vai avanti";
        await f.Chat.SendCommand.ExecuteAsync(null);
        Assert.AreEqual("1 di 2 fatte", f.Chat.TodosSummary);
        CollectionAssert.AreEqual((bool[])[true, false], f.Chat.Todos.Select(t => t.Done).ToArray());
        Assert.AreEqual("Fatta: Leggere il referto", f.Chat.Todos[0].AccessibleName);

        f.Chat.NewConversationCommand.Execute(null);
        Assert.IsFalse(f.Chat.HasTodos);
        Assert.IsEmpty(f.Chat.Todos);
        Assert.AreEqual("", f.Chat.TodosSummary);

        var saved = (await f.Get<ISessionStore>().SearchAsync("")).Single();
        await f.Chat.LoadSessionAsync(saved.Id);
        Assert.AreEqual("1 di 2 fatte", f.Chat.TodosSummary);
        Assert.HasCount(2, f.Chat.Todos);
    }

    [TestMethod]
    [Description("FR-222, FR-223: nelle impostazioni si accende l'elenco delle cose da fare, si vedono le skill installate e si apre la loro cartella.")]
    public async Task Impostazioni_skill_e_cose_da_fare()
    {
        await using var f = new Fixture();
        var time = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 12, 17, 9, 0, 0, TimeSpan.Zero));
        using var catalog = new MedAgent.Core.Skills.SkillCatalog(f.Paths, f.Options, f.Get<IChatClient>(), timeProvider: time);
        var settings = new SettingsViewModel(
            f.Options, f.Get<SettingsWriter>(), f.Get<PermissionStore>(), f.Paths, f.Get<MedAgent.Core.Extensions.ExtensionManager>(), catalog, f.Launcher);
        Assert.IsFalse(settings.TodoList, "spento di partenza");
        Assert.IsTrue(settings.HasNoSkills);
        Assert.AreEqual(Path.Combine(f.Paths.Home, "skills"), settings.SkillsFolder);

        settings.TodoList = true;
        Assert.IsTrue(f.Options.Tools.TodoList);
        Assert.IsTrue(MedAgentConfiguration.Load(f.Paths).Tools.TodoList, "la scelta è salvata");

        settings.OpenSkillsFolderCommand.Execute(null);
        Assert.IsTrue(Directory.Exists(settings.SkillsFolder), "la cartella nasce quando serve");
        CollectionAssert.AreEqual((string[])[settings.SkillsFolder], f.Launcher.Opened);

        var skill = Directory.CreateDirectory(Path.Combine(settings.SkillsFolder, "referto-breve")).FullName;
        File.WriteAllText(Path.Combine(skill, "SKILL.md"), "---\nname: referto-breve\ndescription: Scrive un referto breve.\n---\nTre righe.");
        time.Advance(TimeSpan.FromSeconds(5));
        settings.RefreshSkillsCommand.Execute(null);

        Assert.IsTrue(settings.HasSkills);
        CollectionAssert.AreEqual((string[])["referto-breve: Scrive un referto breve."], settings.Skills.ToArray());
    }

    [TestMethod]
    [Description("FR-212: con più modelli installati se ne sceglie uno: il motore in uso viene fermato, la scelta scritta, l'altro avviato; se l'avvio fallisce il motivo è mostrato. Con un modello solo la scelta non compare.")]
    public async Task Scelta_del_modello()
    {
        await using var f = new Fixture();
        var host = new FakeModelHost { Ready = true, Model = () => f.Options.Model.ModelId };
        var catalog = new ModelCatalog(f.Paths, f.Options, () => 32L * 1024 * 1024 * 1024);
        var main = new MainViewModel(host, f.Chat, f.History, f.Recipes, f.Settings, f.Records, catalog);
        Assert.IsFalse(main.HasModelChoice, "senza modelli installati non c'è niente da scegliere");

        string Model(string id)
        {
            var directory = Directory.CreateDirectory(Path.Combine(f.Paths.ModelsDirectory, id)).FullName;
            File.WriteAllText(Path.Combine(directory, "config.json"), "{}");
            return directory;
        }

        var small = Model("medgemma-2-e4b");
        File.WriteAllText(f.Paths.EngineConfigJson, System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["modello_id"] = "medgemma-2-e4b", ["dir_modello"] = small, ["porta"] = "8000", ["ctx"] = "8192", ["cap"] = "", ["py"] = "python",
        }));
        f.Options.Model.ModelId = "medgemma-2-e4b";
        main.RefreshModelsCommand.Execute(null);
        Assert.IsFalse(main.HasModelChoice, "con un modello solo la scelta non compare");
        Assert.AreEqual("medgemma-2-e4b", main.CurrentModel);

        var large = Model("medgemma-2-26b");
        main.CurrentPage = AppPage.Settings;      // aprire le impostazioni rilegge la cartella dei modelli
        Assert.IsTrue(main.HasModelChoice);
        CollectionAssert.AreEqual((string[])["medgemma-2-26b", "medgemma-2-e4b"], main.Models.ToArray());
        Assert.AreEqual("medgemma-2-e4b", main.SelectedModel);
        Assert.IsFalse(main.SwitchModelCommand.CanExecute(null), "è già quello in uso");

        main.SelectedModel = "medgemma-2-26b";
        Assert.IsTrue(main.SwitchModelCommand.CanExecute(null));
        await main.SwitchModelCommand.ExecuteAsync(null);

        CollectionAssert.AreEqual((string[])["ferma", "avvia medgemma-2-26b"], host.Calls, "prima si ferma quello in uso, poi si avvia l'altro");
        Assert.AreEqual("medgemma-2-26b", main.CurrentModel);
        Assert.AreEqual("medgemma-2-26b", f.Options.Model.ModelId);
        Assert.AreEqual("medgemma-2-26b", f.Settings.ModelId);
        Assert.IsTrue(main.IsModelReady);
        Assert.IsFalse(main.IsModelStarting);
        Assert.AreEqual("", main.ModelError);
        StringAssert.Contains(File.ReadAllText(f.Paths.EngineConfigJson), large.Replace("\\", "\\\\", StringComparison.Ordinal));
        StringAssert.EndsWith(string.Join(' ', f.Options.Model.StartArguments), "--model-id medgemma-2-26b --cap 128");
        Assert.IsFalse(main.SwitchModelCommand.CanExecute(null));

        host.StartFailure = new TimeoutException("Il motore non ha risposto in tempo.");
        main.SelectedModel = "medgemma-2-e4b";
        await main.SwitchModelCommand.ExecuteAsync(null);
        Assert.AreEqual("Il motore non ha risposto in tempo.", main.ModelError);
        Assert.IsFalse(main.IsModelReady);
        Assert.IsFalse(main.IsModelStarting);
        Assert.AreEqual("medgemma-2-e4b", main.CurrentModel, "la scelta è fatta: si può riprovare con Avvia");
        Assert.IsTrue(main.StartModelCommand.CanExecute(null));
    }

    [TestMethod]
    [Description("S4; FR-105: a modello spento la finestra mostra l'avviso con Avvia; dopo l'avvio l'avviso sparisce; se l'avvio fallisce il motivo è mostrato.")]
    public async Task Stato_del_modello()
    {
        await using var f = new Fixture();
        var host = new FakeModelHost();
        var main = new MainViewModel(host, f.Chat, f.History, f.Recipes, f.Settings, f.Records, f.Get<ModelCatalog>());
        Assert.IsFalse(main.ShowModelStopped, "prima del primo controllo niente avviso");

        await main.RefreshModelStatusCommand.ExecuteAsync(null);
        Assert.IsTrue(main.ShowModelStopped);
        Assert.IsTrue(main.StartModelCommand.CanExecute(null));

        host.StartFailure = new InvalidOperationException("Il modello non è partito (dettagli in server.log).");
        await main.StartModelCommand.ExecuteAsync(null);
        Assert.IsTrue(main.HasModelError);
        StringAssert.Contains(main.ModelError, "non è partito");
        Assert.IsTrue(main.ShowModelStopped);

        host.StartFailure = null;
        await main.StartModelCommand.ExecuteAsync(null);
        Assert.IsTrue(main.IsModelReady);
        Assert.IsFalse(main.ShowModelStopped);
        Assert.IsFalse(main.HasModelError);

        // FR-210: a modello acceso si può fermare, e Avvia non serve.
        Assert.IsFalse(main.StartModelCommand.CanExecute(null));
        Assert.IsTrue(main.StopModelCommand.CanExecute(null));
        await main.StopModelCommand.ExecuteAsync(null);
        Assert.IsTrue(main.IsModelStopped);
        Assert.IsFalse(main.StopModelCommand.CanExecute(null));
        Assert.IsTrue(main.StartModelCommand.CanExecute(null));

        host.CanStart = false;
        Assert.IsFalse(new MainViewModel(host, f.Chat, f.History, f.Recipes, f.Settings, f.Records, f.Get<ModelCatalog>()).StartModelCommand.CanExecute(null));
    }
}
