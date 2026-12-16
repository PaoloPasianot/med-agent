# Provare MedAgent sul proprio PC

Questa è una versione di prova: serve a vedere come gira MedGemma 2 dentro goose
su un PC normale, senza scheda grafica. Non è ancora un prodotto per i medici.

## Cosa si installa

Tutto finisce in una cartella, `~/medagent`:

| Pezzo | Cosa fa |
|---|---|
| `colibri/` | il motore che fa girare il modello sulla CPU (il nostro fork di Colibri con Gemma 4) |
| `modelli/` | MedGemma 2 E4B (5,1 GB), scaricato da Hugging Face e verificato con l'impronta SHA-256 |
| `bin/goose` | l'agente (goose 1.63.0), con un profilo suo: non tocca un goose già installato |
| `compiti/`, `ricette/` | i compiti pronti: per ora l'analisi di un referto |
| `strumenti/` | `leggi` (il testo di un .txt, .pdf, .docx, .odt) e `chiedi` (un compito al modello senza agente) |
| `bin/medagent` | il comando che avvia tutto |

Per disinstallare basta cancellare `~/medagent`.

## Requisiti

- **RAM:** almeno 8 GB (il modello ne usa circa 4).
- **Disco:** circa 7 GB liberi.
- **Internet:** solo per l'installazione. Dopo, MedAgent lavora senza rete.
- **Sistema:** Linux, macOS (Apple Silicon o Intel), Windows 10 o 11 a 64 bit.

## Installazione

### Linux (Ubuntu, Debian)

```bash
sudo apt install git make gcc python3 curl bzip2 poppler-utils
```

```bash
git clone -b claude/determined-ride-jnfe39 https://github.com/PaoloPasianot/med-agent
```

```bash
./med-agent/pacchetto/installa.sh
```

### macOS (con [Homebrew](https://brew.sh))

```bash
xcode-select --install
```

```bash
brew install libomp git python poppler
```

Poi gli stessi `git clone` e `installa.sh` di Linux. Serve Python 3.10 o più recente: il
`python3` di Apple è il 3.9, ma l'installatore trova da solo quello di Homebrew. Senza
`libomp` il motore userebbe un solo core, quindi l'installatore si ferma e chiede di
installarlo.

### Windows 10 e 11

Non servono programmi da installare prima: il motore arriva già compilato.

1. Scarica il pacchetto:
   [med-agent.zip](https://github.com/PaoloPasianot/med-agent/archive/refs/heads/claude/determined-ride-jnfe39.zip).
   Poi tasto destro sul file, **Estrai tutto**.
2. Nella cartella estratta apri `pacchetto\windows` e fai doppio clic su **`INSTALLA.bat`**.
   Se Windows mostra un avviso di sicurezza ("Windows ha protetto il PC" oppure "Apri file"),
   conferma di volerlo eseguire ("Ulteriori informazioni" e poi "Esegui comunque", oppure
   "Esegui"): lo script non è firmato.
3. L'installatore:
   - cerca Python 3.10 o più recente e, se manca, propone di installarlo con winget, solo per il tuo utente;
   - scarica Colibri, MedGemma 2 E4B (verificato con l'impronta SHA-256) e goose;
   - sceglie il motore adatto al processore: con AVX2 è più veloce, senza va comunque;
   - installa le librerie Visual C++ se mancano, chiedendo il permesso di amministratore;
   - aggiunge `medagent` al PATH del tuo utente.
4. Apri un **nuovo** terminale (PowerShell o Prompt dei comandi) e usa `medagent`, come
   sotto. Un referto sul desktop è, per esempio,
   `medagent referto "%USERPROFILE%\Desktop\referto.pdf"` (funziona in entrambi).

Per il modello più grande: `INSTALLA.bat 26b` dal Prompt dei comandi, nella stessa cartella.

Cosa cambia rispetto a Linux e macOS:
- **PDF:** si leggono con pypdf, installato nel Python di MedAgent, invece che con `pdftotext`.
- **Comandi di goose:** passano da `cmd.exe`.
- **Home separata di goose:** su Windows non si può dare a goose una home sua, quindi se sul PC
  ci sono skill di altri agenti (`%USERPROFILE%\.claude\skills`, `%USERPROFILE%\.agents\skills`)
  goose le legge e il prompt si allunga. Sul PC di un medico di solito non ci sono.

I motori Windows in `pacchetto\windows\motore` si rigenerano da Linux con
`pacchetto/windows/compila-motore.sh COMMIT`; le impronte sono in `SHA256SUMS`.

In alternativa si può usare WSL2, il Linux integrato in Windows, con i passi per Linux:
installa nella home di Linux, non in `/mnt/c`.

### Il modello più grande (facoltativo)

```bash
./med-agent/pacchetto/installa.sh 26b
```

Installa MedGemma 2 26B-A4B: 17 GB su disco. In RAM tiene solo una parte degli
"esperti" del modello (32 per strato su 128, circa 6 GB in tutto) e legge gli altri
dal disco quando servono. Serve un SSD: da un disco meccanico è inutilizzabile. Con
più RAM libera va più veloce: `MEDAGENT_CAP=64 ./med-agent/pacchetto/installa.sh 26b`
ne tiene 64 (circa 9 GB). Nelle prove ha risposto meglio dell'E4B a una domanda sui
farmaci da rivedere con un eGFR di 35, ma è più lento. Diventa il modello attivo;
rilanciando `installa.sh` senza argomenti si torna all'E4B (non viene riscaricato).

## Uso

Per comodità aggiungi `~/medagent/bin` al PATH:

```bash
echo 'export PATH="$HOME/medagent/bin:$PATH"' >> ~/.bashrc
```

Poi apri un nuovo terminale.

| Comando | Cosa fa |
|---|---|
| `medagent referto FILE` | analizza un referto (`.txt`, `.pdf`, `.docx`, `.odt`): valori fuori norma, criticità, cosa approfondire |
| `medagent` | chat con l'agente goose: puoi chiedergli di leggere file e di lanciare comandi; prima di ogni comando chiede conferma; `/exit` per uscire |
| `medagent chiedi "DOMANDA"` | apre la chat con questa domanda (per esempio `medagent chiedi "riassumi lettera.docx"`); `/exit` per uscire |
| `medagent pulisci` | cancella lo storico delle chat di goose e il prompt di sistema salvato |
| `medagent stato` | dice se il modello è acceso |
| `medagent ferma` | spegne il modello e libera la RAM |

Il primo comando accende il modello, che poi resta acceso finché non lo spegni.
La prima volta dopo l'accensione del PC il caricamento può richiedere un paio di
minuti; le volte dopo, pochi secondi.

`medagent referto` non passa da goose: è un compito fisso, quindi basta una chiamata
diretta al modello. È circa due volte più rapido, perché goose offre sempre al modello
degli strumenti, e quando ci sono strumenti MedGemma ragiona a lungo prima di
rispondere. Si può fare anche con goose, con la ricetta inclusa:

```bash
medagent ricetta analizza-referto "testo=$(~/medagent/strumenti/leggi referto.pdf)"
```

Mentre goose aspetta il modello mostra un'animazione. Per vedere anche il
ragionamento del modello (in inglese), lancialo con `GOOSE_CLI_SHOW_THINKING=1 medagent`.

## Quanto è lento

Misurato su un server cloud a 4 core senza GPU, con l'E4B (16 dicembre, dopo la prima
ottimizzazione del motore):

| | Tempo |
|---|---|
| lettura del prompt | 55-58 token/s (come llama.cpp) |
| scrittura | 7-8 token/s (llama.cpp: 4,7) |
| `medagent referto`, referto di una pagina | **1 minuto e 48 secondi** (prima 3 minuti) |
| chat: primo testo a schermo | **21 secondi** (prima circa 3 minuti e mezzo senza niente a schermo) |
| chat: richiesta di conferma per leggere il file | 75 secondi |
| chat: risposta completa | 2 minuti e 36 secondi |
| 26B, `medagent referto` (misura del 15 dicembre) | 4 minuti |

In chat, prima di rispondere o di usare uno strumento il modello ragiona per qualche
centinaio di token: `medagent` mostra questo ragionamento (in inglese, in grigio sotto
"Thinking:") mentre si forma. Per nasconderlo: `MEDAGENT_PENSIERO=no medagent`. Dalla
seconda domanda in poi il modello riusa il prompt già letto.

Le istruzioni e gli strumenti che goose manda all'inizio di ogni chat (circa 1.250
token) il modello li legge una volta sola: lo stato che ne risulta viene salvato in
`~/medagent/cache` e riletto alle sessioni successive, anche dopo `medagent ferma` o il
riavvio del PC. Sul server di prova la prima risposta di una nuova sessione parte dopo
3 secondi invece di 30. Ogni file pesa circa 83 MB con l'E4B e 470 MB con il 26B; ne
restano al massimo quattro. Si rigenerano da soli quando il motore viene ricompilato.

Il log del modello (`~/medagent/log/server.log`) ha una riga per ogni richiesta, con i
token letti e generati e i tempi (nessun testo): è il dato che serve per capire dove va
il tempo su un PC.

## Privacy

- Il modello gira sul PC e ascolta solo su `127.0.0.1`: dalla rete non è
  raggiungibile.
- goose parte con la telemetria spenta.
- goose salva lo storico delle chat (in `~/medagent/goose/data/sessions`) e una copia
  delle ultime richieste al modello (in `~/medagent/goose/state/logs`), testo dei
  documenti compreso. `medagent` cancella le richieste quando goose si chiude;
  `medagent pulisci` cancella anche lo storico delle chat. `medagent referto` non
  passa da goose e non salva niente.
- Il motore salva in `~/medagent/cache` lo stato già letto del solo turno di sistema
  (le istruzioni di MedAgent e la descrizione degli strumenti): il testo dei messaggi
  e dei documenti non ci finisce mai, perché sta sempre nel turno dell'utente. I file
  sono leggibili solo dal tuo utente, e `medagent pulisci` li cancella.
- goose e i comandi che lancia passano da un proxy di rete inesistente, quindi non
  raggiungono internet. Questo blocca, per esempio, il catalogo dei modelli che
  goose scaricherebbe da `models.dev` e la sua skill di ricerca web. Funziona con i
  programmi che rispettano le variabili di proxy (quasi tutti); la protezione vera,
  per il prodotto, sarà una regola del firewall.

## Avvertenza

MedGemma è un modello di ricerca: sbaglia, e le sue risposte vanno sempre
verificate dal medico. Nelle prove ha riconosciuto correttamente i valori fuori
norma, ma un eGFR di 62 l'ha chiamato una volta "stadio 3a" (è G2), e in una
domanda sui farmaci da rivedere con un eGFR di 35 ha citato il warfarin e
dimenticato metformina e DOAC.

Per la prova usa referti finti o anonimizzati.
