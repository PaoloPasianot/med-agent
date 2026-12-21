using MedAgent.Core.Configuration;

namespace MedAgent.Core.Models;

/// <summary>Un modello che la chat può usare.</summary>
/// <param name="Id">Il nome con cui lo si chiede al router: il profilo.</param>
/// <param name="Model">Il modello che fa quel profilo.</param>
/// <param name="IsCurrent">È quello che la chat usa adesso.</param>
public sealed record ModelChoice(string Id, string Model, bool IsCurrent);

/// <summary>
/// Il modello della chat (FR-212). Con il router del pacchetto i modelli stanno dietro un indirizzo
/// solo e si chiedono per profilo: «veloce» (MedGemma 2 E4B) per la chat di tutti i giorni,
/// «clinico» (MedGemma 2 26B-A4B, se è installato) per le domande cliniche. Scegliere non riavvia
/// niente: dalla domanda successiva la chat chiede l'altro profilo, e il router accende il modello
/// che serve. Come per <c>medagent clinico</c>, la scelta vale finché MedAgent resta aperto.
/// Senza router (un pacchetto più vecchio) c'è un modello solo e niente da scegliere.
/// </summary>
public sealed class ModelCatalog
{
    public const string Fast = "veloce";
    public const string Clinical = "clinico";

    // Gli stessi di CATALOGO in pacchetto/router.py.
    internal const string FastModel = "medgemma-2-e4b";
    public const string ClinicalModel = "medgemma-2-26b";

    private readonly AppPaths _paths;
    private readonly MedAgentOptions _options;

    public ModelCatalog(AppPaths paths, MedAgentOptions options)
    {
        _paths = paths;
        _options = options;
    }

    /// <summary>I modelli passano dal router del pacchetto.</summary>
    public bool UsesRouter => File.Exists(_paths.RouterScript);

    /// <summary>
    /// Il modello clinico c'è davvero. Il nome del profilo non basta a saperlo: se il 26B non è installato, il
    /// router fa fare «clinico» al veloce senza dirlo. Chi non può accettarlo chiede <see cref="ClinicalModel"/>,
    /// che il router rifiuta se manca.
    /// </summary>
    public bool HasClinical => UsesRouter
        ? File.Exists(Path.Combine(_paths.ModelsDirectory, ClinicalModel, "config.json"))
        : string.Equals(_options.Model.ModelId, ClinicalModel, StringComparison.OrdinalIgnoreCase);

    /// <summary>I profili che la chat può chiedere: il veloce sempre, il clinico se il suo modello è installato.</summary>
    public IReadOnlyList<ModelChoice> List()
    {
        if (!UsesRouter)
        {
            return [];
        }

        var clinical = string.Equals(_options.Model.ModelId, Clinical, StringComparison.OrdinalIgnoreCase)
            || string.Equals(_options.Model.ModelId, ClinicalModel, StringComparison.OrdinalIgnoreCase);
        var choices = new List<ModelChoice> { new(Fast, FastModel, !clinical) };
        if (HasClinical)
        {
            choices.Add(new ModelChoice(Clinical, ClinicalModel, clinical));
        }

        return choices;
    }

    /// <summary>Da adesso la chat chiede questo profilo. Le schede restano sul veloce.</summary>
    public void Select(string id)
    {
        var choice = List().FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException(
                UsesRouter ? $"Il modello {id} non è installato." : "Con questa installazione c'è un modello solo.");
        _options.Model.ModelId = choice.Id;
    }
}
