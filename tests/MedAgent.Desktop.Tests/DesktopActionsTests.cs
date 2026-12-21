using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using MedAgent.Core.Works;
using Microsoft.Extensions.AI;

namespace MedAgent.Desktop.Tests;

/// <summary>Il mouse, la scelta da un elenco, le azioni delicate, le finestre che si disegnano da sole e un programma vero (FR-330 … FR-332).</summary>
[TestClass]
[DoNotParallelize]
public sealed class DesktopActionsTests
{
    private const string FormTitle = "Modulo di prova MedAgent";
    private const string DrawnTitle = "Programma vecchio di prova";

    /// <summary>Una finestra nel suo thread, costruita da chi la usa.</summary>
    private sealed class Screen : IDisposable
    {
        private Window _window = null!;

        public Screen(Func<Window> build)
        {
            using var ready = new ManualResetEventSlim();
            var thread = new Thread(() =>
            {
                _window = build();
                _window.Loaded += (_, _) => ready.Set();
                _window.Show();
                _window.Activate();
                Dispatcher.Run();
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();
            Assert.IsTrue(ready.Wait(TimeSpan.FromSeconds(30)), "la finestra di prova non si è aperta");
        }

        public T Read<T>(Func<T> read) => _window.Dispatcher.Invoke(read);

        public void Dispose() => _window.Dispatcher.Invoke(() =>
        {
            _window.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });
    }

    /// <summary>Come i programmi vecchi: disegna tutto da sé e a Windows non dice niente.</summary>
    private sealed class Drawn : FrameworkElement
    {
        private static readonly Rect Button = new(300, 160, 180, 40);

        public string Pressed { get; private set; } = "";

        protected override void OnRender(DrawingContext drawingContext)
        {
            drawingContext.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
            drawingContext.DrawRectangle(Brushes.LightGray, new Pen(Brushes.Black, 1), Button);
            void Text(string text, double x, double y) => drawingContext.DrawText(
                new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 18, Brushes.Black, 1), new Point(x, y));
            Text("Scheda paziente", 20, 20);
            Text("Cognome", 20, 60);
            Text("BIANCHI", 300, 60);
            Text("Glicemia", 20, 100);
            Text("104 mg/dL", 300, 100);
            Text("Salva scheda", 330, 167);
            Text("Firma tutto", 20, 167);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) =>
            Pressed = Button.Contains(e.GetPosition(this)) ? "salva" : "altrove";
    }

    private static Window Form(StackPanel panel) => new() { Title = FormTitle, Width = 460, Height = 420, Content = panel, Topmost = true };

    private static ActionTarget Target(IReadOnlyList<AIFunction> tools, string name, Dictionary<string, object?> arguments) =>
        ToolMetadata.GetTargeter(tools.Single(t => t.Name == name))!(arguments)!;

    private static Task<string> Act(IReadOnlyList<AIFunction> tools, int id, string action, string? text = null) =>
        DesktopToolsTests.CallAsync(tools, DesktopTools.ActTool, new { id, action, text });

    private static Task<string> Look(IReadOnlyList<AIFunction> tools, string window) =>
        DesktopToolsTests.CallAsync(tools, DesktopTools.LookTool, new { window });

    [TestMethod]
    [Description("FR-310, FR-311, FR-331: doppio clic, clic destro ed elenco con il mouse; una password si vede ma non si può usare; un lavoro autorizzato passa da solo su «Salva» e si ferma su «Firma».")]
    public async Task Usa_un_modulo()
    {
        var pressed = new List<string>();
        ComboBox exam = null!;
        using var window = new Screen(() =>
        {
            var panel = new StackPanel();
            exam = new ComboBox { Margin = new Thickness(8), ItemsSource = (string[])["Glicemia", "Emoglobina", "Emoglobina glicata"] };
            AutomationProperties.SetName(exam, "Esame");
            var password = new PasswordBox { Margin = new Thickness(8), Password = "segretissima" };
            AutomationProperties.SetName(password, "Parola chiave");
            var list = new ListBox { Margin = new Thickness(8), ItemsSource = (string[])["ROSSI MARIO 1960", "ROSSI MARIO 1985"] };
            list.MouseDoubleClick += (_, _) => pressed.Add("aperto " + list.SelectedItem);
            list.MouseRightButtonUp += (_, _) => pressed.Add("destro");
            panel.Children.Add(exam);
            panel.Children.Add(password);
            panel.Children.Add(list);
            foreach (var name in (string[])["Salva", "Firma"])
            {
                var button = new Button { Content = name, Margin = new Thickness(8) };
                button.Click += (_, _) => pressed.Add(name);
                panel.Children.Add(button);
            }

            panel.Children.Add(new Button { Content = "Archivia", IsEnabled = false, Margin = new Thickness(8) });
            return Form(panel);
        });
        var tools = new DesktopTools(24_000).Create();
        var look = await Look(tools, FormTitle);
        Assert.IsFalse(look.Contains("segretissima", StringComparison.Ordinal), look);
        StringAssert.Contains(look, "Casella \"Parola chiave\" (password: la scrive il medico)", look);
        Assert.IsFalse(look.Contains("] Casella \"Parola chiave\"", StringComparison.Ordinal), look);
        StringAssert.Contains(look, "Pulsante \"Archivia\" (spento)", look);

        var list = DesktopToolsTests.IdOf(look, "Elenco a discesa \"Esame\"");
        StringAssert.StartsWith(await Act(tools, list, "select", "emoglobina"), "Scelto \"Emoglobina\"");
        Assert.AreEqual("Emoglobina", window.Read(() => exam.SelectedItem));

        // Battere «Glicemia» su un elenco sceglierebbe «Emoglobina», per via della «e»: scrivere qui vuol dire scegliere.
        look = await Look(tools, FormTitle);
        StringAssert.StartsWith(await Act(tools, DesktopToolsTests.IdOf(look, "Elenco a discesa \"Esame\""), "type", "Glicemia"), "Scelto \"Glicemia\"");
        Assert.AreEqual("Glicemia", window.Read(() => exam.SelectedItem));

        // Un programma già aperto, anche se non è nel menu Start, si può «aprire»: si guarda la sua finestra.
        StringAssert.StartsWith(await DesktopToolsTests.CallAsync(tools, DesktopTools.OpenTool, new { name = FormTitle }), "È già aperta. Finestra");
        Assert.IsFalse(Target(tools, DesktopTools.OpenTool, new() { ["name"] = FormTitle }).IsSensitive);
        look = await Look(tools, FormTitle);
        StringAssert.Contains(await Act(tools, DesktopToolsTests.IdOf(look, "Elenco a discesa \"Esame\""), "select", "troponina"), "Le scelte sono: Glicemia; Emoglobina; Emoglobina glicata");

        // Che cosa passerebbe da solo in un lavoro autorizzato per questo programma.
        look = await Look(tools, FormTitle);
        var save = DesktopToolsTests.IdOf(look, "Pulsante \"Salva\"");
        var sign = DesktopToolsTests.IdOf(look, "Pulsante \"Firma\"");
        var program = Target(tools, DesktopTools.ActTool, new() { ["id"] = save, ["action"] = "click" }).Places.Single().Name;
        var work = new Work { Programs = [program] };
        bool Allowed(string name, Dictionary<string, object?> arguments) => WorkAuthorization.Allows(work, Target(tools, name, arguments));
        Assert.IsTrue(Allowed(DesktopTools.ActTool, new() { ["id"] = save, ["action"] = "click" }));
        Assert.IsFalse(Allowed(DesktopTools.ActTool, new() { ["id"] = sign, ["action"] = "click" }));
        Assert.IsTrue(Allowed(DesktopTools.KeysTool, new() { ["window"] = FormTitle, ["keys"] = "tab shift+Tab ctrl+s giu" }));
        foreach (var keys in (string[])["invio", "space", "f", "alt+f", "ctrl+enter", "tab canc"])
        {
            Assert.IsFalse(Allowed(DesktopTools.KeysTool, new() { ["window"] = FormTitle, ["keys"] = keys }), $"{keys}: nella finestra c'è «Firma»");
        }

        Assert.IsNotNull(Target(tools, DesktopTools.ActTool, new() { ["id"] = 999, ["action"] = "click" }).Refusal);
        Assert.IsNotNull(Target(tools, DesktopTools.KeysTool, new() { ["window"] = "che non c'è 123", ["keys"] = "tab" }).Refusal);

        var clicked = await Act(tools, save, "click");
        Assert.AreEqual("Salva", window.Read(() => pressed.LastOrDefault()), clicked);
        if (!clicked.Contains("(con il mouse)", StringComparison.Ordinal))
        {
            Assert.Inconclusive("Windows non ha dato il primo piano alla finestra di prova: il mouse qui non si può provare.");
        }

        look = await Look(tools, FormTitle);
        var row = DesktopToolsTests.IdOf(look, "Voce \"ROSSI MARIO 1985\"");
        await Act(tools, row, "click");
        StringAssert.Contains(await Act(tools, row, "click"), "Nella finestra non è cambiato niente. Per aprire una voce di solito serve double_click.");
        StringAssert.StartsWith(await Act(tools, row, "click"), "Errore: l'hai appena fatto");
        await Act(tools, row, "double_click");
        Assert.AreEqual("aperto ROSSI MARIO 1985", window.Read(() => pressed.LastOrDefault()));
        look = await Look(tools, FormTitle);
        await Act(tools, DesktopToolsTests.IdOf(look, "Voce \"ROSSI MARIO 1960\""), "right_click");
        Assert.AreEqual("destro", window.Read(() => pressed.LastOrDefault()));
    }

    [TestMethod]
    [Description("FR-331: se un'altra finestra copre il controllo il mouse non preme quella; se il controllo ha cambiato nome non si preme niente.")]
    public async Task Non_preme_un_altra_finestra()
    {
        var pressed = new List<string>();
        Button button = null!;
        using var window = new Screen(() =>
        {
            button = new Button { Content = "Avanti", Margin = new Thickness(8), Height = 60 };
            button.Click += (_, _) => pressed.Add("avanti");
            var panel = new StackPanel();
            panel.Children.Add(button);
            var form = Form(panel);
            (form.Left, form.Top, form.Topmost) = (200, 200, false);
            return form;
        });
        using var above = new Screen(() =>
        {
            var cover = new Button { Content = "Copertura" };
            cover.Click += (_, _) => pressed.Add("copertura");
            return new Window { Title = "Sopra", Left = 150, Top = 150, Width = 600, Height = 500, Topmost = true, Content = cover };
        });
        var tools = new DesktopTools(24_000).Create();
        var look = await Look(tools, FormTitle);
        var clicked = await Act(tools, DesktopToolsTests.IdOf(look, "Pulsante \"Avanti\""), "click");
        CollectionAssert.AreEqual((string[])["avanti"], window.Read(() => pressed.ToArray()), clicked);
        StringAssert.Contains(clicked, "(premuto)", "coperto: si usa il pulsante, non il mouse");
        look = await Look(tools, FormTitle);
        StringAssert.StartsWith(await Act(tools, DesktopToolsTests.IdOf(look, "Pulsante \"Avanti\""), "right_click"), "Errore:");

        window.Read(() => button.Content = "Elimina");
        StringAssert.Contains(await Act(tools, DesktopToolsTests.IdOf(look, "Pulsante \"Avanti\""), "click"), "la finestra è cambiata");
        Assert.HasCount(1, pressed);
    }

    [TestMethod]
    [Description("FR-332: un programma che non dichiara i suoi controlli si legge dall'immagine, e le scritte si cliccano con il mouse.")]
    public async Task Legge_e_preme_le_scritte()
    {
        Drawn drawn = null!;
        using var window = new Screen(() =>
        {
            drawn = new Drawn();
            return new Window { Title = DrawnTitle, Width = 560, Height = 320, Content = drawn, Topmost = true };
        });
        var tools = new DesktopTools(24_000).Create();
        var look = await Look(tools, DrawnTitle);
        if (!look.Contains("Scritte lette dall'immagine", StringComparison.Ordinal))
        {
            Assert.Inconclusive("Qui l'OCR di Windows non c'è:\n" + look);
        }

        foreach (var text in (string[])["Scheda paziente", "BIANCHI", "104 mg/dL"])
        {
            StringAssert.Contains(look, $"Scritta \"{text}\"", look);
        }

        var save = DesktopToolsTests.IdOf(look, "Scritta \"Salva scheda\"");
        Assert.IsFalse(Target(tools, DesktopTools.ActTool, new() { ["id"] = save, ["action"] = "click" }).IsSensitive);
        Assert.IsTrue(Target(tools, DesktopTools.ActTool, new() { ["id"] = DesktopToolsTests.IdOf(look, "Scritta \"Firma tutto\""), ["action"] = "click" }).IsSensitive);
        var clicked = await Act(tools, save, "click");
        Assert.AreEqual("salva", window.Read(() => drawn.Pressed), clicked);
    }

    [TestMethod]
    [Description("FR-330, FR-331: apre la Calcolatrice di Windows dal menu Start e fa un conto premendo i tasti con il mouse.")]
    public async Task Usa_la_calcolatrice()
    {
        if (InstalledApp.All().FirstOrDefault(app => app.Path.StartsWith("Microsoft.WindowsCalculator_", StringComparison.Ordinal)) is not { } calculator)
        {
            Assert.Inconclusive("Qui non c'è la Calcolatrice.");
            return;
        }

        var tools = new DesktopTools(24_000).Create();
        Assert.IsNotNull(Target(tools, DesktopTools.OpenTool, new() { ["name"] = "programma che non esiste 123" }).Refusal);
        var opening = Target(tools, DesktopTools.OpenTool, new() { ["name"] = calculator.Name });
        var work = new Work { Programs = [calculator.Name] };
        Assert.IsTrue(WorkAuthorization.Allows(work, opening), opening.ToString());

        var before = OpenWindow.All().Select(w => w.Handle).ToHashSet();
        var look = await DesktopToolsTests.CallAsync(tools, DesktopTools.OpenTool, new { name = calculator.Name });
        try
        {
            StringAssert.StartsWith(look, $"Aperto {calculator.Name}.", look);
            var window = OpenWindow.All().Single(w => !before.Contains(w.Handle));
            foreach (var key in (string[])["num7Button", "multiplyButton", "num8Button", "equalButton"])
            {
                var name = Uia.Read(() => window.Element.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, key)).Current.Name);
                var id = DesktopToolsTests.IdOf(look, $"Pulsante \"{name}\"");
                Assert.IsTrue(WorkAuthorization.Allows(work, Target(tools, DesktopTools.ActTool, new() { ["id"] = id, ["action"] = "click" })), name);
                look = await Act(tools, id, "click");
                StringAssert.StartsWith(look, $"Clic su Pulsante \"{name}\" (", look);
            }

            StringAssert.Contains(look, "56", look);
        }
        finally
        {
            // Si chiude solo la finestra aperta dalla prova.
            foreach (var window in OpenWindow.All().Where(w => !before.Contains(w.Handle) && w.Process.StartsWith("Calc", StringComparison.OrdinalIgnoreCase)))
            {
                ((WindowPattern)window.Element.GetCurrentPattern(WindowPattern.Pattern)).Close();
            }
        }
    }
}
