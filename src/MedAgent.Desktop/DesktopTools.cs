using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using Microsoft.Extensions.AI;

namespace MedAgent.Desktop;

/// <summary>
/// Gli strumenti con cui l'agente usa gli altri programmi (FR-221, FR-330 … FR-333). Vede i controlli
/// attraverso l'accessibilità di Windows, gli stessi nomi che legge un lettore di schermo, e li usa con il
/// mouse e la tastiera. Guardare non chiede conferma; ogni azione sì, e la richiesta dice in parole su quale
/// controllo di quale finestra. Le finestre di MedAgent non si vedono e non si usano: l'agente non può
/// rispondere da solo alle proprie richieste.
/// </summary>
public sealed class DesktopTools
{
    public const string ListWindowsTool = "desktop_windows";
    public const string LookTool = "desktop_look";
    public const string ActTool = "desktop_act";
    public const string KeysTool = "desktop_keys";
    public const string OpenTool = "desktop_open";

    private const string Click = "click";
    private const string DoubleClick = "double_click";
    private const string RightClick = "right_click";
    private const string Type = "type";
    private const string Select = "select";
    private const string Scroll = "scroll";
    private const string Verbs = "click, double_click, right_click, type, select oppure scroll";
    private const string RejectedInput =
        "Errore: Windows non ha accettato tasti o mouse simulati. Succede con i programmi avviati come amministratore: dillo al medico.";
    private const string Locked =
        "Errore: il PC è bloccato, o Windows sta chiedendo un permesso: mouse e tastiera non funzionano. Fermati e dillo al medico.";
    private const string Changed = "Errore: la finestra è cambiata. Guardala di nuovo con desktop_look.";
    private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan OpenTime = TimeSpan.FromSeconds(15);

    // Combinazioni che spostano, scelgono o copiano, e basta: in un lavoro non chiedono conferma.
    private static readonly HashSet<string> HarmlessKeys = new(StringComparer.Ordinal)
    {
        "tab", "esc", "up", "down", "left", "right", "home", "end", "pgup", "pgdn", "backspace",
        "ctrl+a", "ctrl+c", "ctrl+x", "ctrl+v", "ctrl+z", "ctrl+y", "ctrl+f", "ctrl+s", "ctrl+home", "ctrl+end",
    };

    private readonly int _maxChars;
    private readonly Lock _gate = new();
    private readonly SameAction _same = new();
    private ScreenView? _view;

    public DesktopTools(int maxChars) => _maxChars = maxChars;

    private ScreenView? View
    {
        get
        {
            lock (_gate)
            {
                return _view;
            }
        }
    }

    public IReadOnlyList<AIFunction> Create() =>
    [
        AIFunctionFactory.Create(ListWindows, Options(ListWindowsTool, "Elenca le finestre aperte sul PC.", ToolRisk.ReadOnly)),
        AIFunctionFactory.Create(LookAtAsync, Options(LookTool,
            "Mostra i controlli di una finestra; quelli che si possono usare hanno un numero.", ToolRisk.ReadOnly)),
        AIFunctionFactory.Create(ActOnAsync, Options(ActTool,
            "Usa un controllo visto con desktop_look. action: click, double_click, right_click; type con il testo in text (in una casella "
            + "sostituisce quello che c'è); select con la scelta in text; scroll con su o giu in text.", ToolRisk.Unrestricted, DescribeAct, TargetOfAct)),
        AIFunctionFactory.Create(PressKeysAsync, Options(KeysTool,
            "Preme tasti in una finestra. keys: combinazioni separate da spazi, per esempio: ctrl+s tab enter.", ToolRisk.Unrestricted, DescribeKeys, TargetOfKeys)),
        AIFunctionFactory.Create(OpenAsync, Options(OpenTool,
            "Apre un programma installato, con il nome che ha nel menu Start.", ToolRisk.Unrestricted, DescribeOpen, TargetOfOpen)),
    ];

    private static AIFunctionFactoryOptions Options(
        string name, string description, ToolRisk risk, Func<IDictionary<string, object?>, string>? describe = null,
        Func<IDictionary<string, object?>, ActionTarget?>? target = null) => new()
        {
            Name = name,
            Description = description,
            AdditionalProperties = ToolMetadata.ForRisk(risk, describe, target),
            ExcludeResultSchema = true,
        };

    // ------------------------------------------------------------------ guardare

    private static string ListWindows()
    {
        var text = new StringBuilder();
        foreach (var window in OpenWindow.All())
        {
            text.Append(window.Title).Append("  [").Append(window.Process).AppendLine("]");
        }

        return text.Length == 0 ? "Nessuna finestra aperta." : text.ToString().TrimEnd();
    }

    private async Task<string> LookAtAsync(
        [Description("Titolo della finestra, o una sua parte")] string window, [Description("Quale parte, se la finestra è lunga")] int part = 1) =>
        OpenWindow.Find(window) is { } found ? await ShowAsync(found, part) : "Errore: " + NoWindow(window);

    private async Task<string> ShowAsync(OpenWindow window, int part = 1)
    {
        var view = await ScreenView.ReadAsync(window);
        lock (_gate)
        {
            if (_view is null || !IsSame(_view, view))
            {
                _same.Reset();
            }

            _view = view;
        }

        return ToolOutput.WindowHeader(window.Title) + "\n"
            + ToolOutput.Part(view.Lines, part, _maxChars, LookTool, "(non si legge niente: né controlli né scritte)");
    }

    private static bool IsSame(ScreenView before, ScreenView after) =>
        before.Window.Handle == after.Window.Handle && before.Window.Title == after.Window.Title && before.Lines.SequenceEqual(after.Lines);

    private static string NoWindow(string? window) => $"nessuna finestra con \"{window}\" nel titolo. Finestre aperte:\n{ListWindows()}";

    // ------------------------------------------------------------------ aprire

    private async Task<string> OpenAsync([Description("Il nome del programma")] string name, CancellationToken cancellationToken = default)
    {
        var found = InstalledApp.Find(name);
        if (found.Count != 1)
        {
            return OpenWindow.Find(name) is { } already ? "È già aperta. " + await ShowAsync(already) : "Errore: " + NoProgram(name, found);
        }

        if (NativeInput.IsLocked())
        {
            return Locked;
        }

        var app = found[0];
        var before = OpenWindow.All().Select(window => window.Handle).ToHashSet();
        app.Start();
        var limit = Environment.TickCount64 + (long)OpenTime.TotalMilliseconds;
        while (Environment.TickCount64 < limit)
        {
            await Task.Delay(SettleTime, cancellationToken);

            // Una finestra nuova; o quella che c'era già, se il programma ne tiene una sola e l'ha portata davanti.
            var window = OpenWindow.All().Find(w => !before.Contains(w.Handle))
                ?? (OpenWindow.FromHandle(NativeInput.Foreground()) is { } front && IsOf(front, app) ? front : null);
            if (window is not null)
            {
                await Task.Delay(SettleTime, cancellationToken);
                return $"Aperto {app.Name}. Adesso:\n" + await ShowAsync(OpenWindow.FromHandle(window.Handle) ?? window);
            }
        }

        return $"Ho avviato {app.Name} ma non si è aperta nessuna finestra. Finestre aperte:\n{ListWindows()}";
    }

    private static bool IsOf(OpenWindow window, InstalledApp app) =>
        string.Equals(window.Alias, app.Name, StringComparison.OrdinalIgnoreCase) || string.Equals(window.Process, app.Program, StringComparison.OrdinalIgnoreCase);

    private static string NoProgram(string? name, IReadOnlyList<InstalledApp> found) => found.Count == 0
        ? $"nel menu Start non c'è nessun programma \"{name}\"."
        : $"i programmi con quel nome sono {found.Count}: {string.Join("; ", found.Take(20).Select(app => app.Name))}. Scrivi il nome intero.";

    // ------------------------------------------------------------------ agire

    private async Task<string> ActOnAsync(
        [Description("Il numero del controllo")] int id,
        [Description("click, double_click, right_click, type, select, scroll")] string action,
        [Description("Il testo da scrivere, la scelta, oppure su o giu")] string? text = null,
        CancellationToken cancellationToken = default)
    {
        if (View is not { } view || !view.Controls.TryGetValue(id, out var control))
        {
            return "Errore: " + Missing(id);
        }

        var verb = Verb(action);
        if (verb is null)
        {
            return $"Errore: action \"{action}\" non esiste. Usa {Verbs}.";
        }

        if (text is null && verb is Type or Select)
        {
            return $"Errore: con {verb} serve il testo, in text.";
        }

        // Un elenco a discesa che non si scrive: battere le lettere sceglierebbe una voce qualunque.
        verb = verb == Type && control.Element is { } list && ScreenView.IsList(list) ? Select : verb;
        if (NativeInput.IsLocked())
        {
            return Locked;
        }

        if (!await IsStillThereAsync(view, control))
        {
            return Changed;
        }

        var what = $"{id} {verb} {control.Label} {text}";
        if (_same.Refuse(what) is { } already)
        {
            return already;
        }

        try
        {
            var done = verb switch
            {
                Type => await TypeAsync(view.Window, control, text!, cancellationToken),
                Select => await ChooseAsync(control, text!, cancellationToken),
                Scroll => Turn(view.Window, control, text),
                _ => Press(view.Window, control, verb),
            };
            if (verb == Type || done.StartsWith("Errore:", StringComparison.Ordinal))
            {
                _same.Happened(what, verb == Type && done == ToolOutput.AlreadyWritten(control.Label, text!));
                return done;
            }

            await Task.Delay(SettleTime, cancellationToken);
            var shown = await ShowNowAsync(view.Window);
            return _same.Happened(what, View is { } now && IsSame(view, now))
                ? done + " Adesso:\n" + shown
                : done + " Nella finestra non è cambiato niente." + (verb == Click && control.IsItem ? " Per aprire una voce di solito serve double_click." : "");
        }
        catch (InputRejectedException)
        {
            return RejectedInput;
        }
        catch (Exception e) when (e is ElementNotAvailableException or ElementNotEnabledException or InvalidOperationException or NoClickablePointException)
        {
            return $"Errore: {control.Label} non si può più usare ({e.GetType().Name}). Guarda di nuovo la finestra con desktop_look.";
        }
    }

    /// <summary>La finestra dopo un'azione: il dialogo che si è aperto, se c'è, altrimenti la stessa.</summary>
    private async Task<string> ShowNowAsync(OpenWindow window)
    {
        var front = OpenWindow.FromHandle(NativeInput.Foreground());
        var next = front is { Title.Length: > 0 } && front.Process == window.Process ? front
            : window.IsOpen ? OpenWindow.FromHandle(window.Handle)
            : null;
        return next is null ? "La finestra si è chiusa. Finestre aperte:\n" + ListWindows() : await ShowAsync(next);
    }

    /// <summary>Si agisce solo sul controllo descritto nella richiesta: se nel frattempo è un altro, non si tocca.</summary>
    private static async Task<bool> IsStillThereAsync(ScreenView view, ScreenControl control)
    {
        if (control.Element is not null)
        {
            return ScreenView.Refresh(control) is { } now && now.Kind == control.Kind && now.Names == control.Names;
        }

        return (await ScreenText.ReadAsync(view.Window.Handle)).Any(written =>
            written.Text == control.Names && Math.Abs(written.Box.X - control.Box.X) < 10 && Math.Abs(written.Box.Y - control.Box.Y) < 10);
    }

    /// <summary>
    /// Preme con il mouse, se nel punto c'è davvero quel controllo (FR-331). Se è coperto o la finestra non viene
    /// davanti, si usa il modo che il controllo dichiara: premere, scegliere, spuntare, aprire.
    /// </summary>
    private static string Press(OpenWindow window, ScreenControl control, string verb)
    {
        var name = verb switch { DoubleClick => "Doppio clic", RightClick => "Clic destro", _ => "Clic" };
        if (PointOf(window, control) is { } point)
        {
            return NativeInput.Click((int)point.X, (int)point.Y, right: verb == RightClick, times: verb == DoubleClick ? 2 : 1)
                ? $"{name} su {control.Label} (con il mouse)."
                : "Errore: qualcuno sta muovendo il mouse. Riprova tra poco.";
        }

        return verb == Click && control.Element is { } element && Use(element) is { } how
            ? $"{name} su {control.Label} ({how})."
            : $"Errore: {control.Label} non si può premere: un'altra finestra lo copre, o è fuori dallo schermo.";
    }

    private static string Turn(OpenWindow window, ScreenControl control, string? text)
    {
        var down = !(text ?? "").Trim().StartsWith("su", StringComparison.OrdinalIgnoreCase);
        return PointOf(window, control) is { } point && NativeInput.Scroll((int)point.X, (int)point.Y, down ? -5 : 5)
            ? $"Rotella verso {(down ? "il basso" : "l'alto")} su {control.Label}."
            : $"Errore: non si può far scorrere {control.Label}: un'altra finestra lo copre.";
    }

    /// <summary>Il punto in cui premere, con la finestra portata davanti; <c>null</c> se lì il controllo non si vede.</summary>
    private static Point? PointOf(OpenWindow window, ScreenControl control)
    {
        if (!NativeInput.BringToFront(window.Handle))
        {
            return null;
        }

        if (control.Element is not { } element)
        {
            return Center(control.Box) is { } written && IsThere(window.Element, written) ? written : null;
        }

        if (Uia.Read(() => element.TryGetClickablePoint(out var clickable) ? clickable : (Point?)null) is { } point && IsThere(element, point))
        {
            return point;
        }

        return Center(Uia.Read(() => element.Current.BoundingRectangle)) is { } center && IsThere(element, center) ? center : null;
    }

    private static Point? Center(Rect box) =>
        box.IsEmpty || box.Width < 1 || box.Height < 1 ? null : new Point(box.X + (box.Width / 2), box.Y + (box.Height / 2));

    /// <summary>In quel punto dello schermo c'è il controllo: lui, qualcosa dentro di lui, o ciò che lo contiene.</summary>
    private static bool IsThere(AutomationElement wanted, Point point)
    {
        var hit = Uia.Read(() => AutomationElement.FromPoint(point));
        return hit is not null && !Uia.Read(() => Automation.Compare(hit, AutomationElement.RootElement)) && (Contains(wanted, hit) || Contains(hit, wanted));
    }

    private static bool Contains(AutomationElement outer, AutomationElement inner)
    {
        AutomationElement? current = inner;
        for (var level = 0; current is not null && level < 40; level++)
        {
            var element = current;
            if (Uia.Read(() => Automation.Compare(element, outer)))
            {
                return true;
            }

            current = Uia.Read(() => TreeWalker.RawViewWalker.GetParent(element));
        }

        return false;
    }

    private static string? Use(AutomationElement element)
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

        return null;
    }

    private static async Task<string> TypeAsync(OpenWindow window, ScreenControl control, string text, CancellationToken cancellationToken)
    {
        if (control.Element is { } element && !control.IsDocument
            && element.TryGetCurrentPattern(ValuePattern.Pattern, out var value) && !((ValuePattern)value).Current.IsReadOnly)
        {
            var before = ((ValuePattern)value).Current.Value;
            ((ValuePattern)value).SetValue(text);
            await Task.Delay(50, cancellationToken);
            var now = Uia.Read(() => ((ValuePattern)value).Current.Value) ?? "";
            return now.ReplaceLineEndings("\n") == text.ReplaceLineEndings("\n")
                ? before == text && text.Length > 0 ? ToolOutput.AlreadyWritten(control.Label, text) : ToolOutput.Written(control.Label, before, text)
                : $"Scritto in {control.Label}; adesso contiene: \"{now}\". Controlla che sia giusto.";
        }

        // Un documento, o un controllo che non si lascia impostare: ci si mette il cursore e si batte il testo.
        if (PointOf(window, control) is not { } point || !NativeInput.Click((int)point.X, (int)point.Y))
        {
            return $"Errore: non riesco a mettere il cursore in {control.Label}: un'altra finestra lo copre.";
        }

        await Task.Delay(SettleTime, cancellationToken);
        var written = 0;
        foreach (var c in text.ReplaceLineEndings("\n"))
        {
            // I caratteri vanno a chi è davanti: se il medico passa a un'altra finestra ci si ferma subito.
            if (!NativeInput.IsInFront(window.Handle))
            {
                return $"Errore: la finestra non è più davanti. Ho scritto solo i primi {written} caratteri in {control.Label}.";
            }

            // Fuori da un documento un a capo sarebbe Invio, che può premere un pulsante.
            NativeInput.TypeText(c == '\n' && !control.IsDocument ? " " : c.ToString());
            written++;
            await Task.Delay(3, cancellationToken);
        }

        return control.IsDocument ? $"Scritto in {control.Label}." : $"Battuto sulla tastiera in {control.Label}. Controlla con desktop_look che sia giusto.";
    }

    /// <summary>Sceglie una voce di un elenco, aprendolo se serve.</summary>
    private static async Task<string> ChooseAsync(ScreenControl control, string choice, CancellationToken cancellationToken)
    {
        if (control.Element is not { } element)
        {
            return $"Errore: {control.Label} è una scritta: usa click.";
        }

        var expand = element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var pattern) ? (ExpandCollapsePattern)pattern : null;
        expand?.Expand();
        await Task.Delay(SettleTime, cancellationToken);
        var items = Uia.Read(() => element.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem)))?
            .Cast<AutomationElement>().Select(item => (Item: item, Name: Uia.Read(() => item.Current.Name) ?? "")).ToList() ?? [];
        var match = items.FindAll(i => SensitiveActions.SameText(i.Name, choice));
        match = match.Count > 0 ? match : items.FindAll(i => i.Name.Contains(choice.Trim(), StringComparison.OrdinalIgnoreCase));
        if (match.Count != 1 || choice.Trim().Length == 0 || !match[0].Item.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selection))
        {
            Close(expand);
            return $"Errore: scelta non trovata in {control.Label}. Le scelte sono: {string.Join("; ", items.Select(i => i.Name).Where(n => n.Length > 0).Take(60))}.";
        }

        ((SelectionItemPattern)selection).Select();
        Close(expand);
        await Task.Delay(50, cancellationToken);
        return Uia.Read(() => ((SelectionItemPattern)selection).Current.IsSelected)
            ? $"Scelto \"{match[0].Name}\" in {control.Label}."
            : $"Ho scelto \"{match[0].Name}\" in {control.Label}, ma non risulta scelto. Controlla.";
    }

    private static void Close(ExpandCollapsePattern? list) => Uia.Read(() =>
    {
        list?.Collapse();
        return true;
    });

    private async Task<string> PressKeysAsync(
        [Description("Titolo della finestra, o una sua parte")] string window,
        [Description("Tasti: ctrl+s tab enter")] string keys,
        CancellationToken cancellationToken = default)
    {
        var chords = Chords(keys);
        if (WrongKey(chords) is { } wrong)
        {
            return "Errore: " + wrong;
        }

        if (OpenWindow.Find(window) is not { } found)
        {
            return "Errore: " + NoWindow(window);
        }

        if (NativeInput.IsLocked())
        {
            return Locked;
        }

        try
        {
            // I tasti vanno alla finestra davanti: se non è questa, non si preme niente.
            foreach (var chord in chords)
            {
                if (!NativeInput.BringToFront(found.Handle))
                {
                    return $"Errore: Windows non porta davanti la finestra \"{found.Title}\": i tasti andrebbero a un altro programma.";
                }

                NativeInput.PressChord([.. chord.Split('+').Select(key => NativeInput.VirtualKey(key)!.Value)]);
                await Task.Delay(120, cancellationToken);
            }
        }
        catch (InputRejectedException)
        {
            return RejectedInput;
        }

        await Task.Delay(SettleTime, cancellationToken);
        return $"Premuto {string.Join(' ', chords)} nella finestra \"{found.Title}\". Adesso:\n" + await ShowNowAsync(found);
    }

    private static List<string> Chords(string? keys) =>
        [.. (keys ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(NativeInput.Normalize)];

    private static string? WrongKey(List<string> chords) => chords.Count == 0
        ? "nessun tasto da premere."
        : chords.Find(chord => chord.Split('+').Any(key => NativeInput.VirtualKey(key) is null)) is { } wrong
            ? $"non conosco il tasto \"{wrong}\". Usa: lettere, cifre, enter, tab, esc, space, backspace, delete, frecce (up down left right), home, end, pgup, pgdn, f1-f12, con ctrl+ alt+ shift+."
            : null;

    // ------------------------------------------------------------------ dire che cosa si farà, e dove

    private string DescribeAct(IDictionary<string, object?> arguments)
    {
        var view = View;
        var label = Find(view, arguments)?.Label ?? $"controllo {arguments.Text("id")} (non più presente)";
        var where = view is null ? "" : $", nella finestra \"{view.Window.Title}\"";
        var text = arguments.Text("text");
        return Verb(arguments.Text("action")) switch
        {
            Type => $"Scrivere \"{text}\" in {label}{where}",
            Select => $"Scegliere \"{text}\" in {label}{where}",
            Scroll => $"Far scorrere {label}{where}",
            DoubleClick => $"Doppio clic su {label}{where}",
            RightClick => $"Clic destro su {label}{where}",
            _ => $"Clic su {label}{where}",
        };
    }

    private ActionTarget TargetOfAct(IDictionary<string, object?> arguments)
    {
        var view = View;
        var verb = Verb(arguments.Text("action"));
        if (view is null || verb is null || Find(view, arguments) is not { } control)
        {
            return new ActionTarget(view is null ? [] : [Place(view.Window)], "", IsSensitive: true)
            {
                Refusal = verb is null ? $"action può essere: {Verbs}." : Missing(arguments.Number("id")),
            };
        }

        return new ActionTarget([Place(view.Window)], control.Name, verb != Scroll && SensitiveActions.IsSensitive(control.Names));
    }

    private static string DescribeKeys(IDictionary<string, object?> arguments) =>
        $"Premere {arguments.Text("keys")} nella finestra \"{OpenWindow.Find(arguments.Text("window"))?.Title ?? arguments.Text("window")}\"";

    private ActionTarget TargetOfKeys(IDictionary<string, object?> arguments)
    {
        var chords = Chords(arguments.Text("keys"));
        var window = OpenWindow.Find(arguments.Text("window"));
        return new ActionTarget(window is null ? [] : [Place(window)], arguments.Text("keys"), window is null || AreSensitive(chords, window, View))
        {
            Refusal = WrongKey(chords) ?? (window is null ? NoWindow(arguments.Text("window")) : null),
        };
    }

    /// <summary>
    /// Un tasto non ha un nome da leggere. Muoversi e copiare va bene; Invio, Canc, una lettera o un tasto
    /// funzione possono far scattare un pulsante: passano solo se la finestra, guardata prima, non ne ha di
    /// delicati. Alt e le altre combinazioni chiedono sempre.
    /// </summary>
    private static bool AreSensitive(List<string> chords, OpenWindow window, ScreenView? view)
    {
        if (chords.All(IsHarmless))
        {
            return false;
        }

        if (view is null || view.Window.Handle != window.Handle)
        {
            return true;
        }

        var buttons = view.Controls.Values.Any(control => control.Names.Length > 0 && SensitiveActions.IsSensitive(control.Names));
        var words = view.Lines.Any(line => line.Any(char.IsLetter) && SensitiveActions.IsSensitive(line));
        return chords.Where(chord => !IsHarmless(chord)).Any(chord =>
        {
            var plain = WithoutShift(chord);
            var isFunctionKey = plain.Length > 1 && plain[0] == 'f';
            return plain.Contains('+', StringComparison.Ordinal) || (isFunctionKey ? words : buttons);
        });
    }

    private static bool IsHarmless(string chord) => HarmlessKeys.Contains(WithoutShift(chord));

    private static string WithoutShift(string chord) => chord.StartsWith("shift+", StringComparison.Ordinal) ? chord[6..] : chord;

    private static string DescribeOpen(IDictionary<string, object?> arguments) =>
        $"Aprire il programma {(InstalledApp.Find(arguments.Text("name")) is [var app] ? app.Name : arguments.Text("name"))}";

    private static ActionTarget TargetOfOpen(IDictionary<string, object?> arguments)
    {
        var name = arguments.Text("name");
        var found = InstalledApp.Find(name);
        return found is [var app]
            ? new ActionTarget([new ActionPlace(PlaceKind.Program, app.Program, app.Name)], app.Name, SensitiveActions.IsSensitive(app.Name))
            : OpenWindow.Find(name) is { } window ? new ActionTarget([Place(window)], window.Title, IsSensitive: false)   // non si apre niente: la si guarda
            : new ActionTarget([], name, IsSensitive: true) { Refusal = NoProgram(name, found) };
    }

    private static ActionPlace Place(OpenWindow window) => new(PlaceKind.Program, window.Process, window.Alias);

    private static ScreenControl? Find(ScreenView? view, IDictionary<string, object?> arguments) =>
        view is not null && arguments.Number("id") is { } id && view.Controls.TryGetValue(id, out var control) ? control : null;

    private static string Missing(int? id) => $"il controllo {id} non c'è. Guarda la finestra con desktop_look e usa uno dei numeri che vedi.";

    private static string? Verb(string? action) => action?.Trim().ToLowerInvariant().Replace(' ', '_') switch
    {
        "click" or "clic" => Click,
        "double_click" or "doppio_clic" => DoubleClick,
        "right_click" or "clic_destro" => RightClick,
        "type" or "scrivi" => Type,
        "select" or "scegli" => Select,
        "scroll" or "scorri" => Scroll,
        _ => null,
    };
}
