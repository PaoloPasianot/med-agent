#!/usr/bin/env python3
"""Le prove di piano.py e motori.py: il piano su PC finti, dal portatile da 8 GB alla scheda da
24 GB e ai Mac, e i pezzi di motori.py che non hanno bisogno della rete né di un modello.

    python3 pacchetto/prove/prova_piano.py
"""
import hashlib
import http.server
import importlib.util
import io
import os
import tarfile
import tempfile
import threading
import unittest
import zipfile

QUI = os.path.dirname(os.path.abspath(__file__))


def carica(nome):
    spec = importlib.util.spec_from_file_location(nome, os.path.join(QUI, "..", nome + ".py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


piano, motori = carica("piano"), carica("motori")
E4B, M26B = "medgemma-2-e4b", "medgemma-2-26b"


def pc(ram, cpu="Intel(R) Core(TM) i5-8250U CPU @ 1.60GHz", core=4, schede=(), disco="nvme", sistema="Windows",
       arch="x86_64", **altro):
    hw = {"impronta": "prova", "sistema": {"nome": sistema, "arch": arch},
          "processore": {"nome": cpu, "core": core, "core_veloci": altro.pop("veloci", core), "core_lenti": 0, "fili": core * 2},
          "memoria": {"totale_gb": ram, "libera_gb": ram - 3, "moduli": [], "canali": altro.pop("canali", None)},
          "schede": list(schede), "npu": altro.pop("npu", []), "disco": {"tipo": disco, "libero_gb": 200.0},
          "alimentazione": {"batteria": False, "a_batteria": False}}
    hw["memoria"].update(altro)
    return hw


def scheda(nome, marca, tipo, gb=None, libera=None, driver=None, nvidia=None, condivisa=None, **altro):
    return dict({"nome": nome, "marca": marca, "tipo": tipo, "memoria_gb": gb, "libera_gb": libera, "condivisa_gb": condivisa,
                 "driver": driver, "driver_nvidia": nvidia}, **altro)


UHD620 = scheda("Intel(R) UHD Graphics 620", "intel", "integrata", 0.1, condivisa=4.0)
RTX3060 = scheda("NVIDIA GeForce RTX 3060", "nvidia", "dedicata", 12.0, libera=11.2, nvidia="566.36")
GTX1650 = scheda("NVIDIA GeForce GTX 1650", "nvidia", "dedicata", 4.0, libera=3.4, driver="32.0.15.6636")
RX6600 = scheda("AMD Radeon RX 6600", "amd", "dedicata", 8.0)
APPLE = scheda("Apple M3", "apple", "integrata", unificata=True)


def ids(p, modello):
    return [m["id"] for m in p["modelli"][modello]["modi"]]


class PianoSuPcDiversi(unittest.TestCase):
    def test_portatile_vecchio_8gb(self):
        p = piano.piano(pc(8, schede=[UHD620], disco="ssd", canali="singolo"))
        self.assertEqual(ids(p, E4B), ["colibri-cpu"])
        self.assertEqual(p["llama"], None)                       # la UHD non si prova: niente da scaricare
        self.assertFalse(p["modelli"][M26B]["consigliato"])      # il 26B qui arrancherebbe
        self.assertIn("1-2 token", p["modelli"][M26B]["perche"])
        self.assertEqual(p["modelli"][M26B]["modi"][0]["cap"], 16)
        note = " ".join(p["note"])
        self.assertIn("scheda integrata", note)
        self.assertIn("un solo modulo di RAM", note)

    def test_fisso_16gb_senza_scheda(self):
        hw = pc(16, cpu="AMD Ryzen 5 5600G with Radeon Graphics", core=6,
                schede=[scheda("AMD Radeon(TM) Graphics", "amd", "integrata", 0.5, condivisa=8.0)])
        p = piano.piano(hw)
        self.assertEqual(ids(p, E4B), ["colibri-cpu"])           # la Vega del 5600G non vale la prova
        self.assertEqual(p["llama"], None)
        voce = p["modelli"][M26B]
        self.assertTrue(voce["consigliato"])
        self.assertEqual((voce["modi"][0]["cap"], voce["modi"][0]["ram_gb"]), (32, 6.9))

    def test_disco_a_piatti(self):
        p = piano.piano(pc(16, disco="hdd"))
        self.assertFalse(p["modelli"][M26B]["consigliato"])
        self.assertIn("disco a piatti", p["modelli"][M26B]["perche"])
        self.assertTrue(piano.piano(pc(32, disco="hdd"))["modelli"][M26B]["consigliato"])   # con 32 GB sta tutto in RAM

    def test_scheda_nvidia_12gb(self):
        p = piano.piano(pc(64, cpu="AMD Ryzen 7 5800X3D 8-Core Processor", core=8, schede=[RTX3060]))
        self.assertEqual(p["scheda"]["variante"], "cuda-12.4")   # driver 566: sotto il 580 che vuole CUDA 13
        self.assertEqual(p["llama"]["varianti"], ["cuda-12.4", "vulkan"])
        self.assertEqual(ids(p, E4B), ["llama-cuda", "llama-vulkan", "colibri-cpu"])
        veloce = p["modelli"][E4B]["modi"][0]
        self.assertEqual((veloce["vram_gb"], veloce["ram_gb"], veloce["fili"]), (4.3, 3.0, 8))
        # il 26B in due modi da misurare: la cache degli esperti più usati e la ripartizione fissa
        self.assertEqual(ids(p, M26B), ["llama-cuda-cache", "llama-cuda", "llama-vulkan", "colibri-cpu"])
        clinico = p["modelli"][M26B]["modi"]
        # la cache: ciò che resta sulla scheda dopo la parte densa (3,7 GB) e un margine (1,5): 6 GB
        self.assertEqual((clinico[0]["esperti"], clinico[0]["cache_mb"], clinico[0]["vram_gb"], clinico[0]["ram_gb"]),
                         ("cache", 6144, 9.7, 16.5))
        self.assertEqual((clinico[0]["carica"], clinico[0]["vram_min_gb"]), ("none", 4.7))   # 61 GB liberi: esperti in memoria bloccata
        self.assertEqual(clinico[1]["attesa"]["scrittura"], [28, 60])   # metà degli esperti sulla scheda
        self.assertEqual(clinico[0]["attesa"]["scrittura"], [32, 85])   # una cache di 6 GB su 14,5 di esperti
        self.assertEqual((clinico[1].get("esperti"), clinico[1]["ram_gb"]), (None, 9.0))   # 7,5 GB di esperti sulla scheda
        self.assertEqual((clinico[2].get("esperti"), clinico[2]["variante"]), (None, "vulkan"))   # con Vulkan niente cache
        self.assertEqual(clinico[3]["cap"], 128)
        self.assertFalse(clinico[0]["sperimentale"])

    def test_driver_nuovo_cuda_13(self):
        nuova = dict(RTX3060, driver_nvidia="581.42")
        self.assertEqual(piano.piano(pc(32, schede=[nuova]))["scheda"]["variante"], "cuda-13.5")
        # una GTX 1060 con lo stesso driver resta sulla 12.4: CUDA 13 parte dalle RTX 20 e GTX 16
        gtx = scheda("NVIDIA GeForce GTX 1060 6GB", "nvidia", "dedicata", 6.0, nvidia="581.42")
        self.assertEqual(piano.piano(pc(32, schede=[gtx]))["scheda"]["variante"], "cuda-12.4")

    def test_driver_vecchio_vulkan(self):
        vecchia = scheda("NVIDIA GeForce GTX 1060 6GB", "nvidia", "dedicata", 6.0, nvidia="472.12")
        p = piano.piano(pc(16, schede=[vecchia]))
        self.assertEqual(p["scheda"]["variante"], "vulkan")
        self.assertEqual(p["llama"]["varianti"], ["vulkan"])
        self.assertIn("troppo vecchio per CUDA", " ".join(p["note"]))
        self.assertEqual(ids(p, E4B), ["llama-vulkan", "colibri-cpu"])

    def test_nvidia_fuori_da_windows(self):
        # per Linux fissiamo solo il pacchetto Vulkan di llama.cpp: una NVIDIA lì gira con quello
        p = piano.piano(pc(32, schede=[RTX3060], sistema="Linux"))
        self.assertEqual((p["scheda"]["variante"], p["llama"]["varianti"]), ("vulkan", ["vulkan"]))
        self.assertEqual(ids(p, E4B), ["llama-vulkan", "colibri-cpu"])
        self.assertIn(("Linux", "x86_64", "vulkan"), motori.PACCHETTI)

    def test_driver_di_windows(self):
        self.assertEqual(piano.driver_nvidia({"driver": "32.0.15.6636"}), 566.36)
        self.assertEqual(piano.driver_nvidia({"driver": "27.21.14.5671"}), 456.71)
        self.assertEqual(piano.driver_nvidia({"driver_nvidia": "581.42", "driver": "x"}), 581.42)
        self.assertEqual(piano.driver_nvidia({"driver": "amdgpu"}), None)
        self.assertEqual(piano.variante_cuda({"nome": "NVIDIA GeForce RTX 4060", "driver": None}), "cuda-12.4")

    def test_portatile_scheda_da_4gb(self):
        hw = pc(16, cpu="Intel(R) Core(TM) i7-9750H", core=6, schede=[UHD620, GTX1650])
        p = piano.piano(hw)
        self.assertEqual(p["scheda"]["nome"], "NVIDIA GeForce GTX 1650")   # la dedicata, non la integrata
        veloce = p["modelli"][E4B]["modi"][0]
        self.assertEqual((veloce["id"], veloce["vram_gb"]), ("llama-cuda", 3.4))
        self.assertIn("gli strati che ci stanno", veloce["perche"])       # non entra tutto: solo in parte
        self.assertNotIn("attesa", veloce)
        # il 26B: in 3,4 GB sta a malapena la parte densa, non c'è posto per una cache, e 16 GB di RAM
        # non tengono gli esperti che la ripartizione fissa lascerebbe fuori: resta il nostro motore
        self.assertEqual(ids(p, M26B), ["colibri-cpu"])

    def test_portatile_scheda_da_8gb(self):
        rtx = scheda("NVIDIA GeForce RTX 4060 Laptop GPU", "nvidia", "dedicata", 8.0, libera=7.4, nvidia="581.42")
        hw = pc(16, cpu="Intel(R) Core(TM) i7-13700H", core=14, veloci=6, schede=[UHD620, rtx])
        p = piano.piano(hw)
        self.assertEqual(ids(p, E4B), ["llama-cuda", "llama-vulkan", "colibri-cpu"])
        clinico = p["modelli"][M26B]["modi"][0]
        # 16 GB di RAM non tengono tutti gli esperti: sulla scheda una cache dei più usati, gli altri dal disco NVMe
        self.assertEqual((clinico["id"], clinico["esperti"], clinico["sperimentale"]), ("llama-cuda-cache", "cache", True))
        self.assertEqual((clinico["cache_mb"], clinico["carica"]), (2253, None))   # 7,4 - 3,7 - 1,5 GB; niente memoria bloccata
        self.assertIn("NVMe", clinico["perche"])
        self.assertNotIn("attesa", clinico)                               # nessuno l'ha mai misurato
        self.assertEqual(ids(p, M26B), ["llama-cuda-cache", "colibri-cpu"])   # la ripartizione fissa vorrebbe 13 GB di RAM
        # su un SSD SATA quel modo non si propone: resta il nostro motore, che legge gli esperti a modo suo
        self.assertEqual(ids(piano.piano(dict(hw, disco={"tipo": "ssd"})), M26B), ["colibri-cpu"])
        # con 32 GB di RAM, ma metà occupata: gli esperti con letture dirette invece che in memoria bloccata
        occupato = pc(32, schede=[rtx])
        occupato["memoria"]["libera_gb"] = 24.0
        self.assertEqual(piano.piano(occupato)["modelli"][M26B]["modi"][0]["carica"], "dio")

    def test_il_pc_vero_con_la_rtx_4080(self):
        """Il Ryzen 7 5800X3D con 64 GB e una RTX 4080, come lo ha letto la scansione il 19 dicembre."""
        rtx = scheda("NVIDIA GeForce RTX 4080", "nvidia", "dedicata", 15.7, libera=14.3, nvidia="610.88", driver="32.0.16.1088")
        hw = pc(63.9, cpu="AMD Ryzen 7 5800X3D 8-Core Processor", core=8, schede=[rtx], banda_gb_s=30.5)
        hw["memoria"]["libera_gb"] = 51.3
        hw["memoria"]["moduli"] = [{"gb": 16, "mhz": 2400, "mhz_max": 3600, "tipo": "DDR4"}] * 4
        p = piano.piano(hw)
        self.assertEqual((p["scheda"]["variante"], p["llama"]["varianti"]), ("cuda-13.5", ["cuda-13.5", "vulkan"]))
        self.assertEqual(ids(p, M26B), ["llama-cuda-cache", "llama-cuda", "llama-vulkan", "colibri-cpu"])
        cache, fissa = p["modelli"][M26B]["modi"][:2]
        self.assertEqual((cache["cache_mb"], cache["carica"], cache["vram_gb"]), (9318, "none", 12.8))
        self.assertEqual(fissa["attesa"]["scrittura"], [34, 72])
        self.assertEqual(cache["attesa"]["scrittura"], [39, 103])
        # la seconda misura, con 14,8 GB liberi: il piano che il PC ha scritto, e ciò che ha misurato sta nelle stime
        hw["schede"][0]["libera_gb"] = 14.8
        cache, fissa = piano.piano(hw)["modelli"][M26B]["modi"][:2]
        self.assertEqual((cache["cache_mb"], cache["carica"], cache["vram_gb"], fissa["ram_gb"]), (9830, "none", 13.3, 5.4))
        self.assertTrue(cache["attesa"]["scrittura"][0] <= 105.7 <= cache["attesa"]["scrittura"][1], cache["attesa"])   # la cache: 105,7
        self.assertTrue(fissa["attesa"]["scrittura"][0] <= 73.5 <= fissa["attesa"]["scrittura"][1], fissa["attesa"])    # fissa: 73,5
        otto = piano.piano(hw, scheda_gb=8)
        cache, fissa = otto["modelli"][M26B]["modi"][:2]
        self.assertEqual((otto["scheda"]["margine_mb"], cache["cache_mb"], cache["attesa"]["scrittura"]), (7987, 2867, [26, 66]))
        self.assertTrue(fissa["attesa"]["scrittura"][0] <= 28.4 <= fissa["attesa"]["scrittura"][1], fissa["attesa"])    # misurati 28,4
        hw["schede"][0]["libera_gb"] = 14.3
        self.assertIn("reggono 3600 MHz ma lavorano a 2400", " ".join(p["note"]))
        # le stime dell'E4B contengono ciò che si è misurato lì: 127 token/s in scrittura, 6800 in lettura
        veloce = p["modelli"][E4B]["modi"][0]["attesa"]
        self.assertTrue(veloce["scrittura"][0] <= 127 <= veloce["scrittura"][1] and veloce["lettura"][1] >= 6800)
        # la stessa scheda come se avesse 8 GB liberi: i modi di una scheda da 8, e llama.cpp lascia libero il resto
        piccolo = piano.piano(hw, scheda_gb=8)
        self.assertEqual((piccolo["scheda"]["utile_gb"], piccolo["scheda"]["ridotta_da_gb"], piccolo["scheda"]["margine_mb"]),
                         (8.0, 14.3, 7475))
        cache, fissa = piccolo["modelli"][M26B]["modi"][:2]
        self.assertEqual((cache["cache_mb"], fissa["margine_mb"], fissa["vram_gb"]), (2867, 7475, 8.0))
        self.assertEqual(piccolo["modelli"][E4B]["modi"][0]["margine_mb"], 7475)
        # con 4 GB l'E4B non entra più tutto; una scheda "ridotta" a più di quanto ha resta com'è
        self.assertIn("gli strati che ci stanno in 4 GB", piano.piano(hw, scheda_gb=4)["modelli"][E4B]["modi"][0]["perche"])
        self.assertNotIn("margine_mb", piano.piano(hw, scheda_gb=24)["scheda"])
        self.assertEqual(piano.scheda_ridotta(None, 8), None)

    def test_scheda_troppo_piccola(self):
        mx = scheda("NVIDIA GeForce MX150", "nvidia", "dedicata", 2.0, nvidia="456.71")
        p = piano.piano(pc(16, schede=[UHD620, mx]))
        self.assertEqual((p["scheda"], p["llama"]), (None, None))
        self.assertIn("meno di 3,5 GB", " ".join(p["note"]))

    def test_scheda_amd_8gb(self):
        p = piano.piano(pc(32, schede=[RX6600]))
        self.assertEqual(p["llama"]["varianti"], ["vulkan"])
        self.assertEqual(ids(p, E4B), ["llama-vulkan", "colibri-cpu"])
        clinico = p["modelli"][M26B]["modi"][0]
        self.assertEqual(clinico["id"], "llama-vulkan")
        self.assertNotIn("esperti", clinico)                    # la ripartizione fissa di llama.cpp, senza cache
        self.assertEqual((clinico["vram_gb"], clinico["ram_gb"]), (7.4, 12.8))
        # con 16 GB di RAM gli esperti che restano fuori dalla scheda non ci stanno: solo il nostro motore
        self.assertEqual(ids(piano.piano(pc(16, schede=[RX6600])), M26B), ["colibri-cpu"])

    def test_scheda_da_24gb(self):
        grande = scheda("NVIDIA GeForce RTX 4090", "nvidia", "dedicata", 24.0, libera=23.1, nvidia="581.42")
        clinico = piano.piano(pc(32, schede=[grande]))["modelli"][M26B]["modi"][0]
        self.assertEqual((clinico["id"], clinico["vram_gb"], clinico["ram_gb"]), ("llama-cuda", 18.5, 3.0))
        self.assertNotIn("esperti", clinico)
        self.assertIn("esperti compresi", clinico["perche"])

    def test_integrata_recente(self):
        arc = scheda("Intel(R) Arc(TM) Graphics", "intel", "integrata", 0.1, condivisa=16.0)
        p = piano.piano(pc(32, cpu="Intel(R) Core(TM) Ultra 7 155H", core=16, veloci=6, schede=[arc], npu=["Intel(R) AI Boost"]))
        veloce = p["modelli"][E4B]["modi"]
        self.assertEqual([m["id"] for m in veloce], ["llama-vulkan", "colibri-cpu"])
        self.assertTrue(veloce[0]["sperimentale"])              # si prova, ma decide la misura
        self.assertEqual(veloce[0]["fili"], 6)                  # i core veloci, non i 16
        self.assertEqual(ids(p, M26B), ["colibri-cpu"])         # 16 GB condivisi non tengono il 26B
        self.assertIn("NPU", " ".join(p["note"]))
        radeon = scheda("AMD Radeon(TM) 780M", "amd", "integrata", 0.5, condivisa=32.0)
        p = piano.piano(pc(64, cpu="AMD Ryzen 7 8845HS w/ Radeon 780M Graphics", core=8, schede=[radeon]))
        self.assertEqual(ids(p, M26B), ["llama-vulkan", "colibri-cpu"])   # con 64 GB ci sta anche il 26B

    def test_mac(self):
        aria = piano.piano(pc(16, cpu="Apple M3", core=8, veloci=4, schede=[APPLE], sistema="macOS", arch="arm64"))
        self.assertEqual(aria["llama"]["varianti"], ["metal"])
        self.assertEqual(ids(aria, E4B), ["llama-metal", "colibri-cpu"])
        self.assertEqual(ids(aria, M26B), ["colibri-cpu"])      # in 16 GB il 26B non sta nella memoria unificata
        pro = piano.piano(pc(48, cpu="Apple M5 Pro", core=18, veloci=12, schede=[APPLE], sistema="macOS", arch="arm64"))
        self.assertEqual(ids(pro, M26B), ["llama-metal", "colibri-cpu"])
        self.assertEqual(pro["modelli"][M26B]["modi"][0]["fili"], 12)

    def test_windows_arm(self):
        adreno = scheda("Qualcomm(R) Adreno(TM) X1-85 GPU", "qualcomm", "integrata", 0.0, condivisa=8.0)
        p = piano.piano(pc(16, cpu="Snapdragon(R) X Elite - X1E80100", core=12, schede=[adreno], arch="arm64"))
        self.assertEqual(p["llama"]["varianti"], ["cpu"])
        self.assertEqual(ids(p, E4B), ["llama-cpu", "colibri-cpu"])   # il nostro motore lì girerebbe in emulazione
        self.assertEqual(p["modelli"][E4B]["modi"][0]["dispositivo"], "cpu")

    def test_stima_sul_processore(self):
        # il 5800X3D: banda di circa 36 GB/s, misurati 6,4-7,2 token/s con l'E4B e 4,5 con il 26B
        ryzen = pc(64, core=8, banda_gb_s=36.0)
        da, a = piano.stima_processore(ryzen, E4B)
        self.assertTrue(da <= 6.4 and a >= 7.2, (da, a))
        da, a = piano.stima_processore(ryzen, M26B)
        self.assertTrue(da <= 4.5 <= a, (da, a))
        # 4 core: limita il calcolo, non la RAM (misurati 7,3 token/s con 50 GB/s di banda)
        da, a = piano.stima_processore(pc(16, core=4, banda_gb_s=52.0), E4B)
        self.assertTrue(da <= 7.3 <= a + 0.1, (da, a))
        # senza misura, un modulo solo dimezza
        self.assertEqual(piano.stima_processore(pc(8, canali="singolo"), E4B), (1.5, 4.5))
        # gli esperti dal disco: misurati 2,2 token/s con 32 per strato
        da, a = piano.stima_processore(pc(16, banda_gb_s=52.0), M26B, cap=32)
        self.assertTrue(da <= 2.2 <= a, (da, a))

    def test_cap_e_ram(self):
        self.assertEqual([piano.cap_esperti(r) for r in (8, 15.7, 23.9, 31.8, 64)], [16, 32, 64, 128, 128])
        self.assertEqual([piano.ram_colibri(M26B, c) for c in (16, 32, 64, 128)], [5.1, 6.9, 10.6, 17.8])
        self.assertEqual(piano.ram_colibri(E4B), 4.0)

    def test_risolvi_device(self):
        visti = [{"id": "CUDA0", "nome": "NVIDIA GeForce RTX 3060", "totale_gb": 12.0, "libera_gb": 11.0},
                 {"id": "Vulkan0", "nome": "NVIDIA GeForce RTX 3060", "totale_gb": 12.0, "libera_gb": 11.0},
                 {"id": "Vulkan1", "nome": "Intel(R) UHD Graphics 770", "totale_gb": 16.0, "libera_gb": 15.0}]
        self.assertEqual(piano.risolvi_device({"dispositivo": "cuda"}, visti), "CUDA0")
        self.assertEqual(piano.risolvi_device({"dispositivo": "vulkan"}, visti[:2]), "Vulkan0")
        self.assertEqual(piano.risolvi_device({"dispositivo": "metal"}, visti), None)   # non la vede: il modo non vale
        self.assertEqual(piano.risolvi_device({"dispositivo": "cpu"}, visti), None)
        self.assertEqual(piano.risolvi_device({"dispositivo": "cuda"}, []), None)

    def test_rapporto(self):
        p = piano.piano(pc(16, cpu="Intel(R) Core(TM) i7-9750H", core=6, schede=[UHD620, GTX1650]))
        testo = piano.rapporto(p)
        for pezzo in ("MedGemma 2 E4B (profilo veloce)", "llama-cuda", "da misurare", "Serve llama.cpp: CUDA 12.4, Vulkan",
                      "colibri-cpu: RAM 4 GB; stima: scrive"):
            self.assertIn(pezzo, testo)
        rtx = scheda("NVIDIA GeForce RTX 4060 Laptop GPU", "nvidia", "dedicata", 8.0, libera=7.4, nvidia="581.42")
        testo = piano.rapporto(piano.piano(pc(16, schede=[rtx])))
        self.assertIn("una cache di 2,2 GB con gli esperti più usati", testo)
        self.assertIn("[esperimento]", testo)
        self.assertIn("Basta il nostro motore", piano.rapporto(piano.piano(pc(16))))
        self.assertIn("sconsigliato su questo PC", piano.rapporto(piano.piano(pc(8))))


class Motori(unittest.TestCase):
    def test_pacchetti(self):
        for (sistema, arch, variante), pacchetti in motori.PACCHETTI.items():
            for nome, byte, sha in pacchetti:
                self.assertRegex(sha, r"^[0-9a-f]{64}$")
                self.assertTrue(byte > 10_000_000 and (motori.LLAMA_BUILD in nome or nome.startswith("cudart-")), nome)
        # ogni variante che il piano può chiedere su un sistema ha il suo pacchetto
        for sistema, arch, varianti in (("Windows", "x86_64", ("cpu", "vulkan", "cuda-12.4", "cuda-13.5")),
                                        ("Windows", "arm64", ("cpu",)), ("macOS", "arm64", ("metal",)),
                                        ("Linux", "x86_64", ("cpu", "vulkan"))):
            for v in varianti:
                self.assertIn((sistema, arch, v), motori.PACCHETTI)

    def test_nomi_negli_archivi(self):
        self.assertEqual(motori._nome_sicuro("llama-b13368/llama-server"), "llama-server")
        self.assertEqual(motori._nome_sicuro("./llama-b13368/libllama.so.1"), "libllama.so.1")
        self.assertEqual(motori._nome_sicuro("llama-server.exe"), "llama-server.exe")
        for cattivo in ("../fuori", "llama-b1/../../fuori", "/etc/passwd/..", "C:\\Windows\\x.dll", ""):
            self.assertEqual(motori._nome_sicuro(cattivo), None, cattivo)
        for nome in ("llama-connect", "llama-connect.exe", "ggml-rpc-server.exe", "ggml-rpc.dll", "libggml-rpc.so"):
            self.assertTrue(motori.DA_TOGLIERE.match(nome), nome)
        for nome in ("llama-server.exe", "ggml-vulkan.dll", "ggml-cuda.dll", "libggml-cpu-haswell.so", "llama-fit-params"):
            self.assertFalse(motori.DA_TOGLIERE.match(nome), nome)

    def test_estrazione(self):
        with tempfile.TemporaryDirectory() as d:
            # un tar come quelli di Linux e macOS: cartella di testa, collegamenti, un programma di rete, una fuga
            archivio = os.path.join(d, "p.tar.gz")
            with tarfile.open(archivio, "w:gz") as t:
                def file(nome, dati=b"x", modo=0o755):
                    info = tarfile.TarInfo(nome)
                    info.size, info.mode = len(dati), modo
                    t.addfile(info, io.BytesIO(dati))
                file("llama-b13368/llama-server", b"server")
                file("llama-b13368/libllama.so.1.2.0", b"lib", 0o644)
                file("llama-b13368/llama-connect", b"tunnel")
                file("llama-b13368/libggml-rpc.so", b"rete")
                file("../fuga", b"no")
                for nome, a in (("llama-b13368/libllama.so.1", "libllama.so.1.2.0"), ("llama-b13368/cattivo", "../../etc/passwd")):
                    info = tarfile.TarInfo(nome)
                    info.type, info.linkname = tarfile.SYMTYPE, a
                    t.addfile(info)
            cartella = os.path.join(d, "llama")
            os.makedirs(cartella)
            motori._estrai(archivio, cartella)
            self.assertEqual(sorted(os.listdir(cartella)), ["libllama.so.1", "libllama.so.1.2.0", "llama-server"])
            self.assertFalse(os.path.exists(os.path.join(d, "fuga")))
            self.assertTrue(os.access(os.path.join(cartella, "llama-server"), os.X_OK))
            with open(os.path.join(cartella, "libllama.so.1"), "rb") as f:
                self.assertEqual(f.read(), b"lib")
            # uno zip come quelli di Windows: piatto
            archivio = os.path.join(d, "p.zip")
            with zipfile.ZipFile(archivio, "w") as z:
                for nome in ("llama-server.exe", "ggml-vulkan.dll", "llama-connect.exe", "ggml-rpc.dll", "..\\fuga.dll"):
                    z.writestr(nome, nome)
            cartella = os.path.join(d, "llama-win")
            os.makedirs(cartella)
            motori._estrai(archivio, cartella)
            self.assertEqual(sorted(os.listdir(cartella)), ["ggml-vulkan.dll", "llama-server.exe"])

    def test_download_verificato(self):
        dati = os.urandom(300_000)
        richieste = []

        class Gestore(http.server.BaseHTTPRequestHandler):
            def log_message(self, *a):
                pass

            def do_GET(self):
                richieste.append(self.headers.get("Range"))
                da = int((self.headers.get("Range") or "bytes=0-")[6:].rstrip("-"))
                self.send_response(206 if da else 200)
                self.send_header("Content-Length", str(len(dati) - da))
                self.end_headers()
                self.wfile.write(dati[da:])
        server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Gestore)
        threading.Thread(target=server.serve_forever, daemon=True).start()
        url = f"http://127.0.0.1:{server.server_address[1]}/pacchetto.zip"
        sha = hashlib.sha256(dati).hexdigest()
        vecchi = {k: os.environ.pop(k) for k in list(os.environ) if k.lower().endswith("_proxy")}   # il server è qui
        try:
            with tempfile.TemporaryDirectory() as d:
                file = os.path.join(d, "p.zip")
                motori._scarica(url, file, len(dati), sha)
                with open(file, "rb") as f:
                    self.assertEqual(f.read(), dati)
                # un download interrotto riprende da dove era arrivato
                os.remove(file)
                with open(file + ".part", "wb") as f:
                    f.write(dati[:100_000])
                richieste.clear()
                motori._scarica(url, file, len(dati), sha)
                self.assertEqual(richieste, ["bytes=100000-"])
                with open(file, "rb") as f:
                    self.assertEqual(f.read(), dati)
                # un file diverso da quello provato non si installa
                os.remove(file)
                with self.assertRaises(motori.ErroreMotore):
                    motori._scarica(url, file, len(dati), "0" * 64)
                self.assertFalse(os.path.exists(file))
                self.assertFalse(os.path.exists(file + ".part"))
        finally:
            os.environ.update(vecchi)
            server.shutdown()

    def test_elenco_dispositivi(self):
        testo = ("load_backend: loaded Vulkan backend\nAvailable devices:\n"
                 "  CUDA0: NVIDIA GeForce RTX 3060 (12287 MiB, 11189 MiB free)\n"
                 "  Vulkan0: AMD Radeon 780M Graphics (RADV PHOENIX) (33081 MiB, 32998 MiB free)\n")
        visti = motori.dispositivi_da_elenco(testo)
        self.assertEqual(visti, [{"id": "CUDA0", "nome": "NVIDIA GeForce RTX 3060", "totale_gb": 12.0, "libera_gb": 10.9},
                                 {"id": "Vulkan0", "nome": "AMD Radeon 780M Graphics (RADV PHOENIX)", "totale_gb": 32.3, "libera_gb": 32.2}])
        self.assertEqual(motori.dispositivi_da_elenco("Available devices:\n  (none)\n"), [])

    def test_comandi(self):
        with tempfile.TemporaryDirectory() as casa:
            os.makedirs(os.path.join(casa, "modelli"))
            os.makedirs(os.path.join(casa, "llama"))
            for nome in (motori.GGUF[M26B], motori.GGUF[E4B]):
                open(os.path.join(casa, "modelli", nome), "w").close()
            open(motori.llama_server(casa), "w").close()
            with self.assertRaises(motori.ErroreMotore):           # senza build.json llama.cpp non è installato
                motori.comando(casa, E4B, "veloce", 8011, 8192, {"motore": "llama"})
            with open(os.path.join(casa, "llama", "build.json"), "w") as f:
                f.write('{"build": "b13368", "varianti": ["vulkan"]}')
            modo = {"motore": "llama", "dispositivo": "cuda", "fili": 8, "cache_ram_mb": 512, "esperti": "cache", "cache_mb": 9318,
                    "carica": "none"}
            comando, ambiente = motori.comando(casa, M26B, "clinico", 8012, 8192, modo, "segreta")
            testo = " ".join(comando)
            for pezzo in ("--host 127.0.0.1 --port 8012", "-c 8192 -np 1", "--no-ui --no-slots --offline", "--cache-ram 512",
                          "--reasoning off --reasoning-budget 512", "-t 8", "--cpu-moe --moe-cache-mib 9318 --load-mode none",
                          "--alias medgemma-2-26b", motori.GGUF[M26B]):
                self.assertIn(pezzo, testo)
            self.assertNotIn("--moe-cache-fit", testo)             # la build fissata non ce l'ha
            # senza una misura per la cache (o con la scheda piena) restano gli esperti in RAM, senza cache
            senza, _ = motori.comando(casa, M26B, "clinico", 8012, 8192, dict(modo, cache_mb=0), "k")
            self.assertIn("--cpu-moe", senza)
            self.assertNotIn("--moe-cache-mib", senza)
            self.assertNotIn("--load-mode", senza)
            # un margine sulla scheda, un tetto al ragionamento e variabili d'ambiente chiesti dal modo
            con, ambiente2 = motori.comando(casa, E4B, "veloce", 8011, 8192,
                                            {"motore": "llama", "dispositivo": "cuda", "margine_mb": 7475, "ragionamento": 64,
                                             "ambiente": {"PROVA": 1, "LLAMA_API_KEY": None}}, "k")
            self.assertIn("--fit-target 7475", " ".join(con))
            self.assertIn("--reasoning-budget 64", " ".join(con))
            self.assertEqual((ambiente2["PROVA"], "LLAMA_API_KEY" in ambiente2), ("1", False))
            self.assertNotIn("segreta", testo)                     # la chiave sta nell'ambiente, non nella riga di comando
            self.assertEqual(ambiente["LLAMA_API_KEY"], "segreta")
            self.assertNotIn("--device", testo)                    # la scheda dedicata la sceglie llama.cpp
            sul_processore, _ = motori.comando(casa, E4B, "veloce", 8011, 8192, {"motore": "llama", "dispositivo": "cpu"}, "k")
            self.assertIn("--device none", " ".join(sul_processore))
            self.assertIn("--reasoning-budget 256", " ".join(sul_processore))
            scelta, _ = motori.comando(casa, M26B, "clinico", 8012, 8192,
                                       {"motore": "llama", "dispositivo": "vulkan", "device": "Vulkan0", "esperti": "ram"}, "k")
            self.assertIn("--device Vulkan0", " ".join(scelta))
            self.assertIn("--cpu-moe", scelta)
            # il nostro motore, come lo ha sempre lanciato il router
            comando, ambiente = motori.comando(casa, M26B, "clinico", 8012, 8192, {"motore": "colibri", "cap": 32})
            self.assertEqual(comando[1:], [os.path.join(casa, "colibri", "c", "coli"), "serve", "--model",
                                           os.path.join(casa, "modelli", M26B), "--ctx", "8192", "--port", "8012",
                                           "--model-id", M26B, "--cap", "32"])
            self.assertEqual(ambiente["GEMMA4_KV_DIR"], os.path.join(casa, "cache"))
            self.assertNotIn("GEMMA4_THINK_BUDGET", {k: v for k, v in ambiente.items() if k not in os.environ})
            _, ambiente = motori.comando(casa, E4B, "veloce", 8011, 8192, {"motore": "colibri"})
            if "GEMMA4_THINK_BUDGET" not in os.environ:
                self.assertEqual(ambiente["GEMMA4_THINK_BUDGET"], "256")
            _, ambiente = motori.comando(casa, M26B, "clinico", 8012, 8192,
                                         {"motore": "colibri", "ragionamento": 64, "ambiente": {"GEMMA4_KV_DIR": None}})
            self.assertEqual((ambiente["GEMMA4_THINK_BUDGET"], "GEMMA4_KV_DIR" in ambiente), ("64", False))
        self.assertNotEqual(motori.nuova_chiave(), motori.nuova_chiave())


if __name__ == "__main__":
    unittest.main(verbosity=1)
