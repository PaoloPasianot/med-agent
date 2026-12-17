# L'agente nativo: MedAgent senza goose

*17 dicembre 2026. Stato: scritto e provato in automatico su Linux e su Windows. Aperta una prima
volta su un PC Windows vero: la finestra si apre e MedGemma risponde. **Restano da provare con il
modello la lettura di un documento, le conferme e i tempi.** Le funzioni chieste dopo quella prova
sono nella [funzione 002](../specs/002-funzioni-della-finestra/spec.md): fatte le basi della chat,
il controllo del modello e le estensioni; da fare skill, editor delle ricette, schede e scrittura guidata. Il pacchetto in `pacchetto/` usa ancora goose.*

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

## Provarlo su un PC Windows

Non serve installare niente né compilare: il flusso di lavoro su GitHub produce a ogni modifica una
cartella con l'applicazione dentro, la stessa che la prova della finestra ha appena aperto e usato.

1. Su GitHub, nella scheda *Actions* del repository, apri l'ultima esecuzione riuscita di
   *Agente nativo* (serve aver fatto l'accesso a GitHub).
2. In fondo alla pagina, sotto *Artifacts*, scarica **MedAgent-windows-x64** (uno zip).
   Lì accanto c'è anche *finestra*, con le immagini della finestra prese durante la prova.
3. Estrai lo zip in una cartella, per esempio `C:\MedAgent-prova`.
4. Doppio clic su `MedAgent.exe`. Il programma non è firmato: se Windows mostra "PC protetto da
   Windows", scegli *Ulteriori informazioni* e poi *Esegui comunque*.

Che cosa aspettarsi:

- L'applicazione legge la cartella del pacchetto, `%USERPROFILE%\medagent`: se MedAgent è già
  installato sa dov'è il modello e come avviarlo.
- A modello spento compare la barra *Il modello è spento*. Con il pacchetto installato la barra ha
  il pulsante *Avvia*; in alternativa `medagent avvia` dal terminale, e la barra sparisce da sé
  in pochi secondi.
- Nella cartella del pacchetto scrive `dati\sessioni.db`, `dati\permessi.json`,
  `impostazioni.json` e `log\agente-*.log`. Non tocca goose né il resto.
- Per toglierla basta cancellare la cartella estratta.

È una compilazione di prova (non ottimizzata, non firmata, solo x64), e **con MedGemma vero non è
mai stata provata**: è proprio la prova che manca.

Chi ha l'SDK di .NET 10 può anche compilarla da sé, vedi sotto.

## Pilotare il desktop

L'agente può vedere le finestre aperte e usarle: fare clic, scrivere in una casella, premere tasti.
È dentro MedAgent e usa l'accessibilità di Windows, cioè gli stessi nomi e controlli che legge un
lettore di schermo: **non c'è niente da installare**. È acceso per impostazione predefinita; si
spegne in *Impostazioni*, *Controllo del desktop*.

Come si usa: si chiede in chat, per esempio "apri la finestra di Millewin e dimmi che cosa vedi" o
"scrivi Rossi nella casella Cognome". L'agente procede a passi:

1. guarda quali finestre sono aperte e i controlli di quella che serve (non chiede conferma);
2. per ogni azione compare la richiesta, che dice in parole che cosa verrà fatto, per esempio
   *Clic su Pulsante "Salva", nella finestra "Millewin"*; parte solo dopo *Consenti*;
3. dopo ogni azione guarda di nuovo la finestra.

Da sapere:

- **Un'azione non si può autorizzare una volta per tutte**: ogni clic è una decisione.
- **È lento.** Il modello locale ragiona prima di ogni azione: `docs/flusso-medico.md` §3 stima
  uno o due minuti per passo. Va bene per provare e per compiti corti; per ricopiare venti esami
  in Millewin la strada resta la scheda con la scrittura guidata.
- **Vede quello che il programma espone all'accessibilità.** Se un programma non dà un nome ai
  suoi controlli, l'agente vede poco: è quello che misura la sonda di `pacchetto/windows`.
- **Non può usare un programma avviato come amministratore**: Windows scarta mouse e tasti
  simulati verso chi ha più privilegi. L'agente in quel caso lo dice.
- Il contenuto di una casella di password non viene mai letto.

Come è stato provato: su Windows, nel flusso di lavoro, gli strumenti dell'agente vedono una
finestra di prova, scrivono in una casella, premono un pulsante, cambiano una spunta, fanno un clic
vero del mouse e premono tasti. **Non è stato provato con MedGemma che decide i passi, né su
Millewin.** Resta possibile aggiungere Windows-MCP a mano come estensione, ma non serve più.

## L'aspetto: il design system di Microsoft

L'applicazione usa **Fluent 2**, il design system di Windows 11 e delle applicazioni Microsoft 365
di oggi (Word, Excel, Outlook), attraverso WinUI 3: non ridisegna niente.

| Che cosa | Come è fatto | Chi lo controlla |
|---|---|---|
| Controlli | Solo quelli di WinUI: `NavigationView`, `TitleBar`, `InfoBar`, `ListView`, `Expander`, `ProgressBar`, `ToggleSwitch`, `ContentDialog`. Nessun controllo disegnato da noi | Su Windows, 30 elementi su 30 della finestra risultano di WinUI |
| Colori | Nessun colore scritto nel codice: solo pennelli del tema, quindi tema chiaro, scuro e contrasto elevato seguono Windows, e il colore d'accento è quello scelto dall'utente | La build fallisce su un colore fisso |
| Caratteri | Segoe UI Variable con gli stili della scala tipografica (titolo, sottotitolo, corpo, didascalia); Cascadia Mono per comandi e risultati | La build fallisce su una dimensione fissa |
| Spaziature e angoli | Multipli di 4; angoli dal tema (4 e 8) | La build fallisce su un valore fuori griglia |
| Risorse di tema | 15 chiavi, tutte presenti in Windows App SDK | La build cerca ogni chiave nelle risorse di WinUI |
| Materiali, icone | Sfondo Mica; icone Segoe Fluent | |
| Lingua | Italiano anche su un Windows in un'altra lingua, compresi i testi che scrive WinUI | Su Windows: *Impostazioni*, *Chiudi menu di navigazione* |
| Tastiera | Invio manda, Maiusc+Invio va a capo, Ctrl+N nuova chat, Esc ferma; con Alt compaiono le lettere di scelta, come in Office | Da provare a mano |

**Rispetto a Word ed Excel.** Stessi controlli, colori, caratteri e icone. La differenza è la
disposizione: Word ed Excel hanno la barra multifunzione, MedAgent ha la navigazione a sinistra
come Outlook nuovo, Teams, le Impostazioni di Windows e Copilot. È una scelta: WinUI 3 non ha
una barra multifunzione, e Microsoft la indica per i programmi con molti comandi; qui i comandi
sono una manciata. Da Office vengono invece la barra dei messaggi sotto il titolo (*Il modello è
spento* con *Avvia*, come *Visualizzazione protetta* con *Abilita modifica*), le lettere di scelta
con Alt, le descrizioni dei pulsanti con la scorciatoia, le impostazioni in fondo al menu.

**Che cosa non è verificato:** come appare. Nessuna persona ha ancora guardato la finestra. Il
flusso di lavoro salva un'immagine della finestra a ogni passo della prova: si scaricano dalla
pagina dell'esecuzione su GitHub, alla voce *finestra*.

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
| Applicazione WinUI: viste XAML | Oltre 700 controlli generati dalle viste e verificati dal compilatore C#: ogni elemento, proprietà, evento, percorso `x:Bind`, `x:Uid` con la sua risorsa, nome per le tecnologie assistive, regole di Fluent Design | tutti riusciti; nove errori messi apposta sono stati trovati |
| Su Windows (`windows-latest`, nel flusso di lavoro) | L'applicazione compilata dal compilatore XAML; le 102 prove, che lì usano `cmd /C` e la cifratura DPAPI | compila; prove riuscite |
| La finestra, su Windows | `tests/windows/prova-finestra.ps1` la apre e la usa attraverso l'accessibilità di Windows, come un lettore di schermo: controlli e testi all'avvio, un messaggio a modello spento, le quattro pagine | tutto trovato; ogni controllo ha un nome; a modello spento compare l'avviso e l'applicazione resta aperta |
| **La finestra guardata e usata da una persona** | **Non fatto**: aspetto, tastiera, lettore di schermo vero, trascinamento, una conversazione con il modello | da fare (T21) |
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
