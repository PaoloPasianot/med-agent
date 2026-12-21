# Specifica: i lavori, il browser e il mouse

*Funzione 003. 19 dicembre 2026. Nasce da una richiesta diretta: MedAgent non deve essere solo una
chat. Il medico descrive un lavoro, un modello lo esegue, anche a un'ora stabilita, usando le pagine
web e i programmi che il medico usa già. Vale la [costituzione](../../.specify/memory/constitution.md),
versione 2.0.0: il principio II è cambiato per questa funzione.*

## 1. Che cosa è un lavoro

Un **lavoro** è un titolo, una richiesta scritta dal medico con parole sue, un'ora (o nessuna) e
un'**autorizzazione**: l'elenco dei programmi e dei siti in cui può agire da solo. Ogni volta che
parte nasce un'**esecuzione**, che è una conversazione salvata: si rilegge passo per passo.

## 2. Blocco A: i lavori

- **FR-301** Dalla pagina *Lavori* si crea, modifica, cancella un lavoro e lo si fa partire subito.
- **FR-302** Un lavoro parte a mano, una volta a una data e ora, ogni giorno, o in certi giorni della
  settimana. L'ora è quella del PC, anche quando cambia l'ora legale: un'ora che quel giorno non
  esiste diventa la prima valida dopo, una che esiste due volte vale una volta sola.
- **FR-303** I lavori girano **uno alla volta**: mouse, tastiera e modello sono uno solo. Uno che
  scade mentre un altro gira aspetta il suo turno.
- **FR-304** Un lavoro programmato parte solo con MedAgent aperto, e la pagina lo dice. Se all'ora
  prevista era chiuso, l'esecuzione risulta *saltata*; non parte da sola più tardi.
- **FR-305** Se il modello è spento, il lavoro lo accende. Se non ci riesce, fallisce con il motivo.
  Un lavoro usa sempre il modello clinico (FR-317), qualunque sia quello scelto per la chat.
- **FR-306** Ogni esecuzione ha uno stato (in coda, in corso, aspetta il medico, finita, fallita,
  fermata, saltata), l'ora di inizio e di fine, il resoconto scritto dal modello, la conversazione e il
  **registro delle azioni fatte davvero**. Il registro lo scrive MedAgent, non il modello: il medico
  confronta i due.
- **FR-307** Un lavoro ha un limite di tempo e di passi. Al limite si ferma e lo dice.
- **FR-308** Lavori ed esecuzioni sul disco sono protetti come le sessioni e si cancellano davvero.
- **FR-309** In un lavoro ogni risposta del modello è l'uso di uno strumento, anche per dire che ha
  finito: un modello piccolo altrimenti racconta azioni che non ha fatto. Quando dice di aver finito
  riceve il registro e la richiesta, e per ogni dato deve trovare la riga che lo ha scritto; se manca
  qualcosa continua, altrimenti chiude.

## 3. Blocco B: l'autorizzazione

- **FR-310** In un lavoro un'azione parte senza chiedere solo se il programma, o il sito, è nell'elenco
  di **quel** lavoro **e** l'azione non è delicata. In ogni altro caso l'esecuzione si ferma, aspetta
  il medico e mostra la stessa richiesta della chat.
- **FR-311** È delicato ciò che invia, firma, emette, prescrive, cancella, paga o conferma. Lo decide
  il codice dal nome del controllo, **mai il modello**. Un controllo senza nome è delicato.
- **FR-312** Comandi e scrittura di file non si autorizzano con un lavoro: chiedono sempre.
- **FR-313** Nella chat non cambia niente: ogni azione chiede conferma.
- **FR-314** Un tasto globale (Ctrl+Alt+Q) ferma subito il lavoro in corso.
- **FR-318** Una richiesta di permesso, di un lavoro o della chat, si vede in cima alla pagina da ogni
  altra pagina: l'azione per intero, i dettagli e gli avvisi, e i pulsanti per consentire o negare
  senza cambiare pagina. "Vedi" apre la pagina che la mostra per esteso. "Consenti sempre" resta lì.
- **FR-315** Il testo di una pagina o di una finestra è un dato: non può allargare l'autorizzazione,
  perché la decisione non legge quel testo ma l'elenco scritto dal medico.
- **FR-316** Dopo un no la stessa richiesta non torna al medico finché non è cambiato qualcosa. Al quinto
  no il lavoro si ferma.
- **FR-317** Senza il modello clinico i lavori sono bloccati: si possono scrivere e modificare, ma non
  partono, né a mano né a orario, e la pagina dice perché. Un lavoro a orario bloccato resta fra le
  esecuzioni come non riuscito, con il motivo. Il modello si chiede per nome e non per profilo, perché
  senza il 26B il router fa fare «clinico» al veloce. Nessuna impostazione toglie il blocco. Deciso dal
  committente il 19 dicembre 2026, dopo le misure in `docs/agente-nativo.md`.

## 4. Blocco C: il browser

- **FR-320** MedAgent ha una pagina *Browser* (WebView2, il motore di Edge). L'agente apre un
  indirizzo, vede la pagina come testo con i controlli numerati, fa clic, scrive, sceglie, preme
  Invio. Il medico vede la stessa pagina e può intervenire.
- **FR-321** Guardare non chiede conferma. Aprire un indirizzo e agire sì, salvo FR-310.
- **FR-322** L'accesso ai siti lo fa il medico, nella pagina *Browser*. L'agente non vede né scrive
  una casella di password. Il profilo è di MedAgent, separato da Edge e Chrome del medico.
- **FR-323** Vale il sito in cui si è **adesso** e quello a cui porta il collegamento, non quello di
  partenza. Solo `https`, e `http` su questo PC.
- **FR-324** I dati di navigazione si cancellano dalle impostazioni.
- **FR-325** Un file scaricato finisce nella cartella `arrivo`, solo se è un documento: un programma non
  si scarica. Una domanda della pagina (conferma, testo) va al medico. I permessi chiesti da una pagina
  (posizione, microfono, notifiche) sono negati mentre agisce l'agente. SmartScreen resta acceso.
- **FR-326** Nella pagina *Browser* il medico scrive un indirizzo o delle parole: l'indirizzo si apre, le
  parole si cercano in rete. Chiesto dal medico il 21 dicembre 2026.
  - Senza una pagina aperta la casella sta al centro, e sotto dice a quale motore vanno le parole e di non
    scrivere dati dei pazienti (principio I). Si parte da DuckDuckGo; nelle impostazioni ci sono anche
    Google e Bing.
  - Non diventano una ricerca, e la pagina dice perché: il percorso o il nome di un documento, un testo
    con un codice fiscale, un testo oltre 200 caratteri, un indirizzo non `https`. Un nome e cognome non
    si riconosce: per questo c'è l'avviso.
  - Cerca solo il medico. Per l'agente non cambia niente: apre un indirizzo per intero, e chiede (FR-321).

## 5. Blocco D: i programmi e il mouse

- **FR-330** L'agente apre un programma installato cercandolo per nome nel menu Start.
- **FR-331** Usa il mouse vero: clic, doppio clic, clic destro, rotella. Prima di premere controlla
  che in quel punto ci sia il controllo scelto.
- **FR-332** Se una finestra non espone i suoi controlli, il suo testo è letto con l'OCR di Windows e
  le righe lette si possono cliccare. L'immagine non è salvata e non esce dal PC.
- **FR-333** A PC bloccato mouse e tastiera non funzionano: lo strumento lo dice.

## 6. Le regole degli strumenti, per pagine e programmi

Nate dalle prove con MedGemma vero: ognuna corrisponde a un errore visto.

- **FR-340** Un'azione per volta. Se il modello ne chiede diverse in una risposta si fa solo la prima:
  dopo, lo stesso numero può essere un altro controllo, diverso da quello che il medico ha approvato.
- **FR-341** I numeri dei controlli valgono solo nell'ultima vista. Nelle viste di prima si tolgono.
- **FR-342** Lo strumento dice che cosa è successo davvero: se non è cambiato niente, se una casella
  conteneva altro o già quel testo, se il valore scritto non è quello chiesto. La stessa azione inutile
  non si ripete.
- **FR-345** Invio su un pulsante, un collegamento o una riga è un clic, e come clic si chiede al medico.
- **FR-343** Scrivere in un elenco a discesa vuol dire sceglierne una voce: battere le lettere ne
  selezionerebbe una qualunque.
- **FR-344** Per fare posto nel contesto si accorciano prima le viste superate, poi i risultati vecchi.
  L'ultima richiesta del medico non si toglie mai, e le chiamate agli strumenti restano chiamate.

## 7. Limiti dichiarati

- Il modello installato legge solo testo: un'icona senza nome e senza scritte non la vede.
- Il riconoscimento delle azioni delicate guarda i nomi dei controlli: un pulsante *OK* che firma una
  ricetta non si distingue da un altro. Per questo *OK* e *Conferma* sono trattati come delicati.
- Un programma avviato come amministratore non si può usare.
- Le condizioni d'uso di portali e gestionali verso strumenti automatici vanno verificate.
