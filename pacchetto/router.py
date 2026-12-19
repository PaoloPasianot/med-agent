#!/usr/bin/env python3
"""router.py: l'indirizzo unico dei modelli di MedAgent (127.0.0.1:PORTA).

Ogni compito chiede un profilo, "veloce" (la chat, le schede: MedGemma 2 E4B) o "clinico" (l'analisi
clinica: MedGemma 2 26B-A4B se è installato), oppure il nome di un modello. Il router accende il
motore di quel modello su una porta sua se è spento, gli passa la richiesta e restituisce la
risposta man mano che arriva. Tiene accesi insieme i modelli che stanno nella RAM (e nella memoria
della scheda video) lasciando spazio al resto del PC; se non ci stanno, spegne quelli fermi prima
di accenderne un altro. Ascolta solo su 127.0.0.1. Solo libreria standard di Python.

Come gira un modello lo dice piano.json, scritto da misura.py dopo aver provato questo PC: per ogni
modello i "modi" dal più veloce, con il nostro motore sul processore (`coli serve`) o con
llama.cpp su una scheda video (`llama-server`). Il router prova il primo; se non parte (un driver
cambiato, la scheda occupata) passa al successivo e lo scrive nel registro. Senza piano.json c'è
solo il nostro motore, come sempre. I comandi dei motori li costruisce motori.py.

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
import importlib.util
import json
import os
import signal
import socket
import socketserver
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


def accanto(nome):
    """Un modulo accanto a questo file (python -I non mette la sua cartella nel path)."""
    spec = importlib.util.spec_from_file_location(nome, os.path.join(os.path.dirname(os.path.abspath(__file__)), nome + ".py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


motori = accanto("motori")


def leggi_piano(casa):
    """piano.json (di misura.py): {} se manca o non si legge."""
    try:
        with open(os.path.join(casa, "piano.json"), encoding="utf-8") as f:
            dati = json.load(f)
    except (OSError, ValueError):
        return {}
    return dati if isinstance(dati, dict) else {}


def modi_di(piano, voce, cap):
    """I modi di un modello, in ordine: quelli misurati del piano, poi sempre il nostro motore sul
    processore. `cap` (gli esperti del 26B in RAM, scelti a mano o dall'installatore) vale per
    il nostro motore se è dato."""
    cap26 = cap if voce["id"] == "medgemma-2-26b" else ""
    elenco = []
    for m in ((piano.get("modelli") or {}).get(voce["id"]) or {}).get("modi") or []:
        if isinstance(m, dict) and m.get("motore") in ("colibri", "llama") and m.get("id"):
            elenco.append(dict(m))
    if not any(m["motore"] == "colibri" for m in elenco):
        elenco.append({"id": "colibri-cpu", "motore": "colibri", "dispositivo": "cpu"})
    for m in elenco:
        if m["motore"] == "colibri":
            if cap26:
                m["cap"] = int(cap26)
            elif voce["id"] != "medgemma-2-26b":
                m.pop("cap", None)
            m["ram_gb"] = voce["ram"](int(m["cap"]) if m.get("cap") else 128)
            m["vram_gb"] = 0.0
        m.setdefault("ram_gb", voce["ram"](128))
        m.setdefault("vram_gb", 0.0)
    return elenco


def porta_utilizzabile(preferita):
    """La porta preferita se si può aprire, altrimenti una libera data dal sistema. Windows riserva
    interi intervalli di porte (con Hyper-V, WSL o Docker installati) e un altro programma può
    aver preso la nostra: la porta di un motore la conosce solo il router, quindi può cambiare."""
    for porta in (preferita, 0):
        try:
            with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as s:
                if os.name != "nt":   # come i server: una porta appena chiusa si può riaprire
                    s.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
                s.bind(("127.0.0.1", porta))
                return s.getsockname()[1]
        except (OSError, OverflowError):
            continue
    return preferita


def _e_llama(pid):
    """Se il processo con questo numero è un llama-server (il numero può essere passato a un altro)."""
    try:
        if os.name == "nt":
            r = subprocess.run(["tasklist", "/FI", f"PID eq {pid}", "/FO", "CSV", "/NH"], stdin=subprocess.DEVNULL,
                               stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=20, creationflags=0x08000000)
            return b"llama-server" in r.stdout.lower()
        if os.path.exists(f"/proc/{pid}/cmdline"):
            with open(f"/proc/{pid}/cmdline", "rb") as f:
                return b"llama-server" in f.read()
        r = subprocess.run(["ps", "-p", str(pid), "-o", "command="], stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                           stderr=subprocess.DEVNULL, timeout=20)   # macOS: la riga di comando intera
        return b"llama-server" in r.stdout
    except (OSError, subprocess.SubprocessError):
        return False


def ferma_orfani(casa, registra=None):
    """Spegne i llama-server rimasti accesi da un router che non c'è più: la loro chiave la sapeva
    solo lui, quindi non si possono riusare. I loro numeri di processo stanno in log/motore-*.json."""
    cartella = os.path.join(casa, "log")
    try:
        nomi = [n for n in os.listdir(cartella) if n.startswith("motore-") and n.endswith(".json")]
    except OSError:
        return
    for nome in nomi:
        percorso = os.path.join(cartella, nome)
        try:
            with open(percorso, encoding="utf-8") as f:
                dati = json.load(f)
            pid = int(dati.get("pid") or 0)
        except (OSError, ValueError, TypeError):
            dati, pid = {}, 0
        if dati.get("motore") == "colibri" and dati.get("porta") and risponde(int(dati["porta"])):
            # un nostro motore rimasto acceso su una porta che non è la solita: lo spegne il suo comando
            if registra:
                registra(f"spengo un motore rimasto acceso sulla porta {dati['porta']}")
            _coli_stop(casa, int(dati["porta"]))
        if pid and dati.get("motore") == "llama" and _e_llama(pid):
            if registra:
                registra(f"spengo un llama-server rimasto acceso (processo {pid})")
            try:
                if os.name == "nt":
                    subprocess.run(["taskkill", "/PID", str(pid), "/T", "/F"], stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL,
                                   stderr=subprocess.DEVNULL, timeout=30, creationflags=0x08000000)
                else:
                    os.kill(pid, signal.SIGTERM)
            except (OSError, subprocess.SubprocessError):
                pass
        try:
            os.remove(percorso)
        except OSError:
            pass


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
    """Un modello e il motore che lo fa girare: `coli serve` o `llama-server`, secondo il modo."""

    def __init__(self, voce, casa, porta_router, ctx, cap, registra, modi=None):
        self.id, self.profilo = voce["id"], voce["profilo"]
        self.dir = os.path.join(casa, "modelli", self.id)
        self.porta = porta_router + voce["scarto"]
        self.modi = modi or modi_di({}, voce, cap)
        self.modo, self.chiave, self.vram_presa = None, "", 0.0   # il modo acceso, la sua chiave, la memoria di scheda che tiene
        self.casa, self.ctx, self.registra = casa, ctx, registra
        self.proc, self.stato, self.errore, self.in_corso = None, "spento", "", 0
        self.blocco, self.blocco_conto = threading.Lock(), threading.Lock()

    @property
    def ram(self):   # la RAM che occupa acceso, in GB: quella del modo acceso, o del primo che si proverà
        return (self.modo or self.modi[0])["ram_gb"]

    @property
    def vram(self):   # la memoria di scheda che vorrebbe
        return (self.modo or self.modi[0])["vram_gb"]

    @property
    def vram_minima(self):   # quella con cui il suo primo modo ha ancora senso (llama.cpp si adatta a ciò che trova libero)
        return self.modi[0].get("vram_min_gb", self.modi[0]["vram_gb"])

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

    def _file_log(self):
        return os.path.join(self.casa, "log", f"modello-{self.id}.log")

    def _file_processo(self):
        return os.path.join(self.casa, "log", f"motore-{self.id}.json")

    def avvia(self, scheda_libera=None):
        """Accende il motore nel primo modo che parte e aspetta che risponda; False (con self.errore)
        se non parte in nessuno. scheda_libera: i GB di scheda che gli altri modelli lasciano."""
        if self.proc is None and risponde(self.porta):   # un nostro motore già acceso (da un router precedente)
            self.modo = next(m for m in self.modi if m["motore"] == "colibri")
            self.stato = "pronto"
            return True
        for i, modo in enumerate(self.modi):
            if self._avvia_modo(self._stretto(modo, scheda_libera), primo=(i == 0)):
                self.vram_presa = modo["vram_gb"] if scheda_libera is None else max(min(modo["vram_gb"], scheda_libera), 0.0)
                return True
            if i + 1 < len(self.modi):
                self.registra(f"{self.id}: il modo {modo['id']} non è partito, provo {self.modi[i + 1]['id']}")
        self.stato = "errore"
        return False

    def _stretto(self, modo, scheda_libera):
        """Il modo con la cache degli esperti stretta alla scheda com'è adesso: la misura della cache
        l'ha fissata il piano con la scheda libera, ma all'accensione può esserci sopra un altro
        modello (lo sa il router) o un altro programma (lo vede llama.cpp). Sotto 1 GB di cache
        restano gli esperti in RAM e basta."""
        if modo.get("esperti") != "cache" or not modo.get("cache_mb"):
            return modo
        vera = motori.memoria_libera(self.casa, modo.get("device"))
        libere = [x for x in (scheda_libera, vera) if x is not None]
        if not libere:
            return modo
        spazio = int((min(libere) - modo.get("densa_gb", 3.7) - 1.5) * 1024)
        if spazio >= modo["cache_mb"]:
            return modo
        self.registra(f"{self.id}: sulla scheda ci sono {min(libere):.1f} GB liberi, la cache degli esperti passa da "
                      f"{modo['cache_mb']} a {max(spazio, 0) if spazio >= 1024 else 0} MiB")
        return dict(modo, cache_mb=spazio if spazio >= 1024 else 0)

    def _avvia_modo(self, modo, primo=True):
        llama = modo["motore"] == "llama"
        chiave = motori.nuova_chiave() if llama else ""
        porta = porta_utilizzabile(self.porta)
        if porta != self.porta:
            self.registra(f"{self.id}: la porta {self.porta} non si può usare, il motore va sulla {porta}")
            self.porta = porta
        try:
            comando, ambiente = motori.comando(self.casa, self.id, self.profilo, self.porta, self.ctx, modo, chiave)
        except motori.ErroreMotore as e:
            self.errore = f"il modello {self.id} non può partire nel modo {modo['id']}: {e}"
            self.registra(self.errore)
            return False
        log = open(self._file_log(), "wb" if primo else "ab")
        # Windows: la console nascosta del router (medagent lo avvia senza finestra) passa al motore,
        # così nemmeno lui apre una finestra; un gruppo suo, perché un Ctrl+C al router non lo
        # raggiunga. Altrove una sessione sua, per la stessa ragione.
        opzioni = {"creationflags": 0x00000200} if os.name == "nt" else {"start_new_session": True}
        self.registra(f"accendo {self.id} sulla porta {self.porta} ({modo['id']})")
        self.stato, self.errore = "avvio", ""
        try:
            self.proc = subprocess.Popen(comando, env=ambiente, stdin=subprocess.DEVNULL, stdout=log,
                                         stderr=subprocess.STDOUT, **opzioni)
        except OSError as e:
            log.close()
            self.errore = f"il modello {self.id} non parte nel modo {modo['id']}: {e}"
            self.registra(self.errore)
            self.proc = None
            return False
        log.close()
        self.modo, self.chiave = modo, chiave
        try:
            with open(self._file_processo(), "w", encoding="utf-8") as f:
                json.dump({"pid": self.proc.pid, "motore": modo["motore"], "modo": modo["id"], "porta": self.porta}, f)
        except OSError:
            pass
        pronto = "/health" if llama else "/v1/models"   # llama-server risponde 200 solo a modello caricato
        fine = time.time() + ATTESA_AVVIO
        while time.time() < fine:
            if risponde(self.porta, pronto):
                self.stato = "pronto"
                self.registra(f"{self.id} pronto ({modo['id']})")
                return True
            if self.proc.poll() is not None:
                break
            time.sleep(0.5)
        self.errore = (f"il modello {self.id} non è partito nel modo {modo['id']} (log: {self._file_log()})"
                       if self.proc.poll() is not None else f"il modello {self.id} non risponde dopo {ATTESA_AVVIO} s")
        self.registra(self.errore)
        self.ferma()
        return False

    def ferma(self):
        llama = bool(self.modo and self.modo["motore"] == "llama")
        if not self.acceso():
            self.proc, self.stato, self.modo, self.chiave, self.vram_presa = None, "spento", None, "", 0.0
            return
        self.registra(f"spengo {self.id}")
        if llama:
            if self.proc is not None and self.proc.poll() is None:
                self.proc.terminate()   # llama-server chiude al segnale; su Windows il processo finisce subito
        else:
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
                try:
                    self.proc.wait(timeout=10)
                except subprocess.TimeoutExpired:
                    pass
        try:
            os.remove(self._file_processo())
        except OSError:
            pass
        self.proc, self.stato, self.modo, self.chiave, self.vram_presa = None, "spento", None, "", 0.0


class Router:
    def __init__(self, casa, porta, ctx, cap):
        self.casa, self.porta = casa, porta
        self.log = open(os.path.join(casa, "log", "router.log"), "a", encoding="utf-8")
        ferma_orfani(casa, self.registra)
        piano = leggi_piano(casa)
        self.motori = [Motore(v, casa, porta, ctx, cap, self.registra, modi_di(piano, v, cap)) for v in CATALOGO]
        self.ram = ram_totale_gb()
        self.budget = max(self.ram - RISERVA_GB, 0.0)
        # La memoria della scheda video dedicata su cui girano i modi di llama.cpp (None: nessuna da contare)
        scheda = piano.get("scheda") if isinstance(piano.get("scheda"), dict) else {}
        self.scheda = scheda.get("utile_gb") if scheda.get("tipo") == "dedicata" else None
        self.blocco_ram = threading.Lock()
        installati = [f"{m.id} ({m.modi[0]['id']})" for m in self.motori if m.installato()]
        self.registra(f"router su 127.0.0.1:{porta}: RAM {self.ram:.0f} GB, {self.budget:.0f} per i modelli"
                      + (f", scheda {self.scheda:g} GB" if self.scheda else "")
                      + f"; installati: {', '.join(installati) or 'nessuno'}")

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
                while altri and self._stretti(altri, motore):
                    fermi = [m for m in altri if m.in_corso == 0]
                    if fermi:
                        self.registra(f"{motore.id} e {fermi[0].id} insieme non stanno: {self._stretti(altri, motore)}")
                        fermi[0].ferma()
                        altri.remove(fermi[0])
                    elif time.time() > limite:
                        motore.errore = "gli altri modelli sono occupati da mezz'ora"
                        return False
                    else:
                        time.sleep(1)
                libera = None if self.scheda is None else self.scheda - sum(m.vram_presa for m in altri)
            return motore.avvia(libera)

    def _stretti(self, altri, motore):
        """Perché il modello non sta insieme a quelli accesi ("" se ci sta): la RAM, o la scheda video.
        Sulla scheda un modello acceso tiene ciò che ha preso; a quello nuovo basta il suo minimo,
        perché llama.cpp si adatta alla memoria che trova libera."""
        if sum(m.ram for m in altri) + motore.ram > self.budget:
            return f"la RAM per i modelli è di {self.budget:.0f} GB"
        if self.scheda is not None and motore.vram_minima > 0 \
                and sum(m.vram_presa for m in altri) + motore.vram_minima > self.scheda:
            return f"la scheda video ha {self.scheda:g} GB"
        return ""

    def stato(self):
        return {"ram_gb": round(self.ram, 1), "budget_gb": round(self.budget, 1),
                "scheda_gb": self.scheda,
                "modelli": [{"id": m.id, "profilo": m.profilo, "installato": m.installato(), "porta": m.porta,
                             "ram_gb": round(m.ram, 1), "in_corso": m.in_corso, "modo": (m.modo or m.modi[0])["id"],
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
                return self._json(200 if ok else 503, {"id": motore.id, "pronto": ok, "errore": motore.errore,
                                                       "modo": motore.modo["id"] if motore.modo else ""})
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
            if motore.chiave:   # llama-server risponde solo a chi ha la chiave: la sa il router, non chi chiama
                intestazioni["Authorization"] = "Bearer " + motore.chiave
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

    def server_bind(self):
        # http.server, partendo, chiede al sistema il nome di 127.0.0.1: su alcuni Mac la risposta
        # arriva dopo più di dieci secondi, e al router quel nome non serve.
        socketserver.TCPServer.server_bind(self)
        self.server_name, self.server_port = "127.0.0.1", self.server_address[1]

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
        print(f"Modello pronto ({dati['id']}" + (f", {dati['modo']}" if dati.get("modo") else "") + ").")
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
    ferma_orfani(a.casa)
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
            riga = f"  {m['profilo']:8s} {m['id']:16s} {m['stato']:7s} {m.get('modo', '')}"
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
