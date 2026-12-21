# Hardware diverso, motori diversi

*17 dicembre 2026. Segue [modelli-e-medgemma.md](modelli-e-medgemma.md). La ricerca che sta dietro,
con le fonti, è in [ricerca-motori-hardware.md](ricerca-motori-hardware.md).*

Fino a ieri MedAgent aveva un solo modo di far girare i modelli: il nostro motore (il fork di
Colibri), sul processore. L'installatore guardava due cose, la RAM e le istruzioni AVX2, e una
scheda video, se c'era, restava spenta. Funziona su un Ryzen recente con 64 GB; ma i PC dei medici
vanno dal portatile da 8 GB al fisso con una scheda da gioco, e su ognuno il modo giusto è un altro.

Ora MedAgent guarda com'è fatto il PC, propone i modi in cui ogni modello può girarci, li prova e
tiene il più veloce tra quelli che rispondono giusto. I motori sono due, dietro lo stesso indirizzo.

```
hardware.py        piano.py                 misura.py                  router.py
la scansione  -->  i modi possibili    -->  li prova sul PC vero  -->  accende il modello nel primo
del PC             per ogni modello         e scrive piano.json        modo che parte; se non parte,
                   (stime)                  (misure)                   il successivo
                                                 |
                              motori.py: il nostro motore (processore)
                                         llama.cpp (scheda video: CUDA, Vulkan, Metal)
```

## Cosa dice la ricerca, in dieci righe

- **A ogni token il modello rilegge qualche gigabyte di pesi** (3,3 GB l'E4B, circa 3,8 il 26B): la
  velocità la decide la memoria da cui li legge. Sul processore è la RAM, e un solo modulo di RAM
  invece di due la dimezza. Leggere il prompt, invece, è calcolo: è lì che i PC vecchi fanno aspettare.
- **Una scheda dedicata cambia tutto.** L'E4B sta per intero su una scheda da 6 GB: misure di altri
  danno 80-95 token/s in scrittura e migliaia in lettura, contro i nostri 6-7 e 55 sul Ryzen.
- **Per il 26B su una scheda piccola va sulla scheda prima la parte densa** (attenzione, MLP denso:
  2,9 GB letti a ogni token), e gli esperti restano in RAM; poi, con la memoria che avanza, gli
  esperti più usati. È il caso "esperti caricati in parte", e llama.cpp lo fa da ottobre 2026 con
  una cache degli esperti sulla scheda. Le misure pubblicate stanno tra 20 e 47 token/s su 8 GB,
  ma sono poche, nessuna su Windows e nessuna con i nostri file.
- **Una scheda integrata usa la stessa RAM del processore**: legge il prompt da 3 a 7 volte più in
  fretta, scrive più o meno uguale. Vale la prova solo con quelle recenti (Radeon dalla 680M, Arc dei
  Core Ultra); le Intel UHD e Iris Xe con Vulkan vanno come il processore o peggio.
- **Le NPU oggi non servono**: ogni produttore vuole il suo formato, MedGemma 2 non esiste in
  nessuno, e la velocità è quella della scheda integrata dello stesso PC.
- **Sui Mac** la memoria unificata fa da scheda video: llama.cpp con Metal, stesso file.
- **Il 26B con 16 GB di RAM** gira solo leggendo gli esperti dal disco, e solo da un NVMe: è il
  mestiere del nostro motore (1,8-3,3 token/s misurati).
- **Sotto il Q4 la qualità cade** (per MedGemma 2 la divergenza triplica al Q3): la quantizzazione
  non è la leva per i PC lenti. Sopra, l'E4B in Q5 divide per quattro la divergenza: una miglioria
  possibile sulle schede da 8 GB.
- **Prevedere serve a scartare, misurare a scegliere.** Le formule sbagliano proprio dove si deve
  decidere (di 2,6 volte su un modello a esperti, nello strumento più usato). Tutti i programmi
  maturi provano sul PC vero.
- **Il secondo motore è llama.cpp** perché è l'unico che oggi fa girare i nostri due modelli, con
  gli stessi file GGUF, su tutte le famiglie di schede e su Windows.

## I due motori

| | Il nostro (fork di Colibri, `gemma4`) | llama.cpp (`llama-server`) |
|---|---|---|
| Dove gira | processore (AVX2, o x86-64 di base; NEON sui Mac) | processore e schede: CUDA (NVIDIA), Vulkan (tutte), Metal (Mac) |
| Il 26B con poca RAM | gli esperti che non stanno in RAM letti dal disco, con una cache per strato | con una scheda NVIDIA: gli esperti letti dal disco con letture dirette e i più usati tenuti sulla scheda (da misurare) |
| Solo suo | lo stato del turno di sistema salvato su disco (una sessione nuova non rilegge 1.200 token), la squadra di thread scelta misurando, lo stop di un turno in loop | la cache degli esperti sulla scheda, la ripartizione automatica tra scheda e RAM dalla memoria libera |
| Uguale | API OpenAI, template di Gemma 4, strumenti, ragionamento in un campo a parte, tetto al ragionamento (256 token il veloce, 512 il clinico) | |

**Misurato qui**, sul server di prova (Xeon a 4 core con AVX-512, 15 GB, nessuna scheda), stessa
richiesta e stessi pesi (E4B UD-Q4_K_XL), con `medagent misura`:

| Motore | Legge il prompt | Scrive | Un referto tipico (900 letti, 300 scritti) |
|---|---|---|---|
| Il nostro | 63-66 token/s | 6,6-7,4 token/s | 55-60 s |
| llama.cpp v1.2.0 sul processore | 117-120 token/s | 5,2-5,8 token/s | 60-66 s |

Sul processore il nostro motore resta davanti dove conta (scrive il 30% più in fretta), llama.cpp
legge il prompt quasi due volte più in fretta. Per questo il nostro motore non si sostituisce: gli
si affianca llama.cpp dove c'è una memoria più veloce da usare. È una richiesta sola, su una
macchina sola: il 26B e un processore con solo AVX2 sono da rifare.

Con lo stesso prompt e gli stessi strumenti i due motori contano gli stessi token (134 e 195), fanno
la stessa chiamata (`shell`, `cat referto.txt`) e danno la stessa risposta: il template e il
formato delle chiamate coincidono, almeno per l'E4B.

### Misurato su un PC vero con una scheda (19 dicembre)

Ryzen 7 5800X3D (8 core), 64 GB di DDR4 in quattro moduli a 2400 MHz, RTX 4080 da 16 GB (14,8
liberi), SSD NVMe, Windows 11, driver NVIDIA 610.88, llama.cpp v1.2.0 con CUDA 13.5 e con Vulkan.
Con `medagent misura`, stessi file UD-Q4_K_XL, tutti i modi nello stesso giro:

| Modello | Modo | Legge il prompt | Scrive | Accensione | Un referto tipico |
|---|---|---|---|---|---|
| E4B | llama.cpp con CUDA, tutto sulla scheda | 3.478 token/s | **127,0 token/s** | 5,6 s | **2,6 s** |
| E4B | llama.cpp con Vulkan, tutto sulla scheda | 3.468 | 117,4 | 6,7 s | 2,8 s |
| E4B | il nostro motore, sul processore | 72,8 | 6,45 | 5,1 s | 58,9 s |
| 26B | llama.cpp con CUDA, **cache degli esperti**: sulla scheda la parte densa e una cache di 9,6 GB, tutti gli esperti in RAM | 674 | **105,7** | 11,0 s | **4,2 s** |
| 26B | llama.cpp con CUDA, ripartizione fissa: sulla scheda la parte densa e circa 11 GB di esperti su 14,5 | 730 | 73,5 | 11,9 s | 5,3 s |
| 26B | llama.cpp con Vulkan, ripartizione fissa | 721 | 67,4 | 14,5 s | 5,7 s |
| 26B | il nostro motore, sul processore, tutti gli esperti in RAM | 42,4 | 5,66 | 4,0 s | 74,2 s |

E la stessa scheda **come se avesse solo 8 GB liberi** (`medagent misura --scheda-gb 8`: llama.cpp
lascia libero il resto). Il calcolo resta quello di una RTX 4080, quindi non è la misura di una
scheda da 8 GB vera: dice quanto conta dove stanno gli esperti.

| Modello | Modo | Legge il prompt | Scrive | Un referto tipico |
|---|---|---|---|---|
| E4B | llama.cpp con CUDA, tutto sulla scheda | 2.943 token/s | 126,8 token/s | 2,7 s |
| 26B | llama.cpp con CUDA, **cache degli esperti** di 2,8 GB, tutti gli esperti in RAM | 619 | **66,2** | **6,0 s** |
| 26B | llama.cpp con CUDA, ripartizione fissa: circa 4 GB di esperti su 14,5 sulla scheda | 223 | 28,4 | 14,6 s |
| 26B | llama.cpp con Vulkan, ripartizione fissa | 204 | 24,6 | 16,6 s |
| 26B | il nostro motore, sul processore | 42,9 | 5,65 | 74,1 s |

Cosa dice:

- **Sulla scheda l'E4B fa un referto in 2,6 secondi invece che in un minuto**: scrive 20 volte più
  in fretta e legge il prompt 50 volte più in fretta. La lettura, che sul processore era l'attesa
  prima di ogni risposta, sparisce.
- **Caricare sulla scheda solo gli esperti più usati rende, e molto.** È la via che si cercava per
  le schede piccole. Con 8 GB la cache fa scrivere il 26B a 66 token/s contro i 28 della
  ripartizione fissa (2,3 volte), e legge il prompt quasi tre volte più in fretta; anche con tutta
  la scheda la cache batte la ripartizione fissa, 106 contro 73. Con una cache di 2,8 GB, un
  quinto degli esperti, il 26B scrive poco meno che con tre quarti degli esperti messi sulla
  scheda a strati interi (66 contro 73): è ciò che ci si aspetta se pochi esperti fanno la gran
  parte del lavoro, come dice la ricerca. Per il 26B con questa cache e llama.cpp non avevamo
  trovato nessuna misura pubblicata.
- **Il 26B sulla scheda è più veloce dell'E4B sul processore di 16 volte** (106 contro 6,5 token/s
  in scrittura). Su questo PC il modello clinico supera di molto quello che era il modello
  "veloce": la divisione dei compiti tra i due, pensata per il processore, qui si può ripensare.
- **Vulkan sta tra l'8 e il 16% sotto CUDA** in scrittura sulla stessa scheda, a parità di
  ripartizione, nei due giri: una buona riserva, e una buona notizia per le schede AMD e Intel,
  che hanno solo quello. La cache degli esperti però è provata solo con CUDA.
- **Sul processore il 26B con il nostro motore scrive a 5,66 token/s** con tutti gli esperti in RAM
  (4,5-4,6 nelle misure del 17 dicembre), poco meno dell'E4B.
- **La lettura sopra il migliaio di token al secondo si misura male**: 768 token si leggono in un
  quinto di secondo, e tra un giro e l'altro l'E4B ha dato 6.822, 3.478 e 2.943 token/s. Non
  cambia la scelta (il tempo di un referto è quasi tutto scrittura), ma quelle cifre valgono come
  ordine di grandezza. Da questo giro la misura scalda la scheda con un prompt lungo prima di
  cronometrare, per togliere ciò che si paga una volta sola.
- **La RAM di questo PC lavora a 2400 MHz**: con moduli da 3200 o 3600 e il loro profilo (XMP o
  DOCP) attivato nel BIOS, il processore leggerebbe i pesi più in fretta. Conta per tutto ciò che
  passa dalla RAM: i modelli sul processore e gli esperti del 26B che restano fuori dalla scheda.
  La scansione ora lo dice, quando i moduli dichiarano una velocità più alta di quella a cui lavorano.

Nel primo giro di quel giorno due modi non erano stati misurati, per due difetti nostri:

- **La cache degli esperti non era partita**: le passavamo `--moe-cache-fit`, un'opzione che la
  build fissata (v1.2.0, del 16 dicembre) non ha: è del giorno dopo, e l'avevamo letta dai sorgenti
  più recenti. Ora la misura della cache la dà il piano (`--cpu-moe --moe-cache-mib`), e una prova
  controlla sul programma vero, su Linux, Windows e macOS, ogni opzione che gli passiamo.
- **Il nostro motore con il 26B "non aveva scritto niente"**: con la richiesta della misura il 26B
  apre prima un breve ragionamento (due token), e la richiesta di riscaldamento, di quattro token
  in tutto, finiva prima che scrivesse qualcosa di visibile; la misura lo prendeva per un errore.

Il registro del modo che non partiva era stato sovrascritto dalla prova successiva: ora ogni prova
tiene il suo (`log/misura-MODELLO-MODO.log`) e di un modo che non parte si vedono subito le ultime righe.

### llama.cpp: quale, e come lo lanciamo

- **La build è fissata**: b13368, cioè la versione etichettata **v1.2.0 del 16 dicembre 2026**.
  `motori.py` la scarica dalle pubblicazioni di llama.cpp su GitHub con l'impronta SHA-256 di ogni
  pacchetto: un file diverso da quello provato non si installa. Aggiornare la build vuol dire
  cambiare quelle righe e rifare le misure.
- **Si scarica solo ciò che serve al PC**: Vulkan (31 MB) per le schede AMD e Intel; CUDA per le
  NVIDIA (CUDA 13.5 dalle RTX 20 / GTX 16 con driver 580 o più recente, altrimenti CUDA 12.4:
  circa 650-780 MB con le librerie di NVIDIA) più Vulkan come riserva; Metal sui Mac (18 MB).
  Niente, se non c'è una scheda che valga la prova.
- **Dalla cartella si tolgono i programmi di rete** di llama.cpp (il tunnel `llama-connect`, il
  calcolo distribuito `rpc`): a MedAgent non servono.
- **Gli argomenti correggono i default, sbagliati per il PC di un medico.** `llama-server` ascolta
  solo su 127.0.0.1, senza pagina di chat (`--no-ui`), senza l'elenco delle conversazioni in corso
  (`--no-slots`), senza rete (`--offline`), con una **chiave generata a ogni accensione** che
  conosce solo il router: senza chiave llama-server stesso avverte che una pagina web aperta nel
  browser potrebbe interrogarlo. Il contesto è fisso (`-c`: altrimenti llama.cpp lo riduce da sé,
  in silenzio, per far stare il modello sulla scheda), una conversazione alla volta (`-np 1`), la
  cache dei prompt in RAM da 8 GB a 512 MB, i thread pari ai core veloci, il ragionamento come nel
  nostro motore (`--reasoning off` e lo stesso tetto in token).
- **Quanti strati ed esperti vanno sulla scheda lo decide llama.cpp** a ogni accensione, dalla
  memoria libera in quel momento (`--fit`): non ricalcoliamo noi ciò che lui misura meglio. Fa
  eccezione la **cache degli esperti**: la v1.2.0 non ha ancora l'opzione che la dimensiona da sé,
  quindi la misura la dà il piano (la scheda libera, meno la parte densa, meno un margine di 1,5
  GB) e il router la stringe se all'accensione sulla scheda c'è già un altro modello o un altro
  programma. Con abbastanza RAM libera gli esperti stanno in memoria bloccata (`--load-mode none`),
  la via che llama.cpp indica come la più veloce con CUDA.
- **Su Windows vuole le librerie Visual C++ di Microsoft**, che i suoi pacchetti non portano. Quasi
  tutti i PC le hanno già; se mancano, `medagent motore` lo dice e indica da dove installarle.

## La scansione: `medagent hardware`

`hardware.py` legge, senza diritti di amministratore, senza rete e senza toccare niente:

| Cosa | Come | Perché conta |
|---|---|---|
| Processore: istruzioni, core veloci e lenti | Windows: registro e API di sistema; Linux: `/proc`, `/sys`; macOS: `sysctl` | AVX2 sceglie il motore; sui processori ibridi i thread vanno sui core veloci |
| RAM: totale, libera, moduli e canali | Windows: API e, per i moduli, PowerShell (`hardware.ps1`) | un modulo solo dimezza la velocità sul processore |
| Banda della RAM, misurata (`--misura`, 2 secondi) | più thread copiano blocchi più grandi della cache | stima la scrittura sul processore prima di scaricare un modello |
| Schede video: nome, tipo, memoria propria e condivisa, driver | Windows: DXGI in un processo a parte, registro, `nvidia-smi`; Linux: `/sys/class/drm`, `nvidia-smi`; macOS: `system_profiler` | la memoria vera (l'inventario di Windows si ferma a 4 GB), dedicata o integrata, e se il driver regge CUDA |
| NPU | Windows: PowerShell; Linux: i driver caricati | per dirlo: oggi non si usa |
| Disco dei modelli: spazio, tipo (NVMe, SSD, a piatti) | Windows: una domanda al volume; Linux: `/sys/block`; macOS: `diskutil` | il 26B con poca RAM vive di letture dal disco |
| Alimentazione | API di sistema | a batteria i modelli vanno più piano |

Ogni lettura è divisa in una sonda che interroga il sistema e una funzione pura che interpreta la
risposta: le seconde sono quelle delle prove, con le risposte di PC diversi. Una sonda che non
riesce lascia vuota la sua voce e una nota, senza fermare le altre.

## Il piano

`piano.py` traduce la scansione nei modi possibili, dal più promettente al più sicuro. Tre esempi
(i PC sono finti, le regole sono quelle vere):

#### PC da ufficio, 16 GB, solo scheda integrata Intel

```
MedGemma 2 E4B (profilo veloce)
  1. sul processore con il nostro motore
     colibri-cpu: RAM 4 GB; stima: scrive 2,9-5,1 token/s
MedGemma 2 26B-A4B (profilo clinico)
  1. sul processore con il nostro motore: 32 esperti per strato su 128 in RAM, gli altri letti dal disco quando servono
     colibri-cpu: RAM 6,9 GB; stima: scrive 1,3-2,9 token/s
Basta il nostro motore: su questo PC llama.cpp non porterebbe niente.
Nota: la scheda integrata di questo PC con i modelli non va più veloce del processore: non si usa
```

#### Ryzen 7 5800X3D, 64 GB, RTX 4080 da 16 GB (il PC delle misure)

```
MedGemma 2 E4B (profilo veloce)
  1. tutto sulla scheda (NVIDIA GeForce RTX 4080): in RAM restano solo le tabelle per strato
     llama-cuda: RAM 3 GB, scheda 4,3 GB; stima: scrive 40-130 token/s, legge 1000-7000 token/s
  2. [...] (con Vulkan, se CUDA non parte)
     llama-vulkan: RAM 3 GB, scheda 4,3 GB; da misurare
  3. sul processore con il nostro motore
     colibri-cpu: RAM 4 GB; stima: scrive 3,7-6,5 token/s
MedGemma 2 26B-A4B (profilo clinico)
  1. sulla scheda (NVIDIA GeForce RTX 4080) la parte densa e una cache di 9,1 GB con gli esperti più usati, tutti gli esperti in RAM
     llama-cuda-cache: RAM 16,5 GB, scheda 12,8 GB; stima: scrive 15-70 token/s
  2. sulla scheda (NVIDIA GeForce RTX 4080) la parte densa e gli esperti degli strati che ci stanno (circa 11 GB su 14,5), gli altri in RAM
     llama-cuda: RAM 5,9 GB, scheda 14,3 GB; stima: scrive 34-67 token/s
  3. [...] (con Vulkan, se CUDA non parte)
  4. sul processore con il nostro motore: tutti gli esperti in RAM
     colibri-cpu: RAM 17,8 GB; stima: scrive 2,6-4,5 token/s
Serve llama.cpp: CUDA 13.5, Vulkan
```

#### Portatile, 16 GB, scheda NVIDIA da 4 GB

```
MedGemma 2 E4B (profilo veloce)
  1. sulla scheda (NVIDIA GeForce GTX 1650 Ti) gli strati che ci stanno in 3,5 GB, gli altri sul processore: quanto rende va misurato
     llama-cuda: RAM 4,5 GB, scheda 3,5 GB; da misurare
  [...]
MedGemma 2 26B-A4B (profilo clinico)
  1. sul processore con il nostro motore: 32 esperti per strato su 128 in RAM, gli altri letti dal disco quando servono
     colibri-cpu: RAM 6,9 GB; stima: scrive 1,3-2,9 token/s
Serve llama.cpp: CUDA 12.4, Vulkan
```

In 3,5 GB sta a malapena la parte densa del 26B e non resta posto per una cache; con una scheda
da 8 GB e gli stessi 16 GB di RAM il piano propone, come esperimento, la cache degli esperti con
gli altri letti dal disco NVMe.

Le regole, in breve:

- **Scheda dedicata con almeno 3,5 GB**: si prova sempre. NVIDIA con CUDA (e Vulkan come riserva),
  le altre con Vulkan. Un driver NVIDIA troppo vecchio per CUDA non blocca: si usa Vulkan e si
  consiglia l'aggiornamento.
- **Scheda integrata**: solo le Radeon recenti e le Arc dei Core Ultra, come esperimento. Windows la
  chiama spesso soltanto "AMD Radeon(TM) Graphics": allora lo dice il nome del processore.
- **Mac con Apple Silicon**: Metal; il 26B solo se sta nella memoria unificata (da 24 GB).
- **Windows su ARM**: llama.cpp nella versione ARM davanti al nostro motore, che lì girerebbe in emulazione.
- **Il 26B non si propone** dove arrancherebbe: sotto i 14 GB di RAM senza una scheda, o con meno
  di 32 GB su un disco a piatti.
- **Le velocità del piano sono stime**, da misure pubblicate su PC simili e dalla banda misurata:
  servono a dire cosa aspettarsi prima di scaricare 17 GB, non a scegliere.

## La misura: `medagent misura`

`misura.py` accende ogni modo del piano, uno alla volta e con i modelli spenti, e gli manda la
stessa richiesta: un referto di laboratorio finto di cui elencare i valori fuori norma. Misura
l'accensione, la lettura del prompt e la scrittura, e **controlla la risposta**: un modo che scrive
in fretta ma non ritrova i valori del referto (un driver difettoso può farlo: c'è una segnalazione
di uscita senza senso con la cache degli esperti su Vulkan) è scartato, per quanto veloce. I modi
buoni vanno in `piano.json` ordinati dal tempo di un lavoro tipico (900 token letti, 300 scritti);
il nostro motore sul processore resta sempre in fondo, come ultima risorsa.

Ci vuole da uno a qualche minuto per modo, quasi tutto per leggere il modello dal disco. Va rifatta
quando cambia il PC (una scheda aggiunta, un driver aggiornato, altra RAM): `medagent hardware`
confronta l'impronta del PC con quella della misura e lo dice.

In prova il ragionamento è tenuto corto (64 token): un modello che si mettesse a ragionare a
lungo, sul processore, allungherebbe la prova di minuti. Ogni prova tiene il registro del suo
motore in `log/misura-MODELLO-MODO.log`.

```
medagent misura --modo llama-cuda-cache      riprova un modo solo; gli altri restano com'erano
medagent misura --modello medgemma-2-26b     solo un modello
medagent misura --scheda-gb 8                come se la scheda avesse solo 8 GB liberi
```

L'ultima serve a vedere su una scheda grande come andrebbe una piccola: llama.cpp lascia libero
il resto della scheda, e il risultato va in `log/misura-scheda-8gb.json` senza toccare `piano.json`.
Il calcolo resta quello della scheda vera, quindi la lettura del prompt viene più veloce che su una
scheda piccola vera; la scrittura del 26B, che su una scheda piccola dipende soprattutto dalla RAM
da cui arrivano gli esperti, le somiglia di più. È un'indicazione, non la misura di quella scheda.

## Il router

Il router legge `piano.json` e accende ogni modello nel primo modo che parte. Se un modo non parte
(il driver è cambiato, la scheda non c'è più) passa al successivo e lo scrive in `log/router.log`:
un PC a cui si toglie la scheda continua a funzionare, più piano. Senza `piano.json` c'è solo il
nostro motore: **chi non misura non cambia niente**.

- A `llama-server` dà una chiave nuova a ogni accensione e la aggiunge alle richieste che gli
  passa: chi chiama il router non la vede, chi chiama il motore direttamente riceve 401.
- Accanto alla RAM conta la **memoria della scheda**: un modello acceso tiene ciò che ha preso, a
  quello nuovo basta il suo minimo, perché llama.cpp si adatta a ciò che trova libero. Su una
  scheda da 12 GB l'E4B (4,3 GB) e il 26B restano accesi insieme se l'E4B parte per primo; se
  parte prima il 26B, che da solo si prende tutta la scheda, lascia il posto e rientra dopo.
- Un `llama-server` rimasto acceso da un router che non c'è più viene spento alla prossima
  accensione o con `medagent ferma`: la sua chiave la sapeva solo quel router.

## Come arriva su un PC

**L'installatore lo fa da solo.** Il suo ultimo passo ("Questo PC") mostra la scansione e il piano;
se il piano chiede llama.cpp, lo scarica nei pacchetti che servono e misura i modelli installati,
poi scrive `piano.json`. Senza una scheda che valga la prova non scarica e non misura niente.

- **Non rifà una misura di minuti a ogni aggiornamento**: se `piano.json` è di questo stesso PC
  (stessa impronta: processore, RAM, schede e driver), della stessa versione del piano e della
  stessa build di llama.cpp, non tocca niente. Se il PC è cambiato, rimisura; per un modello
  aggiunto dopo (`INSTALLA.bat 26b`) misura solo quello.
- **Non fa fallire l'installazione**: la rete che non va, le librerie di Microsoft che mancano, un
  errore qualunque in questo passo finiscono in un messaggio, e i modelli girano sul processore.
- **Si può rinunciare**: `MEDAGENT_SCHEDA=no` prima di lanciare l'installazione.
- Una misura rimasta da quando il PC aveva una scheda che ora non c'è più viene tolta.

Gli stessi passi a mano:

```
medagent hardware            com'è fatto il PC e cosa propone il piano
medagent motore installa     scarica llama.cpp nei pacchetti che servono a questo PC
medagent misura              prova i modi e sceglie (qualche minuto)
medagent stato               con che modo è acceso ogni modello
```

Poi tutto si usa come prima: `medagent`, `medagent referto FILE`, la finestra. Per tornare al solo
nostro motore basta cancellare `piano.json` dalla cartella di MedAgent.

La prima misura su una scheda vera è quella della tabella sopra (una RTX 4080). Mancano le schede
AMD e Intel, le schede piccole vere, un Mac vero: ogni uscita di `medagent hardware` e `medagent
misura` su un PC diverso è un dato che oggi non abbiamo.

## Cosa è provato, e dove

| | Dove | Esito |
|---|---|---|
| Scansione, piano, installazione dei motori, router, misura: 89 prove | server di prova (Linux) e, a ogni modifica, GitHub Actions su Linux, Windows e macOS (`.github/workflows/motori.yml`) | passano su tutti e tre |
| La scansione vera della macchina, su Windows | GitHub Actions (Windows Server, AMD EPYC, nessuna scheda) | legge processore, RAM e moduli, disco, nessuna scheda (quella finta di Microsoft è scartata); ha scambiato "Microsoft Hyper-V Input" per una NPU: corretto |
| La scansione vera della macchina, su macOS | GitHub Actions (Apple M1 virtuale, 7 GB) | legge processore, RAM, disco e la memoria unificata; llama.cpp ci vede la scheda come `MTL0` |
| llama.cpp v1.2.0 scaricato, installato e acceso dal router con un modello da 1 MB: impronte, chiave (401 senza), pagina di chat spenta, salto di un modo che non parte, arresto, pulizia di un server rimasto acceso | server di prova; GitHub Actions su Linux, **Windows** (pacchetto Vulkan, acceso in 8,5 s) e **macOS** (pacchetto Metal, 1,2 s) | passa |
| `installa.sh` per intero, poi `medagent motore installa`, `misura`, `hardware`, `referto`, `stato`, `ferma` | server di prova, con MedGemma 2 E4B | funzionano |
| E4B con i due motori sul processore: velocità, risposta, strumenti | server di prova | tabella sopra |
| Una scheda video vera: E4B e 26B con CUDA e con Vulkan, e `medagent motore installa` e `medagent misura` da `medagent.ps1` | Ryzen 7 5800X3D, RTX 4080, Windows 11 | tabella sopra; i comandi nuovi su Windows funzionano |
| Ogni opzione che passiamo a llama.cpp, controllata sul programma vero | GitHub Actions su Linux, Windows e macOS | passa (aggiunta dopo che un'opzione mancante ha fatto fallire un modo sul PC vero) |
| Il 26B con il nostro motore dentro la misura | server di prova | passa, dopo la correzione |
| La cache degli esperti del 26B sulla scheda, e la scheda "ridotta" a 8 GB | lo stesso PC | tabelle sopra: 106 token/s con tutta la scheda, 66 con 8 GB |
| **Schede AMD e Intel, schede piccole vere, Metal su un Mac vero** | nessuno | **non provato** |
| Il passo automatico dell'installatore: download di llama.cpp, misura dei due motori, seconda esecuzione che non rifà niente | server di prova (con `installa.sh`, e con un piano di prova che chiede llama.cpp sul processore) | funziona |
| **Lo stesso passo dentro `INSTALLA.bat`**, su Windows con una scheda | nessuno | **non provato** |
| **I due modelli accesi insieme sulla scheda** (il router stringe la cache del 26B a ciò che l'E4B lascia) | solo con motori finti | **non misurato** |
| **Il 26B con la cache e gli esperti letti dal disco** (16 GB di RAM) | nessuno | **non provato** |
| **Le chiamate agli strumenti del 26B con llama.cpp** | nessuno | **non provato** |

Su macOS i primi tre giri della CI sono falliti per una ragione che non riguarda i motori: su
quelle macchine un server HTTP di Python, appena lanciato, cominciava a rispondere dopo circa 13
secondi, e le prove scadevano. La causa più probabile è che `http.server`, prima di ascoltare,
chiede al sistema il nome del proprio indirizzo; il router e il servizio della finestra ora non lo
chiedono più (non lo usavano), e il giro successivo è passato. **La causa però non è dimostrata**:
in quel giro, su un'altra macchina, la stessa domanda ha avuto risposta in 0,04 secondi, quindi
sarebbe passato forse anche senza la modifica. Se su un Mac vero il router tardasse a partire, è
da lì che si riparte.

## Rischi e punti aperti

1. **Le chiamate agli strumenti con il 26B in llama.cpp.** Una segnalazione aperta il 17 dicembre
   2026 ([issue 35022](https://github.com/ggml-org/llama.cpp/issues/35022)) dice che, con il 26B,
   `llama-server` perde un argomento quando il modello scrive le chiavi fuori ordine alfabetico.
   Con l'E4B qui la chiamata è arrivata intera; con il 26B non l'abbiamo provato. Finché non è
   corretto, l'agente deve controllare gli argomenti obbligatori di ogni chiamata (cosa da fare
   comunque), oppure il 26B in chat resta sul nostro motore.
2. **Stessi pesi non vuol dire stesso testo.** Tra processore e scheda le somme si fanno in un
   altro ordine, e in un modello a esperti una differenza all'ultimo bit può cambiare l'esperto
   scelto. La misura controlla che la risposta sia giusta, non che sia uguale. Prima di dare un
   modo su scheda a un medico va confrontato con il riferimento sulle distribuzioni (come abbiamo
   fatto per le quantizzazioni), per ogni famiglia di schede.
3. **llama.cpp cambia in fretta** (tra luglio e agosto 2026 ha rinominato le opzioni di
   caricamento). Per questo la build è fissata e i suoi argomenti nascono in un punto solo
   (`motori.py`): ogni aggiornamento ripassa dalle prove e dalle misure.
4. **NVIDIA su Windows, quando la memoria della scheda finisce, passa in silenzio alla RAM**
   ("System Memory Fallback") e diventa dieci volte più lenta. La misura lo vedrebbe come un modo
   lento; durante l'uso, con il browser che occupa la scheda, no. Il margine di 1 GB di llama.cpp
   aiuta; da osservare.
5. **Il ragionamento del 26B con llama.cpp non è stato confrontato.** Lo lanciamo con
   `--reasoning off` e lo stesso tetto in token del nostro motore. Con la richiesta della misura
   il 26B sul nostro motore apre un ragionamento di due token e poi risponde; con gli strumenti di
   un agente, il 17 dicembre, aveva ragionato per tutti i 2.048 token di una risposta. Come si
   comporta con llama.cpp in quel caso non l'abbiamo visto: va provato insieme alle chiamate agli
   strumenti. Sulla scheda un ragionamento costa pochi secondi, quindi per il modello clinico
   potrebbe valere la pena lasciarlo: è una scelta da fare guardando le risposte.
6. **Con llama.cpp mancano due cose del nostro motore**: lo stato del turno di sistema su disco (su
   una scheda la rilettura costa un secondo, quindi pesa poco) e lo stop dei turni in loop.
7. **Antivirus e firme.** I binari di llama.cpp non sono firmati: su alcuni PC l'antivirus può
   rallentarne il primo avvio o bloccarli. Non osservato, perché non provato su un PC vero.
8. **La stima della velocità sul processore** è tarata su due macchine (il Ryzen e il server di
   prova): è un intervallo largo, e dichiarato come stima.

## Dopo

In ordine di quanto ci si aspetta che renda:

1. **Le misure che mancano sul Ryzen**: i due modelli accesi insieme (con l'E4B sulla scheda al
   26B resta una cache di circa 5 GB invece di 9,6: dalle due misure fatte dovrebbe stare tra 66 e
   106 token/s, ma va visto), la scheda "ridotta" a 6 e a 4 GB, e quanta memoria di scheda prende
   davvero ogni modo (la misura ora la registra): serve a stringere il margine e a dare una cache
   anche alle schede da 6 GB, a cui oggi il piano non la propone.
2. **Il passo automatico dell'installatore provato su Windows**: installazione e misura da sole
   ora ci sono, ma su Windows il passo è stato provato solo a pezzi (i comandi a mano sul PC vero,
   il Python in CI): manca un `INSTALLA.bat` lanciato per intero su un PC con una scheda.
3. **Scegliere il motore per compito, sul processore.** llama.cpp legge il prompt due volte più in
   fretta, il nostro scrive il 30% più in fretta: una scheda da un documento lungo (`estrai`)
   potrebbe volere l'uno, un referto l'altro. Oppure portare nel nostro motore la lettura veloce.
4. **L'E4B in Q5 sulle schede da 8 GB in su**: quattro volte meno divergenza dal riferimento, dove
   i byte in più non costano velocità.
5. **Le schede Intel**: il backend SYCL per le Arc dedicate (tre-quattro volte Vulkan in lettura,
   ma oggi con un difetto aperto sui modelli a esperti) e OpenVINO per le integrate più vecchie.
6. **La taratura della cache degli esperti** per macchina, e i "drafter" di Gemma 4 (1,2-1,3 volte
   sul 26B senza cambiare l'uscita), che per MedGemma 2 non esistono ancora.

Da non fare, e perché: sostituire tutto con un'applicazione confezionata (Ollama sotto di sé avvia
lo stesso `llama-server`, pesa 4 GB e si aggiorna da solo; LM Studio è chiuso); passare alla pila
di Microsoft (DirectML è in sola manutenzione, servirebbero pacchetti ONNX nostri); inseguire le
NPU; quantizzare la cache KV (sul 26B costa trenta volte la divergenza dei pesi Q4 per mezzo
gigabyte). I dettagli e le fonti sono nel [rapporto](ricerca-motori-hardware.md).
