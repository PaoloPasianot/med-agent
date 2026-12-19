# Compiti: MedAgent nativo

*Funzione 001. Segue [plan.md](plan.md). Aggiornato il 17 dicembre 2026.*

Ogni compito dice quali requisiti di [spec.md](spec.md) copre, dov'è il codice e quale prova lo
esercita. Lo stato:

- `[x]` fatto e provato (su Linux qui, e su Windows nel flusso di lavoro `agente-nativo.yml`, dove
  dice "Windows");
- `[~]` scritto, ma una parte non è provata dove deve girare: è scritto quale;
- `[ ]` da fare.

Le prove stanno in `tests/MedAgent.Core.Tests` (sigla **C**) e `tests/MedAgent.Presentation.Tests`
(sigla **P**); il nome è quello del metodo.

## Fase 1. Fondamenta

- [x] **T01** Soluzione, regole di compilazione, versioni dei pacchetti, stile.
  `MedAgent.slnx`, `MedAgent.Portabile.slnf`, `Directory.Build.props`, `Directory.Packages.props`,
  `.editorconfig`, `global.json`. La compilazione non ha avvisi, e un avviso è un errore.
- [x] **T02** Configurazione e percorsi (FR-080). `Core/Configuration/`.
  C: `Legge_la_configurazione_del_motore_di_Windows`, `Compone_le_fonti_nell_ordine_giusto`,
  `Un_valore_sbagliato_e_nominato`, `I_file_rovinati_non_fermano_l_avvio`, `Salva_le_scelte_del_medico`.
- [x] **T03** Log senza contenuti, cancellati dopo 14 giorni (FR-082). `Core/Diagnostics/`.
  C: `I_log_non_contengono_la_conversazione`, `I_log_vecchi_sono_cancellati`.

## Fase 2. Il modello

- [x] **T04** Solo indirizzi di loopback, nessun proxy (FR-001, FR-081). `Core/Models/LoopbackGuard.cs`.
  C: `Rifiuta_un_indirizzo_non_locale`, `Un_valore_sbagliato_e_nominato`.
  *Il requisito FR-081 è garantito dal fatto che l'unico `HttpClient` nasce qui; il traffico non è
  stato osservato con un analizzatore di rete (spec.md §8).*
- [x] **T05** Il client del modello (FR-002 … FR-006). `Core/Models/LocalChatClient.cs`,
  `OpenAIRequestWriter.cs`, `ThinkTagFilter.cs`, `ToolArgumentRepair.cs`.
  C: `Separa_il_ragionamento_dalla_risposta`, `Scrive_la_richiesta_nel_formato_del_motore`,
  `Ripara_gli_argomenti_degli_strumenti`, `Motore_spento_dopo_i_tentativi`,
  `Riprova_solo_gli_errori_transitori`, `Errore_a_meta_risposta`, `Non_manda_chiamate_orfane`.
- [~] **T06** Stato, avvio e arresto del motore (FR-083). `Core/Models/ModelHost.cs`.
  C: `Stato_e_avvio_del_motore`. *Provati lo stato, l'avvio che fallisce e il caso senza comando;
  l'avvio e l'arresto del motore vero no.*

## Fase 3. Strumenti e permessi

- [x] **T07** Limite dell'output, caratteri invisibili (FR-034, FR-036). `Core/Tools/ToolOutput.cs`.
  C: `Limita_e_ripulisce_l_output`.
- [~] **T08** I quattro strumenti (FR-030 … FR-033, FR-035). `Core/Tools/BuiltInTools.cs`,
  `ShellRunner.cs`, `DocumentReader.cs`.
  C: `Legge_documenti_ed_elenca_cartelle`, `Usa_il_lettore_configurato`, `Scrive_un_file`,
  `Esegue_un_comando`, `Ferma_un_comando_con_i_suoi_figli`.
  *Su Windows le prove delle conversazioni lanciano comandi veri con `cmd /C` e passano; il rifiuto
  dei comandi su più righe e la chiusura dell'albero dei processi su Windows non hanno una prova.
  Il lettore vero (`leggi.py`) è stato sostituito nelle prove da uno finto.*
- [x] **T09** Rischio dei comandi (FR-025). `Core/Tools/CommandRiskAnalyzer.cs`.
  C: `Riconosce_i_comandi_rischiosi` (14 comandi), `Non_avvisa_sui_comandi_innocui` (6).
- [x] **T10** Regole e scelte salvate (FR-020 … FR-024). `Core/Permissions/`.
  C: `Salva_e_rilegge_le_regole`, `Un_file_rovinato_non_autorizza_niente`,
  `Decide_chi_chiede_conferma`, `Consenti_sempre_ha_dei_limiti`.

## Fase 4. L'agente

- [x] **T11** Agente, prompt di sistema, contesto del turno (FR-010, FR-011, FR-014).
  `Core/Agents/AgentFactory.cs`, `SystemPromptBuilder.cs`, `ConversationFactory.cs`.
  C: `Legge_un_documento_e_risponde`, `Si_ferma_al_limite_di_iterazioni`,
  `Chiamate_sbagliate_non_rompono_la_conversazione`, `Identificatori_ripetuti_dal_motore`,
  `Compone_il_prompt_di_sistema`, `Il_prompt_resta_corto` (NFR-2).
- [x] **T12** Un turno: eventi, conferme, annullamento, risposta vuota (FR-012, FR-013, FR-022,
  FR-026). `Core/Agents/ConversationService.cs`, `Transcript.cs`.
  C: `Un_comando_aspetta_la_conferma`, `Un_rifiuto_torna_al_modello`,
  `Consenti_sempre_vale_per_le_volte_dopo`, `Modalita_e_regola_mai`,
  `Lo_stop_tiene_il_testo_parziale`, `Risposta_vuota_e_riprova`.
- [x] **T13** Contesto (FR-040 … FR-043). `Core/Context/ContextCompaction.cs`.
  C: `Il_contesto_si_compatta_senza_chiamare_il_modello`, `Riassume_su_richiesta`,
  `Contesto_superato_e_errori_del_modello`.
  *La compattazione usa la stima dei token di Agent Framework, non il tokenizzatore di Gemma.*
- [x] **T14** Sessioni (FR-050 … FR-054). `Core/Sessions/`.
  C: `Ritrova_e_riprende_le_conversazioni`, `La_cancellazione_toglie_il_contenuto_dal_disco`,
  `I_dati_sono_riservati_all_utente`, `Una_conversazione_non_salvata_non_lascia_tracce`,
  `Protegge_e_rilegge_il_contenuto`. La cifratura DPAPI (FR-053) è esercitata da queste prove
  quando girano su Windows.

## Fase 5. Ricette ed estensioni

- [x] **T15** Ricette (FR-060 … FR-065). `Core/Recipes/`.
  C: `Legge_la_ricetta_del_pacchetto`, `Sostituisce_variabili_e_filtri`,
  `Rifiuta_le_ricette_sbagliate` (9 casi), `Segnala_i_campi_non_usati`, `Esegue_una_ricetta_con_un_file`.
- [~] **T16** Estensioni MCP (FR-070 … FR-073). `Core/Extensions/ExtensionManager.cs`.
  C: `Compone_il_nome_degli_strumenti`, `Collega_un_server_MCP_locale`,
  `Usa_un_estensione_in_una_conversazione` (con un server MCP di prova in Python).
  *Un'estensione che non parte è scritta nei log e non ferma l'agente, ma l'interfaccia non lo
  mostra ancora (FR-073). Non provato con Windows-MCP.*

## Fase 6. Interfacce

- [~] **T17** Riga di comando (FR-090). `src/MedAgent.Cli/`.
  C: `Chiedi_con_conferma_da_tastiera`, `Senza_risposta_non_parte_niente`,
  `Chat_ed_elenco_delle_sessioni`, `Ricetta_dalla_riga_di_comando`, `Stato_e_modello_spento`.
  L'eseguibile è stato anche avviato a mano contro un motore finto in un altro processo.
  *Ctrl+C durante una risposta non è coperto da una prova automatica.*
- [x] **T18** ViewModel (FR-101 … FR-105, FR-108). `src/MedAgent.Presentation/`.
  P: `Chat_con_uno_strumento`, `Conferma_nella_chat`, `Stop_riprova_ed_errori`, `Trascina_un_file`,
  `Cronologia`, `Ricette`, `Impostazioni`, `Stato_del_modello`.
- [~] **T19** Applicazione WinUI 3 (FR-100 … FR-108). `src/MedAgent.App/`.
  Su Windows (`windows-latest`) il compilatore XAML la compila, e `tests/windows/prova-finestra.ps1`
  la apre e la usa attraverso l'accessibilità di Windows: testi e controlli all'avvio, un messaggio
  a modello spento, le quattro pagine.
  ***Nessuna persona l'ha ancora vista né usata**: aspetto, navigazione da tastiera, lettore di
  schermo vero, trascinamento dei file e una conversazione con il modello sono da provare su un PC.
  Le immagini della finestra si scaricano dalla pagina dell'esecuzione del flusso di lavoro.
  Le risposte sono mostrate come testo semplice: il Markdown non è interpretato.*
- [x] **T20** Controllo dell'applicazione senza compilatore XAML (FR-106, FR-107).
  `tests/MedAgent.App.TypeCheck/`. Oltre 700 controlli, e le regole di Fluent Design che una
  macchina può controllare: colori solo dal tema, spaziature a multipli di 4, caratteri dalla scala
  tipografica, risorse di tema esistenti. Nove errori messi apposta sono stati trovati.

## Fase 7. Da fare su Windows e con il modello vero

- [~] **T21** Compilare e avviare `MedAgent.App` su Windows; correggere ciò che emerge.
  *Fatto nel flusso di lavoro: compila, si apre, e una prova la usa attraverso l'accessibilità;
  la cartella provata si scarica come `MedAgent-windows-x64` (docs/agente-nativo.md).
  Da fare a mano: guardarla e usarla.
  Aperto: la cartella prodotta da `dotnet publish` (autonoma, Release) si chiude all'avvio; la
  causa non è stata cercata. Va risolto prima di un'installazione vera.*
- [~] **T22** Provare su Windows: `cmd /C`, chiusura dell'albero dei processi, DPAPI.
  *`cmd /C` e DPAPI passano nelle prove su Windows; la chiusura dell'albero dei processi e il
  rifiuto dei comandi su più righe no: le loro prove sono scritte per bash.*
- [~] **T23** Un giro completo con MedGemma 2: lettura di un documento, un comando con conferma;
  tempi a confronto con goose (NFR-1, spec.md §8).
  *17 dicembre 2026, riferito da chi l'ha provata sul proprio PC Windows con la cartella
  `MedAgent-windows-x64`: la finestra si apre e MedGemma risponde a una domanda. Non sappiamo
  ancora se ha letto un documento, se è comparsa una richiesta di conferma, né i tempi.
  Giudizio sulla finestra: "mancano moltissime funzioni" (da precisare quali).
  19 dicembre 2026: con MedGemma vero sono provati i lavori (funzione 003, T60), non la lettura di un
  documento né un comando con conferma in chat.*
- [ ] **T24** Sostituire goose negli script di installazione (dopo T21–T23).

## Rimandato, con il motivo in research.md

Skill, ricerca nelle chat passate, elenco di cose da fare, modifica di file riga per riga, coda di
messaggi, esportazione, estensioni via HTTP, pacchetto MSIX firmato, resa del Markdown
nell'applicazione, lettore dei documenti in .NET.
