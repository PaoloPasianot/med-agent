using Microsoft.Extensions.AI;

namespace MedAgent.Core.Tools;

/// <summary>
/// Un gruppo di strumenti che una parte del programma aggiunge all'agente: per esempio il
/// controllo del desktop, che esiste solo su Windows e sta nel suo progetto.
/// </summary>
public interface IToolSource
{
    string Name { get; }

    /// <summary>Acceso nelle impostazioni.</summary>
    bool IsEnabled { get; }

    /// <summary>Gli strumenti per una conversazione nuova.</summary>
    IReadOnlyList<AIFunction> CreateTools();

    /// <summary>Che cosa dire al modello quando gli strumenti ci sono.</summary>
    string? Instructions { get; }

    /// <summary>Che cosa dire al modello quando sono spenti, perché sappia spiegarlo al medico.</summary>
    string? DisabledNote { get; }
}
