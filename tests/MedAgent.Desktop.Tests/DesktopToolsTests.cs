using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;

namespace MedAgent.Desktop.Tests;

/// <summary>
/// Il controllo del desktop su una finestra vera (FR-221): una piccola finestra di prova con una
/// casella, un pulsante e una spunta, usata solo attraverso gli strumenti dell'agente.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed partial class DesktopToolsTests
{
    internal const string Title = "Finestra di prova MedAgent";

    internal sealed class TestWindow : IDisposable
    {
        private readonly Thread _thread;
        private Window _window = null!;
        private TextBox _box = null!;
        private TextBlock _status = null!;
        private CheckBox _check = null!;

        public TestWindow()
        {
            using var ready = new ManualResetEventSlim();
            _thread = new Thread(() =>
            {
                _box = new TextBox { Margin = new Thickness(8) };
                AutomationProperties.SetName(_box, "Cognome");
                _status = new TextBlock { Text = "Non salvato", Margin = new Thickness(8) };
                _check = new CheckBox { Content = "Urgente", Margin = new Thickness(8) };
                var save = new Button { Content = "Salva", Margin = new Thickness(8) };
                save.Click += (_, _) => _status.Text = "Salvato: " + _box.Text;
                var panel = new StackPanel();
                panel.Children.Add(new TextBlock { Text = "Scheda del paziente", Margin = new Thickness(8) });
                panel.Children.Add(_box);
                panel.Children.Add(_check);
                panel.Children.Add(save);
                panel.Children.Add(_status);
                _window = new Window { Title = Title, Width = 420, Height = 300, Content = panel, Topmost = true };
                _window.Loaded += (_, _) => ready.Set();
                _window.Show();
                _window.Activate();
                Dispatcher.Run();
            });
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.IsBackground = true;
            _thread.Start();
            Assert.IsTrue(ready.Wait(TimeSpan.FromSeconds(30)), "la finestra di prova non si è aperta");
        }

        public string BoxText => _window.Dispatcher.Invoke(() => _box.Text);

        public string Status => _window.Dispatcher.Invoke(() => _status.Text);

        public bool IsChecked => _window.Dispatcher.Invoke(() => _check.IsChecked == true);

        /// <summary>Il controllo che ha il fuoco della tastiera, per capire dove vanno i tasti.</summary>
        public string Focused => _window.Dispatcher.Invoke(() => System.Windows.Input.Keyboard.FocusedElement switch
        {
            null => "(niente)",
            TextBox => "casella",
            var other => other.GetType().Name,
        });

        public bool IsForeground => _window.Dispatcher.Invoke(() => GetForegroundWindow() == new WindowInteropHelper(_window).Handle);

        public void Dispose() => _window.Dispatcher.Invoke(() =>
        {
            _window.Close();
            Dispatcher.CurrentDispatcher.InvokeShutdown();
        });

        [DllImport("user32.dll")]
        private static extern nint GetForegroundWindow();
    }

    internal static async Task<string> CallAsync(IReadOnlyList<AIFunction> tools, string name, object? arguments = null)
    {
        var values = arguments is null
            ? []
            : JsonSerializer.SerializeToElement(arguments).EnumerateObject().ToDictionary(p => p.Name, p => (object?)p.Value.Clone());
        return (await tools.Single(t => t.Name == name).InvokeAsync(new AIFunctionArguments(values)))?.ToString() ?? "";
    }

    internal static int IdOf(string look, string label)
    {
        var match = Regex.Match(look, @"\[(\d+)\] " + Regex.Escape(label));
        Assert.IsTrue(match.Success, $"\"{label}\" non è tra i controlli:\n{look}");
        return int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
    }

    [TestMethod]
    [Description("FR-221: l'agente vede le finestre e i loro controlli, scrive in una casella, preme un pulsante, cambia una spunta; guardare è di sola lettura, agire no, e la conferma dice in parole che cosa verrà fatto.")]
    public async Task Vede_e_usa_una_finestra()
    {
        using var window = new TestWindow();
        var tools = new DesktopTools(24_000).Create();
        CollectionAssert.AreEqual(
            (ToolRisk[])[ToolRisk.ReadOnly, ToolRisk.ReadOnly, ToolRisk.Unrestricted, ToolRisk.Unrestricted, ToolRisk.Unrestricted],
            tools.Select(ToolMetadata.GetRisk).ToArray());

        StringAssert.Contains(await CallAsync(tools, DesktopTools.ListWindowsTool), Title);
        var look = await CallAsync(tools, DesktopTools.LookTool, new { window = "prova medagent" });
        StringAssert.StartsWith(look, $"Finestra \"{Title}\":", look);
        StringAssert.Contains(look, "Scheda del paziente", look);
        var box = IdOf(look, "Casella \"Cognome\"");
        var save = IdOf(look, "Pulsante \"Salva\"");
        var urgent = IdOf(look, "Spunta \"Urgente\"");

        var describe = ToolMetadata.GetDescriber(tools.Single(t => t.Name == DesktopTools.ActTool))!;
        Assert.AreEqual(
            $"Scrivere \"Rossi Mario\" in Casella \"Cognome\", nella finestra \"{Title}\"",
            describe(new Dictionary<string, object?> { ["id"] = box, ["action"] = "type", ["text"] = "Rossi Mario" }));
        Assert.AreEqual(
            $"Clic su Pulsante \"Salva\", nella finestra \"{Title}\"",
            describe(new Dictionary<string, object?> { ["id"] = JsonSerializer.SerializeToElement(save), ["action"] = "click" }));
        Assert.AreEqual("", window.BoxText, "descrivere non fa niente");

        StringAssert.StartsWith(await CallAsync(tools, DesktopTools.ActTool, new { id = box, action = "type", text = "Rossi Mario" }), "Scritto in Casella \"Cognome\"");
        Assert.AreEqual("Rossi Mario", window.BoxText);
        StringAssert.Contains(await CallAsync(tools, DesktopTools.ActTool, new { id = box, action = "type", text = "Rossi Mario" }), "c'era già scritto «Rossi Mario»");
        StringAssert.StartsWith(await CallAsync(tools, DesktopTools.ActTool, new { id = box, action = "type", text = "Rossi Mario" }), "Errore: l'hai appena fatto");
        StringAssert.Contains(await CallAsync(tools, DesktopTools.LookTool, new { window = Title }), "Casella \"Cognome\" = \"Rossi Mario\"");

        StringAssert.StartsWith(await CallAsync(tools, DesktopTools.ActTool, new { id = save, action = "click" }), "Clic su Pulsante \"Salva\" (");
        Assert.AreEqual("Salvato: Rossi Mario", window.Status);
        StringAssert.Contains(await CallAsync(tools, DesktopTools.LookTool, new { window = Title }), "Salvato: Rossi Mario");

        StringAssert.Contains(await CallAsync(tools, DesktopTools.ActTool, new { id = urgent, action = "click" }), "Spunta \"Urgente\" [x]");
        Assert.IsTrue(window.IsChecked);

        StringAssert.StartsWith(await CallAsync(tools, DesktopTools.ActTool, new { id = 9999, action = "click" }), "Errore: il controllo 9999 non c'è");
        StringAssert.StartsWith(await CallAsync(tools, DesktopTools.ActTool, new { id = box, action = "type" }), "Errore: con type serve il testo");
        StringAssert.StartsWith(await CallAsync(tools, DesktopTools.ActTool, new { id = box, action = "cancella" }), "Errore: action \"cancella\" non esiste");
        StringAssert.StartsWith(await CallAsync(tools, DesktopTools.LookTool, new { window = "finestra che non esiste 12345" }), "Errore: nessuna finestra");
        StringAssert.StartsWith(await CallAsync(tools, DesktopTools.KeysTool, new { window = Title, keys = "ctrl+banana" }), "Errore: non conosco il tasto \"ctrl+banana\"");
    }

    [TestMethod]
    [Description("FR-221: i tasti arrivano alla finestra indicata, portata in primo piano; i caratteri di un testo battuto arrivano come sono scritti.")]
    public async Task Preme_i_tasti_in_una_finestra()
    {
        using var window = new TestWindow();
        var tools = new DesktopTools(24_000).Create();
        var look = await CallAsync(tools, DesktopTools.LookTool, new { window = Title });
        var box = IdOf(look, "Casella \"Cognome\"");
        await CallAsync(tools, DesktopTools.ActTool, new { id = box, action = "type", text = "da cancellare" });

        // Un clic sulla casella: non dichiara altro modo di essere usata, quindi è un clic vero del mouse.
        var clicked = await CallAsync(tools, DesktopTools.ActTool, new { id = box, action = "click" });
        if (!window.IsForeground)
        {
            Assert.Inconclusive("Windows non ha dato il primo piano alla finestra di prova: mouse e tasti qui non si possono provare.");
            return;
        }

        StringAssert.Contains(clicked, "(con il mouse)", clicked);
        Assert.AreEqual("casella", window.Focused, "il clic del mouse deve dare il fuoco alla casella");

        var pressed = await CallAsync(tools, DesktopTools.KeysTool, new { window = Title, keys = "ctrl+a delete" });
        StringAssert.StartsWith(pressed, "Premuto ctrl+a delete nella finestra", pressed);
        Assert.AreEqual("", window.BoxText, $"ctrl+a e delete svuotano la casella (fuoco su: {window.Focused})");

        NativeInput.TypeText("Bianchi è 2,31 µg");
        await Task.Delay(500);
        Assert.AreEqual("Bianchi è 2,31 µg", window.BoxText, "accenti, virgole e simboli arrivano come sono scritti");
    }
}
