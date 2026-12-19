#!/usr/bin/env python3
"""motore-copione.py: un motore finto che recita un copione, e il portale di prova.

Serve alla prova dei lavori su Windows (prova-lavori.ps1): al posto del modello c'è un elenco di
chiamate a strumenti già decise, così la prova controlla il programma e non il modello. Sulla stessa
porta ci sono le pagine di portale/, sotto /portale/. Solo libreria standard.

    python motore-copione.py PORTA COPIONE.json DIARIO.txt

Il copione è un elenco di risposte: {"testo": "..."} oppure {"usa": "browser_act", "con": {"id": "@pulsante «Cerca»"}}.
Un valore che comincia con @ diventa il numero scritto davanti a quel controllo nell'ultima cosa
letta dallo strumento. Nel diario finisce tutto quello che gli strumenti hanno risposto.
"""
import json
import re
import sys
import time
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from threading import Lock

QUI = Path(__file__).resolve().parent
chiusura = Lock()


class Motore(SimpleHTTPRequestHandler):
    copione = []
    diario = None

    def log_message(self, *argomenti):
        pass

    def rispondi(self, tipo, corpo, intestazioni=()):
        self.send_response(200)
        self.send_header("Content-Type", tipo)
        self.send_header("Content-Length", str(len(corpo)))
        for nome, valore in intestazioni:
            self.send_header(nome, valore)
        self.end_headers()
        self.wfile.write(corpo)

    def do_GET(self):
        if self.path.startswith("/v1/"):
            self.rispondi("application/json", json.dumps({"object": "list", "data": [{"id": "motore-finto", "object": "model"}]}).encode())
        elif self.path.startswith("/portale/lenta"):
            time.sleep(2.5)
            self.rispondi("text/html; charset=utf-8", "<title>Pagina lenta</title><h1>Arrivata dopo l'attesa</h1>".encode())
        elif self.path.startswith("/portale/programma.exe"):
            self.rispondi("application/octet-stream", b"MZ non e' un programma", [("Content-Disposition", "attachment")])
        elif self.path.startswith("/portale/"):
            super().do_GET()
        else:
            self.send_error(404)

    def do_POST(self):
        richiesta = json.loads(self.rfile.read(int(self.headers.get("Content-Length") or 0)))
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.end_headers()
        for pezzo in self.risposta(richiesta):
            self.wfile.write(b"data: " + json.dumps(pezzo).encode() + b"\n\n")
        self.wfile.write(b"data: [DONE]\n\n")

    def risposta(self, richiesta):
        # Chi non ha strumenti (la trascrizione di un documento arrivato) non fa parte del copione.
        if not richiesta.get("tools"):
            passo = {"testo": "TIPO: altro"}
        else:
            with chiusura:
                passo = Motore.copione.pop(0) if Motore.copione else {"testo": "Il copione è finito."}
                letto = next((m["content"] for m in reversed(richiesta["messages"]) if m["role"] == "tool"), "")
                Motore.diario.write(f"--- strumento:\n{letto}\n+++ motore: {json.dumps(passo, ensure_ascii=False)}\n")
                Motore.diario.flush()
        if "testo" in passo:
            delta, fine = {"content": passo["testo"]}, "stop"
        else:
            letture = [m["content"] for m in reversed(richiesta["messages"]) if m["role"] == "tool"]
            argomenti = {nome: numero(valore, letture) for nome, valore in passo["con"].items()}
            delta = {"tool_calls": [{"index": 0, "id": f"call_{time.time_ns()}", "type": "function",
                                     "function": {"name": passo["usa"], "arguments": json.dumps(argomenti)}}]}
            fine = "tool_calls"
        yield {"id": "finto", "choices": [{"index": 0, "delta": delta, "finish_reason": None}]}
        yield {"id": "finto", "choices": [{"index": 0, "delta": {}, "finish_reason": fine}]}
        yield {"id": "finto", "choices": [], "usage": {"prompt_tokens": 100, "completion_tokens": 20, "total_tokens": 120}}


def numero(valore, letture):
    """Il numero del controllo con quel nome, nella lettura più recente che lo mostra."""
    if not (isinstance(valore, str) and valore.startswith("@")):
        return valore
    for testo in letture:
        trovato = re.search(r"\[(\d+)\] " + re.escape(valore[1:]), testo)
        if trovato:
            return int(trovato.group(1))
    return 0


if __name__ == "__main__":
    Motore.copione = json.loads(Path(sys.argv[2]).read_text(encoding="utf-8-sig"))
    Motore.diario = open(sys.argv[3], "a", encoding="utf-8")
    ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), partial(Motore, directory=str(QUI))).serve_forever()
