using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows.Automation;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;

namespace MedAgent.Desktop;

/// <summary>
/// Gli strumenti con cui l'agente usa gli altri programmi (FR-221), attraverso l'accessibilità di
/// Windows: gli stessi nomi e controlli che legge un lettore di schermo. Guardare non chiede
/// conferma; ogni azione sì, e la richiesta dice in parole su quale controllo di quale finestra.
/// </summary>
public sealed class DesktopTools
{
    public const string ListWindowsTool = "desktop_windows";
    public const string LookTool = "desktop_look";
    public const string ActTool = "desktop_act";
    public const string KeysTool = "desktop_keys";

    private const int MaxElements = 160;
    private const int MaxDepth = 40;
    private const int MaxLabel = 80;
    private const string RejectedInput =
        "Errore: Windows non ha accettato tasti o mouse simulati. Succede con i programmi avviati come amministratore: dillo al medico.";
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(400);

    // I controlli che si possono usare anche quando non dichiarano di prendere il fuoco della tastiera.
    private static readonly ControlType[] Usable =
    [
        ControlType.Button, ControlType.Edit, ControlType.CheckBox, ControlType.ComboBox, ControlType.ListItem,
        ControlType.MenuItem, ControlType.TabItem, ControlType.Hyperlink, ControlType.RadioButton, ControlType.Document,
        ControlType.TreeItem, ControlType.DataItem, ControlType.SplitButton,
    ];

    private readonly int _maxOutputChars;
    private readonly Lock _gate = new();
    private readonly Dictionary<int, (AutomationElement Element, string Label)> _elements = [];
    private string _window = "";

    public DesktopTools(int maxOutputChars) => _maxOutputChars = maxOutputChars;

    public IReadOnlyList<AIFunction> Create() =>
    [
        AIFunctionFactory.Create(ListWindows, Options(ListWindowsTool, "Elenca le finestre aperte sul PC.", ToolRisk.ReadOnly)),
        AIFunctionFactory.Create(LookAt, Options(LookTool,
            "Mostra i controlli di una finestra; quelli che si possono usare hanno un numero.", ToolRisk.ReadOnly)),
        AIFunctionFactory.Create(ActOnAsync, Options(ActTool,
            "Usa un controllo visto con desktop_look. action: click, oppure type con il testo in text.", ToolRisk.Unrestricted, DescribeAct)),
        AIFunctionFactory.Create(PressKeysAsync, Options(KeysTool,
            "Preme tasti in una finestra. keys: combinazioni separate da spazi, per esempio: ctrl+s tab enter.", ToolRisk.Unrestricted, DescribeKeys)),
    ];

    private static AIFunctionFactoryOptions Options(
        string name, string description, ToolRisk risk, Func<IDictionary<string, object?>, string>? describe = null) => new()
        {
            Name = name,
            Description = description,
            AdditionalProperties = ToolMetadata.ForRisk(risk, describe),
            ExcludeResultSchema = true,
        };

    // ------------------------------------------------------------------ guardare

    private static string ListWindows()
    {
        var text = new StringBuilder();
        foreach (var window in TopLevelWindows())
        {
            text.Append(window.Name).Append("  [").Append(window.Process).AppendLine("]");
        }

        return text.Length == 0 ? "Nessuna finestra aperta." : text.ToString().TrimEnd();
    }

    private string LookAt([Description("Titolo della finestra, o una sua parte")] string window)
    {
        var root = FindWindow(window);
        if (root is null)
        {
            return $"Errore: nessuna finestra con \"{window}\" nel titolo. Finestre aperte:\n{ListWindows()}";
        }

        var title = Read(() => root.Current.Name) ?? window;
        var lines = new StringBuilder().Append("Finestra \"").Append(title).AppendLine("\":");
        var found = new Dictionary<int, (AutomationElement, string)>();
        var shown = 0;
        var truncated = false;

        void Walk(AutomationElement parent, int depth)
        {
            if (depth > MaxDepth)
            {
                return;
            }

            for (var child = Read(() => TreeWalker.ControlViewWalker.GetFirstChild(parent));
                 child is not null;
                 child = Read(() => TreeWalker.ControlViewWalker.GetNextSibling(child)))
            {
                if (shown >= MaxElements)
                {
                    truncated = true;
                    return;
                }

                var element = child;
                var info = Read(() => element.Current);
                if (info is { } current && !current.IsOffscreen)
                {
                    var type = current.ControlType;
                    var name = Shorten(current.Name);
                    var usable = current.IsEnabled && (current.IsKeyboardFocusable || Usable.Contains(type));
                    if (usable)
                    {
                        var label = $"{TypeName(type)} \"{name}\"";
                        var id = found.Count + 1;
                        found[id] = (element, label);
                        lines.Append(CultureInfo.InvariantCulture, $"[{id}] {label}");
                        if (ValueOf(element, type, current.IsPassword) is { Length: > 0 } value)
                        {
                            lines.Append(" = \"").Append(value).Append('"');
                        }

                        lines.AppendLine();
                        shown++;
                    }
                    else if (name.Length > 0 && (type == ControlType.Text || type == ControlType.Header || type == ControlType.HeaderItem))
                    {
                        // Il testo intorno ai controlli: dice a che cosa servono.
                        lines.Append("    ").AppendLine(name);
                        shown++;
                    }
                }

                Walk(element, depth + 1);
            }
        }

        Walk(root, 0);
        if (truncated)
        {
            lines.AppendLine("[… la finestra ha altri controlli, non mostrati]");
        }

        lock (_gate)
        {
            _elements.Clear();
            foreach (var (id, entry) in found)
            {
                _elements[id] = entry;
            }

            _window = title;
        }

        return ToolOutput.Prepare(lines.ToString(), _maxOutputChars);
    }

    // ------------------------------------------------------------------ agire

    private async Task<string> ActOnAsync(
        [Description("Il numero del controllo")] int id,
        [Description("click oppure type")] string action,
        [Description("Il testo da scrivere, con type")] string? text = null,
        CancellationToken cancellationToken = default)
    {
        (AutomationElement Element, string Label) target;
        lock (_gate)
        {
            if (!_elements.TryGetValue(id, out target))
            {
                return $"Errore: il controllo {id} non c'è. Guarda la finestra con desktop_look e usa uno dei numeri che vedi.";
            }
        }

        try
        {
            string done;
            switch (action?.Trim().ToLowerInvariant())
            {
                case "click" or "clic":
                    done = "Clic su " + target.Label + " (" + Click(target.Element) + ")";
                    break;
                case "type" or "scrivi":
                    if (text is null)
                    {
                        return "Errore: con type serve il testo da scrivere, in text.";
                    }

                    await TypeAsync(target.Element, text, cancellationToken);
                    done = "Scritto in " + target.Label;
                    break;
                default:
                    return $"Errore: action \"{action}\" non esiste. Usa click oppure type.";
            }

            await Task.Delay(SettleTime, cancellationToken);
            return done + ". Guarda di nuovo la finestra con desktop_look per vedere il risultato.";
        }
        catch (InputRejectedException)
        {
            return RejectedInput;
        }
        catch (Exception e) when (e is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or NoClickablePointException)
        {
            return $"Errore: {target.Label} non si può più usare ({e.GetType().Name}). Guarda di nuovo la finestra con desktop_look.";
        }
    }

    private async Task<string> PressKeysAsync(
        [Description("Titolo della finestra, o una sua parte")] string window,
        [Description("Tasti: ctrl+s tab enter")] string keys,
        CancellationToken cancellationToken = default)
    {
        var chords = new List<IReadOnlyList<ushort>>();
        foreach (var chord in (keys ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var codes = chord.Split('+', StringSplitOptions.RemoveEmptyEntries).Select(NativeInput.VirtualKey).ToList();
            if (codes.Count == 0 || codes.Any(code => code is null))
            {
                return $"Errore: non conosco il tasto \"{chord}\". Usa: lettere, cifre, enter, tab, esc, space, backspace, delete, frecce (up down left right), home, end, pgup, pgdn, f1-f12, con ctrl+ alt+ shift+.";
            }

            chords.Add([.. codes.Select(code => code!.Value)]);
        }

        if (chords.Count == 0)
        {
            return "Errore: nessun tasto da premere.";
        }

        var root = FindWindow(window);
        if (root is null)
        {
            return $"Errore: nessuna finestra con \"{window}\" nel titolo. Finestre aperte:\n{ListWindows()}";
        }

        // I tasti vanno alla finestra in primo piano: prima la si porta davanti.
        NativeInput.BringToFront(Read(() => (nint)root.Current.NativeWindowHandle));
        await Task.Delay(SettleTime, cancellationToken);
        try
        {
            foreach (var chord in chords)
            {
                NativeInput.PressChord(chord);
                await Task.Delay(120, cancellationToken);
            }
        }
        catch (InputRejectedException)
        {
            return RejectedInput;
        }

        await Task.Delay(SettleTime, cancellationToken);
        return $"Premuto {(keys ?? "").Trim()} nella finestra \"{Read(() => root.Current.Name)}\". Guarda di nuovo la finestra con desktop_look.";
    }

    /// <summary>Usa il controllo nel modo che dichiara: premere, scegliere, spuntare, aprire; altrimenti un clic del mouse.</summary>
    private static string Click(AutomationElement element)
    {
        if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
        {
            ((InvokePattern)invoke).Invoke();
            return "premuto";
        }

        if (element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selection))
        {
            ((SelectionItemPattern)selection).Select();
            return "scelto";
        }

        if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle))
        {
            ((TogglePattern)toggle).Toggle();
            return "cambiato";
        }

        if (element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand))
        {
            var pattern = (ExpandCollapsePattern)expand;
            if (pattern.Current.ExpandCollapseState == ExpandCollapseState.Collapsed)
            {
                pattern.Expand();
                return "aperto";
            }

            pattern.Collapse();
            return "chiuso";
        }

        var point = element.GetClickablePoint();
        NativeInput.Click((int)point.X, (int)point.Y);
        return "clic del mouse";
    }

    private static async Task TypeAsync(AutomationElement element, string text, CancellationToken cancellationToken)
    {
        if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var value) && !((ValuePattern)value).Current.IsReadOnly)
        {
            ((ValuePattern)value).SetValue(text);
            return;
        }

        // Un controllo che non si lascia impostare: gli si dà il fuoco e si batte il testo.
        element.SetFocus();
        await Task.Delay(SettleTime, cancellationToken);
        NativeInput.TypeText(text);
    }

    // ------------------------------------------------------------------ dire che cosa si farà

    private string DescribeAct(IDictionary<string, object?> arguments)
    {
        var id = Number(arguments, "id");
        string label;
        string window;
        lock (_gate)
        {
            label = id is { } number && _elements.TryGetValue(number, out var entry) ? entry.Label : $"controllo {id} (non più presente)";
            window = _window;
        }

        var where = window.Length > 0 ? $", nella finestra \"{window}\"" : "";
        return Text(arguments, "action").Trim().ToLowerInvariant() is "type" or "scrivi"
            ? $"Scrivere \"{Text(arguments, "text")}\" in {label}{where}"
            : $"Clic su {label}{where}";
    }

    private static string DescribeKeys(IDictionary<string, object?> arguments) =>
        $"Premere {Text(arguments, "keys")} nella finestra \"{Text(arguments, "window")}\"";

    private static string Text(IDictionary<string, object?> arguments, string name) =>
        arguments.TryGetValue(name, out var value)
            ? value switch
            {
                null => "",
                JsonElement { ValueKind: JsonValueKind.String } element => element.GetString() ?? "",
                JsonElement element => element.GetRawText(),
                _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
            }
            : "";

    private static int? Number(IDictionary<string, object?> arguments, string name) =>
        int.TryParse(Text(arguments, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null;

    // ------------------------------------------------------------------ l'albero di Windows

    private static List<(AutomationElement Element, string Name, string Process)> TopLevelWindows()
    {
        var windows = new List<(AutomationElement, string, string)>();
        foreach (AutomationElement window in AutomationElement.RootElement.FindAll(TreeScope.Children, Condition.TrueCondition))
        {
            if (Read(() => window.Current) is { } current && !string.IsNullOrWhiteSpace(current.Name))
            {
                windows.Add((window, current.Name, ProcessName(current.ProcessId)));
            }
        }

        return windows;
    }

    /// <summary>La finestra con quel titolo: uguale, altrimenti che lo contiene, altrimenti del programma con quel nome.</summary>
    private static AutomationElement? FindWindow(string? title)
    {
        var wanted = (title ?? "").Trim();
        if (wanted.Length == 0)
        {
            return null;
        }

        var windows = TopLevelWindows();
        var match = windows.FirstOrDefault(w => string.Equals(w.Name, wanted, StringComparison.OrdinalIgnoreCase));
        match = match.Element is not null ? match : windows.FirstOrDefault(w => w.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase));
        match = match.Element is not null ? match : windows.FirstOrDefault(w => string.Equals(w.Process, wanted, StringComparison.OrdinalIgnoreCase));
        return match.Element;
    }

    private static string ProcessName(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return "?";
        }
    }

    /// <summary>Il contenuto di una casella o di un documento; mai quello di una password.</summary>
    private static string? ValueOf(AutomationElement element, ControlType type, bool isPassword)
    {
        if (isPassword)
        {
            return "(nascosto)";
        }

        if (type != ControlType.Edit && type != ControlType.Document && type != ControlType.ComboBox)
        {
            return null;
        }

        return Read(() =>
        {
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out var value))
            {
                return Shorten(((ValuePattern)value).Current.Value);
            }

            return element.TryGetCurrentPattern(TextPattern.Pattern, out var text)
                ? Shorten(((TextPattern)text).DocumentRange.GetText(MaxLabel * 2))
                : null;
        });
    }

    private static string Shorten(string? text)
    {
        var line = string.Join(' ', (text ?? "").Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        return line.Length > MaxLabel ? line[..MaxLabel] + "…" : line;
    }

    private static string TypeName(ControlType type) => type.ProgrammaticName switch
    {
        "ControlType.Button" or "ControlType.SplitButton" => "Pulsante",
        "ControlType.Edit" => "Casella",
        "ControlType.Document" => "Documento",
        "ControlType.CheckBox" => "Spunta",
        "ControlType.RadioButton" => "Opzione",
        "ControlType.ComboBox" => "Elenco a discesa",
        "ControlType.ListItem" or "ControlType.DataItem" => "Voce",
        "ControlType.MenuItem" => "Menu",
        "ControlType.TabItem" => "Scheda",
        "ControlType.TreeItem" => "Nodo",
        "ControlType.Hyperlink" => "Collegamento",
        var other => other.Replace("ControlType.", "", StringComparison.Ordinal),
    };

    /// <summary>Un controllo può sparire mentre lo si legge: allora semplicemente non c'è.</summary>
    private static T? Read<T>(Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception e) when (e is ElementNotAvailableException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return default;
        }
    }
}
