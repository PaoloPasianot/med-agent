using MedAgent.Core.Agents;
using MedAgent.Core.Permissions;

namespace MedAgent.Presentation.ViewModels;

/// <summary>La richiesta di conferma mostrata nella chat (FR-022, FR-026).</summary>
public sealed class ApprovalViewModel
{
    public ApprovalViewModel(ApprovalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        Request = request;
    }

    public ApprovalRequest Request { get; }

    public string DisplayName => Request.DisplayName;

    /// <summary>Il comando, o il percorso.</summary>
    public string Summary => Request.Summary;

    public string Details => Request.Details;

    /// <summary>Per un clic o un testo da scrivere la frase di <see cref="Summary"/> dice già tutto.</summary>
    public bool HasDetails => Request.Details.Length > 0 && Request.Target is null;

    public IReadOnlyList<string> Warnings => Request.Warnings;

    public bool HasWarnings => Request.Warnings.Count > 0;

    /// <summary>"Consenti sempre" non c'è per la shell né quando c'è un avviso.</summary>
    public bool CanAlwaysAllow => Request.CanAlwaysAllow;

    public bool IsUnrestricted => Request.Risk == ToolRisk.Unrestricted;
}
