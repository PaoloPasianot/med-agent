# med-agent

Un agente AI per medici che gira **interamente sul PC del medico** (o nella rete dello studio), con al centro
la privacy dei dati dei pazienti. Non è un nuovo software da mantenere: è un **pacchetto** che mette insieme,
già configurati, strumenti open source esistenti che i medici di solito non conoscono.

- **Agente** (scelto): una distribuzione personalizzata di [goose](https://github.com/aaif-goose/goose) (Linux Foundation, Apache 2.0)
- **Motore LLM locale**: [Colibri](https://github.com/JustVugg/colibri) (Apache 2.0), con modelli piccoli e veloci per l'interfaccia e modelli specializzati per la medicina
- **Hardware diverso, motori diversi**: MedAgent guarda com'è fatto il PC, prova i modi in cui i modelli possono girarci e tiene il più veloce: il motore su Colibri sul processore, [llama.cpp](https://github.com/ggml-org/llama.cpp) (MIT) dove c'è una scheda video
- **Un modello per compito**: profili *operativo*, *scrittura* e *clinico*, caricati e scaricati su richiesta da [llama-swap](https://github.com/mostlygeek/llama-swap) in base alla RAM del PC
- **Azioni nei gestionali**: automazione di Windows tramite accessibilità ([Windows-MCP](https://github.com/CursorTouch/Windows-MCP))

Stato: **prima versione di prova**. MedGemma 2 gira su CPU nel nostro fork di Colibri
([PaoloPasianot/colibri-gemma](https://github.com/PaoloPasianot/colibri-gemma)) e goose lo usa. Per
provarlo sul proprio PC (Linux, macOS, Windows 10 e 11): [docs/installazione.md](docs/installazione.md).

Cosa sa fare oggi, tutto sul PC:

- `medagent finestra`: una finestra al posto del terminale. I documenti salvati nella cartella di
  arrivo vengono trascritti in schede, da rileggere con il documento accanto; i valori si copiano o,
  su Windows, si fanno battere nel gestionale un tasto alla volta;
- `medagent referto FILE`: commenta un referto (valori fuori norma, criticità);
- `medagent estrai FILE`: da un documento in quasi ogni formato (PDF anche scansionati, Word, immagini,
  file firmati) ricava la **scheda** con paziente, esami, diagnosi e terapie, e ricontrolla ogni voce
  sul testo del documento;
- `medagent`: chat con l'agente, che legge i file che gli si indicano.

Cosa non sa ancora fare: leggere dal browser e trovare da solo i campi del gestionale. Il flusso reale di un medico
di medicina generale (portale regionale in Chrome, Millewin, Doctolib Pro) e la scaletta per arrivarci
sono in [docs/flusso-medico.md](docs/flusso-medico.md). Il primo passo è un sopralluogo sul PC del
medico con la sonda di `pacchetto/windows`.

**In corso: l'agente nativo.** goose sarà sostituito da un agente nostro scritto con lo stack
Microsoft (.NET 10, Microsoft Agent Framework, WinUI 3), specificato prima di essere scritto. La
libreria, la riga di comando e i ViewModel hanno 243 prove. L'applicazione per Windows ha la chat, la
pagina delle schede con la scrittura guidata, skill, cose da fare, scelta del modello e i **lavori**:
compiti spiegati a parole che il modello esegue da solo, anche a un'ora stabilita, usando pagine web e
programmi con il mouse. Serve il modello clinico. I lavori sono provati con MedGemma vero su un portale e un gestionale
inventati, non ancora su Millewin o Doctolib. Il pacchetto usa ancora goose. Vedi [docs/agente-nativo.md](docs/agente-nativo.md).

- [docs/agente-nativo.md](docs/agente-nativo.md): l'agente che sostituirà goose: stato, come compilarlo e provarlo
- [docs/flusso-medico.md](docs/flusso-medico.md): il flusso del medico, cosa manca, la scaletta
- [docs/ricerca-iniziale.md](docs/ricerca-iniziale.md): agenti, modelli, privacy, normativa
- [docs/modelli-e-medgemma.md](docs/modelli-e-medgemma.md): profili di modello per compito e piano per MedGemma 2 su Colibri
- [docs/hardware-e-motori.md](docs/hardware-e-motori.md): la scansione dell'hardware, i due motori, la misura che sceglie; cosa è provato e cosa no
- [docs/ricerca-motori-hardware.md](docs/ricerca-motori-hardware.md): la ricerca su motori e hardware (dicembre 2026), con le fonti
