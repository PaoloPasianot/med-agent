# Compiti: i lavori, il browser e il mouse

*Funzione 003. Segue [spec.md](spec.md). Stesse sigle di stato della funzione 001. Prove: C = `Core.Tests`,
P = `Presentation.Tests`, D = `Desktop.Tests`, W = `tests/windows`.*

## Blocco A. I lavori

- [x] **T50** Lavori, orari, coda, limiti, registro, disco. FR-301 … FR-308.
  `Core/Works/{Work,WorkStore,WorkEngine}.cs`. C: `WorkTests`. W: `prova-lavori.ps1`.
- [x] **T51** Obbligo di usare gli strumenti e controllo finale sul registro. FR-309.
  `Core/Agents/AgentFactory.cs`, `Core/Works/WorkEngine.cs` (`work_finish`).
  C: `Ricontrolla_prima_di_chiudere`. *L'obbligo funziona con `llama-server`; il motore `coli` può
  ignorarlo: allora si controlla il testo con cui il modello chiude, e la garanzia è più debole.*
- [x] **T52** Pagina *Lavori*, avvisi nella finestra, lampeggio, Ctrl+Alt+Q. FR-314.
  `App/Views/WorksView.xaml`, `Presentation/ViewModels/WorksViewModel.cs`. P: `Crea_e_modifica_un_lavoro`,
  `Esegue_un_lavoro_e_chiama_il_medico`. W: `prova-lavori.ps1`.

## Blocco B. L'autorizzazione

- [x] **T53** Dove agisce uno strumento, azioni delicate, elenco del lavoro. FR-310 … FR-315.
  `Core/Permissions/ActionTarget.cs`, `Core/Works/Work.cs` (`WorkAuthorization`).
  C: `Autorizza_solo_quello_che_e_scritto`, `Si_ferma_e_aspetta_il_medico`.

## Blocco C. Il browser

- [x] **T54** Pagina web come testo con i controlli numerati. FR-320 … FR-323.
  `Core/Browser/{BrowserTools.cs,pagina.js}`. C: `BrowserToolsTests`. D: `BrowserPageTests` (Edge vero).
- [x] **T55** Pagina *Browser*, finestre, file, domande, permessi. FR-324, FR-325.
  `App/Services/BrowserHost.cs`, `App/Views/BrowserView.xaml`. W: `prova-lavori.ps1`.
- [ ] **T56** Un portale vero (fascicolo regionale, Doctolib Pro), con l'accesso fatto dal medico.
  Prima vanno lette le condizioni d'uso verso strumenti automatici.

## Blocco D. I programmi e il mouse

- [x] **T57** Finestre, mouse, tastiera, menu Start, OCR. FR-330 … FR-333.
  `Desktop/{DesktopTools,ScreenView,OpenWindow,InstalledApp,ScreenText,NativeInput}.cs`.
  D: `DesktopActionsTests` (modulo, finestra coperta, OCR, Calcolatrice di Windows).
- [ ] **T58** Millewin.

## Blocco E. Con il modello vero

- [x] **T59** Le regole degli strumenti. FR-340 … FR-345.
  `Core/Models/OneStepChatClient.cs`, `Core/Context/OldContentStrategy.cs`, `Core/Tools/SameAction.cs`.
  C: `Fa_un_azione_alla_volta`, `ContextTests`. D: `Usa_un_modulo`, `Usa_un_portale`.
- [~] **T60** Lavori veri con MedGemma, ripetuti. W: `prova-modello.ps1`, `gestionale-lavori.ps1`.
  *19 dicembre 2026, sei compiti su portale e gestionale inventati: modello clinico 42 giusti su 42,
  veloce 12 su 24 con tre dati sbagliati salvati (tabella in `docs/agente-nativo.md`). Un lavoro
  programmato è partito all'ora giusta con il modello vero. Da fare: programmi e siti veri, schermate
  affollate, un PC senza scheda video.*
- [x] **T61** Dopo un no non si insiste. FR-316. C: `Dopo_un_no_non_insiste`.
- [x] **T63** Blocco senza il modello clinico. FR-317. `Core/Models/ModelCatalog.cs` (`HasClinical`),
  `Core/Works/WorkEngine.cs` (`CanWork`). C: `Usa_solo_il_modello_clinico`.
  P: `Esegue_un_lavoro_e_chiama_il_medico`. W: `prova-modello.ps1 -Model medgemma-2-e4b -Daily`.
- [x] **T64** Il permesso dalla barra in alto, per i lavori e per la chat. FR-318. `App/MainWindow.xaml`,
  `Presentation/ViewModels/MainViewModel.cs` (`ShowChatWaiting`).
  P: `La_richiesta_della_chat_si_vede_da_ogni_pagina`, `Esegue_un_lavoro_e_chiama_il_medico`.
  W: `prova-lavori.ps1` (consente dalla barra restando nella chat, poi nel Browser per la chat).
- [x] **T65** La ricerca nella pagina Browser. FR-326. `Core/Browser/WebSearch.cs`, `App/Views/BrowserView.xaml`,
  `App/Services/BrowserHost.cs`. C: `WebSearchTests`. P: `Motore_di_ricerca`.
  *Una ricerca vera su DuckDuckGo è stata provata a mano nell'applicazione; Google e Bing no.*
- [ ] **T62** `prova-lavori.ps1` nel flusso di lavoro su GitHub: oggi si lancia a mano.
