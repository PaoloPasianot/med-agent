using MedAgent.Core.Tools;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace MedAgent.Core.Permissions;

/// <summary>
/// L'unico posto che decide se uno strumento chiede conferma (FR-020 … FR-023). Decide una
/// proprietà dichiarata dallo strumento e le scelte salvate del medico: mai il modello.
/// </summary>
public sealed class PermissionPolicy
{
    private readonly PermissionStore _store;
    private readonly Func<PermissionMode> _mode;

    public PermissionPolicy(PermissionStore store, Func<PermissionMode> mode)
    {
        _store = store;
        _mode = mode;
    }

    public PermissionStore Store => _store;

    /// <summary>Lo strumento passa dalla conferma? La sola lettura no, a meno che la modalità o una regola "Mai" lo chiedano.</summary>
    public bool RequiresApproval(AITool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return _mode() == PermissionMode.AskAlways
            || ToolMetadata.GetRisk(tool) != ToolRisk.ReadOnly
            || _store.IsNeverAllowed(tool.Name);
    }

    /// <summary>Avvolge gli strumenti che chiedono conferma in <see cref="ApprovalRequiredAIFunction"/>.</summary>
    public IList<AITool> Apply(IEnumerable<AIFunction> tools) =>
        [.. tools.Select(tool => RequiresApproval(tool) ? new ApprovalRequiredAIFunction(tool) : (AITool)tool)];

    /// <summary>Si può offrire "Consenti sempre"? Non per la shell e non con un avviso di rischio (FR-022).</summary>
    public static bool CanAlwaysAllow(ToolRisk risk, IReadOnlyCollection<string> warnings) =>
        risk != ToolRisk.Unrestricted && warnings.Count == 0;

    /// <summary>
    /// La regola di approvazione automatica per <see cref="ToolApprovalAgent"/>: sì solo per un
    /// "Consenti sempre" salvato su uno strumento che lo ammette.
    /// </summary>
    public Func<ToolAutoApprovalRuleContext, ValueTask<bool>> CreateAutoApprovalRule(IReadOnlyDictionary<string, ToolRisk> risks) =>
        context => ValueTask.FromResult(IsAutoApproved(context.FunctionCallContent, risks));

    /// <summary>Questa chiamata passa senza chiedere? Solo con argomenti leggibili, su uno strumento che
    /// ammette "Consenti sempre" e per cui il medico l'ha scelto.</summary>
    public bool IsAutoApproved(FunctionCallContent call, IReadOnlyDictionary<string, ToolRisk> risks)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(risks);
        return call.Exception is null
            && risks.GetValueOrDefault(call.Name, ToolRisk.Write) != ToolRisk.Unrestricted
            && _store.IsAlwaysAllowed(call.Name);
    }
}
