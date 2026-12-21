#!/usr/bin/env python3
"""Le prove di hardware.py: le funzioni che interpretano ciò che il sistema risponde, con le
risposte di PC diversi, e una scansione vera di questo PC (qualunque sia: Windows, macOS, Linux).

    python3 pacchetto/prove/prova_hardware.py
"""
import importlib.util
import json
import os
import struct
import unittest

QUI = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("hardware", os.path.join(QUI, "..", "hardware.py"))
hardware = importlib.util.module_from_spec(spec)
spec.loader.exec_module(hardware)
GB = 2**30

CPUINFO_I5 = """processor\t: 0
vendor_id\t: GenuineIntel
model\t\t: 142
model name\t: Intel(R) Core(TM) i5-8250U CPU @ 1.60GHz
physical id\t: 0
core id\t\t: 0
flags\t\t: fpu sse2 avx avx2 fma bmi2
processor\t: 1
model\t\t: 142
model name\t: Intel(R) Core(TM) i5-8250U CPU @ 1.60GHz
physical id\t: 0
core id\t\t: 1
processor\t: 2
model name\t: Intel(R) Core(TM) i5-8250U CPU @ 1.60GHz
physical id\t: 0
core id\t\t: 0
processor\t: 3
model name\t: Intel(R) Core(TM) i5-8250U CPU @ 1.60GHz
physical id\t: 0
core id\t\t: 1
"""
CPUINFO_ARM = """processor\t: 0
Features\t: fp asimd aes asimddp i8mm
processor\t: 1
Features\t: fp asimd aes asimddp i8mm
Hardware\t: Qualcomm Technologies, Inc X1E80100
"""


def voce_core(classe, maschera, smt=True):
    """Una voce RelationProcessorCore di GetLogicalProcessorInformationEx, con un gruppo."""
    corpo = struct.pack("<BB20xH", 1 if smt else 0, classe, 1) + struct.pack("<QH6x", maschera, 0)
    return struct.pack("<II", 0, 8 + len(corpo)) + corpo


class Processore(unittest.TestCase):
    def test_cpuinfo_x86(self):
        p = hardware.processore_da_cpuinfo(CPUINFO_I5)
        self.assertEqual(p["nome"], "Intel(R) Core(TM) i5-8250U CPU @ 1.60GHz")   # non il numero di modello
        self.assertEqual((p["fili"], p["core"]), (4, 2))
        self.assertIn("avx2", p["istruzioni"])
        self.assertNotIn("avx512f", p["istruzioni"])

    def test_cpuinfo_arm(self):
        p = hardware.processore_da_cpuinfo(CPUINFO_ARM)
        self.assertEqual(p["nome"], "Qualcomm Technologies, Inc X1E80100")
        self.assertEqual(p["istruzioni"], ["dotprod", "i8mm"])

    def test_cpuinfo_vuoto(self):
        self.assertEqual(hardware.processore_da_cpuinfo("")["nome"], None)

    def test_core_veloci_e_lenti(self):
        # un Core i7-13700H: 6 core P a 5,0 GHz e 8 core E a 3,7
        ibrido = {("0", str(i)): 5000000 for i in range(6)}
        ibrido.update({("0", str(i)): 3700000 for i in range(6, 14)})
        self.assertEqual(hardware.core_veloci_da_frequenze(ibrido), (6, 8))
        # un Ryzen: i core "preferiti" salgono di qualche punto percentuale, ma sono lo stesso core
        ryzen = {("0", str(i)): 4500000 + 50000 * (i % 3) for i in range(8)}
        self.assertEqual(hardware.core_veloci_da_frequenze(ryzen), (8, 0))
        self.assertEqual(hardware.core_veloci_da_frequenze({}), (None, None))

    def test_core_da_windows_ibrido(self):
        tampone = b"".join(voce_core(1, 0b11 << (2 * i)) for i in range(6))            # 6 P con due fili
        tampone += b"".join(voce_core(0, 1 << (12 + i), smt=False) for i in range(8))   # 8 E con uno
        self.assertEqual(hardware.core_da_windows(tampone),
                         {"core": 14, "fili": 20, "core_veloci": 6, "core_lenti": 8})

    def test_core_da_windows_uniforme(self):
        tampone = b"".join(voce_core(0, 0b11 << (2 * i)) for i in range(8))   # un 5800X3D
        self.assertEqual(hardware.core_da_windows(tampone),
                         {"core": 8, "fili": 16, "core_veloci": 8, "core_lenti": 0})

    def test_core_da_windows_rotto(self):
        self.assertEqual(hardware.core_da_windows(b""), {})
        self.assertEqual(hardware.core_da_windows(b"\x00" * 7), {})
        self.assertEqual(hardware.core_da_windows(struct.pack("<II", 0, 4000) + b"\x00" * 40), {})   # misura falsa

    def test_sysctl_apple(self):
        testo = ("machdep.cpu.brand_string: Apple M5 Pro\nhw.physicalcpu: 18\nhw.logicalcpu: 18\n"
                 "hw.perflevel0.physicalcpu: 12\nhw.optional.avx2_0: \nhw.optional.arm.FEAT_DotProd: 1\n"
                 "hw.optional.arm.FEAT_I8MM: 1\n")
        p = hardware.processore_da_sysctl(testo)
        self.assertEqual((p["nome"], p["core"], p["core_veloci"], p["core_lenti"]), ("Apple M5 Pro", 18, 12, 6))
        self.assertEqual(p["istruzioni"], ["dotprod", "i8mm"])


class Memoria(unittest.TestCase):
    def test_meminfo(self):
        m = hardware.memoria_da_meminfo("MemTotal:       16314596 kB\nMemFree: 1 kB\nMemAvailable:   12000000 kB\n")
        self.assertEqual(m, {"totale_gb": 15.6, "libera_gb": 11.4})
        self.assertEqual(hardware.memoria_da_meminfo(""), {"totale_gb": None, "libera_gb": None})

    def test_vm_stat(self):
        vm = ("Mach Virtual Memory Statistics: (page size of 16384 bytes)\nPages free:        100000.\n"
              "Pages inactive:    200000.\nPages speculative: 0.\n")
        m = hardware.memoria_da_vm_stat(str(48 * GB), vm)
        self.assertEqual(m["totale_gb"], 48.0)
        self.assertEqual(m["libera_gb"], round(300000 * 16384 / GB, 1))

    def test_moduli_e_canali(self):
        due = hardware.moduli_da_windows([{"byte": str(8 * GB), "mhz": 3200, "mhz_max": 3200, "tipo": 26, "posto": "DIMM 1"},
                                          {"byte": str(8 * GB), "mhz": 3200, "mhz_max": 3200, "tipo": 26, "posto": "DIMM 2"}])
        self.assertEqual(due[0], {"gb": 8, "mhz": 3200, "tipo": "DDR4", "posto": "DIMM 1"})
        self.assertEqual(hardware.canali(due), "doppio")
        uno = hardware.moduli_da_windows([{"byte": str(16 * GB), "mhz": 0, "mhz_max": 4800, "tipo": 34, "posto": ""}])
        self.assertEqual((uno[0]["mhz"], uno[0]["tipo"], hardware.canali(uno)), (4800, "DDR5", "singolo"))
        # moduli da 3600 MHz che lavorano a 2400 (il profilo XMP spento nel BIOS): si ricorda cosa reggono
        lenti = hardware.moduli_da_windows([{"byte": str(16 * GB), "mhz": 2400, "mhz_max": 3600, "tipo": 26, "posto": "DIMM 0"}] * 4)
        self.assertEqual((lenti[0]["mhz"], lenti[0]["mhz_max"], len(lenti)), (2400, 3600, 4))
        self.assertNotIn("mhz_max", due[0])          # alla loro velocità: niente da dire
        # una risposta vuota o strana non è un modulo
        self.assertEqual(hardware.moduli_da_windows([{"byte": "", "tipo": None}, {"byte": "x"}]), [])
        self.assertEqual(hardware.canali([]), None)

    def test_banda_misurata(self):
        banda = hardware.misura_banda(secondi=0.3, fili=2, mb=32)
        self.assertTrue(banda is None or banda > 0.5)   # None solo con pochissima RAM libera


class Schede(unittest.TestCase):
    def test_tipo_dal_nome(self):
        casi = [("NVIDIA GeForce GTX 1650", "nvidia", 4.0, "dedicata"),
                ("NVIDIA GeForce MX150", "nvidia", 2.0, "dedicata"),
                ("Intel(R) UHD Graphics 620", "intel", 0.1, "integrata"),
                ("Intel(R) Iris(R) Xe Graphics", "intel", 0.1, "integrata"),
                ("Intel(R) Arc(TM) Graphics", "intel", 0.1, "integrata"),        # quella dei Core Ultra
                ("Intel(R) Arc(TM) 140V GPU (16GB)", "intel", 0.1, "integrata"),
                ("Intel(R) Arc(TM) A380 Graphics", "intel", 6.0, "dedicata"),
                ("Intel(R) Arc(TM) B580 Graphics", "intel", 12.0, "dedicata"),
                ("AMD Radeon(TM) Graphics", "amd", 0.5, "integrata"),
                ("AMD Radeon(TM) 780M", "amd", 4.0, "integrata"),               # 4 GB dati dal BIOS: resta integrata
                ("AMD Radeon(TM) 8060S Graphics", "amd", 16.0, "integrata"),
                ("AMD Radeon(TM) Vega 8 Graphics", "amd", 2.0, "integrata"),
                ("AMD Radeon RX 6600", "amd", 8.0, "dedicata"),
                ("AMD Radeon RX 7600M XT", "amd", 8.0, "dedicata"),
                ("Radeon RX 580 Series", "amd", 8.0, "dedicata"),
                ("Qualcomm(R) Adreno(TM) X1-85 GPU", "qualcomm", 0.0, "integrata"),
                ("Microsoft Basic Render Driver", "microsoft", 0.0, "software"),
                ("Microsoft Remote Display Adapter", "altra", 0.0, "software"),
                ("Scheda sconosciuta", "altra", 8.0, "dedicata"),
                ("Scheda sconosciuta", "altra", 0.5, "integrata")]
        for nome, marca, gb, atteso in casi:
            self.assertEqual(hardware.tipo_scheda(nome, marca, gb), atteso, nome)

    def test_dxgi_fisso_con_nvidia(self):
        adattatori = [{"nome": "NVIDIA GeForce RTX 3060", "marca_id": 0x10DE, "scheda_id": 0x2504, "dedicata": 12 * GB,
                       "condivisa": 32 * GB, "software": False, "driver": "32.0.15.6636", "luid": "a"},
                      {"nome": "Microsoft Basic Render Driver", "marca_id": 0x1414, "scheda_id": 0x8C, "dedicata": 0,
                       "condivisa": 32 * GB, "software": True, "driver": None, "luid": "b"}]
        registro = [{"nome": "NVIDIA GeForce RTX 3060", "id": r"PCI\VEN_10DE&DEV_2504&SUBSYS_1", "byte": 12 * GB,
                     "driver": "32.0.15.6636", "data": "11-4-2025"}]
        schede = hardware.schede_da_dxgi(adattatori, registro)
        self.assertEqual(len(schede), 1)   # quella di Microsoft è un programma, non una scheda
        s = schede[0]
        self.assertEqual((s["marca"], s["tipo"], s["memoria_gb"], s["condivisa_gb"]), ("nvidia", "dedicata", 12.0, 32.0))
        self.assertEqual((s["driver"], s["driver_data"], s["id"]), ("32.0.15.6636", "2025-11-04", "10de:2504"))

    def test_dxgi_portatile_due_schede(self):
        adattatori = [{"nome": "Intel(R) UHD Graphics 620", "marca_id": 0x8086, "scheda_id": 0x5917, "dedicata": 128 * 2**20,
                       "condivisa": 4 * GB, "software": False, "driver": "31.0.101.2111", "luid": "a"},
                      {"nome": "NVIDIA GeForce MX150", "marca_id": 0x10DE, "scheda_id": 0x1D10, "dedicata": 2 * GB,
                       "condivisa": 4 * GB, "software": False, "driver": "27.21.14.5671", "luid": "b"},
                      {"nome": "NVIDIA GeForce MX150", "marca_id": 0x10DE, "scheda_id": 0x1D10, "dedicata": 2 * GB,
                       "condivisa": 4 * GB, "software": False, "driver": "27.21.14.5671", "luid": "b"}]   # elencata due volte
        schede = hardware.schede_da_dxgi(adattatori)
        self.assertEqual([(s["tipo"], s["memoria_gb"]) for s in schede], [("integrata", 0.1), ("dedicata", 2.0)])
        self.assertEqual(hardware.migliore_scheda({"schede": schede})["nome"], "NVIDIA GeForce MX150")

    def test_dxgi_la_stessa_scheda_due_volte(self):
        # com'è arrivata da un PC vero: due voci uguali con identificativi diversi, e nvidia-smi ne vede una
        voce = {"nome": "NVIDIA GeForce RTX 4080", "marca_id": 0x10DE, "scheda_id": 0x2704, "dedicata": 16862150656,
                "condivisa": 34 * GB, "software": False, "driver": "32.0.16.1088"}
        schede = hardware.schede_da_dxgi([dict(voce, luid="a"), dict(voce, luid="b")])
        self.assertEqual(len(schede), 1)
        unite = hardware.unisci_nvidia(schede, hardware.schede_da_nvidia_smi("NVIDIA GeForce RTX 4080, 16376, 14643, 610.88\n"))
        self.assertEqual([(s["memoria_gb"], s["libera_gb"], s["driver_nvidia"]) for s in unite], [(15.7, 14.3, "610.88")])
        # due schede davvero uguali: nvidia-smi ne elenca due, e la seconda si aggiunge
        due = hardware.unisci_nvidia(hardware.schede_da_dxgi([dict(voce, luid="a"), dict(voce, luid="b")]),
                                     hardware.schede_da_nvidia_smi("NVIDIA GeForce RTX 4080, 16376, 14643, 610.88\n" * 2))
        self.assertEqual(len(due), 2)
        # due schede diverse restano due
        altra = dict(voce, nome="NVIDIA GeForce GTX 1650", scheda_id=0x1F82, dedicata=4 * GB, luid="c")
        self.assertEqual(len(hardware.schede_da_dxgi([dict(voce, luid="a"), altra])), 2)

    def test_registro_senza_dxgi(self):
        registro = [{"nome": "AMD Radeon RX 6600", "id": r"pci\ven_1002&dev_73ff", "byte": 8 * GB, "driver": "31.0.24033.1003",
                     "data": "3-1-2026"},
                    {"nome": "Microsoft Basic Display Adapter", "id": r"ROOT\BasicDisplay", "byte": None, "driver": None, "data": None}]
        schede = hardware.schede_da_registro(registro)
        self.assertEqual(len(schede), 1)
        self.assertEqual((schede[0]["tipo"], schede[0]["memoria_gb"], schede[0]["driver_data"], schede[0]["fonte"]),
                         ("dedicata", 8.0, "2026-03-01", "registro"))

    def test_data_driver(self):
        self.assertEqual(hardware.data_driver("10-1-2025"), "2025-10-01")
        self.assertEqual(hardware.data_driver("ieri"), None)
        self.assertEqual(hardware.data_driver(None), None)

    def test_nvidia_smi(self):
        testo = "NVIDIA GeForce RTX 3060, 12288, 11011, 566.36\nNVIDIA GeForce GTX 1650, 4096, [N/A], 472.12\nrumore\n"
        da_smi = hardware.schede_da_nvidia_smi(testo)
        self.assertEqual([(s["memoria_gb"], s["libera_gb"], s["driver_nvidia"]) for s in da_smi],
                         [(12.0, 10.8, "566.36"), (4.0, None, "472.12")])
        # sulla scheda già trovata da DXGI arrivano memoria libera e versione del driver di NVIDIA
        trovate = hardware.schede_da_dxgi([{"nome": "NVIDIA GeForce RTX 3060", "marca_id": 0x10DE, "scheda_id": 0x2504,
                                            "dedicata": 12 * GB, "condivisa": 0, "software": False, "driver": "32.0.15.6636", "luid": "a"}])
        unite = hardware.unisci_nvidia(trovate, hardware.schede_da_nvidia_smi(testo.splitlines()[0]))
        self.assertEqual(len(unite), 1)
        self.assertEqual((unite[0]["libera_gb"], unite[0]["driver_nvidia"], unite[0]["fonte"]), (10.8, "566.36", "dxgi"))
        # una scheda che vede solo nvidia-smi (Linux) si aggiunge
        self.assertEqual(len(hardware.unisci_nvidia([], hardware.schede_da_nvidia_smi(testo))), 2)
        self.assertEqual(hardware.schede_da_nvidia_smi(""), [])

    def test_sysfs(self):
        voci = [{"marca_id": 0x1002, "scheda_id": 0x73FF, "driver": "amdgpu", "vram": 8 * GB, "nome": "Navi 23 [Radeon RX 6600]"},
                {"marca_id": 0x8086, "scheda_id": 0x9A49, "driver": "i915", "vram": None, "nome": None},
                {"marca_id": 0x1AF4, "scheda_id": 0x1050, "driver": "virtio-pci", "vram": None, "nome": "Virtio GPU"}]
        schede = hardware.schede_da_sysfs(voci)
        self.assertEqual([(s["marca"], s["tipo"], s["memoria_gb"]) for s in schede],
                         [("amd", "dedicata", 8.0), ("intel", "integrata", None)])

    def test_mac(self):
        apple = json.dumps({"SPDisplaysDataType": [{"sppci_model": "Apple M5 Pro", "spdisplays_vendor": "sppci_vendor_Apple"}]})
        s = hardware.schede_da_system_profiler(apple, 48.0, "arm64")[0]
        self.assertEqual((s["marca"], s["tipo"], s["condivisa_gb"], s["unificata"]), ("apple", "integrata", 48.0, True))
        intel = json.dumps({"SPDisplaysDataType": [{"sppci_model": "AMD Radeon Pro 5500M", "spdisplays_vram": "8 GB"}]})
        s = hardware.schede_da_system_profiler(intel, 32.0, "x86_64")[0]
        self.assertEqual((s["marca"], s["memoria_gb"]), ("amd", 8.0))
        # senza risposta, un Mac con Apple Silicon ha comunque la sua scheda
        self.assertEqual(hardware.schede_da_system_profiler("", 16.0, "arm64")[0]["unificata"], True)
        self.assertEqual(hardware.schede_da_system_profiler("non json", 16.0, "x86_64"), [])


class DiscoEAltro(unittest.TestCase):
    def test_tipo_disco(self):
        self.assertEqual(hardware.tipo_disco("nvme", False), "nvme")
        self.assertEqual(hardware.tipo_disco("sata", False), "ssd")
        self.assertEqual(hardware.tipo_disco("sata", True), "hdd")
        self.assertEqual(hardware.tipo_disco("usb", False), "usb")
        self.assertEqual(hardware.tipo_disco(None, None), None)
        self.assertEqual(hardware.tipo_disco("virtuale", None), None)

    def test_diskutil(self):
        testo = "   Protocol:                  Apple Fabric\n   Solid State:               Yes\n"
        self.assertEqual(hardware.tipo_disco(*hardware.disco_da_diskutil(testo)), "nvme")
        testo = "   Protocol:                  SATA\n   Solid State:               No\n"
        self.assertEqual(hardware.tipo_disco(*hardware.disco_da_diskutil(testo)), "hdd")
        self.assertEqual(hardware.disco_da_diskutil(""), (None, None))

    def test_pmset(self):
        testo = "Now drawing from 'Battery Power'\n -InternalBattery-0 (id=1)\t83%; discharging\n"
        self.assertEqual(hardware.alimentazione_da_pmset(testo), {"batteria": True, "a_batteria": True})
        self.assertEqual(hardware.alimentazione_da_pmset("Now drawing from 'AC Power'\n"), {"batteria": False, "a_batteria": False})

    def test_npu(self):
        nomi = ["Microsoft Hyper-V Input", "Intel(R) AI Boost", "NPU Compute Accelerator Device", "Intel(R) AI Boost",
                "Qualcomm(R) Hexagon(TM) NPU", "HID-compliant input device", "", None]
        self.assertEqual(hardware.npu_vere(nomi), ["Intel(R) AI Boost", "NPU Compute Accelerator Device", "Qualcomm(R) Hexagon(TM) NPU"])
        self.assertEqual(hardware.npu_vere(None), [])

    def test_arch(self):
        self.assertEqual([hardware.arch_normale(a) for a in ("AMD64", "x86_64", "ARM64", "aarch64", "riscv64")],
                         ["x86_64", "x86_64", "arm64", "arm64", "riscv64"])


class QuestoPC(unittest.TestCase):
    """La scansione vera: su qualunque PC deve finire senza errori e con le voci al loro posto."""

    @classmethod
    def setUpClass(cls):
        cls.hw = hardware.rileva(os.path.expanduser("~"))

    def test_forma(self):
        hw = self.hw
        self.assertEqual(hw["versione"], hardware.VERSIONE)
        self.assertIn(hw["sistema"]["nome"], ("Windows", "macOS", "Linux"))
        self.assertIn(hw["sistema"]["arch"], ("x86_64", "arm64"))
        self.assertTrue(hw["processore"]["nome"], "il nome del processore")
        self.assertGreaterEqual(hw["processore"]["fili"], 1)
        self.assertGreaterEqual(hw["processore"]["core"], 1)
        self.assertEqual(hw["processore"]["core_veloci"] + hw["processore"]["core_lenti"], hw["processore"]["core"])
        self.assertGreater(hw["memoria"]["totale_gb"], 0.5)
        self.assertGreater(hw["memoria"]["libera_gb"], 0)
        self.assertLessEqual(hw["memoria"]["libera_gb"], hw["memoria"]["totale_gb"] + 0.1)
        self.assertGreater(hw["disco"]["libero_gb"], 0)
        self.assertIsInstance(hw["schede"], list)
        for s in hw["schede"]:
            self.assertIn(s["tipo"], ("dedicata", "integrata"))
            self.assertTrue(s["nome"])
        self.assertIsInstance(hw["npu"], list)
        self.assertEqual(hw["note"], [], "nessuna sonda deve fallire")
        json.dumps(hw)   # si può salvare

    def test_impronta(self):
        hw = self.hw
        self.assertEqual(hw["impronta"], hardware.impronta(hw))
        altro = json.loads(json.dumps(hw))
        altro["memoria"]["libera_gb"] = 0.1          # la RAM libera cambia sempre: l'impronta no
        self.assertEqual(hardware.impronta(altro), hw["impronta"])
        altro["schede"] = altro["schede"] + [{"nome": "NVIDIA GeForce RTX 4060", "memoria_gb": 8.0, "driver": "1"}]
        self.assertNotEqual(hardware.impronta(altro), hw["impronta"])   # una scheda in più: il piano va rifatto

    def test_rapporto(self):
        testo = hardware.rapporto(self.hw)
        self.assertIn("Processore", testo)
        self.assertIn("RAM", testo)
        print("\n" + testo)

    def test_rapporto_di_un_pc_con_tutto(self):
        hw = {"sistema": {"nome": "Windows", "windows": 11, "versione": "10.0.26100", "arch": "x86_64"},
              "processore": {"nome": "Intel Core i7-13700H", "core": 14, "fili": 20, "core_veloci": 6, "core_lenti": 8, "istruzioni": ["avx2"]},
              "memoria": {"totale_gb": 15.8, "libera_gb": 9.0, "banda_gb_s": 21.5, "canali": "singolo",
                          "moduli": [{"gb": 16, "mhz": 4800, "tipo": "DDR5", "posto": None}]},
              "schede": [{"nome": "Intel(R) Iris(R) Xe Graphics", "tipo": "integrata", "condivisa_gb": 7.9, "driver": "31.0.101.5186"},
                         {"nome": "NVIDIA GeForce RTX 4050 Laptop GPU", "tipo": "dedicata", "memoria_gb": 6.0, "libera_gb": 5.8,
                          "driver": "32.0.15.6636", "driver_nvidia": "566.36", "driver_data": "2025-11-04"}],
              "npu": ["Intel(R) AI Boost"], "disco": {"cartella": "C:\\Users\\medico\\medagent", "libero_gb": 210.0, "tipo": "nvme"},
              "alimentazione": {"batteria": True, "a_batteria": True}, "note": ["una nota"]}
        testo = hardware.rapporto(hw)
        lento = dict(hw, memoria=dict(hw["memoria"], moduli=[{"gb": 16, "mhz": 2400, "mhz_max": 3600, "tipo": "DDR4", "posto": None}] * 2,
                                      canali="doppio"))
        self.assertIn("2 moduli DDR4 a 2400 MHz, ne reggono 3600 (canale doppio)", hardware.rapporto(lento))
        for pezzo in ("Windows 11", "6 core veloci e 8 lenti", "canale singolo: metà", "21,5 GB/s", "usa la RAM del PC (fino a 7,9 GB)",
                      "6 GB sue, 5,8 GB libere ora; driver 566.36 del 2025-11-04", "Intel(R) AI Boost", "SSD NVMe", "a batteria", "una nota"):
            self.assertIn(pezzo, testo)


if __name__ == "__main__":
    unittest.main(verbosity=1)
