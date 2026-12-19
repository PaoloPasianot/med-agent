using System.ComponentModel;
using System.Text.RegularExpressions;
using MedAgent.Core.Configuration;
using MedAgent.Core.Permissions;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Tools;

/// <summary>Una cosa da fare, e se è fatta.</summary>
public sealed record TodoItem(string Text, bool Done);

/// <summary>
/// Le cose da fare (FR-223): per un compito in più passi l'agente tiene un elenco, che il medico
/// vede accanto alla chat. L'elenco è nella conversazione: è l'ultimo che l'agente ha scritto.
/// </summary>
public static partial class TodoList
{
    public const string WriteTool = "todo_write";
    public const string ContentArgument = "content";
    private const int MaxItems = 50;
    private const int MaxItemLength = 300;

    /// <summary>
    /// Le voci scritte dal modello, una per riga: <c>- [ ] da fare</c>, <c>- [x] fatta</c>; una riga
    /// senza casella è una cosa da fare. Righe vuote e titoli si saltano.
    /// </summary>
    public static IReadOnlyList<TodoItem> Parse(string? content)
    {
        var items = new List<TodoItem>();
        foreach (var raw in (content ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var match = Entry().Match(line);
            var text = (match.Success ? match.Groups["text"].Value : line).Trim();
            if (text.Length == 0)
            {
                continue;
            }

            var done = match.Success && match.Groups["mark"].Value is "x" or "X" or "✓" or "✔";
            items.Add(new TodoItem(text.Length > MaxItemLength ? text[..MaxItemLength] + "…" : text, done));
            if (items.Count == MaxItems)
            {
                break;
            }
        }

        return items;
    }

    /// <summary>Quel che torna al modello dopo aver scritto l'elenco.</summary>
    public static string Summary(IReadOnlyList<TodoItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var done = items.Count(item => item.Done);
        return items.Count == 0
            ? "Elenco svuotato."
            : $"Elenco aggiornato: {items.Count - done} da fare, {done} fatte. Il medico lo vede.";
    }

    // "- [ ] testo", "* [x] testo", "1. [ ] testo", "[x] testo", "- testo", "2) testo"
    [GeneratedRegex(@"^(?:[-*•]|\d+[.)])?\s*(?:\[(?<mark>[ xX✓✔]?)\])?\s*(?<text>.*)$")]
    private static partial Regex Entry();
}

/// <summary>Dà all'agente lo strumento delle cose da fare, se è acceso nelle impostazioni (FR-223).</summary>
public sealed class TodoToolSource : IToolSource
{
    private readonly ToolOptions _options;

    public TodoToolSource(ToolOptions options) => _options = options;

    public string Name => "todo";

    public bool IsEnabled => _options.TodoList;

    public string? Instructions =>
        $"Per un compito in più passi tieni l'elenco delle cose da fare con {TodoList.WriteTool}: scrivilo all'inizio e riscrivilo "
        + "tutto ogni volta che finisci un passo, una riga per voce, «- [ ] da fare» oppure «- [x] fatta». Il medico lo vede accanto alla chat. "
        + "Per una domanda semplice non serve.";

    public string? DisabledNote => null;

    public IReadOnlyList<AIFunction> CreateTools() =>
    [
        AIFunctionFactory.Create(
            Write,
            new AIFunctionFactoryOptions
            {
                Name = TodoList.WriteTool,
                Description = "Scrive l'elenco delle cose da fare, sostituendo quello di prima.",
                AdditionalProperties = ToolMetadata.ForRisk(ToolRisk.ReadOnly),
                ExcludeResultSchema = true,
            }),
    ];

    private static string Write([Description("Tutto l'elenco, una riga per voce: «- [ ] da fare» oppure «- [x] fatta»")] string content) =>
        TodoList.Summary(TodoList.Parse(content));
}
