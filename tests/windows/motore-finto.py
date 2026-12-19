#!/usr/bin/env python3
"""motore-finto.py: un motore finto per la prova della finestra su Windows.

Risponde come il motore locale (formato OpenAI, a pezzi) con una trascrizione fissa, così la
prova può vedere una scheda aperta senza scaricare un modello. Solo libreria standard.

    python motore-finto.py PORTA
"""
import json
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

TRASCRIZIONE = """TIPO: esami di laboratorio
DATA: 03/11/2026
PAZIENTE: PROVA FINESTRA
NATO:
STRUTTURA:
ESAMI:
Glicemia | 92 | mg/dL | 70 - 100
Colesterolo | 245 | mg/dL | < 200
DIAGNOSI:
TERAPIE:
CONSIGLI:
"""


class Motore(BaseHTTPRequestHandler):
    def log_message(self, *argomenti):
        pass

    def do_GET(self):
        corpo = json.dumps({"object": "list", "data": [{"id": "motore-finto", "object": "model"}]}).encode()
        self.send_response(200)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(corpo)))
        self.end_headers()
        self.wfile.write(corpo)

    def do_POST(self):
        self.rfile.read(int(self.headers.get("Content-Length") or 0))
        self.send_response(200)
        self.send_header("Content-Type", "text/event-stream")
        self.end_headers()

        def manda(dati):
            self.wfile.write(b"data: " + json.dumps(dati).encode() + b"\n\n")
            self.wfile.flush()

        for riga in TRASCRIZIONE.splitlines(True):
            manda({"id": "finto", "choices": [{"index": 0, "delta": {"content": riga}, "finish_reason": None}]})
        manda({"id": "finto", "choices": [{"index": 0, "delta": {}, "finish_reason": "stop"}]})
        manda({"id": "finto", "choices": [], "usage": {"prompt_tokens": 100, "completion_tokens": 60, "total_tokens": 160}})
        self.wfile.write(b"data: [DONE]\n\n")


if __name__ == "__main__":
    ThreadingHTTPServer(("127.0.0.1", int(sys.argv[1])), Motore).serve_forever()
