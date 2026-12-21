# Modelli per compito e MedGemma 2 su Colibri

*15 dicembre 2026. Segue [ricerca-iniziale.md](ricerca-iniziale.md). Decisione presa: l'agente è
**goose**.*

Due domande:

1. Come scegliere **il modello giusto per ogni compito**, invece di usarne uno solo?
2. Si può **forkare Colibri** per far girare MedGemma 2 sui PC poco potenti dei medici?

Le due risposte si incastrano: lo stesso meccanismo che sceglie il modello per compito permette di usare
MedGemma 2 **subito**, con llama.cpp, e di passare a Colibri quando il porting è pronto, cambiando una riga
di configurazione.

---

## Parte 1: un modello per ogni compito

### I profili

Il medico non sceglie "un modello": sceglie (o fa scegliere a un pulsante) **che tipo di lavoro** deve fare.
Ogni profilo corrisponde a un modello diverso, scelto in base al PC.

| Profilo | Esempi di compiti | Cosa serve al modello | Serve un modello medico? |
|---|---|---|---|
| **Operativo** | "Leggi questi PDF e inserisci i dati nella scheda del gestionale"; "apri la ricetta e compila i campi"; "rinomina e archivia questi referti" | Velocità, tool calling affidabile, italiano decente | **No** |
| **Scrittura** | Bozza di lettera per lo specialista, certificato, email, riassunto di un documento amministrativo | Buon italiano, testi lunghi | No |
| **Clinico** | "Analizza questi referti e dimmi le criticità"; confronto degli esami nel tempo; possibili interazioni tra farmaci | Conoscenza medica, ragionamento | **Sì** |
| **Visione clinica** (più avanti) | Immagini: ECG, foto dermatologiche, RX | Modello medico multimodale | Sì (ed è il caso più delicato per l'MDR) |

### Quale modello per profilo, in base al PC

| Profilo | PC da 8 GB | PC da 16 GB | 32 GB o GPU | Server dello studio |
|---|---|---|---|---|
| Operativo | Ternary-Bonsai-2-4B (1,2 GB) | Ternary-Bonsai-2-9B (2,6 GB) | Qwen4-35B-A3B IQ3 | Qwen4-35B-A3B |
| Operativo, con visione (quando il gestionale non è leggibile) | LFM3-VL-2B | LFM3-VL-2B | Qwen4-35B-A3B | Qwen4-35B-A3B |
| Scrittura | Bonsai-2-4B | Bonsai-2-9B / Flint Q3 | Qwen4-35B-A3B / Flint | Qwen4-35B-A3B |
| Clinico | MedGemma 2 E4B (lento) o MedPsy-4B | **MedGemma 2 E4B** | **MedGemma 2 26B-A4B** | MedGemma 2 26B-A4B, Baichuan-M3 |

La mappatura si decide all'installazione, misurando RAM, banda, disco e GPU con la sonda che Colibri usa già
(`setup_hw.py`, `model_fit.py`). Il medico può sempre cambiarla in un secondo momento.

### Come si sceglie il profilo: tre livelli

1. **Pulsanti (recipe di goose) con profilo fisso.** È il caso principale, prevedibile e adatto ai medici.
   Le recipe di goose possono fissare provider e modello (`settings.goose_provider`, `settings.goose_model`,
   verificato nel codice: `crates/goose/src/recipe/mod.rs`). Per esempio:
   - "Copia dati da PDF nel gestionale" → `operativo`
   - "Analizza referti" → `clinico`
   - "Lettera per lo specialista" → `scrittura`
2. **Chat libera con "consulto" del modello clinico.** La chat usa il modello operativo, che è veloce. Quando
   serve un parere medico chiama uno strumento `consulto_clinico` (un nostro piccolo server MCP), che manda
   il testo al modello clinico e restituisce una risposta strutturata. Così un compito misto ("leggi questi
   referti, trova le criticità e annotale nella cartella del paziente") usa il modello piccolo per leggere e
   cliccare e quello medico solo per il ragionamento medico. goose supporta anche sottoagenti con un modello
   proprio (`GOOSE_SUBAGENT_PROVIDER` / `GOOSE_SUBAGENT_MODEL`).
3. **Scelta manuale**: un selettore nell'interfaccia, limitato ai nostri profili.

### Chi carica e scarica i modelli: llama-swap

Su un PC da 8-16 GB non si possono tenere tre modelli in memoria. Colibri esegue un modello per processo, e il
cambio di modello dalla sua interfaccia funziona solo su Linux. Serve quindi un **gestore** davanti ai motori.

**[llama-swap](https://github.com/mostlygeek/llama-swap)** (MIT, ultimo commit 14/12/2026, un solo binario Go,
build per Windows) fa esattamente questo:

- espone **un solo indirizzo** OpenAI/Anthropic (es. `127.0.0.1:8080/v1`) e avvia o ferma il motore giusto in
  base al nome del modello richiesto. Funziona con qualunque server compatibile: `coli serve`, `llama-server`
  di llama.cpp e altri;
- ha un router a **capacità**: ogni modello dichiara quanta RAM occupa, il PC dichiara quanta ne ha, e
  llama-swap scarica i modelli inattivi per fare spazio;
- ha **gruppi persistenti** (il modello operativo resta sempre caricato) e un `ttl` (il modello clinico si scarica
  dopo N minuti di inattività);
- **goose ha già un provider llama-swap incluso** (`llama_swap.json`): il collegamento non richiede codice.

Da disattivare: l'"helpagent" dell'interfaccia web (`helpagent.disable: true`).

```
goose (recipe / chat)  ──►  llama-swap :8080  ──►  operativo → coli serve  Bonsai-9B      (sempre attivo)
     profilo = nome                         ├──►  scrittura → coli serve  Bonsai-9B/Flint (condiviso)
     del modello                            └──►  clinico   → llama-server MedGemma 2     (oggi)
                                                            → coli serve  MedGemma 2      (dopo il porting)
```

Esempio di configurazione (indicativo, da validare):

```yaml
# llama-swap: config.yaml generato dall'installer in base all'hardware
helpagent: { disable: true }
models:
  operativo:
    cmd: coli serve --model ${MODELS}/bonsai-9b --port ${PORT} --host 127.0.0.1
    proxy: http://127.0.0.1:${PORT}
  clinico:
    # fase 0: llama.cpp; fase 2: "coli serve --model ${MODELS}/medgemma-2-e4b"
    cmd: llama-server -m ${MODELS}/medgemma-2-e4b-it-UD-Q4_K_XL.gguf --port ${PORT} --host 127.0.0.1
    proxy: http://127.0.0.1:${PORT}
    ttl: 600
routing:
  router:
    use: capacity
    settings:
      capacity:
        pools: { ram: 12000 }   # MB, misurati all'installazione
```

### Una nota su System One con il modello clinico

Colibri ha `/v1/systemone`: domande chiuse con la probabilità di ogni risposta ammessa e una confidenza. Il
modello non può rispondere fuori dalla lista. Con un modello medico diventa interessante per le segnalazioni,
per esempio "Il referto contiene un valore che richiede di contattare il paziente entro 24 ore? sì/no".
Si ottiene una probabilità su cui mettere una soglia, invece di un testo libero che può inventare. Resta
comunque una funzione da dispositivo medico (vedi ricerca-iniziale.md, §8).

---

## Parte 2: MedGemma 2 su Colibri

### Risposta breve

**Sì, è fattibile.** Lo farei come **fork da cui si manda una pull request a Colibri**, non come fork da mantenere
in proprio. Colibri accetta PR sul branch `dev`, purché passino la compilazione senza warning e il confronto
"oracle" con l'implementazione di riferimento (`CONTRIBUTING.md`). Una volta accettato, il motore Gemma 4 lo
mantiene il progetto.

Nel frattempo **MedGemma 2 gira già oggi** con llama.cpp: llama.cpp supporta Gemma 4 (`src/models/gemma4.cpp`)
e Unsloth pubblica i GGUF di MedGemma 2 E4B e 26B-A4B. Con llama-swap davanti, il passaggio da llama.cpp a
Colibri è una riga di configurazione. **Possiamo partire subito e fare il porting in parallelo.**

### MedGemma 2 in breve

| | E4B | 26B-A4B |
|---|---|---|
| Base | Gemma 4 E4B (denso) | Gemma 4 26B-A4B (MoE) |
| Parametri | ~4,5 miliardi "effettivi", ~8 totali con le *per-layer embeddings* | ~26 totali, ~3,8 attivi per token (128 esperti, 8 per token) |
| Peso in 4 bit | ~4,5-5 GB | ~14-16 GB |
| Contesto | 128K | 256K |
| Licenza | HAI-DEF (Google), non Apache | HAI-DEF |
| Novità | tool calling medico nativo | idem |

Fonti: report tecnico di Gemma 4, Google Research, guida Unsloth. Le cifre esatte dei MedGemma vanno
verificate sui `config.json`.

### Perché conviene proprio Colibri per i PC deboli

- **26B-A4B su 8-16 GB di RAM**: è un MoE. Colibri tiene in RAM la parte densa e legge dal disco solo gli 8
  esperti su 128 che servono a ogni token, con una cache che impara quali esperti usa il medico. È esattamente
  il caso per cui Colibri esiste. llama.cpp con mmap ci prova anche lui, ma senza la gestione degli esperti.
- **E4B**: le *per-layer embeddings* (una grossa tabella da cui si legge una riga per token) possono restare
  sul disco. Qui il vantaggio su llama.cpp è minore: lo vale soprattutto per avere **un solo motore** e le
  funzioni di Colibri (System One, riuso del prefisso, KV persistente).

### Cosa ha già Colibri e cosa manca

Ho confrontato il codice di riferimento di Gemma 4 (`transformers` 5.27.1, `models/gemma4/modeling_gemma4.py`)
con il motore `qwen36` di Colibri, che ospita già architetture non-Qwen come LFM3, Flint e Muse Spark:

| Componente di Gemma 4 | In Colibri? | Lavoro |
|---|---|---|
| Attenzione a finestra scorrevole (512) alternata a globale, schema 5:1 | ✅ (anello KV di Flint e Muse Spark) | riuso |
| QK-norm, RMSNorm "a sandwich" (pre e post attenzione e MLP) | ✅ (Qwen3, LFM3, Muse) | riuso |
| Softcap finale dei logit | ✅ (Muse Spark) | riuso |
| Router softmax top-k rinormalizzato | ✅ | piccolo: Gemma aggiunge una norma senza peso, un vettore di scala e una scala per esperto |
| MLP denso **in parallelo** agli esperti, con norme separate per i due rami | ≈ (lo "shared expert" esiste, ma con la stessa norma in ingresso) | piccolo-medio |
| RoPE "proportional" (parziale 25% sui layer globali, frequenze calcolate su tutta la testa) | ≈ (la RoPE parziale esiste, ma con un'altra disposizione delle coppie) | piccolo |
| **Dimensione della testa diversa per tipo di layer** (256 locale, 512 globale) e numero di teste KV diverso | ❌ (oggi `head_dim` è unico) | **medio**: tocca il layout della cache KV |
| K = V sui layer globali (26B/31B), `v_norm` senza peso | ❌ | piccolo |
| Attivazione GELU-tanh (invece di SiLU) negli MLP e negli esperti | ❌ nei kernel degli esperti | medio (CPU subito, GPU dopo) |
| **Per-layer embeddings (PLE)** di E2B/E4B | ❌ | medio |
| **Condivisione della cache KV tra layer** (E2B/E4B) | ❌ | medio |
| Embedding scalato per √hidden, `layer_scalar` | ❌ | banale |
| **Tokenizer "gemma4"**: BPE in stile SentencePiece (spazi → `▁`, byte fallback `<0xXX>`) | ≈ (la decodifica di `▁` e `<0xXX>` esiste, la codifica SentencePiece no) | medio; llama.cpp ha vettori di test pronti (`models/ggml-vocab-gemma-4.gguf.inp/.out`) |
| Template di chat e formato delle chiamate ai tool di Gemma 4 (gateway Python) | ❌ | medio; riferimenti: template jinja e parser di llama.cpp (`common/parsers/gemma4.cpp`) |
| Lettura dei GGUF `gemma4` di Unsloth | ≈ (il lettore GGUF e i formati quantizzati ci sono) | medio: mappa dei nomi dei tensori |
| Torre visiva di Gemma 4 (immagini) | ❌ | **grande**: è una fase separata |
| Percorsi GPU (Vulkan, CUDA) | ❌ per Gemma 4 | dopo; sui PC dei medici conta prima la CPU |

Valutazione: **la parte testo su CPU è un lavoro concreto e delimitato**. Dei pezzi difficili, metà esistono
già in Colibri per altri modelli e l'altra metà ha un'implementazione di riferimento leggibile, sia in
`transformers` sia in llama.cpp. La parte immagini è un progetto a sé.

Scelta tecnica da concordare con il maintainer: estendere `qwen36.c` (come per LFM3 e Muse Spark) oppure un
nuovo `gemma4.c` sui suoi header condivisi. Il secondo è più pulito, perché la dimensione delle teste che cambia
per layer tocca il cuore del motore, ed è in linea con "un file per famiglia".

### Come si valida (senza fidarsi a occhio)

È lo stesso metodo che Colibri usa per ogni motore:

1. **Fixture minuscola**: un Gemma 4 con pesi casuali e dimensioni giocattolo, generato con `transformers`
   (`Gemma4ForCausalLM`) sul modello di `tools/make_*_tiny.py`. Tre varianti: densa con locale e globale,
   MoE come il 26B, e con PLE e KV condivisa come E4B.
2. **Oracle**: il motore C deve produrre gli stessi token del riferimento PyTorch, sia in teacher forcing sia
   in generazione greedy (`ORACLE_STRICT=1`).
3. **Tokenizer**: i vettori di test di llama.cpp, token per token.
4. **Pesi veri**: MedGemma 2 E4B e 26B-A4B in GGUF, confrontati con llama.cpp sugli stessi prompt, poi misure
   di velocità su un PC "da medico" vero.

In questo ambiente (Linux, 4 core, 15 GB di RAM) ho verificato che il motore principale di Colibri e il motore
`qwen36` si compilano: `qwen36` senza warning, e il binario parte. La suite completa (`make check`) compila più
di un centinaio di test e dopo 15 minuti non aveva ancora finito, quindi l'ho interrotta: **non** ho verificato
che i test passino. PyTorch e safetensors si installano da PyPI. I passi 1-3 si possono quindi fare tutti qui. Per il passo 4 servono i pesi da Hugging Face, che **questo ambiente non
raggiunge** (`huggingface.co` non è tra gli host permessi). Si può aggiungere alla rete dell'ambiente, oppure
fare quel passo sul tuo PC.

### Velocità attese su un PC da medico (stime, da misurare)

Stime grezze: byte letti per token divisi per la banda di memoria, ridotti per l'efficienza reale. Le misure
vere vanno fatte.

| PC | MedGemma 2 E4B | MedGemma 2 26B-A4B |
|---|---|---|
| i5 di qualche anno fa, 8 GB, un solo canale di RAM, SSD SATA | ~2-3 token/s; un referto di 2 pagine letto in alcuni minuti | possibile solo in "modalità lenta": gli esperti arrivano dal disco, frazioni di token/s |
| Stesso PC con 16 GB in doppio canale | ~3-6 token/s | ~1-3 token/s se buona parte degli esperti sta in RAM, molto meno su SATA |
| 32 GB, NVMe o GPU integrata recente | fluido | utilizzabile |

Conseguenza per l'interfaccia: sui PC lenti l'analisi dei referti deve essere un **lavoro in coda**. Il medico
lascia i PDF, continua a lavorare e riceve una notifica quando l'analisi è pronta. Non deve restare a fissare la
risposta che si scrive.

### Piano a fasi

| Fase | Cosa | Risultato | Dove |
|---|---|---|---|
| **0** | llama-swap + `llama-server` (llama.cpp) per MedGemma 2, Colibri per gli altri profili | Il profilo clinico funziona **subito**, senza codice nuovo | qui e sul tuo PC |
| **1** | Fork di Colibri: fixture Gemma 4 e tokenizer `gemma4` con i test | Base verificabile | qui |
| **2** | Motore Gemma 4 testo su CPU: denso (E4B, 31B), poi MoE (26B-A4B) con esperti dal disco, poi PLE e KV condivisa | MedGemma 2 testo su Colibri | qui (fixture) + pesi veri |
| **3** | Gateway: template di chat, tool calling di Gemma 4, voci nel catalogo di `coli setup` | Usabile da goose | qui |
| **4** | PR verso `dev` di Colibri | Mantenuto upstream, niente fork a vita | GitHub |
| **5** | Torre visiva, percorsi GPU | Immagini e velocità | dopo |

Prima della fase 1 conviene **chiedere al maintainer di Colibri**, con una issue o su Discord, se Gemma 4 è già
in programma e quale struttura preferisce (estensione di `qwen36.c` o nuovo `gemma4.c`). Così si evita
lavoro doppio e la PR ha più probabilità di essere accettata.

### Stato del porting (15 dicembre 2026)

Fork: [PaoloPasianot/colibri-gemma](https://github.com/PaoloPasianot/colibri-gemma), branch
`claude/determined-ride-jnfe39`, basato su `dev` di Colibri. Ho scelto un motore autonomo `c/gemma4.c`,
sul modello di `ergo.c`, il motore più recente di Colibri: un file per famiglia, come vuole il progetto.

**Fatto e verificato:**

| Pezzo | Come è verificato |
|---|---|
| Motore Gemma 4 testo su CPU (`c/gemma4.c`): finestra scorrevole e strati globali, teste di larghezza diversa, RoPE proporzionale, norme q/k/v, MLP GELU, **PLE e cache KV condivisa (E4B)**, **esperti MoE (26B-A4B)**, softcap | Due fixture minuscole (forma E4B e forma 26B) generate in modo deterministico; i token attesi calcolati dal codice ufficiale di `transformers` 5.27.1, fissato per hash. **Token identici** in generazione e in teacher forcing, logit uguali a meno di 1e-3 |
| Pesi ufficiali Google (safetensors BF16, layout testo o multimodale `model.language_model.`) | Stessi token dalla fixture nei due layout |
| **GGUF di llama.cpp/Unsloth** (`gguf_import` + `st_gguf.h`) | Il GGUF scritto dal generatore è identico byte per byte a quello di `convert_hf_to_gguf.py` di llama.cpp; da entrambi stessi token. Verificati anche i file F32 e BF16 del convertitore |
| Tokenizer Gemma 4 | **46/46** vettori di test ufficiali di llama.cpp identici, 46/46 round-trip |
| Robustezza | Prefill a blocchi di 1, 3 e 256 con logit identici bit per bit; deterministico; un peso corrotto cambia i token, quindi il test "morde" |

Tutto si lancia con `make gemma4-tiny-check`, che richiede solo numpy, come gli altri test di Colibri in CI.

**Sui pesi veri di MedGemma 2** (GGUF Unsloth UD-Q4_K_XL, scaricati da Hugging Face e verificati con il loro
SHA-256; container cloud con 4 core Xeon a 2,1 GHz e 15 GB di RAM; confronto con llama.cpp compilato sulla
stessa macchina):

| | MedGemma 2 E4B (5,1 GB) | MedGemma 2 26B-A4B (17 GB) |
|---|---|---|
| Perplessità su un testo clinico italiano, nostro motore / llama.cpp | **8,754 / 8,795** (4 blocchi da 256) | **248,2 / 250,2** (2 blocchi; alta per entrambi su testo libero, è un modello da chat) |
| Risposta greedy alla stessa domanda | i primi ~40 token identici, poi una quasi-parità diversa; contenuto equivalente | **identica** per tutti i 60 token |
| RAM | 3,5 GB | **4,3 GB** con 16 esperti per strato in RAM, 6,0 GB con 32, 9,3 GB con 64 |
| Generazione, nostro motore | 2,4 token/s | **1,8 / 2,2 / 3,3 token/s** (esperti letti davvero dal disco, a freddo) |
| Generazione, llama.cpp | 4,7 token/s | 5,3 token/s, ma con tutto il file (17 GB) nella RAM del sistema |
| Lettura del prompt, nostro motore / llama.cpp | 18,8 / 52 token/s | 3,8–4,3 / 9,6–12 token/s |

Cosa dice: **il porting è corretto sui pesi veri**, e grazie alla lettura degli esperti dal disco **il 26B
gira in 4,3 GB di RAM**, cioè su un PC da 8 GB, a circa 1,8 token/s. Una risposta di 150 token arriva in
un paio di minuti: va bene per l'analisi dei referti "in coda", non per una chat interattiva. Su questi
numeri pesa il disco del container, circa 0,4-1,1 GB/s; un SSD SATA lo dimezzerebbe, un disco meccanico
renderebbe il 26B inutilizzabile. Il nostro motore è ancora 2-3 volte più lento di llama.cpp a parità di
pesi in RAM: l'ottimizzazione non è ancora iniziata.

Attenzione al template di chat: il turno del modello deve finire con `<|turn>model\n`, ritorno a capo
compreso. Senza, il 26B risponde con frasi senza senso (lo fa anche llama.cpp). Il gateway dovrà applicare
il template esattamente.

**Server e goose (fatto):** il motore parla il protocollo di `coli serve` (`SERVE=1`) e riusa lo stato del
turno precedente: nella seconda richiesta di goose ha riusato 1.424 dei 1.785 token del prompt. Il gateway
rende il template di chat Gemma 4 byte per byte come quello ufficiale (22 casi confrontati con il jinja),
compresi gli strumenti, il ragionamento e le risposte degli strumenti; i 506 test del gateway passano.
goose 1.63.0 lo usa come provider OpenAI su `127.0.0.1:8000`: legge un referto con lo strumento shell e
risponde in italiano con i valori fuori norma corretti.

Cosa abbiamo imparato provando goose con il modello piccolo:

- **Il prompt di goose costa caro.** Prompt di sistema, estensioni e schemi degli strumenti fanno circa
  1.400 token, cioè più di un minuto di lettura prima di ogni risposta. Il pacchetto usa un prompt di
  sistema italiano e corto, solo l'estensione developer e una home separata per goose: altrimenti goose
  legge anche le skill di altri agenti installati sul PC e il prompt sale a oltre 4.000 token.
- **Con il ragionamento spento, MedGemma ragiona lo stesso** prima di chiamare uno strumento e dopo il suo
  risultato (circa 300 token). Il gateway, per accorciare, gli metteva davanti un canale di pensiero vuoto:
  il ragionamento però finiva nella risposta visibile (le istruzioni ripetute, una brutta copia, poi la
  risposta due volte), e un'analisi costava circa 2.000 token. Senza quel canale, come nel template
  ufficiale, il ragionamento resta nel suo canale e goose lo nasconde; ora è il comportamento predefinito
  del fork. Vietare al modello di riaprire il canale non serve: scrive lo stesso ragionamento nella risposta.
- **Per i compiti fissi conviene saltare l'agente.** goose offre sempre al modello almeno uno strumento
  (`load_skill`), e con uno strumento presente MedGemma ragiona sempre prima di rispondere (300 token e
  più). `medagent referto` quindi estrae il testo del referto e chiama il modello direttamente, senza
  goose: prompt di circa 700 token, risposta diretta di circa 600, **3 minuti** in tutto sul container
  per un referto PDF di una pagina. Con goose (una domanda che gli fa leggere il file con lo strumento
  shell) la stessa analisi richiede circa 6 minuti. Con il 26B-A4B (32 esperti per strato in RAM,
  6,4 GB) `medagent referto` richiede 4 minuti; senza limite il motore prende quasi tutta la RAM libera,
  quindi il pacchetto lo limita.
- **Privacy:** goose scarica all'avvio il catalogo dei modelli da `models.dev` e ha una skill di ricerca
  web integrata; la chat nel browser di Colibri cerca su DuckDuckGo. Il pacchetto blocca la rete di goose
  con un proxy inesistente e non usa la chat nel browser.

Il pacchetto di prova è in [`pacchetto/`](../pacchetto), la guida in [installazione.md](installazione.md).

**Prima ottimizzazione (16 dicembre):** sul prompt di goose (1.394 token) la lettura passa da 62,7 a 26,9
secondi, cioè 52 token/s come llama.cpp, e la scrittura da 3,7 a 8 token/s (llama.cpp 4,7). Le modifiche:

- **Pesi riordinati a gruppi di 16 righe** (la forma R16 di Colibri) al caricamento: MLP e proiezioni in
  metà tempo, generazione circa due volte più veloce. I logit del prompt sono identici bit per bit a
  prima. Vale per x86 con AVX2; per ARM vedi sotto.
- **Attenzione a blocchi:** le teste che condividono chiavi e valori, e quattro query consecutive, leggono
  ogni riga una volta sola.
- **Matrici float e BF16** (gli embedding per strato) con un kernel a blocchi; i cicli per riga in parallelo.
- **Campionamento:** ordinava tutti i 262.144 token del vocabolario a ogni passo (30,7 ms); ora ordina
  solo quelli con probabilità non trascurabile (2,6 ms), con le stesse scelte.

Sui pesi veri un diverso ordine delle somme sposta i logit più di quanto ci si aspetterebbe, perché le
attivazioni sono quantizzate a 8 bit e un arrotondamento diverso si propaga; il controllo è quindi la
perplessità: E4B 8,80 (llama.cpp 8,80), 26B equivalente a prima.

**Misure sul Mac (M5 Pro, 18 core, 48 GB):** referto 391 token letti in 6,2 s, 564 scritti a 10,4 token/s.
Il profilo dice che le moltiplicazioni quantizzate sono il 72% della scrittura e le MLP il 79% della
lettura, e che la scrittura non sale oltre 12 thread: su ARM ogni matrice passava dal kernel più semplice
di Colibri, una riga alla volta, perché la forma R16 aveva kernel solo per x86.

**Seconda ottimizzazione (16 dicembre): la forma R16 su ARM.** Kernel NEON per 12 tipi di quantizzazione,
tra cui quelli di quasi tutte le matrici di MedGemma (Q4_K, Q5_K, Q6_K, Q8_0, IQ4_XS, Q2_K: 3,25 GB su 3,32),
costruiti sul prodotto scalare int8 per corsia (`sdot`), che hanno tutti i Mac Apple Silicon e i portatili
Windows ARM. Fanno gli stessi passi dei kernel AVX2, quindi danno gli stessi bit: lo verifica
`tests/test_gq_r16` sotto emulazione ARM (qemu), tipo per tipo, contro il riferimento scalare. Anche la
quantizzazione delle attivazioni, che su ARM era scalare, ora è NEON con gli stessi byte, e q/k/v e
gate/up quantizzano una sola volta l'ingresso che condividono. Il motore lo dice all'avvio:
`quantized matrices: 3.25 GB interleaved by 16 rows (NEON kernels)`.

Controllo sul modello vero, E4B compilato per ARM ed eseguito sotto qemu su 64 token di testo clinico:
perplessità 22,90 con i nuovi kernel, 22,42 con il percorso di prima, 22,68 su x86 (differenze del
rumore numerico già visto tra percorsi equivalenti); stesso token più probabile in 63 posizioni su 64.
La velocità sul Mac va misurata: su x86 la stessa forma ha dimezzato il tempo delle MLP e raddoppiato
la scrittura. Per confrontare sullo stesso Mac c'è `GEMMA4_ROWS16=0` (il percorso di prima), e per
provare a distribuire il lavoro in modo dinamico tra i due tipi di core `GQ_R16_DECODE=dynamic`.

**Il turno di sistema salvato su disco (16 dicembre).** goose manda all'inizio di ogni conversazione le
stesse istruzioni e la stessa descrizione degli strumenti: 1.243 token con il profilo MedAgent, la maggior
parte dell'attesa prima della prima parola di una nuova sessione (27-32 s sul server di prova, 18 s sul
Mac). Con `GEMMA4_KV_DIR` (il pacchetto lo imposta su `~/medagent/cache`) il motore salva una volta lo
stato alla fine del turno di sistema: le righe K e V che ogni strato userà ancora, nei float32 calcolati
dalla lettura. Lo rilegge quando un prompt successivo comincia con lo stesso turno e la memoria non lo
contiene già, cioè dopo un riavvio del server o dopo una conversazione lunga. Si salva solo un turno
aperto come `<|turn>system`, mai quello dell'utente, quindi il testo dei messaggi e dei documenti non
finisce su disco. Il nome e l'intestazione del file contengono la versione del motore, i suoi kernel e
i file del modello; un file che non corrisponde, o è troncato, viene cancellato e riscritto.

Prova sulla richiesta vera di goose (1.366 token) con l'E4B, confrontando i byte generati (24 token,
scelta greedy) con quelli di un motore a freddo: identici con il turno salvato, riletto in un motore
nuovo, con un secondo prompt dopo di esso e con un file danneggiato. Il file pesa 83 MB e si scrive e si
rilegge in 0,05 s; la richiesta legge 123 token in 2,8 s invece di 1.366 in 27-30 s. Per il 26B il
file sarebbe di circa 470 MB.

**Prime misure su un PC Windows (17 dicembre):** Ryzen 7 5800X3D (8 core Zen 3, AVX2, DDR4), installatore
nativo. `medagent referto`: 972 token letti in 17,5 s (55,6 token/s), 273 scritti in 47,5 s (5,8 token/s).
Chat con goose: la prima sessione legge e salva il turno di sistema (1.222 token in 23,3 s), la sessione
dopo `medagent ferma` lo rilegge da disco in 0,06 s e legge 11 token in 0,2 s.

**I thread di scrittura scelti dal motore.** Sul 5800X3D la scrittura va più veloce con 6 thread che con
tutti gli 8 core (7,18 contro 6,21 token/s): scrivere un token è un passaggio sui pesi, limitato dalla
memoria, dove gli ultimi core costano più di quanto rendono, mentre la lettura del prompt vuole tutti i
core. Nessun risultato dipende dal numero di thread (logit identici al bit con 2 e 4 thread), quindi il
motore usa una squadra sua per la scrittura. In modalità server confronta la squadra migliore finora con una
di un thread in meno, a blocchi di 16 token alternati due volte (8, 7, 8, 7); passa alla più piccola solo se
è più veloce del 2%, e non scende sotto i tre quarti dei core. Ogni confronto finisce nel log (`writing:`),
la scelta pure (`writing with N threads`); `GEMMA4_DECODE_THREADS` la fissa a mano.

Sul Ryzen ha confrontato 8 thread (167 ms a token) con 7 (161 ms), poi 7 (155 ms) con 6 (155 ms), e ha tenuto
7: circa 6,4 token/s a regime contro 6,0. A quel punto le moltiplicazioni leggono i pesi a circa 31 GB/s,
vicino a quello che dà la RAM DDR4 di un Ryzen con un solo chiplet: per scrivere più in fretta servono pesi
più leggeri, non altri thread.

Due versioni precedenti hanno sbagliato sullo stesso Ryzen, e spiegano queste regole. La prima misurava 8
token di una squadra e poi 8 dell'altra: il PC era occupato subito dopo l'installazione (una richiesta a
1,5 token/s, la stessa poco dopo a 5,9) e ha tenuto 8 thread. La seconda alternava le squadre token per
token: così 4 thread sembravano veloci quanto 8 (156 contro 164 ms a token), ma tenuti per una risposta
intera ne hanno impiegati circa 240, cioè 4,2 token/s. Su Windows il motore chiede anche al sistema di non
rallentarlo come processo in background (EcoQoS di Windows 11).

**Un E4B più leggero? (17 dicembre).** Unsloth pubblica l'E4B solo in varianti "UD". Misurate sullo stesso
testo clinico (4 blocchi da 256 token), contro la UD-Q8_K_XL come riferimento quasi senza perdite: KL medio
tra le distribuzioni del token successivo, quante volte il token più probabile coincide, e quanti GB di
matrici si leggono a ogni token.

| Variante | File | Matrici lette a ogni token | KL dal Q8 | Stesso token più probabile | Perplessità |
|---|---|---|---|---|---|
| UD-Q8_K_XL (riferimento) | 8,71 GB | | 0 | 100% | 8,48 |
| **UD-Q4_K_XL (attuale)** | 5,13 GB | 3,32 GB | 0,010 | 96,5% | 8,80 |
| UD-Q3_K_XL | 4,59 GB | 3,07 GB | 0,025 | 95,1% | 8,73 |
| UD-IQ3_XXS | 3,76 GB | 2,55 GB | 0,054 | 91,3% | 8,72 |

La perplessità su circa 500 token è troppo rumorosa per distinguerle: le differenze vere le mostra il KL.
La Q3_K_XL risparmia soprattutto sulla tabella degli embedding per strato, di cui a ogni token si legge una
riga sola, quindi legge solo il 7% di byte in meno per una divergenza due volte e mezzo più alta. La
IQ3_XXS legge il 23% in meno, ma si allontana dal riferimento cinque volte più dell'attuale e sceglie un
token diverso una volta su undici invece che su ventinove. Sul server di prova (4 core, motore AVX2 come
quello di Windows) le tre scrivono alla stessa velocità, 6,1 token/s, perché lì il limite è il calcolo;
sul Ryzen 7 5800X3D (7 thread, motore AVX2) la IQ3_XXS scrive a 8,3 token/s contro 6,9-7,2 dell'attuale,
il 18% in più. Non basta a giustificare una divergenza cinque volte più alta in un uso clinico: resta il
modello attuale, e la IQ3_XXS non entra nell'installatore.

**Il 26B sul Ryzen (17 dicembre).** Con 32 GB di RAM l'installatore tiene in RAM tutti i 128 esperti per strato
(14,5 GB): il 26B scrive a 4,5-4,6 token/s, contro i 6,4 dell'E4B. Alla prima domanda (farmaci con eGFR
35) ha però ragionato per tutti i 2.048 token che goose concede a una risposta senza arrivare alla
risposta: quasi 8 minuti e un errore. Riproposta, ha risposto (1.181 token in 4 minuti e mezzo); il turno
di sistema è stato riletto da disco in 0,3 s, perché il ragionamento lungo aveva spinto lo stato in
memoria oltre ciò che si può riavvolgere.

**Un tetto al ragionamento.** Superati `GEMMA4_THINK_BUDGET` token di ragionamento (512 di default) il motore
scrive `<channel|>` al posto del modello, chiudendo il pensiero, e il modello prosegue con la risposta o
con la chiamata allo strumento. Sulla richiesta vera di goose con l'E4B: senza tetto 231 token di
ragionamento e poi `cat referto.txt`, 81 s; con un tetto di prova di 64 la stessa chiamata in 16 s. La
riga di ogni richiesta nel log dice ora quanti token erano ragionamento e se il tetto li ha tagliati.

**Due modelli, scelti dal compito (17 dicembre).** Nessun modello di decisione davanti alle richieste:
ogni comando chiede un profilo, "veloce" (E4B: chat, schede) o "clinico" (26B: `medagent referto`,
`medagent --clinico`), e un router locale (`pacchetto/router.py`, solo libreria standard di Python) su
127.0.0.1:8000 accende il modello giusto, ognuno con il suo `coli serve` su una porta propria. Tiene
accesi insieme i modelli che stanno nella RAM lasciando 8 GB al resto del PC (E4B circa 4 GB, 26B da
4,5 a 18 secondo gli esperti in RAM); altrimenti spegne quello fermo prima di accendere l'altro, e una
richiesta per l'altro modello aspetta che quello acceso finisca la sua. Anche `avvia`, `ferma` e `stato`
sono nel router, una volta sola per Windows, macOS e Linux. Provato qui con 15 GB di RAM, dove i due si
alternano: accensione, scambi nei due sensi, richieste contemporanee, spegnimento, installazione da zero.
Sul Ryzen (64 GB) il router ha tenuto accesi entrambi i modelli; `medagent referto` sul 26B in 82 s.

**Il consulto clinico deciso dal modello veloce: non affidabile con l'E4B.** `pacchetto/consulto.py` è un
server MCP (solo libreria standard) con lo strumento `consulto_clinico`: il modello veloce lo chiama con la
domanda e i dati del caso, risponde il clinico attraverso il router, il parere arriva al medico per intero
(goose mostra il contenuto con `audience: user`) e al modello veloce solo una nota; il consulente ricorda
gli scambi della sessione. Il server funziona; è la decisione dell'E4B a non reggere. Sette prove con la
stessa domanda clinica in goose:

| Prova | Come | Esito |
|---|---|---|
| 1 | regola nell'estensione, temperatura 0,7 | nessuna chiamata; ragionamento tagliato a 512, poi la stessa frase in loop fino a 2.048 token |
| 2 | regola nel prompt di sistema, il parere visibile anche al modello | chiamata giusta; poi il parere riscritto per intero (77 s in più) |
| 3 | il modello vede solo una nota con istruzioni | chiamata giusta; la nota ricopiata come risposta |
| 4 | nota neutra | chiamata richiesta di nuovo, in loop |
| 5 | nota "consulto concluso" | nessuna chiamata: chiede la lista dei farmaci |
| 6 | regola in testa al prompt, temperatura 0,2 | **giusta**: una chiamata, poi una frase (132 s) |
| 7 | come la 6, un'altra domanda (INR 3,8 in warfarin) | chiamata giusta, poi richiesta identica sei volte |

Un modello da 4B non sceglie in modo costante quando chiedere aiuto e quando fermarsi, che è proprio
il rischio di affidare la scelta a un modello. L'estensione resta nel pacchetto ma spenta, e la scelta
per la chat la fa il medico: `medagent` apre la chat con il modello veloce (e lo ricorda in una riga),
`medagent clinico` con il clinico. Due cose
nate dalle prove restano accese: il motore chiude un turno che si ripete in loop (lo stesso blocco
di token tre volte di fila), e goose usa temperatura 0,2.

**La scheda video e un secondo motore (17 dicembre).** Il motore Gemma 4 del fork resta sul
processore; per le schede video gli si affianca llama.cpp, scelto dopo una scansione del PC e una
misura. Il progetto, le misure e cosa manca sono in [hardware-e-motori.md](hardware-e-motori.md).
Sul server di prova, stessa richiesta e stessi pesi: il nostro motore legge a 63-66 token/s e
scrive a 6,6-7,4; llama.cpp v1.2.0 sul processore legge a 117-120 e scrive a 5,2-5,8.

**Le prime misure su una scheda video (19 dicembre).** Sul Ryzen 7 5800X3D con una RTX 4080 da
16 GB, con llama.cpp e CUDA: l'E4B tutto sulla scheda scrive a 127 token/s (sul processore, con il
nostro motore, 6,45: un referto tipico in 2,6 secondi invece di 59); il 26B con la parte densa
sulla scheda e una cache degli esperti più usati scrive a 105,7 token/s (5,66 sul processore), e
a 66 con la scheda "ridotta" a 8 GB, dove la ripartizione fissa a strati interi si ferma a 28.
Dettagli in [hardware-e-motori.md](hardware-e-motori.md).

**Non ancora fatto (in ordine di priorità):**

1. **Misure sul Mac dei kernel NEON**; sul PC Windows, la scrittura con i thread scelti dal motore.
2. **Il ragionamento in chat:** prima di ogni risposta o strumento il modello ragiona per 300-500 token
   (circa un minuto qui). Si vede mentre si forma, ma resta tempo.
3. Catalogo di `coli setup`, modello operativo veloce (Gemma 4 E2B, stesso motore), goose Desktop.
4. Immagini (torre visiva di Gemma 4). I percorsi GPU nel nostro motore non servono più subito:
   sulle schede gira llama.cpp ([hardware-e-motori.md](hardware-e-motori.md)).

### Rischi specifici

1. **Licenza HAI-DEF**: i pesi di MedGemma non sono Apache. Redistribuirli dentro il pacchetto impone di
   propagare le restrizioni d'uso e una nota. Su Hugging Face i modelli MedGemma sono di solito "gated":
   bisogna accettare i termini con un account, il che complica un'installazione da un clic. I repository
   `unsloth/medgemma-2-E4B-it-GGUF` e `unsloth/medgemma-2-26B-A4B-it-GGUF` invece **non sono gated**: si
   scaricano senza account (verificato). La licenza resta HAI-DEF: conviene comunque il download al primo
   avvio, con l'accettazione esplicita dei termini da parte del medico, invece di includere i pesi nel
   pacchetto.
2. **Accettazione della PR**: se Colibri non la prende, resteremmo con un fork da mantenere. La fase 0 con
   llama.cpp è la rete di sicurezza.
3. **Velocità reale** sui PC più vecchi: le stime vanno confermate prima di promettere qualcosa ai medici.
4. **MDR**: il profilo clinico è comunque supporto alla decisione (vedi ricerca-iniziale.md, §8).

## Fonti

- Codice letto: `transformers` 5.27.1 (`models/gemma4/configuration_gemma4.py`, `modeling_gemma4.py`,
  `modeling_rope_utils.py`); [llama.cpp](https://github.com/ggml-org/llama.cpp) (`src/models/gemma4.cpp`,
  `conversion/gemma.py`, `src/llama-vocab.cpp`, `common/parsers/gemma4.cpp`); [Colibri](https://github.com/JustVugg/colibri)
  (`c/qwen36.c`, `CONTRIBUTING.md`, `c/tools/make_flint_tiny.py`, `ui/README.md`); [goose](https://github.com/aaif-goose/goose)
  (`crates/goose/src/recipe/mod.rs`, `agents/platform_extensions/summon.rs`, `declarative/definitions/llama_swap.json`);
  [llama-swap](https://github.com/mostlygeek/llama-swap) (`README.md`, `docs/config.example.yaml`)
- [Gemma 4 Technical Report](https://arxiv.org/pdf/2607.02770), [note di Sebastian Raschka su Gemma 4](https://sebastianraschka.com/blog/2026/gemma-4-release-notes.html),
  [Gemma 4: requisiti locali](https://vdf.ai/blog/gemma-4-on-premises-deployment/), [nomi dei modelli Gemma 4 spiegati](https://dev.to/shastraa_430/e2b-e4b-26b-a4b-the-gemma-4-model-names-finally-explained-2hjb)
- [MedGemma 2, Google Research](https://research.google/blog/introducing-medgemma-2-our-most-capable-open-model-for-health-ai-developers/),
  [MedGemma 2 su Unsloth](https://unsloth.ai/docs/models/medgemma-2), [MedGemma 2 con llama.cpp](https://www.mindstudio.ai/blog/medgemma-2-local-llama-cpp/),
  [termini HAI-DEF](https://developers.google.cn/health-ai-developer-foundations/terms)
