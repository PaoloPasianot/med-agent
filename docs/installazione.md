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
| `compiti/`, `ricette/` | i compiti pronti: l'analisi di un referto e la scheda di un documento |
| `strumenti/` | `leggi` (il testo di un documento, in quasi ogni formato), `chiedi` (un compito al modello senza agente), `estrai` (la scheda di un documento), `finestra.py` (la finestra, con la sua pagina) |
| `arrivo/` | la cartella sorvegliata: i documenti salvati qui compaiono nella finestra |
| `schede/`, `registro/` | le schede in attesa e il registro delle scritture: nascono al primo uso |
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

Per leggere anche scansioni e foto (facoltativo):

```bash
sudo apt install tesseract-ocr tesseract-ocr-ita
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

Per leggere anche scansioni e foto (facoltativo):

```bash
brew install tesseract tesseract-lang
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
   - mette sul desktop l'icona **MedAgent**, che apre [la finestra](#la-finestra) senza terminale.
4. Apri un **nuovo** terminale (PowerShell o Prompt dei comandi) e usa `medagent`, come
   sotto. Un referto sul desktop è, per esempio,
   `medagent referto "%USERPROFILE%\Desktop\referto.pdf"` (funziona in entrambi).

Per il modello più grande, nella stessa cartella: `INSTALLA.bat 26b` dal Prompt dei comandi,
oppure `.\INSTALLA.bat 26b` da PowerShell (che non lancia i file della cartella corrente
senza `.\` davanti).

Cosa cambia rispetto a Linux e macOS:
- **PDF:** si leggono con pypdf, installato nel Python di MedAgent, invece che con `pdftotext`.
- **Scansioni e foto:** passano dall'OCR che Windows ha già dentro, senza installare niente
  (`strumenti\ocr.ps1`). Serve l'italiano tra le lingue di Windows. **Non ancora provato su un
  PC Windows:** se dà errore, il messaggio dice perché.
- **Comandi di goose:** passano da `cmd.exe`.
- **Home separata di goose:** su Windows non si può dare a goose una home sua, quindi se sul PC
  ci sono skill di altri agenti (`%USERPROFILE%\.claude\skills`, `%USERPROFILE%\.agents\skills`)
  goose le legge e il prompt si allunga. Sul PC di un medico di solito non ci sono.

I motori Windows in `pacchetto\windows\motore` si rigenerano da Linux con
`pacchetto/windows/compila-motore.sh COMMIT`; le impronte sono in `SHA256SUMS`.

In alternativa si può usare WSL2, il Linux integrato in Windows, con i passi per Linux:
installa nella home di Linux, non in `/mnt/c`.

### Il modello clinico (facoltativo)

```bash
./med-agent/pacchetto/installa.sh 26b
```

Aggiunge MedGemma 2 26B-A4B come modello clinico, accanto all'E4B, che resta il modello
veloce (vedi [Due modelli](#due-modelli-veloce-e-clinico)): 17 GB in più su disco. Il modello è fatto di 128 "esperti" per
strato, di cui ne usa 8 a ogni token. L'installatore decide quanti tenerne in RAM in
base alla RAM del PC, lasciando spazio agli altri programmi:

| RAM del PC | Esperti in RAM | RAM usata dal modello |
|---|---|---|
| 32 GB o più | tutti (128) | circa 17 GB |
| 24 GB | 64 | circa 9 GB |
| 16 GB | 32 | circa 6 GB |
| meno | 16 | circa 4,5 GB |

Gli esperti che restano fuori si leggono dal disco quando servono: serve un SSD, da un
disco meccanico è inutilizzabile. Con tutti gli esperti in RAM il 26B legge a ogni token
più o meno quanto l'E4B. Per scegliere a mano: `MEDAGENT_CAP=64 ./med-agent/pacchetto/installa.sh 26b`
(su Windows `set MEDAGENT_CAP=64` prima di `INSTALLA.bat 26b`). Nelle prove ha risposto
meglio dell'E4B a una domanda sui farmaci da rivedere con un eGFR di 35. Rilanciando
l'installatore senza argomenti il 26B già installato resta.

## Uso

Per comodità aggiungi `~/medagent/bin` al PATH:

```bash
echo 'export PATH="$HOME/medagent/bin:$PATH"' >> ~/.bashrc
```

Poi apri un nuovo terminale.

| Comando | Cosa fa |
|---|---|
| `medagent finestra` | [la finestra](#la-finestra): i documenti salvati nella cartella di arrivo e le loro schede, nel browser. Su Windows c'è anche l'icona sul desktop |
| `medagent referto FILE` | analizza un referto con il modello clinico: valori fuori norma, criticità, cosa approfondire |
| `medagent estrai FILE` | la scheda del documento: paziente, esami, diagnosi, terapie, consigli, con ogni voce ricontrollata sul testo |
| `medagent` | chat con l'agente goose: puoi chiedergli di leggere file e di lanciare comandi; prima di ogni comando chiede conferma; `/exit` per uscire |
| `medagent chiedi "DOMANDA"` | apre la chat con questa domanda (per esempio `medagent chiedi "riassumi lettera.docx"`); `/exit` per uscire |
| `medagent clinico` | la chat con il modello clinico invece del veloce (anche `medagent chiedi --clinico "..."`) |
| `medagent pulisci` | cancella lo storico delle chat di goose e il prompt di sistema salvato |
| `medagent stato` | dice quali modelli sono accesi (e con quale motore), e se lo è la finestra |
| `medagent ferma` | chiude la finestra, spegne i modelli e libera la RAM |
| `medagent hardware` | com'è fatto questo PC e [come ci possono girare i modelli](#la-scheda-video-e-il-secondo-motore) |
| `medagent motore installa` | scarica llama.cpp, il motore per le schede video, se a questo PC serve |
| `medagent misura` | prova i modelli su questo PC e sceglie il modo più veloce per ognuno |

### Due modelli: veloce e clinico

MedAgent usa due modelli, ognuno per i compiti in cui rende meglio. La scelta la fa il
compito, o il medico per la chat, non un altro modello: così è prevedibile, e per ogni
risposta clinica si sa quale modello l'ha scritta. (Un consulto chiesto dal modello veloce
al clinico è stato provato e lasciato spento: l'E4B non sceglieva in modo costante quando
usarlo; vedi [modelli-e-medgemma.md](modelli-e-medgemma.md).) La chat parte con il modello
veloce e lo ricorda in una riga; per le domande cliniche si apre con `medagent clinico`.

| Profilo | Modello | Compiti |
|---|---|---|
| veloce | MedGemma 2 E4B | la chat con goose, le schede (`estrai`, la finestra) |
| clinico | MedGemma 2 26B-A4B, se installato | `medagent referto`, `medagent clinico` |

Senza il 26B il modello veloce fa anche il clinico. Davanti ai modelli c'è un piccolo router
(`~/medagent/strumenti/router.py`) sull'indirizzo di sempre, `127.0.0.1:8000`: accende il modello
che il compito chiede e, se la RAM non basta per tenerli accesi entrambi lasciandone 8 GB al
resto del PC, spegne prima l'altro (se non sta lavorando). Con 32 GB di RAM restano accesi insieme;
con 16 GB si alternano, e il cambio costa il tempo di caricare l'altro modello. `medagent stato`
dice quali sono accesi.

I documenti possono essere PDF (anche scansionati), Word (`.docx`, `.doc`, `.rtf`), `.odt`, testo,
pagine web salvate (`.html`), immagini (`.jpg`, `.png`, `.tif`) e file firmati (`.p7m`: si legge il
documento contenuto, la firma non viene verificata). Il formato si riconosce dal contenuto, non dal
nome del file.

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

### La scheda video e il secondo motore

MedAgent ha un motore suo, che fa girare i modelli sul processore. Se il PC ha una scheda video
che vale la prova (una dedicata con almeno 3,5 GB, una integrata recente, un Mac con Apple
Silicon), **l'installazione la mette al lavoro da sola**, nel suo ultimo passo, "Questo PC":

1. mostra com'è fatto il PC e i modi in cui i modelli possono girarci, con le velocità attese;
2. scarica [llama.cpp](https://github.com/ggml-org/llama.cpp), il motore che sa usare le schede
   video, nei soli pacchetti che servono a quel PC (da 18 MB su un Mac a circa 800 MB con una
   scheda NVIDIA), in una versione fissata e verificata;
3. prova ogni modo sul PC vero con un referto finto (qualche minuto, a modelli spenti), scarta
   quelli che non rispondono giusto e scrive in `piano.json` quale usare per ogni modello.

Senza una scheda adatta non scarica e non misura niente, e tutto resta com'era. Rilanciare
l'installazione non rifà la misura, finché il PC resta com'è; la rifà da sola se sono cambiati la
scheda, i suoi driver o la RAM, e per un modello aggiunto dopo misura solo quello. Chi non la
vuole lancia l'installazione con `MEDAGENT_SCHEDA=no`. Se qualcosa in questo passo va storto
(la rete, un driver), l'installazione è riuscita lo stesso e i modelli girano sul processore.

Da lì in poi tutto si usa come prima, e `medagent stato` dice con che motore è acceso ogni modello.
Gli stessi passi si possono fare a mano:

```bash
medagent hardware
```

```bash
medagent motore installa
```

```bash
medagent misura
```

Se un giorno la scheda non parte (un driver cambiato, la scheda tolta) il modello si accende lo
stesso, sul processore. Dopo un cambio di scheda, di driver o di RAM, `medagent hardware` avvisa
che la misura va rifatta. Per tornare al solo motore di MedAgent basta cancellare `piano.json`.

Su Windows llama.cpp vuole le librerie Visual C++ di Microsoft, che quasi tutti i PC hanno già:
se mancano, l'installazione lo dice e indica da dove installarle.

**Questa parte è nuova.** È misurata su un solo PC con una scheda vera (un Ryzen 7 5800X3D con una
RTX 4080: l'E4B scrive a 127 token/s invece di 6,5, il 26B a 106 invece di 5,7); schede AMD e
Intel, schede piccole e Mac veri non sono ancora stati provati. Come funziona, cosa è stato
misurato e cosa no: [hardware-e-motori.md](hardware-e-motori.md).

## La finestra

Per lavorare senza terminale:

```bash
medagent finestra
```

Su Windows basta il doppio clic sull'icona **MedAgent** del desktop. Si apre una pagina nel browser
(su Chrome o Edge, in una finestra senza barre) e, se il modello è spento, parte da solo.

1. **Salva o stampa in PDF** un documento nella cartella di arrivo, `~/medagent/arrivo`
   (`%USERPROFILE%\medagent\arrivo` su Windows), oppure trascinalo nella finestra. Compare
   nell'elenco a sinistra; il modello lo legge, uno alla volta, in uno o due minuti.
2. **Rileggi la scheda**, con il documento originale accanto. Ogni voce ha il suo segno: ritrovata
   nel documento, da controllare, non trovata. Le voci dubbie non sono spuntate.
3. **Correggi** un risultato letto male scrivendoci sopra: resta segnato "corretto a mano", con il
   valore letto accanto.
4. **Porta i dati nel gestionale**, in uno di due modi:
   - i pulsanti **Copia**: un valore, tutti gli esami scelti, le diagnosi, le terapie;
   - su Windows, la **scrittura guidata**, qui sotto.
5. **Fatto** cancella la scheda e, se vuoi, il documento dalla cartella di arrivo.

**Spegni**, in alto a destra, chiude la finestra e ferma il modello. Le schede non finite restano e
si ritrovano alla prossima accensione.

### La scrittura guidata (Windows)

MedAgent scrive i valori nel gestionale come se li battessi tu, uno per pressione di tasto. Non
serve che conosca il gestionale: scrive nel campo che ha il cursore.

1. Spunta **«Ho controllato: nel gestionale è aperto questo paziente»**. Senza, non parte.
2. Scegli cosa battere per ogni esame: solo il risultato, oppure il risultato seguito da Tab, da
   Invio o dalla freccia giù, secondo come il gestionale passa da un campo al successivo.
3. Premi **Inizia a scrivere** e tieni la finestra di MedAgent accanto al gestionale: mostra in
   grande il prossimo valore.
4. Nel gestionale metti il cursore nel campo e premi **Ctrl+Alt+V**: MedAgent batte il valore e
   passa al successivo. **Ctrl+Alt+S** salta una voce, **Ctrl+Alt+Z** torna indietro di una.

Le regole che la scrittura rispetta:

- il primo programma in cui scrivi diventa quello della scheda: se poi il cursore è in un altro
  programma, MedAgent non scrive e lo dice (un suono, e il motivo nella finestra);
- se il titolo della finestra del gestionale contiene un nome che non è quello del paziente della
  scheda, la finestra di MedAgent avvisa;
- scrive solo le voci spuntate, nell'ordine della scheda;
- ogni valore scritto finisce nel registro, `registro/ANNO-MESE.jsonl`: quando, quale paziente,
  quale esame, cosa è stato battuto, in quale programma.

Se Ctrl+Alt+V è già usato da un altro programma, si cambia con una variabile d'ambiente, per
esempio `MEDAGENT_TASTI=scrivi=f9,salta=f10,indietro=f11`.

Per provare che la battitura funzioni sul tuo PC, senza gestionale, dal Prompt dei comandi nella
cartella estratta del pacchetto:

`%USERPROFILE%\medagent\python\Scripts\python.exe pacchetto\prove\prova_windows.py`

Apre una finestrella di prova, ci batte dei valori finti e dice com'è andata. **Su un PC Windows
vero la scrittura guidata non è ancora stata provata:** qui ha superato le prove sotto Wine
(un Windows rifatto per Linux), dove però la pressione del tasto globale si può solo simulare.

Per vedere la finestra senza modello e senza Windows, con tre documenti finti e una tastiera
finta: `python3 pacchetto/prove/finestra_di_prova.py`.

## La scheda di un documento

```bash
medagent estrai lettera-dimissione.pdf
```

Il modello trascrive il documento; poi, senza modello, ogni voce viene ricercata nel testo. La
prima colonna della scheda dice com'è andata:

| | Significa |
|---|---|
| `ok` | la voce è nel documento: per un esame, il valore è il primo numero dopo il suo nome |
| `??` | da controllare: il valore c'è ma accanto a un altro nome, oppure la frase è stata riscritta |
| `NO` | nel documento quel valore, o quelle parole, non ci sono |

In fondo, le voci da controllare per prime e gli avvisi: per esempio se la data di nascita non è
quella del codice fiscale, o se il testo viene da una scansione. Il codice fiscale è cercato nel
testo e verificato con il suo carattere di controllo. "Fuori intervallo" è il confronto tra il
valore e l'intervallo scritti nel documento.

Cosa il controllo **non** vede: le voci che il modello ha saltato, e gli errori dell'OCR (se la
scansione è stata letta male, è il testo di partenza a essere sbagliato). La scheda va sempre
riletta accanto al documento.

`medagent estrai FILE --json scheda.json` salva anche la scheda in un file: è il formato da cui
partiranno i passi che scrivono nel gestionale. Contiene i dati del paziente: cancellalo quando
non serve più. `--grezzo` mostra anche la trascrizione del modello così com'è.

Il piano completo, dal documento a Millewin, è in [flusso-medico.md](flusso-medico.md).

## La sonda

Prima di poter scrivere in Millewin bisogna sapere come sono fatte le sue finestre. La sonda lo
guarda sul PC del medico, senza installare MedAgent:

1. Scarica il [pacchetto](https://github.com/PaoloPasianot/med-agent/archive/refs/heads/claude/determined-ride-jnfe39.zip),
   estrailo e apri `pacchetto\windows`.
2. Apri Millewin sulla finestra da esaminare. Meglio con un **paziente di prova**.
3. Doppio clic su **`SONDA.bat`**. Entro 8 secondi clicca sulla finestra di Millewin e, dentro,
   sul campo in cui scriveresti.
4. La sonda dice se la finestra è *leggibile*, *parziale* o *opaca* e salva un file
   `sonda-PROGRAMMA-DATA.txt` nella stessa cartella.
5. Ripeti per ogni finestra che conta: la scheda del paziente, gli accertamenti, le terapie, la
   ricetta; e per Chrome con il portale e con Doctolib.

La sonda non modifica niente e non usa la rete. Nel file i testi sono mascherati: le lettere
diventano `x`, le cifre `9`; restano in chiaro solo i nomi di pulsanti, menu, schede e le etichette
che finiscono con i due punti. Con un paziente di prova si può lanciare `SONDA.bat -Chiaro` dal
Prompt dei comandi, che non maschera niente e mostra anche i nomi dei campi. In ogni caso apri il
file e guardalo prima di darlo a qualcuno.

Se il programma gira come amministratore la sonda non lo vede: va lanciata anche lei come
amministratore. **La sonda non è ancora stata provata su un PC Windows:** qui se ne è potuta
controllare solo la sintassi.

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
| `medagent estrai`, referto con 22 esami | 2 minuti |
| `medagent estrai`, lettera di dimissione di una pagina | 1 minuto e mezzo |

In chat, prima di rispondere o di usare uno strumento il modello ragiona per qualche
centinaio di token (al massimo 512: oltre, il motore chiude il ragionamento e il modello
risponde; si cambia avviando il modello con `GEMMA4_THINK_BUDGET=N`, 0 per nessun limite): `medagent` mostra questo ragionamento (in inglese, in grigio sotto
"Thinking:") mentre si forma. Per nasconderlo: `MEDAGENT_PENSIERO=no medagent`. Dalla
seconda domanda in poi il modello riusa il prompt già letto.

Le istruzioni e gli strumenti che goose manda all'inizio di ogni chat (circa 1.250
token) il modello li legge una volta sola: lo stato che ne risulta viene salvato in
`~/medagent/cache` e riletto alle sessioni successive, anche dopo `medagent ferma` o il
riavvio del PC. Sul server di prova la prima risposta di una nuova sessione parte dopo
3 secondi invece di 30. Ogni file pesa circa 83 MB con l'E4B e 470 MB con il 26B; ne
restano al massimo quattro. Si rigenerano da soli quando il motore viene ricompilato.

Ogni modello ha il suo log (`~/medagent/log/modello-medgemma-2-e4b.log`,
`modello-medgemma-2-26b.log`), con una riga per ogni richiesta: token letti e generati,
quanti di ragionamento, i tempi (nessun testo). È il dato che serve per capire dove va il
tempo su un PC. Il router scrive in `router.log` quando accende e spegne i modelli.

## Privacy

- Il modello gira sul PC e ascolta solo su `127.0.0.1`: dalla rete non è
  raggiungibile.
- goose parte con la telemetria spenta.
- goose salva lo storico delle chat (in `~/medagent/goose/data/sessions`) e una copia
  delle ultime richieste al modello (in `~/medagent/goose/state/logs`), testo dei
  documenti compreso. `medagent` cancella le richieste quando goose si chiude;
  `medagent pulisci` cancella anche lo storico delle chat. `medagent referto` e
  `medagent estrai` non passano da goose e non salvano niente, a meno di chiederlo con
  `--json`.
- Il motore salva in `~/medagent/cache` lo stato già letto del solo turno di sistema
  (le istruzioni di MedAgent e la descrizione degli strumenti): il testo dei messaggi
  e dei documenti non ci finisce mai, perché sta sempre nel turno dell'utente. I file
  sono leggibili solo dal tuo utente, e `medagent pulisci` li cancella.
- La finestra tiene su disco, in `schede/`, le schede dei documenti non ancora finiti (con il
  testo del documento), e in `registro/` l'elenco dei valori che ha battuto nel gestionale. Le
  schede spariscono con **Fatto**; il registro resta, perché serve a ricostruire cosa è stato
  scritto. `medagent pulisci` non tocca né le une né l'altro.
- La pagina della finestra risponde solo su questo PC (`127.0.0.1`) e solo al browser aperto da
  MedAgent, che riceve un gettone nuovo a ogni accensione: un altro sito aperto nel browser non
  può leggerla né comandarla. Non carica niente dalla rete. Le estensioni installate nel
  browser, invece, possono leggerla come leggono ogni altra pagina.
- I documenti si leggono in memoria, senza copie su disco. Fa eccezione l'OCR di Windows,
  che vuole un file: per scansioni e foto fa una copia temporanea e la cancella subito dopo.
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

La scheda di `medagent estrai` è una trascrizione, non un parere: riporta quello che c'è
scritto. Ma anche una trascrizione può sbagliare, e va riletta.

Per la prova usa referti finti o anonimizzati: ce ne sono in `pacchetto/prove/documenti`.

## Prove

```bash
python3 pacchetto/prove/prova.py
```

```bash
python3 pacchetto/prove/prova_finestra.py
```

La prima controlla la lettura dei formati e i controlli della scheda sui documenti finti; la
seconda la coda, il servizio della finestra e la scrittura guidata, con un modello e una tastiera
finti. Nessuna delle due usa il modello. Le prove dell'OCR si saltano se manca tesseract.

Le prove di come girano i modelli: la scansione dell'hardware (anche di questo PC), il piano su
PC finti, il router e la misura con motori finti.

```bash
python3 pacchetto/prove/prova_hardware.py
```

```bash
python3 pacchetto/prove/prova_piano.py
```

```bash
python3 pacchetto/prove/prova_router.py
```

Con la rete, llama.cpp vero scaricato, installato e acceso dal router con un modello da 1 MB:

```bash
python3 pacchetto/prove/prova_llama_vero.py
```

Queste quattro girano a ogni modifica su Linux, Windows e macOS (`.github/workflows/motori.yml`).

Con Node e Playwright, la prova della pagina in un browser vero:

```bash
node pacchetto/prove/finestra_e2e.js
```

Su Windows, la prova della battitura: `prova_windows.py`, vedi [la scrittura guidata](#la-scrittura-guidata-windows).
