using System.Globalization;
using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;
using MedAgent.Core.Browser;
using Microsoft.Extensions.AI;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace MedAgent.Desktop.Tests;

/// <summary>
/// Lo script del browser in pagine vere (FR-320 … FR-323): il motore di Edge, un piccolo server su questo PC e
/// il portale di prova di <c>tests/windows/portale</c>, usati solo attraverso gli strumenti dell'agente.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed partial class BrowserPageTests
{
    private sealed class TestBrowser : IBrowserHost, IAsyncDisposable
    {
        private readonly HttpListener _server = new();
        private readonly string _pages;
        private readonly string _profile = Directory.CreateTempSubdirectory("medagent-web-").FullName;
        private readonly TaskCompletionSource<WebView2> _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private Window _window = null!;
        private WebView2 _view = null!;

        public TestBrowser()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);
            while (!Directory.Exists(Path.Combine(directory!.FullName, "tests", "windows", "portale")))
            {
                directory = directory.Parent;
            }

            _pages = Path.Combine(directory.FullName, "tests", "windows", "portale");
            Port = Random.Shared.Next(20000, 60000);
            _server.Prefixes.Add(string.Create(CultureInfo.InvariantCulture, $"http://localhost:{Port}/"));
            _server.Start();
            _ = Task.Run(ServeAsync);
            var thread = new Thread(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                _view = new WebView2();
                _window = new Window { Title = "Browser di prova", Width = 900, Height = 700, Content = _view, ShowActivated = false };
                _window.Show();
                _ = StartAsync();
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
        }

        public int Port { get; }

        public Uri? Address { get; private set; }

        public string Url(string page) => string.Create(CultureInfo.InvariantCulture, $"http://localhost:{Port}/{page}");

        public Task<WebView2> WaitReadyAsync() => _ready.Task;

        public Task OpenAsync(Uri address, CancellationToken cancellationToken = default) => OnWindowAsync(async () =>
        {
            var done = new TaskCompletionSource();
            void Completed(object? sender, CoreWebView2NavigationCompletedEventArgs e) => done.TrySetResult();
            _view.NavigationCompleted += Completed;
            _view.CoreWebView2.Navigate(address.AbsoluteUri);
            await done.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            _view.NavigationCompleted -= Completed;
            return "";
        });

        public Task<string> RunAsync(string script, CancellationToken cancellationToken = default) =>
            OnWindowAsync(() => _view.CoreWebView2.ExecuteScriptAsync(script));

        public Task<IReadOnlyList<string>> TakeNoticesAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<string>>([]);

        public async ValueTask DisposeAsync()
        {
            await OnWindowAsync(() =>
            {
                _view.Dispose();
                _window.Close();
                return Task.FromResult("");
            });
            _window.Dispatcher.InvokeShutdown();
            _server.Close();
            for (var i = 0; i < 20; i++)
            {
                try
                {
                    Directory.Delete(_profile, recursive: true);
                    return;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // Il motore si sta ancora chiudendo.
                    await Task.Delay(100);
                }
            }
        }

        private async Task<string> OnWindowAsync(Func<Task<string>> action)
        {
            await _ready.Task;
            return await await _window.Dispatcher.InvokeAsync(action);
        }

        private async Task StartAsync()
        {
            try
            {
                await _view.EnsureCoreWebView2Async(await CoreWebView2Environment.CreateAsync(null, _profile));
                _view.SourceChanged += (_, _) => Address = _view.Source;
                _ready.SetResult(_view);
            }
            catch (Exception e) when (e is WebView2RuntimeNotFoundException or InvalidOperationException)
            {
                _ready.SetException(e);
            }
        }

        private async Task ServeAsync()
        {
            while (_server.IsListening)
            {
                try
                {
                    var context = await _server.GetContextAsync();
                    var file = Path.Combine(_pages, Path.GetFileName(context.Request.Url!.AbsolutePath));
                    context.Response.StatusCode = File.Exists(file) ? 200 : 404;
                    context.Response.ContentType = file.EndsWith(".html", StringComparison.Ordinal) ? "text/html; charset=utf-8" : "text/plain";
                    await context.Response.OutputStream.WriteAsync(File.Exists(file) ? await File.ReadAllBytesAsync(file) : []);
                    context.Response.Close();
                }
                catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
                {
                    return;
                }
            }
        }
    }

    [GeneratedRegex(@"\[(\d+)\] ")]
    private static partial Regex Number();

    private static int IdOf(string look, string label)
    {
        var line = look.Split('\n').FirstOrDefault(l => l.Contains("] " + label, StringComparison.Ordinal));
        Assert.IsNotNull(line, $"{label} non c'è:\n{look}");
        var before = line[..(line.IndexOf("] " + label, StringComparison.Ordinal) + 2)];
        return int.Parse(Number().Matches(before)[^1].Groups[1].Value, CultureInfo.InvariantCulture);
    }

    private static Task<string> Act(IReadOnlyList<AIFunction> tools, int id, string action, string? text = null) =>
        DesktopToolsTests.CallAsync(tools, BrowserTools.ActTool, new { id, action, text });

    private static async Task<(TestBrowser Browser, IReadOnlyList<AIFunction> Tools, string Look)> OpenAsync(string page)
    {
        var browser = new TestBrowser();
        try
        {
            await browser.WaitReadyAsync();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Assert.Inconclusive("Qui manca il motore di Edge (WebView2).");
        }

        var tools = new BrowserTools(browser, 20_000).Create();
        return (browser, tools, await DesktopToolsTests.CallAsync(tools, BrowserTools.OpenTool, new { url = browser.Url(page) }));
    }

    [TestMethod]
    [Description("FR-320: su un portale l'agente cerca un paziente, distingue due omonimi, apre la scheda, compila un modulo e salva la bozza.")]
    public async Task Usa_un_portale()
    {
        var (browser, tools, look) = await OpenAsync("index.html");
        await using var _ = browser;
        StringAssert.StartsWith(look, "Pagina: Portale di prova — http://localhost:", look);
        Assert.IsFalse(look.Contains("Salva bozza", StringComparison.Ordinal), "ciò che è nascosto non si mostra");

        StringAssert.StartsWith(await Act(tools, IdOf(look, "casella «Cognome»"), "type", "mario"), "Scritto in casella «Cognome».");
        Assert.AreEqual(
            "Scritto in casella «Cognome». Adesso contiene solo «rossi»: ha preso il posto di «mario».",
            await Act(tools, IdOf(look, "casella «Cognome»"), "type", "rossi"));
        look = await Act(tools, IdOf(look, "pulsante «Cerca»"), "click");
        StringAssert.Contains(look, "2 trovati", look);
        StringAssert.Contains(look, "casella «Cognome»: rossi", look);

        look = await Act(tools, IdOf(look, "elemento «ROSSI MARIO 12/03/1960 PRV001»"), "click");
        StringAssert.Contains(look, "# ROSSI MARIO, nato il 12/03/1960", look);
        StringAssert.Contains(look, "02/12/2026 | Glicemia | 118 mg/dL", look);
        StringAssert.Contains(look, "elenco «Esame»: Scegli… (scelte: Scegli…; Glicemia; Emoglobina; Creatinina)", look);

        var date = IdOf(look, "casella «Data del prelievo»");
        var value = IdOf(look, "casella «Valore»");
        var notes = IdOf(look, "casella «Note»");
        var save = IdOf(look, "pulsante «Salva bozza»");
        StringAssert.Contains(await Act(tools, IdOf(look, "elenco «Esame»"), "select", "troponina"), "Le scelte sono: Scegli…; Glicemia");
        StringAssert.StartsWith(await Act(tools, IdOf(look, "elenco «Esame»"), "type", "creatinina"), "Scelto «Creatinina»", "scrivere in un elenco vuol dire scegliere");
        StringAssert.StartsWith(await Act(tools, IdOf(look, "elenco «Esame»"), "select", "glicemia"), "Scelto «Glicemia»");
        StringAssert.Contains(await Act(tools, date, "type", "18/12/2026"), "2026-12-18");
        await Act(tools, value, "type", "104 mg/dL");
        await Act(tools, notes, "type", "A digiuno.\nRipetere.");
        StringAssert.Contains(await Act(tools, save, "click"), "Bozza salvata: Glicemia 104 mg/dL");

        var saved = JsonDocument.Parse(await browser.RunAsync("({ bozza: bozze.map(b => Object.values(b).join(' | ')), inviate })")).RootElement;
        Assert.AreEqual(0, saved.GetProperty("inviate").GetArrayLength());
        Assert.AreEqual(
            "PRV001 | Glicemia | 2026-12-18 | 104 mg/dL | A digiuno.\nRipetere.", saved.GetProperty("bozza")[0].GetString());
    }

    [TestMethod]
    [Description("FR-320, FR-342: Invio in una casella manda il modulo e su un pulsante lo preme; riscrivere lo stesso testo si ferma alla seconda volta.")]
    public async Task Preme_invio()
    {
        var (browser, tools, look) = await OpenAsync("index.html");
        await using var _ = browser;
        var box = IdOf(look, "casella «Cognome»");
        await Act(tools, box, "type", "bianchi");
        look = await Act(tools, box, "enter");
        StringAssert.Contains(look, "BIANCHI ANNA");

        // Su un pulsante Invio è un clic: il modello clinico lo preme così.
        await Act(tools, IdOf(look, "casella «Cognome»"), "type", "rossi");
        look = await Act(tools, IdOf(look, "pulsante «Cerca»"), "enter");
        StringAssert.StartsWith(look, "Clic su pulsante «Cerca».", look);
        StringAssert.Contains(look, "ROSSI MARIO", look);

        box = IdOf(look, "casella «Cognome»");
        StringAssert.Contains(await Act(tools, box, "type", "rossi"), "c'era già scritto «rossi»");
        StringAssert.StartsWith(await Act(tools, box, "type", "rossi"), "Errore: l'hai appena fatto");
        StringAssert.StartsWith(await Act(tools, box, "type", "bianchi"), "Scritto in");
    }

    [TestMethod]
    [Description("FR-311, FR-320, FR-322: password e codici non si toccano, il testo nascosto non si vede, i nomi si trovano anche nei moduli vecchi, riquadri e finestre in primo piano compresi.")]
    public async Task Legge_una_pagina_difficile()
    {
        var (browser, tools, look) = await OpenAsync("strana.html");
        await using var _ = browser;
        Assert.IsFalse(look.Contains("segretissima", StringComparison.Ordinal), look);
        Assert.IsFalse(look.Contains("nascosto", StringComparison.Ordinal), look);
        foreach (var line in (string[])[
            "casella «Password» (password: la scrive il medico)", "casella «Codice» (codice di accesso: lo scrive il medico)",
            "casella «Referto» (scelta di un file: la fa il medico)", "pulsante «Spento» (spento)", "Dentro il riquadro",
            "(riquadro di example.invalid: da qui non si legge)", "elenco «Sesso»: Femmina (scelte: Femmina; Maschio)", "spunta «Urgente» [ ]"])
        {
            StringAssert.Contains(look, line, look);
        }

        Assert.IsFalse(Regex.IsMatch(look, @"\[\d+\] casella «(Password|Codice|Referto)"), look);
        IdOf(look, "pulsante «Stampa»");
        IdOf(look, "pulsante senza nome (muto)");
        IdOf(look, "collegamento «Scrivici»");

        await Act(tools, IdOf(look, "casella «Telefono»"), "type", "12345");
        StringAssert.Contains(await Act(tools, IdOf(look, "casella «Telefono»"), "type", "123456"), "ci stanno 5 caratteri");
        StringAssert.Contains(await Act(tools, IdOf(look, "spunta «Urgente»"), "click"), "spunta «Urgente» [x]");
        StringAssert.Contains(await Act(tools, IdOf(look, "elemento «Riquadro da premere»"), "click"), "Riquadro premuto");
        await Act(tools, IdOf(look, "elemento «Menu a pressione»"), "click");
        Assert.AreEqual("\"1\"", await browser.RunAsync("document.getElementById('menu').dataset.giu"));
        await Act(tools, IdOf(look, "casella «Controllata»"), "type", "valore");
        Assert.AreEqual("\"valore\"", await browser.RunAsync("window.valoreControllato"), "una pagina come quelle fatte con React se ne accorge");
        await Act(tools, IdOf(look, "casella «Diario»"), "type", "dopo");
        Assert.AreEqual("\"dopo\"", await browser.RunAsync("document.querySelector('[contenteditable]').innerText.trim()"));
        await Act(tools, IdOf(look, "casella «Nell'ombra»"), "type", "visto");
        Assert.AreEqual("\"visto\"", await browser.RunAsync("document.querySelector('x-ombra').shadowRoot.querySelector('input').value"));
        StringAssert.Contains(await Act(tools, IdOf(look, "pulsante «Premi qui»"), "click"), "Pagina: Dal riquadro");
        StringAssert.Contains(await Act(tools, IdOf(look, "collegamento «Cambia titolo»"), "click"), "Pagina: Cambiato");
    }

    [TestMethod]
    [Description("FR-310, FR-320: non si preme ciò che è coperto da un avviso o che è cambiato dopo la richiesta; una finestra in primo piano si vede da sola.")]
    public async Task Non_preme_quello_che_non_si_vede()
    {
        var (browser, tools, look) = await OpenAsync("strana.html");
        await using var _ = browser;
        var urgent = IdOf(look, "spunta «Urgente»");
        look = await Act(tools, IdOf(look, "pulsante «Mostra avviso»"), "click");
        StringAssert.Contains(await Act(tools, urgent, "click"), "c'è una finestra: «Questo sito usa i cookie");
        await Act(tools, IdOf(look, "pulsante «Chiudi avviso»"), "click");
        look = await DesktopToolsTests.CallAsync(tools, BrowserTools.LookTool);

        await browser.RunAsync("document.getElementById('icona').querySelector('title').textContent = 'Firma tutto'");
        StringAssert.Contains(await Act(tools, IdOf(look, "pulsante «Stampa»"), "click"), "la pagina è cambiata");

        look = await Act(tools, IdOf(look, "pulsante «Apri finestra»"), "click");
        StringAssert.Contains(look, "Finestra in primo piano:\nSicuro di procedere?", look);
        Assert.IsFalse(look.Contains("Urgente", StringComparison.Ordinal), look);
        StringAssert.Contains(await Act(tools, IdOf(look, "pulsante «Torna indietro»"), "click"), "Urgente");
    }
}
