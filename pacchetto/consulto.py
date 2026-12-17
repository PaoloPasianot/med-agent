#!/usr/bin/env python3
"""consulto.py: lo strumento "consulto_clinico" per goose, un server MCP su stdin e stdout.

Nella chat lavora il modello veloce (MedGemma 2 E4B), che legge i file e usa gli strumenti. Quando
la domanda è clinica (farmaci e dosi, interpretazione di esami, diagnosi differenziale, terapie)
chiama questo strumento con la domanda e i dati del caso, e risponde il modello clinico (MedGemma 2
26B-A4B, se installato) attraverso il router di MedAgent. La risposta arriva al medico così com'è;
al modello veloce arriva solo una nota, perché non la riscriva (riscriverla costava più di un minuto
a risposta). goose avvia questo server per ogni sessione: il consulente ricorda gli scambi della
sessione, così una domanda successiva sullo stesso caso ha il suo contesto.

    consulto.py --porta 8000 --compito ~/medagent/compiti/consulto.md [--profilo clinico]

Il protocollo è MCP (JSON-RPC 2.0, un messaggio JSON per riga): initialize, tools/list, tools/call,
ping. Su stdout escono solo i messaggi del protocollo. Solo libreria standard di Python.
"""
import argparse
import importlib.util
import json
import os
import sys
import time

DESCRIZIONE = (
    "Chiede un parere al modello clinico di MedAgent, un modello medico più grande e più accurato. "
    "Usalo per ogni domanda clinica: farmaci e dosi (anche con insufficienza renale o epatica), "
    "interazioni, interpretazione di esami e referti, diagnosi differenziale, terapie, linee guida. "
    "Passa la domanda e tutti i dati del caso che hai (età, sesso, valori, farmaci, testo del "
    "referto). La risposta viene mostrata al medico così com'è."
)
ISTRUZIONI = (
    "Per le domande cliniche (farmaci e dosi, esami, diagnosi, terapie) chiama consulto_clinico "
    "invece di rispondere da solo, anche se mancano dati: il consulente sa dire cosa serve. "
    "La sua risposta è già mostrata al medico: non ripeterla e non riassumerla, aggiungi al "
    "massimo una frase. Per le domande successive sullo stesso caso chiamalo di nuovo: ricorda "
    "gli scambi precedenti."
)
# Quello che il modello veloce vede del consulto. Tre prove con goose: con il parere intero lo
# riscriveva (un minuto e più); con una nota che chiedeva una frase breve ricopiava la nota; con
# una frase neutra non capiva che il consulto era concluso e lo richiamava, all'infinito. Così gli
# si dice che è concluso e gli si dà la frase da scrivere.
NOTA_PER_IL_MODELLO = ("Consulto concluso: il medico ha già letto il parere. Non chiamare di nuovo il "
                       "consulto per questa domanda. Rispondi soltanto: «Questo è il parere del consulto "
                       "clinico: la decisione resta a te.»")
STRUMENTO = {
    "name": "consulto_clinico",
    "description": DESCRIZIONE,
    "inputSchema": {
        "type": "object",
        "properties": {
            "domanda": {"type": "string", "description": "La domanda clinica, in italiano."},
            "contesto": {"type": "string", "description": "I dati del caso: età, sesso, valori, farmaci, "
                                                          "testo del referto. Vuoto se non ce ne sono."},
        },
        "required": ["domanda"],
    },
}


def accanto(nome):
    """Un modulo accanto a questo file (python -I non mette la sua cartella nel path)."""
    percorso = os.path.join(os.path.dirname(os.path.abspath(__file__)), nome + ".py")
    spec = importlib.util.spec_from_file_location(nome, percorso)
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


def scrivi(messaggio):
    sys.stdout.write(json.dumps(messaggio, ensure_ascii=False) + "\n")
    sys.stdout.flush()


def consulto(a, modello, storia, domanda, contesto):
    """(testo, errore): la risposta del modello clinico. storia: gli scambi di questa sessione,
    cresce con questo (il modello clinico rilegge solo la parte nuova: il motore riusa il resto)."""
    if not storia:
        storia.append({"role": "system", "content": open(a.compito, encoding="utf-8").read().strip()})
    utente = f"Domanda del medico: {domanda.strip()}"
    if contesto and contesto.strip():
        utente += f"\n\nDati del caso:\n{contesto.strip()}"
    t0 = time.time()
    try:
        testo, motivo, _ = modello.genera(a.porta, a.profilo, storia + [{"role": "user", "content": utente}],
                                          a.max_token, 0.2)
    except modello.ErroreModello as e:
        return None, f"Il consulto non è riuscito: {e}"
    testo = testo.strip()
    if not testo:
        return None, "Il modello clinico non ha dato una risposta."
    storia += [{"role": "user", "content": utente}, {"role": "assistant", "content": testo}]
    if motivo == "length":
        testo += "\n\n_(risposta interrotta al limite di lunghezza)_"
    return f"**Consulto clinico** ({time.time() - t0:.0f} s)\n\n{testo}", None


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--porta", default="8000")
    ap.add_argument("--compito", required=True, help="il prompt di sistema del consulente")
    ap.add_argument("--profilo", default="clinico", help="il profilo del router che risponde")
    ap.add_argument("--max-token", type=int, default=1500)
    a = ap.parse_args()
    for flusso in (sys.stdin, sys.stdout):   # JSON in UTF-8 anche su Windows
        try:
            flusso.reconfigure(encoding="utf-8")
        except (AttributeError, ValueError):
            pass
    modello = accanto("modello")
    storia = []
    for riga in sys.stdin:
        riga = riga.strip()
        if not riga:
            continue
        try:
            msg = json.loads(riga)
        except ValueError:
            scrivi({"jsonrpc": "2.0", "id": None, "error": {"code": -32700, "message": "JSON non valido"}})
            continue
        if not isinstance(msg, dict):
            continue
        metodo, ident, parametri = msg.get("method"), msg.get("id"), msg.get("params") or {}
        if ident is None:   # una notifica (initialized, cancelled): nessuna risposta
            continue
        if metodo == "initialize":
            risultato = {"protocolVersion": parametri.get("protocolVersion") or "2025-06-18",
                         "capabilities": {"tools": {}},
                         "serverInfo": {"name": "medagent-consulto", "version": "1"},
                         "instructions": ISTRUZIONI}
        elif metodo == "ping":
            risultato = {}
        elif metodo == "tools/list":
            risultato = {"tools": [STRUMENTO]}
        elif metodo == "tools/call":
            argomenti = parametri.get("arguments") or {}
            if parametri.get("name") != STRUMENTO["name"]:
                scrivi({"jsonrpc": "2.0", "id": ident, "error": {"code": -32602, "message": "strumento sconosciuto"}})
                continue
            if not str(argomenti.get("domanda") or "").strip():
                risultato = {"content": [{"type": "text", "text": "Manca la domanda."}], "isError": True}
            else:
                testo, errore = consulto(a, modello, storia, str(argomenti["domanda"]), str(argomenti.get("contesto") or ""))
                if errore:
                    risultato = {"content": [{"type": "text", "text": errore}], "isError": True}
                else:   # la risposta al medico; al modello veloce solo la nota, così non la riscrive
                    risultato = {"content": [{"type": "text", "text": testo,
                                              "annotations": {"audience": ["user"], "priority": 1.0}},
                                             {"type": "text", "text": NOTA_PER_IL_MODELLO,
                                              "annotations": {"audience": ["assistant"]}}],
                                 "isError": False}
        else:
            scrivi({"jsonrpc": "2.0", "id": ident, "error": {"code": -32601, "message": f"metodo sconosciuto: {metodo}"}})
            continue
        scrivi({"jsonrpc": "2.0", "id": ident, "result": risultato})


if __name__ == "__main__":
    main()
