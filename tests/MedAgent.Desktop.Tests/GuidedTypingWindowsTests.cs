using System.IO;
using MedAgent.Core.Configuration;
using MedAgent.Core.Records;

namespace MedAgent.Desktop.Tests;

/// <summary>
/// La scrittura guidata su una finestra vera (FR-243): la tastiera di Windows e i tasti globali,
/// con la stessa finestra di prova del controllo del desktop al posto del gestionale.
/// </summary>
[TestClass]
[DoNotParallelize]
public sealed class GuidedTypingWindowsTests
{
    private static readonly TypingEntry[] Entries = [new(0, "Emoglobina", "13,8"), new(1, "Nota", "è 2,31 µg/dL")];

    /// <summary>Mette il cursore nella casella della finestra di prova con un clic vero; falso se Windows non dà il primo piano.</summary>
    private static async Task<bool> FocusBoxAsync(DesktopToolsTests.TestWindow window)
    {
        var tools = new DesktopTools(24_000).Create();
        var look = await DesktopToolsTests.CallAsync(tools, DesktopTools.LookTool, new { window = DesktopToolsTests.Title });
        var box = DesktopToolsTests.IdOf(look, "Casella \"Cognome\"");
        await DesktopToolsTests.CallAsync(tools, DesktopTools.ActTool, new { id = box, action = "click" });
        return window.IsForeground && window.Focused == "casella";
    }

    private static async Task WaitAsync(Func<bool> condition, string what)
    {
        var limit = Environment.TickCount64 + 5000;
        while (!condition())
        {
            Assert.IsLessThan(limit, Environment.TickCount64, what);
            await Task.Delay(50);
        }
    }

    [TestMethod]
    [Description("FR-243: il valore arriva nel campo che ha il cursore così com'è scritto (virgole, accenti, simboli), il tasto del modello di battitura sposta il cursore, e si sa in quale programma e in quale finestra si è scritto.")]
    public async Task Scrive_nel_campo_che_ha_il_cursore()
    {
        using var window = new DesktopToolsTests.TestWindow();
        if (!await FocusBoxAsync(window))
        {
            Assert.Inconclusive("Windows non ha dato il primo piano alla finestra di prova: la tastiera qui non si può provare.");
            return;
        }

        var home = Directory.CreateTempSubdirectory("medagent-battitura-").FullName;
        var keyboard = new WindowsKeyboard();
        var typing = new GuidedTyping(keyboard, new WriteLog(new AppPaths(home)));

        Assert.IsTrue(keyboard.WaitForModifiersReleased());
        var (program, title) = keyboard.Foreground();
        Assert.AreEqual(DesktopToolsTests.Title, title);
        Assert.AreEqual(Path.GetFileName(Environment.ProcessPath)!.ToLowerInvariant(), program);

        typing.Activate("a1", Entries, "{risultato}{TAB}", new RecordPatient { Name = "Prova MedAgent" }, "esami.pdf", patientChecked: true);
        typing.Press();
        await Task.Delay(500);

        Assert.AreEqual("13,8", window.BoxText);
        Assert.AreNotEqual("casella", window.Focused, "il Tab del modello di battitura sposta il cursore al campo dopo");
        var status = typing.Status();
        Assert.AreEqual(GuidedTyping.OutcomeOk, status.Outcome, status.Message);
        Assert.AreEqual(program, status.Program);
        Assert.AreEqual(true, status.TitleHasPatient);
        Assert.AreEqual(1, status.Index);
        StringAssert.Contains(File.ReadAllText(Directory.GetFiles(Path.Combine(home, "dati", "registro")).Single()), "\"battuto\":\"13,8 [Tab]\"");

        // Di nuovo nella casella, senza tasti dopo: accenti e simboli arrivano come sono scritti.
        Assert.IsTrue(await FocusBoxAsync(window));
        typing.Update(Entries, " {risultato}");
        typing.Press();
        await Task.Delay(500);
        StringAssert.Contains(window.BoxText, "è 2,31 µg/dL");
        Directory.Delete(home, recursive: true);
    }

    [TestMethod]
    [Description("FR-243: il tasto globale funziona con il cursore in un altro programma e scrive il valore; un tasto già preso non viene concesso e lo si sa.")]
    public async Task Il_tasto_globale_scrive()
    {
        using var window = new DesktopToolsTests.TestWindow();
        if (!await FocusBoxAsync(window))
        {
            Assert.Inconclusive("Windows non ha dato il primo piano alla finestra di prova: i tasti globali qui non si possono provare.");
            return;
        }

        var typing = new GuidedTyping(new WindowsKeyboard());
        typing.Activate("a1", Entries, "{risultato}", new RecordPatient { Name = "Rossi Mario" }, "esami.pdf", patientChecked: true);
        using var listener = new HotkeyListener(new Dictionary<string, Action>
        {
            ["ctrl+alt+f9"] = typing.Press,
            ["ctrl+alt+f10"] = typing.Skip,
            ["ctrl+alt+banana"] = typing.Back,
        });
        CollectionAssert.AreEqual((string[])["ctrl+alt+banana"], listener.NotRegistered.ToArray(), "solo la combinazione scritta male resta senza tasto");

        using (var second = new HotkeyListener(new Dictionary<string, Action> { ["ctrl+alt+f9"] = () => { } }))
        {
            CollectionAssert.AreEqual((string[])["ctrl+alt+f9"], second.NotRegistered.ToArray(), "un tasto già preso non viene concesso");
        }

        // Ctrl+Alt+F9, premuto come lo premerebbe il medico.
        NativeInput.PressChord([0x11, 0x12, 0x78]);
        await WaitAsync(() => window.BoxText == "13,8", $"il tasto globale non ha scritto: «{window.BoxText}», {typing.Status().Message}");
        Assert.AreEqual(false, typing.Status().TitleHasPatient, "nel titolo della finestra di prova non c'è il nome di questo paziente");

        NativeInput.PressChord([0x11, 0x12, 0x79]);
        await WaitAsync(() => typing.Status().Index == 2, "il tasto «salta» non è arrivato");
        Assert.AreEqual("13,8", window.BoxText, "saltare non scrive");
    }
}
