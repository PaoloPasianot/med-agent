using System.Globalization;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedAgent.Core.Browser;
using MedAgent.Core.Configuration;
using MedAgent.Presentation.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Windows.ApplicationModel.Resources;

namespace MedAgent.App.Services;

/// <summary>
/// Il browser di MedAgent (FR-320 … FR-325): WebView2 nella pagina <em>Browser</em>, lo stesso per il medico
/// e per l'agente. Le pagine che aprono un'altra finestra la aprono sopra; chiusa quella, torna la pagina di
/// prima. I documenti scaricati vanno nella cartella di arrivo. Alle domande di una pagina (Conferma, Esci
/// senza salvare) risponde sempre il medico.
/// </summary>
public sealed partial class BrowserHost : ObservableObject, IBrowserHost, IBrowserProfile
{
    private const int MaxWindows = 5;

    // Una finestra ridotta a icona non deve rallentare le pagine: un lavoro può girare di notte.
    private const string BrowserArguments = "--disable-background-timer-throttling --disable-renderer-backgrounding";
    private const string DownloadThisPage =
        "(()=>{const a=document.createElement('a');a.href=location.href;a.download='';document.documentElement.appendChild(a);a.click();a.remove()})()";

    private static readonly TimeSpan OpenTime = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ScriptTime = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan DownloadTime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan DoctorTime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ActingTime = TimeSpan.FromSeconds(30);

    // Solo documenti: un programma scaricato da una pagina non deve arrivare sul PC da qui.
    private static readonly HashSet<string> DocumentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".docx", ".doc", ".odt", ".rtf", ".txt", ".csv", ".xlsx", ".xls", ".xml", ".p7m",
        ".png", ".jpg", ".jpeg", ".tif", ".tiff", ".dcm",
    };

    private readonly AppPaths _paths;
    private readonly MedAgentOptions _options;
    private readonly ResourceLoader _resources = new();
    private readonly List<Page> _pages = [];
    private readonly List<string> _notices = [];
    private readonly List<Task> _downloads = [];
    private DispatcherQueue? _queue;
    private Panel? _stage;
    private CoreWebView2Environment? _environment;
    private Task<Page>? _starting;
    private Task _opening = Task.CompletedTask;
    private long _lastAgentUse = long.MinValue / 2;
    private int _downloadCount;
    private volatile Uri? _address;

    public BrowserHost(AppPaths paths, MedAgentOptions options)
    {
        _paths = paths;
        _options = options;
    }

    /// <summary>Una pagina, o una finestra aperta da una pagina.</summary>
    private sealed class Page(WebView2 view, Uri? opener)
    {
        public WebView2 View { get; } = view;

        /// <summary>La pagina che ha aperto questa finestra.</summary>
        public Uri? Opener { get; } = opener;

        public ulong Navigation { get; set; }

        /// <summary>Finisce quando la navigazione in corso ha una risposta: prima c'è ancora la pagina vecchia.</summary>
        public TaskCompletionSource Answer { get; set; } = Completed();

        /// <summary>Finisce quando la pagina chiesta con <see cref="OpenAsync"/> è aperta; il testo dice perché no.</summary>
        public TaskCompletionSource<string?>? Loaded { get; set; }

        /// <summary>L'indirizzo del PDF già scaricato.</summary>
        public string SavedDocument { get; set; } = "";

        private static TaskCompletionSource Completed()
        {
            var done = new TaskCompletionSource();
            done.SetResult();
            return done;
        }
    }

    /// <summary>La pagina sta chiedendo qualcosa al medico.</summary>
    public event EventHandler? DoctorNeeded;

    public Uri? Address => _address;

    // ------------------------------------------------------------------ la barra degli indirizzi

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(GoCommand))]
    public partial string AddressText { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial bool CanGoBack { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ForwardCommand))]
    public partial bool CanGoForward { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ReloadCommand))]
    [NotifyPropertyChangedFor(nameof(HasNoPage))]
    public partial bool HasPage { get; set; }

    public bool HasNoPage => !HasPage;

    /// <summary>È davanti una finestra aperta da un'altra pagina.</summary>
    [ObservableProperty]
    public partial bool HasWindow { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>Dove vanno le parole che si cercano: si legge sotto la casella, prima di scrivere (FR-326).</summary>
    [ObservableProperty]
    public partial string SearchNote { get; set; } = "";

    /// <summary>Il motore si sceglie nelle impostazioni: si rilegge ogni volta che la pagina si mostra.</summary>
    public void RefreshSearchNote() => SearchNote = string.Format(
        CultureInfo.CurrentCulture, _resources.GetString("BrowserSearchNote"), WebSearch.EngineOrDefault(_options.Tools.SearchEngine));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string Message { get; set; } = "";

    public bool HasMessage
    {
        get => Message.Length > 0;
        set
        {
            if (!value)
            {
                Message = "";
            }
        }
    }

    [RelayCommand(CanExecute = nameof(CanGo))]
    private async Task GoAsync()
    {
        var entry = WebSearch.Resolve(AddressText, _options.Tools.SearchEngine);
        if (entry.Address is not { } address)
        {
            Message = entry.Refusal;
            return;
        }

        try
        {
            Message = "";
            (await CurrentAsync()).View.CoreWebView2.Navigate(address.AbsoluteUri);
        }
        catch (BrowserException e)
        {
            Message = e.Message;
        }
    }

    private bool CanGo() => !string.IsNullOrWhiteSpace(AddressText);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back() => _pages[^1].View.GoBack();

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Forward() => _pages[^1].View.GoForward();

    [RelayCommand(CanExecute = nameof(HasPage))]
    private void Reload() => _pages[^1].View.Reload();

    [RelayCommand]
    private void CloseWindow()
    {
        if (_pages.Count > 1)
        {
            Remove(_pages[^1]);
        }
    }

    /// <summary>Il posto della finestra in cui stanno le pagine.</summary>
    public void Attach(Panel stage)
    {
        ArgumentNullException.ThrowIfNull(stage);
        _stage = stage;
        _queue = stage.DispatcherQueue;
    }

    /// <summary>Chiude il motore delle pagine, con la finestra di MedAgent.</summary>
    public void Close()
    {
        while (_pages.Count > 0)
        {
            Remove(_pages[^1]);
        }
    }

    // ------------------------------------------------------------------ quello che usa l'agente

    public Task OpenAsync(Uri address, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(address);
        return OnWindowAsync(async () =>
        {
            while (_pages.Count > 1)
            {
                Remove(_pages[^1]);
            }

            var page = await CurrentAsync();
            var downloads = _downloadCount;
            var loaded = new TaskCompletionSource<string?>();
            page.Loaded = loaded;
            page.View.CoreWebView2.Navigate(address.AbsoluteUri);
            string? problem;
            try
            {
                problem = await loaded.Task.WaitAsync(OpenTime, cancellationToken);
            }
            catch (TimeoutException)
            {
                // Una pagina che continua a caricare qualcosa si può leggere lo stesso, se ha risposto.
                problem = page.Answer.Task.IsCompleted ? null : $"{address.IdnHost} non risponde.";
            }
            finally
            {
                page.Loaded = null;
            }

            // Un indirizzo che è un file da scaricare non apre nessuna pagina, e va bene così.
            return problem is null || _downloadCount > downloads ? "" : throw new BrowserException(problem);
        });
    }

    public Task<string> RunAsync(string script, CancellationToken cancellationToken = default) => OnWindowAsync(async () =>
    {
        await _opening.WaitAsync(AnswerTime, cancellationToken);
        var page = await CurrentAsync();
        try
        {
            // Dopo un clic che cambia pagina si legge quella nuova, non quella che sta per sparire.
            await page.Answer.Task.WaitAsync(AnswerTime, cancellationToken);
        }
        catch (TimeoutException)
        {
            throw new BrowserException("la pagina non risponde.");
        }

        try
        {
            return await page.View.CoreWebView2.ExecuteScriptAsync(script).AsTask(cancellationToken).WaitAsync(ScriptTime, cancellationToken);
        }
        catch (TimeoutException)
        {
            throw new BrowserException("la pagina non risponde: forse aspetta una risposta del medico.");
        }
    });

    public Task<IReadOnlyList<string>> TakeNoticesAsync(CancellationToken cancellationToken = default) => OnWindowAsync(async () =>
    {
        if (_pages.Count > 0)
        {
            await SaveDocumentAsync(_pages[^1], cancellationToken);
        }

        try
        {
            await Task.WhenAll(_downloads).WaitAsync(DownloadTime, cancellationToken);
        }
        catch (TimeoutException)
        {
            _notices.Add("Un file si sta ancora scaricando.");
        }

        _downloads.RemoveAll(download => download.IsCompleted);
        IReadOnlyList<string> taken = [.. _notices];
        _notices.Clear();
        return taken;
    });

    public Task ClearAsync() => OnWindowAsync(async () =>
    {
        while (_pages.Count > 1)
        {
            Remove(_pages[^1]);
        }

        var core = (await CurrentAsync()).View.CoreWebView2;
        await core.Profile.ClearBrowsingDataAsync();
        core.Navigate("about:blank");
        return "";
    });

    /// <summary>Un PDF aperto al posto di una pagina: l'agente lo può leggere solo da un file (FR-325).</summary>
    private async Task SaveDocumentAsync(Page page, CancellationToken cancellationToken)
    {
        var core = page.View.CoreWebView2;
        if (page.SavedDocument == core.Source || await core.ExecuteScriptAsync("document.contentType") != "\"application/pdf\"")
        {
            return;
        }

        page.SavedDocument = core.Source;
        var before = _downloadCount;
        await core.ExecuteScriptAsync(DownloadThisPage);
        for (var i = 0; i < 50 && _downloadCount == before; i++)
        {
            await Task.Delay(100, cancellationToken);
        }
    }

    // ------------------------------------------------------------------ le pagine

    /// <summary>La pagina davanti; se non ce n'è ancora una, accende il motore.</summary>
    private async Task<Page> CurrentAsync()
    {
        if (_pages.Count > 0)
        {
            return _pages[^1];
        }

        _starting ??= AddAsync(null);
        try
        {
            return await _starting;
        }
        finally
        {
            _starting = null;
        }
    }

    private async Task<Page> AddAsync(Uri? opener)
    {
        var stage = _stage ?? throw new BrowserException("la finestra di MedAgent non è aperta.");
        var view = new WebView2();
        try
        {
            _environment ??= await CoreWebView2Environment.CreateWithOptionsAsync(null, _paths.BrowserDirectory, new CoreWebView2EnvironmentOptions
            {
                Language = "it-IT",
                AdditionalBrowserArguments = BrowserArguments,

                // I rapporti di un arresto anomalo restano sul PC: potrebbero contenere dati dei pazienti.
                IsCustomCrashReportingEnabled = true,
            });
            stage.Children.Add(view);
            await view.EnsureCoreWebView2Async(_environment);
        }
        catch (Exception e) when (e is COMException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            stage.Children.Remove(view);
            throw new BrowserException("il browser non parte. Serve WebView2, il motore di Microsoft Edge: " + e.Message, e);
        }

        var page = new Page(view, opener);
        var core = view.CoreWebView2;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.IsGeneralAutofillEnabled = false;
        core.Settings.IsPasswordAutosaveEnabled = false;
        core.NavigationStarting += (_, e) => OnNavigationStarting(page, e);
        core.ContentLoading += (_, _) =>
        {
            Message = "";   // riguardava la pagina di prima
            page.Answer.TrySetResult();
        };
        core.SourceChanged += (_, e) => OnSourceChanged(page, e);
        core.NavigationCompleted += (_, e) => OnNavigationCompleted(page, e);
        core.HistoryChanged += (_, _) => Refresh();
        core.NewWindowRequested += async (_, e) => await OpenWindowAsync(page, e);
        core.WindowCloseRequested += (_, _) => CloseByPage(page);
        core.DownloadStarting += (_, e) => OnDownloadStarting(e);
        core.ScriptDialogOpening += async (_, e) => await AnswerPageAsync(e);
        core.LaunchingExternalUriScheme += (_, e) => OnExternalProgram(e);
        core.PermissionRequested += (_, e) => OnPermissionRequested(e);
        core.ProcessFailed += (_, e) => OnProcessFailed(page, e);
        _pages.Add(page);
        Refresh();
        return page;
    }

    private void Remove(Page page)
    {
        _pages.Remove(page);
        _stage?.Children.Remove(page.View);
        page.Answer.TrySetResult();
        page.Loaded?.TrySetResult("la pagina si è chiusa.");
        page.View.Close();
        Refresh();
    }

    private void CloseByPage(Page page)
    {
        // Si chiudono da sole solo le finestre aperte da un'altra pagina.
        if (_pages.IndexOf(page) > 0)
        {
            Remove(page);
        }
    }

    private void Refresh()
    {
        var page = _pages.Count > 0 ? _pages[^1] : null;
        _address = page is null ? null : AddressOf(page);
        HasPage = _address is not null;
        HasWindow = _pages.Count > 1;
        CanGoBack = page?.View.CoreWebView2.CanGoBack == true;
        CanGoForward = page?.View.CoreWebView2.CanGoForward == true;
        AddressText = _address?.AbsoluteUri ?? AddressText;
    }

    /// <summary>L'indirizzo che conta per l'autorizzazione: per una finestra senza indirizzo suo, quello di chi l'ha aperta.</summary>
    private static Uri? AddressOf(Page page)
    {
        var source = page.View.CoreWebView2.Source;
        if (source.StartsWith("blob:", StringComparison.OrdinalIgnoreCase))
        {
            source = source[5..];
        }

        return Uri.TryCreate(source, UriKind.Absolute, out var address) && address.Scheme != "about" ? address : page.Opener;
    }

    // ------------------------------------------------------------------ navigare

    private void OnNavigationStarting(Page page, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var address) || !(BrowserTools.IsWeb(address) || address.Scheme is "about" or "blob"))
        {
            e.Cancel = true;
            if (address?.Scheme == Uri.UriSchemeHttp && !e.IsRedirected)
            {
                // Quasi tutti i siti che usano ancora http rispondono anche in https: si prova quello.
                page.View.CoreWebView2.Navigate(new UriBuilder(address) { Scheme = Uri.UriSchemeHttps, Port = address.IsDefaultPort ? -1 : address.Port }.Uri.AbsoluteUri);
                return;
            }

            var problem = $"MedAgent apre solo pagine https: {address?.Scheme}://{address?.IdnHost} no.";
            AddNotice(problem);
            page.Loaded?.TrySetResult(problem);
            return;
        }

        page.Navigation = e.NavigationId;
        if (page.Answer.Task.IsCompleted)
        {
            page.Answer = new TaskCompletionSource();
        }

        IsLoading = true;
    }

    private void OnSourceChanged(Page page, CoreWebView2SourceChangedEventArgs e)
    {
        if (e.IsNewDocument)
        {
            page.SavedDocument = "";
        }
        else
        {
            page.Loaded?.TrySetResult(null);
        }

        Refresh();
    }

    private void OnNavigationCompleted(Page page, CoreWebView2NavigationCompletedEventArgs e)
    {
        if (e.NavigationId != page.Navigation)
        {
            return;   // ne è già partita un'altra
        }

        page.Answer.TrySetResult();
        IsLoading = false;

        // Una pagina di errore del sito (404, 500) è comunque una pagina: si legge che cosa dice.
        var problem = e.IsSuccess || e.HttpStatusCode > 0 ? null : Explain(e.WebErrorStatus);
        if (page.Loaded is not null)
        {
            page.Loaded.TrySetResult(problem);
        }

        Refresh();
    }

    private static string Explain(CoreWebView2WebErrorStatus status) => status switch
    {
        CoreWebView2WebErrorStatus.HostNameNotResolved => "il sito non esiste, o il PC non è in rete.",
        CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.ServerUnreachable
            => "il sito non si raggiunge.",
        CoreWebView2WebErrorStatus.Timeout => "il sito non ha risposto in tempo.",
        CoreWebView2WebErrorStatus.CertificateCommonNameIsIncorrect or CoreWebView2WebErrorStatus.CertificateExpired
            or CoreWebView2WebErrorStatus.CertificateIsInvalid or CoreWebView2WebErrorStatus.CertificateRevoked
            => "il certificato del sito non è valido: potrebbe non essere il sito vero.",
        CoreWebView2WebErrorStatus.ClientCertificateContainsErrors => "il sito vuole un certificato del medico, come la tessera CNS.",
        CoreWebView2WebErrorStatus.OperationCanceled => "l'apertura è stata annullata.",
        _ => $"la pagina non si apre ({status}).",
    };

    private async Task OpenWindowAsync(Page opener, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (!e.IsUserInitiated && !IsAgentActing)
        {
            Message = "La pagina voleva aprire da sola un'altra finestra: bloccata.";
            return;
        }

        if (_pages.Count >= MaxWindows)
        {
            AddNotice("La pagina ha aperto troppe finestre: questa no.");
            return;
        }

        using var deferral = e.GetDeferral();
        var opening = new TaskCompletionSource();
        _opening = opening.Task;
        try
        {
            var page = await AddAsync(AddressOf(opener));
            page.Answer = new TaskCompletionSource();
            e.NewWindow = page.View.CoreWebView2;
            if (e.Uri is "" or "about:blank")
            {
                page.Answer.TrySetResult();
            }
        }
        catch (BrowserException problem)
        {
            AddNotice(problem.Message);
        }
        finally
        {
            deferral.Complete();
            opening.TrySetResult();
        }
    }

    private void OnExternalProgram(CoreWebView2LaunchingExternalUriSchemeEventArgs e)
    {
        // Da una pagina non si avviano programmi mentre agisce l'agente; al medico lo chiede Edge.
        if (IsAgentActing)
        {
            e.Cancel = true;
            AddNotice("La pagina voleva avviare un programma del PC: bloccato.");
        }
    }

    private void OnPermissionRequested(CoreWebView2PermissionRequestedEventArgs e)
    {
        if (e.PermissionKind == CoreWebView2PermissionKind.MultipleAutomaticDownloads)
        {
            // Quali file passano lo decide OnDownloadStarting: senza questo, dal secondo in poi resterebbero fermi.
            e.State = CoreWebView2PermissionState.Allow;
        }
        else if (IsAgentActing)
        {
            // Posizione, microfono, notifiche: li concede solo il medico, quando usa lui la pagina.
            e.State = CoreWebView2PermissionState.Deny;
            e.SavesInProfile = false;
            AddNotice($"La pagina ha chiesto un permesso ({e.PermissionKind}): negato.");
        }
    }

    private void OnProcessFailed(Page page, CoreWebView2ProcessFailedEventArgs e)
    {
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            Close();
            _environment = null;
            AddNotice("Il motore delle pagine si è chiuso. Riapri la pagina.");
        }
        else if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
        {
            page.Answer.TrySetResult();
            AddNotice("La pagina si è bloccata ed è stata ricaricata.");
            page.View.Reload();
        }
    }

    // ------------------------------------------------------------------ scaricare

    private void OnDownloadStarting(CoreWebView2DownloadStartingEventArgs e)
    {
        e.Handled = true;
        _downloadCount++;
        var name = Path.GetFileName(e.ResultFilePath);
        if (!DocumentTypes.Contains(Path.GetExtension(name)))
        {
            e.Cancel = true;
            AddNotice($"Non scaricato: {name}. MedAgent scarica solo documenti.");
            return;
        }

        Directory.CreateDirectory(_paths.InboxDirectory);
        var path = Path.Combine(_paths.InboxDirectory, name);
        for (var number = 2; File.Exists(path); number++)
        {
            path = Path.Combine(_paths.InboxDirectory, $"{Path.GetFileNameWithoutExtension(name)} ({number}){Path.GetExtension(name)}");
        }

        e.ResultFilePath = path;
        var done = new TaskCompletionSource();
        _downloads.Add(done.Task);
        e.DownloadOperation.StateChanged += (operation, _) =>
        {
            if (operation.State == CoreWebView2DownloadState.InProgress)
            {
                return;
            }

            AddNotice(operation.State == CoreWebView2DownloadState.Completed ? $"Scaricato: {path}" : $"Non scaricato: {name} ({operation.InterruptReason}).");
            done.TrySetResult();
        };
    }

    // ------------------------------------------------------------------ le domande di una pagina

    private async Task AnswerPageAsync(CoreWebView2ScriptDialogOpeningEventArgs e)
    {
        using var deferral = e.GetDeferral();
        try
        {
            var acting = IsAgentActing;
            var message = e.Kind == CoreWebView2ScriptDialogKind.Beforeunload ? "La pagina ha modifiche non salvate. Uscire lo stesso?" : e.Message;
            if (message.Length > 500)
            {
                message = message[..500] + "…";
            }

            if (acting && e.Kind == CoreWebView2ScriptDialogKind.Alert)
            {
                // Un avviso ha solo OK: si legge e si va avanti.
                e.Accept();
                AddNotice($"La pagina avvisa: «{message}»");
                return;
            }

            var (accepted, text) = await AskDoctorAsync(e, message, acting);
            if (accepted)
            {
                e.ResultText = text;
                e.Accept();
            }

            if (acting)
            {
                AddNotice($"La pagina ha chiesto: «{message}». Il medico ha risposto {(accepted ? "sì" : "no")}.");
            }
        }
        catch (COMException problem)
        {
            // Un altro dialogo è già aperto: alla pagina si risponde di no.
            AddNotice("La pagina ha chiesto qualcosa ma non è stato possibile mostrarlo: " + problem.Message);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async Task<(bool Accepted, string Text)> AskDoctorAsync(CoreWebView2ScriptDialogOpeningEventArgs e, string message, bool acting)
    {
        var content = new StackPanel { Spacing = 12 };
        content.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap });
        var box = new TextBox { Text = e.DefaultText };
        if (e.Kind == CoreWebView2ScriptDialogKind.Prompt)
        {
            content.Children.Add(box);
        }

        var site = Uri.TryCreate(e.Uri, UriKind.Absolute, out var address) && address.IdnHost.Length > 0 ? address.IdnHost : "La pagina";
        var dialog = new ContentDialog
        {
            XamlRoot = _stage!.XamlRoot,
            Title = $"{site} {(e.Kind == CoreWebView2ScriptDialogKind.Alert ? "avvisa" : "chiede")}",
            Content = content,
            PrimaryButtonText = _resources.GetString("DialogOk"),
            CloseButtonText = e.Kind == CoreWebView2ScriptDialogKind.Alert ? "" : _resources.GetString("DialogCancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (acting)
        {
            // Se nessuno risponde il lavoro non resta fermo per sempre: vale Annulla.
            DoctorNeeded?.Invoke(this, EventArgs.Empty);
            var timer = _queue!.CreateTimer();
            (timer.Interval, timer.IsRepeating) = (DoctorTime, false);
            timer.Tick += (_, _) => dialog.Hide();
            dialog.Closed += (_, _) => timer.Stop();
            timer.Start();
        }

        return (await dialog.ShowAsync() == ContentDialogResult.Primary, box.Text);
    }

    // ------------------------------------------------------------------ in comune

    /// <summary>La pagina la sta usando l'agente, non il medico.</summary>
    private bool IsAgentActing => Environment.TickCount64 - _lastAgentUse < ActingTime.TotalMilliseconds;

    /// <summary>Una cosa successa intorno alla pagina: la legge il medico, e l'agente se la pagina la sta usando lui.</summary>
    private void AddNotice(string text)
    {
        Message = text;
        if (IsAgentActing)
        {
            _notices.Add(text);
        }
    }

    private Task<T> OnWindowAsync<T>(Func<Task<T>> action)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var queued = _queue?.TryEnqueue(async () =>
        {
            _lastAgentUse = Environment.TickCount64;
            try
            {
                done.SetResult(await action());
            }
            catch (OperationCanceledException e)
            {
                done.SetCanceled(e.CancellationToken);
            }
            catch (BrowserException e)
            {
                done.SetException(e);
            }
#pragma warning disable CA1031 // Un errore del motore non deve chiudere la finestra: arriva a chi ha chiesto.
            catch (Exception e)
#pragma warning restore CA1031
            {
                done.SetException(new BrowserException("il browser non risponde: " + e.Message, e));
            }
        });
        if (queued != true)
        {
            done.SetException(new BrowserException("la finestra di MedAgent non è aperta."));
        }

        return done.Task;
    }
}
