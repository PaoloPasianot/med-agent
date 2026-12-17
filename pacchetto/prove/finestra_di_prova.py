#!/usr/bin/env python3
"""La finestra di MedAgent con un modello e una tastiera finti: per vederla e provarla senza
MedGemma e senza Windows.

    python3 pacchetto/prove/finestra_di_prova.py [--porta 8011] [--lento]

Parte con tre documenti finti già in arrivo e stampa l'indirizzo da aprire nel browser. La
scrittura guidata "batte" in un Millewin immaginario: i tasti si premono scrivendo qui, uno per
riga, e quel che verrebbe battuto viene stampato.

    v        il tasto Scrivi (Ctrl+Alt+V)       s    Salta       z    Indietro
    p NOME   il cursore passa nel programma NOME (per esempio: p chrome.exe)
    t TESTO  il titolo della finestra in primo piano diventa TESTO
    q        esci

La usa finestra_e2e.js, la prova con il browser.
"""
import argparse
import importlib.util
import os
import shutil
import sys
import tempfile
import threading

QUI = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("finti", os.path.join(QUI, "finti.py"))
finti = importlib.util.module_from_spec(spec)
spec.loader.exec_module(finti)
finestra = finti.carica("finestra")


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--porta", type=int, default=8011)
    ap.add_argument("--lento", action="store_true", help="ogni documento ci mette qualche secondo, come con un modello")
    a = ap.parse_args()
    casa = tempfile.mkdtemp(prefix="medagent-finestra-di-prova-")
    arrivo = os.path.join(casa, "arrivo")
    os.makedirs(arrivo)
    for nome in ("esami-tabella.pdf", "lettera-dimissione.txt", "referto-pagina.html"):
        shutil.copy(os.path.join(finti.DOC, nome), arrivo)
    tasti = finti.TastieraFinta(titolo="Millewin - VERDI ANNA 14/02/1943")
    app = finestra.Applicazione(casa, arrivo, "finto", "1", tastiera_di_prova=tasti,
                                estrai=finti.estrattore(finestra.leggi, finestra.scheda, attesa=6.0 if a.lento else 0.0))
    app.modello.stato = "pronto"
    server, gettone = finestra.servizio(app, a.porta)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    app.coda.avvia(pausa=0.3)
    app.non_registrati = tasti.ascolta({"v": app.scrittura.premi, "s": app.scrittura.salta, "z": app.scrittura.indietro})
    print(f"http://127.0.0.1:{server.server_address[1]}/?g={gettone}", flush=True)
    try:
        for riga in sys.stdin:
            comando, _, resto = riga.strip().partition(" ")
            if comando == "q":
                break
            if comando in tasti.azioni:
                prima = len(tasti.battuto)
                tasti.premi(comando)
                print("battuto:", " ".join(tasti.battuto[prima:]) or "(niente)", "|", app.scrittura.stato()["messaggio"], flush=True)
            elif comando == "p":
                tasti.programma = resto
            elif comando == "t":
                tasti.titolo = resto
    except KeyboardInterrupt:
        pass
    finally:
        app.ferma()
        server.shutdown()
        shutil.rmtree(casa, ignore_errors=True)


if __name__ == "__main__":
    main()
