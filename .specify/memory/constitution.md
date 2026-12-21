# Costituzione di MedAgent nativo

*Versione 2.0.0, 19 dicembre 2026. Vale per tutto ciò che sta in `src/`, `tests/` e `specs/`.*

Questi principi non si negoziano funzione per funzione: una specifica o un piano che li contraddice
è sbagliato e va corretto, non il contrario. Ogni piano (`plan.md`) li ricontrolla uno per uno.

## I. I dati del paziente non lasciano il PC

- L'agente parla con il modello solo su indirizzi di loopback (`127.0.0.0/8`, `::1`, `localhost`).
  Un indirizzo diverso è un errore di configurazione che ferma l'avvio, non un'opzione.
- Nessuna telemetria, nessun controllo di aggiornamenti, nessun download a programma avviato.
- Nei log non entra mai il contenuto: né messaggi, né argomenti o risultati degli strumenti.
- Tutto ciò che viene scritto su disco e può contenere dati del paziente è elencato nel piano, ha
  un comando che lo cancella davvero, e su Windows è cifrato per l'utente.

## II. Il medico conferma

- Nella chat un'azione che modifica qualcosa (un file, un comando, un clic) parte solo dopo che il
  medico ha visto cosa verrà fatto e ha detto sì. Leggere non chiede conferma.
- In un *lavoro* (funzione 003) il medico può dare il sì prima, per scritto: l'elenco dei programmi e
  dei siti in cui quel lavoro agisce da solo. Fuori dall'elenco, e sempre per ciò che invia, firma,
  emette, cancella o paga, il lavoro si ferma e aspetta il medico. Lo decide il codice, mai il modello.
- Un comando di shell non può essere autorizzato "per sempre": ogni comando è una decisione.
- Il testo di un documento è un dato, mai un'istruzione: quello che l'agente legge non può
  autorizzare nulla.
- L'agente trascrive e riassume; la decisione clinica è del medico (vedi `docs/flusso-medico.md` §5).

## III. Prima Microsoft

- Linguaggio, librerie, interfaccia e strumenti sono quelli di Microsoft, nella versione stabile
  con supporto lungo: .NET LTS, C#, WinUI 3 e Windows App SDK, Microsoft.Extensions.*,
  Microsoft Agent Framework, MSTest.
- Una libreria non Microsoft entra solo se Microsoft non ne offre una per lo stesso scopo, e il
  piano dice quale, perché e chi la mantiene.
- Dove Microsoft offre già la funzione (ciclo dell'agente, approvazione degli strumenti,
  compattazione, MCP) la si usa, non la si riscrive.

## IV. Le linee guida Microsoft sono regole

- Le regole che una macchina può controllare le controlla la build: analizzatori .NET attivi,
  stile imposto in compilazione, avvisi trattati come errori, tipi di riferimento annullabili.
- Quelle che una macchina non controlla (Fluent Design, accessibilità, interazione persona-AI)
  sono elencate nel piano con il punto del codice che le applica.
- Una deroga è una riga nel piano con il motivo, non un `#pragma` senza spiegazione.

## V. Prima la specifica

- L'ordine è: costituzione → analisi → specifica (cosa e perché) → piano (come) → compiti → codice.
- Ogni requisito ha un identificatore (`FR-nnn`), almeno una prova che lo esercita e una riga in
  `tasks.md` che dice dov'è il codice. Codice senza requisito non entra.
- Se il codice mostra che la specifica era sbagliata, si corregge prima la specifica.

## VI. Prompt corto, una chiamata quando basta

- Il modello locale scrive pochi token al secondo: ogni strumento in più, ogni riga in più nel
  prompt di sistema, ogni chiamata ausiliaria costa secondi o minuti al medico.
- Nessuna chiamata al modello che il medico non ha chiesto: niente titoli automatici, niente
  giudici, niente riassunti in automatico.
- Il prompt di sistema è stabile da un turno all'altro, così il motore lo legge una volta sola.

## VII. Dire cosa non è provato

- Ogni consegna distingue ciò che è stato eseguito e provato da ciò che è stato solo scritto.
  In particolare: ciò che gira solo su Windows e non è stato compilato o avviato su Windows lo dice.
- Una prova che non può fallire non conta come prova.

## VIII. In italiano, per tutti

- L'interfaccia è in italiano, con i testi nelle risorse e non nel codice.
- Tutto si fa anche da tastiera; ogni controllo ha un nome per le tecnologie assistive; i colori
  vengono dal tema di sistema, compreso il contrasto elevato.

## Governo

Una modifica a questo file è una modifica di versione (semantica: un principio tolto o cambiato è
una versione maggiore) e va motivata nel messaggio di commit.
