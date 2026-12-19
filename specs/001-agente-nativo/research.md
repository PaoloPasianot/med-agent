# Analisi: le funzioni di goose e cosa ne facciamo

*17 dicembre 2026. Sorgente letto: [goose](https://github.com/aaif-goose/goose) al commit `b7ebec5`
(17 dicembre 2026). I percorsi indicati sono relativi a quel repository.*

Questo documento risponde a una domanda: **quali funzioni di goose servono a un assistente che gira
sul PC di un medico con un modello locale lento, e come si rifanno con lo stack Microsoft?**

Ogni funzione ha una decisione:

- **Adottata**: la rifacciamo con lo stesso comportamento.
- **Adattata**: ci serve, ma il comportamento di goose non va bene per il nostro caso; è scritto come cambia e perché.
- **Rimandata**: utile, non in questa versione; resta fuori dal codice.
- **Scartata**: non serve o contraddice la [costituzione](../../.specify/memory/constitution.md).

La colonna *Requisito* rimanda a [spec.md](spec.md).

## 0. Il punto di partenza

MedAgent oggi usa goose in tre modi (`pacchetto/medagent`): `goose session` per la chat, `goose run -t`
per una domanda, `goose run --recipe` per le ricette. Intorno a goose il pacchetto ha dovuto
**spegnere** molte cose: telemetria, portachiavi, titoli automatici delle sessioni, dieci estensioni
su undici, le skill di altri agenti, la rete (con un proxy finto), e i log delle richieste che goose
scrive su disco con il testo dei documenti e che non si possono disattivare (il pacchetto li
cancella all'uscita). Rifare l'agente significa tenere il poco che si usa e non portarsi dietro il resto.

Tre fatti misurati guidano le scelte (vedi `docs/flusso-medico.md` §3):
il modello legge circa 55 token al secondo e ne scrive circa 7; il contesto è di 8192 token;
prima di usare uno strumento il modello ragiona per 300-500 token.

## 1. Il ciclo dell'agente

| Funzione di goose | Dove | Decisione | Come, con lo stack Microsoft | Requisito |
|---|---|---|---|---|
| Ciclo modello ↔ strumenti fino alla risposta finale | `crates/oi-kit-agent/src/machine.rs`, `inference.rs` | Adottata | `ChatClientAgent` di Microsoft Agent Framework sopra `FunctionInvokingChatClient` | FR-010 |
| Limite di turni (1000) con messaggio "continuo?" | `max_turns.rs` | Adattata | 10 iterazioni per richiesta: a 7 token al secondo mille turni non hanno senso | FR-010 |
| Strumenti di un turno eseguiti in parallelo | `mcp/batch.rs` | Adattata | Uno alla volta: ogni comando è una conferma del medico, e l'ordine conta | FR-011 |
| Errore di uno strumento, strumento sconosciuto, argomenti non validi tornano al modello come risultato | `tool_execution.rs`, `unhandled_tool_calls.rs` | Adottata | Risultato d'errore di `FunctionInvokingChatClient`; elenco degli strumenti nel messaggio | FR-011, FR-003 |
| Riparazione degli argomenti JSON malformati e dei nomi storpiati (`functions.x`) | `json.rs`, `mcp/mod.rs:430` | Adottata | Nel client del modello, prima di creare `FunctionCallContent` | FR-003 |
| Annullamento a metà: testo parziale conservato, strumenti in corso chiusi con un risultato "interrotto" | `machine.rs` | Adottata | `CancellationToken` fino al processo; `PersistPartialMessagesOnCancellation` | FR-012 |
| Risposta vuota o solo ragionamento: fino a 3 nuovi tentativi nascosti | `empty_response.rs`, `ops_thinking_recovery.rs` | Adattata | Nessun tentativo automatico (minuti ciascuno): avviso e pulsante *Riprova* | FR-013 |
| Coda di messaggi mentre l'agente lavora ("steer") | `ops_steer` | Rimandata | | |
| Sottoagenti, `delegate`, `/goal`, `/grind`, ricette con verifica e ripetizione | `summon.rs`, `ops_retry.rs` | Scartata | Moltiplicano le chiamate al modello (principio VI) | |
| Comandi `/…` nella conversazione | `slash_commands/` | Adattata | Solo nella riga di comando: `/esci`, `/nuova`, `/riassumi`, `/modo` | FR-090 |

## 2. Il modello (provider)

| Funzione di goose | Dove | Decisione | Come | Requisito |
|---|---|---|---|---|
| Decine di provider, catalogo dei modelli scaricato da `models.dev` a ogni avvio | `providers/`, `model_catalog.rs` | Scartata | Un solo provider: l'endpoint OpenAI-compatibile del motore locale. Il download non si può spegnere in goose (principio I) | FR-001 |
| Formato OpenAI chat completions in streaming | `formats/openai.rs` | Adottata | `IChatClient` proprio (`LocalChatClient`) con `HttpClient`, `System.Net.ServerSentEvents`, `System.Text.Json` | FR-002 |
| Ragionamento da `reasoning_content` / `reasoning` e dai tag `<think>`; mai rimandato ai server OpenAI-compatibili | `formats/openai.rs`, `thinking.rs` | Adottata | `TextReasoningContent`; il filtro dei tag lavora sul flusso | FR-002 |
| Uso dei token dal server (`include_usage`); il contesto occupato è il totale dell'ultima richiesta | `token_counter.rs` | Adottata | `UsageContent` | FR-004 |
| Conteggio con tiktoken quando il server non dà l'uso | `token_counter.rs` | Scartata | Il motore dà sempre l'uso; la stima a caratteri basta per la compattazione | |
| Classificazione degli errori; contesto superato riconosciuto dal testo | `http_status.rs` | Adottata | Il motore risponde con `code: context_length_exceeded` | FR-005 |
| Nuovi tentativi: 3, da 1 s raddoppiando fino a 30 s; anche gli errori 400 generici; mai a metà flusso | `retry.rs` | Adattata | Solo errori di rete e 5xx, e solo prima del primo token: un 400 non migliora riprovando | FR-005 |
| `max_tokens` non inviato se non configurato | `openai.rs` | Adattata | Sempre inviato (2048): il pacchetto di oggi lo imposta già | FR-006 |
| "Toolshim" per modelli senza strumenti nativi | `toolshim.rs` | Scartata | Il motore traduce da sé il formato di Gemma | |
| Sondaggio di `/v1/models` per il limite di contesto | `providers/` | Adattata | Solo per sapere se il modello è acceso; il contesto viene dalla configurazione del motore | FR-083 |

## 3. Il contesto

| Funzione di goose | Dove | Decisione | Come | Requisito |
|---|---|---|---|---|
| Indicatore del contesto occupato | CLI e desktop | Adottata | Soglie del desktop: 75% e 90% | FR-040 |
| Compattazione automatica all'80% con un riassunto scritto dal modello | `compaction/` | Adattata | Senza chiamare il modello: si tolgono prima i risultati degli strumenti più vecchi, poi i turni più vecchi (`ContextWindowCompactionStrategy`). Un riassunto costa minuti e arriverebbe quando il medico non l'ha chiesto | FR-041 |
| Compattazione a richiesta (`/compact`) | `compaction/` | Adottata | `SummarizationCompactionStrategy`, una chiamata, su richiesta del medico | FR-042 |
| "Contesto superato" dal server: compatta e riprova, al massimo 2 volte | `compaction/` | Adattata | Una volta sola | FR-043 |
| I messaggi vecchi restano visibili all'utente e nascosti al modello | `compaction/layout.rs` | Adottata | `CompactionProvider` cambia solo ciò che va al modello: la conversazione salvata resta intera | FR-041 |
| Output grande di uno strumento (oltre 200 000 caratteri) scritto in un file temporaneo mai cancellato | `large_response_handler.rs` | Adattata | Limite a 24 000 caratteri (testa e coda) e nessun file: un file temporaneo con dati del paziente che resta sul disco viola il principio I | FR-034 |
| Riassunto delle coppie chiamata/risultato | `ops_tool_pair` | Scartata | Altre chiamate al modello | |
| Contesto del turno (ora, cartella) in un messaggio a parte, saltato sotto i 32 000 token | `moim.rs` | Adattata | In coda al messaggio del medico, sempre: con 8192 token goose non lo manderebbe mai, e a un medico "oggi" serve | FR-014 |

## 4. I permessi e la sicurezza

| Funzione di goose | Dove | Decisione | Come | Requisito |
|---|---|---|---|---|
| Modalità `auto` (predefinita): tutto permesso | `goose_mode.rs` | Scartata | L'agente legge documenti arrivati da fuori: con `auto`, una frase in un PDF può diventare un comando (principio II) | FR-020 |
| Modalità `approve`: chiede per ogni strumento | `permission_inspector.rs` | Adottata | Modalità *Chiedi sempre* | FR-020 |
| Modalità `smart_approve`: un giudice LLM decide se la chiamata è di sola lettura | `permission_judge.rs` | Adattata | Modalità *Chiedi per le modifiche* (predefinita), ma decide una proprietà dichiarata dallo strumento, non il modello: il giudice costerebbe una chiamata in più a ogni strumento e userebbe lo stesso modello piccolo che deve sorvegliare | FR-020, FR-021 |
| `readOnlyHint` degli strumenti MCP vale come sola lettura | `permission_inspector.rs` | Adottata | Letto da `McpClientTool.ProtocolTool.Annotations` | FR-021 |
| Risposte: una volta, sempre, no, mai; "sempre" e "mai" salvati per nome di strumento | `tool_approval.rs`, `config/permission.rs` | Adattata | Uguale, ma "sempre" non esiste per la shell né quando c'è un avviso di rischio | FR-022, FR-023 |
| File dei permessi scritto in modo atomico; se è corrotto goose non parte | `config/permission.rs` | Adattata | Scrittura atomica; se è corrotto si mette da parte e si riparte chiedendo tutto | FR-023 |
| Testo del rifiuto dato al modello ("non riprovare… fermati") | `tool_execution.rs:107` | Adottata | Motivo della `ToolApprovalResponseContent`, in italiano | FR-024 |
| Scanner dei comandi pericolosi (30 espressioni), spento per default; se scatta chiede conferma | `security/patterns.rs` | Adattata | Sempre acceso, poche regole per Windows e Unix: la conferma c'è comunque, l'avviso la rende informata | FR-025 |
| Ispettore delle uscite di rete: registra gli URL nei log | `egress_inspector.rs` | Adattata | Un comando che usa la rete è un avviso nella conferma; nei log non va niente (principio I) | FR-025 |
| Revisore "avversario" LLM, classificatori ML remoti | `adversary_inspector.rs` | Scartata | Chiamate in più, o verso servizi esterni | |
| Hook e plugin (comandi esterni a ogni evento, aggiornati da git ogni 24 ore) | `hooks/`, `plugins/` | Scartata | Codice di terzi e rete | |
| Filtro delle variabili d'ambiente che un'estensione non può impostare (31 nomi) | `oi-kit-agent/src/extension.rs:106` | Adottata | Stesso elenco | FR-072 |
| Caratteri Unicode "tag" invisibili tolti da prompt e strumenti | `tool_unicode_tags.rs` | Adottata | Tolti dal testo dei documenti e dalle descrizioni degli strumenti | FR-036 |

## 5. Gli strumenti

Goose mette nell'estensione `developer` cinque strumenti (`write`, `edit`, `shell`, `tree`,
`read_image`) e per leggere un file passa dalla shell. MedAgent oggi fa leggere i documenti con
`leggi "<percorso>"` dentro la shell: funziona, ma ogni lettura è un comando di shell da approvare
e da scrivere con le virgolette giuste.

| Funzione di goose | Dove | Decisione | Come | Requisito |
|---|---|---|---|---|
| Lettura di PDF, Word, Excel (`pdf_tool`, `docx_tool`, `xlsx_tool`) | `goose-mcp/computercontroller` | Adattata | Uno strumento solo, `read_document`, di sola lettura, che usa il lettore già scritto (`pacchetto/leggi.py`: PDF anche scansionati, Word, RTF, ODT, p7m, immagini) | FR-030 |
| `tree`: elenco di una cartella | `developer/tree.rs` | Adattata | `list_directory`, un livello, senza contare le righe | FR-031 |
| `write`: scrive un file; il percorso approvato non può cambiare dopo la conferma | `developer/`, `approved_write.rs` | Adottata | `write_file`; la conferma mostra il percorso risolto e se il file esiste già | FR-032 |
| `edit`: sostituzione esatta in un file | `developer/` | Rimandata | Serve a chi scrive codice | |
| `shell`: `cmd /C` su Windows (rifiuta i comandi su più righe), `bash -c` altrove; tempo massimo 300 s; albero dei processi chiuso all'annullamento | `developer/shell.rs`, `shell_process.rs` | Adottata | `System.Diagnostics.Process`, `Kill(entireProcessTree: true)` | FR-033 |
| Output della shell: oltre 2000 righe o 50 KB resta la coda e il resto va in un file | `developer/shell.rs` | Adattata | Vedi "output grande" sopra | FR-034 |
| `read_image`, anche da URL | `developer/` | Scartata | Il lettore fa l'OCR; gli URL sono rete | |
| `analyze`, `code_execution`, `apps`, `autovisualiser`, `tutorial` | | Scartata | Strumenti per programmatori | |
| `memory`: ricordi salvati in file e rimessi nel prompt a ogni avvio | `goose-mcp/memory` | Scartata | Dati del paziente copiati fuori dalle sessioni, senza che il medico li veda (principio I) | |
| `todo`, `chatrecall` (ricerca nelle chat passate), `summarize` | `platform_extensions/` | Rimandata | | |
| Strumenti ordinati per nome, per non invalidare la cache del prompt | `inference_preparation.rs` | Adottata | | FR-035 |

## 6. Le estensioni (MCP)

| Funzione di goose | Dove | Decisione | Come | Requisito |
|---|---|---|---|---|
| Estensioni MCP `stdio`: comando, argomenti, variabili, tempo massimo (300 s), elenco degli strumenti ammessi | `oi-kit-agent/src/extension.rs` | Adottata | SDK C# ufficiale `ModelContextProtocol` (`McpClient`, `StdioClientTransport`): è la strada per Windows-MCP e per i connettori di `docs/flusso-medico.md` | FR-070 |
| Nomi `estensione__strumento`; nomi non validi sostituiti | `mcp/lease.rs` | Adottata | `McpClientTool.WithName` | FR-071 |
| Istruzioni del server nel prompt di sistema, in ordine di nome | `prompts/system.md` | Adottata | `McpClient.ServerInstructions` | FR-014 |
| Estensioni `streamable_http`, OAuth | | Scartata | Rete | |
| Controllo dei pacchetti `npx`/`uvx` su `api.osv.dev` prima dell'avvio | `malware_check.rs` | Scartata | È una chiamata di rete; le estensioni sono comandi già installati sul PC | |
| Il modello accende e spegne estensioni (`manage_extensions`) | `ext_manager.rs` | Scartata | Le sceglie il medico nelle impostazioni | |
| Risorse, prompt, elicitazione, sampling MCP | `mcp/client.rs` | Rimandata | Solo gli strumenti | |

## 7. Ricette, istruzioni, skill

| Funzione di goose | Dove | Decisione | Come | Requisito |
|---|---|---|---|---|
| Ricette YAML: titolo, descrizione, istruzioni, prompt, parametri, estensioni, impostazioni | `recipe/mod.rs` | Adottata | Stesso formato, così `pacchetto/ricette/analizza-referto.yaml` resta valida. YAML si legge con YamlDotNet (deroga al principio III: Microsoft non ha un lettore YAML) | FR-060 |
| Modelli MiniJinja con filtri, `include`, `extends` | `template_recipe.rs` | Adattata | Solo `{{ nome }}` e i filtri `indent`, `trim`, `upper`, `lower`: un motore proprio di poche righe invece di una libreria | FR-061 |
| Validazione: parametri e variabili devono coincidere nei due versi; un opzionale vuole un valore predefinito; un parametro `file` non può averlo | `validate_recipe.rs` | Adottata | | FR-062 |
| Parametro `file`: al posto del valore entra il contenuto del file | `template_recipe.rs` | Adattata | Il contenuto lo legge il lettore di documenti, quindi vale per ogni formato | FR-063 |
| Sotto-ricette, verifica e ripetizione, risposta con schema JSON, ricette da GitHub, link `goose://` | `recipe/` | Scartata | | |
| Prompt di sistema da file; parti aggiunte in ordine stabile; niente dati del turno nel prompt | `prompt_manager.rs` | Adottata | | FR-014 |
| Istruzioni dell'utente (`.goosehints`, `AGENTS.md`) con importazioni `@file` | `hints/` | Adattata | Un solo file di istruzioni personali, senza importazioni | FR-014 |
| Skill (`SKILL.md`) elencate nel prompt e caricate a richiesta | `skills/` | Rimandata | Agent Framework le ha (`AgentSkillsProvider`); oggi il pacchetto le spegne per tenere corto il prompt | |

## 8. Sessioni, configurazione, privacy

| Funzione di goose | Dove | Decisione | Come | Requisito |
|---|---|---|---|---|
| Sessioni in SQLite: elenco, ripresa, rinomina, cancellazione | `session/session_manager.rs` | Adottata | `Microsoft.Data.Sqlite`; lo stato è la sessione serializzata da Agent Framework | FR-050, FR-051 |
| Cancellazione senza `VACUUM`: i dati restano recuperabili dal file | `session_manager.rs` | Adattata | `secure_delete`, punto di controllo del WAL e `VACUUM` | FR-052 |
| Sessioni in chiaro sul disco | | Adattata | Su Windows cifrate con DPAPI per l'utente | FR-053 |
| Titolo scritto dal modello (fino a 3 chiamate) | `session_naming.rs` | Adattata | Le prime parole del primo messaggio; si può rinominare | FR-051 |
| Esportazione, importazione da altri agenti, duplica, modifica di un messaggio | `session/` | Rimandata | | |
| Configurazione a strati: file di sistema, file dell'utente, variabili d'ambiente | `config/base.rs` | Adottata | `Microsoft.Extensions.Configuration`: file JSON e variabili `MEDAGENT_*`, con validazione | FR-080 |
| Segreti nel portachiavi, con ripiego su un file in chiaro | `config/` | Scartata | Non c'è nessun segreto: il modello è locale e senza chiave | |
| Telemetria PostHog, OTLP, Langfuse | `posthog.rs`, `otel/` | Scartata | Principio I | FR-081 |
| Copia delle ultime 10 richieste al modello su disco, non disattivabile | `providers/utils.rs:50` | Scartata | Principio I | FR-082 |
| Log con gli argomenti degli strumenti; cancellati dopo 14 giorni solo su Unix | `logging.rs` | Adattata | Log senza contenuti, 14 giorni su ogni sistema | FR-082 |
| `doctor`: prova altri provider e salva il primo che funziona | `doctor.rs` | Scartata | Potrebbe spostare il medico su un servizio esterno | |

## 9. Le interfacce

| Funzione di goose | Dove | Decisione | Come | Requisito |
|---|---|---|---|---|
| Riga di comando: `session`, `run -t`, `run --recipe` | `goose-cli` | Adottata | `medagent-agente chat`, `chiedi`, `ricetta`, con `System.CommandLine` | FR-090 |
| Desktop Electron + React che parla con un server locale (`goose serve`, ACP su WebSocket) | `ui/desktop` | Adattata | Applicazione WinUI 3 che usa la libreria nello stesso processo: nessun server, nessuna porta aperta | FR-100 |
| Chat: testo in arrivo, ragionamento comprimibile, schede degli strumenti, conferme in linea, Stop | `ui/desktop/src` | Adottata | | FR-101 |
| Cronologia delle sessioni | | Adottata | | FR-102 |
| Ricette con modulo dei parametri | | Adottata | | FR-103 |
| Impostazioni: modalità dei permessi, strumenti, estensioni | | Adottata | | FR-104 |
| Errori di connessione con "Riprova" | | Adattata | Barra di stato del modello con *Avvia* | FR-105 |
| Trascinare un file nella chat | | Adottata | Inserisce il percorso | FR-108 |
| Traduzioni (17 lingue) | `I18N.md` | Adattata | Italiano, in file di risorse | FR-107 |
| Scelta del modello e del provider, costi, pianificatore, app HTML, dettatura (servizi esterni), voce, aggiornamenti, scorciatoie ridefinibili, più finestre | | Scartata | | |

## 10. Cosa cambia rispetto a goose, in breve

1. **Meno chiamate al modello.** Goose usa il modello anche per dare un titolo alla sessione,
   giudicare i permessi, compattare, riprovare le risposte vuote. Qui il modello risponde solo al medico.
2. **Niente che esca dal PC, per costruzione.** In goose la rete si spegne con un elenco di
   variabili, e due cose non si spengono (catalogo dei modelli, log delle richieste). Qui non c'è
   codice che esca dal loopback.
3. **Leggere un documento è uno strumento, non un comando.** Non chiede conferma e non passa dalla shell.
4. **Un solo processo.** Goose desktop avvia un server e ci parla via WebSocket; l'applicazione
   WinUI usa la libreria direttamente.

## 11. Cosa abbiamo verificato dei pacchetti Microsoft

Versioni stabili su nuget.org il 17 dicembre 2026, interrogate con `api.nuget.org`; le API sono
state lette dagli assembly, non a memoria.

| Pacchetto | Versione | Cosa ci dà |
|---|---|---|
| `Microsoft.Extensions.AI` | 11.1.0 | `IChatClient`, `FunctionInvokingChatClient`, `ToolApprovalRequestContent` / `ToolApprovalResponseContent`, `ApprovalRequiredAIFunction` |
| `Microsoft.Agents.AI` | 1.29.0 | `ChatClientAgent`, `AgentSession` serializzabile, `ToolApprovalAgent` con regole di approvazione automatica, strategie di compattazione (sperimentali) |
| `ModelContextProtocol` | 2.4.1 | `McpClient`, `StdioClientTransport`, `McpClientTool` (è un `AIFunction`) |
| `Microsoft.WindowsAppSDK` | 2.7.2 | WinUI 3 |
| `CommunityToolkit.Mvvm` | 8.4.2 | MVVM con generatori di codice |
| `System.CommandLine` | 3.0.1 | Riga di comando |
| `Microsoft.Data.Sqlite` | 11.0.1 | Sessioni |
| `MSTest` | 4.5.3 | Prove |

Il motore locale ([colibri-gemma](https://github.com/PaoloPasianot/colibri-gemma), `c/openai_server.py`)
risponde nel formato OpenAI: `delta.content`, `delta.reasoning_content`, ogni chiamata a uno
strumento in un solo blocco alla fine con `finish_reason: "tool_calls"`, poi un blocco con `usage`,
poi `[DONE]`; gli errori come `{"error": {"message", "type", "param", "code"}}`, con
`code: "context_length_exceeded"`; quando il client chiude la connessione smette di generare.

**Limite di questo ambiente:** il compilatore XAML di WinUI 3 gira solo su Windows (carica i
metadati con un componente del runtime di Windows: provato qui con .NET, con Mono e con una
libreria che sostituiva le chiamate a `kernel32`). Su Linux si compilano e si provano la libreria,
i ViewModel e la riga di comando; dell'applicazione WinUI si compila il codice C# e si fanno
controllare al compilatore i nomi usati dalle viste. Vedi [plan.md](plan.md) §7.

Due cose scoperte provando Agent Framework, che il codice dà per buone e le prove fissano:
una chiamata a uno strumento con `Exception` impostata viene eseguita lo stesso (per questo gli
argomenti illeggibili sono fermati da un nostro passaggio prima dell'esecuzione); il limite di
iterazioni lascia nella conversazione una chiamata senza risultato (per questo il client non manda
al motore le chiamate orfane).
