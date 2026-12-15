# Ricerca iniziale: agente AI locale per medici

*Stato al 15 dicembre 2026. Documento di lavoro: i punti marcati **[da verificare]** vengono da
fonti secondarie e vanno controllati sulla fonte primaria prima di decidere.*

## 0. In breve

| Domanda | Risposta |
|---|---|
| Quale agente usare? | **goose** (Agentic AI Foundation / Linux Foundation, Apache 2.0) come **distribuzione personalizzata**, non come fork da mantenere. Piano B: Hermes Agent (Nous Research, MIT). |
| Come colleghiamo Colibri? | Colibri espone già API compatibili OpenAI e Anthropic su `127.0.0.1:8000`. goose le usa con un provider "declarative" (`openai`), senza modificare il codice. |
| Come usa i gestionali del medico? | Con un server MCP di automazione Windows che legge l'**albero di accessibilità** (Windows-MCP, MIT). Così basta un modello piccolo e solo testo. Quando l'albero è vuoto si passa a un modello con visione. |
| Quali modelli? | Piccoli e veloci (Ternary-Bonsai 4B/9B, LFM3-VL-2B) per l'interfaccia, Qwen3.6/Qwen4-35B-A3B per il ragionamento generale. Per la medicina: MedPsy-4B (Qwen3), Baichuan-M3-235B (qwen3moe, in streaming dal disco). **MedGemma 2 non gira su Colibri** (Gemma 4 non è supportato). |
| Il vero ostacolo? | **Normativo, non tecnico.** Un software che "supporta la diagnosi" è quasi certamente un dispositivo medico (MDR, regola 11, classe IIa o superiore) e un sistema AI ad alto rischio (AI Act). Conviene partire con funzioni non diagnostiche. |

## 1. Obiettivo e vincoli

- Un **pacchetto scaricabile** che il medico installa con un doppio clic e che contiene già tutto: agente, motore LLM, modelli, strumenti.
- **Privacy al primo posto**: nessun dato del paziente lascia il PC (o la rete dello studio), e il medico deve poterlo **verificare**.
- **Niente software da mantenere in proprio**: si compone e si configura software esistente, governato da altri.
- Due tipi di modello:
  1. **piccoli e veloci**, per agire nelle interfacce grafiche dei software che il medico usa già (cartella clinica, ricette, prenotazioni);
  2. **specializzati in medicina**, per analisi e supporto alla decisione.

## 2. Colibri: cosa offre e dove si ferma

Repository: [JustVugg/colibri](https://github.com/JustVugg/colibri), v2.4, Apache 2.0, ultimo commit
analizzato il 6 dicembre 2026. È un motore di inferenza in C puro, con un file per famiglia di modelli. Tiene in RAM la parte densa dei
modelli mixture-of-experts e legge gli esperti dal disco quando servono. Con un PC normale si possono quindi
usare anche modelli enormi, lentamente.

**Utile per noi:**

- **API pronte**: `/v1/chat/completions` (OpenAI), `/v1/messages` (Anthropic), tool calling su quasi tutti
  i motori, immagini in ingresso su alcuni modelli. Ascolta su `127.0.0.1` di default, con `COLI_API_KEY`
  opzionale.
- **Setup in un passo** (`START-HERE.bat` / `start-here.sh`): misura RAM, banda, disco e GPU e consiglia il
  modello. Il download riprende da dove si era fermato. Ci sono binari precompilati per Windows (CPU, Vulkan, CUDA).
- **App desktop** (Tauri) e **server MCP** (`coli mcp`) per installare, avviare e fermare i modelli con
  chiamate di tool. L'agente potrebbe quindi gestire da sé i propri modelli.
- **Agenti già provati dall'autore** contro Colibri: Hermes Agent, OpenClaw, Cline, opencode
  (`docs/api.md`, sezione "Agents").
- **System One** (`POST /v1/systemone`): domande chiuse con la probabilità di ogni opzione e una confidenza.
  Il modello non può rispondere fuori dalla lista. Serve per classificazioni e triage, dove "non sono sicuro"
  diventa un numero con una soglia. I modelli decisionali nativi sono solo in inglese, ma qualunque modello
  di chat può rispondere in modalità "scoring", anche in italiano.
- **Più conversazioni contemporanee** (`--kv-slots`) e riuso del prefisso tra i turni: il secondo turno di un
  agente rilegge solo la parte nuova.

**Limiti da conoscere:**

- **Architetture supportate** (`docs/gguf.md`): Qwen3 / 3.5 / 3.6 / 3.8 / 4, GLM-5.x, DeepSeek V4, MiMo, Kimi
  K3, Inkling, OLMoE, LFM3, Flint, Muse Spark, Mistral-Large-4. **Non ci sono Gemma né Llama**: MedGemma
  (tutte le versioni) e i modelli medici basati su Llama non girano. `coli import` rifiuta le altre architetture.
- **La velocità di prefill su CPU** è il collo di bottiglia per gli agenti. L'autore ha misurato circa 35 token/s
  di prefill con Qwen3.6-35B-A3B su un Ryzen 7 8700GE. I 13.753 token della prima richiesta di Hermes Agent
  hanno richiesto **6 minuti e mezzo**. Su un PC da ufficio senza GPU servono quindi modelli piccoli,
  pochi tool esposti, oppure una GPU.
- **La ricerca web della chat** di Colibri passa da DuckDuckGo (o SearXNG). Nel pacchetto va spenta.
- **Bus factor**: è un progetto giovanissimo e velocissimo (CHANGELOG di 225 KB), con un solo titolare del copyright.
  Mitigazione: l'agente parla con un'API standard, quindi il motore si può sostituire (llama.cpp, Ollama)
  senza toccare il resto.

## 3. L'agente: confronto dei candidati

Verificato sui repository ufficiali (licenza e data dell'ultimo commit al 15/12/2026):

| Progetto | Licenza | Ultimo commit | Governance | Desktop Windows | Pro | Contro |
|---|---|---|---|---|---|---|
| **[goose](https://github.com/aaif-goose/goose)** | Apache 2.0 | 15/12/2026 | Agentic AI Foundation (Linux Foundation) | Sì (Electron), anche macOS e Linux | **Guida ufficiale alle "custom distributions"**: provider preconfigurato, estensioni MCP incluse, *recipes*, branding, telemetria disattivabile. Nato attorno a MCP. Espone ACP per cambiare UI in futuro. | La telemetria PostHog va disattivata (`GOOSE_DISABLE_TELEMETRY=1`). Non è mai stato provato con Colibri. |
| **[Hermes Agent](https://github.com/NousResearch/hermes-agent)** | MIT | 15/12/2026 | Nous Research (azienda) | Sì, nativo e Hermes Desktop | Testato dall'autore di Colibri. Memoria, skill che si auto-migliorano, cron, MCP, sottoagenti. | Pensato per i gateway di messaggistica (Telegram, WhatsApp…), un rischio privacy da disattivare. Prompt iniziale pesante (13,7k token, 27 tool). Le skill che si riscrivono da sole sono difficili da validare in ambito clinico. Spinge il Nous Portal (cloud). |
| **[OpenClaw](https://github.com/openclaw/openclaw)** | MIT | 15/12/2026 | OpenClaw Foundation (501c3) | Sì | Comunità enorme, testato con Colibri, plugin e skill. | Prima di tutto un assistente multicanale (20+ chat). Controllo aggiornamenti e telemetria attivi di default. Diverse fonti segnalano problemi di sicurezza. |
| **[Agent S](https://github.com/simular-ai/Agent-S)** | Apache 2.0 | 13/12/2026 | Simular (azienda) | Sì, installer `.exe` | Specialista del *computer use*, con modalità totalmente locale con Ollama. | È un prodotto verticale per il computer use, non una piattaforma generale da estendere. |
| **[UFO²/UFO³](https://github.com/microsoft/UFO)** | MIT | 14/10/2026 | Microsoft Research | Solo Windows | Integrazione profonda con Windows (UIA, Win32, COM), rilevamento ibrido UIA + visione. | È un progetto di ricerca, meno attivo. Configurazione pensata per OpenAI e Azure. |
| **[UI-TARS Desktop](https://github.com/bytedance/UI-TARS-desktop)** | Apache 2.0 | 09/10/2026 | ByteDance | Sì | Agente GUI basato sulla visione. | Ultima release importante a fine 2025, legato ai modelli UI-TARS e Doubao. |

### Raccomandazione: goose come "distribuzione", non come fork

Il punto decisivo è che goose **prevede ufficialmente** le distribuzioni personalizzate
([CUSTOM_DISTROS.md](https://github.com/aaif-goose/goose/blob/main/CUSTOM_DISTROS.md)). Quasi tutto quello
che ci serve si fa **con la sola configurazione**:

| Cosa | Dove | Codice da mantenere |
|---|---|---|
| Colibri come modello predefinito | `init-config.yaml` + provider declarative (`engine: openai`, `base_url: http://127.0.0.1:8000/v1`) | nessuno |
| Strumenti medici e di automazione | estensioni MCP in `config.yaml` / `bundled-extensions.json` | solo i nostri server MCP |
| Flussi guidati ("prepara la lettera per lo specialista", "riassumi questi referti") | *recipes* YAML | nessuno |
| Nome, icona, testi, provider cloud nascosti | `ui/desktop/` (branding) | una patch piccola, da ribasare a ogni release |
| Telemetria e aggiornamenti | variabili d'ambiente nel launcher | nessuno |

Il "fork" si riduce a un repository di configurazione più una patch di branding. Il resto è upstream,
mantenuto dalla fondazione. Se un giorno goose non andasse più bene, le estensioni MCP e le recipe si portano
quasi tali e quali su Hermes Agent o OpenClaw, che parlano anch'essi MCP.

## 4. Agire nelle interfacce grafiche dei gestionali

Due strategie, da combinare:

1. **Albero di accessibilità (prima scelta).**
   [Windows-MCP](https://github.com/CursorTouch/Windows-MCP) (MIT, ultimo commit 14/12/2026) legge
   l'albero UI Automation della finestra attiva e lo passa al modello come testo: nomi, ruoli, stati dei
   controlli. **Non serve un modello con visione**: un modello piccolo da 4-9B basta, e da un clic al
   successivo passano 0,2-0,5 s più il tempo dell'LLM. Alternative: FlaUI-MCP, uiautomation-mcp.
   - ⚠️ Ha la telemetria **attiva di default**: va spenta con `ANONYMIZED_TELEMETRY=false` e
     `POSTHOG_API_KEY=""`.
   - ⚠️ I programmi che non espongono UI Automation (alcuni gestionali vecchi in Delphi o VB6, finestre
     disegnate a mano) mostrano un albero vuoto. **Va provato sui gestionali reali dei medici target**:
     è il primo esperimento da fare.
2. **Visione (fallback).** Si manda lo screenshot a un modello che vede: LFM3-VL-2B in Colibri, oppure
   Qwen3.8-27B o Qwen4-35B-A3B con le immagini. Qwen3.5 ha capacità GUI native: il 9B è dichiarato a 65,2 su
   ScreenSpot Pro **[da verificare]**. In alternativa si delega ad Agent S come sottoagente.

Un'alternativa migliore della GUI, quando esiste, sono le **API o gli export** del gestionale (HL7/FHIR,
cartelle condivise, stampanti virtuali PDF). Vanno censiti per ogni software target.

## 5. Modelli

### Compatibili con Colibri oggi

| Ruolo | Modello | Architettura | Download | RAM | Velocità misurata (CPU) | Licenza |
|---|---|---|---|---|---|---|
| GUI e azioni rapide | **Ternary-Bonsai-2-4B** | qwen35 (ternario) | 1,2 GB | 3-4 GB | 35-39 tok/s | Apache 2.0 |
| GUI e azioni rapide | **Ternary-Bonsai-2-9B** | qwen35 (ternario) | 2,6 GB | 4-6 GB | 22-23 tok/s | Apache 2.0 |
| GUI con visione | **LFM3-VL-2B** | lfm3 | ~2 GB | ~2 GB | 34 tok/s | LFM Open License v1.0 **[verificare i limiti commerciali]** |
| Ragionamento generale | **Flint** (40B, 2,5B attivi) | qwen36 | 18-25 GB | 7-28 GB | 10-24 tok/s | Apache 2.0 |
| Ragionamento generale e immagini | **Qwen4-35B-A3B** / Qwen3.6-35B-A3B | qwen38 / qwen36 | 23-37 GB | 10-28 GB | 6-13 tok/s (80-130 con GPU) | Apache 2.0 |
| Medico, piccolo | **MedPsy-4B** (QVAC/Tether, da Qwen3-4B-Thinking) | qwen3 | 2,7 GB (Q4_K_M) | ~4 GB | atteso come un 4B | Apache 2.0, ma "per ricerca ed educazione" e dataset CC-BY-NC **[verificare]** |
| Medico, piccolo | **II-Medical-8B** (Intelligent Internet, da Qwen3-8B) | qwen3 | ~5 GB | ~6-8 GB | atteso come un 8B | Apache 2.0; la scheda lo dichiara non adatto all'uso medico |
| Medico, grande (seconda opinione asincrona) | **Baichuan-M3-235B** | qwen3moe (tag Ollama) **[verificare la base]** | ~144 GB (Q4_K_M) | 16-32 GB + NVMe | lento, in streaming dal disco | **[verificare]** |

Le velocità sono quelle misurate dall'autore di Colibri su un Ryzen 7 8700GE o un i5-13500, che sono **più
veloci** di un PC da ufficio tipico.

### Non compatibili con Colibri (oggi)

- **MedGemma 2** (Google, presentato all'inizio di dicembre 2026): basato su **Gemma 4**, taglie 26B MoE (4B
  attivi) ed E4B per i dispositivi, con tool calling medico nativo. Sarebbe il candidato più naturale per la
  parte medica, ma Colibri non ha un motore Gemma. La licenza è **HAI-DEF**, non Apache: impone restrizioni
  d'uso da propagare a valle e una nota obbligatoria nelle redistribuzioni, ed esclude gli usi che renderebbero
  Google "fabbricante" di un dispositivo medico. Opzioni:
  1. chiedere o finanziare un motore Gemma 4 upstream in Colibri (resta mantenuto da loro);
  2. includere **llama.cpp** come secondo backend solo per MedGemma (sempre API OpenAI, l'agente non cambia);
  3. aspettare.

### Avvertenza sui modelli medici

Tutti i benchmark citati sono **dichiarati dagli autori**. Nessuno di questi modelli è validato per l'uso
clinico né in italiano. Prima di qualunque uso reale serve una valutazione locale su casi italiani, con un
medico che giudica (vedi §9).

## 6. Componenti di contorno (già esistenti)

| Esigenza | Opzioni locali | Note |
|---|---|---|
| Dettatura e trascrizione della visita | Whisper large-v3-turbo, NVIDIA Parakeet TDT 0.6B v3, Voxtral Mini 4B Realtime (Mistral), fine-tune italiani di Whisper | Colibri non fa ASR, quindi serve un componente a parte (es. whisper.cpp). Manca un benchmark sul lessico medico italiano. |
| Pseudonimizzazione (nomi, CF, indirizzi) | **OpenMed PII Italian** (Apache 2.0, 110M-568M, F1 fino a 97,3% dichiarato, gira su CPU) | Utile prima di loggare e prima di qualunque uscita opzionale verso il cloud. |
| Scribe esistenti da cui prendere idee | [Open Medical Scribe](https://github.com/birgermoell/open-medical-scribe) (MIT, totalmente locale), [FreeScribe](https://github.com/ClinicianFOCUS/FreeScribe) (AGPL, fermo ad agosto 2025) | L'AGPL di FreeScribe è incompatibile con un pacchetto chiuso: va solo studiato. |

## 7. Privacy: l'architettura

Principio: **"locale" non basta, deve essere "locale e verificabile"**. Tutti i componenti analizzati
mandano qualcosa all'esterno con le impostazioni di default:

| Componente | Cosa esce di default | Come si spegne |
|---|---|---|
| goose | telemetria PostHog, controllo aggiornamenti | `GOOSE_DISABLE_TELEMETRY=1`, updater puntato al nostro repository o disattivato |
| Windows-MCP | telemetria PostHog (`us.i.posthog.com`) | `ANONYMIZED_TELEMETRY=false`, `POSTHOG_API_KEY=""` |
| Colibri | ricerca web della chat (DuckDuckGo), download dei modelli da Hugging Face | UI di Colibri non usata o ricerca disattivata; modelli scaricati una volta con checksum, o da USB |
| OpenClaw (se scelto) | controllo aggiornamenti giornaliero con dati di piattaforma | `update.checkOnStart: false` |

Misure del pacchetto:

1. **Tutto su `127.0.0.1`**, con `COLI_API_KEY` casuale generata all'installazione.
2. **Firewall in uscita** (Windows Firewall): regole che bloccano l'egress di tutti i binari del pacchetto,
   come difesa in profondità se una configurazione sfugge.
3. **Autotest "modalità offline"** visibile al medico: un pulsante che verifica che nessun processo del
   pacchetto apra connessioni verso l'esterno.
4. **Nessun provider cloud nell'interfaccia** (rimossi o nascosti nella distribuzione).
5. **Cifratura del disco** (controllo BitLocker all'avvio) e conservazione limitata delle sessioni.
6. **Registro di audit locale**: chi ha chiesto cosa, quale modello ha risposto, quali azioni ha compiuto
   l'agente nella GUI. Serve per la responsabilità professionale e per la L. 132/2025.
7. **Conferma umana** prima di ogni azione che scrive nel gestionale (goose ha già le approvazioni dei tool).

Per il GDPR: se il trattamento resta sul PC del medico (titolare), sparisce il responsabile esterno e sparisce
il trasferimento extra-UE. Restano gli obblighi del titolare: probabilmente una DPIA (art. 35, dati sanitari più
tecnologia nuova), l'informativa e la sicurezza. Il pacchetto può fornire un **modello di DPIA precompilato**.

## 8. Normativa: il punto che decide la strategia

- **MDR (Reg. UE 2017/745), regola 11**: il software che fornisce informazioni usate per decisioni
  diagnostiche o terapeutiche è un dispositivo medico, di classe **IIa** o superiore (IIb se l'errore può causare
  un grave peggioramento). Conta la **destinazione d'uso dichiarata e reale**, non i disclaimer: se in pratica
  influenza la diagnosi, rientra. La distribuzione gratuita non esclude l'applicazione se avviene
  nell'ambito di un'attività commerciale ("a titolo oneroso o gratuito"). Servirebbero marcatura CE con
  organismo notificato, QMS ISO 13485, IEC 62304, valutazione clinica e sorveglianza post-market.
- **AI Act (Reg. UE 2024/1689)**: un sistema AI che è (o è componente di) un dispositivo medico soggetto a
  organismo notificato è ad **alto rischio**. Con il *Digital Omnibus* (indicato come Reg. UE 2026/1744
  **[da verificare]**) gli obblighi per i dispositivi medici scattano dal **2 agosto 2028** e per l'Allegato III
  dal 2 dicembre 2027. Le date sono cambiate, gli obblighi no.
- **Legge italiana sull'IA (L. 132/2025), art. 7**: l'IA in sanità è un supporto, **la decisione resta al
  medico**. Il paziente va informato dell'uso dell'IA. I sistemi devono essere affidabili, verificati e
  aggiornati periodicamente. Non si può condizionare l'accesso alle prestazioni con criteri discriminatori.
- **Linee guida da leggere**: MDCG 2019-11 (qualifica del software) e MDCG 2025-6 / AIB 2025-1 (interfaccia
  tra MDR e AI Act).

**Strategia consigliata in due fasi:**

1. **Fase 1: assistente di produttività, non dispositivo medico.** Burocrazia del gestionale tramite GUI,
   dettatura e bozze di lettere o certificati che il medico rilegge, riassunti di documenti che il medico
   stesso ha fornito, ricerca nei propri documenti, promemoria. Destinazione d'uso scritta con cura, **nessuna
   funzione che suggerisce diagnosi o terapie**, nessun modello "medico" attivo di default. Anche qui il
   confine è sottile (i riassunti clinici possono diventare supporto decisionale): **serve un parere di un
   consulente regolatorio prima del rilascio.**
2. **Fase 2: moduli di supporto diagnostico**, solo dentro un percorso MDR e AI Act, oppure come uso
   dichiaratamente di ricerca o formazione in contesti controllati (sperimentazioni ex art. 8 L. 132/2025).

## 9. Profili hardware

| Profilo | Macchina | Cosa ci gira bene |
|---|---|---|
| Minimo | PC da ufficio, 16 GB RAM, senza GPU | Bonsai-4B/9B o LFM3-VL-2B per la GUI e la dettatura; il modello medico piccolo caricato a richiesta. Il prefill lento impone prompt corti e pochi tool. |
| Consigliato | 32 GB RAM + GPU da 12-16 GB, oppure mini-PC con RAM unificata (Ryzen AI Max, Apple Silicon) | Qwen4-35B-A3B in versione IQ3 (14 GB di pesi sulla scheda; 79-132 tok/s misurati su una scheda da 24 GB), modello piccolo sempre attivo |
| Studio associato / medicina di gruppo | Una workstation (64+ GB, GPU, NVMe) nella LAN dello studio | Un solo `coli serve` con `--kv-slots` per più medici, `COLI_API_KEY`, TLS, `--allowed-host`. Anche Baichuan-M3 in streaming. |

## 10. Architettura proposta

```
┌──────────────────────── PC del medico (nessuna connessione in uscita) ───────────────────────┐
│                                                                                              │
│  [App desktop "med-agent"]  = distribuzione di goose (branding, recipes, niente cloud)        │
│        │  API OpenAI (localhost + chiave)                     │  MCP (stdio)                  │
│        ▼                                                       ▼                              │
│  ┌──────────────┐  ┌──────────────┐                ┌───────────────────────────────┐          │
│  │ coli serve   │  │ coli serve   │                │ Windows-MCP (accessibilità)   │──▶ GUI   │
│  │ :8000 veloce │  │ :8001 grande │                │ PII-MCP (OpenMed italiano)    │ gestion. │
│  │ Bonsai/LFM3  │  │ Qwen4/medico │                │ Dettatura (whisper.cpp)       │          │
│  └──────────────┘  └──────────────┘                │ Audit-log MCP (locale)        │          │
│        ▲ coli mcp: avvio/stop/cambio modello       │ colibri MCP (gestione modelli)│          │
│                                                    └───────────────────────────────┘          │
│  Firewall in uscita: blocca tutti i binari del pacchetto · BitLocker · log di audit           │
└──────────────────────────────────────────────────────────────────────────────────────────────┘
```

Colibri esegue un modello per processo: due `coli serve` su porte diverse, uno piccolo sempre attivo e uno
grande caricato a richiesta, entrano in 16 GB solo se il secondo è piccolo, per esempio Bonsai-4B (1,2 GB)
più MedPsy-4B (2,7 GB).

## 11. Rischi aperti

1. **Accessibilità dei gestionali italiani**: se i software target non espongono UI Automation, serve la
   visione, quindi modelli più grossi e più lenti.
2. **Prestazioni su PC reali**: le misure di Colibri vengono da macchine più veloci della media.
3. **Licenze dei modelli medici**: MedPsy ("research and educational"), HAI-DEF di MedGemma, Baichuan-M3,
   LFM Open License. Vanno lette per intero prima di redistribuire i pesi nel pacchetto. L'alternativa è far
   scaricare i pesi all'utente da una lista.
4. **Normativa**: senza un parere regolatorio la fase 1 rischia di diventare un dispositivo medico di fatto.
5. **Dipendenza da Colibri**: va mitigata tenendo l'agente agnostico rispetto al backend (API OpenAI).
6. **Qualità in italiano** dei modelli piccoli, sia per la GUI sia per i testi clinici.

## 12. Prossimi passi proposti

1. **Prova di integrazione**: goose desktop con un provider declarative verso `coli serve` e Bonsai-4B, poi
   Qwen3.6. Misurare la dimensione del prompt di sistema di goose e i tempi di prefill su un PC da 16 GB.
2. **Prova GUI**: Windows-MCP su 2-3 gestionali usati dai medici target, per vedere cosa espone l'albero di
   accessibilità.
3. **Bozza della distribuzione**: repository con `init-config.yaml`, estensioni e una prima recipe, più uno
   script di build per Windows.
4. **Set di valutazione**: 30-50 casi clinici italiani anonimi o sintetici, giudicati da un medico, per
   confrontare MedPsy-4B, II-Medical-8B e Qwen4-35B-A3B (ed eventualmente MedGemma 2 via llama.cpp).
5. **Parere regolatorio** sulla destinazione d'uso della fase 1.

## Fonti

**Repository e documentazione letti direttamente** (dicembre 2026):

- Colibri: [README](https://github.com/JustVugg/colibri), `docs/api.md`, `docs/gguf.md`, `docs/qwen36.md`, `docs/MCP_SERVER.md`, `desktop/README.md`, `ui/web.py`
- goose: [README](https://github.com/aaif-goose/goose), [CUSTOM_DISTROS.md](https://github.com/aaif-goose/goose/blob/main/CUSTOM_DISTROS.md), `ui/desktop/src/built-in-extensions.json`
- [Hermes Agent](https://github.com/NousResearch/hermes-agent), [OpenClaw](https://github.com/openclaw/openclaw), [Agent S](https://github.com/simular-ai/Agent-S), [UFO](https://github.com/microsoft/UFO), [UI-TARS-desktop](https://github.com/bytedance/UI-TARS-desktop), [Windows-MCP](https://github.com/CursorTouch/Windows-MCP)

**Fonti web** (in parte secondarie):

- Agenti: [Hermes Agent](https://hermes-agent.nousresearch.com/), [Linux Foundation, Agentic AI Foundation](https://www.linuxfoundation.org/press/linux-foundation-announces-the-formation-of-the-agentic-ai-foundation), [TechCrunch su AAIF](https://techcrunch.com/2025/12/09/openai-anthropic-and-block-join-new-linux-foundation-effort-to-standardize-the-ai-agent-era/), [TechRadar su OpenClaw](https://techradar.com/pro/what-is-openclaw), [Windows-MCP review](https://chatforest.com/reviews/windows-mcp-server/)
- Modelli GUI: [WinDOM](https://arxiv.org/html/2606.25964), [GroundGUI](https://arxiv.org/pdf/2610.19100), [Qwen-UI-Agent tech report](https://tongyi-mai.github.io/Qwen-UI-Agent/Qwen-UI-Agent-Technical-Report.pdf), [Best local vision models 2026](https://vdf.ai/blog/best-local-vision-models/)
- Modelli medici: [MedGemma 2, Google Research](https://research.google/blog/introducing-medgemma-2-our-most-capable-open-model-for-health-ai-developers/), [MedGemma 2, Google blog](https://blog.google/innovation-and-ai/technology/health/medgemma-2?latest=1), [Health AI Developer Foundations](https://developers.google.com/health-ai-developer-foundations), [HAI-DEF terms](https://developers.google.cn/health-ai-developer-foundations/terms), [Neurohive su MedGemma 2](https://neurohive.io/en/news/medgemma-2-google-open-medical-model-gemma-4/), [MedPsy paper](https://arxiv.org/pdf/2611.02011), [QVAC MedPsy blog](https://huggingface.co/blog/qvac/medpsy), [ai-tldr su MedPsy](https://ai-tldr.dev/releases/tether-qvac-medpsy/index.md), [Baichuan-M3 tech report](https://arxiv.org/abs/2602.06570v1), [Baichuan-M3 su Ollama](https://ollama.com/baichuan-inc/baichuan-m3-235b), [Neurohive su Baichuan-M3](https://neurohive.io/en/state-of-the-art/baichuan-m3-an-open-medical-model-that-conducts-consultations-like-a-real-doctor-and-outperforms-gpt-5-2-on-benchmarks/), [Best medical LLM 2026](https://vdf.ai/blog/best-medical-llm/)
- Trascrizione e PII: [Parakeet vs Whisper (OpenWhispr)](https://openwhispr.com/it/blog/parakeet-vs-whisper-vs-nemotron), [BuzzASR italian](https://huggingface.co/BuzzASR/italian), [OpenMed PII Italian](https://huggingface.co/OpenMed/OpenMed-PII-Italian-SuperMedical-Large-355M-v1-onnx-android), [Open Medical Scribe](https://birgermoell.github.io/open-medical-scribe/), [FreeScribe](https://github.com/ClinicianFOCUS/FreeScribe)
- Normativa: [L. 132/2025 su Normattiva](https://www.normattiva.it/eli/id/2025/09/25/25G00143), [FNOMCeO com. 92/2025](https://portale.fnomceo.it/wp-content/uploads/2025/09/COM-92-2025.pdf), [Agenda Digitale: AI Act e L. 132/2025 in sanità](https://www.agendadigitale.eu/sanita/ai-act-e-legge-132-2025-cosa-cambia-per-lia-in-sanita-e-per-i-dati-clinici/), [ItaliaOggi](https://www.italiaoggi.it/diritto-e-fisco/privacy/ia-in-medicina-arrivano-i-paletti-la-responsabilita-resta-ai-medici-iyon6870), [Gibson Dunn sull'Omnibus AI Act](https://www.gibsondunn.com/eu-ai-act-omnibus-agreement-postponed-high-risk-deadlines-and-other-key-changes/), [AI Act per dispositivi medici (Healthseed)](https://www.healthseed.vc/insights/vital-signs-ai-healthcare-august-2026), [LLM per documentazione clinica e MDR (BioLaw)](https://teseo.unitn.it/biolaw/en/article/view/3927), [Tandem Health: CDS e classe IIa](https://tandemhealth.ai/resources/knowledge/why-ai-clinical-decision-support-needs-mdr-class-iia), [Dorda: confini regolatori](https://dorda.at/en/news/regulatory-boundaries-age-health-ai)
