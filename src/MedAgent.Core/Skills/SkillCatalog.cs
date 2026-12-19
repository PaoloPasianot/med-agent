// Le skill di Agent Framework sono marcate sperimentali (MAAI001).
#pragma warning disable MAAI001

using System.ComponentModel;
using System.Text;
using System.Text.RegularExpressions;
using MedAgent.Core.Configuration;
using MedAgent.Core.Permissions;
using MedAgent.Core.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace MedAgent.Core.Skills;

/// <summary>Una skill installata: il nome con cui il modello la carica e a che cosa serve.</summary>
public sealed record SkillInfo(string Name, string Description);

/// <summary>
/// Le skill (FR-222): ogni cartella con un <c>SKILL.md</c> dentro la cartella <c>skills</c> di
/// MedAgent è un'istruzione pronta per un compito preciso. Al modello va solo l'elenco, nome e
/// descrizione; il testo lo carica quando serve. Senza skill non c'è niente: né strumenti né righe
/// nel prompt.
/// <para>
/// Le cartelle le legge e le controlla Agent Framework (<see cref="AgentFileSkillsSource"/>, il
/// formato è quello di agentskills.io). Al modello si danno due strumenti nostri, di sola lettura,
/// così passano dai permessi di MedAgent. Gli script di una skill non si eseguono: se serve un
/// comando, il modello usa lo strumento dei comandi, che chiede conferma.
/// </para>
/// </summary>
public sealed partial class SkillCatalog : IToolSource, IDisposable
{
    public const string LoadTool = "load_skill";
    public const string ResourceTool = "read_skill_resource";

    private static readonly TimeSpan Freshness = TimeSpan.FromSeconds(2);

    private readonly ToolOptions _options;
    private readonly AgentFileSkillsSource _source;
    private readonly AgentSkillsSourceContext _context;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private IReadOnlyList<AgentSkill> _skills = [];
    private DateTimeOffset _read = DateTimeOffset.MinValue;

    public SkillCatalog(AppPaths paths, MedAgentOptions options, IChatClient chatClient, ILoggerFactory? loggerFactory = null, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(options);
        Directory = paths.SkillsDirectory;
        _options = options.Tools;
        _time = timeProvider ?? TimeProvider.System;
        _source = new AgentFileSkillsSource(
            Directory,
            (_, _, _, _, _) => throw new NotSupportedException("Gli script delle skill non si eseguono."),
            new AgentFileSkillsSourceOptions { ScriptFilter = _ => false },
            loggerFactory);

        // La sorgente vuole sapere per quale agente lavora; quella su cartella non ne fa uso.
        _context = new AgentSkillsSourceContext(new ChatClientAgent(chatClient, new ChatClientAgentOptions { Name = "MedAgent" }), null!);
    }

    /// <summary>La cartella delle skill.</summary>
    public string Directory { get; }

    public string Name => "skills";

    public bool IsEnabled => Skills().Count > 0;

    public string? Instructions
    {
        get
        {
            var skills = Skills();
            if (skills.Count == 0)
            {
                return null;
            }

            var text = new StringBuilder(
                "Hai delle skill: istruzioni già pronte per compiti precisi. Se la richiesta del medico corrisponde a una skill, "
                + $"prima caricala con {LoadTool} e poi segui quello che dice.");
            foreach (var skill in skills)
            {
                text.Append('\n').Append("- ").Append(skill.Frontmatter.Name).Append(": ").Append(OneLine().Replace(skill.Frontmatter.Description, " ").Trim());
            }

            return text.ToString();
        }
    }

    public string? DisabledNote => null;

    /// <summary>Le skill trovate nella cartella, in ordine di nome. Quelle scritte male non ci sono.</summary>
    public IReadOnlyList<SkillInfo> List() => [.. Skills().Select(skill => new SkillInfo(skill.Frontmatter.Name, skill.Frontmatter.Description))];

    public IReadOnlyList<AIFunction> CreateTools() =>
    [
        AIFunctionFactory.Create(LoadAsync, Options(LoadTool, "Carica le istruzioni di una skill.")),
        AIFunctionFactory.Create(ReadResourceAsync, Options(ResourceTool, "Legge un file di una skill, tra quelli che la skill elenca.")),
    ];

    public void Dispose() => _source.Dispose();

    private static AIFunctionFactoryOptions Options(string name, string description) => new()
    {
        Name = name,
        Description = description,
        AdditionalProperties = ToolMetadata.ForRisk(ToolRisk.ReadOnly),
        ExcludeResultSchema = true,
    };

    private async Task<string> LoadAsync([Description("Nome della skill")] string name, CancellationToken cancellationToken)
    {
        if (Find(name) is not { } skill)
        {
            return Missing(name);
        }

        var content = await skill.GetContentAsync(cancellationToken);

        // Nome e descrizione il modello li ha già; gli script non si eseguono.
        content = Frontmatter().Replace(content, "", 1).Replace("<available_scripts />", "", StringComparison.Ordinal).Trim();
        return ToolOutput.Prepare(content, _options.MaxOutputChars);
    }

    private async Task<string> ReadResourceAsync(
        [Description("Nome della skill")] string name,
        [Description("Nome del file, come lo elenca la skill")] string resource,
        CancellationToken cancellationToken)
    {
        if (Find(name) is not { } skill)
        {
            return Missing(name);
        }

        // La skill dà solo i suoi file: un percorso che esce dalla sua cartella non lo trova.
        if (await skill.GetResourceAsync(resource, cancellationToken) is not { } found)
        {
            return $"Errore: la skill {skill.Frontmatter.Name} non ha un file «{resource}».";
        }

        var content = await found.ReadAsync(null!, cancellationToken);
        return ToolOutput.Prepare(content?.ToString() ?? "", _options.MaxOutputChars);
    }

    private AgentSkill? Find(string name) =>
        Skills().FirstOrDefault(skill => string.Equals(skill.Frontmatter.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase));

    private string Missing(string name)
    {
        var names = string.Join(", ", Skills().Select(skill => skill.Frontmatter.Name));
        return $"Errore: la skill «{name}» non esiste." + (names.Length > 0 ? $" Le skill sono: {names}." : " Non ci sono skill.");
    }

    /// <summary>
    /// Le skill come sono adesso sul disco. Una conversazione le chiede più volte di seguito
    /// (ci sono? come si chiamano? gli strumenti): per un paio di secondi vale la stessa lettura.
    /// </summary>
    private IReadOnlyList<AgentSkill> Skills()
    {
        lock (_gate)
        {
            var now = _time.GetUtcNow();
            if (now - _read < Freshness)
            {
                return _skills;
            }

            _read = now;
            if (!System.IO.Directory.Exists(Directory))
            {
                return _skills = [];
            }

            try
            {
                // Legge file: lo si fa fuori da un eventuale contesto dell'interfaccia.
                var found = Task.Run(() => _source.GetSkillsAsync(_context, CancellationToken.None)).GetAwaiter().GetResult();
                return _skills = [.. found.OrderBy(skill => skill.Frontmatter.Name, StringComparer.Ordinal)];
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return _skills = [];
            }
        }
    }

    [GeneratedRegex(@"\A---\r?\n.*?\r?\n---\r?\n?", RegexOptions.Singleline)]
    private static partial Regex Frontmatter();

    [GeneratedRegex(@"\s+")]
    private static partial Regex OneLine();
}
