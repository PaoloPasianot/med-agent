# med-agent

Un agente AI per medici che gira **interamente sul PC del medico** (o nella rete dello studio), con al centro
la privacy dei dati dei pazienti. Non è un nuovo software da mantenere: è un **pacchetto** che mette insieme,
già configurati, strumenti open source esistenti che i medici di solito non conoscono.

- **Agente**: una distribuzione personalizzata di [goose](https://github.com/aaif-goose/goose) (Linux Foundation, Apache 2.0)
- **Motore LLM locale**: [Colibri](https://github.com/JustVugg/colibri) (Apache 2.0), con modelli piccoli e veloci per l'interfaccia e modelli specializzati per la medicina
- **Azioni nei gestionali**: automazione di Windows tramite accessibilità ([Windows-MCP](https://github.com/CursorTouch/Windows-MCP))

Stato: **ricerca**. Vedi [docs/ricerca-iniziale.md](docs/ricerca-iniziale.md).
