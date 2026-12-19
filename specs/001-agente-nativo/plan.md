# Piano: MedAgent nativo

*Funzione 001. 17 dicembre 2026. Dice **come** si realizza [spec.md](spec.md).*

## 1. Controllo della costituzione

| Principio | Come lo rispetta questo piano |
|---|---|
| I. I dati non lasciano il PC | `LoopbackGuard` è l'unico punto da cui nasce un `HttpClient`; nessun pacchetto di telemetria; log con soli eventi (§5) |
| II. Il medico conferma | Ogni strumento non di sola lettura è un `ApprovalRequiredAIFunction`; la regola di approvazione automatica è una sola classe (`PermissionPolicy`) |
| III. Prima Microsoft | §2; una sola deroga (YamlDotNet) |
| IV. Linee guida come regole | §6 |
| V. Prima la specifica | `tasks.md` lega ogni requisito a codice e prove |
| VI. Prompt corto | Quattro strumenti; nessuna chiamata ausiliaria; compattazione senza modello |
| VII. Dire cosa non è provato | §7 |
| VIII. Italiano, per tutti | Risorse `.resw`; §6, righe di accessibilità |

## 2. Stack

| Scopo | Scelta | Perché |
|---|---|---|
| Linguaggio e runtime | C# 14, .NET 10 (LTS, supporto fino a novembre 2028) | Versione con supporto lungo |
| Astrazione del modello | `Microsoft.Extensions.AI` 11.1.0 | `IChatClient` è l'interfaccia che Microsoft indica per i modelli |
| Agente | `Microsoft.Agents.AI` 1.29.0 (Microsoft Agent Framework) | Ciclo, sessioni, approvazione degli strumenti, compattazione |
| Estensioni | `ModelContextProtocol` 2.4.1 | SDK C# ufficiale di MCP, mantenuto con Microsoft |
| Interfaccia | WinUI 3, `Microsoft.WindowsAppSDK` 2.7.2 | L'interfaccia nativa di Windows |
| MVVM | `CommunityToolkit.Mvvm` 8.4.2 | La libreria MVVM che Microsoft indica per WinUI |
| Iniezione, configurazione, log | `Microsoft.Extensions.Hosting` 11.0.1 e famiglia | |
| Sessioni | `Microsoft.Data.Sqlite` 11.0.1 | |
| Cifratura | DPAPI (`System.Security.Cryptography.ProtectedData`) | Chiave legata all'utente di Windows, niente da custodire |
| Riga di comando | `System.CommandLine` 3.0.1 | |
| Prove | MSTest 4.5.3 su Microsoft.Testing.Platform | |
| YAML (**deroga**) | `YamlDotNet` 18.1.1 | Microsoft non ha un lettore YAML; è quello che usano i suoi stessi progetti. Serve solo alle ricette |

Le API dei pacchetti di ottobre-dicembre 2026 sono state lette dagli assembly (research.md §11).
Le strategie di compattazione di Agent Framework sono marcate sperimentali: l'avviso è spento in
un solo file (`ContextCompaction.cs`), con il motivo.

## 3. Architettura

```
  MedAgent.App (WinUI 3, solo Windows)        MedAgent.Cli (console)
  viste XAML, risorse it-IT                   comandi, conferme da tastiera
        │                                            │
        ▼                                            │
  MedAgent.Presentation (.NET)                       │
  ViewModel, nessuna dipendenza da Windows           │
        │                                            │
        └──────────────┬─────────────────────────────┘
                       ▼
  MedAgent.Core (.NET)
  ┌───────────────────────────────────────────────────────────────────────┐
  │ ConversationService      un turno: eventi in uscita, conferme in entrata│
  │   └─ AgentFactory        ChatClientAgent + ToolApprovalAgent            │
  │        ├─ LocalChatClient (IChatClient)  → http://127.0.0.1:porta/v1    │
  │        ├─ strumenti: read_document, list_directory, write_file, shell  │
  │        ├─ estensioni MCP (McpClientTool)                                │
  │        ├─ PermissionPolicy + PermissionStore                            │
  │        └─ ContextCompaction                                             │
  │ SessionStore (SQLite, DPAPI)   RecipeLoader/TemplateRenderer            │
  │ ModelHost (stato, avvio, arresto del motore)   MedAgentOptions          │
  └───────────────────────────────────────────────────────────────────────┘
```

Un solo processo: nessun server interno, nessuna porta aperta dall'agente.

**Un turno.** `ConversationService.SendAsync(testo)` restituisce un flusso di `AgentEvent`:
`TextDelta`, `ReasoningDelta`, `ToolStarted`, `ToolCompleted`, `ApprovalRequested`, `UsageUpdated`,
`Notice`, `TurnCompleted`. Quando l'agente chiede una conferma il flusso finisce con
`ApprovalRequested`; l'interfaccia chiama `ResolveApprovalAsync(id, decisione)` e riceve il flusso
che continua. La richiesta in sospeso fa parte della sessione salvata.

**Testi.** I testi delle viste stanno nelle risorse (`.resw`). Quelli che la libreria passa al
modello o mostra come avvisi stanno in una classe sola, `Diagnostics/Texts.cs`: il prodotto ha una
sola lingua, e sono testi che anche le prove confrontano.

**Catena del client.** `LocalChatClient` → ritenta (prima del primo token) → `FunctionInvokingChatClient`
(aggiunto da `ChatClientAgent`, con il limite di iterazioni e gli strumenti in sequenza) →
`ToolApprovalAgent` con una regola di approvazione automatica: `PermissionPolicy.IsAutoApproved`.

**Permessi.** `ToolRisk` (ReadOnly, Write, Unrestricted) sta in `AdditionalProperties` dello
strumento. Gli strumenti di sola lettura non sono avvolti in `ApprovalRequiredAIFunction` nella
modalità *Chiedi per le modifiche*; gli altri sì, e la regola automatica risponde sì solo per un
*Consenti sempre* salvato. *Mai* è applicato dalla stessa regola rifiutando la chiamata.

## 4. Struttura

```
MedAgent.slnx                     tutti i progetti (Windows)
MedAgent.Portabile.slnf           senza MedAgent.App (Linux, macOS)
Directory.Build.props             regole comuni di compilazione
Directory.Packages.props          versioni dei pacchetti, in un posto solo
global.json  .editorconfig
src/MedAgent.Core/
  Configuration/  Models/  Agents/  Permissions/  Tools/  Context/
  Sessions/  Recipes/  Extensions/  Diagnostics/
src/MedAgent.Presentation/        ViewModels/  Services/
src/MedAgent.Cli/
src/MedAgent.App/                 Views/  Strings/it-IT/  Assets/
tests/MedAgent.Core.Tests/        libreria e riga di comando
tests/MedAgent.Presentation.Tests/
tests/MedAgent.App.TypeCheck/     l'applicazione WinUI controllata senza compilatore XAML
```

## 5. Dati

**Cartella di MedAgent** (`MEDAGENT_HOME`, predefinita `~/medagent`): la stessa del pacchetto di oggi.

| File | Contenuto | Dati del paziente | Come si cancella |
|---|---|---|---|
| `medagent.json` | porta, modello, contesto, comando del motore | no | |
| `impostazioni.json` | modalità, strumenti, estensioni | no | |
| `dati/sessioni.db` | conversazioni (stato dell'agente serializzato, cifrato su Windows) | **sì** | *Cancella* e *Cancella tutto* |
| `dati/permessi.json` | nomi degli strumenti con *sempre* o *mai* | no | *Dimentica* |
| `log/agente-AAAAMMGG.log` | eventi senza contenuto | no | dopo 14 giorni |
| `cache/*.g4kv` | stato del prompt di sistema, scritto dal motore | no (solo istruzioni e strumenti) | *Cancella tutto* |

**Tabella `sessioni`**: `id` (testo, `AAAAMMGG-HHMMSS-xxxx`), `titolo`, `creata`, `aggiornata`,
`cartella`, `token_contesto`, `stato` (blob: JSON della sessione di Agent Framework, protetto).
La trascrizione mostrata si ricava dallo stato: una sola copia dei dati.

## 6. Linee guida Microsoft e dove sono applicate

| Linea guida | Applicazione | Controllo |
|---|---|---|
| [Framework design guidelines](https://learn.microsoft.com/dotnet/standard/design-guidelines/): nomi, `Async`, `CancellationToken` per ultimo, `IDisposable`/`IAsyncDisposable` | Tutto il codice | Analizzatori (`AnalysisLevel=latest-recommended`), avvisi come errori |
| [Convenzioni di C#](https://learn.microsoft.com/dotnet/csharp/fundamentals/coding-style/coding-conventions) | `.editorconfig`, `EnforceCodeStyleInBuild` | Build |
| Tipi di riferimento annullabili | `Nullable=enable` ovunque | Build |
| [Gestione centrale dei pacchetti](https://learn.microsoft.com/nuget/consume-packages/central-package-management) | `Directory.Packages.props` | Build |
| Iniezione delle dipendenze, opzioni con validazione | `AddMedAgentCore`, `MedAgentOptionsValidator` | Prove |
| [Log ad alte prestazioni](https://learn.microsoft.com/dotnet/core/extensions/logger-message-generator) | `[LoggerMessage]` in `Diagnostics/Log.cs` | CA1848 |
| `TimeProvider` al posto dell'orologio di sistema | Sessioni, contesto del turno | Prove con orologio finto |
| `System.Text.Json` con generatore di sorgenti | `CoreJsonContext` | Build |
| [Microsoft.Extensions.AI](https://learn.microsoft.com/dotnet/ai/microsoft-extensions-ai): il provider è un `IChatClient`, gli strumenti sono `AIFunction` | `LocalChatClient`, `Tools/` | Prove |
| [Agent Framework](https://learn.microsoft.com/agent-framework/): approvazione con `ToolApprovalRequestContent` | `ConversationService` | Prove |
| [Linee guida per l'interazione persona-AI](https://learn.microsoft.com/ai/guidelines-human-ai-interaction/) | G1-G2 testo iniziale che dice cosa sa fare e che può sbagliare; G7-G8 *Stop* e *Rifiuta* sempre visibili; G9 *Riprova*; G11 schede degli strumenti e ragionamento; G17 impostazioni dei permessi | Revisione |
| [Fluent Design per Windows](https://learn.microsoft.com/windows/apps/design/): `NavigationView`, Mica, barra del titolo estesa, risorse di tema, scala tipografica, spaziatura a multipli di 4 | `MainWindow.xaml`, stili in `App.xaml` | `MedAgent.App.TypeCheck` fa fallire la build su colori fissi, spaziature fuori griglia, dimensioni di carattere fisse, risorse di tema inesistenti; l'aspetto resta da guardare su Windows |
| [Accessibilità](https://learn.microsoft.com/windows/apps/design/accessibility/accessibility): `AutomationProperties.Name`, ordine di tabulazione, tasti di scelta rapida, nessun colore fisso | Viste | `MedAgent.App.TypeCheck`; Accessibility Insights su Windows (da fare) |
| [MVVM Toolkit](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/), `x:Bind` | `MedAgent.Presentation` | `MedAgent.App.TypeCheck`: ogni percorso `x:Bind` è compilato |
| [Localizzazione](https://learn.microsoft.com/windows/apps/design/globalizing/globalizing-portal): `x:Uid` e `.resw` | `Strings/it-IT/Resources.resw` | `MedAgent.App.TypeCheck`: ogni `x:Uid` ha le sue voci e ogni voce è usata |
| SDL: minimo privilegio, validazione degli ingressi, niente segreti | `LoopbackGuard`, `EnvironmentFilter`, percorsi risolti prima della conferma | Prove |

## 7. Come si prova, e cosa no

| Parte | Come | Dove gira |
|---|---|---|
| `MedAgent.Core` | Prove MSTest; il modello è un server HTTP finto nello stesso processo che parla il formato del motore | Linux (qui), Windows |
| Un turno intero con strumenti e conferme | Prove con il server finto | Linux |
| `MedAgent.Presentation` | Prove dei ViewModel con servizi finti | Linux |
| `MedAgent.Cli` | Avviata davvero contro il server finto | Linux |
| Codice C# di `MedAgent.App` | Compilato contro gli assembly veri di Windows App SDK (`tests/MedAgent.App.TypeCheck`) | Linux |
| Viste XAML | Dalle viste si genera codice C# che nomina ogni elemento, proprietà, evento, percorso `x:Bind` e risorsa `x:Uid`: se un nome non esiste, la compilazione fallisce. Controlla anche che ogni controllo abbia un nome per le tecnologie assistive | Linux |
| `MedAgent.App` compilata dal compilatore XAML e aperta | Nel flusso di lavoro `agente-nativo.yml`: compila, poi apre l'applicazione e controlla che la finestra resti | Windows (`windows-latest`) |
| DPAPI e `cmd /C` | Le stesse prove, che su Windows prendono quei rami | Windows (`windows-latest`) |
| La finestra aperta e usata | `tests/windows/prova-finestra.ps1`, attraverso UI Automation: testi, nomi dei controlli, un messaggio, le quattro pagine | Windows (`windows-latest`) |
| La finestra guardata e usata da una persona; chiusura dell'albero dei processi su Windows | **Non provato** | Windows, da fare |
| Con MedGemma vero | **Non provato** | PC di prova, da fare |

## 8. Rischi

| Rischio | Cosa facciamo |
|---|---|
| Le API sperimentali di compattazione cambiano | Sono dietro `ContextCompaction`; versioni fissate |
| MedGemma chiama male gli strumenti con i nomi nuovi | Nomi usuali (`shell`, `read_document`), descrizioni corte; da misurare sul PC di prova |
| Il progetto WinUI non compila al primo tentativo su Windows | Il codice dietro le viste è minimo; la logica è nei ViewModel provati |
| Python resta necessario per leggere i documenti | Vedi spec.md §7.1 |
