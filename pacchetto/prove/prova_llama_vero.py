#!/usr/bin/env python3
"""La prova con llama.cpp vero: il pacchetto fissato in motori.py scaricato da GitHub, installato
e acceso dal router con un modello minuscolo (1 MB, racconti per bambini: quel che scrive non
conta), su qualunque sistema. È la prova che su Windows e macOS non si può fare a tavolino:
il download con l'impronta, l'estrazione, llama-server che parte con i nostri argomenti, la
chiave, l'arresto, la pulizia di un motore rimasto acceso. Serve la rete.

    python3 pacchetto/prove/prova_llama_vero.py [--varianti cpu] [--gguf FILE]

Senza --gguf scarica stories260K.gguf da Hugging Face (ggml-org/models, il modello delle prove
di llama.cpp) e ne controlla l'impronta. Senza --varianti prende quella senza scheda video del
sistema: cpu, o metal sui Mac.
"""
import argparse
import hashlib
import http.client
import importlib.util
import json
import os
import shutil
import sys
import tempfile
import time
import urllib.request

QUI = os.path.dirname(os.path.abspath(__file__))
GGUF_URL = "https://huggingface.co/ggml-org/models/resolve/main/tinyllamas/stories260K.gguf"
GGUF_SHA = "270cba1bd5109f42d03350f60406024560464db173c0e387d91f0426d3bd256d"
E4B = "medgemma-2-e4b"


def carica(nome):
    spec = importlib.util.spec_from_file_location(nome, os.path.join(QUI, "..", nome + ".py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


def controlla(condizione, cosa):
    print(("  ok  " if condizione else "  NO  ") + cosa, flush=True)
    if not condizione:
        raise SystemExit(f"FALLITA: {cosa}")


def richiesta(porta, chiave=None, corpo=None):
    intestazioni = {"Content-Type": "application/json"}
    if chiave:
        intestazioni["Authorization"] = "Bearer " + chiave
    c = http.client.HTTPConnection("127.0.0.1", porta, timeout=120)
    c.request("POST", "/v1/chat/completions", headers=intestazioni,
              body=json.dumps(corpo or {"model": "veloce", "messages": [{"role": "user", "content": "Once upon a time"}],
                                        "max_tokens": 16, "temperature": 0}))
    r = c.getresponse()
    testo = r.read().decode("utf-8", "replace")
    c.close()
    return r.status, testo


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--varianti", default="")
    ap.add_argument("--gguf")
    a = ap.parse_args()
    motori, router = carica("motori"), carica("router")
    sistema, arch = motori.sistema_e_arch()
    varianti = [v for v in a.varianti.split(",") if v] or (["metal"] if sistema == "macOS" else ["cpu"])
    casa = tempfile.mkdtemp(prefix="medagent-llama-")
    registro = []
    try:
        print(f"{sistema} {arch}: llama.cpp {motori.LLAMA_BUILD} ({', '.join(varianti)}) in {casa}", flush=True)
        os.makedirs(os.path.join(casa, "log"))
        os.makedirs(os.path.join(casa, "modelli", E4B))
        gguf = a.gguf
        if not gguf:
            gguf = os.path.join(casa, "modelli", "stories260K.gguf")
            urllib.request.urlretrieve(GGUF_URL, gguf)
            with open(gguf, "rb") as f:
                controlla(hashlib.sha256(f.read()).hexdigest() == GGUF_SHA, "il modello di prova è quello atteso")
        open(os.path.join(casa, "modelli", E4B, "config.json"), "w").close()
        with open(os.path.join(casa, "modelli", E4B, "gguf.json"), "w") as f:
            json.dump({"gguf": os.path.abspath(gguf)}, f)

        fatto = motori.installa_llama(casa, varianti, avanti=lambda riga: print(riga, flush=True))
        controlla(fatto == {"build": motori.LLAMA_BUILD, "varianti": varianti}, "llama.cpp installato dalle pubblicazioni, impronte verificate")
        controlla(motori.llama_installato(casa) == fatto, "l'installazione si ritrova")
        nomi = os.listdir(motori.dir_llama(casa))
        controlla(not [n for n in nomi if motori.DA_TOGLIERE.match(n)], "nella cartella non ci sono i programmi di rete")
        controlla(motori.installa_llama(casa, varianti, avanti=lambda riga: controlla(False, "non riscarica")) == fatto,
                  "una seconda installazione non riscarica niente")
        viste = motori.dispositivi_llama(casa, attesa=120)
        controlla(isinstance(viste, list), f"llama-server parte e dice quali schede vede: {viste}")

        # Ogni opzione che i nostri comandi usano deve esistere in questa build: un modo del piano che
        # ne usa una che non c'è non parte (è successo con la cache degli esperti, su un PC vero).
        modi = {"la ripartizione di llama.cpp": {"fili": 8, "cache_ram_mb": 512},
                "sul processore": {"dispositivo": "cpu"},
                "un margine sulla scheda e un ragionamento corto": {"margine_mb": 7475, "ragionamento": 64},
                "la cache degli esperti in memoria bloccata": {"esperti": "cache", "cache_mb": 9318, "carica": "none"},
                "la cache degli esperti con letture dirette": {"esperti": "cache", "cache_mb": 2253, "carica": "dio"},
                "la cache degli esperti e basta": {"esperti": "cache", "cache_mb": 2253},
                "gli esperti in RAM senza cache": {"esperti": "ram"}}
        for nome, modo in modi.items():
            comando, ambiente = motori.comando(casa, E4B, "clinico", 18499, 8192, dict(modo, motore="llama"), "chiave")
            accettati, errore = motori.argomenti_accettati(comando, ambiente, attesa=120)
            controlla(accettati, f"llama-server accetta gli argomenti di: {nome} {errore}")
        comando, ambiente = motori.comando(casa, E4B, "clinico", 18499, 8192, {"motore": "llama", "argomenti": ["--opzione-che-non-esiste"]}, "chiave")
        accettati, errore = motori.argomenti_accettati(comando, ambiente, attesa=120)
        controlla(not accettati and "opzione-che-non-esiste" in errore, f"e un'opzione che non esiste la rifiuta ({errore})")

        # Il router lo accende: prima un modo che non può partire, poi quello buono
        modo = {"id": "llama-" + varianti[0].split("-")[0], "motore": "llama", "dispositivo": "cpu", "fili": 2, "ram_gb": 1.0, "vram_gb": 0.0}
        with open(os.path.join(casa, "piano.json"), "w") as f:
            json.dump({"modelli": {E4B: {"modi": [dict(modo, id="llama-che-non-parte", dispositivo="cuda", device="CUDA7"), modo]}}}, f)
        router.ATTESA_AVVIO = 180
        r = router.Router(casa, 18400, 2048, "")
        veloce = r.trova("veloce")
        inizio = time.time()
        controlla(r.prepara(veloce), f"il router accende llama-server ({veloce.errore})")
        print(f"      acceso in {time.time() - inizio:.1f} s", flush=True)
        controlla(veloce.modo["id"] == modo["id"], "il modo che non parte è stato saltato")
        controlla(richiesta(veloce.porta)[0] == 401, "senza chiave llama-server non risponde (401)")
        codice, testo = richiesta(veloce.porta, veloce.chiave)
        controlla(codice == 200 and json.loads(testo)["usage"]["completion_tokens"] > 0, "con la chiave del router scrive")
        c = http.client.HTTPConnection("127.0.0.1", veloce.porta, timeout=30)
        c.request("GET", "/slots", headers={"Authorization": "Bearer " + veloce.chiave})
        risposta = c.getresponse()
        risposta.read()
        controlla(risposta.status != 200, f"l'elenco delle conversazioni in corso è spento ({risposta.status})")
        c.request("GET", "/")
        risposta = c.getresponse()
        risposta.read()
        c.close()
        controlla(risposta.status in (401, 404), f"la pagina di chat di llama-server è spenta ({risposta.status})")
        pid = veloce.proc.pid
        controlla(router._e_llama(pid), "il processo si riconosce come llama-server")
        veloce.ferma()
        controlla(not veloce.acceso() and not router._e_llama(pid), "il router lo spegne")

        # Un llama-server rimasto acceso da un router che non c'è più
        controlla(r.prepara(veloce), "si riaccende")
        pid, porta = veloce.proc.pid, veloce.porta
        veloce.proc, veloce.modo = None, None          # come se il router fosse morto
        router.ferma_orfani(casa, registro.append)
        for _ in range(100):
            if not router._e_llama(pid):
                break
            time.sleep(0.2)
        controlla(not router._e_llama(pid) and not router.risponde(porta, "/health"), "un llama-server rimasto acceso viene spento")
        r.log.close()
        print("TUTTO BENE", flush=True)
    finally:
        try:
            router.ferma_orfani(casa)
        except Exception:
            pass
        time.sleep(1)
        shutil.rmtree(casa, ignore_errors=True)


if __name__ == "__main__":
    main()
