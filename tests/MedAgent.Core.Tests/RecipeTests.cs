using MedAgent.Core.Agents;
using MedAgent.Core.Recipes;

namespace MedAgent.Core.Tests;

[TestClass]
public sealed class RecipeTests
{
    private const string Minimal = "title: T\ndescription: D\n";

    private static string ExistingRecipe()
    {
        var directory = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(directory, "MedAgent.slnx")))
        {
            directory = Path.GetDirectoryName(directory) ?? throw new InvalidOperationException("Radice del repository non trovata.");
        }

        return File.ReadAllText(Path.Combine(directory, "pacchetto", "ricette", "analizza-referto.yaml"));
    }

    [TestMethod]
    [Description("FR-060, FR-064: la ricetta di goose già nel pacchetto resta valida: titolo, parametro, nessuno strumento, temperatura.")]
    public void Legge_la_ricetta_del_pacchetto()
    {
        var recipe = RecipeCatalog.Parse("analizza-referto", ExistingRecipe());

        Assert.AreEqual("Analizza referto", recipe.Title);
        StringAssert.StartsWith(recipe.Description, "Segnala al medico");
        var parameter = recipe.Parameters.Single();
        Assert.AreEqual("testo", parameter.Key);
        Assert.AreEqual(RecipeInputType.Text, parameter.InputType);
        Assert.AreEqual(RecipeRequirement.Required, parameter.Requirement);
        Assert.IsFalse(recipe.UseTools, "extensions: [] significa nessuno strumento");
        Assert.AreEqual(0.2f, recipe.Temperature);
        Assert.IsEmpty(recipe.Warnings);
    }

    [TestMethod]
    [Description("FR-061: variabili e filtri; indent rientra tutte le righe tranne la prima, come nella ricetta del pacchetto.")]
    public void Sostituisce_variabili_e_filtri()
    {
        var values = new Dictionary<string, string> { ["testo"] = "riga uno\nriga due", ["nome"] = "  Rossi " };

        Assert.AreEqual("  riga uno\n  riga due", TemplateRenderer.Render("  {{ testo | indent(2) }}", values));
        Assert.AreEqual("[ROSSI]", TemplateRenderer.Render("[{{nome|trim|upper}}]", values));
        Assert.AreEqual("{ non una variabile }", TemplateRenderer.Render("{ non una variabile }", values));
        CollectionAssert.AreEquivalent((string[])["testo", "nome"], TemplateRenderer.FindVariables("{{ testo }} {{nome | trim}} {{ testo }}").ToArray());
        StringAssert.Contains(Assert.ThrowsExactly<RecipeException>(() => TemplateRenderer.Render("{{ manca }}", values)).Message, "\"manca\"");
        StringAssert.Contains(Assert.ThrowsExactly<RecipeException>(() => TemplateRenderer.Render("{{ nome | capitalize }}", values)).Message, "capitalize");
    }

    [TestMethod]
    [Description("FR-062: ogni errore di una ricetta dice che cosa non va e in quale ricetta.")]
    [DataRow("description: D\nprompt: ciao\n", "manca \"title\"")]
    [DataRow(Minimal, "almeno uno tra")]
    [DataRow(Minimal + "prompt: \"{{ referto }}\"\n", "\"referto\" ma non è tra i parametri")]
    [DataRow(Minimal + "prompt: ciao\nparameters:\n  - key: inutile\n", "\"inutile\" non è usato")]
    [DataRow(Minimal + "prompt: \"{{ a }}\"\nparameters:\n  - key: a\n    requirement: optional\n", "deve avere un valore predefinito")]
    [DataRow(Minimal + "prompt: \"{{ a }}\"\nparameters:\n  - key: a\n    input_type: file\n    default: C:/x.pdf\n", "non può avere un valore predefinito")]
    [DataRow(Minimal + "prompt: \"{{ a }}\"\nparameters:\n  - key: a\n  - key: a\n", "dichiarato due volte")]
    [DataRow(Minimal + "prompt: \"{{ a }}\"\nparameters:\n  - key: a\n    input_type: matrice\n", "valore non valido")]
    [DataRow("title: [non chiuso\n", "non è YAML valido")]
    public void Rifiuta_le_ricette_sbagliate(string yaml, string expected)
    {
        var error = Assert.ThrowsExactly<RecipeException>(() => RecipeCatalog.Parse("prova", yaml));

        StringAssert.Contains(error.Message, expected);
        StringAssert.Contains(error.Message, "\"prova\"");
    }

    [TestMethod]
    [Description("FR-060, FR-062: i campi che MedAgent non usa sono segnalati, non rifiutati; più di 32 parametri sì.")]
    public void Segnala_i_campi_non_usati()
    {
        var recipe = RecipeCatalog.Parse("prova", Minimal + "prompt: ciao\nactivities: [uno]\nsub_recipes: []\n");
        Assert.HasCount(2, recipe.Warnings);
        Assert.IsTrue(recipe.UseTools, "senza il campo extensions valgono gli strumenti configurati");

        var many = Minimal + "prompt: \"" + string.Concat(Enumerable.Range(0, 33).Select(i => $"{{{{ p{i} }}}}")) + "\"\nparameters:\n"
            + string.Concat(Enumerable.Range(0, 33).Select(i => $"  - key: p{i}\n"));
        StringAssert.Contains(Assert.ThrowsExactly<RecipeException>(() => RecipeCatalog.Parse("prova", many)).Message, "il massimo è 32");
    }

    [TestMethod]
    [Description("FR-230: una ricetta scritta dall'editor si rilegge uguale, anche con più righe, virgolette e filtri; una ricetta sbagliata o un nome non valido non si salvano.")]
    public async Task Salva_e_rilegge_una_ricetta()
    {
        await using var home = new TestHome();
        var catalog = new RecipeCatalog(home.Paths, new Tools.ProcessDocumentReader(home.Options.Tools, home.Paths));
        var recipe = new Recipe(
            "controllo-esami", "Controllo: esami \"di routine\"", "Segnala i valori fuori norma.",
            "Rispondi in {{ righe }} righe.\nNon inventare: se manca, dillo.",
            "Referto:\n```\n{{ referto | indent(2) }}\n```\n# non è un commento: è testo",
            [
                new RecipeParameter("referto", RecipeInputType.File, RecipeRequirement.Required, "Il referto", null, []),
                new RecipeParameter("righe", RecipeInputType.Text, RecipeRequirement.Optional, "Quante righe", "5", []),
            ],
            UseTools: false, Temperature: 0.2f, []);

        catalog.Save(recipe);
        var loaded = catalog.Load("controllo-esami");

        Assert.AreEqual(recipe.Title, loaded.Title);
        Assert.AreEqual(recipe.Instructions, loaded.Instructions);
        Assert.AreEqual(recipe.Prompt, loaded.Prompt);
        CollectionAssert.AreEqual(recipe.Parameters.Select(p => (p.Key, p.InputType, p.Requirement, p.Description, p.Default)).ToList(),
            loaded.Parameters.Select(p => (p.Key, p.InputType, p.Requirement, p.Description, p.Default)).ToList());
        Assert.IsFalse(loaded.UseTools);
        Assert.AreEqual(0.2f, loaded.Temperature);
        Assert.IsEmpty(loaded.Warnings);

        StringAssert.Contains(Assert.ThrowsExactly<RecipeException>(() => catalog.Save(recipe with { Name = "../fuori" })).Message, "solo lettere");
        StringAssert.Contains(Assert.ThrowsExactly<RecipeException>(() => catalog.Save(recipe with { Name = "rotta", Prompt = "senza variabili", Instructions = null })).Message, "non è usato");
        CollectionAssert.AreEqual((string[])["controllo-esami"], catalog.ListNames().ToArray(), "la ricetta sbagliata non è stata scritta");

        catalog.Delete("controllo-esami");
        Assert.IsEmpty(catalog.ListNames());
    }

    [TestMethod]
    [Description("S5; FR-063, FR-064, FR-065: una ricetta della cartella, con un parametro file letto dal lettore, parte in una conversazione nuova senza strumenti.")]
    public async Task Esegue_una_ricetta_con_un_file()
    {
        await using var home = new TestHome();
        Directory.CreateDirectory(home.Paths.RecipesDirectory);
        File.WriteAllText(Path.Combine(home.Paths.RecipesDirectory, "riassumi.yaml"), """
            title: Riassumi
            description: Riassume un documento.
            instructions: Riassumi in {{ righe }} righe.
            prompt: |
              Documento:
              {{ documento }}
            parameters:
              - key: documento
                input_type: file
                requirement: required
                description: Il documento da riassumere
              - key: righe
                input_type: number
                requirement: optional
                default: "3"
            extensions: []
            settings:
              temperature: 0.1
            """);
        var file = home.WriteFile("lettera.txt", "Dimissione del 12/12/2026.");
        var catalog = new RecipeCatalog(home.Paths, new Tools.ProcessDocumentReader(home.Options.Tools, home.Paths));
        CollectionAssert.AreEqual((string[])["riassumi"], catalog.ListNames().ToArray());
        var recipe = catalog.Load("riassumi");

        var rendered = await catalog.RenderAsync(recipe, new Dictionary<string, string> { ["documento"] = file });

        Assert.AreEqual("Riassumi in 3 righe.", rendered.Instructions);
        Assert.AreEqual("Documento:\nDimissione del 12/12/2026.\n", rendered.Prompt);
        StringAssert.Contains((await Assert.ThrowsExactlyAsync<RecipeException>(() => catalog.RenderAsync(recipe, new Dictionary<string, string>()))).Message, "\"documento\"");
        StringAssert.Contains((await Assert.ThrowsExactlyAsync<RecipeException>(
            () => catalog.RenderAsync(recipe, new Dictionary<string, string> { ["documento"] = file, ["altro"] = "x" }))).Message, "\"altro\"");
        StringAssert.Contains(Assert.ThrowsExactly<RecipeException>(() => catalog.Load("../fuori")).Message, "non esiste");

        home.Engine.ReplyText("Riassunto.");
        var conversation = await home.NewConversationAsync(new ConversationRequest(
            home.Work, rendered.Instructions, recipe.UseTools, recipe.Temperature, Persist: true, Title: recipe.Title));
        var events = await conversation.SendAsync(rendered.Prompt!).CollectAsync();

        Assert.AreEqual("Riassunto.", events.Text());
        var request = home.Engine.Requests.Single();
        Assert.IsFalse(request.TryGetProperty("tools", out _), "nessuno strumento");
        Assert.AreEqual(0.1, request.GetProperty("temperature").GetDouble(), 0.0001);
        StringAssert.EndsWith(home.Engine.LastMessages()[0].Content, "Riassumi in 3 righe.");
        Assert.AreEqual("Riassumi", (await home.Sessions.ListAsync()).Single().Title);

        // Ripresa: la conversazione resta senza strumenti e con le sue istruzioni.
        home.Engine.ReplyText("Ancora.");
        var resumed = await home.Conversations.ResumeAsync(conversation.SessionId);
        await resumed!.SendAsync("continua").CollectAsync();
        Assert.IsFalse(home.Engine.Requests[^1].TryGetProperty("tools", out _));
        StringAssert.EndsWith(home.Engine.LastMessages()[0].Content, "Riassumi in 3 righe.");
    }
}
