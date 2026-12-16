# Dal flusso del medico alla scaletta di lavoro

*16 dicembre 2026. Segue [ricerca-iniziale.md](ricerca-iniziale.md) e
[modelli-e-medgemma.md](modelli-e-medgemma.md). I punti marcati **[da verificare]** vengono da
risultati di ricerca non letti alla fonte, oppure sono ipotesi da controllare sul PC del medico.*

## 0. In breve

| Domanda | Risposta |
|---|---|
| Cosa fa davvero il medico? | Due flussi. **A:** legge un documento (dal portale *Continuità della cura* in Chrome, o un PDF/Word arrivato in altro modo) e ne ricopia i dati nei campi di Millewin. **B:** vede una richiesta in Doctolib Pro e prepara la ricetta in Millewin. |
| Il pacchetto di oggi lo aiuta? | Poco: sa leggere un file e commentarlo dal terminale. Non apre il browser, non tocca Millewin, non produce dati da ricopiare. |
| Come conviene costruirlo? | **Il modello legge, gli script navigano, il medico conferma.** Una sola chiamata al modello per documento (1-2 minuti, misurati); la navigazione in Millewin la fanno passi fissi e verificabili, non il modello un clic alla volta. |
| Qual è la prima cosa da fare? | Un **sopralluogo** sul PC del medico con la *sonda* (pronta, in `pacchetto/windows`): dice in due minuti se Millewin si può leggere e scrivere attraverso l'accessibilità di Windows. Da lì dipende tutto il resto. |
| Cosa è già stato fatto? | Il flusso A fino alla tastiera del medico. `medagent estrai` legge un documento in quasi ogni formato e ne produce la **scheda** (paziente, esami, diagnosi, terapie, consigli), con ogni voce ricontrollata sul testo. `medagent finestra` la mostra accanto al documento e, su Windows, batte i valori nel gestionale a ogni pressione di un tasto. Vedi §7. |

## 1. Il flusso che il medico ha mostrato

**Flusso A: da un documento a Millewin.**

1. In Chrome apre il portale regionale *Continuità della cura* (FVG), entra con le sue credenziali,
   cerca il paziente e apre un documento: esami, lettera di dimissione, referto di una visita.
2. Oppure il documento arriva in altro modo e in un altro formato: un PDF, un Word, una scansione.
3. Lo legge, sceglie i dati che contano e li ricopia a mano nella scheda del paziente in Millewin:
   valori degli esami, diagnosi, terapie.

**Flusso B: da Doctolib Pro alla ricetta.**

1. In Doctolib Pro vede cosa chiede il paziente.
2. Cerca lo stesso paziente in Millewin.
3. Prepara la ricetta dei farmaci e la emette.

Il tempo si perde in tre punti: leggere documenti impaginati ogni volta in modo diverso, ricopiare
numeri a mano (lento, e si sbaglia), saltare da un programma all'altro cercando lo stesso paziente.

Quello che **non sappiamo ancora**, e che decide il piano: quali campi di Millewin compila più
spesso, cosa vede esattamente in Doctolib, e soprattutto se le finestre di Millewin si lasciano
leggere e scrivere da un altro programma (§4).

## 2. Cosa c'è e cosa manca

| Serve | Oggi | Manca |
|---|---|---|
| Leggere documenti "di formati sparsi" | ✅ da questa modifica: PDF anche scansionati, Word `.docx` `.doc` `.rtf`, `.odt`, pagine web, immagini, file firmati `.p7m` | L'OCR sbaglia i numeri sulle tabelle (§7); l'OCR su Windows è scritto ma non provato |
| Tirare fuori dal documento i dati da ricopiare | ✅ da questa modifica: `medagent estrai` | Prova su documenti veri (finora solo finti) |
| Essere sicuri che sia il paziente giusto | 🟡 il codice fiscale del documento è cercato e controllato; prima di scrivere il medico deve dichiarare di aver controllato il paziente; se il titolo della finestra del gestionale ha un altro nome, la finestra avvisa | Il confronto automatico con il paziente aperto in Millewin |
| Leggere la pagina aperta in Chrome (portale, Doctolib) | ❌ | Tutto: vedi §4.2 e §4.3 |
| Scrivere nei campi di Millewin | 🟡 da questa modifica, guidato: il medico mette il cursore nel campo, un tasto batte il valore | Che MedAgent trovi i campi da solo: prima va saputo **come** si può fare, vedi §4.1 |
| Preparare una ricetta | ❌ | Tutto, con regole strette: vedi §5 |
| Conferma del medico prima di ogni scrittura | ✅ nella scrittura guidata ogni valore parte da un tasto del medico, che vede prima cosa verrà battuto | La rilettura del campo dopo la scrittura (serve il connettore) |
| Registro di ciò che l'agente ha fatto | ✅ ogni valore battuto: quando, paziente, esame, cosa, in quale programma | |
| Un'interfaccia che non sia il terminale | ✅ `medagent finestra`: cartella sorvegliata, elenco, scheda con il documento accanto; su Windows un'icona sul desktop | Prova con il medico |
| Un modello veloce per i passi operativi | ❌ solo MedGemma 2 (7 token/s) | Con la scelta del §3 serve molto meno di quanto previsto |
| Firewall, verifica "nessuna connessione" | ❌ (proxy finto) | Già in [ricerca-iniziale.md](ricerca-iniziale.md) §7 |

## 3. La scelta di fondo: il modello legge, gli script navigano, il medico conferma

L'idea più ovvia è un agente che "usa il computer": guarda la finestra, decide, clicca, guarda di
nuovo. Con un modello locale su un PC senza scheda grafica non regge, e lo dicono i numeri già
misurati:

- il modello **legge** circa 55 token al secondo e ne **scrive** circa 7;
- descrivere al modello una finestra piena di controlli costa facilmente qualche migliaio di token
  (stima: va misurato con la sonda), cioè circa un minuto solo per "guardare";
- prima di ogni azione MedGemma ragiona per 300-500 token: un altro minuto.

Quindi **un clic costa uno o due minuti**, e un flusso di quindici clic più di venti, con una
possibilità di errore a ogni passo. Leggere un documento intero, invece, costa **una** chiamata da
un minuto e mezzo (§7).

Da qui tre strati, ognuno con il lavoro per cui è adatto:

```
  documento (PDF, Word, scansione, pagina del portale)
        │
        ▼  1. LETTURA        leggi.py: solo codice, nessun modello
     testo
        │
        ▼  2. COMPRENSIONE   una chiamata al modello, poi il controllo sul testo: solo codice
     SCHEDA (JSON): paziente, codice fiscale, esami, diagnosi, terapie, consigli,
                    e per ogni voce: ritrovata nel documento? sì / da controllare / no
        │
        ▼  il medico rilegge e conferma
        │
        ▼  3. AZIONE         connettori: passi fissi per una schermata di Millewin, solo codice
     Millewin
```

- **Il modello fa una cosa sola**: capire un documento scritto ogni volta in modo diverso. È il
  lavoro in cui un programma tradizionale fallisce e un modello linguistico riesce.
- **La navigazione è codice**: "apri gli accertamenti, vai al campo, scrivi il valore" è sempre
  uguale. Un *connettore* è un piccolo script per una schermata: sa come arrivarci, quali campi ha,
  prende i valori dalla scheda. Dura secondi, si può provare, e fa sempre la stessa cosa.
- **Il medico conferma**: vede cosa verrà scritto e dove, prima che succeda.

La *scheda* è il punto di incontro: tutto quello che legge (file, portale, Doctolib) la produce,
tutto quello che scrive (Millewin oggi, un altro gestionale domani) la consuma.

L'agente goose resta per le domande libere ("riassumimi questa lettera") e, più avanti, per mettere
in fila i passi. Non è lui a cliccare.

Questa scelta aiuta anche sul piano regolatorio: passi fissi si descrivono, si provano e si
registrano; un agente che improvvisa no.

## 4. Le tre incognite, e come si sciolgono

### 4.1 Millewin: come ci si scrive

Sulle tecnologie interne di Millewin la ricerca sul web non ha dato niente di affidabile. Quello che
si trova: è la cartella clinica di Millennium (gruppo Dedalus) per i medici di medicina generale;
esistono moduli regionali che la collegano ai sistemi sanitari (un capitolato della Regione Marche
parla di "AddOn FSE" per profilo sanitario sintetico e referti); esistono integrazioni di terzi
(MilleGPG estrae i dati della cartella; NetDesk di Netmedica dichiara procedure di importazione per
Millewin); Millennium ha un'app, Millebook, con cui il paziente chiede le ricette al medico.
**[tutto da verificare alla fonte]**

Le strade possibili, dalla più solida alla più fragile:

| Strada | Come | Pro | Contro |
|---|---|---|---|
| **a. Canale ufficiale** | Una funzione di importazione, un modulo, un'interfaccia per partner del produttore | L'unica che il produttore sostiene e che regge agli aggiornamenti | Va chiesta: può non esistere o costare |
| **b. Accessibilità di Windows** | UI Automation: i campi hanno un nome e un valore che si legge e si scrive | Precisa, verificabile (si rilegge il campo dopo averlo scritto) | Funziona solo se Millewin espone i suoi controlli: **è quello che misura la sonda** |
| **c. Tastiera** | Sequenze fisse di tasti e tabulazioni nel campo che ha il cursore | Funziona con qualunque programma, anche vecchio | Cieca: se la finestra non è quella attesa scrive nel posto sbagliato. Va unita a un controllo (titolo della finestra, immagine) |
| **d. Immagine dello schermo** | Si legge lo schermo con l'OCR o con un modello che vede | Ultima risorsa quando b non mostra niente | Lenta e imprecisa |

Da **non** fare: scrivere direttamente nel database di Millewin. Si salta ogni controllo del
programma su una cartella clinica che ha valore legale, e si perde l'assistenza del produttore.

**La sonda** (`pacchetto/windows/SONDA.bat`) scioglie il dubbio tra b, c e d. Si lancia con un doppio
clic, si clicca sulla finestra da esaminare, e salva un file di testo con: il programma e la sua
versione, l'ambiente con cui è scritto (riconosciuto dalle classi delle finestre), l'elenco dei
controlli con nome, tipo e se sono scrivibili, e un giudizio: *leggibile*, *parziale*, *opaca*. Non
modifica niente, non usa la rete, e maschera i testi (lettere in `x`, cifre in `9`) lasciando in
chiaro solo i nomi di pulsanti, menu e le etichette. Istruzioni in
[installazione.md](installazione.md#la-sonda).

### 4.2 Il portale Continuità della cura

- Il medico entra con le sue credenziali. MedAgent **non deve mai** conoscerle né entrare da solo.
- Il portale cambia: una notizia di Fimmg riferisce che la voce "referti" è stata tolta dal menu
  del sistema per i medici di famiglia, con una protesta del sindacato; nei risultati letti non c'è
  la data né l'esito. **[da verificare con il medico: cosa vede oggi]** Automatizzare i clic su un
  portale che cambia è il lavoro più fragile di tutto il progetto.
- Le condizioni d'uso del portale rispetto a strumenti automatici vanno chieste a chi lo gestisce.

Per questo il portale si affronta in due tempi:

1. **Senza toccare il browser.** Il medico salva o stampa in PDF il documento che sta guardando, in
   una cartella che MedAgent sorveglia. Da lì parte `estrai`. Costa un clic al medico e non dipende
   da come è fatto il portale.
2. **"Leggi la scheda che ho davanti."** Un pulsante nel browser che passa a MedAgent il testo della
   pagina aperta, e solo quella, quando il medico lo preme. Due modi: una piccola estensione con il
   permesso sulla sola scheda attiva, oppure il collegamento di Chrome per gli agenti
   (`chrome-devtools-mcp --autoConnect`, da Chrome 144), che però dà accesso a **tutto** il profilo
   del browser, comprese le altre schede e i cookie: troppo per questo uso. **[da verificare]**

### 4.3 Doctolib Pro

- Va visto cosa mostra davvero al medico: un messaggio libero del paziente, una richiesta
  strutturata con il nome del farmaco, o solo un appuntamento.
- Le condizioni d'uso: quelle dei servizi gratuiti (novembre 2022) mettono a carico dell'utente le
  conseguenze di integrazioni con programmi di terzi non fatte da Doctolib. Vanno lette quelle del
  contratto del medico. **[da verificare]**
- Non risulta un'integrazione ufficiale tra Doctolib e Millewin. Vale la pena chiederla a Doctolib.
- Come per il portale: prima "leggi la scheda che ho davanti", mai un robot che gira da solo.

## 5. Le regole di sicurezza

Scrivere in una cartella clinica e preparare una ricetta non sono azioni come le altre. Queste regole
valgono per ogni tappa:

1. **Il paziente giusto.** Il codice fiscale del documento deve essere quello del paziente aperto in
   Millewin. Se non coincide, o se uno dei due manca, il connettore si ferma. È l'errore più grave
   che il sistema può fare, e va escluso con un controllo, non con l'attenzione.
2. **Niente scritture senza anteprima.** Il medico vede ogni valore e il campo in cui finirà. Dopo
   la scrittura il connettore rilegge il campo e confronta.
3. **Le ricette le emette il medico.** MedAgent può arrivare alla ricetta compilata; il pulsante che
   la emette lo preme il medico. E può riproporre solo farmaci **già** nella terapia continuativa del
   paziente in Millewin: mai un farmaco nuovo preso da un documento o da un messaggio.
4. **Le terapie non si ricopiano da sole.** In una lettera di dimissione "Metformina: SOSPESA" sta
   nell'elenco delle terapie, e "aumentare amlodipina a 10 mg" è una proposta dello specialista. La
   scheda segna i farmaci sospesi, ma non distingue ancora una terapia in corso da una modifica
   proposta: decide il medico, voce per voce.
5. **Dei numeri letti con l'OCR non ci si fida.** Nella prova su una tabella scansionata l'OCR ha
   letto `112` al posto di `11,2` e `231` al posto di `2,31` (§7). La scheda li ha segnalati perché
   erano lontanissimi dall'intervallo, ma un errore più piccolo passerebbe.
6. **Un registro.** Ogni scrittura: quando, quale paziente, quale campo, quale valore, da quale
   documento, confermata da chi.
7. **Trascrivere, non consigliare.** La scheda riporta quello che c'è scritto; "fuori intervallo" è
   il confronto tra due numeri del documento. Suggerire diagnosi o terapie è un'altra cosa, da
   dispositivo medico ([ricerca-iniziale.md](ricerca-iniziale.md) §8). Il parere regolatorio resta
   da chiedere prima di dare il programma a un medico per l'uso reale.

## 6. La scaletta

Ogni tappa è utile da sola: se una successiva si rivela impossibile, quelle prima restano.

| Tappa | Cosa | Finita quando | Stato |
|---|---|---|---|
| **0. Sopralluogo** | La sonda su Millewin (scheda del paziente, accertamenti, terapie, ricetta) e su Chrome (portale, Doctolib). Un'ora a guardare il medico lavorare: quali campi compila, in che ordine, con quali tasti. Cinque documenti veri per tipo, anonimizzati. Le domande ai fornitori (§8). | Sappiamo quale strada del §4.1 è praticabile e quali sono i dieci campi più compilati | Sonda pronta, **da lanciare** |
| **1. Dal documento alla scheda** | `medagent estrai`: tutti i formati, la scheda, il controllo sul testo. | Su venti documenti veri il medico trova la scheda giusta, o segnalata dove non lo è | **Fatto sui documenti finti** (§7); da provare su documenti veri e su Windows |
| **2. Dalla scheda a Millewin, con il medico che guida** | Una finestra al posto del terminale: la cartella sorvegliata, le schede in attesa, il documento accanto. *Scrittura guidata*: il medico mette il cursore nel campo e un tasto batte il valore successivo della scheda. Non dipende dall'accessibilità, funziona su qualunque programma. | Il medico ricopia un referto di venti esami in meno tempo che a mano, senza errori | **Fatto** (§7); la battitura è provata sotto Wine, **non su Windows vero né in Millewin** |
| **3. Il connettore per Millewin** | Un connettore per schermata, a partire dagli accertamenti. Controllo del paziente, anteprima, scrittura, rilettura, registro. Per le strade b o c, secondo la sonda. | Venti referti scritti in un Millewin di prova senza un campo sbagliato | Dipende dalla tappa 0 |
| **4. Leggere dal browser** | "Leggi la scheda che ho davanti" per il portale e per Doctolib, in sola lettura. | Il medico non deve più salvare il PDF a mano | Dipende dalle risposte sulle condizioni d'uso |
| **5. Le ricette** | Dalla richiesta in Doctolib alla ricetta pronta in Millewin, con le regole del §5. | Dieci rinnovi preparati, ognuno emesso dal medico dopo averlo riletto | Dipende dalle tappe 3 e 4 |
| **6. Da prova a prodotto** | Installazione senza terminale, firewall, registro, modello veloce per i passi che lo richiedono, DPIA, parere regolatorio. | Un medico lo installa e lo usa senza di noi | Dopo |

Perché in quest'ordine: la tappa 2 dà al medico un risparmio di tempo vero senza aspettare né la
sonda né i fornitori, e ci fa vedere quali campi contano prima di scrivere i connettori.

## 7. Cosa è stato fatto in questa modifica

**Lettura** (`pacchetto/leggi.py`, un solo lettore per Linux, macOS e Windows). Il formato si
riconosce dal contenuto, non dal nome del file. Le tabelle di Word escono una riga per riga, con le
celle vuote al loro posto: è quello che tiene insieme nome, valore e unità di un esame.

| Formato | Come | Provato |
|---|---|---|
| PDF con testo | `pdftotext` se c'è, altrimenti `pypdf` | sì |
| PDF scansionato, immagini | OCR: `tesseract` (Linux, macOS), OCR di sistema (Windows) | tesseract sì; **Windows no** |
| Word `.docx`, OpenDocument `.odt` | lettura dell'XML, con intestazioni e piè di pagina | sì |
| Word `.doc` (97-2003) | lettore proprio, senza programmi esterni | sì, su file scritti da LibreOffice; **non su file scritti da Word** |
| `.rtf` | lettore proprio | sì, su file di LibreOffice |
| `.p7m` (firma digitale) | estrae il documento dalla busta; **non verifica la firma** | sì, due varianti di codifica |
| Pagine web `.html`, XML e CDA2 | testo senza marcatura; del CDA2 anche codice fiscale e data di nascita | sì, su un esempio scritto a mano; **non su un CDA2 vero** |

**Scheda** (`medagent estrai FILE`, `pacchetto/estrai` e `pacchetto/scheda.py`). Il modello
trascrive il documento in un formato a righe; poi, senza modello:

- ogni esame è cercato nel testo: il valore deve essere il primo numero dopo il nome di
  quell'esame. Esito: *ok*, *da controllare* (il valore c'è, ma accanto a un altro nome), *no* (quel
  valore nel documento non esiste);
- diagnosi, farmaci e consigli devono essere copiati dal documento; se sono riscritti o contengono
  parole che nel documento non ci sono, è segnalato;
- il codice fiscale non lo trascrive il modello: si cerca nel testo, si controlla il suo carattere
  di controllo e si confronta la data di nascita che contiene con quella trascritta;
- "fuori intervallo" si calcola dal valore e dall'intervallo scritti nel documento;
- con `--json` la scheda si salva nel formato che useranno i connettori.

Il controllo trova le voci **inventate o scambiate**. Non trova quelle **saltate** né gli errori
dell'OCR, perché in quel caso è il testo di partenza a essere sbagliato.

Misure sul server di prova (4 core, senza scheda grafica, MedGemma 2 E4B), documenti finti:

| Documento | Tempo | Risultato |
|---|---|---|
| Esami di laboratorio, testo, 22 esami | 1 min 59 s | 22 su 22 corretti e ritrovati |
| Esami in una tabella Word, 13 esami | 1 min 26 s | 13 su 13 |
| Gli stessi in PDF | 1 min 20 s | 13 su 13 |
| Lettera di dimissione firmata `.p7m` | 1 min 32 s | 8 misure, 4 diagnosi, 8 farmaci (uno segnato sospeso), 3 consigli: tutti corretti |
| Referto di visita, pagina web | 27 s | 2 misure, diagnosi, terapia, controllo: corretti |
| Lettera ed esami in un solo file, trascritti in due parti | 3 min 14 s | 45 voci su 45 |
| Gli esami scansionati (OCR) | 1 min 15 s | 11 su 13: due valori sbagliati dall'OCR, entrambi segnalati; unità di misura rovinate |

Sono pochi documenti, finti e puliti: dicono che la strada funziona, non quanto sbaglia sui
documenti veri. Quella misura è il criterio di uscita della tappa 1.

**Finestra** (`medagent finestra`: `finestra.py`, `coda.py`, `tastiera.py`, `pagina/`). La tappa 2.

- Un servizio su `127.0.0.1` e una pagina nel browser, senza niente preso dalla rete. La cartella
  di arrivo è sorvegliata: un documento salvato lì entra in coda quando ha smesso di cambiare, e il
  modello li trascrive uno alla volta. Se il modello è spento, la finestra lo accende.
- La scheda si rilegge con il documento originale accanto (PDF e immagini) o con il testo letto,
  dove passando su una voce si evidenzia la riga da cui viene. I risultati si correggono
  scrivendoci sopra. Le voci dubbie partono non spuntate.
- Pulsanti Copia per un valore, per gli esami scelti, per diagnosi, terapie e consigli.
- **Scrittura guidata** (Windows): un tasto globale batte il valore successivo nel campo che ha il
  cursore. Parte solo dopo il controllo del paziente dichiarato dal medico; si lega al primo
  programma in cui scrive e si rifiuta negli altri; avvisa se il titolo della finestra ha il nome
  di un altro paziente; registra ogni valore battuto. Cosa battere per ogni esame (il risultato,
  poi Tab o Invio, o anche il nome) è un modello che si sceglie: è il seme dei connettori della
  tappa 3.
- Un documento arrivato da fuori non può comandare la pagina: il suo testo entra sempre come
  testo, e una pagina web salvata non viene mai mostrata come pagina.

Come è stata provata:

| Cosa | Come | Esito |
|---|---|---|
| Coda, servizio, regole della scrittura | 35 prove automatiche, con un modello e una tastiera finti | tutte riuscite |
| La pagina | 35 controlli in un browser vero (Chromium), dall'elenco alla scrittura, compreso un documento con dentro del codice | tutti riusciti |
| Il giro intero con MedGemma | `medagent finestra` da spento, tre documenti nella cartella di arrivo | modello acceso dalla finestra, tre schede in 73, 72 e 81 secondi; nella scansione i due valori letti male dall'OCR segnati e non spuntati |
| La battitura in Windows | il Python di Windows sotto Wine: una finestra con un campo, valori con virgole, accenti, Tab, Invio, frecce | 15 prove su 15 |
| Il servizio su Windows | lo stesso, sotto Wine, con il modello vero | tasti registrati, scheda prodotta, "Fatto" e spegnimento a posto |

Cosa **non** è provato: un PC Windows vero. Sotto Wine la pressione del tasto globale si può solo
simulare (Wine va in crash se la si inietta), e Wine non è Windows: come Millewin accetta i
caratteri battuti, se Ctrl+Alt+V è libero, se Windows lascia scrivere in un programma avviato come
amministratore, lo dirà solo la prova sul PC del medico. `pacchetto/prove/prova_windows.py` è fatta
per questo: gira in pochi secondi e dice cosa non va.

**Sonda** (`pacchetto/windows/sonda.ps1`). Vedi §4.1. Qui se ne è potuta controllare solo la
sintassi e la mascheratura dei testi: la lettura delle finestre gira solo su Windows.

**Prove**: `pacchetto/prove/prova.py` (35 prove su lettura e scheda) e
`pacchetto/prove/prova_finestra.py` (35 sulla finestra), senza modello, con i documenti finti di
`pacchetto/prove/documenti`.

## 8. Domande da portare al prossimo incontro

Al medico:

1. Quali sono i campi di Millewin che compili più spesso da un documento? In che ordine, con quali tasti?
2. Gli esami li scrivi uno per uno negli accertamenti, o alleghi il PDF e scrivi solo quelli che contano?
3. Oggi dal portale cosa riesci ad aprire? I documenti si possono salvare in PDF?
4. In Doctolib il paziente come chiede la ricetta: un messaggio libero o una richiesta con il nome del farmaco?
5. Perché Doctolib e non l'app del produttore di Millewin per le richieste di ricetta?
6. Millewin gira solo sul tuo PC o c'è un server dello studio? Quale versione?
7. Puoi creare in Millewin un paziente di prova, per lanciare la sonda in chiaro e provare le scritture?
8. Quando inserisci un esame, con quale tasto passi al campo dopo: Tab, Invio, freccia giù? Serve a
   scegliere cosa batte la scrittura guidata.
9. In Millewin Ctrl+Alt+V, Ctrl+Alt+S e Ctrl+Alt+Z fanno già qualcosa?

A Millennium: esiste un modo previsto per far entrare in Millewin dati strutturati da un altro
programma (importazione di esami, interfaccia per partner)? A quali condizioni?

A Doctolib e a chi gestisce il portale regionale: cosa dicono le condizioni d'uso di uno strumento
che legge, sul PC del medico e su sua richiesta, la pagina che lui sta guardando?

## Fonti

Risultati di ricerca, non letti alla fonte:

- Portale: [Fimmg, "Referti sanitari inaccessibili"](https://fimmg.org/it/News/d/600/art/5305-referti-sanitari-inaccessibili-il-garante-a-non-c-entriamoa/)
- Millewin: [SIMG 2011, MilleGPG](https://www.simg.it/Riviste/rivista_simg/2011/03_2011/7.pdf),
  [capitolato Regione Marche 2022](https://bandi.regione.marche.it/Allegati/6133%5CCAPITOLATO%20TECNICO_MMG_v18%2010%202022.pdf),
  [NetDesk di Netmedica](https://www.netmedicaitalia.it/it/netdesk/),
  [Millebook Paziente](https://apps.apple.com/it/app/id6470185553)
- Doctolib: [condizioni d'uso dei servizi gratuiti, novembre 2022](https://media.doctolib.com/image/upload/v1668010752/legal/ITA-Freemium-CU-Nov22.docx.pdf)
- Chrome: [collegare un agente al proprio browser](https://developer.chrome.com/docs/devtools/agents/use-cases/auto-connect)

Misure e prove: fatte in questo ambiente il 16 dicembre 2026, con i comandi del pacchetto.
