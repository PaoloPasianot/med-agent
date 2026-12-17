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
    ambiente = dict(os.environ, **{k: str(v) for k, v in modo.get("ambiente", {}).items()})
    if modo.get("motore") == "llama":
        if modo.get("manca"):
            raise router.motori.ErroreMotore("llama.cpp non è installato")
        comando = [sys.executable, FINTO, "llama", "--port", str(porta), "--alias", modello]
        if modo.get("device"):
            comando += ["--device", modo["device"]]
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
            with open(os.path.join(self.casa, "log", "motore-rotto.json"), "w") as f:
                f.write("x")
            self.assertTrue(router._e_llama(orfano.pid))
            self.assertFalse(router._e_llama(altro.pid))
            router.ferma_orfani(self.casa)
            orfano.wait(timeout=10)                  # spento
            self.assertIsNone(altro.poll())          # un processo che non è llama-server non si tocca
            self.assertEqual([n for n in os.listdir(os.path.join(self.casa, "log")) if n.startswith("motore-")], [])
        finally:
            for p in (orfano, altro):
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

    def misura_con(self, modi_e4b, varianti=("cuda-12.4", "vulkan"), viste=None):
        """misura.misura con il piano dato per l'E4B, i motori finti e llama.cpp "installato" in quelle varianti."""
        vero = misura.accanto

        def finto(nome):
            if nome == "router":
                return router
            m = vero(nome)
            if nome == "piano":
                m.piano = lambda hw: {"scheda": {"tipo": "dedicata", "utile_gb": 11.2}, "note": ["una nota"],
                                      "modelli": {E4B: {"modi": modi_e4b}, M26B: {"modi": []}}}
            if nome == "motori":
                m.llama_installato = lambda casa: {"build": "b1", "varianti": list(varianti)} if varianti else None
                m.dispositivi_llama = lambda casa: viste if viste is not None else [
                    {"id": "CUDA0", "nome": "scheda", "totale_gb": 12.0, "libera_gb": 11.2},
                    {"id": "Vulkan0", "nome": "scheda", "totale_gb": 12.0, "libera_gb": 11.2}]
            if nome == "hardware":
                m.rileva = lambda casa, misura=False: {"impronta": "abc", "sistema": {"nome": "Linux", "arch": "x86_64"},
                                                       "processore": {}, "memoria": {}, "schede": [], "npu": [],
                                                       "disco": {}, "alimentazione": {}, "note": []}
                m.rapporto = lambda hw: "PC di prova"
            return m
        misura.accanto = finto
        righe = []
        try:
            os.remove(os.path.join(self.casa, "modelli", M26B, "config.json"))   # installato solo l'E4B
            return misura.misura(self.casa, porta_libera(), 8192, None, 64, righe.append), "\n".join(righe)
        finally:
            misura.accanto = vero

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
