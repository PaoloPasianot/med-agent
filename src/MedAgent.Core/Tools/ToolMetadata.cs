using System.Text.Json;
using MedAgent.Core.Permissions;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Tools;

/// <summary>Le proprietà che MedAgent attacca a uno strumento e ai contenuti dei messaggi.</summary>
public static class ToolMetadata
{
    public const string RiskKey = "medagent.risk";

    /// <summary>Segna una parte di messaggio che il modello vede e l'interfaccia no (FR-014).</summary>
    public const string HiddenKey = "medagent.hidden";

    /// <summary>Il rischio dichiarato dallo strumento; senza dichiarazione è una modifica (FR-021).</summary>
    public static ToolRisk GetRisk(AITool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return tool.AdditionalProperties.TryGetValue(RiskKey, out var value) && value is ToolRisk risk ? risk : ToolRisk.Write;
    }

    public static IReadOnlyDictionary<string, object?> ForRisk(ToolRisk risk) =>
        new Dictionary<string, object?> { [RiskKey] = risk };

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
