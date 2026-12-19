namespace MedAgent.Core.Permissions;

/// <summary>Quando l'agente chiede conferma (FR-020). Non esiste una modalità che permette tutto.</summary>
public enum PermissionMode
{
    /// <summary>La sola lettura passa; tutto il resto chiede.</summary>
    AskForChanges,

    /// <summary>Ogni strumento chiede.</summary>
    AskAlways,
}

/// <summary>Quanto può fare uno strumento (FR-021).</summary>
public enum ToolRisk
{
    /// <summary>Legge soltanto.</summary>
    ReadOnly,

    /// <summary>Modifica qualcosa di preciso (un file).</summary>
    Write,

    /// <summary>Può fare qualunque cosa (la shell): mai autorizzabile per sempre.</summary>
    Unrestricted,
}

/// <summary>La risposta del medico a una richiesta (FR-022).</summary>
public enum ApprovalDecision
{
    AllowOnce,
    AlwaysAllow,
    Deny,
}
