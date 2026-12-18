#!/usr/bin/env python3
"""finestra.py: la finestra di MedAgent, al posto del terminale.

    finestra.py --casa ~/medagent --modello ID [--porta-modello 8000] [--avvia COMANDO]

Un piccolo servizio su questo PC (solo 127.0.0.1) e una pagina nel browser: i documenti salvati
nella cartella di arrivo compaiono in un elenco, il modello li trascrive uno alla volta, e il
medico rilegge ogni scheda con il documento accanto, corregge, copia, oppure fa scrivere i
valori nel gestionale con un tasto (tastiera.py, su Windows).

Sicurezza: il servizio risponde solo a chi ha il gettone che nasce a ogni avvio (lo riceve il
browser aperto da qui), solo a richieste indirizzate a 127.0.0.1 e, per le modifiche, solo alla
pagina stessa: un altro sito aperto nel browser non può leggere né comandare niente. La pagina
non carica niente dalla rete. Solo libreria standard di Python (3.9 o più recente).
"""
import argparse
import http.server
import importlib.util
import json
import os
import re
import secrets
import shutil
import signal
import socketserver
import subprocess
import sys
import threading
import urllib.parse
import urllib.request
import webbrowser

QUI = os.path.dirname(os.path.abspath(__file__))
PAGINA = {"/": ("index.html", "text/html; charset=utf-8"), "/pagina.css": ("pagina.css", "text/css; charset=utf-8"),
          "/pagina.js": ("pagina.js", "text/javascript; charset=utf-8")}
# La pagina carica solo i suoi tre file, e niente da fuori.
REGOLE = ("default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; connect-src 'self'; "
          "frame-src 'self'; object-src 'self'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'")


def accanto(nome):
    """Un modulo accanto a questo file (python -I non mette la sua cartella nel path)."""
    spec = importlib.util.spec_from_file_location(nome, os.path.join(QUI, nome + ".py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


leggi, scheda, modello, coda, tastiera = (accanto(n) for n in ("leggi", "scheda", "modello", "coda", "tastiera"))
_senza_proxy = urllib.request.build_opener(urllib.request.ProxyHandler({})).open


class Modello:
    """Se il modello locale è acceso; se è spento e si sa come accenderlo, lo accende."""

    def __init__(self, porta, avvia=None):
        self.porta, self.avvia, self.stato, self.errore = porta, avvia, "spento", ""

    def vivo(self):
        try:
            with _senza_proxy(f"http://127.0.0.1:{self.porta}/v1/models", timeout=3):
                return True
        except OSError:
            return False

    def acceso(self):
        return self.stato == "pronto"

    def segui(self, fine, pausa=4.0):
        """Il filo che tiene aggiornato lo stato; al primo giro, se serve, accende il modello."""
        provato = False
        while not fine.is_set():
            if self.vivo():
                self.stato, self.errore = "pronto", ""
            elif self.avvia and not provato:
                provato, self.stato = True, "accensione"
                try:   # il lanciatore sa quale modello e con quali opzioni: `medagent avvia`
                    comando = ["cmd", "/c", self.avvia, "avvia"] if os.name == "nt" else [self.avvia, "avvia"]
                    esito = subprocess.run(comando, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, timeout=900,
                                           creationflags=0x08000000 if os.name == "nt" else 0)
                    if esito.returncode != 0:
                        self.errore = esito.stdout.decode("utf-8", "replace").strip()[-300:]
                except (OSError, subprocess.TimeoutExpired) as e:
                    self.errore = str(e)
                continue
            else:
                self.stato = "spento"
            fine.wait(pausa)


class Applicazione:
    """Tutto quello che il servizio tiene: la coda, la scrittura guidata, lo stato del modello."""

    def __init__(self, casa, arrivo, id_modello, porta_modello, avvia=None, estrai=None, tastiera_di_prova=None):
        """estrai e tastiera_di_prova servono alle prove: una trascrizione senza modello e una
        tastiera che non batte davvero."""
        self.casa, self.id_modello = casa, id_modello
        self.fine = threading.Event()
        self.modello = Modello(porta_modello, avvia)
        self.registro = tastiera.Registro(os.path.join(casa, "registro"))
        self.tastiera = tastiera_di_prova or tastiera.tastiera_di_sistema()
        self.scrittura = tastiera.Scrittura(self.tastiera, self.registro) if self.tastiera else None
        self.tasti, self.non_registrati, self.errore_tasti = dict(tastiera.TASTI_PREDEFINITI), [], ""
        self.compito = self.sistema = ""
        for nome, attributo in (("scheda.md", "compito"), ("scheda-sistema.md", "sistema")):
            try:
                with open(os.path.join(casa, "compiti", nome), encoding="utf-8") as f:
                    setattr(self, attributo, f.read())
            except OSError:
                pass
        self.coda = coda.Coda(os.path.join(casa, "schede"), arrivo, estrai or self.estrai, tastiera.controlla_modello,
                              scheda.correggi_esame, scheda.da_controllare, self.registro)

    def estrai(self, percorso, su_righe):
        """Per la coda: dal file alla scheda, con il modello vero."""
        documento = leggi.leggi_documento(percorso)
        righe = [0]

        def su_testo(pezzo):
            righe[0] += pezzo.count("\n")
            su_righe(righe[0])

        def chiedi(testo):
            messaggi = ([{"role": "system", "content": self.sistema}] if self.sistema else []) \
                + [{"role": "user", "content": self.compito.replace("{{ testo }}", testo)}]
            try:
                risposta, motivo, _ = modello.genera(self.modello.porta, self.id_modello, messaggi, 2500, 0.0, su_testo)
            except modello.ErroreModello as e:
                if not self.modello.vivo():
                    self.modello.stato = "spento"
                    raise coda.Spento()
                raise RuntimeError(str(e))
            return risposta, motivo

        risultato = scheda.da_documento(documento, chiedi, 7000, os.path.basename(percorso))
        mostrabile = leggi.originale(percorso)
        return risultato, documento.testo, mostrabile[1] if mostrabile else None

    def avvia(self):
        threading.Thread(target=self.modello.segui, args=(self.fine,), name="modello", daemon=True).start()
        self.coda.avvia(modello_acceso=self.modello.acceso)
        if self.scrittura:
            try:
                self.tasti = tastiera.tasti_scelti()
            except ValueError as e:
                self.errore_tasti = f"MEDAGENT_TASTI: {e}"
            self.non_registrati = self.tastiera.ascolta({self.tasti["scrivi"]: self.scrittura.premi,
                                                         self.tasti["salta"]: self.scrittura.salta,
                                                         self.tasti["indietro"]: self.scrittura.indietro})

    def ferma(self):
        self.fine.set()
        self.coda.ferma()
        if self.tastiera:
            self.tastiera.smetti()

    def spegni(self, server, tutto):
        """Chiude il servizio. Con `tutto` lascia il compito al lanciatore (`medagent ferma`), che
        ferma anche il modello e poi richiama qui per chiudere il servizio."""
        if tutto:
            comando = ["cmd", "/c", self.modello.avvia, "ferma"] if os.name == "nt" else [self.modello.avvia, "ferma"]
            try:
                subprocess.Popen(comando, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                                 creationflags=0x08000000 if os.name == "nt" else 0, start_new_session=os.name != "nt")
                return
            except OSError:
                pass
        server.shutdown()

    # --- quel che la pagina chiede

    def stato(self):
        scrittura = {"disponibile": bool(self.scrittura)}
        if self.scrittura:
            scrittura.update(self.scrittura.stato(), tasti={a: tastiera.mostra_tasto(t) for a, t in self.tasti.items()},
                             non_registrati=[tastiera.mostra_tasto(t) for t in self.non_registrati],
                             errore=self.errore_tasti)
        return {"modello": self.modello.stato, "errore_modello": self.modello.errore, "arrivo": self.coda.arrivo,
                "documenti": self.coda.elenco(), "scrittura": scrittura,
                "modelli_battitura": [list(m) for m in tastiera.MODELLI]}

    def _voci_da_scrivere(self, dati):
        data = dati["scheda"]["documento"].get("data") or ""
        return [{"riga": i, "nome": e["nome"], "risultato": e["risultato"], "unita": e["unita"],
                 "riferimento": e["riferimento"], "data": data}
                for i, e in enumerate(dati["scheda"]["esami"]) if e.get("scelto")]

    def aggiorna(self, id_voce, modifiche):
        dati = self.coda.aggiorna(id_voce, modifiche)
        if self.scrittura and self.scrittura.id == id_voce:   # la scrittura in corso segue la scheda
            if not dati["paziente_controllato"]:
                self.scrittura.ferma("Scrittura fermata: il controllo del paziente non è più confermato.")
            else:
                self.scrittura.aggiorna(self._voci_da_scrivere(dati), dati["battitura"])
        return dati

    def scrivi(self, id_voce):
        if not self.scrittura:
            raise ValueError("la scrittura con i tasti c'è solo su Windows: qui usa i pulsanti Copia")
        dati = self.coda.scheda(id_voce)
        if "scheda" not in dati:
            raise ValueError("la scheda non è ancora pronta")
        self.scrittura.attiva(id_voce, self._voci_da_scrivere(dati), dati["battitura"], dati["scheda"]["paziente"],
                              dati["voce"]["nome"], dati["paziente_controllato"])

    def comando_scrittura(self, azione, riga=None):
        if not self.scrittura:
            raise ValueError("la scrittura con i tasti c'è solo su Windows")
        if azione == "vai" and isinstance(riga, int):
            self.scrittura.vai(riga)
        elif azione in ("ferma", "salta", "indietro", "sblocca"):
            getattr(self.scrittura, azione)()
        else:
            raise ValueError("comando sconosciuto")

    def fatto(self, id_voce, cancella_documento):
        if self.scrittura and self.scrittura.id == id_voce:
            self.scrittura.ferma("")
        return self.coda.fatto(id_voce, cancella_documento)


class Errore(Exception):
    def __init__(self, codice, messaggio):
        super().__init__(messaggio)
        self.codice = codice


class Richiesta(http.server.BaseHTTPRequestHandler):
    app = None        # l'Applicazione
    gettone = ""
    protocol_version = "HTTP/1.1"
    server_version = "MedAgent"
    sys_version = ""

    def log_message(self, *argomenti):   # niente righe con i nomi dei documenti nel terminale
        pass

    # --- i controlli

    def _controlla(self, modifica):
        porta = self.server.server_address[1]
        if self.headers.get("Host") not in (f"127.0.0.1:{porta}", f"localhost:{porta}"):
            raise Errore(403, "richiesta non indirizzata a questo PC")
        biscotti = dict(p.strip().split("=", 1) for p in (self.headers.get("Cookie") or "").split(";") if "=" in p)
        if not secrets.compare_digest(biscotti.get("medagent", ""), self.gettone):
            raise Errore(403, "Questa finestra non è più valida: riaprila con l'icona di MedAgent o con `medagent finestra`.")
        if modifica:
            origine = self.headers.get("Origin")
            if self.headers.get("X-MedAgent") != "1" or (origine and origine not in (f"http://127.0.0.1:{porta}", f"http://localhost:{porta}")):
                raise Errore(403, "richiesta non partita dalla finestra di MedAgent")

    def _rispondi(self, codice, corpo, tipo, altre=()):
        self.send_response(codice)
        self.send_header("Content-Type", tipo)
        self.send_header("Content-Length", str(len(corpo)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Referrer-Policy", "no-referrer")
        for nome, valore in altre:
            self.send_header(nome, valore)
        self.end_headers()
        self.wfile.write(corpo)

    def _json(self, dati, codice=200):
        self._rispondi(codice, json.dumps(dati, ensure_ascii=False).encode("utf-8"), "application/json; charset=utf-8")

    def _errore(self, codice, messaggio):
        self.close_connection = True   # il corpo della richiesta può non essere stato letto
        self._json({"errore": messaggio}, codice)

    def _corpo(self, massimo):
        try:
            lunghezza = int(self.headers.get("Content-Length") or 0)
        except ValueError:
            raise Errore(400, "richiesta senza lunghezza")
        if lunghezza > massimo:
            self.close_connection = True
            raise Errore(413, "troppo grande")
        return self.rfile.read(lunghezza)

    def _gestisci(self, funzione, modifica):
        try:
            try:
                funzione()
            except Errore as e:
                self._errore(e.codice, str(e))
            except KeyError:
                self._errore(404, "questo documento non è più in elenco")
            except ValueError as e:
                self._errore(400, str(e))
            except (BrokenPipeError, ConnectionResetError):
                raise
            except Exception as e:   # un errore nostro: lo dice, non chiude il servizio
                self._errore(500, f"errore interno: {e!r}")
        except (BrokenPipeError, ConnectionResetError):
            self.close_connection = True   # il browser ha chiuso prima della risposta: niente da dire

    # --- le pagine

    def do_GET(self):
        self._gestisci(self._get, False)

    def do_POST(self):
        self._gestisci(self._post, True)

    def _get(self):
        url = urllib.parse.urlsplit(self.path)
        porta = self.server.server_address[1]
        if url.path == "/" and "g" in urllib.parse.parse_qs(url.query):
            # Il primo ingresso, con il gettone nell'indirizzo: diventa un biscotto e l'indirizzo si ripulisce.
            if self.headers.get("Host") not in (f"127.0.0.1:{porta}", f"localhost:{porta}"):
                raise Errore(403, "richiesta non indirizzata a questo PC")
            if not secrets.compare_digest(urllib.parse.parse_qs(url.query)["g"][0], self.gettone):
                raise Errore(403, "Questa finestra non è più valida: riaprila con l'icona di MedAgent o con `medagent finestra`.")
            return self._rispondi(303, b"", "text/plain", [("Location", "/"), (
                "Set-Cookie", f"medagent={self.gettone}; Path=/; HttpOnly; SameSite=Strict")])
        if url.path == "/api/vivo":   # per `medagent finestra` lanciato due volte: c'è già qualcuno?
            return self._json({"medagent": True})
        self._controlla(False)
        if url.path in PAGINA:
            nome, tipo = PAGINA[url.path]
            with open(os.path.join(QUI, "pagina", nome), "rb") as f:
                return self._rispondi(200, f.read(), tipo, [("Content-Security-Policy", REGOLE)])
        if url.path == "/api/stato":
            return self._json(self.app.stato())
        m = re.fullmatch(r"/api/scheda/([0-9a-f]{12})", url.path)
        if m:
            return self._json(self.app.coda.scheda(m.group(1)))
        m = re.fullmatch(r"/api/documento/([0-9a-f]{12})", url.path)
        if m:
            # Solo PDF e immagini, e con il loro tipo: mai una pagina web di un documento, che
            # qui dentro avrebbe i permessi della finestra.
            mostrabile = leggi.originale(self.app.coda.scheda(m.group(1))["voce"]["percorso"])
            if not mostrabile:
                raise Errore(404, "questo documento si può vedere solo come testo")
            return self._rispondi(200, mostrabile[0], mostrabile[1], [("Content-Disposition", "inline")])
        raise Errore(404, "pagina inesistente")

    def _post(self):
        self._controlla(True)
        url = urllib.parse.urlsplit(self.path)
        if url.path == "/api/carica":
            nome = (urllib.parse.parse_qs(url.query).get("nome") or ["documento"])[0]
            return self._json({"voce": self.app.coda.carica(nome, self._corpo(coda.MAX_CARICATO))})
        try:
            dati = json.loads(self._corpo(1 << 20) or b"{}")
        except ValueError:
            raise Errore(400, "richiesta non leggibile")
        if not isinstance(dati, dict):
            raise Errore(400, "richiesta non leggibile")
        if url.path == "/api/spegni":
            # Dalla pagina ("tutto": anche il modello, con `medagent ferma`) o da `medagent ferma`.
            tutto = bool(dati.get("tutto")) and self.app.modello.avvia
            self._json({"spento": True})
            threading.Thread(target=self.app.spegni, args=(self.server, tutto), daemon=True).start()
            return
        if url.path == "/api/scrittura":
            self.app.comando_scrittura(dati.get("azione"), dati.get("riga"))
            return self._json(self.app.stato())
        m = re.fullmatch(r"/api/scheda/([0-9a-f]{12})(/scrivi|/fatto|/riprova)?", url.path)
        if not m:
            raise Errore(404, "pagina inesistente")
        id_voce, azione = m.groups()
        if azione is None:
            return self._json(self.app.aggiorna(id_voce, dati))
        if azione == "/scrivi":
            self.app.scrivi(id_voce)
        elif azione == "/fatto":
            return self._json({"documento_cancellato": self.app.fatto(id_voce, bool(dati.get("cancella_documento")))})
        else:
            self.app.coda.riprova(id_voce)
        return self._json(self.app.stato())


def apri_browser(indirizzo):
    """Apre la pagina in una finestra senza barre, se c'è Chrome o Edge; altrimenti nel browser predefinito."""
    candidati = []
    if os.name == "nt":
        for base in (os.environ.get("ProgramFiles"), os.environ.get("ProgramFiles(x86)"), os.environ.get("LOCALAPPDATA")):
            if base:
                candidati += [os.path.join(base, r"Google\Chrome\Application\chrome.exe"),
                              os.path.join(base, r"Microsoft\Edge\Application\msedge.exe")]
    elif sys.platform == "darwin":
        candidati += ["/Applications/Google Chrome.app/Contents/MacOS/Google Chrome",
                      "/Applications/Microsoft Edge.app/Contents/MacOS/Microsoft Edge"]
    else:
        candidati += [shutil.which(n) for n in ("google-chrome", "chromium", "chromium-browser", "microsoft-edge")]
    for programma in candidati:
        if programma and os.path.isfile(programma):
            try:
                subprocess.Popen([programma, f"--app={indirizzo}"], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
                return
            except OSError:
                pass
    webbrowser.open(indirizzo)


def gia_aperta(file_stato):
    """(indirizzo per entrare, porta, gettone) della finestra già accesa, se c'è: non se ne accendono due."""
    try:
        with open(file_stato, encoding="utf-8") as f:
            stato = json.load(f)
        with _senza_proxy(f"http://127.0.0.1:{stato['porta']}/api/vivo", timeout=2) as r:
            if json.load(r).get("medagent"):
                return f"http://127.0.0.1:{stato['porta']}/?g={stato['gettone']}", stato["porta"], stato["gettone"]
    except (OSError, ValueError, KeyError):
        pass
    return None


def spegni_quella_aperta(aperta):
    """Chiede alla finestra accesa di chiudersi: lo usa `medagent ferma`."""
    _, porta, gettone = aperta
    richiesta = urllib.request.Request(f"http://127.0.0.1:{porta}/api/spegni", b"{}", {
        "Content-Type": "application/json", "X-MedAgent": "1", "Cookie": f"medagent={gettone}"})
    try:
        with _senza_proxy(richiesta, timeout=5):
            return True
    except OSError:
        return False


class _Servizio(http.server.ThreadingHTTPServer):
    def server_bind(self):
        # Come nel router: http.server, partendo, chiede al sistema il nome di 127.0.0.1, e su alcuni
        # Mac la risposta arriva dopo più di dieci secondi. Alla finestra quel nome non serve.
        socketserver.TCPServer.server_bind(self)
        self.server_name, self.server_port = "127.0.0.1", self.server_address[1]


def servizio(app, porta, tentativi=20):
    """Il servizio HTTP sulla prima porta libera a partire da `porta`, solo su 127.0.0.1."""
    gettone = secrets.token_urlsafe(24)
    gestore = type("RichiestaDiQuestaFinestra", (Richiesta,), {"app": app, "gettone": gettone})
    for p in range(porta, porta + tentativi):
        try:
            return _Servizio(("127.0.0.1", p), gestore), gettone
        except OSError:
            continue
    raise OSError(f"nessuna porta libera tra {porta} e {porta + tentativi - 1}")


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--casa", required=True, help="la cartella di MedAgent")
    ap.add_argument("--modello", help="il nome del modello acceso su --porta-modello")
    ap.add_argument("--spegni", action="store_true", help="chiude la finestra accesa, se c'è")
    ap.add_argument("--stato", action="store_true", help="dice se la finestra è accesa")
    ap.add_argument("--porta-modello", default="8000")
    ap.add_argument("--porta", type=int, default=8010)
    ap.add_argument("--arrivo", help="la cartella sorvegliata (predefinita: CASA/arrivo)")
    ap.add_argument("--avvia", help="il lanciatore di MedAgent, per accendere il modello se è spento")
    ap.add_argument("--senza-browser", action="store_true")
    a = ap.parse_args()
    for flusso in (sys.stdout, sys.stderr):   # su Windows l'uscita rediretta non è in UTF-8
        try:
            flusso.reconfigure(encoding="utf-8")
        except (AttributeError, ValueError):
            pass
    casa = os.path.abspath(a.casa)
    os.makedirs(os.path.join(casa, "schede"), exist_ok=True)
    file_stato = os.path.join(casa, "schede", "finestra.json")
    aperta = gia_aperta(file_stato)
    if a.spegni or a.stato:
        if a.stato:
            print(f"Finestra accesa su http://127.0.0.1:{aperta[1]}" if aperta else "Finestra spenta")
        elif aperta and spegni_quella_aperta(aperta):
            print("Finestra chiusa.")
        return 0
    if not a.modello:
        ap.error("manca --modello")
    if aperta:
        if not a.senza_browser:
            apri_browser(aperta[0])
        print("La finestra di MedAgent è già accesa.")
        return 0
    app = Applicazione(casa, a.arrivo or os.path.join(casa, "arrivo"), a.modello, a.porta_modello, a.avvia)
    try:
        server, gettone = servizio(app, a.porta)
    except OSError as e:
        sys.exit(f"Errore: {e}")
    porta = server.server_address[1]
    indirizzo = f"http://127.0.0.1:{porta}/?g={gettone}"
    with open(os.open(file_stato, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600), "w", encoding="utf-8") as f:
        json.dump({"porta": porta, "gettone": gettone, "pid": os.getpid()}, f)
    app.avvia()
    print(f"La finestra di MedAgent è accesa. Cartella di arrivo: {app.coda.arrivo}")
    print("Per spegnerla: Ctrl+C qui, oppure `medagent ferma`.", flush=True)
    if a.senza_browser:
        print(indirizzo, flush=True)
    else:
        apri_browser(indirizzo)
    def spegni(*_):   # `medagent ferma` manda SIGTERM: si esce come con Ctrl+C, ripulendo
        raise KeyboardInterrupt
    signal.signal(signal.SIGTERM, spegni)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        app.ferma()
        server.server_close()
        try:
            os.remove(file_stato)
        except OSError:
            pass
    return 0


if __name__ == "__main__":
    sys.exit(main())
