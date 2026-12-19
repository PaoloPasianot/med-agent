using System.Windows;
using System.Windows.Automation;

namespace MedAgent.Desktop;

/// <summary>Un controllo che l'agente può usare: dichiarato dal programma, o una scritta letta dall'immagine.</summary>
/// <param name="Element">Il controllo; <c>null</c> per una scritta letta con l'OCR.</param>
/// <param name="Kind">Pulsante, casella…</param>
/// <param name="Name">Il nome che si legge.</param>
/// <param name="Names">Tutti i nomi, anche il suggerimento: decidono se è delicato (FR-311).</param>
/// <param name="Box">Dove sta sullo schermo.</param>
internal sealed record ScreenControl(AutomationElement? Element, string Kind, string Name, string Names, Rect Box)
{
    public string Label => $"{Kind} \"{Name}\"";

    public bool IsDocument => Kind == ScreenView.DocumentKind;

    public bool IsItem => Kind == ScreenView.ItemKind;
}

/// <summary>Una finestra com'era quando la si è guardata: le righe per il modello e i controlli numerati.</summary>
internal sealed record ScreenView(OpenWindow Window, IReadOnlyList<string> Lines, IReadOnlyDictionary<int, ScreenControl> Controls)
{
    public const string DocumentKind = "Documento";
    public const string ItemKind = "Voce";

    private const int MaxElements = 400;
    private const int MaxDepth = 40;
    private const int MaxLabel = 80;
    private const int MaxValue = 200;
    private const int MaxDocument = 2000;

    /// <summary>Sotto questo numero di nomi la finestra non si sta descrivendo: si prova a leggerne l'immagine (FR-332).</summary>
    private const int FewNames = 3;

    // I controlli che si possono usare anche quando non dichiarano di prendere il fuoco della tastiera.
    private static readonly ControlType[] Usable =
    [
        ControlType.Button, ControlType.Edit, ControlType.CheckBox, ControlType.ComboBox, ControlType.ListItem,
        ControlType.MenuItem, ControlType.TabItem, ControlType.Hyperlink, ControlType.RadioButton, ControlType.Document,
        ControlType.TreeItem, ControlType.DataItem, ControlType.SplitButton,
    ];

    /// <summary>Guarda una finestra e i menu che ha aperti.</summary>
    public static async Task<ScreenView> ReadAsync(OpenWindow window)
    {
        NativeInput.Restore(window.Handle);
        var reader = new Reader();
        foreach (var popup in window.Popups())
        {
            reader.Lines.Add("Menu aperto:");
            reader.Walk(popup, 0);
            reader.Lines.Add("Nella finestra:");
        }

        reader.Walk(window.Element, 0);
        if (reader.Names < FewNames)
        {
            var written = await ScreenText.ReadAsync(window.Handle);
            if (written.Count > reader.Names + FewNames)
            {
                reader.Lines.Add("Il programma non dichiara i suoi controlli. Scritte lette dall'immagine (possono avere errori):");
                foreach (var (text, box) in written)
                {
                    reader.Add(new ScreenControl(null, "Scritta", Shorten(text), text, box), "");
                }
            }
        }

        return new ScreenView(window, reader.Lines, reader.Controls);
    }

    /// <summary>Il controllo com'è adesso, per verificare che sia ancora quello della richiesta; <c>null</c> se non c'è più.</summary>
    public static ScreenControl? Refresh(ScreenControl control) =>
        control.Element is { } element && Uia.Read(() => element.GetUpdatedCache(Request())) is { } now ? Describe(now) : null;

    private static CacheRequest Request()
    {
        var request = new CacheRequest { TreeScope = TreeScope.Element, AutomationElementMode = AutomationElementMode.Full };
        foreach (var property in (AutomationProperty[])[
            AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.IsOffscreenProperty,
            AutomationElement.IsEnabledProperty, AutomationElement.IsKeyboardFocusableProperty, AutomationElement.IsPasswordProperty,
            AutomationElement.BoundingRectangleProperty, AutomationElement.AutomationIdProperty, AutomationElement.HelpTextProperty])
        {
            request.Add(property);
        }

        return request;
    }

    private static ScreenControl Describe(AutomationElement element)
    {
        var cached = element.Cached;
        var type = cached.ControlType;
        var name = Shorten(cached.Name);
        if (name.Length == 0 && type != ControlType.Edit && type != ControlType.Document
            && Uia.Read(() => element.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))) is { } texts)
        {
            // Un pulsante con dentro una scritta, e non un nome: conta la scritta.
            name = Shorten(string.Join(' ', texts.Cast<AutomationElement>().Take(5).Select(text => Uia.Read(() => text.Current.Name))));
        }

        var help = Shorten(cached.HelpText);
        return new ScreenControl(
            element, TypeName(type), name.Length > 0 ? name : help, help.Length > 0 && help != name ? $"{name} / {help}" : name, cached.BoundingRectangle);
    }

    /// <summary>Un elenco a discesa in cui si può solo scegliere.</summary>
    public static bool IsList(AutomationElement element) =>
        Uia.Read(() => element.Current.ControlType) == ControlType.ComboBox
        && !(element.TryGetCurrentPattern(ValuePattern.Pattern, out var value) && Uia.Read(() => !((ValuePattern)value).Current.IsReadOnly));

    private static string Shorten(string? text, int limit = MaxLabel)
    {
        var line = string.Join(' ', (text ?? "").Split(default(char[]), StringSplitOptions.RemoveEmptyEntries));
        return line.Length > limit ? line[..limit] + "…" : line;
    }

    /// <summary>Come sta adesso: il contenuto di una casella, una spunta, la voce scelta; mai una password.</summary>
    private static string StateOf(AutomationElement element, ControlType type, bool isPassword)
    {
        if (isPassword)
        {
            return " (password: la scrive il medico)";
        }

        if (type == ControlType.CheckBox || type == ControlType.RadioButton || type == ControlType.Button)
        {
            return Uia.Read(() => element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle)
                ? Mark(((TogglePattern)toggle).Current.ToggleState == ToggleState.On)
                : element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var selection) ? Mark(((SelectionItemPattern)selection).Current.IsSelected) : "") ?? "";
        }

        if (type == ControlType.ListItem || type == ControlType.TabItem || type == ControlType.TreeItem || type == ControlType.DataItem)
        {
            return Uia.Read(() => element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var item) && ((SelectionItemPattern)item).Current.IsSelected)
                ? " (scelto)" : "";
        }

        if (type != ControlType.Edit && type != ControlType.Document && type != ControlType.ComboBox)
        {
            return "";
        }

        var limit = type == ControlType.Document ? MaxDocument : MaxValue;
        var value = Uia.Read(() => element.TryGetCurrentPattern(ValuePattern.Pattern, out var pattern)
            ? ((ValuePattern)pattern).Current.Value
            : element.TryGetCurrentPattern(TextPattern.Pattern, out var text) ? ((TextPattern)text).DocumentRange.GetText(limit * 2)
            : element.TryGetCurrentPattern(SelectionPattern.Pattern, out var chosen) ? ((SelectionPattern)chosen).Current.GetSelection().FirstOrDefault()?.Current.Name
            : null);
        return string.IsNullOrWhiteSpace(value) ? "" : $" = \"{Shorten(value, limit)}\"";
    }

    private static string Mark(bool on) => on ? " [x]" : " [ ]";

    private static string TypeName(ControlType type) => type.ProgrammaticName switch
    {
        "ControlType.Button" or "ControlType.SplitButton" => "Pulsante",
        "ControlType.Edit" => "Casella",
        "ControlType.Document" => DocumentKind,
        "ControlType.CheckBox" => "Spunta",
        "ControlType.RadioButton" => "Opzione",
        "ControlType.ComboBox" => "Elenco a discesa",
        "ControlType.ListItem" or "ControlType.DataItem" => ItemKind,
        "ControlType.MenuItem" => "Menu",
        "ControlType.TabItem" => "Scheda",
        "ControlType.TreeItem" => "Nodo",
        "ControlType.Hyperlink" => "Collegamento",
        var other => other.Replace("ControlType.", "", StringComparison.Ordinal),
    };

    private sealed class Reader
    {
        private readonly CacheRequest _request = Request();
        private int _seen;

        public List<string> Lines { get; } = [];

        public Dictionary<int, ScreenControl> Controls { get; } = [];

        /// <summary>Quante cose con un nome ha dichiarato il programma.</summary>
        public int Names { get; private set; }

        public void Add(ScreenControl control, string state)
        {
            var id = Controls.Count + 1;
            Controls[id] = control;
            Lines.Add($"[{id}] {control.Label}{state}");
        }

        public void Walk(AutomationElement parent, int depth)
        {
            if (depth > MaxDepth)
            {
                return;
            }

            for (var child = Uia.Read(() => TreeWalker.ControlViewWalker.GetFirstChild(parent, _request)); child is not null; child = Next(child))
            {
                if (_seen >= MaxElements)
                {
                    if (_seen++ == MaxElements)
                    {
                        Lines.Add("[… la finestra ha altri controlli, non mostrati]");
                    }

                    return;
                }

                // La barra del titolo non dice niente del programma.
                if (child.Cached.ControlType != ControlType.TitleBar && Show(child))
                {
                    Walk(child, depth + 1);
                }
            }
        }

        private AutomationElement? Next(AutomationElement element) =>
            Uia.Read(() => TreeWalker.ControlViewWalker.GetNextSibling(element, _request));

        /// <summary>Scrive la riga di un elemento. Falso se non vale la pena guardarci dentro.</summary>
        private bool Show(AutomationElement element)
        {
            var cached = element.Cached;
            var type = cached.ControlType;
            if (cached.IsOffscreen)
            {
                return true;   // un contenitore può dirsi fuori dallo schermo e avere figli visibili
            }

            if (cached.IsEnabled && (cached.IsKeyboardFocusable || Usable.Contains(type)))
            {
                var control = Describe(element);
                _seen++;
                Names += control.Name.Length > 0 ? 1 : 0;
                if (cached.IsPassword)
                {
                    Lines.Add(control.Label + StateOf(element, type, isPassword: true));
                    return false;
                }

                var hint = control.Name.Length == 0 && cached.AutomationId.Length is > 0 and <= 40 ? $" ({cached.AutomationId})" : "";
                Add(control, hint + StateOf(element, type, isPassword: false));

                // Il testo di un pulsante o di una casella è già nel suo nome.
                return type != ControlType.Button && type != ControlType.Edit && type != ControlType.Document && type != ControlType.CheckBox;
            }

            var name = Shorten(cached.Name, MaxValue);
            if (name.Length > 0 && (type == ControlType.Text || type == ControlType.Header || type == ControlType.HeaderItem))
            {
                // Il testo intorno ai controlli: dice a che cosa servono.
                Lines.Add("    " + name);
                _seen++;
                Names++;
            }
            else if (name.Length > 0 && !cached.IsEnabled && Usable.Contains(type))
            {
                Lines.Add($"{TypeName(type)} \"{name}\" (spento)");
                _seen++;
                Names++;
            }

            return true;
        }
    }
}
