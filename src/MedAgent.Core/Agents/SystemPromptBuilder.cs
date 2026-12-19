using System.Globalization;
using System.Text;
using MedAgent.Core.Configuration;
using MedAgent.Core.Diagnostics;
using MedAgent.Core.Tools;

namespace MedAgent.Core.Agents;

/// <summary>
/// Compone il prompt di sistema: sempre uguale da un turno all'altro, così il motore lo legge una
/// volta sola (FR-014).
/// </summary>
public sealed class SystemPromptBuilder
{
    private readonly AgentOptions _options;
    private readonly AppPaths _paths;

    public SystemPromptBuilder(AgentOptions options, AppPaths paths)
    {
        _options = options;
        _paths = paths;
    }

    /// <param name="extensionInstructions">Istruzioni delle estensioni, per nome.</param>
    public string Build(IReadOnlyDictionary<string, string>? extensionInstructions = null)
    {
        var prompt = new StringBuilder(ReadOrNull(_options.SystemPromptFile ?? _paths.DefaultSystemPromptFile) ?? Texts.DefaultSystemPrompt);
        if (ReadOrNull(_options.PersonalInstructionsFile ?? _paths.DefaultPersonalInstructionsFile) is { } personal)
        {
            prompt.Append("\n\n# Istruzioni del medico\n\n").Append(personal);
        }

        if (extensionInstructions is { Count: > 0 })
        {
            prompt.Append("\n\n# Estensioni");
            foreach (var (name, instructions) in extensionInstructions.OrderBy(e => e.Key, StringComparer.Ordinal))
            {
                prompt.Append(CultureInfo.InvariantCulture, $"\n\n## {name}\n\n{instructions.Trim()}");
            }
        }

        return ToolOutput.RemoveInvisibleTags(prompt.ToString()).Trim();
    }

    /// <summary>
    /// Il blocco con data, ora e cartella messo in coda al messaggio del medico. La data è scritta come in un
    /// gestionale italiano: il modello la ricopia così com'è quando il medico dice «di oggi».
    /// </summary>
    public static string TurnContext(DateTimeOffset now, string workingDirectory) =>
        string.Create(CultureInfo.InvariantCulture,
            $"<turn-context><current-time>{now:dd/MM/yyyy HH:mm zzz}</current-time><working-directory>{workingDirectory}</working-directory></turn-context>");

    private static string? ReadOrNull(string file)
    {
        try
        {
            var text = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
            return text.Length > 0 ? text : null;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
