# Specifica: le funzioni che mancano alla finestra

*Funzione 002. 17 dicembre 2026. Nasce dalla prima prova sul PC Windows: la finestra si apre,
MedGemma risponde, ma "mancano moltissime funzioni". Qui c'è l'elenco di quelle chieste, in ordine.
Valgono la [costituzione](../../.specify/memory/constitution.md) e il [piano](../001-agente-nativo/plan.md)
della funzione 001.*

## 1. Che cosa è stato chiesto

| # | Funzione | Da dove viene | Blocco |
|---|---|---|---|
| 1 | Risposte formattate (grassetti, elenchi, tabelle) | chat | **A** |
| 2 | Allegare file con un pulsante | chat | **A** |
| 3 | Copiare una risposta, rifare la domanda, modificare l'ultimo messaggio | chat | **A** |
| 4 | Cercare nella cronologia, esportare una conversazione | chat | **A** |
| 5 | Controllo del modello: avviare, fermare, scegliere; velocità e token | goose | **B** |
| 6 | Gestione delle estensioni dalla finestra | goose | **C** |
| 7 | Pilotare il desktop | richiesta diretta | **C** |
| 8 | Skill e cose da fare | goose | **C** |
| 9 | Editor delle ricette; una conversazione salvata come ricetta | goose | **D** |
| 10 | Scheda del documento (`medagent estrai`) | pacchetto | **E** |
| 11 | Cartella di arrivo (`medagent finestra`) | pacchetto | **E** |
| 12 | Scrittura guidata nel gestionale | pacchetto | **E** |

I blocchi si consegnano in quest'ordine, ognuno provato e scaricabile prima del successivo.
A viene per primo perché è quello che si vede a ogni risposta; C prima di E perché le estensioni
sono la strada per pilotare il desktop; E per ultimo perché è il più grande: è la riscrittura in
.NET di circa 1800 righe di Python che oggi funzionano (`scheda.py`, `coda.py`, `finestra.py`,
`tastiera.py`) e hanno 70 prove.

## 2. Blocco A: le basi della chat

- **FR-201** Le risposte del modello sono mostrate formattate: titoli, grassetto, corsivo, codice in
  linea, blocchi di codice, elenchi puntati e numerati (anche annidati), citazioni, tabelle. La
  formattazione segue il testo mentre arriva. Un collegamento è mostrato come testo: non si apre
  (principio I). Il testo resta selezionabile.
- **FR-202** Un pulsante *Allega* fa scegliere uno o più file, che si aggiungono al messaggio come con il
  trascinamento (FR-108, FR-253).
- **FR-203** Ogni risposta ha *Copia*, che mette negli appunti il testo com'è stato scritto dal modello.
- **FR-204** *Rifai* toglie l'ultima risposta (con gli strumenti usati per darla) e richiama il
  modello sulla stessa domanda. Non è disponibile mentre l'agente lavora o aspetta una conferma.
- **FR-205** *Modifica* riporta l'ultimo messaggio del medico nella casella; all'invio, il messaggio
  e la sua risposta sono sostituiti. Vale solo per l'ultimo messaggio.
- **FR-206** Nella cronologia una casella cerca le parole scritte nei titoli e nel testo delle
  conversazioni; tutte le parole devono comparire; maiuscole e minuscole non contano.
- **FR-207** Una conversazione si esporta in un file Markdown scelto dal medico: titolo, data,
  messaggi, strumenti usati con il loro risultato. Il ragionamento non è esportato.

## 3. Blocco B: il modello

- **FR-210** Dalle impostazioni si avvia e si ferma il modello, e si vede se è acceso.
- **FR-211** Token scritti e token al secondo dell'ultima risposta si leggono aprendo l'indicatore della
  memoria, nella casella del messaggio.
- **FR-212** Se è installato più di un modello, il medico sceglie quale usa la chat.
  - I modelli passano dal router del pacchetto (`strumenti/router.py`), che li tiene dietro un
    indirizzo solo: «veloce» (MedGemma 2 E4B) e, se è installato, «clinico» (MedGemma 2 26B-A4B).
    La chat sceglie tra questi due profili.
  - Scegliere non ferma e non riavvia niente e non tocca il file dell'installazione: dalla domanda
    successiva la chat chiede l'altro profilo e il router accende il modello che serve. Come per
    `medagent clinico`, la scelta vale finché MedAgent resta aperto.
  - Le schede le trascrive sempre il modello veloce.
  - *Avvia* e *Ferma* (FR-210) passano dal router, come `medagent avvia` e `medagent ferma`: così
    l'applicazione e il comando non si contendono la porta. Se il modello non parte, il motivo dato
    dal router arriva al medico.
  - Con un pacchetto di prima del router (manca `router.py`) tutto resta com'era: il motore
    lanciato direttamente, un modello solo, nessuna scelta.

## 4. Blocco C: estensioni, desktop, skill

- **FR-220** Dalle impostazioni si aggiunge, modifica, accende, spegne e toglie un'estensione
  (nome, comando, argomenti, variabili). Vale dalla conversazione successiva. Se un'estensione
  non parte, la finestra lo dice (chiude FR-073).
- **FR-221** Pilotare il desktop: l'agente vede le finestre aperte e i loro controlli attraverso
  l'accessibilità di Windows, e può fare clic, scrivere, premere tasti. È dentro MedAgent: non c'è
  niente da installare. Guardare non chiede conferma; **ogni azione chiede conferma, dice in parole
  su quale controllo di quale finestra, e non si può autorizzare per sempre** (principio II). Il
  contenuto di una casella di password non si legge. Spento, il modello lo sa e dice al medico dove
  accenderlo.
- **FR-222** Skill: le cartelle con un `SKILL.md` dentro la cartella `skills` di MedAgent sono
  elencate al modello e caricate a richiesta. Spente se la cartella è vuota.
  - Al modello va l'elenco, nome e descrizione; il testo lo carica con `load_skill`, un file della
    skill con `read_skill_resource`. Senza skill non c'è niente: né strumenti né righe nel prompt.
  - Le cartelle le legge e le controlla Agent Framework (il formato è quello di agentskills.io:
    una skill scritta male non compare). Gli strumenti sono nostri e di sola lettura, così passano
    dai permessi di MedAgent.
  - **Gli script di una skill non si eseguono** e lo strumento per eseguirli non viene offerto al
    modello: se serve un comando, c'è lo strumento dei comandi, che chiede conferma (principio II).
  - Una skill aggiunta vale dalla conversazione successiva. Le impostazioni le elencano.
- **FR-223** Cose da fare: l'agente tiene un elenco che il medico vede accanto alla chat. Si accende
  dalle impostazioni.
  - Spento di partenza, perché allunga il prompt (principio VI).
  - L'agente riscrive tutto l'elenco a ogni passo (`todo_write`); è di sola lettura e non chiede
    conferma, ma se il medico vuole confermare tutto e rifiuta, l'elenco non cambia.
  - L'elenco è l'ultimo scritto nella conversazione: si ritrova riaprendola.

**Su FR-221, da sapere prima.** `docs/flusso-medico.md` §3 aveva scartato proprio questo, con i
numeri: il modello locale scrive 7 token al secondo e ragiona 300-500 token prima di ogni azione,
quindi **un clic costa uno o due minuti**, e quindici clic più di venti. Lo si costruisce perché è
stato chiesto, e serve a provare; per il lavoro di tutti i giorni in Millewin la strada resta
quella della scheda e dei passi fissi (blocco E). Le regole del §5 di quel documento valgono:
niente scritture in cartella clinica senza che il medico le veda.

## 5. Blocco D: le ricette

Nella finestra le ricette si chiamano **richieste pronte** (FR-251).

- **FR-230** Una ricetta si crea e si modifica dalla finestra: titolo, descrizione, istruzioni,
  messaggio, parametri. Il file scritto è lo stesso YAML di FR-060; gli errori di FR-062 compaiono
  accanto al campo.
- **FR-231** Una conversazione si salva come ricetta: il suo primo messaggio diventa il messaggio
  della ricetta.

## 6. Blocco E: dal documento al gestionale

- **FR-240** Scheda: da un documento il modello trascrive paziente, esami, diagnosi, terapie e
  consigli; poi ogni voce è ricercata nel testo senza modello, con l'esito *ok*, *da controllare*,
  *assente*, come fa oggi `medagent estrai`.
  - La richiesta al modello è quella del pacchetto: i testi di `compiti/scheda.md` e
    `compiti/scheda-sistema.md` (una copia sola, inclusa nel programma; quelli nella cartella di
    MedAgent, se ci sono, hanno la precedenza), temperatura zero, 2500 token, nessuno strumento.
  - Un documento lungo va al modello a pezzi di 7000 caratteri. Un pezzo la cui risposta si ferma al
    limite di token si divide in due e si riprova, fino a tre volte; se resta a metà, la scheda lo
    dice negli avvisi.
  - Le note del lettore dei documenti (testo ottenuto con l'OCR, firma non verificata) finiscono
    negli avvisi della scheda, e arrivano anche al modello quando legge un documento in chat.
- **FR-241** Cartella di arrivo: i documenti salvati in `arrivo`, nella cartella di MedAgent, entrano
  in coda quando hanno smesso di cambiare e sono trascritti uno alla volta, dal più vecchio; la
  finestra li elenca con il loro stato e ne accetta altri con *Aggiungi documenti*.
  - I file ancora in scrittura, nascosti, vuoti o che non sono documenti non entrano in coda.
  - Si trascrive solo a modello acceso. A modello spento un documento aspetta: non è un errore.
  - Un documento che non si legge va in errore con il motivo, non ferma gli altri e si può riprovare.
- **FR-242** La scheda si rilegge, si corregge e si copia.
  - Le voci da controllare per prime stanno in alto, con il motivo.
  - Un risultato si corregge scrivendoci sopra: resta anche quello letto dal documento.
  - Di partenza sono scelte solo le voci ritrovate nel documento.
  - Il documento si apre con il programma di Windows, per tenerlo accanto; il testo letto è nella pagina.
  - *Fatto* cancella la scheda; il documento solo se il medico lo chiede. Se resta, la coda ricorda
    di non rileggerlo, senza tenere dati del paziente.
  - L'elenco e le schede sul disco sono protetti come le sessioni (FR-053 della funzione 001).
- **FR-243** Scrittura guidata: un tasto globale batte il valore successivo nel campo che ha il
  cursore, con le regole di oggi.
  - Si scrive solo dopo che il medico ha dichiarato di aver controllato il paziente; se toglie la
    conferma, la scrittura si ferma.
  - Il primo programma in cui si scrive diventa quello della scheda: in un altro non si scrive,
    finché il medico non lo cambia.
  - Si aspetta che i tasti della combinazione siano rilasciati.
  - La pagina dice se il titolo della finestra di destinazione contiene il nome del paziente.
  - Ogni valore scritto finisce nel registro (`dati/registro`, un file al mese, in chiaro perché il
    medico lo possa leggere).
  - I tasti sono Ctrl+Alt+V (scrivi), Ctrl+Alt+S (salta), Ctrl+Alt+Z (indietro); si cambiano in
    `impostazioni.json`, alla voce `Typing`. Un tasto che Windows non concede è segnalato.

`pacchetto/scheda.py` e `pacchetto/tastiera.py` sono il riferimento: la versione .NET deve dare gli
stessi risultati sugli stessi ingressi. Il confronto è fatto con casi generati dalla versione Python
(`tests/MedAgent.Core.Tests/Dati/genera_schede.py`).

Differenze volute rispetto alla finestra Python (`medagent finestra`): elenco e schede sono cifrati
e stanno in `dati/schede`; il documento originale non è mostrato dentro la pagina ma aperto con il
programma di Windows; non c'è il trascinamento; i tasti non si leggono da `MEDAGENT_TASTI`. Le due
finestre sorvegliano la stessa cartella di arrivo: tenute aperte insieme, leggerebbero due volte lo
stesso documento.

## 6b. Blocco F: la guida e i nomi

- **FR-250** La pagina *Guida* spiega in otto passi che cosa fa MedAgent e dove: chat, schede, lavori,
  permessi, browser, richieste pronte, conversazioni, che cosa resta sul PC. Ogni passo che ha una
  pagina ha il pulsante per aprirla. Al primo avvio la finestra si apre sulla guida; da allora sulla
  chat, e la guida resta in fondo alla barra laterale. Che sia stata vista è scritto in `impostazioni.json`, alla
  voce `Guide`.
- **FR-251** Nella finestra le ricette si chiamano *richieste pronte*: in un programma per medici
  «ricetta» vuol dire prescrizione. Restano come sono il formato dei file, la cartella `ricette` e il
  comando `medagent-agente ricetta`, perché ci sono già installazioni che li usano.

## 6c. Blocco G: una finestra più semplice

Chiesto dal medico il 21 dicembre 2026: schermate più pulite, pulsanti e informazioni messi dove
servono, guardando come fanno Claude e ChatGPT. Da lì vengono quattro idee: si comincia da *Nuova chat* e
le ultime conversazioni stanno nella barra laterale; tutto quello che riguarda il messaggio sta in una
casella sola; le azioni su un messaggio stanno sotto quel messaggio; quelle rare o che cancellano stanno
in un menu «…». Fonti: le guide di Claude e di ChatGPT, e quella di Microsoft per la barra laterale.

- **FR-252** Barra laterale: *Nuova chat* (anche Ctrl+N), *Lavori*, *Schede*, *Richieste pronte*,
  *Browser*; poi le ultime otto conversazioni e *Tutte le conversazioni*; in fondo *Guida* e
  *Impostazioni*.
  - Una conversazione compare appena si manda il primo messaggio, con il suo titolo. Le esecuzioni dei
    lavori non compaiono tra le ultime: si aprono dalla pagina *Lavori*.
  - Ogni conversazione ha il menu «…», aperto anche con il tasto destro: *Rinomina*, *Esporta*,
    *Cancella*. Cancellare quella che sta rispondendo prima la ferma.
  - Mentre l'agente risponde si può guardare ogni pagina, ma non cambiare conversazione.
  - A barra chiusa restano le icone delle pagine. Sotto una certa larghezza si chiude da sola.
  - *Tutte le conversazioni* le divide per periodo (oggi, ieri, ultimi 7 e 30 giorni, prima).
- **FR-253** Un documento allegato si vede con il suo nome sopra il testo e si può togliere. Al modello
  arriva il percorso, in coda al messaggio; la chat mostra il nome, anche riaprendo la conversazione. Con
  il solo documento, la richiesta è di leggerlo.
- **FR-254** Le azioni stanno dove servono: *Copia* sotto ogni risposta finita, *Rifai* sotto l'ultima,
  *Modifica* sotto l'ultimo messaggio. Quanto della memoria del modello è occupato lo dice un anello nella
  casella; oltre il 75% una riga propone *Riassumi*. Ragionamento e strumenti sono righe che si aprono: di
  uno strumento si legge il nome del file o l'inizio del comando, il resto è nel dettaglio.
- **FR-255** Gli avvisi stanno dentro la pagina, e solo dove servono. Il modello spento lo dice la casella
  della chat e, in *Lavori*, *Schede* e *Richieste pronte*, una riga in cima. Una richiesta di permesso ha
  lo stesso aspetto ovunque: sopra la casella nella chat, in cima alla pagina altrove (funzione 003,
  FR-318). Lasciata per aprire un'altra conversazione, si ritrova tornando indietro.
- **FR-256** Ogni pagina ha il titolo a sinistra e le sue azioni a destra, con al massimo un pulsante in
  evidenza per zona. Nella scheda voci da controllare e avvisi stanno in un riquadro solo. Nei moduli
  *Salva* e *Annulla* restano sempre in vista. Nelle impostazioni si parte dal modello; skill ed
  estensioni stanno chiuse sotto *Avanzate*.

## 7. Fuori anche da questa funzione

Più finestre, dettatura, pianificatore, estensioni via HTTP, modifica di messaggi che non sono
l'ultimo (vorrebbe dire biforcare la conversazione).
