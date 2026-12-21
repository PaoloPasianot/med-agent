using System.Text.Json;
using System.Text.Json.Nodes;
using MedAgent.Core.Browser;
using MedAgent.Core.Permissions;

namespace MedAgent.Core.Configuration;

/// <summary>Salva in <c>impostazioni.json</c> le scelte che il medico cambia dall'interfaccia (FR-104).</summary>
public sealed class SettingsWriter
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private readonly AppPaths _paths;
    private readonly MedAgentOptions _options;

    public SettingsWriter(AppPaths paths, MedAgentOptions options)
    {
        _paths = paths;
        _options = options;
    }

    /// <summary>Cambia la modalità dei permessi; vale dalla prossima conversazione.</summary>
    public void SetPermissionMode(PermissionMode mode)
    {
        _options.Agent.PermissionMode = mode;
        Update(root => Section(root, "Agent")["PermissionMode"] = mode.ToString());
    }

    /// <summary>Accende o spegne uno strumento di base; vale dalla prossima conversazione.</summary>
    public void SetToolEnabled(string toolName, bool enabled)
    {
        var tools = _options.Tools.Disabled;
        if (!enabled && !tools.Contains(toolName, StringComparer.Ordinal))
        {
            tools.Add(toolName);
        }
        else if (enabled)
        {
            tools.Remove(toolName);
        }

        Update(root =>
        {
            var list = new JsonArray();
            foreach (var tool in tools)
            {
                list.Add(tool);
            }

            Section(root, "Tools")["Disabled"] = list;
        });
    }

    /// <summary>Accende o spegne il controllo del desktop; vale dalla prossima conversazione.</summary>
    public void SetDesktopControl(bool enabled)
    {
        _options.Tools.DesktopControl = enabled;
        Update(root => Section(root, "Tools")["DesktopControl"] = enabled);
    }

    /// <summary>Ricorda che la guida è stata vista: dal prossimo avvio la finestra si apre sulla chat (FR-250).</summary>
    public void SetGuideShown()
    {
        if (_options.Guide.Shown)
        {
            return;
        }

        _options.Guide.Shown = true;
        Update(root => Section(root, "Guide")["Shown"] = true);
    }

    /// <summary>Accende o spegne il browser (FR-320); vale dalla prossima conversazione.</summary>
    public void SetBrowser(bool enabled)
    {
        _options.Tools.Browser = enabled;
        Update(root => Section(root, "Tools")["Browser"] = enabled);
    }

    /// <summary>Sceglie dove cerca la casella del browser (FR-326).</summary>
    public void SetSearchEngine(string engine)
    {
        _options.Tools.SearchEngine = WebSearch.EngineOrDefault(engine);
        Update(root => Section(root, "Tools")["SearchEngine"] = _options.Tools.SearchEngine);
    }

    /// <summary>Accende o spegne l'elenco delle cose da fare (FR-223); vale dalla prossima conversazione.</summary>
    public void SetTodoList(bool enabled)
    {
        _options.Tools.TodoList = enabled;
        Update(root => Section(root, "Tools")["TodoList"] = enabled);
    }

    /// <summary>Sostituisce l'elenco delle estensioni (FR-220); vale dalla prossima conversazione.</summary>
    public void SetExtensions(IEnumerable<ExtensionOptions> extensions)
    {
        ArgumentNullException.ThrowIfNull(extensions);
        var list = extensions.ToList();
        _options.Extensions.Clear();
        foreach (var extension in list)
        {
            _options.Extensions.Add(extension);
        }

        Update(root =>
        {
            var array = new JsonArray();
            foreach (var extension in list)
            {
                var arguments = new JsonArray();
                foreach (var argument in extension.Arguments)
                {
                    arguments.Add(argument);
                }

                var environment = new JsonObject();
                foreach (var (name, value) in extension.Environment)
                {
                    environment[name] = value;
                }

                array.Add(new JsonObject
                {
                    ["Name"] = extension.Name,
                    ["Enabled"] = extension.Enabled,
                    ["Command"] = extension.Command,
                    ["Arguments"] = arguments,
                    ["Environment"] = environment,
                    ["TimeoutSeconds"] = extension.TimeoutSeconds,
                    ["AlwaysAsk"] = extension.AlwaysAsk,
                });
            }

            root["Extensions"] = array;
        });
    }

    private static JsonObject Section(JsonObject root, string name)
    {
        if (root[name] is not JsonObject section)
        {
            root[name] = section = [];
        }

        return section;
    }

    private void Update(Action<JsonObject> change)
    {
        JsonObject root;
        try
        {
            root = File.Exists(_paths.SettingsFile) && JsonNode.Parse(File.ReadAllText(_paths.SettingsFile)) is JsonObject existing ? existing : [];
        }
        catch (JsonException)
        {
            root = [];
        }

        change(root);
        Directory.CreateDirectory(_paths.Home);
        var temporary = _paths.SettingsFile + ".tmp";
        File.WriteAllText(temporary, root.ToJsonString(Indented));
        File.Move(temporary, _paths.SettingsFile, overwrite: true);
    }
}
