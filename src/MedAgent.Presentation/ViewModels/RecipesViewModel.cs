using System.Collections.ObjectModel;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MedAgent.Core.Recipes;
using MedAgent.Presentation.Services;

namespace MedAgent.Presentation.ViewModels;

/// <summary>Un campo del modulo di una ricetta.</summary>
public sealed partial class RecipeParameterViewModel : ObservableObject
{
    private readonly IDialogService _dialogs;

    public RecipeParameterViewModel(RecipeParameter parameter, IDialogService dialogs)
    {
        ArgumentNullException.ThrowIfNull(parameter);
        _dialogs = dialogs;
        Key = parameter.Key;
        Label = parameter.Description.Length > 0 ? parameter.Description : parameter.Key;
        IsFile = parameter.InputType == RecipeInputType.File;
        IsSelect = parameter.InputType == RecipeInputType.Select && parameter.Options.Count > 0;
        IsRequired = parameter.Default is null;
        Options = parameter.Options;
        Value = parameter.Default ?? "";
    }

    public string Key { get; }

    public string Label { get; }

    public bool IsFile { get; }

    public bool IsSelect { get; }

    /// <summary>Un campo di testo libero: né file né scelta.</summary>
    public bool IsText => !IsFile && !IsSelect;

    public bool IsRequired { get; }

    public IReadOnlyList<string> Options { get; }

    [ObservableProperty]
    public partial string Value { get; set; }

    [RelayCommand]
    private async Task BrowseAsync()
    {
        if (await _dialogs.PickFileAsync() is { } path)
        {
            Value = path;
        }
    }
}

/// <summary>Un parametro nell'editor di una ricetta: nasce da una variabile scritta nel testo (FR-230).</summary>
public sealed partial class RecipeParameterEditViewModel : ObservableObject
{
    public RecipeParameterEditViewModel(string key) => Key = key;

    public string Key { get; }

    [ObservableProperty]
    public partial string Description { get; set; } = "";

    /// <summary>Il valore è un documento: nella ricetta entra il suo testo.</summary>
    [ObservableProperty]
    public partial bool IsFile { get; set; }

    /// <summary>Il valore usato se il medico non ne dà uno; vuoto: il parametro è obbligatorio.</summary>
    [ObservableProperty]
    public partial string DefaultValue { get; set; } = "";

    public RecipeParameter ToParameter()
    {
        // Un file non può avere un valore predefinito (FR-062).
        var defaultValue = IsFile || DefaultValue.Length == 0 ? null : DefaultValue;
        return new RecipeParameter(
            Key, IsFile ? RecipeInputType.File : RecipeInputType.Text,
            defaultValue is null ? RecipeRequirement.Required : RecipeRequirement.Optional,
            Description.Trim().Length > 0 ? Description.Trim() : Key, defaultValue, []);
    }
}

/// <summary>Una ricetta nell'elenco; se il file ha un errore, lo mostra al posto della descrizione.</summary>
public sealed class RecipeItemViewModel
{
    public RecipeItemViewModel(string name, Recipe? recipe, string? error)
    {
        Name = name;
        Recipe = recipe;
        Title = recipe?.Title ?? name;
        Description = recipe?.Description ?? error ?? "";
        IsValid = recipe is not null;
    }

    public string Name { get; }

    public Recipe? Recipe { get; }

    /// <summary>Il nome che una tecnologia assistiva legge per questa voce dell'elenco.</summary>
    public override string ToString() => Title;

    public string Title { get; }

    public string Description { get; }

    public bool IsValid { get; }
}

/// <summary>Le ricette (FR-103): elenco, modulo dei parametri, avvio.</summary>
public sealed partial class RecipesViewModel : ObservableObject
{
    private readonly RecipeCatalog _catalog;
    private readonly IDialogService _dialogs;

    public RecipesViewModel(RecipeCatalog catalog, IDialogService dialogs)
    {
        _catalog = catalog;
        _dialogs = dialogs;
    }

    public ObservableCollection<RecipeItemViewModel> Recipes { get; } = [];

    public ObservableCollection<RecipeParameterViewModel> Parameters { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSelection), nameof(ShowPlaceholder))]
    [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(EditSelectedCommand), nameof(DeleteSelectedCommand))]
    public partial RecipeItemViewModel? SelectedRecipe { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPlaceholder))]
    public partial bool IsEmpty { get; set; } = true;

    public bool HasSelection => SelectedRecipe is { IsValid: true };

    /// <summary>C'è un elenco ma non si è ancora scelto niente: la pagina dice che cosa fare.</summary>
    public bool ShowPlaceholder => !IsEmpty && !HasSelection;

    /// <summary>L'editor è aperto (FR-230).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBrowsing))]
    public partial bool IsEditing { get; set; }

    public bool IsBrowsing => !IsEditing;

    [ObservableProperty]
    public partial string EditTitle { get; set; } = "";

    [ObservableProperty]
    public partial string EditDescription { get; set; } = "";

    [ObservableProperty]
    public partial string EditInstructions { get; set; } = "";

    [ObservableProperty]
    public partial string EditPrompt { get; set; } = "";

    /// <summary>La ricetta può usare gli strumenti dell'agente.</summary>
    [ObservableProperty]
    public partial bool EditUseTools { get; set; }

    /// <summary>I parametri: uno per ogni <c>{{ variabile }}</c> scritta nelle istruzioni o nel messaggio.</summary>
    public ObservableCollection<RecipeParameterEditViewModel> EditParameters { get; } = [];

    /// <summary>Dà titolo e primo messaggio della conversazione aperta nella chat, se c'è (FR-231).</summary>
    public Func<(string Title, string FirstMessage)?>? CurrentConversation { get; set; }

    private string? _editingName;

    public bool HasError => ErrorMessage.Length > 0;

    /// <summary>Una ricetta è pronta per partire nella chat.</summary>
    public event EventHandler<RenderedRecipe>? RunRequested;

    [RelayCommand]
    private void Refresh()
    {
        Recipes.Clear();
        foreach (var name in _catalog.ListNames())
        {
            try
            {
                Recipes.Add(new RecipeItemViewModel(name, _catalog.Load(name), null));
            }
            catch (RecipeException e)
            {
                // Una ricetta sbagliata resta nell'elenco con il suo errore: il medico sa quale correggere (S5).
                Recipes.Add(new RecipeItemViewModel(name, null, e.Message));
            }
        }

        IsEmpty = Recipes.Count == 0;
        SelectedRecipe = null;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task RunAsync()
    {
        var recipe = SelectedRecipe!.Recipe!;
        ErrorMessage = "";
        var missing = Parameters.FirstOrDefault(p => p.IsRequired && string.IsNullOrWhiteSpace(p.Value));
        if (missing is not null)
        {
            ErrorMessage = $"Manca: {missing.Label}";
            return;
        }

        try
        {
            var values = Parameters.Where(p => p.Value.Length > 0).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            var rendered = await Task.Run(() => _catalog.RenderAsync(recipe, values));
            RunRequested?.Invoke(this, rendered);
        }
        catch (RecipeException e)
        {
            ErrorMessage = e.Message;
        }
    }

    [RelayCommand]
    private void NewRecipe() => OpenEditor(null, "", "", "", "", useTools: false, []);

    /// <summary>Una ricetta nuova dal primo messaggio della conversazione aperta (FR-231).</summary>
    [RelayCommand]
    private void NewFromConversation()
    {
        if (CurrentConversation?.Invoke() is { } conversation)
        {
            OpenEditor(null, conversation.Title, "", "", conversation.FirstMessage, useTools: true, []);
        }
        else
        {
            ErrorMessage = "Nella chat non c'è una conversazione da cui partire.";
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void EditSelected()
    {
        var recipe = SelectedRecipe!.Recipe!;
        OpenEditor(recipe.Name, recipe.Title, recipe.Description, recipe.Instructions ?? "", recipe.Prompt ?? "", recipe.UseTools, recipe.Parameters);
    }

    [RelayCommand]
    private void CancelEdit()
    {
        IsEditing = false;
        ErrorMessage = "";
    }

    [RelayCommand]
    private void SaveEdit()
    {
        var name = _editingName ?? FileName(EditTitle);
        try
        {
            _catalog.Save(new Recipe(
                name, EditTitle.Trim(), EditDescription.Trim(),
                EditInstructions.Trim().Length > 0 ? EditInstructions.Trim() : null,
                EditPrompt.Trim().Length > 0 ? EditPrompt.Trim() : null,
                [.. EditParameters.Select(p => p.ToParameter())], EditUseTools, _editingTemperature, []));
        }
        catch (RecipeException e)
        {
            ErrorMessage = e.Message;
            return;
        }

        IsEditing = false;
        Refresh();
        SelectedRecipe = Recipes.FirstOrDefault(r => r.Name == name);
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task DeleteSelectedAsync()
    {
        var recipe = SelectedRecipe!;
        if (await _dialogs.ConfirmAsync("Cancellare questa richiesta pronta?", $"\"{recipe.Title}\" verrà cancellata. Non si può annullare.", "Cancella"))
        {
            _catalog.Delete(recipe.Name);
            Refresh();
        }
    }

    private float? _editingTemperature;

    private void OpenEditor(
        string? name, string title, string description, string instructions, string prompt, bool useTools, IReadOnlyList<RecipeParameter> parameters)
    {
        _editingName = name;
        _editingTemperature = name is null ? null : SelectedRecipe?.Recipe?.Temperature;
        ErrorMessage = "";
        EditParameters.Clear();
        EditTitle = title;
        EditDescription = description;
        EditUseTools = useTools;
        EditInstructions = instructions;
        EditPrompt = prompt;
        SyncParameters();
        foreach (var parameter in parameters)
        {
            if (EditParameters.FirstOrDefault(p => p.Key == parameter.Key) is { } edit)
            {
                edit.Description = parameter.Description;
                edit.IsFile = parameter.InputType == RecipeInputType.File;
                edit.DefaultValue = parameter.Default ?? "";
            }
        }

        IsEditing = true;
    }

    /// <summary>Tiene i parametri uguali alle variabili scritte nel testo: così la ricetta supera sempre il controllo di FR-062.</summary>
    private void SyncParameters()
    {
        var used = TemplateRenderer.FindVariables(EditInstructions).Union(TemplateRenderer.FindVariables(EditPrompt)).Order(StringComparer.Ordinal).ToList();
        foreach (var stale in EditParameters.Where(p => !used.Contains(p.Key)).ToList())
        {
            EditParameters.Remove(stale);
        }

        foreach (var key in used.Where(key => EditParameters.All(p => p.Key != key)))
        {
            EditParameters.Add(new RecipeParameterEditViewModel(key));
        }
    }

    partial void OnEditInstructionsChanged(string value) => SyncParameters();

    partial void OnEditPromptChanged(string value) => SyncParameters();

    /// <summary>Il nome del file dal titolo: minuscole, cifre e trattini.</summary>
    private static string FileName(string title)
    {
        var name = new StringBuilder();
        foreach (var c in title.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD))
        {
            if (c is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
            {
                name.Append(c);
            }
            else if (c is ' ' or '-' or '_' && name.Length > 0 && name[^1] != '-')
            {
                name.Append('-');
            }
        }

        var result = name.ToString().Trim('-');
        return result.Length == 0 ? "richiesta" : result.Length > 60 ? result[..60].Trim('-') : result;
    }

    partial void OnSelectedRecipeChanged(RecipeItemViewModel? value)
    {
        Parameters.Clear();
        ErrorMessage = "";
        foreach (var parameter in value?.Recipe?.Parameters ?? [])
        {
            Parameters.Add(new RecipeParameterViewModel(parameter, _dialogs));
        }
    }
}
