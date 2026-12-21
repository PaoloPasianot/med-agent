namespace MedAgent.Core.Tools;

/// <summary>
/// Riconosce l'azione che non ha cambiato niente: il modello lo viene a sapere, e la seconda volta di fila non
/// si fa. Un modello piccolo altrimenti ripete lo stesso clic finché non finisce i passi.
/// </summary>
public sealed class SameAction
{
    private string? _useless;

    /// <summary>L'errore per il modello, se è la stessa azione che un attimo fa non ha cambiato niente.</summary>
    public string? Refuse(string action) => action == _useless
        ? "Errore: l'hai appena fatto e non è cambiato niente. Prova un'altra azione o un altro controllo; se non sai come proseguire, fermati e scrivilo."
        : null;

    /// <summary>La vista è cambiata da sola: la stessa azione adesso può servire.</summary>
    public void Reset() => _useless = null;

    /// <summary>Vero se l'azione ha cambiato qualcosa.</summary>
    public bool Happened(string action, bool isUnchanged)
    {
        _useless = isUnchanged ? action : null;
        return !isUnchanged;
    }
}
