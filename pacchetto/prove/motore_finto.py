#!/usr/bin/env python3
"""motore_finto.py: un motore finto per provare il router e la misura senza modelli.

Fa le veci di `coli` (serve e stop) e di llama-server (con "llama" come primo argomento, e la
chiave in LLAMA_API_KEY come quello vero). Risponde a /v1/models, /health e /v1/chat/completions
con l'elenco dei valori fuori norma del referto di prova, alla velocità chiesta nell'ambiente:
FINTO_LETTURA e FINTO_SCRITTURA (token al secondo), FINTO_RISPOSTA=guasta per una risposta senza
senso, FINTO_MUTO=N per N token iniziali senza niente che si veda (come un modello che apre un
ragionamento). Un llama finto con --device CUDA9 non parte, come quello vero con una scheda che
non c'è; i suoi argomenti finiscono nel registro, per le prove che li controllano.
"""
import http.client
import http.server
import json
import os
import socketserver
import sys
import threading
import time

RISPOSTA = ["Globuli rossi: 3,92 10^6/uL\n", "Emoglobina: 11,2 g/dL\n", "Ematocrito: 34,1 %\n", "Glicemia: 138 mg/dL\n",
            "HbA1c: 58 mmol/mol\n", "Creatinina: 1,48 mg/dL\n", "eGFR: 47\n", "Potassio: 5,3 mmol/L\n"]


def argomento(nome, predefinito=None):
    return sys.argv[sys.argv.index(nome) + 1] if nome in sys.argv else predefinito


def main():
    llama = sys.argv[1] == "llama"
    porta = int(argomento("--port"))
    if sys.argv[1] == "stop":
        try:
            c = http.client.HTTPConnection("127.0.0.1", porta, timeout=5)
            c.request("POST", "/spegni")
            c.getresponse().read()
        except OSError:
            pass
        return
    if llama:
        print("argomenti: " + " ".join(sys.argv[2:]), flush=True)
    if llama and argomento("--device") == "CUDA9":
        sys.exit("error while handling argument \"--device\": invalid device: CUDA9")
    chiave = os.environ.get("LLAMA_API_KEY", "") if llama else ""
    lettura, scrittura = float(os.environ.get("FINTO_LETTURA", "4000")), float(os.environ.get("FINTO_SCRITTURA", "400"))
    pezzi = ["/" * 80] if os.environ.get("FINTO_RISPOSTA") == "guasta" else RISPOSTA
    muto = int(os.environ.get("FINTO_MUTO", "0"))

    class Gestore(http.server.BaseHTTPRequestHandler):
        def log_message(self, *a):
            pass

        def _json(self, codice, dati):
            corpo = json.dumps(dati).encode()
            self.send_response(codice)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(corpo)))
            self.end_headers()
            self.wfile.write(corpo)

        def do_GET(self):
            if self.path in ("/health", "/v1/models"):
                return self._json(200, {"status": "ok", "data": []})
            self._json(404, {})

        def do_POST(self):
            corpo = self.rfile.read(int(self.headers.get("Content-Length") or 0))
            if self.path == "/spegni":
                self._json(200, {})
                threading.Thread(target=server.shutdown, daemon=True).start()
                return
            if chiave and self.headers.get("Authorization") != "Bearer " + chiave:
                return self._json(401, {"error": {"message": "Invalid API Key"}})
            dati = json.loads(corpo or b"{}")
            n = max(1, min(int(dati.get("max_tokens") or 64), muto + 8 * len(pezzi)))
            time.sleep(800 / lettura)
            self.send_response(200)
            self.send_header("Content-Type", "text/event-stream")
            self.end_headers()
            for i in range(n):
                j = i - muto
                if j < 0:
                    delta = {"reasoning_content": ""}   # un token che non si vede
                else:
                    delta = {"content": pezzi[(j // 8) % len(pezzi)] if j % 8 == 0 else "."}   # una riga ogni otto token
                riga = {"choices": [{"delta": delta, "finish_reason": None}], "model": dati.get("model")}
                self.wfile.write(b"data: " + json.dumps(riga).encode() + b"\n\n")
                self.wfile.flush()
                time.sleep(1 / scrittura)
            fine = {"choices": [], "usage": {"prompt_tokens": 800, "completion_tokens": n}}
            self.wfile.write(b"data: " + json.dumps(fine).encode() + b"\n\ndata: [DONE]\n\n")

    class Server(http.server.ThreadingHTTPServer):
        daemon_threads = True

        def server_bind(self):   # senza chiedere al sistema il nome di 127.0.0.1 (su alcuni Mac: dieci secondi)
            socketserver.TCPServer.server_bind(self)
            self.server_name, self.server_port = "127.0.0.1", porta

    server = Server(("127.0.0.1", porta), Gestore)
    server.serve_forever()


if __name__ == "__main__":
    main()
