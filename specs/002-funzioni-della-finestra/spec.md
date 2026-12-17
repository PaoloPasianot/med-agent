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
- **FR-202** Un pulsante *Allega* fa scegliere uno o più file; i loro percorsi entrano nel messaggio,
  come con il trascinamento (FR-108).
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
- **FR-211** Dopo ogni risposta la chat mostra token scritti e token al secondo.
- **FR-212** Se nella cartella dei modelli ce n'è più di uno, si sceglie quale usare; il cambio
  ferma il modello in uso e avvia l'altro.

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
- **FR-223** Cose da fare: l'agente tiene un elenco che il medico vede accanto alla chat. Si accende
  dalle impostazioni.

**Su FR-221, da sapere prima.** `docs/flusso-medico.md` §3 aveva scartato proprio questo, con i
numeri: il modello locale scrive 7 token al secondo e ragiona 300-500 token prima di ogni azione,
quindi **un clic costa uno o due minuti**, e quindici clic più di venti. Lo si costruisce perché è
stato chiesto, e serve a provare; per il lavoro di tutti i giorni in Millewin la strada resta
quella della scheda e dei passi fissi (blocco E). Le regole del §5 di quel documento valgono:
niente scritture in cartella clinica senza che il medico le veda.

## 5. Blocco D: le ricette

- **FR-230** Una ricetta si crea e si modifica dalla finestra: titolo, descrizione, istruzioni,
  messaggio, parametri. Il file scritto è lo stesso YAML di FR-060; gli errori di FR-062 compaiono
  accanto al campo.
- **FR-231** Una conversazione si salva come ricetta: il suo primo messaggio diventa il messaggio
  della ricetta.

## 6. Blocco E: dal documento al gestionale

- **FR-240** Scheda: da un documento, una chiamata al modello dà paziente, esami, diagnosi, terapie
  e consigli; poi ogni voce è ricercata nel testo senza modello, con l'esito *ok*, *da controllare*,
  *no*, come fa oggi `medagent estrai`.
- **FR-241** Cartella di arrivo: i documenti salvati in una cartella entrano in coda quando hanno
  smesso di cambiare e sono trascritti uno alla volta; la finestra li elenca con il loro stato.
- **FR-242** La scheda si rilegge con il documento accanto, si corregge, e i valori si copiano.
- **FR-243** Scrittura guidata: un tasto globale batte il valore successivo nel campo che ha il
  cursore, con le regole di oggi (controllo del paziente dichiarato, un solo programma, registro).

Le prove di `pacchetto/prove` (70) sono il riferimento: la versione .NET deve dare gli stessi
risultati sugli stessi documenti.

## 7. Fuori anche da questa funzione

Più finestre, dettatura, pianificatore, estensioni via HTTP, modifica di messaggi che non sono
l'ultimo (vorrebbe dire biforcare la conversazione).
