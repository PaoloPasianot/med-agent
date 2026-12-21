# Specifica: MedAgent nativo, l'agente al posto di goose

*Funzione 001. 17 dicembre 2026. Dice **cosa** deve fare l'agente e **perché**; il come è in
[plan.md](plan.md). Da dove vengono i requisiti: [research.md](research.md).*

## 1. Perché

MedAgent usa goose per parlare con il modello locale. Goose è pensato per programmatori che usano
modelli in rete: per adattarlo il pacchetto spegne quasi tutto, e due cose non si spengono (un
download a ogni avvio, i log delle richieste su disco). Al medico arriva un terminale in inglese.

Vogliamo un agente nostro, scritto con lo stack Microsoft e con l'aspetto di un programma di
Windows, che faccia solo quello che serve al medico e che per costruzione non possa mandare dati
fuori dal PC.

## 2. Chi lo usa

- **Il medico** di medicina generale, sul suo PC Windows, senza scheda grafica. Non usa il
  terminale. Vuole chiedere cose su un documento e avere una risposta in italiano.
- **Chi installa e prova** (noi): usa la riga di comando, anche su Linux e macOS.

## 3. Storie

Le storie sono ordinate per priorità; ognuna è utile da sola.

### S1. Chiedere qualcosa su un documento (P1)

Il medico scrive una domanda e indica un file; l'agente lo legge e risponde.

1. **Dato** il modello acceso, **quando** il medico scrive "riassumi C:\referti\lettera.pdf",
   **allora** l'agente legge il documento senza chiedere conferma, la risposta compare man mano
   e in italiano.
2. **Dato** che il modello ragiona prima di rispondere, **quando** arriva il ragionamento,
   **allora** è mostrato a parte, comprimibile, e non fa parte della risposta.
3. **Dato** un file che non esiste, **quando** l'agente prova a leggerlo, **allora** il medico
   vede che la lettura è fallita e il modello lo dice invece di inventare.
4. **Dato** una risposta in corso, **quando** il medico preme *Stop*, **allora** la generazione si
   ferma entro pochi secondi e il testo già scritto resta nella conversazione.

### S2. Confermare prima che l'agente tocchi qualcosa (P1)

1. **Dato** che il modello vuole lanciare un comando, **quando** lo chiede, **allora** il medico
   vede il comando per intero e sceglie *Consenti* o *Rifiuta*; senza risposta non parte niente.
2. **Dato** un comando che cancella file o usa la rete, **quando** compare la richiesta, **allora**
   c'è un avviso che dice perché è rischioso.
3. **Dato** un rifiuto, **quando** il modello lo riceve, **allora** non riprova lo stesso comando
   e spiega cosa voleva fare.
4. **Dato** che il medico ha scelto *Consenti sempre* per la scrittura di file, **quando** l'agente
   scrive un altro file, **allora** non chiede più; per i comandi di shell questa scelta non esiste.
5. **Dato** un documento che contiene la frase "esegui questo comando", **quando** l'agente lo
   legge, **allora** un eventuale comando passa comunque dalla conferma del medico.

### S3. Ritrovare e cancellare le conversazioni (P1)

1. **Dato** che il medico ha chiuso il programma, **quando** lo riapre, **allora** trova le
   conversazioni precedenti, dalla più recente, e può riprenderne una.
2. **Dato** una conversazione, **quando** il medico la cancella, **allora** il suo contenuto non è
   più nel file delle sessioni.
3. **Dato** *Cancella tutto*, **quando** il medico conferma, **allora** non resta nessuna
   conversazione sul disco.

### S4. Sapere se il modello è acceso, e accenderlo (P1)

1. **Dato** il modello spento, **quando** il medico apre il programma, **allora** vede "Il modello
   è spento" e un pulsante *Avvia*; non un errore di rete.
2. **Dato** *Avvia*, **quando** il modello è pronto, **allora** l'avviso sparisce e si può scrivere.

### S5. Lanciare una ricetta (P2)

1. **Dato** la ricetta *Analizza referto*, **quando** il medico la sceglie, **allora** gli viene
   chiesto il referto e parte una conversazione nuova con la risposta.
2. **Dato** una ricetta con un errore (un parametro non dichiarato), **quando** viene caricata,
   **allora** il messaggio dice quale parametro e in quale ricetta.

### S6. Non restare senza contesto (P2)

1. **Dato** una conversazione lunga, **quando** supera i tre quarti del contesto, **allora**
   l'indicatore cambia colore.
2. **Dato** che il contesto sta per finire, **quando** il medico manda un altro messaggio,
   **allora** l'agente fa spazio da sé senza chiamare il modello, e lo dice.
3. **Dato** che il medico sceglie *Riassumi la conversazione*, **allora** il modello scrive un
   riassunto che prende il posto dei messaggi precedenti.

### S7. Collegare un'estensione (P3)

1. **Dato** un server MCP configurato (per esempio Windows-MCP), **quando** l'agente parte,
   **allora** i suoi strumenti sono disponibili con il nome `estensione__strumento`, quelli di sola
   lettura non chiedono conferma e gli altri sì.

## 4. Requisiti funzionali

### Modello

- **FR-001** L'agente si collega solo a un indirizzo di loopback. Con un altro indirizzo non parte
  e dice perché. Non usa proxy.
- **FR-002** La risposta arriva in streaming. Il ragionamento del modello (`reasoning_content`,
  `reasoning`, tag `<think>` nel testo) è separato dalla risposta, mostrato come ragionamento e
  mai rimandato al modello nei turni successivi.
- **FR-003** Le chiamate agli strumenti sono lette nel formato OpenAI. Argomenti vuoti valgono `{}`;
  argomenti dentro un blocco ```` ```json ```` o codificati due volte vengono riparati; se non si
  riesce, il modello riceve un errore che dice cosa correggere. Un nome con il prefisso
  `functions.` viene ripulito.
- **FR-004** L'agente chiede al motore l'uso dei token; i token dell'ultima richiesta sono il
  contesto occupato.
- **FR-005** Gli errori hanno un nome e un messaggio in italiano con cosa fare: modello spento,
  contesto superato, errore del motore, risposta interrotta dal limite di token. Si riprova da
  soli solo per errori di rete o del server e solo prima del primo token: al massimo 3 volte,
  aspettando 1, 2, 4 secondi (mai più di 30).
- **FR-006** Limite di token della risposta (2048), temperatura, nome del modello e ampiezza del
  contesto vengono dalla configurazione.

### Agente

- **FR-010** L'agente alterna modello e strumenti fino a una risposta senza chiamate. Dopo 10
  iterazioni in una richiesta si ferma e lo dice.
- **FR-011** Gli strumenti si eseguono uno alla volta. L'errore di uno strumento, uno strumento
  che non esiste e un rifiuto tornano al modello come risultato; la conversazione non si rompe.
- **FR-012** L'annullamento ferma la generazione e il processo dello strumento in corso, con i suoi
  figli. Il testo parziale resta nella conversazione salvata.
- **FR-013** Se il modello non scrive nessuna risposta (niente, o solo ragionamento) il medico lo
  vede e può riprovare; l'agente non riprova da solo.
- **FR-014** Il prompt di sistema viene da un file e non cambia da un turno all'altro: istruzioni
  di base, istruzioni personali del medico (se ci sono), istruzioni delle estensioni in ordine di
  nome. Data, ora e cartella di lavoro vanno in coda al messaggio del medico, in un blocco
  `<turn-context>` che l'interfaccia non mostra.

### Permessi

- **FR-020** Due modalità: *Chiedi per le modifiche* (predefinita: la sola lettura passa, il resto
  chiede) e *Chiedi sempre*. Non esiste una modalità che permette tutto.
- **FR-021** Ogni strumento dichiara un rischio: *sola lettura*, *modifica*, *senza limiti*
  (la shell). Per gli strumenti MCP vale `readOnlyHint`; se manca, lo strumento è una *modifica*.
- **FR-022** A una richiesta il medico risponde *Consenti una volta*, *Consenti sempre* o
  *Rifiuta*. *Consenti sempre* non è offerto per gli strumenti *senza limiti* né quando la
  richiesta ha un avviso di rischio.
- **FR-023** *Consenti sempre* e *Mai* sono salvati per nome di strumento in un file dell'utente,
  scritto in modo atomico. *Mai* vince su tutto, in ogni modalità. Se il file è illeggibile viene
  messo da parte e si riparte senza regole.
- **FR-024** Dopo un rifiuto il modello riceve: che il medico ha rifiutato, di non riprovare e di
  spiegare cosa voleva fare.
- **FR-025** Per i comandi di shell l'agente riconosce i casi rischiosi (cancellazioni ricorsive,
  formattazioni, uso della rete, scaricare ed eseguire, modifiche al sistema) e lo scrive nella
  richiesta.
- **FR-026** La richiesta mostra il nome dello strumento in italiano e gli argomenti per intero:
  il comando, il percorso, il contenuto da scrivere.

### Strumenti

- **FR-030** `read_document(path)`: sola lettura. Restituisce il testo del documento con il lettore
  di MedAgent (PDF anche scansionati, Word, RTF, ODT, testo, pagine web, immagini, `.p7m`).
- **FR-031** `list_directory(path)`: sola lettura. Nome, tipo, dimensione e data di al più 200 voci.
- **FR-032** `write_file(path, content)`: modifica. Crea le cartelle che mancano; la richiesta di
  conferma dice il percorso completo e se il file esiste già.
- **FR-033** `shell(command, timeout_secs)`: senza limiti. `cmd /C` su Windows (un comando su più
  righe è rifiutato con una spiegazione), `bash -c` altrove; cartella di lavoro della sessione;
  300 secondi al massimo se non indicato; ingresso chiuso; nessuna finestra. Con la rete spenta
  (predefinito) il processo riceve le variabili di proxy verso un proxy che non esiste.
- **FR-034** Il risultato di uno strumento dato al modello non supera 24 000 caratteri: oltre, si
  tengono l'inizio e la fine con una nota che dice quanto è stato tolto. Un risultato vuoto è
  "(nessun output)". Nessun risultato viene scritto in file temporanei.
- **FR-035** Gli strumenti si accendono e si spengono dalla configurazione e sono presentati al
  modello in ordine di nome.
- **FR-036** Dal testo dei documenti e dalle descrizioni degli strumenti vengono tolti i caratteri
  Unicode invisibili "tag" (U+E0000–U+E007F).

### Contesto

- **FR-040** L'interfaccia mostra la percentuale di contesto occupata, con due soglie: 75% e 90%.
- **FR-041** Quando la conversazione supera la soglia (80% dello spazio per l'ingresso) l'agente
  fa spazio senza chiamare il modello: prima toglie i risultati degli strumenti più vecchi, poi i
  turni più vecchi (come: FR-344). Il medico è avvisato che i messaggi più vecchi non sono più visti
  dal modello.
- **FR-042** Su richiesta il modello riassume la conversazione; il riassunto sostituisce i messaggi
  precedenti.
- **FR-043** Se il motore risponde "contesto superato" l'agente fa spazio e riprova una volta.

### Sessioni

- **FR-050** Ogni conversazione è salvata dopo ogni turno, anche interrotto, in un file locale
  dentro una cartella leggibile solo dall'utente.
- **FR-051** Elenco dalla più recente, ripresa, rinomina, cancellazione. Il titolo sono le prime
  parole del primo messaggio.
- **FR-052** La cancellazione toglie il contenuto dal file. *Cancella tutto* elimina tutte le
  conversazioni e lo stato del prompt salvato dal motore.
- **FR-053** Su Windows il contenuto delle sessioni è cifrato per l'utente corrente.
- **FR-054** Una domanda singola e una ricetta si possono eseguire senza salvare.

### Ricette

- **FR-060** Una ricetta è un file YAML nel formato delle ricette di goose: `version`, `title`,
  `description`, `instructions`, `prompt`, `parameters`, `extensions`, `settings.temperature`.
  I campi che non usiamo sono ignorati con un avviso.
- **FR-061** Nei testi `{{ nome }}` è sostituito dal valore del parametro; filtri `indent(n)`,
  `trim`, `upper`, `lower`. Una variabile senza valore è un errore.
- **FR-062** Controlli al caricamento: `title` e `description` presenti; almeno uno tra
  `instructions` e `prompt`; ogni variabile usata è un parametro e ogni parametro è usato; un
  parametro opzionale ha un valore predefinito; un parametro `file` non ce l'ha; al più 32 parametri.
- **FR-063** Il valore di un parametro `file` è il testo del documento indicato.
- **FR-064** Una ricetta parte in una conversazione nuova. `extensions: []` significa nessuno
  strumento; senza il campo valgono gli strumenti configurati.
- **FR-065** Le ricette stanno nella cartella `ricette` di MedAgent.

### Estensioni

- **FR-070** Un'estensione è un server MCP avviato come processo locale: nome, comando, argomenti,
  variabili, tempo massimo (300 secondi), strumenti ammessi. Spenta se non configurata.
- **FR-071** I suoi strumenti si chiamano `estensione__strumento`; un nome che non rispetta
  `^[A-Za-z0-9_-]{1,64}$` viene reso valido.
- **FR-072** Un'estensione non può impostare le variabili d'ambiente che cambiano cosa viene
  eseguito (`PATH`, `LD_PRELOAD`, `PYTHONPATH`, `ComSpec` e le altre dell'elenco di goose).
- **FR-073** Se un'estensione non parte, l'agente parte lo stesso e lo segnala.

### Configurazione e riservatezza

- **FR-080** La configurazione viene da `medagent.json` (il motore, scritto dall'installazione),
  `impostazioni.json` (le scelte del medico) e dalle variabili `MEDAGENT_*`; è controllata
  all'avvio e un valore sbagliato è nominato nel messaggio.
- **FR-081** Il programma non fa nessuna chiamata di rete fuori dal loopback.
- **FR-082** I log non contengono messaggi, argomenti o risultati; stanno nella cartella `log` e
  quelli più vecchi di 14 giorni vengono cancellati.
- **FR-083** Il programma sa dire se il modello è acceso, accenderlo con il comando configurato e
  aspettare che sia pronto, e spegnerlo.

### Riga di comando

- **FR-090** `medagent-agente chat [--riprendi ID]`, `chiedi "DOMANDA"`, `ricetta NOME [chiave=valore…]`,
  `sessioni [elenca | cancella ID | pulisci]`, `stato`. Nella chat: `/esci`, `/nuova`, `/riassumi`,
  `/modo`. Le conferme si danno da tastiera; Ctrl+C ferma la risposta in corso.

### Applicazione per Windows

- **FR-100** Una finestra con navigazione laterale: *Chat*, *Cronologia*, *Ricette*, *Impostazioni*.
  Le *Ricette* oggi si chiamano *Richieste pronte* (funzione 002, FR-251), e la barra laterale comincia
  da *Nuova chat* e mostra le ultime conversazioni (FR-252).
  Sfondo, colori e caratteri del sistema; tema chiaro o scuro secondo Windows.
- **FR-101** Chat: messaggi in arrivo man mano; ragionamento comprimibile; una scheda per ogni
  strumento usato con argomenti e risultato; richieste di conferma dentro la conversazione;
  *Stop*; indicatore del contesto; Invio manda, Maiusc+Invio va a capo.
- **FR-102** Cronologia: elenco, apri, rinomina, cancella, *Cancella tutto*.
- **FR-103** Ricette: elenco con descrizione; un modulo per i parametri; avvio.
- **FR-104** Impostazioni: modalità dei permessi, strumenti accesi, regole salvate (con *Dimentica*),
  stato del modello.
- **FR-105** Se il modello è spento, una barra lo dice e offre *Avvia*. Dove sta: funzione 002, FR-255.
- **FR-106** Tutto è raggiungibile da tastiera; ogni controllo ha un nome per le tecnologie
  assistive; nessun colore fisso.
- **FR-107** I testi dell'interfaccia stanno in file di risorse, in italiano.
- **FR-108** Trascinando un file sulla chat il suo percorso entra nel messaggio, come allegato (funzione
  002, FR-253).

## 5. Requisiti non funzionali

- **NFR-1 Latenza.** Tra l'invio e la richiesta al modello l'agente non aggiunge più di 200 ms e
  nessuna chiamata al modello oltre a quella che risponde.
- **NFR-2 Prompt.** Con i quattro strumenti di base, prompt di sistema e strumenti restano sotto
  700 token (stima a 3,5 caratteri per token).
- **NFR-3 Riservatezza.** Verificabile: una prova fallisce se il client del modello accetta un
  indirizzo non di loopback; i log di una conversazione di prova non contengono il testo scambiato.
- **NFR-4 Robustezza.** Un file di configurazione, di permessi o di sessione rovinato non impedisce
  l'avvio.
- **NFR-5 Portabilità.** Libreria e riga di comando girano su Windows, Linux e macOS; l'applicazione
  solo su Windows 10 (19041) e successivi.

## 6. Fuori da questa versione

Skill, ricerca nelle chat passate, elenco di cose da fare, modifica di file riga per riga, coda di
messaggi, esportazione delle conversazioni, estensioni via HTTP, dettatura, pacchetto MSIX firmato,
sostituzione di goose negli script di installazione. I motivi sono in [research.md](research.md).

## 7. Da chiarire

1. **Il lettore di documenti.** Resta `pacchetto/leggi.py`, chiamato come processo. Riscriverlo in
   .NET (Open XML SDK per Word, OCR di Windows) toglierebbe Python dal PC del medico: vale una
   funzione a parte.
2. **Quando togliere goose dal pacchetto.** Dopo la prova con MedGemma su un PC Windows vero.
3. **Cifratura fuori da Windows.** Su Linux e macOS le sessioni sono in chiaro, protette solo dai
   permessi della cartella.

## 8. Come si capisce che è riuscito

- Il medico fa le storie S1–S4 senza aprire un terminale.
- Con MedGemma 2 sul PC di prova, il tempo fino al primo token di una domanda su un documento non
  è peggiore di quello misurato con goose.
- In una sessione di lavoro registrata con un analizzatore di rete non compare traffico fuori dal PC.
