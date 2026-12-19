using System.Text.Json;
using MedAgent.Core.Permissions;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Tools;

/// <summary>Le proprietà che MedAgent attacca a uno strumento e ai contenuti dei messaggi.</summary>
public static class ToolMetadata
{
    public const string RiskKey = "medagent.risk";

    /// <summary>
    /// Una funzione che dice al medico, in parole, che cosa farà una chiamata: per gli strumenti i
    /// cui argomenti da soli non lo dicono (un numero di controllo). Tipo:
    /// <c>Func&lt;IDictionary&lt;string, object?&gt;, string&gt;</c> (FR-026).
    /// </summary>
    public const string DescribeKey = "medagent.describe";

    /// <summary>
    /// Una funzione che dice dove e su che cosa agisce una chiamata (FR-310). Tipo:
    /// <c>Func&lt;IDictionary&lt;string, object?&gt;, ActionTarget?&gt;</c>.
    /// </summary>
    public const string TargetKey = "medagent.target";

    /// <summary>Segna una parte di messaggio che il modello vede e l'interfaccia no (FR-014).</summary>
    public const string HiddenKey = "medagent.hidden";

    /// <summary>Il rischio dichiarato dallo strumento; senza dichiarazione è una modifica (FR-021).</summary>
    public static ToolRisk GetRisk(AITool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return tool.AdditionalProperties.TryGetValue(RiskKey, out var value) && value is ToolRisk risk ? risk : ToolRisk.Write;
    }

    public static IReadOnlyDictionary<string, object?> ForRisk(
        ToolRisk risk, Func<IDictionary<string, object?>, string>? describe = null, Func<IDictionary<string, object?>, ActionTarget?>? target = null)
    {
        var properties = new Dictionary<string, object?> { [RiskKey] = risk };
        if (describe is not null)
        {
            properties[DescribeKey] = describe;
        }

        if (target is not null)
        {
            properties[TargetKey] = target;
        }

        return properties;
    }

    public static Func<IDictionary<string, object?>, string>? GetDescriber(AITool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return tool.AdditionalProperties.TryGetValue(DescribeKey, out var value) ? value as Func<IDictionary<string, object?>, string> : null;
    }

    public static Func<IDictionary<string, object?>, ActionTarget?>? GetTargeter(AITool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return tool.AdditionalProperties.TryGetValue(TargetKey, out var value) ? value as Func<IDictionary<string, object?>, ActionTarget?> : null;
    }

    public static bool IsHidden(AIContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.AdditionalProperties is null || !content.AdditionalProperties.TryGetValue(HiddenKey, out var value))
        {
            return false;
        }

        // Dopo il salvataggio della sessione il valore torna come elemento JSON.
        return value is true or JsonElement { ValueKind: JsonValueKind.True };
    }
}
