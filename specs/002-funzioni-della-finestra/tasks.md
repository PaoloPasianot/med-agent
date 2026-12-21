# Compiti: le funzioni che mancano alla finestra

*Funzione 002. Segue [spec.md](spec.md). Stesse sigle di stato della funzione 001.*

## Blocco A. Le basi della chat

- [~] **T31** Markdown: lettore (Presentation) e resa in `RichTextBlock` (App). FR-201.
  `Presentation/Markdown/MarkdownParser.cs`, `App/Services/Markdown.cs`.
  P: `Legge_gli_stili_in_linea` (9 casi), `Legge_i_blocchi`, `Regge_il_testo_incompleto`.
  *Il lettore è provato; la resa a schermo compila contro WinUI ma nessuno l'ha ancora vista:
  una tabella è mostrata a colonne allineate con un carattere a larghezza fissa.*
- [~] **T32** *Allega*. FR-202. P: `Allega_copia_rifai_modifica`.
  *La finestra di scelta dei file di Windows non è provata.*
- [x] **T33** *Copia*, *Rifai*, *Modifica*. FR-203 … FR-205.
  `Core/Agents/ConversationService.cs` (`RegenerateAsync`, `EditLastAsync`).
  C: `Rifai_sostituisce_l_ultima_risposta`, `Modifica_sostituisce_l_ultimo_messaggio`.
  P: `Allega_copia_rifai_modifica`.
- [~] **T34** Ricerca nella cronologia ed esportazione. FR-206, FR-207.
  `Core/Sessions/SessionStore.cs` (`SearchAsync`), `Core/Agents/ConversationExporter.cs`.
  C: `Cerca_nelle_conversazioni`, `Esporta_in_Markdown`. P: `Cerca_ed_esporta`.
  *La finestra "Salva con nome" di Windows non è provata.*

## Blocco B. Il modello

- [~] **T35** Avvio e arresto dalle impostazioni; token e velocità. FR-210, FR-211.
  `Core/Agents/ConversationService.cs` (`TurnMeasured`), `Presentation/ViewModels/MainViewModel.cs`.
  C: `Misura_i_token_scritti`. P: `Stato_del_modello`, `Chat_con_uno_strumento`.
  *Il tempo comprende la lettura del prompt, quindi la velocità mostrata è più bassa di quella di
  sola scrittura. L'arresto del motore vero non è provato.*
- [~] **T36** Scelta del modello, attraverso il router. FR-212.
  `Core/Models/ModelCatalog.cs` (profili), `Core/Models/ModelHost.cs` (avvio e spegnimento dal router),
  `Core/Configuration/EngineConfigReader.cs`, `Presentation/ViewModels/MainViewModel.cs` (`SwitchModelCommand`).
  C: `Veloce_sempre_clinico_se_installato`, `Senza_router_niente_da_scegliere`,
  `I_profili_sono_quelli_del_router`, `Con_il_router_i_modelli_passano_da_lui`,
  `Le_schede_usano_sempre_il_modello_veloce`; e con il router vero del pacchetto e il suo motore finto:
  `Avvia_usa_e_spegne_i_modelli_attraverso_il_router`, `Se_il_modello_non_parte_il_motivo_arriva_al_medico`.
  P: `Scelta_del_modello`.
  *La prima versione riscriveva `medagent.json` e riavviava il motore: è stata rifatta quando nel
  ramo predefinito è arrivato il router. Provata con il router vero e motori finti: con i modelli
  veri, e con i loro minuti di caricamento, no. La scelta nelle impostazioni compila ma nessuno
  l'ha vista (compare solo con il 26B installato).*

## Blocco C. Estensioni, desktop, skill

- [~] **T37** Gestione delle estensioni. FR-220, e FR-073 della funzione 001.
  `Core/Extensions/ExtensionManager.cs` (riavvio, stato), `Core/Configuration/SettingsWriter.cs`,
  `Presentation/ViewModels/SettingsViewModel.cs`.
  C: `Salva_e_riavvia_le_estensioni`, `Un_estensione_che_non_parte_e_segnalata`,
  `Collega_un_server_MCP_locale`. P: `Estensioni_dalle_impostazioni`.
  Ogni estensione parte con la telemetria spenta e, a rete spenta, con il proxy che non esiste.
  *Una conversazione già aperta tiene le estensioni di prima finché non se ne apre un'altra.*
- [~] **T38** Pilotare il desktop. FR-221.
  `src/MedAgent.Desktop/` (`DesktopTools.cs`, `NativeInput.cs`, `DesktopToolSource.cs`),
  `Core/Tools/IToolSource.cs`; interruttore in `SettingsViewModel`.
  La prima versione chiedeva di installare Windows-MCP a parte: alla prima prova sul PC l'agente
  ha risposto di non poter usare il mouse. Rifatto dentro MedAgent con UI Automation.
  C: `Strumenti_aggiunti_dal_programma`. Su Windows, `tests/MedAgent.Desktop.Tests`:
  `Vede_e_usa_una_finestra`, `Preme_i_tasti_in_una_finestra` (clic vero del mouse, tasti, testo
  con accenti), su una finestra di prova.
  ***Non provato**: MedGemma che sceglie i passi, e i programmi veri (Millewin, un browser).*
- [~] **T39** Skill e cose da fare. FR-222, FR-223.
  `Core/Skills/SkillCatalog.cs`, `Core/Tools/TodoList.cs`, `Core/Agents/ConversationService.cs`
  (`TodoUpdated`, `GetTodos`), `Presentation/ViewModels/ChatViewModel.cs` (`Todos`), `SettingsViewModel.cs`.
  C: `Senza_skill_niente_strumenti_e_niente_prompt`, `Elencate_e_caricate_a_richiesta`,
  `Con_Chiedi_sempre_anche_una_skill_chiede_conferma`, `Una_skill_nuova_vale_dalla_conversazione_successiva`,
  `Legge_l_elenco_scritto_dal_modello`, `Spento_di_partenza`,
  `L_elenco_arriva_alla_finestra_e_resta_nella_conversazione`, `Un_elenco_rifiutato_non_cambia_niente`,
  `L_interruttore_si_salva`. P: `Cose_da_fare_accanto_alla_chat`, `Impostazioni_skill_e_cose_da_fare`.
  *Con MedGemma vero non sono state provate: non sappiamo se il modello sceglie da sé di caricare una
  skill, né se tiene aggiornato l'elenco. La descrizione di una skill va scritta su una riga (o con
  `>`): quella su più righe semplici il lettore di Agent Framework la tronca alla prima.*

## Blocco D. Le ricette

- [~] **T40** Editor e "salva come ricetta". FR-230, FR-231.
  `Core/Recipes/RecipeCatalog.cs` (`Save`, `Delete`, `ToYaml`), `Presentation/ViewModels/RecipesViewModel.cs`.
  C: `Salva_e_rilegge_una_ricetta`. P: `Editor_delle_ricette`.
  I parametri nascono dalle variabili scritte nel testo, così una ricetta salvata supera sempre i
  controlli di FR-062. *L'editor a schermo compila ma nessuno l'ha ancora usato; non si possono
  ancora dichiarare parametri a scelta né la temperatura.*

## Blocco E. Dal documento al gestionale

- [~] **T41** Scheda. FR-240.
  `Core/Records/` (`RecordText.cs`, `Transcription.cs`, `DocumentRecord.cs`, `RecordBuilder.cs`,
  `RecordExtractor.cs`), `Core/Tools/DocumentReader.cs` (formato, note, OCR).
  C: `La_scheda_e_quella_di_Python` (28 documenti, 177 esami), `Intervalli_e_numeri`, `Codice_fiscale`,
  `Pezzi_e_unione`, `Correzione_di_un_esame`, `Trascrizione_a_pezzi_come_Python` (8 casi),
  `Dal_documento_alla_scheda`, `Una_risposta_troncata_e_segnalata`, `Un_documento_lungo_va_a_pezzi`,
  `Il_compito_si_puo_ritoccare`, `Gli_errori_si_distinguono`, `Le_note_del_lettore_non_si_perdono`.
  *Il controllo sul testo dà gli stessi risultati della versione Python su tutti i casi. La
  trascrizione è provata con un motore finto: con MedGemma vero nessuno l'ha ancora provata da qui.
  Il formato del documento è dedotto dal nome del file, non dal contenuto come fa `leggi.py`: è
  solo un'indicazione nella scheda.*
- [~] **T42** Cartella di arrivo e rilettura. FR-241, FR-242.
  `Core/Records/RecordWorklist.cs`, `Core/Records/RecordService.cs`,
  `Presentation/ViewModels/RecordsViewModel.cs`, `App/Views/RecordsView.xaml`.
  C: `Un_documento_salvato_nella_cartella_entra_in_coda`, `Un_documento_scelto_dalla_finestra`,
  `Trascrive_e_prepara_la_scheda`, `Con_il_modello_spento_il_documento_aspetta`,
  `Un_documento_illeggibile_non_ferma_la_coda`, `Le_correzioni_del_medico`, `Fatto_cancella_la_scheda`,
  `Sul_disco_protette_e_ritrovate_alla_riapertura`, `Avviata_lavora_da_sola`.
  P: `Dal_documento_alla_scheda_da_rileggere`, `Correggere_scegliere_confermare`, `Copiare_valori_e_voci`,
  `Fatto_con_conferma`, `Errore_riprova_e_apri`, `I_cambiamenti_arrivano_sul_thread_della_finestra`.
  W (`tests/windows/prova-finestra.ps1`, con `motore-finto.py`): un documento salvato nella cartella
  di arrivo entra in coda, a motore acceso diventa una scheda che si apre; ogni controllo ha un nome;
  è scelto solo l'esame ritrovato; un valore corretto scrivendoci sopra tiene quello letto e toglie il
  dubbio; *Fatto* chiede conferma e cancella scheda e documento.
  *Provata da uno script attraverso l'accessibilità di Windows, con un motore finto: una persona non
  l'ha ancora guardata né usata, e la casella del modello di battitura non è stata toccata.*
- [~] **T43** Scrittura guidata. FR-243.
  `Core/Records/GuidedTyping.cs` (regole, modelli di battitura, tasti, registro),
  `Desktop/WindowsKeyboard.cs` (tastiera di Windows, tasti globali).
  C: `Stesse_regole_della_versione_Python` (65 passi su 8 scenari), `Modelli_di_battitura`,
  `Passi_e_anteprima`, `Tasti_globali`, `Nome_nel_titolo`, `Ogni_scrittura_finisce_nel_registro`,
  `La_scrittura_segue_la_scheda`. P: `Scrittura_guidata_dalla_pagina`, `Senza_tastiera_restano_i_pulsanti_Copia`.
  D (solo Windows): `Scrive_nel_campo_che_ha_il_cursore`, `Il_tasto_globale_scrive`.
  W: dall'applicazione vera, senza la conferma del paziente la scrittura è rifiutata; con la conferma,
  Ctrl+Alt+V premuto con il cursore in un'altra finestra (`gestionale-finto.ps1`) scrive lì il valore,
  e la pagina dice in quale programma e che il titolo contiene il nome del paziente.
  *Provata su finestre di prova, non su un gestionale vero: Millewin o un programma avviato come
  amministratore possono comportarsi diversamente.*
- [x] **T44** Guida. FR-250. `App/Views/GuideView.xaml`, `Presentation/ViewModels/MainViewModel.cs`
  (`StartPage`, `OpenPage`), `Core/Configuration/SettingsWriter.cs` (`SetGuideShown`).
  C: `Salva_le_scelte_del_medico`. P: `La_guida_si_apre_al_primo_avvio`.
  W: `prova-finestra.ps1` (al primo avvio la guida, «Apri la chat», la voce salvata).
- [x] **T45** Le ricette si chiamano richieste pronte. FR-251. `App/Strings/it-IT/Resources.resw`,
  `Core/Recipes/RecipeCatalog.cs` (messaggi). W: `prova-finestra.ps1`.
- [x] **T46** Barra laterale con le conversazioni. FR-252. `App/MainWindow.xaml`,
  `App/Services/RecentChatItem.cs`, `App/Views/HistoryView.xaml`, `Presentation/ViewModels/MainViewModel.cs`
  (`RecentChats`), `HistoryViewModel.cs` (`Groups`, `Closing`).
  P: `Conversazioni_nella_barra`, `Cancella_durante_una_risposta`, `Periodi_delle_conversazioni`.
  W: `prova-finestra.ps1` (la conversazione nella barra, il suo menu, il ritorno alla chat).
- [x] **T47** Allegati. FR-253. `Presentation/ViewModels/AttachmentViewModel.cs`, `App/Views/ChatView.xaml`.
  P: `Trascina_un_file`, `Messaggio_con_documenti`, `Allega_copia_rifai_modifica`.
  *Trascinare davvero un file sulla finestra e sceglierlo con* Allega *non è provato da uno script.*
- [x] **T48** Azioni sotto i messaggi, memoria, righe degli strumenti. FR-254.
  P: `Azioni_sotto_i_messaggi`, `Riga_di_uno_strumento`.
- [x] **T49** Avvisi e permessi dentro la pagina. FR-255. `App/Views/ApprovalCard.xaml`.
  P: `Stato_del_modello`, `Il_permesso_si_ritrova`. W: `prova-lavori.ps1`.
- [x] **T50** Le altre pagine. FR-256. `App/Views/*.xaml`, `App/App.xaml` (stili comuni).
  W: `prova-finestra.ps1`, `prova-lavori.ps1` (ogni controllo ha un nome in ogni pagina).
- [x] **T51** Con le cose da fare accese (FR-223) l'applicazione non si riapriva: `SettingsViewModel` usava
  le impostazioni prima di averle. P: `Impostazioni_skill_e_cose_da_fare`.
- [x] **T52** Aprendo `MedAgent.exe` da solo nessun PDF si leggeva: `leggi.cmd` cerca Python in `MEDAGENT_PY`, che
  c'è solo partendo dal comando `medagent`. Ora il lettore usa il Python scritto in `medagent.json`.
  `Core/Tools/DocumentReader.cs`. C: `Legge_con_il_python_dell_installazione`. In più `leggi.py` non dice più
  «protetto da password» quando nel PATH c'è il `pdftotext` di Xpdf: `prova.py`, `test_pdf`.
