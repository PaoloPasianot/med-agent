# Compiti: MedAgent nativo

*Funzione 001. Segue [plan.md](plan.md). Ogni compito dice quali requisiti di [spec.md](spec.md)
copre, dov'è il codice e quale prova lo esercita. Lo stato è aggiornato a ogni consegna:
`[x]` fatto e provato, `[~]` scritto ma non provato dove deve girare, `[ ]` da fare.*

## Fase 1. Fondamenta

- [ ] **T01** Soluzione, regole di compilazione, versioni dei pacchetti, `.editorconfig`.
- [ ] **T02** Configurazione e percorsi (FR-080). `Configuration/`.
- [ ] **T03** Log senza contenuti, con pulizia a 14 giorni (FR-082). `Diagnostics/`.

## Fase 2. Il modello

- [ ] **T04** `LoopbackGuard` (FR-001, FR-081).
- [ ] **T05** `LocalChatClient`: streaming, ragionamento, strumenti, uso, errori, nuovi tentativi
  (FR-002 … FR-006). `Models/`.
- [ ] **T06** `ModelHost`: stato, avvio, arresto del motore (FR-083).

## Fase 3. Strumenti e permessi

- [ ] **T07** Limite dell'output e pulizia dei caratteri invisibili (FR-034, FR-036).
- [ ] **T08** `read_document`, `list_directory`, `write_file`, `shell` (FR-030 … FR-033, FR-035).
- [ ] **T09** Rischio dei comandi (FR-025).
- [ ] **T10** `PermissionStore` e `PermissionPolicy` (FR-020 … FR-024).

## Fase 4. L'agente

- [ ] **T11** `AgentFactory`, prompt di sistema, contesto del turno (FR-010, FR-011, FR-014).
- [ ] **T12** `ConversationService`: eventi, conferme, annullamento, risposta vuota
  (FR-012, FR-013, FR-022, FR-026).
- [ ] **T13** Contesto: indicatore, compattazione, riassunto (FR-040 … FR-043).
- [ ] **T14** `SessionStore` con cancellazione reale e protezione (FR-050 … FR-054).

## Fase 5. Ricette ed estensioni

- [ ] **T15** Ricette: lettura, validazione, modelli, esecuzione (FR-060 … FR-065).
- [ ] **T16** Estensioni MCP (FR-070 … FR-073).

## Fase 6. Interfacce

- [ ] **T17** Riga di comando (FR-090).
- [ ] **T18** ViewModel (FR-101 … FR-105, FR-108).
- [ ] **T19** Applicazione WinUI 3: finestra, viste, risorse (FR-100 … FR-108).
- [ ] **T20** Prove statiche delle viste: `x:Bind`, `x:Uid`, nomi per l'accessibilità (FR-106, FR-107).

## Fase 7. Da fare su Windows e con il modello vero

- [ ] **T21** Compilare e avviare `MedAgent.App` su Windows; correggere ciò che emerge.
- [ ] **T22** Provare DPAPI, `cmd /C` e la chiusura dei processi su Windows.
- [ ] **T23** Un giro completo con MedGemma 2: lettura di un documento, un comando con conferma.
- [ ] **T24** Sostituire goose negli script di installazione (dopo T21–T23).
