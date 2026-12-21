using System.Globalization;
using MedAgent.Core.Configuration;
using MedAgent.Core.Tools;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Serialization;

namespace MedAgent.Core.Recipes;

/// <summary>Le ricette nella cartella di MedAgent: lettura, controlli, valori (FR-060 … FR-065).</summary>
public sealed partial class RecipeCatalog
{
    private const int MaxParameters = 32;
    private static readonly string[] UsedFields =
        ["version", "title", "description", "instructions", "prompt", "parameters", "extensions", "settings"];

    private readonly string _directory;
    private readonly IDocumentReader _reader;

    public RecipeCatalog(AppPaths paths, IDocumentReader reader)
    {
        _directory = paths.RecipesDirectory;
        _reader = reader;
    }

    /// <summary>I nomi delle ricette presenti.</summary>
    public IReadOnlyList<string> ListNames() =>
        Directory.Exists(_directory)
            ? [.. Directory.EnumerateFiles(_directory, "*.yaml").Select(Path.GetFileNameWithoutExtension).Order(StringComparer.CurrentCultureIgnoreCase)!]
            : [];

    /// <summary>Legge e controlla una ricetta per nome.</summary>
    public Recipe Load(string name)
    {
        var file = Path.Combine(_directory, name + ".yaml");
        if (name.AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || !File.Exists(file))
        {
            throw new RecipeException($"La richiesta pronta \"{name}\" non esiste in {_directory}.");
        }

        return Parse(name, File.ReadAllText(file));
    }

    /// <summary>
    /// Scrive una ricetta nella cartella (FR-230). Prima la rilegge con gli stessi controlli di
    /// <see cref="Parse"/>: una ricetta che non si potrebbe caricare non viene salvata.
    /// </summary>
    public void Save(Recipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        if (!ValidName().IsMatch(recipe.Name))
        {
            throw new RecipeException("Il nome del file della richiesta pronta può avere solo lettere, cifre, trattini e trattini bassi.");
        }

        var yaml = ToYaml(recipe);
        Parse(recipe.Name, yaml);
        Directory.CreateDirectory(_directory);
        var file = Path.Combine(_directory, recipe.Name + ".yaml");
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, yaml, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temporary, file, overwrite: true);
    }

    public void Delete(string name)
    {
        if (ValidName().IsMatch(name ?? ""))
        {
            File.Delete(Path.Combine(_directory, name + ".yaml"));
        }
    }

    /// <summary>La ricetta nel formato YAML delle ricette di goose (FR-060).</summary>
    public static string ToYaml(Recipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        var root = new Dictionary<string, object?> { ["version"] = "1.0.0", ["title"] = recipe.Title, ["description"] = recipe.Description };
        if (!string.IsNullOrWhiteSpace(recipe.Instructions))
        {
            root["instructions"] = recipe.Instructions;
        }

        if (!string.IsNullOrWhiteSpace(recipe.Prompt))
        {
            root["prompt"] = recipe.Prompt;
        }

        if (recipe.Parameters.Count > 0)
        {
            root["parameters"] = recipe.Parameters.Select(parameter =>
            {
                var item = new Dictionary<string, object?>
                {
                    ["key"] = parameter.Key,
                    ["input_type"] = parameter.InputType == RecipeInputType.Text ? "string" : parameter.InputType.ToString().ToLowerInvariant(),
                    ["requirement"] = parameter.Requirement == RecipeRequirement.UserPrompt ? "user_prompt" : parameter.Requirement.ToString().ToLowerInvariant(),
                    ["description"] = parameter.Description,
                };
                if (parameter.Default is not null)
                {
                    item["default"] = parameter.Default;
                }

                if (parameter.Options.Count > 0)
                {
                    item["options"] = parameter.Options.ToList();
                }

                return item;
            }).ToList();
        }

        if (!recipe.UseTools)
        {
            root["extensions"] = new List<string>();
        }

        if (recipe.Temperature is { } temperature)
        {
            root["settings"] = new Dictionary<string, object?> { ["temperature"] = temperature };
        }

        return new SerializerBuilder().Build().Serialize(root);
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_-]{0,63}$")]
    private static partial Regex ValidName();

    /// <summary>Legge e controlla il testo di una ricetta (FR-062).</summary>
    public static Recipe Parse(string name, string yaml)
    {
        Dictionary<object, object?> root;
        try
        {
            root = new DeserializerBuilder().Build().Deserialize<Dictionary<object, object?>>(yaml)
                ?? throw new RecipeException($"La richiesta pronta \"{name}\" è vuota.");
        }
        catch (YamlException e)
        {
            throw new RecipeException($"La richiesta pronta \"{name}\" non è YAML valido (riga {e.Start.Line}).", e);
        }

        // goose accetta anche la ricetta dentro una chiave "recipe".
        if (root.TryGetValue("recipe", out var wrapped) && wrapped is Dictionary<object, object?> inner)
        {
            root = inner;
        }

        string? Text(string key) => root.TryGetValue(key, out var value) ? value?.ToString() : null;
        string Required(string key) => Text(key) is { } value && !string.IsNullOrWhiteSpace(value)
            ? value.Trim()
            : throw new RecipeException($"Nella richiesta pronta \"{name}\" manca \"{key}\".");

        var title = Required("title");
        var description = Required("description");
        var instructions = Text("instructions");
        var prompt = Text("prompt");
        if (string.IsNullOrWhiteSpace(instructions) && string.IsNullOrWhiteSpace(prompt))
        {
            throw new RecipeException($"La richiesta pronta \"{name}\" deve avere almeno uno tra \"instructions\" e \"prompt\".");
        }

        var parameters = ParseParameters(name, root.GetValueOrDefault("parameters"));
        var used = TemplateRenderer.FindVariables(instructions).Union(TemplateRenderer.FindVariables(prompt)).ToHashSet(StringComparer.Ordinal);
        var declared = parameters.Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
        if (used.Except(declared).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } missing)
        {
            throw new RecipeException($"Nella richiesta pronta \"{name}\" si usa {Quote(missing)} ma non è tra i parametri.");
        }

        if (declared.Except(used).Order(StringComparer.Ordinal).ToList() is { Count: > 0 } unused)
        {
            throw new RecipeException($"Nella richiesta pronta \"{name}\" il parametro {Quote(unused)} non è usato da nessuna parte.");
        }

        // "extensions: []" significa nessuno strumento; senza il campo valgono quelli configurati (FR-064).
        var useTools = !(root.TryGetValue("extensions", out var extensions) && extensions is List<object?> { Count: 0 });
        float? temperature = null;
        if (root.GetValueOrDefault("settings") is Dictionary<object, object?> settings
            && settings.GetValueOrDefault("temperature") is { } raw
            && float.TryParse(raw.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            temperature = parsed;
        }

        var warnings = root.Keys.Select(k => k.ToString() ?? "").Where(k => !UsedFields.Contains(k, StringComparer.Ordinal))
            .Select(k => $"Il campo \"{k}\" non è usato da MedAgent.").ToList();
        return new Recipe(name, title, description, instructions, prompt, parameters, useTools, temperature, warnings);
    }

    /// <summary>
    /// Mette i valori nella ricetta: quelli dati, poi i predefiniti; di un parametro <c>file</c> entra
    /// il testo del documento (FR-063).
    /// </summary>
    public async Task<RenderedRecipe> RenderAsync(
        Recipe recipe, IReadOnlyDictionary<string, string> values, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        if (values.Keys.Except(recipe.Parameters.Select(p => p.Key), StringComparer.Ordinal).ToList() is { Count: > 0 } unknown)
        {
            throw new RecipeException($"La richiesta pronta \"{recipe.Name}\" non ha il parametro {Quote(unknown)}.");
        }

        var resolved = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var parameter in recipe.Parameters)
        {
            if (!values.TryGetValue(parameter.Key, out var value))
            {
                value = parameter.Default ?? throw new RecipeException(
                    $"La richiesta pronta \"{recipe.Name}\" vuole il parametro \"{parameter.Key}\": {parameter.Description}");
            }

            if (parameter.InputType == RecipeInputType.Select && parameter.Options.Count > 0 && !parameter.Options.Contains(value, StringComparer.Ordinal))
            {
                throw new RecipeException($"Il parametro \"{parameter.Key}\" deve essere uno tra: {string.Join(", ", parameter.Options)}.");
            }

            if (parameter.InputType == RecipeInputType.File)
            {
                try
                {
                    value = ToolOutput.RemoveInvisibleTags(await _reader.ReadAsync(Path.GetFullPath(value), cancellationToken)).Trim();
                }
                catch (DocumentReadException e)
                {
                    throw new RecipeException(e.Message, e);
                }
            }

            resolved[parameter.Key] = value;
        }

        return new RenderedRecipe(
            recipe,
            recipe.Instructions is null ? null : TemplateRenderer.Render(recipe.Instructions, resolved),
            recipe.Prompt is null ? null : TemplateRenderer.Render(recipe.Prompt, resolved));
    }

    private static string Quote(IEnumerable<string> names) => string.Join(", ", names.Select(n => $"\"{n}\""));

    private static List<RecipeParameter> ParseParameters(string recipe, object? node)
    {
        var parameters = new List<RecipeParameter>();
        if (node is not List<object?> list)
        {
            return parameters;
        }

        foreach (var item in list.OfType<Dictionary<object, object?>>())
        {
            string? Text(string key) => item.TryGetValue(key, out var value) ? value?.ToString() : null;
            var key = Text("key") ?? throw new RecipeException($"Nella richiesta pronta \"{recipe}\" c'è un parametro senza \"key\".");
            if (parameters.Any(p => p.Key == key))
            {
                throw new RecipeException($"Nella richiesta pronta \"{recipe}\" il parametro \"{key}\" è dichiarato due volte.");
            }

            var declaredType = Text("input_type");
            var type = ParseEnum(declaredType == "string" ? "text" : declaredType, RecipeInputType.Text, recipe, key);
            var requirement = ParseEnum(Text("requirement")?.Replace("_", "", StringComparison.Ordinal), RecipeRequirement.Required, recipe, key);
            var defaultValue = Text("default");
            if (type == RecipeInputType.File && defaultValue is not null)
            {
                throw new RecipeException($"Nella richiesta pronta \"{recipe}\" il parametro \"{key}\" è un file: non può avere un valore predefinito.");
            }

            if (requirement == RecipeRequirement.Optional && defaultValue is null)
            {
                throw new RecipeException($"Nella richiesta pronta \"{recipe}\" il parametro \"{key}\" è facoltativo: deve avere un valore predefinito.");
            }

            var options = item.GetValueOrDefault("options") is List<object?> values
                ? values.Select(v => v?.ToString() ?? "").ToList()
                : [];
            parameters.Add(new RecipeParameter(key, type, requirement, Text("description") ?? "", defaultValue, options));
        }

        if (parameters.Count > MaxParameters)
        {
            throw new RecipeException($"La richiesta pronta \"{recipe}\" ha {parameters.Count} parametri: il massimo è {MaxParameters}.");
        }

        return parameters;
    }

    private static T ParseEnum<T>(string? text, T fallback, string recipe, string key)
        where T : struct, Enum =>
        text is null ? fallback
        : Enum.TryParse<T>(text, ignoreCase: true, out var value) ? value
        : throw new RecipeException($"Nella richiesta pronta \"{recipe}\" il parametro \"{key}\" ha un valore non valido: \"{text}\".");
}
