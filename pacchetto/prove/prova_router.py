#!/usr/bin/env python3
"""Le prove del router e della misura con motori finti (motore_finto.py): la scelta del modo dal
piano, il passaggio al modo successivo quando uno non parte, la chiave di llama-server, la RAM e
la scheda video divise tra i modelli, la pulizia dei motori rimasti accesi, e la misura che
ordina i modi e scarta quelli che rispondono male. Senza modelli e senza rete.

    python3 pacchetto/prove/prova_router.py
"""
import http.client
import importlib.util
import json
import os
import shutil
import subprocess
import sys
import tempfile
import threading
import time
import unittest

QUI = os.path.dirname(os.path.abspath(__file__))
FINTO = os.path.join(QUI, "motore_finto.py")
E4B, M26B = "medgemma-2-e4b", "medgemma-2-26b"


def carica(nome):
    spec = importlib.util.spec_from_file_location(nome, os.path.join(QUI, "..", nome + ".py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


router, misura = carica("router"), carica("misura")


def comando_finto(casa, modello, profilo, porta, ctx, modo, chiave=""):
    """Al posto di motori.comando: lo stesso contratto, con il motore finto."""
    ambiente = dict(os.environ, **{k: str(v) for k, v in (modo.get("ambiente") or {}).items() if v is not None})
    if modo.get("motore") == "llama":
        if modo.get("manca"):
            raise router.motori.ErroreMotore("llama.cpp non è installato")
        comando = [sys.executable, FINTO, "llama", "--port", str(porta), "--alias", modello]
        if modo.get("device"):
            comando += ["--device", modo["device"]]
        for nome in ("cache_mb", "margine_mb", "ragionamento"):   # nel registro del motore finto, per le prove
            if modo.get(nome) is not None:
                comando += [f"--{nome}", str(modo[nome])]
        ambiente["LLAMA_API_KEY"] = chiave
        return comando, ambiente
    return [sys.executable, FINTO, "serve", "--port", str(porta), "--model-id", modello], ambiente


def porta_libera():
    import socket
    with socket.socket() as s:
        s.bind(("127.0.0.1", 0))
        return s.getsockname()[1]


def chiedi(porta, modello, chiave=None, percorso="/v1/chat/completions", max_token=8):
    intestazioni = {"Content-Type": "application/json"}
    if chiave:
        intestazioni["Authorization"] = "Bearer " + chiave
    c = http.client.HTTPConnection("127.0.0.1", porta, timeout=60)
    c.request("POST", percorso, body=json.dumps({"model": modello, "messages": [], "max_tokens": max_token, "stream": True}),
              headers=intestazioni)
    r = c.getresponse()
    corpo = r.read().decode("utf-8", "replace")
    c.close()
    return r.status, corpo


class ConCasa(unittest.TestCase):
    """Una cartella di MedAgent finta, con i due modelli "installati" e i motori finti."""

    def setUp(self):
        self.casa = tempfile.mkdtemp(prefix="medagent-prova-")
        for modello in (E4B, M26B):
            os.makedirs(os.path.join(self.casa, "modelli", modello))
            open(os.path.join(self.casa, "modelli", modello, "config.json"), "w").close()
        os.makedirs(os.path.join(self.casa, "log"))
        # `coli stop` del router: lo stesso motore finto
        os.makedirs(os.path.join(self.casa, "colibri", "c"))
        shutil.copy(FINTO, os.path.join(self.casa, "colibri", "c", "coli"))
        self.vecchi = (router.motori.comando, router.ram_totale_gb, router.ATTESA_AVVIO)
        router.motori.comando = comando_finto
        router.ram_totale_gb = lambda: 32.0
        router.ATTESA_AVVIO = 20
        self.accesi = []

    def tearDown(self):
        for r in self.accesi:
            r.spegni_tutto()
            r.log.close()
        if os.environ.get("MEDAGENT_PROVA_REGISTRI"):   # per capire una prova che fallisce su una macchina lontana
            cartella = os.path.join(self.casa, "log")
            for nome in sorted(os.listdir(cartella)):
                with open(os.path.join(cartella, nome), encoding="utf-8", errors="replace") as f:
                    testo = f.read().strip()
                if testo:
                    print(f"\n--- {self.id().split('.')[-1]}: {nome}\n{testo[-1500:]}", flush=True)
        router.motori.comando, router.ram_totale_gb, router.ATTESA_AVVIO = self.vecchi
        shutil.rmtree(self.casa, ignore_errors=True)

    def piano(self, modi, scheda=None):
        with open(os.path.join(self.casa, "piano.json"), "w", encoding="utf-8") as f:
            json.dump({"scheda": scheda, "modelli": {m: {"modi": elenco} for m, elenco in modi.items()}}, f)

    def router(self, cap=""):
        r = router.Router(self.casa, porta_libera(), 8192, cap)
        for m in r.motori:   # porte libere anche per i motori
            m.porta = porta_libera()
        self.accesi.append(r)
        return r

    def registro(self):
        with open(os.path.join(self.casa, "log", "router.log"), encoding="utf-8") as f:
            return f.read()


class Modi(ConCasa):
    def test_senza_piano_il_nostro_motore(self):
        r = self.router(cap="32")
        veloce, clinico = r.motori
        self.assertEqual([m["id"] for m in veloce.modi], ["colibri-cpu"])
        self.assertEqual((veloce.ram, veloce.vram), (4.0, 0.0))
        self.assertEqual((clinico.modi[0]["cap"], round(clinico.ram, 1)), (32, 6.9))   # gli esperti scelti dall'installatore
        self.assertNotIn("cap", veloce.modi[0])

    def test_dal_piano(self):
        self.piano({M26B: [{"id": "llama-cuda-cache", "motore": "llama", "ram_gb": 16.5, "vram_gb": 11.2, "vram_min_gb": 3.7},
                           {"id": "colibri-cpu", "motore": "colibri", "cap": 128}, {"id": "strano", "motore": "altro"}, "rotto"]})
        r = self.router()
        clinico = r.trova("clinico")
        self.assertEqual([m["id"] for m in clinico.modi], ["llama-cuda-cache", "colibri-cpu"])
        self.assertEqual((clinico.ram, clinico.vram, clinico.vram_minima), (16.5, 11.2, 3.7))
        self.assertEqual(round(clinico.modi[1]["ram_gb"], 1), 17.8)
        # il modello senza voce nel piano ha il nostro motore; una scelta a mano degli esperti vale sul piano
        self.assertEqual([m["id"] for m in r.trova("veloce").modi], ["colibri-cpu"])
        self.assertEqual(self.router(cap="16").trova("clinico").modi[1]["cap"], 16)

    def test_piano_rotto(self):
        with open(os.path.join(self.casa, "piano.json"), "w") as f:
            f.write("{ non è json")
        self.assertEqual([m["id"] for m in self.router().trova("veloce").modi], ["colibri-cpu"])


class Accensione(ConCasa):
    def test_il_nostro_motore(self):
        r = self.router()
        veloce = r.trova("veloce")
        self.assertTrue(r.prepara(veloce))
        self.assertEqual((veloce.stato, veloce.modo["id"], veloce.chiave), ("pronto", "colibri-cpu", ""))
        self.assertEqual(chiedi(veloce.porta, E4B)[0], 200)
        stato = {m["id"]: m for m in r.stato()["modelli"]}
        self.assertEqual((stato[E4B]["stato"], stato[E4B]["modo"], stato[M26B]["stato"]), ("pronto", "colibri-cpu", "spento"))
        veloce.ferma()
        self.assertFalse(veloce.acceso())
        self.assertEqual((veloce.modo, veloce.stato), (None, "spento"))

    def test_llama_ha_una_chiave(self):
        self.piano({E4B: [{"id": "llama-cuda", "motore": "llama", "ram_gb": 3.0, "vram_gb": 4.3}]})
        r = self.router()
        veloce = r.trova("veloce")
        self.assertTrue(r.prepara(veloce))
        self.assertEqual(veloce.modo["id"], "llama-cuda")
        self.assertTrue(len(veloce.chiave) >= 24)
        self.assertEqual(chiedi(veloce.porta, E4B)[0], 401)                        # chi non ha la chiave non entra
        self.assertEqual(chiedi(veloce.porta, E4B, "sbagliata")[0], 401)
        self.assertEqual(chiedi(veloce.porta, E4B, veloce.chiave)[0], 200)
        with open(os.path.join(self.casa, "log", f"motore-{E4B}.json")) as f:
            self.assertEqual(json.load(f)["motore"], "llama")
        veloce.ferma()
        self.assertFalse(veloce.acceso())
        self.assertFalse(os.path.exists(os.path.join(self.casa, "log", f"motore-{E4B}.json")))

    def test_dal_router_la_chiave_la_mette_lui(self):
        self.piano({E4B: [{"id": "llama-cuda", "motore": "llama", "ram_gb": 3.0, "vram_gb": 4.3}]})
        r = self.router()
        server = router.Server(("127.0.0.1", r.porta), router.Gestore)
        server.router = r
        threading.Thread(target=server.serve_forever, daemon=True).start()
        try:
            codice, corpo = chiedi(r.porta, "veloce")
            self.assertEqual(codice, 200)
            self.assertIn("3,92", corpo)
            c = http.client.HTTPConnection("127.0.0.1", r.porta, timeout=30)
            c.request("POST", "/medagent/prepara?profilo=veloce", body=b"", headers={"X-MedAgent": "1"})
            self.assertEqual(json.loads(c.getresponse().read())["modo"], "llama-cuda")
            c.close()
        finally:
            server.shutdown()
            server.server_close()

    def test_una_porta_che_non_si_puo_usare(self):
        # La porta del motore è presa da un altro programma (o Windows la riserva): il motore va su un'altra
        r = self.router()
        veloce = r.trova("veloce")
        import socket
        occupata = socket.socket()
        occupata.bind(("127.0.0.1", 0))
        occupata.listen(1)
        try:
            veloce.porta = occupata.getsockname()[1]
            self.assertTrue(r.prepara(veloce))
            self.assertNotEqual(veloce.porta, occupata.getsockname()[1])
            self.assertEqual(chiedi(veloce.porta, E4B)[0], 200)
            self.assertIn("non si può usare, il motore va sulla", self.registro())
            with open(os.path.join(self.casa, "log", f"motore-{E4B}.json")) as f:
                self.assertEqual(json.load(f)["porta"], veloce.porta)
        finally:
            occupata.close()
        self.assertEqual(router.porta_utilizzabile(70000) > 0, True)   # una porta impossibile: ne dà una vera

    def test_un_modo_che_non_parte(self):
        self.piano({E4B: [{"id": "llama-cuda", "motore": "llama", "device": "CUDA9", "ram_gb": 3.0, "vram_gb": 4.3},
                          {"id": "llama-senza", "motore": "llama", "manca": True, "ram_gb": 3.0, "vram_gb": 0.0},
                          {"id": "llama-vulkan", "motore": "llama", "device": "Vulkan0", "ram_gb": 3.5, "vram_gb": 4.3}]})
        r = self.router()
        veloce = r.trova("veloce")
        self.assertTrue(r.prepara(veloce))
        self.assertEqual((veloce.modo["id"], veloce.ram), ("llama-vulkan", 3.5))   # il terzo: i primi due non partono
        registro = self.registro()
        self.assertIn("il modo llama-cuda non è partito, provo llama-senza", registro)
        self.assertIn("llama.cpp non è installato", registro)
        self.assertIn(f"{E4B} pronto (llama-vulkan)", registro)

    def test_nessun_modo_parte(self):
        self.piano({E4B: [{"id": "llama-cuda", "motore": "llama", "device": "CUDA9", "ram_gb": 3.0, "vram_gb": 4.3},
                          {"id": "colibri-cpu", "motore": "colibri", "ambiente": {}}]})
        router.motori.comando = lambda *a, **k: (_ for _ in ()).throw(router.motori.ErroreMotore("niente"))
        r = self.router()
        veloce = r.trova("veloce")
        self.assertFalse(r.prepara(veloce))
        self.assertEqual(veloce.stato, "errore")
        self.assertIn("niente", veloce.errore)


class Memoria(ConCasa):
    def test_la_ram_non_basta_per_due(self):
        router.ram_totale_gb = lambda: 16.0   # 8 GB per i modelli: l'E4B (4) e il 26B con 32 esperti (6,9) non ci stanno
        r = self.router(cap="32")
        veloce, clinico = r.motori
        self.assertTrue(r.prepara(veloce))
        self.assertTrue(r.prepara(clinico))
        self.assertFalse(veloce.acceso())            # spento per fare posto
        self.assertTrue(clinico.acceso())
        self.assertIn("insieme non stanno: la RAM", self.registro())

    def test_la_ram_basta(self):
        r = self.router(cap="32")                    # 32 GB: 24 per i modelli
        veloce, clinico = r.motori
        self.assertTrue(r.prepara(veloce) and r.prepara(clinico))
        self.assertTrue(veloce.acceso() and clinico.acceso())

    def scheda_da_12(self):
        self.piano({E4B: [{"id": "llama-cuda", "motore": "llama", "ram_gb": 3.0, "vram_gb": 4.3}],
                    M26B: [{"id": "llama-cuda-cache", "motore": "llama", "ram_gb": 16.5, "vram_gb": 11.2, "vram_min_gb": 3.7}]},
                   scheda={"tipo": "dedicata", "utile_gb": 11.2})
        return self.router()

    def test_scheda_prima_il_veloce(self):
        r = self.scheda_da_12()
        veloce, clinico = r.motori
        self.assertTrue(r.prepara(veloce) and r.prepara(clinico))
        # il 26B si accontenta di ciò che l'E4B lascia: restano accesi tutti e due
        self.assertTrue(veloce.acceso() and clinico.acceso())
        self.assertEqual((veloce.vram_presa, round(clinico.vram_presa, 1)), (4.3, 6.9))

    def test_scheda_prima_il_clinico(self):
        r = self.scheda_da_12()
        veloce, clinico = r.motori
        self.assertTrue(r.prepara(clinico))
        self.assertEqual(clinico.vram_presa, 11.2)   # da solo prende tutta la scheda
        self.assertTrue(r.prepara(veloce))
        self.assertFalse(clinico.acceso())           # l'E4B non ci starebbe: il 26B, fermo, lascia il posto
        self.assertIn("la scheda video ha 11.2 GB", self.registro())
        self.assertTrue(r.prepara(clinico))          # e poi rientra nello spazio che resta
        self.assertTrue(veloce.acceso() and clinico.acceso())

    def test_la_cache_si_stringe_alla_scheda(self):
        self.piano({E4B: [{"id": "llama-cuda", "motore": "llama", "ram_gb": 3.0, "vram_gb": 4.3}],
                    M26B: [{"id": "llama-cuda-cache", "motore": "llama", "esperti": "cache", "cache_mb": 9318, "densa_gb": 3.7,
                            "ram_gb": 16.5, "vram_gb": 12.8, "vram_min_gb": 4.7}]},
                   scheda={"tipo": "dedicata", "utile_gb": 14.3})
        r = self.router()
        veloce, clinico = r.motori
        self.assertEqual(clinico._stretto(clinico.modi[0], None), clinico.modi[0])          # niente da sapere: com'è
        self.assertEqual(clinico._stretto(clinico.modi[0], 14.3)["cache_mb"], 9318)        # scheda libera: la cache del piano
        self.assertEqual(clinico._stretto(clinico.modi[0], 10.0)["cache_mb"], 4915)        # con l'E4B sopra: 10 - 3,7 - 1,5 GB
        self.assertEqual(clinico._stretto(clinico.modi[0], 5.5)["cache_mb"], 0)            # meno di 1 GB: esperti in RAM e basta
        self.assertEqual(veloce._stretto(veloce.modi[0], 1.0), veloce.modi[0])             # un modo senza cache non cambia
        # accesi davvero: prima l'E4B (4,3 GB), poi il 26B con la cache che resta
        self.assertTrue(r.prepara(veloce) and r.prepara(clinico))
        self.assertEqual((clinico.modo["cache_mb"], clinico.modo["id"]), (4915, "llama-cuda-cache"))
        self.assertIn("la cache degli esperti passa da 9318 a 4915 MiB", self.registro())
        with open(os.path.join(self.casa, "log", f"modello-{M26B}.log"), encoding="utf-8") as f:
            self.assertIn("--cache_mb 4915", f.read())

    def test_un_modello_al_lavoro_non_si_spegne(self):
        router.ram_totale_gb = lambda: 16.0
        r = self.router(cap="32")
        veloce, clinico = r.motori
        self.assertTrue(r.prepara(veloce))
        veloce.entra()                               # una richiesta in corso sul veloce
        esito = []
        filo = threading.Thread(target=lambda: esito.append(r.prepara(clinico)))
        filo.start()
        time.sleep(1.5)
        self.assertTrue(veloce.acceso() and not esito)   # il clinico aspetta
        veloce.esce()
        filo.join(timeout=30)
        self.assertEqual(esito, [True])
        self.assertFalse(veloce.acceso())


class Orfani(ConCasa):
    @unittest.skipIf(os.name == "nt", "su Windows il motore finto si chiama python.exe")
    def test_un_llama_rimasto_acceso(self):
        finto = os.path.join(self.casa, "llama-server-finto.py")
        shutil.copy(FINTO, finto)
        porta = porta_libera()
        orfano = subprocess.Popen([sys.executable, finto, "llama", "--port", str(porta)], start_new_session=True)
        altro = subprocess.Popen([sys.executable, FINTO, "serve", "--port", str(porta_libera())])   # non è un llama-server
        try:
            for _ in range(50):
                if router.risponde(porta, "/health"):
                    break
                time.sleep(0.1)
            for nome, pid, motore in (("a", orfano.pid, "llama"), ("b", altro.pid, "llama"), ("c", orfano.pid, "colibri")):
                with open(os.path.join(self.casa, "log", f"motore-{nome}.json"), "w") as f:
                    json.dump({"pid": pid, "motore": motore}, f)
            # un nostro motore rimasto acceso su una porta che non è la solita: si spegne con il suo comando
            porta_nostro = porta_libera()
            nostro = subprocess.Popen([sys.executable, FINTO, "serve", "--port", str(porta_nostro)])
            for _ in range(50):
                if router.risponde(porta_nostro):
                    break
                time.sleep(0.1)
            with open(os.path.join(self.casa, "log", "motore-d.json"), "w") as f:
                json.dump({"pid": nostro.pid, "motore": "colibri", "porta": porta_nostro}, f)
            with open(os.path.join(self.casa, "log", "motore-rotto.json"), "w") as f:
                f.write("x")
            self.assertTrue(router._e_llama(orfano.pid))
            self.assertFalse(router._e_llama(altro.pid))
            router.ferma_orfani(self.casa)
            orfano.wait(timeout=10)                  # spento
            nostro.wait(timeout=10)                  # spento anche lui, dal suo comando di arresto
            self.assertIsNone(altro.poll())          # un processo che non è llama-server non si tocca
            self.assertEqual([n for n in os.listdir(os.path.join(self.casa, "log")) if n.startswith("motore-")], [])
        finally:
            for p in (orfano, altro) + ((nostro,) if "nostro" in locals() else ()):
                if p.poll() is None:
                    p.kill()
                p.wait()


class Misura(ConCasa):
    def test_giudica(self):
        buona = "\n".join(["Globuli rossi: 3,92", "Emoglobina: 11,2 g/dL", "Ematocrito: 34,1 %", "Glicemia: 138", "Creatinina: 1,48"])
        self.assertEqual(misura.giudica(buona), (True, ""))
        self.assertFalse(misura.giudica("/" * 200)[0])
        self.assertIn("senza senso", misura.giudica("Emoglobina 11,2 " + "?" * 40)[1])
        self.assertIn("ritrova solo 2", misura.giudica("Emoglobina: 11,2 g/dL e creatinina 1,48 mg/dL, il resto è nella norma")[1])
        # 113,8 non è 138, e 3,92 dentro 13,92 non conta
        self.assertIn("ritrova solo 0", misura.giudica("Valori: 113,8 poi 13,92 poi 211,25 e ancora 0,582 con 1,485 e basta così")[1])
        tutti = buona + "\nWBC 6,84\nMCV 87,0\nPiastrine 212\nSodio 139"
        self.assertIn("non lo sono", misura.giudica(tutti)[1])

    def test_tempo_tipico(self):
        self.assertEqual(misura.tempo_tipico(100.0, 5.0), 69.0)      # 900/100 + 300/5
        self.assertEqual(misura.tempo_tipico(1500.0, 60.0), 5.6)
        self.assertEqual(misura.tempo_tipico(None, 5.0), None)

    def test_ordina(self):
        def modo(nome, motore, ok, tipico=None):
            return {"id": nome, "motore": motore, "misura": {"ok": ok, "tipico_s": tipico}}
        modi = [modo("llama-cuda", "llama", True, 12.0), modo("llama-vulkan", "llama", False), modo("llama-cuda-cache", "llama", True, 9.5),
                modo("colibri-cpu", "colibri", True, 80.0)]
        self.assertEqual([m["id"] for m in misura.ordina(modi)], ["llama-cuda-cache", "llama-cuda", "colibri-cpu"])
        # il nostro motore resta in fondo anche se la sua prova è andata male: è l'ultima risorsa
        modi[3]["misura"] = {"ok": False}
        self.assertEqual([m["id"] for m in misura.ordina(modi)], ["llama-cuda-cache", "llama-cuda", "colibri-cpu"])

    def mondo_finto(self, modi_e4b, varianti=("cuda-12.4", "vulkan"), viste=None, impronta="abc", chiede=("cuda-12.4", "vulkan"),
                    modi_26b=None):
        """Al posto di misura.accanto: il piano dato, i motori finti, llama.cpp "installato" in quelle
        varianti (e che si può "installare": le chiamate restano in self.installazioni)."""
        vero = misura.accanto
        self.llama = {"build": "b-prova", "varianti": list(varianti)} if varianti else None
        self.installazioni = []
        mondo = self

        def finto(nome):
            if nome == "router":
                return router
            m = vero(nome)
            if nome == "piano":
                def piano_finto(hw, scheda_gb=None):
                    scheda = {"tipo": "dedicata", "utile_gb": 11.2}
                    if scheda_gb:
                        scheda = m.scheda_ridotta(scheda, scheda_gb)
                    return {"scheda": scheda, "note": ["una nota"], "llama": {"varianti": list(chiede)} if chiede else None,
                            "modelli": {E4B: {"modi": modi_e4b}, M26B: {"modi": modi_26b or []}}}
                m.piano = piano_finto
                m.rapporto = lambda p: "piano di prova"
            if nome == "motori":
                m.LLAMA_BUILD = "b-prova"
                m.llama_installato = lambda casa: mondo.llama
                m.manca_a_windows = lambda casa: list(getattr(mondo, "senza_librerie", []))
                m.dispositivi_llama = lambda casa: viste if viste is not None else [
                    {"id": "CUDA0", "nome": "scheda", "totale_gb": 12.0, "libera_gb": 11.2},
                    {"id": "Vulkan0", "nome": "scheda", "totale_gb": 12.0, "libera_gb": 11.2}]

                def installa(casa, chieste, avanti=print):
                    mondo.installazioni.append(list(chieste))
                    if getattr(mondo, "rete_giu", False):
                        raise m.ErroreMotore("download non riuscito")
                    mondo.llama = {"build": "b-prova", "varianti": list(chieste)}
                    return mondo.llama
                m.installa_llama = installa
            if nome == "hardware":
                m.rileva = lambda casa, misura=False: {"impronta": impronta, "sistema": {"nome": "Linux", "arch": "x86_64"},
                                                       "processore": {}, "memoria": {}, "schede": [], "npu": [],
                                                       "disco": {}, "alimentazione": {}, "note": []}
                m.rapporto = lambda hw: "PC di prova"
            return m
        return vero, finto

    def misura_con(self, modi_e4b, varianti=("cuda-12.4", "vulkan"), viste=None, **altro):
        """misura.misura con il piano dato per l'E4B, i motori finti e llama.cpp "installato" in quelle varianti."""
        vero, misura.accanto = self.mondo_finto(modi_e4b, varianti, viste)
        righe = []
        try:
            if os.path.exists(os.path.join(self.casa, "modelli", M26B, "config.json")):
                os.remove(os.path.join(self.casa, "modelli", M26B, "config.json"))   # installato solo l'E4B
            return misura.misura(self.casa, porta_libera(), 8192, None, 64, righe.append, **altro), "\n".join(righe)
        finally:
            misura.accanto = vero

    def prepara_con(self, modi_e4b, solo_e4b=True, **mondo):
        """misura.prepara (ciò che fa l'installatore) nel mondo finto; restituisce (esito, uscita)."""
        vero, misura.accanto = self.mondo_finto(modi_e4b, **mondo)
        righe = []
        try:
            segno = os.path.join(self.casa, "modelli", M26B, "config.json")
            if solo_e4b and os.path.exists(segno):
                os.remove(segno)
            elif not solo_e4b:
                open(segno, "w").close()
            return misura.prepara(self.casa, porta_libera(), 8192, righe.append), "\n".join(righe)
        finally:
            misura.accanto = vero

    def piano_scritto(self):
        try:
            with open(os.path.join(self.casa, "piano.json"), encoding="utf-8") as f:
                return json.load(f)
        except OSError:
            return None

    def test_installatore_senza_scheda(self):
        # il piano non chiede llama.cpp: niente da scaricare, niente da misurare, nessun piano.json
        esito, uscita = self.prepara_con([self.NOSTRO], varianti=(), chiede=())
        self.assertEqual((esito, self.installazioni, self.piano_scritto()), ("niente", [], None))
        self.assertIn("PC di prova", uscita)
        self.assertIn("piano di prova", uscita)
        self.assertNotIn("provo", uscita)
        # una misura rimasta da quando il PC aveva una scheda: si toglie; una di questo stesso PC resta
        with open(os.path.join(self.casa, "piano.json"), "w") as f:
            json.dump({"impronta": "un altro PC", "modelli": {}}, f)
        esito, uscita = self.prepara_con([self.NOSTRO], varianti=(), chiede=())
        self.assertEqual((esito, self.piano_scritto()), ("niente", None))
        self.assertIn("la tolgo", uscita)
        with open(os.path.join(self.casa, "piano.json"), "w") as f:
            json.dump({"impronta": "abc", "modelli": {}}, f)
        self.prepara_con([self.NOSTRO], varianti=(), chiede=())
        self.assertEqual(self.piano_scritto()["impronta"], "abc")

    def test_installatore_con_una_scheda(self):
        # la scheda c'è e llama.cpp no: lo scarica nelle varianti del piano, misura e scrive piano.json
        esito, uscita = self.prepara_con([self.CUDA, self.NOSTRO], varianti=())
        self.assertEqual((esito, self.installazioni), ("misurato", [["cuda-12.4", "vulkan"]]))
        self.assertIn("lo scarico (CUDA 12.4, Vulkan;", uscita)
        scritto = self.piano_scritto()
        self.assertEqual((scritto["modelli"][E4B]["scelto"], scritto["llama"], scritto["impronta"]), ("llama-cuda", "b-prova", "abc"))
        self.assertEqual(uscita.count("PC di prova"), 1)             # la scansione si mostra una volta sola
        # rilanciare l'installatore non rifà una misura di minuti: il PC è quello, llama.cpp è quello
        quando = scritto["quando"]
        esito, uscita = self.prepara_con([self.CUDA, self.NOSTRO], varianti=("cuda-12.4", "vulkan"))
        self.assertEqual((esito, self.installazioni), ("già misurato", []))
        self.assertNotIn("provo", uscita)
        self.assertEqual(self.piano_scritto()["quando"], quando)
        # manca solo un pacchetto: si scarica, ma la misura resta buona
        esito, uscita = self.prepara_con([self.CUDA, self.NOSTRO], varianti=("vulkan",))
        self.assertEqual((esito, self.installazioni), ("già misurato", [["cuda-12.4", "vulkan"]]))
        # il PC è cambiato (un driver, una scheda): si rimisura
        esito, uscita = self.prepara_con([self.CUDA, self.NOSTRO], impronta="xyz")
        self.assertEqual((esito, self.piano_scritto()["impronta"]), ("misurato", "xyz"))

    def test_installatore_un_modello_aggiunto_dopo(self):
        self.prepara_con([self.CUDA, self.NOSTRO])
        prima = self.piano_scritto()
        self.assertEqual(list(prima["modelli"]), [E4B])
        # arriva il 26B (INSTALLA.bat 26b): si misura solo lui, l'E4B resta com'era
        esito, uscita = self.prepara_con([self.CUDA, self.NOSTRO], solo_e4b=False, modi_26b=[dict(self.NOSTRO)])
        dopo = self.piano_scritto()
        self.assertEqual((esito, sorted(dopo["modelli"])), ("misurato", sorted([E4B, M26B])))
        self.assertEqual(dopo["modelli"][E4B], prima["modelli"][E4B])
        self.assertIn("MedGemma 2 26B-A4B:", uscita)
        self.assertNotIn("MedGemma 2 E4B:", uscita)

    def test_installatore_quando_qualcosa_va_storto(self):
        # la rete non va: lo dice, non misura, e non è un errore dell'installazione
        self.rete_giu = True
        try:
            esito, uscita = self.prepara_con([self.CUDA, self.NOSTRO], varianti=())
        finally:
            del self.rete_giu
        self.assertEqual((esito, self.piano_scritto()), ("non riuscito", None))
        self.assertIn("download non riuscito", uscita)
        self.assertIn("girano comunque sul processore", uscita)
        # su Windows senza le librerie di Microsoft: lo dice e non misura
        self.senza_librerie = ["vcruntime140.dll"]
        try:
            esito, uscita = self.prepara_con([self.CUDA, self.NOSTRO])
        finally:
            del self.senza_librerie
        self.assertEqual((esito, self.piano_scritto()), ("non riuscito", None))
        self.assertIn("vcruntime140.dll", uscita)
        # chi non vuole: MEDAGENT_SCHEDA=no
        os.environ["MEDAGENT_SCHEDA"] = "no"
        try:
            esito, uscita = self.prepara_con([self.CUDA, self.NOSTRO], varianti=())
        finally:
            del os.environ["MEDAGENT_SCHEDA"]
        self.assertEqual((esito, self.installazioni, self.piano_scritto()), ("saltato", [], None))

    def test_un_modello_solo_lascia_gli_altri(self):
        # medagent misura --modello: l'altro modello resta in piano.json com'era
        self.prepara_con([self.CUDA, self.NOSTRO], solo_e4b=False, modi_26b=[dict(self.NOSTRO)])
        prima = self.piano_scritto()
        self.assertEqual(sorted(prima["modelli"]), sorted([E4B, M26B]))
        vero, misura.accanto = self.mondo_finto([self.NOSTRO], modi_26b=[dict(self.NOSTRO)])
        try:
            misura.misura(self.casa, porta_libera(), 8192, E4B, 64, lambda riga: None)
        finally:
            misura.accanto = vero
        dopo = self.piano_scritto()
        self.assertEqual(dopo["modelli"][M26B], prima["modelli"][M26B])
        self.assertEqual([m["id"] for m in dopo["modelli"][E4B]["modi"]], ["colibri-cpu"])   # rimisurato per intero, con il piano di ora
        # se nel frattempo il PC è cambiato, la misura dell'altro non vale più e non si tiene
        vero, misura.accanto = self.mondo_finto([self.NOSTRO], impronta="xyz")
        righe = []
        try:
            misura.misura(self.casa, porta_libera(), 8192, E4B, 64, righe.append)
        finally:
            misura.accanto = vero
        self.assertEqual(list(self.piano_scritto()["modelli"]), [E4B])
        self.assertIn("il PC è cambiato", "\n".join(righe))

    def test_misura_ordina_e_scarta(self):
        modi = [
            {"id": "llama-cuda", "motore": "llama", "dispositivo": "cuda", "variante": "cuda-12.4", "perche": "sulla scheda",
             "ram_gb": 3.0, "vram_gb": 4.3, "ambiente": {"FINTO_LETTURA": 3000, "FINTO_SCRITTURA": 120}},
            {"id": "llama-vulkan", "motore": "llama", "dispositivo": "vulkan", "variante": "vulkan", "perche": "con Vulkan",
             "ram_gb": 3.0, "vram_gb": 4.3, "ambiente": {"FINTO_LETTURA": 9000, "FINTO_SCRITTURA": 300, "FINTO_RISPOSTA": "guasta"}},
            {"id": "llama-metal", "motore": "llama", "dispositivo": "metal", "variante": "metal", "perche": "con Metal",
             "ram_gb": 3.0, "vram_gb": 0.0},
            {"id": "colibri-cpu", "motore": "colibri", "dispositivo": "cpu", "perche": "sul processore", "ram_gb": 4.0, "vram_gb": 0.0,
             "ambiente": {"FINTO_LETTURA": 400, "FINTO_SCRITTURA": 20}}]
        risultato, uscita = self.misura_con(modi)
        voce = risultato["modelli"][E4B]
        self.assertEqual(voce["scelto"], "llama-cuda")
        self.assertEqual([m["id"] for m in voce["modi"]], ["llama-cuda", "colibri-cpu"])
        self.assertEqual(voce["modi"][0]["device"], "CUDA0")       # la scheda come la chiama llama.cpp: se sparisce, il modo non parte
        veloce, lento = voce["modi"][0]["misura"], voce["modi"][1]["misura"]
        self.assertTrue(veloce["ok"] and lento["ok"])
        self.assertGreater(veloce["scrittura"], lento["scrittura"] * 2)
        self.assertLess(veloce["tipico_s"], lento["tipico_s"])
        scartati = {s["id"]: s["perche"] for s in voce["scartati"]}
        self.assertIn("senza senso", scartati["llama-vulkan"])      # il più veloce di tutti, ma risponde male: fuori
        self.assertIn("Metal) non è installato", scartati["llama-metal"])
        self.assertIn("SCARTATO", uscita)
        self.assertIn("-> llama-cuda", uscita)
        self.assertIn("Nota: una nota", uscita)
        self.assertEqual((risultato["impronta"], risultato["scheda"]["utile_gb"]), ("abc", 11.2))
        # piano.json è quello che il router leggerà
        with open(os.path.join(self.casa, "piano.json"), encoding="utf-8") as f:
            self.assertEqual(json.load(f)["modelli"][E4B]["scelto"], "llama-cuda")
        r = self.router()
        self.assertEqual([m["id"] for m in r.trova("veloce").modi], ["llama-cuda", "colibri-cpu"])
        self.assertEqual(r.scheda, 11.2)

    def test_scheda_che_llama_non_vede(self):
        modi = [{"id": "llama-cuda", "motore": "llama", "dispositivo": "cuda", "variante": "cuda-12.4", "perche": "sulla scheda",
                 "ram_gb": 3.0, "vram_gb": 4.3},
                {"id": "colibri-cpu", "motore": "colibri", "dispositivo": "cpu", "perche": "sul processore", "ram_gb": 4.0, "vram_gb": 0.0}]
        risultato, uscita = self.misura_con(modi, viste=[])
        self.assertEqual(risultato["modelli"][E4B]["scelto"], "colibri-cpu")
        self.assertIn("non vede la scheda", risultato["modelli"][E4B]["scartati"][0]["perche"])

    CUDA = {"id": "llama-cuda", "motore": "llama", "dispositivo": "cuda", "variante": "cuda-12.4", "perche": "sulla scheda",
            "ram_gb": 3.0, "vram_gb": 4.3, "ambiente": {"FINTO_LETTURA": 3000, "FINTO_SCRITTURA": 120}}
    NOSTRO = {"id": "colibri-cpu", "motore": "colibri", "dispositivo": "cpu", "perche": "sul processore", "ram_gb": 4.0, "vram_gb": 0.0,
              "ambiente": {"FINTO_LETTURA": 400, "FINTO_SCRITTURA": 20}}

    def test_un_modello_che_prima_ragiona(self):
        # Come il 26B sul nostro motore: i primi token non si vedono. La richiesta breve di riscaldamento
        # finisce senza niente di scritto, e non è un errore; la prova vera arriva alla risposta.
        muto = dict(self.NOSTRO, ambiente=dict(self.NOSTRO["ambiente"], FINTO_MUTO=30))
        risultato, uscita = self.misura_con([muto])
        m = risultato["modelli"][E4B]["modi"][0]["misura"]
        self.assertTrue(m["ok"], uscita)
        self.assertEqual(m["scritti"], 94)   # 30 che non si vedono, poi le otto righe della risposta

    def test_il_registro_di_un_modo_che_non_parte(self):
        rotto = dict(self.CUDA, id="llama-cuda-cache", cache_mb=9000)
        risultato, uscita = self.misura_con([rotto, self.NOSTRO], viste=[{"id": "CUDA9", "nome": "s", "totale_gb": 12.0, "libera_gb": 11.0}])
        voce = risultato["modelli"][E4B]
        self.assertEqual(voce["scelto"], "colibri-cpu")
        self.assertIn("non è partito", voce["scartati"][0]["perche"])
        # il perché si vede subito: le ultime righe del registro del motore, e il file resta per quel modo
        self.assertIn("      | error while handling argument \"--device\": invalid device: CUDA9", uscita)
        registro = os.path.join(self.casa, "log", f"misura-{E4B}-llama-cuda-cache.log")
        self.assertIn(registro, voce["scartati"][0]["perche"])
        with open(registro, encoding="utf-8") as f:
            testo = f.read()
        self.assertIn("invalid device: CUDA9", testo)
        self.assertIn("--cache_mb 9000", testo)
        self.assertIn(f"--ragionamento {misura.RAGIONAMENTO_IN_PROVA}", testo)   # in prova il ragionamento è corto
        with open(os.path.join(self.casa, "log", f"misura-{E4B}-colibri-cpu.log"), encoding="utf-8"):
            pass                                                                 # anche quello del modo riuscito

    def test_la_scheda_che_un_modo_prende(self):
        # la memoria libera sulla scheda prima di accendere e a modello acceso: la differenza è ciò che il modo usa
        libere = iter([14.8, 2.2])
        vera = router.motori.memoria_libera
        router.motori.memoria_libera = lambda casa, device: next(libere, None)
        try:
            risultato, uscita = self.misura_con([self.CUDA, self.NOSTRO])
        finally:
            router.motori.memoria_libera = vera
        modi = {m["id"]: m["misura"] for m in risultato["modelli"][E4B]["modi"]}
        self.assertEqual(modi["llama-cuda"]["scheda_usata_gb"], 12.6)
        self.assertNotIn("scheda_usata_gb", modi["colibri-cpu"])
        self.assertIn("12,6 GB di scheda", uscita)

    def test_un_modo_solo(self):
        self.misura_con([dict(self.CUDA, device="CUDA9"), self.NOSTRO], viste=[{"id": "CUDA9", "nome": "s", "totale_gb": 12.0, "libera_gb": 11.0}])
        with open(os.path.join(self.casa, "piano.json"), "rb") as f:
            grezzo = f.read()
        self.assertEqual(grezzo, grezzo.decode("ascii").encode("ascii"))   # solo ASCII: "non è partito" si legge ovunque
        prima = json.loads(grezzo)["modelli"][E4B]
        self.assertEqual((prima["scelto"], [x["id"] for x in prima["scartati"]]), ("colibri-cpu", ["llama-cuda"]))
        lento = prima["modi"][0]["misura"]
        # ora la scheda c'è: si riprova solo llama-cuda, e il nostro motore resta con la misura di prima
        risultato, uscita = self.misura_con([self.CUDA, self.NOSTRO], solo_modo="llama-cuda")
        voce = risultato["modelli"][E4B]
        self.assertEqual((voce["scelto"], [m["id"] for m in voce["modi"]], voce["scartati"]), ("llama-cuda", ["llama-cuda", "colibri-cpu"], []))
        self.assertEqual(voce["modi"][1]["misura"], lento)
        self.assertNotIn("provo colibri-cpu", uscita)
        # un modo che su questo PC non c'è
        risultato, uscita = self.misura_con([self.CUDA, self.NOSTRO], solo_modo="llama-metal")
        self.assertEqual(risultato["modelli"], {})
        self.assertIn("llama-metal", uscita)

    def test_come_se_la_scheda_fosse_piccola(self):
        self.misura_con([self.NOSTRO])
        with open(os.path.join(self.casa, "piano.json"), encoding="utf-8") as f:
            prima = f.read()
        risultato, uscita = self.misura_con([dict(self.CUDA, margine_mb=4300), self.NOSTRO], scheda_gb=8)
        self.assertIn("come se la scheda avesse 8 GB liberi (ne ha 11,2)", uscita)
        self.assertTrue(risultato["scritto"].endswith(os.path.join("log", "misura-scheda-8gb.json")))
        self.assertEqual(risultato["modelli"][E4B]["scelto"], "llama-cuda")
        self.assertEqual(risultato["scheda"]["utile_gb"], 8.0)
        with open(os.path.join(self.casa, "piano.json"), encoding="utf-8") as f:
            self.assertEqual(f.read(), prima)                        # una prova: il piano vero non cambia
        with open(os.path.join(self.casa, "log", f"misura-{E4B}-llama-cuda.log"), encoding="utf-8") as f:
            self.assertIn("--margine_mb 4300", f.read())
        # una scheda che non si può ridurre a tanto
        risultato, uscita = self.misura_con([self.NOSTRO], scheda_gb=16)
        self.assertEqual(risultato["modelli"], {})
        self.assertIn("Non posso provare una scheda da 16 GB", uscita)

    def test_senza_llama(self):
        modi = [{"id": "llama-cuda", "motore": "llama", "dispositivo": "cuda", "variante": "cuda-12.4", "perche": "sulla scheda",
                 "ram_gb": 3.0, "vram_gb": 4.3},
                {"id": "colibri-cpu", "motore": "colibri", "dispositivo": "cpu", "perche": "sul processore", "ram_gb": 4.0, "vram_gb": 0.0,
                 "ambiente": {"FINTO_RISPOSTA": "guasta"}}]
        risultato, uscita = self.misura_con(modi, varianti=())
        voce = risultato["modelli"][E4B]
        self.assertEqual((voce["scelto"], [m["id"] for m in voce["modi"]]), ("colibri-cpu", ["colibri-cpu"]))
        self.assertIn("medagent motore installa", uscita)
        self.assertIn("ultima risorsa", uscita)                     # il nostro motore resta anche se la sua prova è andata male


if __name__ == "__main__":
    unittest.main(verbosity=1)
