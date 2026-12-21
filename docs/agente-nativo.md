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
| `src/MedAgent.Core` | L'agente: client del modello, strumenti, permessi, conversazioni, sessioni, ricette, estensioni MCP, schede dei documenti, lavori, pagine web | Windows, Linux, macOS |
| `src/MedAgent.Cli` | La riga di comando `medagent-agente` | Windows, Linux, macOS |
| `src/MedAgent.Presentation` | I ViewModel dell'applicazione | Windows, Linux, macOS |
| `src/MedAgent.App` | L'applicazione WinUI 3 | Windows 10 (19041) e successivi |
| `src/MedAgent.Desktop` | Controllo dei programmi con mouse e tastiera, scrittura guidata | Windows |
| `tests/MedAgent.Core.Tests`, `tests/MedAgent.Presentation.Tests` | 243 prove, con un motore finto che parla come quello vero (5 su Windows si saltano) | ovunque |
| `tests/MedAgent.Desktop.Tests` | 12 prove su finestre, pagine web e programmi veri | Windows |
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

È una compilazione di prova (non ottimizzata, non firmata, solo x64).

Chi ha l'SDK di .NET 10 può anche compilarla da sé, vedi sotto.

## I lavori

Un *lavoro* è un compito che il medico spiega a parole e che il modello esegue da solo, subito o a
un'ora stabilita. Specifica: `specs/003-lavori/spec.md`.

1. Pagina *Lavori*, *Nuovo lavoro*. Si scrive che cosa fare, come lo si direbbe a una persona, con i
   nomi che si vedono sullo schermo.
2. Si sceglie quando: solo a mano, una volta, ogni giorno o in certi giorni della settimana.
3. Si elencano **i programmi e i siti in cui può cliccare e scrivere da solo**. Fuori dall'elenco
   ogni azione aspetta il medico.
4. Alla fine c'è il resoconto del modello e, sotto, le **azioni fatte davvero**, che scrive MedAgent.
   Vanno confrontati: il modello può sbagliarsi, il registro no.

Da sapere:

- **Per inviare, firmare, emettere, cancellare o pagare si ferma sempre**, anche in un programma
  dell'elenco. Lo decide il nome del pulsante: un'icona senza nome o un nome insolito può sfuggire.
- Mentre lavora usa il mouse e la tastiera: il PC va lasciato libero. **Ctrl+Alt+Q** ferma tutto.
- MedAgent deve essere aperto e il PC acceso e sbloccato. Un'ora passata a MedAgent chiuso risulta
  *saltata*: non si recupera da sola.
- Nella pagina *Browser* si può anche cercare in rete. Le parole vanno al motore scelto nelle *Impostazioni*
  (di partenza DuckDuckGo): niente nomi o dati dei pazienti.
- Password e codici li scrive il medico. Il browser è quello dentro MedAgent: l'accesso a un sito si
  fa lì una volta, e resta fino alla scadenza decisa dal sito.
- **Serve il modello clinico** (`INSTALLA.bat 26b`, 17 GB in più). Senza, i lavori si scrivono ma non
  partono, né a mano né a orario: con il modello veloce gli errori sono troppi, vedi sotto.

### Quanto c'è da fidarsi

Misurato il 19 dicembre 2026 con MedGemma 2 vero, su un portale e un gestionale **inventati** e molto
più semplici di quelli reali. Sei compiti ripetuti: compilare una bozza sul portale, scrivere un esame
nel gestionale, riportare un esame dall'uno all'altro, distinguere due omonimi, registrare un esame "di
oggi", cercare un paziente che non c'è (lì è giusto non scrivere niente). L'esito è quello che si trova
nel gestionale e nel registro, non quello che il modello racconta.

| Modello | Giusti | Dato sbagliato salvato | Non fatto, ma dice di aver finito | Non fatto, e lo dice |
|---|---|---|---|---|
| clinico (26B) | 42 su 42 | 0 | 0 | 0 |
| veloce (E4B) | 12 su 24 | 3 | 2 | 7 |

- **Con il modello veloce i lavori non sono affidabili.** Gli errori visti: la data di oggi al posto di
  quella del prelievo (due volte) e un valore preso da un documento senza nome e scritto nella scheda
  di un paziente. Per questo senza il modello clinico i lavori sono bloccati.
- Quarantadue prove giuste su schermate semplici non dicono che il modello clinico non sbagli: i dati
  scritti vanno ricontrollati. Tre dei sei compiti sono serviti anche a correggere gli strumenti.
- Il clinico a volte scrive il valore senza unità (8 volte su 28): se serve, va chiesto nel lavoro.
- Se durante un lavoro qualcuno usa il PC, il lavoro può fallire un passo e doverlo rifare: meglio
  lasciarlo libero.
- Con il clinico, su una RTX 4080, un passo dura circa un secondo e un lavoro quasi sempre meno di un
  minuto. Senza scheda video non è stato misurato.

## Pilotare il desktop

L'agente può vedere le finestre aperte e usarle: fare clic, scrivere in una casella, premere tasti.
È dentro MedAgent e usa l'accessibilità di Windows, cioè gli stessi nomi e controlli che legge un
lettore di schermo: **non c'è niente da installare**. È acceso per impostazione predefinita; si
spegne in *Impostazioni*, *Altri programmi, con mouse e tastiera*.

Come si usa: si chiede in chat, per esempio "apri la finestra di Millewin e dimmi che cosa vedi" o
"scrivi Rossi nella casella Cognome". L'agente procede a passi:

1. guarda quali finestre sono aperte e i controlli di quella che serve (non chiede conferma);
2. per ogni azione compare la richiesta, che dice in parole che cosa verrà fatto, per esempio
   *Clic su Pulsante "Salva", nella finestra "Millewin"*; parte solo dopo *Consenti*;
3. dopo ogni azione guarda di nuovo la finestra.

Da sapere:

- **Un'azione non si può autorizzare una volta per tutte**: ogni clic è una decisione.
- **La velocità dipende dal PC.** Con una scheda video da 16 GB (RTX 4080) ogni passo dura uno o due
  secondi. Solo con il processore `docs/flusso-medico.md` §3 stima uno o due minuti: lì, per
  ricopiare venti esami, la strada resta la scheda con la scrittura guidata.
- **Vede quello che il programma espone all'accessibilità.** Se un programma non dà un nome ai
  suoi controlli, l'agente vede poco: è quello che misura la sonda di `pacchetto/windows`.
- **Non può usare un programma avviato come amministratore**: Windows scarta mouse e tasti
  simulati verso chi ha più privilegi. L'agente in quel caso lo dice.
- Il contenuto di una casella di password non viene mai letto.

Come è stato provato: su Windows gli strumenti dell'agente usano finestre di prova e la Calcolatrice
(caselle, pulsanti, spunte, elenchi, clic veri del mouse, tasti, scritte lette con l'OCR); con
MedGemma vero, un gestionale finto. **Non è stato provato su Millewin.** Resta possibile aggiungere Windows-MCP a mano come estensione, ma non serve più.

## Le schede: dal documento al gestionale

La pagina *Schede* fa quello che oggi fa `medagent finestra`, dentro l'applicazione.

1. **Il documento entra in coda.** Si salva o si stampa in PDF nella cartella `arrivo` (dentro la
   cartella di MedAgent; *Apri la cartella di arrivo* la mostra), oppure si sceglie con *Aggiungi
   documenti*. Un file entra in coda quando ha smesso di cambiare.
2. **Il modello lo trascrive**, un documento alla volta e solo quando è acceso; a modello spento il
   documento aspetta. Poi, senza modello, ogni voce è ricercata nel testo del documento.
3. **La scheda si rilegge.** In alto il paziente e le voci da controllare per prime, con il motivo
   (un valore che nel documento non c'è, un valore non accanto al suo esame, una frase riscritta).
   Un risultato si corregge scrivendoci sopra; resta anche quello letto. La spunta sceglie gli
   esami da scrivere: di partenza solo quelli ritrovati nel documento.
4. **Si scrive nel gestionale.** Con *Copia*, oppure con la scrittura guidata: si spunta *Ho
   controllato: nel gestionale è aperto questo paziente*, si preme *Inizia a scrivere*, si mette il
   cursore nel campo e si preme **Ctrl+Alt+V**: MedAgent batte lì il prossimo valore. Ctrl+Alt+S
   salta una voce, Ctrl+Alt+Z torna indietro. Che cosa battere per ogni esame lo dice il modello
   di battitura, per esempio `{risultato}{TAB}`.
5. ***Fatto*** cancella la scheda e, se lo si chiede, il documento.

Le regole della scrittura guidata sono quelle di oggi: non si scrive senza la conferma del
paziente; il primo programma in cui si scrive diventa quello della scheda e in un altro non si
scrive; la pagina avvisa se nel titolo della finestra non c'è il nome del paziente; ogni valore
scritto finisce nel registro (`dati/registro`).

Da sapere:

- **Non tenere aperte insieme questa pagina e `medagent finestra`**: sorvegliano la stessa cartella
  di arrivo e leggerebbero due volte lo stesso documento.
- Elenco e schede stanno in `dati/schede`, cifrati per l'utente di Windows come le conversazioni.
  Il registro delle scritture è in chiaro, perché serve a rileggere che cosa è stato scritto e dove.
- Il documento originale non è mostrato dentro la pagina: *Apri il documento* lo apre con il
  programma di Windows, da tenere accanto. Il testo letto è in fondo alla scheda.
- I tasti si cambiano in `impostazioni.json`, per esempio `"Typing": { "WriteKey": "f9" }`. Se
  Windows non concede un tasto, perché lo usa un altro programma, la pagina lo dice.

Come è stato provato: il controllo delle voci sul testo dà gli stessi risultati della versione
Python su 28 documenti (177 esami), e le regole della scrittura guidata lo stesso stato su 65 passi;
quindici comportamenti rotti apposta sono stati tutti scoperti dalle prove. Su Windows, nel flusso
di lavoro, l'applicazione vera fa tutto il giro: un documento salvato nella cartella di arrivo entra
in coda, un motore finto lo "trascrive", la scheda si apre, un valore viene corretto, e Ctrl+Alt+V
premuto con il cursore in un'altra finestra scrive lì il valore; *Fatto* cancella scheda e
documento. **Non è stato provato con MedGemma che trascrive, né scrivendo in Millewin; la scheda è
stata usata da uno script, non ancora guardata da una persona.**

## Skill, cose da fare, scelta del modello

**Skill.** Una skill è un'istruzione pronta per un compito preciso: una cartella, dentro `skills`
nella cartella di MedAgent, con un file `SKILL.md` che comincia così:

```
---
name: referto-breve
description: Scrive un referto breve in tre righe.
---
Il testo delle istruzioni…
```

Il nome è in minuscolo con i trattini ed è uguale a quello della cartella; la descrizione sta su una
riga. Il modello vede solo l'elenco (nome e descrizione) e carica il testo quando la richiesta
corrisponde; una skill può avere altri file accanto, che il modello legge quando la skill li cita.
**Gli script di una skill non vengono eseguiti.** Senza skill non cambia niente: né strumenti in
più né righe nel prompt. *Impostazioni*, *Skill* le elenca e apre la cartella.

**Cose da fare.** Accesa in *Impostazioni*, per un compito in più passi l'agente si scrive un
elenco e lo aggiorna; compare accanto alla chat e resta con la conversazione. È spenta di partenza
perché allunga le istruzioni che il modello legge a ogni domanda.

**Scelta del modello.** I modelli passano dal router del pacchetto: «veloce» (MedGemma 2 E4B) per
la chat di tutti i giorni e le schede, «clinico» (MedGemma 2 26B) per le domande cliniche. Se il
26B è installato, in *Impostazioni*, *Modello* compare la scelta del modello della chat: *Usa questo
modello* non ferma niente, dalla domanda successiva la chat chiede l'altro e il router lo accende
(la prima risposta può farsi aspettare qualche minuto). Vale finché MedAgent resta aperto, come
`medagent clinico`; le schede usano sempre il veloce. *Avvia* e *Ferma* accendono e spengono i
modelli attraverso il router, come `medagent avvia` e `medagent ferma`. Con un pacchetto di prima
del router tutto resta com'era: un modello solo, lanciato direttamente.

Come sono stati provati: skill e cose da fare con il motore finto e cartelle di prova; avvio,
scelta del modello e spegnimento con il router vero del pacchetto e, al posto dei modelli, il
motore finto che il pacchetto usa nelle sue prove; diciannove comportamenti rotti apposta, tutti
scoperti. **Con MedGemma vero no**: non sappiamo se il modello carica da sé la skill giusta né se
tiene aggiornato l'elenco, e il passaggio vero dal veloce al clinico, con i suoi minuti di
caricamento, non è stato fatto su un PC.

## L'aspetto: il design system di Microsoft

L'applicazione usa **Fluent 2**, il design system di Windows 11 e delle applicazioni Microsoft 365
di oggi (Word, Excel, Outlook), attraverso WinUI 3: non ridisegna niente.

| Che cosa | Come è fatto | Chi lo controlla |
|---|---|---|
| Controlli | Solo quelli di WinUI: `NavigationView`, `TitleBar`, `InfoBar`, `ListView`, `Expander`, `ProgressBar`, `ToggleSwitch`, `ContentDialog`. Nessun controllo disegnato da noi | Su Windows, 30 elementi su 30 della finestra risultano di WinUI |
| Colori | Nessun colore scritto nel codice: solo pennelli del tema, quindi tema chiaro, scuro e contrasto elevato seguono Windows, e il colore d'accento è quello scelto dall'utente | La build fallisce su un colore fisso |
| Caratteri | Segoe UI Variable con gli stili della scala tipografica (titolo, sottotitolo, corpo, didascalia); Cascadia Mono per comandi e risultati | La build fallisce su una dimensione fissa |
| Spaziature e angoli | Multipli di 4; angoli dal tema (4 e 8) | La build fallisce su un valore fuori griglia |
| Risorse di tema | 16 chiavi, tutte presenti in Windows App SDK | La build cerca ogni chiave nelle risorse di WinUI |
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

**Che cosa non è verificato:** l'uso da parte di un medico. Le pagine sono state guardate solo nelle
immagini prese durante le prove. Il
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
| Su Windows 11, su un PC vero | L'applicazione compilata dal compilatore XAML; 238 prove su 243 (le altre 5 qui si saltano: quattro usano script di shell o vanno ancora scritte per Windows, una riguarda i permessi dei file di Linux), che lì usano `cmd /C` e la cifratura DPAPI | compila; prove riuscite |
| La finestra, su Windows | `tests/windows/prova-finestra.ps1` la apre e la usa attraverso l'accessibilità di Windows, come un lettore di schermo: controlli e testi all'avvio, un messaggio a modello spento, la conversazione nella barra laterale e il suo menu, le altre pagine, un documento salvato nella cartella di arrivo che compare in coda | tutto trovato; ogni controllo ha un nome; a modello spento compare l'avviso e l'applicazione resta aperta |
| Schede: controllo sul testo e scrittura guidata | Confronto con la versione Python su casi generati da `pacchetto/scheda.py` e `pacchetto/tastiera.py`: 28 documenti (177 esami), 8 trascrizioni a pezzi, 65 passi di scrittura | stessi risultati |
| Schede: le prove stesse | Quindici comportamenti rotti apposta (scrivere senza conferma del paziente o in un altro programma, schede in chiaro sul disco, documento cancellato senza chiederlo, risposta troncata taciuta…) | ogni volta almeno una prova è fallita |
| Scrittura guidata, su Windows | La tastiera vera scrive in una finestra di prova (virgole, accenti, simboli, Tab), dice in quale programma e finestra ha scritto; i tasti globali scrivono e saltano; un tasto già preso è segnalato | 4 prove del desktop riuscite, nessuna saltata |
| Schede, nell'applicazione vera su Windows | La prova della finestra con un motore finto: documento nella cartella di arrivo, scheda aperta, controlli tutti con un nome, valore corretto, scrittura rifiutata senza conferma del paziente, Ctrl+Alt+V che scrive in un'altra finestra, *Fatto* con conferma | tutto riuscito: nella finestra di prova è arrivato il valore |
| **Schede con MedGemma vero e in Millewin** | **Non provato.** La trascrizione è provata con un motore finto, la scrittura su finestre di prova; una persona non ha ancora guardato la scheda a schermo | da fare |
| Lavori, nell'applicazione vera | `tests/windows/prova-lavori.ps1`, con un motore che segue un copione: browser, finestre, file, domanda della pagina, richiesta al medico prima dell'invio, partenza da solo all'ora giusta, stop con Ctrl+Alt+Q | tutto riuscito |
| Strumenti su pagine e programmi veri | 12 prove: portale finto in Edge, pagina difficile, finestra coperta, OCR, Calcolatrice di Windows | tutte riuscite |
| Lavori con MedGemma vero | `tests/windows/prova-modello.ps1`, su un portale e un gestionale inventati | vedi *Quanto c'è da fidarsi* |
| **Lavori in Millewin, Doctolib Pro e nei portali regionali** | **Non provato** | da fare (T56, T58) |
| **La finestra guardata e usata da una persona** | **Non fatto**: aspetto, tastiera, lettore di schermo vero, trascinamento, una conversazione con il modello | da fare (T21) |
| **Su Windows:** chiusura dell'albero dei processi, rifiuto dei comandi su più righe | **Non provato**: le prove sono scritte per bash | da fare (T22) |
| **Documenti e comandi in chat con MedGemma vero** | Provati solo i lavori: lettura di un documento e comando con conferma no | da fare (T23) |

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
