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
- [ ] **T36** Scelta del modello. FR-212.
  *Non cominciato: va prima letto come l'installazione distingue E4B e 26B (contesto, esperti in RAM).*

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
- [ ] **T39** Skill e cose da fare. FR-222, FR-223. *Non cominciato.*

## Blocco D. Le ricette

- [~] **T40** Editor e "salva come ricetta". FR-230, FR-231.
  `Core/Recipes/RecipeCatalog.cs` (`Save`, `Delete`, `ToYaml`), `Presentation/ViewModels/RecipesViewModel.cs`.
  C: `Salva_e_rilegge_una_ricetta`. P: `Editor_delle_ricette`.
  I parametri nascono dalle variabili scritte nel testo, così una ricetta salvata supera sempre i
  controlli di FR-062. *L'editor a schermo compila ma nessuno l'ha ancora usato; non si possono
  ancora dichiarare parametri a scelta né la temperatura.*

## Blocco E. Dal documento al gestionale

- [ ] **T41** Scheda. FR-240.
- [ ] **T42** Cartella di arrivo e rilettura. FR-241, FR-242.
- [ ] **T43** Scrittura guidata. FR-243.
