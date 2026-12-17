#!/usr/bin/env python3
"""router.py: l'indirizzo unico dei modelli di MedAgent (127.0.0.1:PORTA).

Ogni compito chiede un profilo, "veloce" (la chat, le schede: MedGemma 2 E4B) o "clinico" (l'analisi
clinica: MedGemma 2 26B-A4B se è installato), oppure il nome di un modello. Il router accende il
motore di quel modello (un `coli serve` su una porta sua) se è spento, gli passa la richiesta e
restituisce la risposta man mano che arriva. Tiene accesi insieme i modelli che stanno nella RAM
lasciando spazio al resto del PC; se non ci stanno, spegne quelli fermi prima di accenderne un altro.
Ascolta solo su 127.0.0.1. Solo libreria standard di Python.

  router.py avvia --casa ~/medagent --porta 8000 --ctx 8192 [--cap N] [--profilo veloce|clinico]
  router.py ferma --casa ~/medagent --porta 8000
  router.py stato --casa ~/medagent --porta 8000
  router.py serve ...   il router stesso (lo lancia avvia, in background)

avvia accende il router se è spento e poi il modello del profilo, e aspetta che sia pronto; ferma
spegne i modelli e il router; stato li elenca. Gli script medagent (bash e PowerShell) chiamano
questi tre: la logica è qui, una volta sola per Windows, macOS e Linux.

Oltre all'API OpenAI dei motori (/v1/...) il router risponde a GET /medagent/stato,
POST /medagent/prepara?profilo=P (accende il modello di P e aspetta che sia pronto) e
POST /medagent/spegni (spegne i motori e il router). Le due POST vogliono l'intestazione
X-MedAgent: 1, che una pagina web di un altro sito non può mandare.
"""
import argparse
import ctypes
import http.client
import http.server
import json
import os
import signal
import subprocess
import sys
import threading
import time
import urllib.parse

# I modelli che MedAgent conosce: il profilo che fanno, la porta del loro motore (porta del router
# più lo scarto) e la RAM che occupano accesi, in GB (cap: gli esperti per strato del 26B tenuti in
# RAM, su 128; misurati: E4B 3,6 GB, 26B 2,9 GB più 3,78 MB per esperto e strato su 30 strati).
CATALOGO = (
    {"id": "medgemma-2-e4b", "profilo": "veloce", "scarto": 11, "ram": lambda cap: 4.0},
    {"id": "medgemma-2-26b", "profilo": "clinico", "scarto": 12, "ram": lambda cap: 3.3 + 0.1134 * cap},
)
PROFILI = ("veloce", "clinico")
RISERVA_GB = 8.0   # la RAM lasciata a Windows, al browser e ai programmi dello studio
ATTESA_AVVIO = 900   # secondi: il primo avvio dopo l'accensione del PC legge il modello dal disco


def ram_totale_gb():
    if os.name == "nt":
        class Stato(ctypes.Structure):
            _fields_ = [("dwLength", ctypes.c_ulong), ("dwMemoryLoad", ctypes.c_ulong),
                        ("ullTotalPhys", ctypes.c_ulonglong), ("ullAvailPhys", ctypes.c_ulonglong),
                        ("ullTotalPageFile", ctypes.c_ulonglong), ("ullAvailPageFile", ctypes.c_ulonglong),
                        ("ullTotalVirtual", ctypes.c_ulonglong), ("ullAvailVirtual", ctypes.c_ulonglong),
                        ("ullAvailExtendedVirtual", ctypes.c_ulonglong)]
        s = Stato()
        s.dwLength = ctypes.sizeof(Stato)
        ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(s))
        return s.ullTotalPhys / 2**30
    return os.sysconf("SC_PAGE_SIZE") * os.sysconf("SC_PHYS_PAGES") / 2**30


def risponde(porta, percorso="/v1/models", attesa=2.0):
    try:
        c = http.client.HTTPConnection("127.0.0.1", porta, timeout=attesa)
        c.request("GET", percorso)
        ok = c.getresponse().status == 200
        c.close()
        return ok
    except OSError:
        return False


class Motore:
    """Un modello e il suo `coli serve`."""

    def __init__(self, voce, casa, porta_router, ctx, cap, registra):
        self.id, self.profilo = voce["id"], voce["profilo"]
        self.dir = os.path.join(casa, "modelli", self.id)
        self.porta = porta_router + voce["scarto"]
        self.cap = cap if self.id == "medgemma-2-26b" else ""
        self.ram = voce["ram"](int(self.cap) if self.cap else 128)
        self.casa, self.ctx, self.registra = casa, ctx, registra
        self.proc, self.stato, self.errore, self.in_corso = None, "spento", "", 0
        self.blocco, self.blocco_conto = threading.Lock(), threading.Lock()

    def entra(self):   # una richiesta in corso su questo modello: non si spegne
        with self.blocco_conto:
            self.in_corso += 1

    def esce(self):
        with self.blocco_conto:
            self.in_corso -= 1

    def installato(self):
        return os.path.isfile(os.path.join(self.dir, "config.json"))

    def acceso(self):
        return (self.proc is not None and self.proc.poll() is None) or risponde(self.porta)

    def avvia(self):
        """Accende il motore e aspetta che risponda; False (con self.errore) se non parte."""
        if risponde(self.porta):
            self.stato = "pronto"
            return True
        coli = os.path.join(self.casa, "colibri", "c", "coli")
        comando = [sys.executable, coli, "serve", "--model", self.dir, "--ctx", str(self.ctx),
                   "--port", str(self.porta), "--model-id", self.id]
        if self.cap:
            comando += ["--cap", str(self.cap)]
        # Lo stato già letto del prompt di sistema (istruzioni e strumenti, mai il testo dei messaggi)
        # va su disco, così una nuova sessione non lo rilegge: `medagent pulisci` lo cancella.
        cache = os.path.join(self.casa, "cache")
        os.makedirs(cache, exist_ok=True)
        ambiente = dict(os.environ, GEMMA4_KV_DIR=cache)
        # Il modello veloce legge e usa gli strumenti: il suo ragionamento si ferma a 256 token (il
        # clinico ne ha 512, il tetto del motore), salvo una scelta a mano. Più lungo girava a vuoto:
        # con 512 una domanda sui farmaci arrivava al tetto e poi chiedeva solo altri dati.
        if self.profilo == "veloce" and "GEMMA4_THINK_BUDGET" not in os.environ:
            ambiente["GEMMA4_THINK_BUDGET"] = "256"
        log = open(os.path.join(self.casa, "log", f"modello-{self.id}.log"), "wb")
        # Windows: la console nascosta del router (medagent lo avvia senza finestra) passa al motore,
        # così nemmeno gemma4.exe apre una finestra; un gruppo suo, perché un Ctrl+C al router non lo
        # raggiunga. Altrove una sessione sua, per la stessa ragione.
        opzioni = {"creationflags": 0x00000200} if os.name == "nt" else {"start_new_session": True}
        self.registra(f"accendo {self.id} sulla porta {self.porta}")
        self.stato, self.errore = "avvio", ""
        self.proc = subprocess.Popen(comando, env=ambiente, stdin=subprocess.DEVNULL, stdout=log,
                                     stderr=subprocess.STDOUT, **opzioni)
        log.close()
        fine = time.time() + ATTESA_AVVIO
        while time.time() < fine:
            if risponde(self.porta):
                self.stato = "pronto"
                self.registra(f"{self.id} pronto")
                return True
            if self.proc.poll() is not None:
                break
            time.sleep(0.5)
        self.stato = "errore"
        self.errore = (f"il modello {self.id} non è partito (log: {os.path.join(self.casa, 'log', f'modello-{self.id}.log')})"
                       if self.proc.poll() is not None else f"il modello {self.id} non risponde dopo {ATTESA_AVVIO} s")
        self.registra(self.errore)
        self.ferma()
        self.stato = "errore"
        return False

    def ferma(self):
        if not self.acceso():
            self.proc, self.stato = None, "spento"
            return
        self.registra(f"spengo {self.id}")
        coli = os.path.join(self.casa, "colibri", "c", "coli")
        try:
            subprocess.run([sys.executable, coli, "stop", "--port", str(self.porta)], stdin=subprocess.DEVNULL,
                           stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=120)
        except (OSError, subprocess.TimeoutExpired):
            pass
        if self.proc is not None:
            try:
                self.proc.wait(timeout=30)
            except subprocess.TimeoutExpired:
                self.proc.kill()
        self.proc, self.stato = None, "spento"


class Router:
    def __init__(self, casa, porta, ctx, cap):
        self.casa, self.porta = casa, porta
        self.log = open(os.path.join(casa, "log", "router.log"), "a", encoding="utf-8")
        self.motori = [Motore(v, casa, porta, ctx, cap, self.registra) for v in CATALOGO]
        self.ram = ram_totale_gb()
        self.budget = max(self.ram - RISERVA_GB, 0.0)
        self.blocco_ram = threading.Lock()
        installati = [m.id for m in self.motori if m.installato()]
        self.registra(f"router su 127.0.0.1:{porta}: RAM {self.ram:.0f} GB, {self.budget:.0f} per i modelli; "
                      f"installati: {', '.join(installati) or 'nessuno'}")

    def registra(self, riga):
        self.log.write(time.strftime("%Y-%m-%d %H:%M:%S ") + riga + "\n")
        self.log.flush()

    def installati(self):
        return [m for m in self.motori if m.installato()]

    def trova(self, nome):
        """Il motore di un nome di modello o di un profilo (nessun nome: il veloce); None se sconosciuto."""
        installati = self.installati()
        if not installati:
            return None
        nome = (nome or "veloce").strip().lower()
        for m in installati:
            if m.id == nome:
                return m
        if nome in PROFILI:
            for m in installati:
                if m.profilo == nome:
                    return m
            return installati[0]   # un solo modello installato: fa tutti i profili
        return None

    def prepara(self, motore):
        """Il motore acceso e pronto, spegnendo quelli fermi che non lasciano posto nella RAM."""
        with motore.blocco:
            if motore.stato == "pronto" and motore.acceso():
                return True
            with self.blocco_ram:
                altri = [m for m in self.motori if m is not motore and m.acceso()]
                limite = time.time() + 1800
                while altri and sum(m.ram for m in altri) + motore.ram > self.budget:
                    fermi = [m for m in altri if m.in_corso == 0]
                    if fermi:
                        self.registra(f"{motore.id} e {fermi[0].id} insieme non stanno in {self.budget:.0f} GB")
                        fermi[0].ferma()
                        altri.remove(fermi[0])
                    elif time.time() > limite:
                        motore.errore = "gli altri modelli sono occupati da mezz'ora"
                        return False
                    else:
                        time.sleep(1)
            return motore.avvia()

    def stato(self):
        return {"ram_gb": round(self.ram, 1), "budget_gb": round(self.budget, 1),
                "modelli": [{"id": m.id, "profilo": m.profilo, "installato": m.installato(), "porta": m.porta,
                             "ram_gb": round(m.ram, 1), "in_corso": m.in_corso,
                             "stato": (m.stato if m.acceso() or m.stato == "errore" else "spento"),
                             "errore": m.errore} for m in self.motori]}

    def spegni_tutto(self):
        for m in self.motori:
            m.ferma()
        self.registra("router spento")


class Gestore(http.server.BaseHTTPRequestHandler):
    server_version = "medagent-router"

    def log_message(self, *argomenti):   # nessuna riga per richiesta: niente testo dei messaggi nei log
        pass

    def _locale(self):
        porta = self.server.server_address[1]
        return self.headers.get("Host") in (f"127.0.0.1:{porta}", f"localhost:{porta}")

    def _json(self, codice, dati):
        corpo = json.dumps(dati, ensure_ascii=False).encode()
        self.send_response(codice)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(corpo)))
        self.end_headers()
        self.wfile.write(corpo)

    def _errore(self, codice, messaggio):
        self._json(codice, {"error": {"message": messaggio, "type": "medagent"}})

    def do_GET(self):
        router = self.server.router
        if not self._locale():
            return self._errore(403, "solo da questo PC")
        percorso = urllib.parse.urlsplit(self.path).path
        if percorso == "/v1/models":
            nomi = [m.id for m in router.installati()] + list(PROFILI)
            return self._json(200, {"object": "list", "data": [{"id": n, "object": "model", "owned_by": "medagent"} for n in nomi]})
        if percorso == "/medagent/stato":
            return self._json(200, router.stato())
        if percorso.startswith("/v1/"):
            return self._inoltra(router.trova("veloce"), None)
        self._errore(404, "percorso sconosciuto")

    def do_POST(self):
        router = self.server.router
        if not self._locale():
            return self._errore(403, "solo da questo PC")
        parti = urllib.parse.urlsplit(self.path)
        corpo = self.rfile.read(int(self.headers.get("Content-Length") or 0))
        if parti.path.startswith("/medagent/"):
            if self.headers.get("X-MedAgent") != "1":
                return self._errore(403, "manca X-MedAgent: 1")
            if parti.path == "/medagent/prepara":
                profilo = urllib.parse.parse_qs(parti.query).get("profilo", ["veloce"])[0]
                motore = router.trova(profilo)
                if motore is None:
                    return self._errore(404, f"nessun modello installato per {profilo}")
                motore.entra()
                try:
                    ok = router.prepara(motore)
                finally:
                    motore.esce()
                return self._json(200 if ok else 503, {"id": motore.id, "pronto": ok, "errore": motore.errore})
            if parti.path == "/medagent/spegni":
                self._json(200, {"spegnimento": True})
                threading.Thread(target=self.server.spegni, daemon=True).start()
                return
            return self._errore(404, "percorso sconosciuto")
        if not parti.path.startswith("/v1/"):
            return self._errore(404, "percorso sconosciuto")
        # Una richiesta OpenAI: JSON, che una pagina web di un altro sito non può mandare senza permesso.
        if not (self.headers.get("Content-Type") or "").startswith("application/json"):
            return self._errore(415, "serve Content-Type: application/json")
        try:
            dati = json.loads(corpo or b"{}")
        except ValueError:
            return self._errore(400, "il corpo non è JSON")
        motore = router.trova(dati.get("model"))
        if motore is None:
            return self._errore(404, f"modello sconosciuto: {dati.get('model')!r}")
        dati["model"] = motore.id
        self._inoltra(motore, json.dumps(dati).encode())

    def _inoltra(self, motore, corpo):
        """La richiesta al motore, la risposta al cliente man mano che arriva."""
        router = self.server.router
        if motore is None:
            return self._errore(503, "nessun modello installato")
        motore.entra()
        try:
            if not router.prepara(motore):
                return self._errore(503, motore.errore or f"il modello {motore.id} non è pronto")
            c = http.client.HTTPConnection("127.0.0.1", motore.porta, timeout=3600)
            intestazioni = {"Content-Type": "application/json"} if corpo is not None else {}
            c.request("POST" if corpo is not None else "GET", self.path, body=corpo, headers=intestazioni)
            r = c.getresponse()
            self.send_response(r.status)
            for nome in ("Content-Type", "Cache-Control"):
                if r.getheader(nome):
                    self.send_header(nome, r.getheader(nome))
            self.send_header("Connection", "close")   # la fine della risposta è la chiusura
            self.end_headers()
            try:
                while True:
                    pezzo = r.read1(65536)
                    if not pezzo:
                        break
                    self.wfile.write(pezzo)
                    self.wfile.flush()
            except (BrokenPipeError, ConnectionResetError):
                pass   # il cliente ha chiuso: chiudendo qui, il motore interrompe la risposta
            finally:
                c.close()
        except OSError as e:
            router.registra(f"{motore.id}: {e}")
            try:
                self._errore(502, f"il modello {motore.id} non ha risposto: {e}")
            except OSError:
                pass
        finally:
            motore.esce()


class Server(http.server.ThreadingHTTPServer):
    daemon_threads = True

    def spegni(self):
        self.router.spegni_tutto()
        self.shutdown()


def serve(a):
    router = Router(a.casa, a.porta, a.ctx, a.cap)
    server = Server(("127.0.0.1", a.porta), Gestore)
    server.router = router

    def al_segnale(*_):
        threading.Thread(target=server.spegni, daemon=True).start()
    for nome in ("SIGTERM", "SIGINT", "SIGBREAK"):
        if hasattr(signal, nome):
            signal.signal(getattr(signal, nome), al_segnale)
    server.serve_forever()


# ---- I comandi degli script medagent -----------------------------------------------------------

def _chiedi(porta, metodo, percorso, attesa=5.0):
    """(codice, dati JSON) di una richiesta al router; (0, None) se non risponde."""
    try:
        c = http.client.HTTPConnection("127.0.0.1", porta, timeout=attesa)
        c.request(metodo, percorso, body=b"" if metodo == "POST" else None,
                  headers={"X-MedAgent": "1", "Host": f"127.0.0.1:{porta}"})
        r = c.getresponse()
        corpo = r.read()
        c.close()
        try:
            return r.status, json.loads(corpo or b"null")
        except ValueError:
            return r.status, None
    except OSError:
        return 0, None


def _router_acceso(porta):
    codice, dati = _chiedi(porta, "GET", "/medagent/stato")
    return dati if codice == 200 and isinstance(dati, dict) and "modelli" in dati else None


def _coli_stop(casa, porta):
    coli = os.path.join(casa, "colibri", "c", "coli")
    try:
        subprocess.run([sys.executable, coli, "stop", "--port", str(porta)], stdin=subprocess.DEVNULL,
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=120)
    except (OSError, subprocess.TimeoutExpired):
        pass


def avvia(a):
    if not _router_acceso(a.porta):
        if risponde(a.porta):   # un modello acceso da una versione precedente di medagent, senza router
            _coli_stop(a.casa, a.porta)
        cache = os.path.join(a.casa, "cache")
        os.makedirs(cache, exist_ok=True)
        if os.name != "nt":
            os.chmod(cache, 0o700)
        comando = [sys.executable, "-I", os.path.abspath(__file__), "serve", "--casa", a.casa, "--porta", str(a.porta),
                   "--ctx", str(a.ctx), "--cap", a.cap]
        log = open(os.path.join(a.casa, "log", "router-uscita.log"), "ab")
        if os.name == "nt":
            # una console sua e nascosta: la ereditano i motori, così nessuno apre una finestra
            info = subprocess.STARTUPINFO()
            info.dwFlags |= subprocess.STARTF_USESHOWWINDOW
            info.wShowWindow = 0
            opzioni = {"creationflags": subprocess.CREATE_NEW_CONSOLE, "startupinfo": info}
        else:
            opzioni = {"start_new_session": True}
        subprocess.Popen(comando, stdin=subprocess.DEVNULL, stdout=log, stderr=subprocess.STDOUT, **opzioni)
        log.close()
        for _ in range(150):
            if _router_acceso(a.porta):
                break
            time.sleep(0.2)
        else:
            print(f"Il router dei modelli non è partito (log: {os.path.join(a.casa, 'log', 'router-uscita.log')})")
            return 1
    stato = _router_acceso(a.porta) or {"modelli": []}
    nome = {"veloce": "veloce", "clinico": "clinico"}.get(a.profilo, a.profilo)
    for m in stato["modelli"]:
        if m["installato"] and m["stato"] == "pronto" and (m["profilo"] == a.profilo or m["id"] == a.profilo):
            return 0
    print(f"Avvio il modello {nome} (dopo l'accensione del PC la prima volta può volerci qualche minuto)...", flush=True)
    codice, dati = _chiedi(a.porta, "POST", f"/medagent/prepara?profilo={urllib.parse.quote(a.profilo)}",
                           attesa=ATTESA_AVVIO + 1900)
    if codice == 200 and dati and dati.get("pronto"):
        print(f"Modello pronto ({dati['id']}).")
        return 0
    errore = (dati or {}).get("errore") or ((dati or {}).get("error") or {}).get("message") or "il router non risponde"
    print(f"Il modello non è partito: {errore}")
    return 1


def ferma(a):
    if _router_acceso(a.porta):
        _chiedi(a.porta, "POST", "/medagent/spegni")
        for _ in range(300):
            if not risponde(a.porta):
                break
            time.sleep(0.5)
    # un modello di una versione precedente, o un motore rimasto acceso
    for porta in (a.porta,) + tuple(a.porta + v["scarto"] for v in CATALOGO):
        if risponde(porta):
            _coli_stop(a.casa, porta)
    print("Modelli spenti.")
    return 0


def stato(a):
    dati = _router_acceso(a.porta)
    if not dati:
        print("Modelli spenti" + (" (ma sulla porta risponde un modello senza router)" if risponde(a.porta) else ""))
        return 0
    print(f"Router attivo su http://127.0.0.1:{a.porta} (RAM {dati['ram_gb']:.0f} GB, {dati['budget_gb']:.0f} per i modelli)")
    for m in dati["modelli"]:
        if m["installato"]:
            riga = f"  {m['profilo']:8s} {m['id']:16s} {m['stato']}"
            if m["errore"]:
                riga += f" ({m['errore']})"
            print(riga)
    return 0


def main():
    p = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    p.add_argument("comando", choices=("avvia", "ferma", "stato", "serve"))
    p.add_argument("--casa", required=True)
    p.add_argument("--porta", type=int, default=8000)
    p.add_argument("--ctx", type=int, default=8192)
    p.add_argument("--cap", default="", help="esperti per strato del 26B tenuti in RAM (vuoto: tutti)")
    p.add_argument("--profilo", default="veloce")
    a = p.parse_args()
    a.casa = os.path.abspath(a.casa)
    os.makedirs(os.path.join(a.casa, "log"), exist_ok=True)
    sys.exit({"avvia": avvia, "ferma": ferma, "stato": stato, "serve": serve}[a.comando](a) or 0)


if __name__ == "__main__":
    main()
