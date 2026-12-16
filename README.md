# med-agent

Un agente AI per medici che gira **interamente sul PC del medico** (o nella rete dello studio), con al centro
la privacy dei dati dei pazienti. Non è un nuovo software da mantenere: è un **pacchetto** che mette insieme,
già configurati, strumenti open source esistenti che i medici di solito non conoscono.

- **Agente** (scelto): una distribuzione personalizzata di [goose](https://github.com/aaif-goose/goose) (Linux Foundation, Apache 2.0)
- **Motore LLM locale**: [Colibri](https://github.com/JustVugg/colibri) (Apache 2.0), con modelli piccoli e veloci per l'interfaccia e modelli specializzati per la medicina
- **Un modello per compito**: profili *operativo*, *scrittura* e *clinico*, caricati e scaricati su richiesta da [llama-swap](https://github.com/mostlygeek/llama-swap) in base alla RAM del PC
- **Azioni nei gestionali**: automazione di Windows tramite accessibilità ([Windows-MCP](https://github.com/CursorTouch/Windows-MCP))

Stato: **prima versione di prova**. MedGemma 2 gira su CPU nel nostro fork di Colibri
([PaoloPasianot/colibri-gemma](https://github.com/PaoloPasianot/colibri-gemma)) e goose lo usa. Per
provarlo sul proprio PC (Linux, macOS, Windows 10 e 11): [docs/installazione.md](docs/installazione.md).

- [docs/ricerca-iniziale.md](docs/ricerca-iniziale.md): agenti, modelli, privacy, normativa
- [docs/modelli-e-medgemma.md](docs/modelli-e-medgemma.md): profili di modello per compito e piano per MedGemma 2 su Colibri
