using System.Text.Json;
using System.Text.Json.Nodes;
using MedAgent.Core.Configuration;
using Microsoft.Extensions.Configuration;

namespace MedAgent.Core.Models;

/// <summary>Un modello installato nella cartella dei modelli.</summary>
public sealed record InstalledModel(string Id, string Directory, bool IsCurrent);

/// <summary>
/// I modelli installati e quale si usa (FR-212). L'installazione mette ogni modello in una cartella
/// di <c>modelli</c> che porta il suo nome, e scrive in <c>medagent.json</c> quale usare: è lo stesso
/// file che legge il comando <c>medagent</c>, così la scelta vale per tutto il pacchetto.
/// </summary>
public sealed class ModelCatalog
{
    private const string RememberedCaps = "cap_ricordati";

    private readonly AppPaths _paths;
    private readonly MedAgentOptions _options;
    private readonly Func<long> _memoryBytes;

    public ModelCatalog(AppPaths paths, MedAgentOptions options, Func<long>? memoryBytes = null)
    {
        _paths = paths;
        _options = options;
        _memoryBytes = memoryBytes ?? (() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes);
    }

    /// <summary>La scelta si può cambiare solo dove c'è il file scritto dall'installazione per Windows.</summary>
    public bool CanSelect => File.Exists(_paths.EngineConfigJson);

    /// <summary>Le cartelle di <c>modelli</c> che contengono un modello pronto, in ordine di nome.</summary>
    public IReadOnlyList<InstalledModel> List()
    {
        if (!Directory.Exists(_paths.ModelsDirectory))
        {
            return [];
        }

        try
        {
            return [.. Directory.EnumerateDirectories(_paths.ModelsDirectory)
                .Where(directory => File.Exists(Path.Combine(directory, "config.json")))
                .Select(directory => (Id: Path.GetFileName(directory), Directory: directory))
                .OrderBy(model => model.Id, StringComparer.OrdinalIgnoreCase)
                .Select(model => new InstalledModel(
                    model.Id, model.Directory, string.Equals(model.Id, _options.Model.ModelId, StringComparison.OrdinalIgnoreCase)))];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Fa del modello indicato quello in uso: lo scrive in <c>medagent.json</c> e aggiorna il comando
    /// di avvio. Il motore va fermato prima e riavviato dopo: lo fa chi chiama.
    /// </summary>
    public void Select(string id)
    {
        var model = List().FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Il modello {id} non è nella cartella dei modelli.");
        if (!CanSelect)
        {
            throw new InvalidOperationException("Manca medagent.json: il modello si sceglie rilanciando l'installazione.");
        }

        JsonObject root;
        try
        {
            root = JsonNode.Parse(File.ReadAllText(_paths.EngineConfigJson)) as JsonObject
                ?? throw new InvalidOperationException("medagent.json non è leggibile: rilancia l'installazione.");
        }
        catch (JsonException e)
        {
            throw new InvalidOperationException("medagent.json non è leggibile: rilancia l'installazione.", e);
        }

        // Quanti esperti tenere in RAM dipende dal modello: quello del modello che si lascia si ricorda,
        // così tornandoci si ritrova la scelta fatta dall'installazione (o a mano).
        if (root[RememberedCaps] is not JsonObject remembered)
        {
            root[RememberedCaps] = remembered = [];
        }

        var previous = Text(root["modello_id"]);
        if (previous.Length > 0)
        {
            remembered[previous] = Text(root["cap"]);
        }

        root["modello_id"] = model.Id;
        root["dir_modello"] = model.Directory;
        root["cap"] = remembered[model.Id] is { } known ? Text(known) : DefaultCap(model.Id);

        var temporary = _paths.EngineConfigJson + ".nuovo";
        File.WriteAllText(temporary, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, _paths.EngineConfigJson, overwrite: true);
        Apply();
    }

    /// <summary>
    /// Gli esperti per strato da tenere in RAM, come li sceglie l'installazione: solo il modello 26B
    /// li ha, e sono tanti quanti ne regge la memoria del PC.
    /// </summary>
    internal string DefaultCap(string modelId)
    {
        if (!modelId.Contains("26b", StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        var gigabytes = _memoryBytes() / (1024d * 1024 * 1024);
        return gigabytes >= 30 ? "128" : gigabytes >= 22 ? "64" : gigabytes >= 14 ? "32" : "16";
    }

    private static string Text(JsonNode? node) => node switch
    {
        null => "",
        JsonValue value when value.TryGetValue<string>(out var text) => text,
        _ => node.ToJsonString(),
    };

    /// <summary>Rilegge il file dell'installazione e porta nelle opzioni in uso il modello e il suo comando di avvio.</summary>
    private void Apply()
    {
        var fresh = new MedAgentOptions();
        new ConfigurationBuilder().AddInMemoryCollection(EngineConfigReader.Read(_paths)).Build().Bind(fresh);
        var (current, read) = (_options.Model, fresh.Model);
        current.ModelId = read.ModelId;
        current.StartCommand = read.StartCommand ?? current.StartCommand;
        current.StartArguments.Clear();
        foreach (var argument in read.StartArguments)
        {
            current.StartArguments.Add(argument);
        }
    }
}
