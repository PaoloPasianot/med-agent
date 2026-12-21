namespace MedAgent.Core.Configuration;

/// <summary>I percorsi della cartella di MedAgent (plan.md §5).</summary>
public sealed class AppPaths
{
    public const string HomeVariable = "MEDAGENT_HOME";

    public AppPaths(string home)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(home);
        Home = Path.GetFullPath(home);
    }

    public string Home { get; }

    public string EngineConfigJson => Path.Combine(Home, "medagent.json");

    public string EngineConfigShell => Path.Combine(Home, "medagent.conf");

    public string SettingsFile => Path.Combine(Home, "impostazioni.json");

    public string DataDirectory => Path.Combine(Home, "dati");

    public string SessionsDatabase => Path.Combine(DataDirectory, "sessioni.db");

    public string PermissionsFile => Path.Combine(DataDirectory, "permessi.json");

    public string LogDirectory => Path.Combine(Home, "log");

    public string RecipesDirectory => Path.Combine(Home, "ricette");

    public string EngineCacheDirectory => Path.Combine(Home, "cache");

    public string ToolsDirectory => Path.Combine(Home, "strumenti");

    /// <summary>Le skill: una cartella con un <c>SKILL.md</c> per ciascuna (FR-222).</summary>
    public string SkillsDirectory => Path.Combine(Home, "skills");

    /// <summary>
    /// Il router dei modelli del pacchetto: un indirizzo solo per il modello veloce e per quello
    /// clinico. Se c'è, i modelli si accendono e si spengono attraverso di lui.
    /// </summary>
    public string RouterScript => Path.Combine(ToolsDirectory, "router.py");

    /// <summary>I modelli installati, una cartella per ciascuno (FR-212).</summary>
    public string ModelsDirectory => Path.Combine(Home, "modelli");

    /// <summary>I testi dei compiti per il modello (la trascrizione di un documento).</summary>
    public string TasksDirectory => Path.Combine(Home, "compiti");

    /// <summary>La cartella sorvegliata: i documenti salvati qui entrano in coda da soli (FR-241).</summary>
    public string InboxDirectory => Path.Combine(Home, "arrivo");

    /// <summary>L'elenco dei documenti in coda e le loro schede. Dati dei pazienti.</summary>
    public string RecordsDirectory => Path.Combine(DataDirectory, "schede");

    /// <summary>I lavori e le loro esecuzioni (FR-308). Possono contenere dati dei pazienti.</summary>
    public string WorksDirectory => Path.Combine(DataDirectory, "lavori");

    public string WorksFile => Path.Combine(WorksDirectory, "lavori.dat");

    /// <summary>Il profilo del browser di MedAgent: cookie e accessi ai siti (FR-322).</summary>
    public string BrowserDirectory => Path.Combine(DataDirectory, "browser");

    /// <summary>Il registro dei valori battuti in un altro programma (FR-243).</summary>
    public string WriteLogDirectory => Path.Combine(DataDirectory, "registro");

    public string DefaultSystemPromptFile => Path.Combine(Home, "agente", "sistema.md");

    public string DefaultPersonalInstructionsFile => Path.Combine(Home, "agente", "istruzioni.md");

    /// <summary>La cartella indicata da MEDAGENT_HOME, altrimenti <c>~/medagent</c>.</summary>
    public static AppPaths FromEnvironment()
    {
        var home = Environment.GetEnvironmentVariable(HomeVariable);
        if (string.IsNullOrWhiteSpace(home))
        {
            home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "medagent");
        }

        return new AppPaths(home);
    }

    /// <summary>
    /// La cartella Documenti dell'utente, dove lavorano la chat e i lavori. Su Linux può mancare, e .NET
    /// allora dà un percorso vuoto: si usa la cartella dell'utente.
    /// </summary>
    public static string DocumentsFolder()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        return string.IsNullOrEmpty(documents) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : documents;
    }

    /// <summary>Crea la cartella dei dati, leggibile solo dall'utente dove il sistema lo permette (FR-050).</summary>
    public void EnsureDataDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            // Su Windows la cartella del profilo è già riservata all'utente.
            Directory.CreateDirectory(DataDirectory);
        }
        else
        {
            Directory.CreateDirectory(DataDirectory, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }
}
