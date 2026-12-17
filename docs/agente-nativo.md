# L'agente nativo: MedAgent senza goose

*17 dicembre 2026. Stato: scritto e provato in automatico su Linux e su Windows; **nessuno ha ancora
visto né usato la finestra, e niente è stato provato con MedGemma**. Il pacchetto in `pacchetto/`
usa ancora goose.*

L'agente che parla con il modello locale è stato riscritto con lo stack Microsoft: C# e .NET 10,
Microsoft Agent Framework, WinUI 3. Fa quello che il pacchetto chiedeva a goose (chat, una domanda,
ricette) e per costruzione non può mandare dati fuori dal PC.

Come ci si è arrivati, nell'ordine dello sviluppo guidato dalle specifiche:

| Documento | Che cosa dice |
|---|---|
| [costituzione](../.specify/memory/constitution.md) | I principi che non si negoziano |
| [research.md](../specs/001-agente-nativo/research.md) | Le funzioni di goose, una per una: adottata, adattata, rimandata o scartata, e perché |
| [spec.md](../specs/001-agente-nativo/spec.md) | Che cosa deve fare: storie e requisiti `FR-nnn` |
| [plan.md](../specs/001-agente-nativo/plan.md) | Come: stack, architettura, linee guida Microsoft e dove sono applicate |
| [tasks.md](../specs/001-agente-nativo/tasks.md) | Che cosa è fatto, dov'è il codice, quale prova lo esercita, che cosa manca |

## Che cosa c'è

| Progetto | Che cos'è | Dove gira |
|---|---|---|
| `src/MedAgent.Core` | L'agente: client del modello, strumenti, permessi, conversazioni, sessioni, ricette, estensioni MCP | Windows, Linux, macOS |
| `src/MedAgent.Cli` | La riga di comando `medagent-agente` | Windows, Linux, macOS |
| `src/MedAgent.Presentation` | I ViewModel dell'applicazione | Windows, Linux, macOS |
| `src/MedAgent.App` | L'applicazione WinUI 3 | Windows 10 (19041) e successivi |
| `tests/MedAgent.Core.Tests`, `tests/MedAgent.Presentation.Tests` | 102 prove, con un motore finto che parla come quello vero | ovunque |
| `tests/MedAgent.App.TypeCheck` | Il controllo dell'applicazione WinUI dove il compilatore XAML non c'è | Linux, macOS |

## Compilare e provare

Serve l'SDK di .NET 10. Su Ubuntu 24.04: `sudo apt-get install dotnet-sdk-10.0`.

```bash
export DOTNET_CLI_TELEMETRY_OPTOUT=1
```

```bash
dotnet build MedAgent.Portabile.slnf
```

```bash
dotnet test --solution MedAgent.Portabile.slnf
```

Su Linux e macOS, il controllo dell'applicazione WinUI (vedi sotto):

```bash
dotnet build tests/MedAgent.App.TypeCheck
```

Su Windows, l'applicazione:

```bash
dotnet build src/MedAgent.App/MedAgent.App.csproj -p:Platform=x64
```

## Usare la riga di comando

`medagent-agente` legge la stessa cartella del pacchetto (`MEDAGENT_HOME`, altrimenti `~/medagent`):
il motore da `medagent.json` o `medagent.conf`, le scelte del medico da `impostazioni.json`.

```bash
dotnet run --project src/MedAgent.Cli -- stato
```

```bash
dotnet run --project src/MedAgent.Cli -- chiedi "Riassumi ~/referti/lettera.pdf"
```

| Comando | Che cosa fa |
|---|---|
| `chat [--riprendi ID]` | Una conversazione; `/esci`, `/nuova`, `/riassumi`, `/modo` |
| `chiedi "DOMANDA" [--non-salvare]` | Una domanda sola |
| `ricetta NOME [chiave=valore…]` | Una ricetta della cartella `ricette` |
| `sessioni elenca`, `cancella ID`, `pulisci` | Le conversazioni salvate |
| `stato` | Se il modello è acceso |

Leggere un documento non chiede conferma. Scrivere un file e lanciare un comando sì: il comando
compare per intero, con un avviso se cancella, usa la rete o modifica il sistema, e parte solo dopo
un sì scritto. Un comando non si può autorizzare una volta per tutte.

## Che cosa è stato provato, e che cosa no

| Parte | Come è stata provata | Esito |
|---|---|---|
| Libreria e riga di comando | 94 prove automatiche contro un motore finto, in processo, che parla il formato di `colibri-gemma` | tutte riuscite |
| Le prove stesse | Sei comportamenti di sicurezza rotti apposta, uno alla volta (indirizzo non locale accettato, regola *Mai* ignorata, shell senza conferma, cancellazione senza sovrascrittura, contesto del turno mostrato, ragionamento rimandato al modello) | ogni volta almeno una prova è fallita |
| La riga di comando vera | L'eseguibile avviato contro un motore finto in un altro processo: lettura senza conferma, comando con avviso e rifiuto, sessione salvata | funziona; nei log nessun contenuto |
| ViewModel | 8 prove con i servizi veri | tutte riuscite |
| Applicazione WinUI: codice C# | Compilato su Linux contro gli assembly veri di Windows App SDK 2.7.2, con gli analizzatori | compila |
| Applicazione WinUI: viste XAML | 717 controlli generati dalle viste e verificati dal compilatore C#: ogni elemento, proprietà, evento, percorso `x:Bind`, `x:Uid` con la sua risorsa, nome per le tecnologie assistive | tutti riusciti; quattro errori messi apposta sono stati trovati |
| Su Windows (`windows-latest`, nel flusso di lavoro) | L'applicazione compilata dal compilatore XAML; poi aperta, con il controllo che la finestra resti aperta venti secondi; le 102 prove, che lì usano `cmd /C` e la cifratura DPAPI | compila; la finestra "MedAgent" si apre e resta; prove riuscite |
| **La finestra guardata e usata da una persona** | **Non fatto**: aspetto, tastiera, lettore di schermo, trascinamento, una conversazione vera | da fare (T21) |
| **Su Windows:** chiusura dell'albero dei processi, rifiuto dei comandi su più righe | **Non provato**: le prove sono scritte per bash | da fare (T22) |
| **Con MedGemma vero** | **Non provato.** Non sappiamo come il modello usa gli strumenti con i nomi nuovi né quanto tempo impiega | da fare (T23) |

Il flusso di lavoro `.github/workflows/agente-nativo.yml` rifà tutto questo a ogni modifica, su
Linux e su Windows. Dei suoi risultati qui si è potuto leggere l'esito di ogni lavoro e le
annotazioni, non il registro completo.

## Che cosa manca prima di togliere goose dal pacchetto

1. Aprire l'applicazione su un PC Windows, usarla, e correggere ciò che emerge (T21).
2. Provare su Windows l'interruzione di un comando lungo (T22).
3. Un giro completo con MedGemma 2 sul PC di prova, misurando i tempi contro goose (T23).
4. Solo allora, sostituire goose negli script di installazione (T24).

Limiti noti di questa versione: l'applicazione mostra le risposte come testo semplice, senza
interpretare il Markdown; un'estensione che non parte è scritta nei log ma non segnalata nella
finestra; il lettore dei documenti resta `pacchetto/leggi.py`, quindi sul PC serve ancora Python.
