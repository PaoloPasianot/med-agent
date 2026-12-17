using System.Collections.ObjectModel;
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
    [NotifyPropertyChangedFor(nameof(HasSelection))]
    [NotifyCanExecuteChangedFor(nameof(RunCommand))]
    public partial RecipeItemViewModel? SelectedRecipe { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorMessage { get; set; } = "";

    [ObservableProperty]
    public partial bool IsEmpty { get; set; } = true;

    public bool HasSelection => SelectedRecipe is { IsValid: true };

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
