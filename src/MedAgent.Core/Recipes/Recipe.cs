namespace MedAgent.Core.Recipes;

public enum RecipeInputType
{
    /// <summary>Testo libero (<c>string</c> nel file).</summary>
    Text,
    Number,
    Boolean,
    Date,
    File,
    Select,
}

public enum RecipeRequirement
{
    Required,
    Optional,
    UserPrompt,
}

/// <summary>Un parametro di una ricetta.</summary>
public sealed record RecipeParameter(
    string Key, RecipeInputType InputType, RecipeRequirement Requirement, string Description, string? Default, IReadOnlyList<string> Options);

/// <summary>
/// Una ricetta: un compito già scritto, con i suoi parametri. Il formato è quello delle ricette di
/// goose (FR-060).
/// </summary>
/// <param name="Name">Il nome del file, senza estensione.</param>
/// <param name="Title">Il titolo per il medico.</param>
/// <param name="Description">Che cosa fa.</param>
/// <param name="Instructions">Istruzioni aggiunte al prompt di sistema.</param>
/// <param name="Prompt">Il primo messaggio.</param>
/// <param name="Parameters">I parametri.</param>
/// <param name="UseTools">Falso se la ricetta dichiara <c>extensions: []</c> (FR-064).</param>
/// <param name="Temperature">La temperatura, se indicata.</param>
/// <param name="Warnings">Campi presenti nel file che MedAgent non usa.</param>
public sealed record Recipe(
    string Name,
    string Title,
    string Description,
    string? Instructions,
    string? Prompt,
    IReadOnlyList<RecipeParameter> Parameters,
    bool UseTools,
    float? Temperature,
    IReadOnlyList<string> Warnings);

/// <summary>Una ricetta con i valori al loro posto, pronta per partire.</summary>
public sealed record RenderedRecipe(Recipe Recipe, string? Instructions, string? Prompt);

/// <summary>Una ricetta che non si può usare; il messaggio dice quale e perché (FR-062).</summary>
public sealed class RecipeException : Exception
{
    public RecipeException()
    {
    }

    public RecipeException(string message)
        : base(message)
    {
    }

    public RecipeException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
