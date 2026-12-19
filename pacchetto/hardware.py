#!/usr/bin/env python3
"""hardware.py: com'è fatto questo PC, per decidere come farci girare i modelli.

    hardware.py [--casa DIR] [--misura] [--json]

Legge il processore (istruzioni, core veloci e lenti), la RAM (totale, libera, moduli), le schede
video (dedicate e integrate, con la loro memoria e il driver), le NPU, il disco della cartella dei
modelli e l'alimentazione. Con --misura prova anche, per un paio di secondi, quanto in fretta si
legge la RAM: è ciò che limita la scrittura di un modello sul processore. Non modifica niente, non
usa la rete, non chiede diritti di amministratore, non legge nomi, numeri di serie o file.

Ogni lettura è in due parti: una sonda, che interroga il sistema, e una funzione pura che ne
interpreta l'uscita (quelle delle prove, con le uscite di PC diversi). Una sonda che non riesce
non ferma le altre: la sua voce resta vuota e il motivo va nelle note. Le schede video di Windows
si leggono in un processo a parte, perché un driver guasto non porti giù chi chiede.
Solo libreria standard di Python; su Windows anche hardware.ps1, accanto a questo file.
"""
import argparse
import ctypes
import hashlib
import json
import os
import platform
import re
import shutil
import struct
import subprocess
import sys
import threading
import time

VERSIONE = 1
GB = 2**30
QUI = os.path.dirname(os.path.abspath(__file__))
MARCHE = {0x10DE: "nvidia", 0x1002: "amd", 0x1022: "amd", 0x8086: "intel", 0x5143: "qualcomm",
          0x4D4F4351: "qualcomm", 0x106B: "apple", 0x1414: "microsoft"}
TIPI_RAM = {20: "DDR", 21: "DDR2", 24: "DDR3", 26: "DDR4", 27: "LPDDR", 28: "LPDDR2", 29: "LPDDR3",
            30: "LPDDR4", 34: "DDR5", 35: "LPDDR5"}
# I bus di Windows (STORAGE_BUS_TYPE) che dicono com'è collegato un disco
BUS_DISCO = {3: "ata", 7: "usb", 8: "raid", 10: "sas", 11: "sata", 12: "sd", 13: "sd", 14: "virtuale",
             15: "virtuale", 16: "spazi", 17: "nvme"}


def _esegui(comando, attesa=20, ingresso=None):
    """L'uscita di un comando, come testo; vuota se il comando manca, fallisce o non finisce."""
    opzioni = {"creationflags": 0x08000000} if os.name == "nt" else {}   # nessuna finestra
    try:
        r = subprocess.run(comando, input=ingresso, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                           stdin=subprocess.DEVNULL if ingresso is None else None, timeout=attesa, **opzioni)
    except (OSError, subprocess.SubprocessError):
        return ""
    return r.stdout.decode("utf-8", "replace") if r.returncode == 0 else ""


def _leggi(percorso):
    try:
        with open(percorso, encoding="utf-8", errors="replace") as f:
            return f.read()
    except OSError:
        return ""


def _gb(byte):
    return round(byte / GB, 1) if byte else None


# ---------------------------------------------------------------- sistema

def arch_normale(macchina):
    m = (macchina or "").lower()
    if m in ("amd64", "x86_64", "x64"):
        return "x86_64"
    if m in ("arm64", "aarch64"):
        return "arm64"
    return m


def sistema():
    nome = {"Windows": "Windows", "Darwin": "macOS", "Linux": "Linux"}.get(platform.system(), platform.system())
    d = {"nome": nome, "versione": platform.release(), "arch": arch_normale(platform.machine())}
    if nome == "Windows":
        d["versione"] = platform.version()
        try:
            d["windows"] = 11 if int(platform.version().split(".")[2]) >= 22000 else 10
        except (IndexError, ValueError):
            pass
        nativa = _arch_nativa_windows()
        if nativa and nativa != d["arch"]:
            d["arch"], d["emulato"] = nativa, True   # un Python x64 su un Windows ARM
    elif nome == "macOS":
        d["versione"] = platform.mac_ver()[0]
        if d["arch"] == "x86_64" and _esegui(["sysctl", "-n", "sysctl.proc_translated"]).strip() == "1":
            d["arch"], d["emulato"] = "arm64", True   # un Python Intel sotto Rosetta
    elif nome == "Linux":
        d["wsl"] = "microsoft" in platform.release().lower()
    return d


def _arch_nativa_windows():
    try:
        k = ctypes.WinDLL("kernel32")
        k.GetCurrentProcess.restype = ctypes.c_void_p
        processo, nativa = ctypes.c_ushort(0), ctypes.c_ushort(0)
        k.IsWow64Process2.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_ushort), ctypes.POINTER(ctypes.c_ushort)]
        if k.IsWow64Process2(k.GetCurrentProcess(), ctypes.byref(processo), ctypes.byref(nativa)):
            return {0x8664: "x86_64", 0xAA64: "arm64"}.get(nativa.value)
    except (OSError, AttributeError):
        pass
    return None


# ---------------------------------------------------------------- processore

def processore_da_cpuinfo(testo):
    """Nome, istruzioni e conteggi da /proc/cpuinfo (Linux, x86 e ARM)."""
    nomi, bandiere, fili, core = {}, set(), 0, set()
    pacco = "0"
    for riga in (testo or "").splitlines():
        chiave, _, valore = riga.partition(":")
        chiave, valore = chiave.strip().lower(), valore.strip()
        if chiave == "processor":
            fili += 1
        elif chiave in ("model name", "hardware", "model") and not valore.isdigit():
            nomi.setdefault(chiave, valore)
        elif chiave in ("flags", "features") and not bandiere:
            bandiere = set(valore.split())
        elif chiave == "physical id":
            pacco = valore
        elif chiave == "core id":
            core.add((pacco, valore))
    noti = (("avx2", "avx2"), ("fma", "fma"), ("avx512f", "avx512f"), ("avx_vnni", "avx_vnni"),
            ("avx512_vnni", "avx512_vnni"), ("asimddp", "dotprod"), ("i8mm", "i8mm"), ("sve", "sve"))
    nome = nomi.get("model name") or nomi.get("hardware") or nomi.get("model")
    return {"nome": nome, "istruzioni": [n for b, n in noti if b in bandiere], "fili": fili or None,
            "core": len(core) or None}


def core_veloci_da_frequenze(frequenze):
    """Da {core fisico: frequenza massima}, (veloci, lenti): i core E di Intel e i "c" di AMD
    arrivano ben sotto i P; pochi punti percentuali di differenza sono lo stesso tipo di core."""
    valori = list(frequenze.values())
    if not valori or not max(valori):
        return None, None
    soglia = 0.85 * max(valori)
    veloci = sum(1 for v in valori if v >= soglia)
    return veloci, len(valori) - veloci


def core_da_windows(tampone):
    """Dal buffer di GetLogicalProcessorInformationEx(RelationProcessorCore): core fisici, fili,
    e quanti core sono della classe più veloce (EfficiencyClass più alta: i P di un Intel ibrido)."""
    classi, fili, i = [], 0, 0
    while i + 8 <= len(tampone):
        relazione, misura = struct.unpack_from("<II", tampone, i)
        if misura < 8 or i + misura > len(tampone):
            break
        if relazione == 0 and misura >= 48:
            classi.append(tampone[i + 9])
            gruppi = struct.unpack_from("<H", tampone, i + 30)[0] or 1
            for g in range(gruppi):
                if i + 32 + 16 * g + 8 <= i + misura:
                    fili += bin(struct.unpack_from("<Q", tampone, i + 32 + 16 * g)[0]).count("1")
        i += misura
    if not classi:
        return {}
    veloci = sum(1 for c in classi if c == max(classi))
    return {"core": len(classi), "fili": fili or None, "core_veloci": veloci, "core_lenti": len(classi) - veloci}


def _processore_windows():
    d = {"nome": None, "istruzioni": []}
    try:
        import winreg
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, r"HARDWARE\DESCRIPTION\System\CentralProcessor\0") as chiave:
            d["nome"] = winreg.QueryValueEx(chiave, "ProcessorNameString")[0].strip()
    except (OSError, ImportError):
        pass
    try:
        k = ctypes.WinDLL("kernel32")
        k.IsProcessorFeaturePresent.argtypes = [ctypes.c_uint]
        # PF_AVX2 40, PF_AVX512F 41, PF_ARM_V82_DP (prodotto scalare int8) 43, PF_ARM_SVE 46
        d["istruzioni"] = [n for n, c in (("avx2", 40), ("avx512f", 41), ("dotprod", 43), ("sve", 46))
                           if k.IsProcessorFeaturePresent(c)]
        lungo = ctypes.c_ulong(0)
        k.GetLogicalProcessorInformationEx(0, None, ctypes.byref(lungo))
        tampone = (ctypes.c_ubyte * lungo.value)()
        if lungo.value and k.GetLogicalProcessorInformationEx(0, tampone, ctypes.byref(lungo)):
            d.update(core_da_windows(bytes(tampone)[:lungo.value]))
    except (OSError, AttributeError):
        pass
    d.setdefault("fili", os.cpu_count())
    return d


def _processore_linux():
    d = processore_da_cpuinfo(_leggi("/proc/cpuinfo"))
    d["fili"] = d["fili"] or os.cpu_count()
    # un core fisico = (pacchetto, core); la sua frequenza massima dice se è veloce o lento
    frequenze, base = {}, "/sys/devices/system/cpu"
    try:
        nomi = [n for n in os.listdir(base) if re.fullmatch(r"cpu\d+", n)]
    except OSError:
        nomi = []
    for n in nomi:
        chiave = (_leggi(f"{base}/{n}/topology/physical_package_id").strip(), _leggi(f"{base}/{n}/topology/core_id").strip())
        valore = _leggi(f"{base}/{n}/cpu_capacity").strip() or _leggi(f"{base}/{n}/cpufreq/cpuinfo_max_freq").strip()
        if chiave[1] and valore.isdigit():
            frequenze[chiave] = max(frequenze.get(chiave, 0), int(valore))
    if frequenze:
        d["core"] = d["core"] or len(frequenze)
        d["core_veloci"], d["core_lenti"] = core_veloci_da_frequenze(frequenze)
    return d


def processore_da_sysctl(testo):
    """Da `sysctl` con le voci chieste da _processore_macos, una per riga come nome: valore."""
    v = {}
    for riga in (testo or "").splitlines():
        chiave, _, valore = riga.partition(":")
        v[chiave.strip()] = valore.strip()

    def numero(chiave):
        return int(v[chiave]) if v.get(chiave, "").isdigit() else None
    d = {"nome": v.get("machdep.cpu.brand_string") or None, "core": numero("hw.physicalcpu"),
         "fili": numero("hw.logicalcpu"), "istruzioni": []}
    for chiave, nome in (("hw.optional.avx2_0", "avx2"), ("hw.optional.avx512f", "avx512f"),
                         ("hw.optional.arm.FEAT_DotProd", "dotprod"), ("hw.optional.arm.FEAT_I8MM", "i8mm")):
        if v.get(chiave) == "1":
            d["istruzioni"].append(nome)
    veloci = numero("hw.perflevel0.physicalcpu")
    if veloci and d["core"]:
        d["core_veloci"], d["core_lenti"] = veloci, d["core"] - veloci
    return d


def _processore_macos():
    voci = ["machdep.cpu.brand_string", "hw.physicalcpu", "hw.logicalcpu", "hw.perflevel0.physicalcpu",
            "hw.optional.avx2_0", "hw.optional.avx512f", "hw.optional.arm.FEAT_DotProd", "hw.optional.arm.FEAT_I8MM"]
    # una voce che manca fa fallire tutto il comando: una alla volta
    return processore_da_sysctl("\n".join(f"{v}: {_esegui(['sysctl', '-n', v]).strip()}" for v in voci))


def processore():
    d = {"Windows": _processore_windows, "Darwin": _processore_macos}.get(platform.system(), _processore_linux)()
    d["arch"] = arch_normale(platform.machine())
    if not d.get("core"):
        d["core"] = d.get("fili")
    if d.get("core_veloci") is None:
        d["core_veloci"], d["core_lenti"] = d.get("core"), 0
    return d


# ---------------------------------------------------------------- memoria

def memoria_da_meminfo(testo):
    v = {}
    for chiave in ("MemTotal", "MemAvailable"):
        m = re.search(rf"^{chiave}:\s+(\d+)\s+kB", testo or "", re.M)
        v[chiave] = int(m.group(1)) * 1024 if m else None
    return {"totale_gb": _gb(v["MemTotal"]), "libera_gb": _gb(v["MemAvailable"])}


def memoria_da_vm_stat(memsize, vm_stat):
    """macOS: hw.memsize e, da vm_stat, le pagine che il sistema può dare senza comprimere."""
    pagina = re.search(r"page size of (\d+) bytes", vm_stat or "")
    pagina = int(pagina.group(1)) if pagina else 4096
    libere = 0
    for nome in ("Pages free", "Pages inactive", "Pages speculative", "Pages purgeable"):
        m = re.search(rf"^{nome}:\s+(\d+)", vm_stat or "", re.M)
        libere += int(m.group(1)) if m else 0
    totale = int(memsize) if str(memsize or "").strip().isdigit() else None
    return {"totale_gb": _gb(totale), "libera_gb": _gb(libere * pagina) if vm_stat else None}


def moduli_da_windows(voci):
    """I moduli di RAM da Win32_PhysicalMemory (hardware.ps1), e quanti canali fanno pensare."""
    moduli = []
    for v in voci or []:
        try:
            byte = int(v.get("byte") or 0)
        except (TypeError, ValueError):
            byte = 0
        if byte:
            modulo = {"gb": round(byte / GB), "mhz": v.get("mhz") or v.get("mhz_max") or None,
                      "tipo": TIPI_RAM.get(v.get("tipo")), "posto": (v.get("posto") or "").strip() or None}
            # la velocità che il modulo dichiara di reggere, se è più alta di quella a cui lavora
            if v.get("mhz") and (v.get("mhz_max") or 0) > v["mhz"]:
                modulo["mhz_max"] = v["mhz_max"]
            moduli.append(modulo)
    return moduli


def canali(moduli):
    """Un modulo solo lavora su un canale, cioè a metà della banda; due o più, di norma, su due."""
    if not moduli:
        return None
    return "singolo" if len(moduli) == 1 else "doppio"


def _memoria_windows():
    class Stato(ctypes.Structure):
        _fields_ = [("dwLength", ctypes.c_ulong), ("dwMemoryLoad", ctypes.c_ulong),
                    ("ullTotalPhys", ctypes.c_ulonglong), ("ullAvailPhys", ctypes.c_ulonglong),
                    ("ullTotalPageFile", ctypes.c_ulonglong), ("ullAvailPageFile", ctypes.c_ulonglong),
                    ("ullTotalVirtual", ctypes.c_ulonglong), ("ullAvailVirtual", ctypes.c_ulonglong),
                    ("ullAvailExtendedVirtual", ctypes.c_ulonglong)]
    s = Stato()
    s.dwLength = ctypes.sizeof(Stato)
    try:
        if ctypes.WinDLL("kernel32").GlobalMemoryStatusEx(ctypes.byref(s)):
            return {"totale_gb": _gb(s.ullTotalPhys), "libera_gb": _gb(s.ullAvailPhys)}
    except (OSError, AttributeError):
        pass
    return {"totale_gb": None, "libera_gb": None}


def memoria():
    nome = platform.system()
    if nome == "Windows":
        return _memoria_windows()
    if nome == "Darwin":
        return memoria_da_vm_stat(_esegui(["sysctl", "-n", "hw.memsize"]).strip(), _esegui(["vm_stat"]))
    m = memoria_da_meminfo(_leggi("/proc/meminfo"))
    limite = _leggi("/sys/fs/cgroup/memory.max").strip()   # un contenitore: conta il suo limite
    if limite.isdigit() and m["totale_gb"] and int(limite) / GB < m["totale_gb"]:
        usata = _leggi("/sys/fs/cgroup/memory.current").strip()
        m["totale_gb"] = _gb(int(limite))
        if usata.isdigit():
            m["libera_gb"] = min(m["libera_gb"] or m["totale_gb"], _gb(max(int(limite) - int(usata), 0)) or 0)
    return m


def misura_banda(secondi=1.5, fili=None, mb=128):
    """GB/s che la RAM regge con più fili insieme: ognuno copia un blocco più grande della cache.

    È una stima per difetto di quanto in fretta un motore può leggere i pesi (una copia legge e
    scrive, e paga anche il sistema): serve a confrontare un PC con un altro prima di scaricare un
    modello, non a sostituire la misura del motore vero. Usa al più un ottavo della RAM libera."""
    libera = (memoria().get("libera_gb") or 4) * GB
    fili = max(1, min(fili or (os.cpu_count() or 2), 8))
    while fili > 1 and fili * 2 * mb * 2**20 > libera / 8:
        fili -= 1
    n = mb * 2**20
    if 2 * n > libera / 8:
        return None
    blocchi = []
    for _ in range(fili):
        origine, copia = bytearray(b"\x5a") * n, bytearray(n)
        a, b = (ctypes.c_char * n).from_buffer(origine), (ctypes.c_char * n).from_buffer(copia)
        ctypes.memmove(ctypes.addressof(b), ctypes.addressof(a), n)   # le pagine esistono già alla misura
        blocchi.append((origine, copia, a, b))
    via, conti, fine = threading.Event(), [0] * fili, [0.0]

    def lavora(i):
        a, b = ctypes.addressof(blocchi[i][2]), ctypes.addressof(blocchi[i][3])
        via.wait()
        while time.perf_counter() < fine[0]:
            ctypes.memmove(b, a, n)   # ctypes lascia il blocco dell'interprete: i fili lavorano insieme
            conti[i] += 1
    squadra = [threading.Thread(target=lavora, args=(i,), daemon=True) for i in range(fili)]
    for t in squadra:
        t.start()
    inizio = time.perf_counter()
    fine[0] = inizio + secondi
    via.set()
    for t in squadra:
        t.join()
    durata = time.perf_counter() - inizio
    return round(sum(conti) * n * 2 / durata / 1e9, 1) if durata > 0 and sum(conti) else None


# ---------------------------------------------------------------- schede video

def tipo_scheda(nome, marca, dedicata_gb, software=False):
    """dedicata, integrata o software, dal nome e dalla memoria propria.

    Una scheda integrata usa la RAM del PC: non aggiunge memoria e legge i pesi dalla stessa RAM
    del processore. Il nome decide dove può (le NVIDIA sono dedicate; "RX", "Arc A/B" lo sono;
    "UHD", "Iris", "Radeon Graphics", "780M" non lo sono), poi la memoria propria."""
    n = (nome or "").lower()
    if software or marca == "microsoft" or re.search(r"basic render|llvmpipe|swiftshader|virtual|remote display|vmware|hyper-v", n):
        return "software"
    if marca in ("apple", "qualcomm"):
        return "integrata"
    if marca == "nvidia":
        return "dedicata"
    if marca == "intel":
        return "dedicata" if re.search(r"arc.*\b(pro\s+)?[ab]\d{3}", n) else "integrata"
    if marca == "amd":
        if re.search(r"\brx\s?\d{3,4}|radeon\s+pro\s+w|firepro|\br[579]\s+\d{3}\b|\bhd\s+[5-8]\d{3}\b(?!\s*[dg])", n):
            return "dedicata"
        if re.search(r"radeon(\(tm\))?\s+(\d{3}m\b|graphics|vega|r\d\s+graphics)|\d{3}m\b|80[456]0s|vega", n):
            return "integrata"
    return "dedicata" if (dedicata_gb or 0) >= 3 else "integrata"


def schede_da_dxgi(adattatori, registro=None):
    """Le schede da DXGI (nome, marca, memoria propria e condivisa), con la data del driver dal registro."""
    registro = registro or []
    schede, visti = [], set()
    for a in adattatori or []:
        marca = MARCHE.get(a.get("marca_id"), "altra")
        dedicata = _gb(a.get("dedicata"))
        tipo = tipo_scheda(a.get("nome"), marca, dedicata, bool(a.get("software")))
        # DXGI può elencare la stessa scheda due volte, con due identificativi diversi (visto su
        # Windows 11 con una RTX 4080): una scheda è la sua marca, il suo modello e la sua memoria.
        # Due schede davvero uguali le distingue nvidia-smi, che ne aggiunge una (unisci_nvidia).
        chiave = (a.get("marca_id"), a.get("scheda_id"), a.get("dedicata"))
        if tipo == "software" or chiave in visti:
            continue
        visti.add(chiave)
        s = {"nome": (a.get("nome") or "").strip(), "marca": marca, "tipo": tipo, "memoria_gb": dedicata,
             "condivisa_gb": _gb(a.get("condivisa")), "libera_gb": None, "driver": a.get("driver"),
             "driver_data": None, "id": "%04x:%04x" % (a.get("marca_id") or 0, a.get("scheda_id") or 0),
             "fonte": "dxgi"}
        cerca = "ven_%04x&dev_%04x" % (a.get("marca_id") or 0, a.get("scheda_id") or 0)
        for r in registro:
            if cerca in (r.get("id") or "").lower():
                s["driver_data"] = data_driver(r.get("data"))
                s["driver"] = s["driver"] or r.get("driver")
                break
        schede.append(s)
    return schede


def schede_da_registro(registro):
    """Senza DXGI: le schede che il registro di Windows elenca (anche quelle tolte dal PC)."""
    schede = []
    for r in registro or []:
        m = re.search(r"ven_([0-9a-f]{4})&dev_([0-9a-f]{4})", (r.get("id") or "").lower())
        if not m:
            continue
        marca = MARCHE.get(int(m.group(1), 16), "altra")
        dedicata = _gb(r.get("byte"))
        tipo = tipo_scheda(r.get("nome"), marca, dedicata)
        if tipo != "software":
            schede.append({"nome": r.get("nome"), "marca": marca, "tipo": tipo, "memoria_gb": dedicata,
                           "condivisa_gb": None, "libera_gb": None, "driver": r.get("driver"),
                           "driver_data": data_driver(r.get("data")), "id": f"{m.group(1)}:{m.group(2)}",
                           "fonte": "registro"})
    return schede


def data_driver(testo):
    """La data di un driver come la scrive il registro ("10-1-2025") in 2025-10-01."""
    m = re.fullmatch(r"\s*(\d{1,2})-(\d{1,2})-(\d{4})\s*", testo or "")
    return f"{m.group(3)}-{int(m.group(1)):02d}-{int(m.group(2)):02d}" if m else None


def schede_da_nvidia_smi(testo):
    """Da nvidia-smi --query-gpu=name,memory.total,memory.free,driver_version (csv, MiB)."""
    schede = []
    for riga in (testo or "").splitlines():
        parti = [p.strip() for p in riga.split(",")]
        if len(parti) < 4 or not parti[1].isdigit():
            continue
        schede.append({"nome": parti[0], "marca": "nvidia", "tipo": "dedicata",
                       "memoria_gb": round(int(parti[1]) / 1024, 1),
                       "libera_gb": round(int(parti[2]) / 1024, 1) if parti[2].isdigit() else None,
                       "condivisa_gb": None, "driver": None, "driver_nvidia": parti[3], "driver_data": None,
                       "id": None, "fonte": "nvidia-smi"})
    return schede


def unisci_nvidia(schede, da_smi):
    """La memoria libera e la versione del driver di NVIDIA, sulle schede già trovate; una scheda
    che vede solo nvidia-smi (Linux senza altre fonti) si aggiunge."""
    restanti = list(da_smi)
    for s in schede:
        if s["marca"] != "nvidia":
            continue
        pari = next((n for n in restanti if n["nome"].lower().replace("nvidia ", "") in s["nome"].lower()), None) \
            or (restanti[0] if restanti else None)
        if pari:
            restanti.remove(pari)
            s["libera_gb"], s["driver_nvidia"] = pari["libera_gb"], pari["driver_nvidia"]
            s["memoria_gb"] = s["memoria_gb"] or pari["memoria_gb"]
    return schede + restanti


def _nvidia_smi():
    comando = shutil.which("nvidia-smi")
    if not comando and os.name == "nt":
        candidato = os.path.join(os.environ.get("SystemRoot", r"C:\Windows"), "System32", "nvidia-smi.exe")
        comando = candidato if os.path.isfile(candidato) else None
    if not comando:
        return []
    return schede_da_nvidia_smi(_esegui([comando, "--query-gpu=name,memory.total,memory.free,driver_version",
                                         "--format=csv,noheader,nounits"], attesa=15))


def _sonda_dxgi():
    """In un processo a parte (--sonda dxgi): gli adattatori che vede DXGI, in JSON."""
    from ctypes import wintypes

    class Guid(ctypes.Structure):
        _fields_ = [("a", wintypes.DWORD), ("b", wintypes.WORD), ("c", wintypes.WORD), ("d", ctypes.c_ubyte * 8)]

    class Descrizione(ctypes.Structure):   # DXGI_ADAPTER_DESC1
        _fields_ = [("nome", wintypes.WCHAR * 128), ("marca", wintypes.UINT), ("scheda", wintypes.UINT),
                    ("sottosistema", wintypes.UINT), ("revisione", wintypes.UINT),
                    ("dedicata", ctypes.c_size_t), ("sistema", ctypes.c_size_t), ("condivisa", ctypes.c_size_t),
                    ("luid_basso", wintypes.DWORD), ("luid_alto", wintypes.LONG), ("bandiere", wintypes.UINT)]

    def guid(testo):
        cifre = testo.replace("-", "")
        return Guid(int(cifre[:8], 16), int(cifre[8:12], 16), int(cifre[12:16], 16),
                    (ctypes.c_ubyte * 8)(*bytes.fromhex(cifre[16:])))

    def metodo(oggetto, indice, *tipi):   # la funzione numero `indice` della tabella di un oggetto COM
        tabella = ctypes.cast(oggetto, ctypes.POINTER(ctypes.POINTER(ctypes.c_void_p))).contents
        return ctypes.WINFUNCTYPE(ctypes.c_long, ctypes.c_void_p, *tipi)(tabella[indice])

    dxgi = ctypes.WinDLL("dxgi")
    dxgi.CreateDXGIFactory1.argtypes = [ctypes.POINTER(Guid), ctypes.POINTER(ctypes.c_void_p)]
    dxgi.CreateDXGIFactory1.restype = ctypes.c_long
    fabbrica, trovati = ctypes.c_void_p(), []
    if dxgi.CreateDXGIFactory1(ctypes.byref(guid("770aae78-f26f-4dba-a829-253c83d1b387")), ctypes.byref(fabbrica)) < 0:
        return trovati
    dispositivo = guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c")   # IDXGIDevice: per la versione del driver
    for i in range(16):
        adattatore = ctypes.c_void_p()
        # IDXGIFactory1::EnumAdapters1 è la voce 12; finiti gli adattatori risponde con un errore
        if metodo(fabbrica, 12, wintypes.UINT, ctypes.POINTER(ctypes.c_void_p))(fabbrica, i, ctypes.byref(adattatore)) < 0:
            break
        d = Descrizione()
        if metodo(adattatore, 10, ctypes.POINTER(Descrizione))(adattatore, ctypes.byref(d)) >= 0:   # GetDesc1
            versione, driver = ctypes.c_longlong(0), None
            if metodo(adattatore, 9, ctypes.POINTER(Guid), ctypes.POINTER(ctypes.c_longlong))(
                    adattatore, ctypes.byref(dispositivo), ctypes.byref(versione)) >= 0:   # CheckInterfaceSupport
                v = versione.value
                driver = "%d.%d.%d.%d" % (v >> 48 & 0xFFFF, v >> 32 & 0xFFFF, v >> 16 & 0xFFFF, v & 0xFFFF)
            trovati.append({"nome": d.nome, "marca_id": d.marca, "scheda_id": d.scheda, "dedicata": d.dedicata,
                            "condivisa": d.condivisa, "software": bool(d.bandiere & 2), "driver": driver,
                            "luid": "%08x%08x" % (d.luid_alto & 0xFFFFFFFF, d.luid_basso)})
        metodo(adattatore, 2)(adattatore)   # Release
    metodo(fabbrica, 2)(fabbrica)
    return trovati


def _registro_schede():
    """Dal registro di Windows: nome, memoria (64 bit), driver e data di ogni scheda video installata."""
    voci = []
    try:
        import winreg
        classe = r"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"
        with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, classe) as radice:
            for i in range(64):
                try:
                    nome = winreg.EnumKey(radice, i)
                except OSError:
                    break
                if not re.fullmatch(r"\d{4}", nome):
                    continue
                try:
                    with winreg.OpenKey(radice, nome) as chiave:
                        def valore(v):
                            try:
                                return winreg.QueryValueEx(chiave, v)[0]
                            except OSError:
                                return None
                        byte = valore("HardwareInformation.qwMemorySize")
                        if isinstance(byte, bytes):
                            byte = int.from_bytes(byte[:8], "little")
                        voci.append({"nome": valore("DriverDesc"), "id": valore("MatchingDeviceId"),
                                     "byte": byte if isinstance(byte, int) else None,
                                     "driver": valore("DriverVersion"), "data": valore("DriverDate")})
                except OSError:
                    continue
    except (OSError, ImportError):
        pass
    return voci


def _schede_windows(note):
    registro = _registro_schede()
    adattatori = []
    uscita = _esegui([sys.executable, "-I", os.path.abspath(__file__), "--sonda", "dxgi"], attesa=30)
    try:
        adattatori = json.loads(uscita) if uscita.strip() else []
    except ValueError:
        adattatori = []
    if adattatori:
        return schede_da_dxgi(adattatori, registro)
    note.append("le schede video non si leggono da DXGI: uso l'elenco del registro, che può contenere schede tolte")
    return schede_da_registro(registro)


def schede_da_sysfs(voci):
    """Linux: da [{marca_id, scheda_id, driver, vram, nome}] di /sys/class/drm."""
    schede = []
    for v in voci or []:
        marca = MARCHE.get(v.get("marca_id"), "altra")
        dedicata = _gb(v.get("vram"))
        nome = v.get("nome") or f"{marca} {v.get('scheda_id') or 0:04x}"
        tipo = tipo_scheda(nome, marca, dedicata)
        if tipo == "software" or v.get("driver") in ("virtio-pci", "vmwgfx", "bochs-drm", "simple-framebuffer", "hyperv_drm"):
            continue
        schede.append({"nome": nome, "marca": marca, "tipo": tipo, "memoria_gb": dedicata, "condivisa_gb": None,
                       "libera_gb": None, "driver": v.get("driver"), "driver_data": None,
                       "id": "%04x:%04x" % (v.get("marca_id") or 0, v.get("scheda_id") or 0), "fonte": "sysfs"})
    return schede


def _schede_linux():
    voci, base = [], "/sys/class/drm"
    try:
        nomi = sorted(n for n in os.listdir(base) if re.fullmatch(r"card\d+", n))
    except OSError:
        nomi = []
    nomi_pci = {}
    for riga in _esegui(["lspci", "-mm", "-nn"], attesa=10).splitlines():
        m = re.search(r'"[^"]*\[03\d\d\]"\s+"[^"]*\[([0-9a-f]{4})\]"\s+"([^"]*)\[([0-9a-f]{4})\]"', riga)
        if m:
            nomi_pci[(int(m.group(1), 16), int(m.group(3), 16))] = m.group(2).strip()
    for n in nomi:
        d = f"{base}/{n}/device"

        def esa(file):
            t = _leggi(f"{d}/{file}").strip()
            try:
                return int(t, 16)
            except ValueError:
                return None
        marca_id, scheda_id = esa("vendor"), esa("device")
        if marca_id is None:
            continue
        try:
            driver = os.path.basename(os.readlink(f"{d}/driver"))
        except OSError:
            driver = None
        vram = _leggi(f"{d}/mem_info_vram_total").strip()
        voci.append({"marca_id": marca_id, "scheda_id": scheda_id, "driver": driver,
                     "vram": int(vram) if vram.isdigit() else None, "nome": nomi_pci.get((marca_id, scheda_id))})
    return schede_da_sysfs(voci)


def schede_da_system_profiler(testo, ram_gb, arch):
    """macOS: su Apple Silicon la scheda usa la RAM del Mac (memoria unificata); su Intel, l'elenco."""
    try:
        voci = json.loads(testo).get("SPDisplaysDataType", []) if testo else []
    except ValueError:
        voci = []
    schede = []
    for v in voci:
        nome = v.get("sppci_model") or v.get("_name") or "scheda"
        if arch == "arm64" or "apple" in (v.get("spdisplays_vendor") or "").lower():
            schede.append({"nome": nome, "marca": "apple", "tipo": "integrata", "memoria_gb": None,
                           "condivisa_gb": ram_gb, "libera_gb": None, "driver": "metal", "driver_data": None,
                           "id": None, "fonte": "system_profiler", "unificata": True})
            continue
        m = re.search(r"(\d+)\s*(GB|MB)", v.get("spdisplays_vram") or v.get("spdisplays_vram_shared") or "")
        gb = (int(m.group(1)) / (1 if m.group(2) == "GB" else 1024)) if m else None
        marca = next((k for k in ("nvidia", "amd", "intel") if k in nome.lower()), "altra")
        schede.append({"nome": nome, "marca": marca, "tipo": tipo_scheda(nome, marca, gb), "memoria_gb": gb,
                       "condivisa_gb": None, "libera_gb": None, "driver": "metal", "driver_data": None,
                       "id": None, "fonte": "system_profiler"})
    if not schede and arch == "arm64":
        schede.append({"nome": "Apple Silicon", "marca": "apple", "tipo": "integrata", "memoria_gb": None,
                       "condivisa_gb": ram_gb, "libera_gb": None, "driver": "metal", "driver_data": None,
                       "id": None, "fonte": "sysctl", "unificata": True})
    return schede


def schede_video(note, ram_gb=None, arch=None):
    nome = platform.system()
    if nome == "Windows":
        schede = _schede_windows(note)
    elif nome == "Darwin":
        return schede_da_system_profiler(_esegui(["system_profiler", "-json", "SPDisplaysDataType"], attesa=30), ram_gb, arch)
    else:
        schede = _schede_linux()
    return unisci_nvidia(schede, _nvidia_smi())


# ---------------------------------------------------------------- NPU, disco, alimentazione

def _windows_ps1():
    """Moduli di RAM e NPU da hardware.ps1 (CIM): {} se PowerShell o lo script mancano."""
    script = next((p for p in (os.path.join(QUI, "hardware.ps1"), os.path.join(QUI, "windows", "hardware.ps1"))
                   if os.path.isfile(p)), None)
    if not script:
        return {}
    uscita = _esegui(["powershell", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File", script], attesa=60)
    try:
        dati = json.loads(uscita[uscita.index("{"):]) if "{" in uscita else {}
    except ValueError:
        dati = {}
    return dati if isinstance(dati, dict) else {}


def npu_vere(nomi):
    """Tra i nomi che Windows dà per NPU, quelli che lo sono: "NPU" come parola (non dentro
    "Input"), o i nomi dei produttori (Intel AI Boost, Qualcomm Hexagon, i "Neural Processing")."""
    vere = []
    for nome in nomi or []:
        nome = str(nome).strip()
        if nome and nome not in vere and (re.search(r"\bNPU\b", nome) or re.search(r"ai boost|neural proc|hexagon", nome, re.I)):
            vere.append(nome)
    return vere


def _npu_linux():
    trovate = []
    for driver, nome in (("intel_vpu", "Intel NPU"), ("amdxdna", "AMD XDNA NPU")):
        try:
            if any(re.match(r"[0-9a-f]{4}:", n) for n in os.listdir(f"/sys/bus/pci/drivers/{driver}")):
                trovate.append(nome)
        except OSError:
            pass
    return trovate


def tipo_disco(bus, penalita_di_ricerca):
    """nvme, ssd, hdd, usb o None, dal bus e dal fatto che il disco debba "cercare" (un piatto che gira)."""
    if bus in ("usb", "sd"):
        return "usb"
    if bus == "nvme":
        return "nvme"
    if penalita_di_ricerca is True:
        return "hdd"
    if penalita_di_ricerca is False:
        return "ssd"
    return None


def _disco_windows(cartella):
    """Il disco della cartella, senza diritti di amministratore: si apre il volume senza leggerlo
    e gli si chiede il bus (NVMe, SATA, USB) e se le letture sparse gli costano (un disco a piatti)."""
    from ctypes import wintypes
    k = ctypes.WinDLL("kernel32", use_last_error=True)
    k.CreateFileW.restype = wintypes.HANDLE
    k.CreateFileW.argtypes = [wintypes.LPCWSTR, wintypes.DWORD, wintypes.DWORD, ctypes.c_void_p, wintypes.DWORD,
                              wintypes.DWORD, wintypes.HANDLE]
    k.DeviceIoControl.argtypes = [wintypes.HANDLE, wintypes.DWORD, ctypes.c_void_p, wintypes.DWORD, ctypes.c_void_p,
                                  wintypes.DWORD, ctypes.POINTER(wintypes.DWORD), ctypes.c_void_p]
    k.CloseHandle.argtypes = [wintypes.HANDLE]
    unita = os.path.splitdrive(os.path.abspath(cartella))[0]
    if not re.fullmatch(r"[A-Za-z]:", unita):
        return None, None
    maniglia = k.CreateFileW("\\\\.\\" + unita, 0, 3, None, 3, 0, None)   # nessun accesso: solo domande
    if maniglia in (None, wintypes.HANDLE(-1).value):
        return None, None
    try:
        def chiedi(proprieta, lunghezza):
            domanda, risposta, letti = struct.pack("<II4x", proprieta, 0), ctypes.create_string_buffer(lunghezza), wintypes.DWORD(0)
            ok = k.DeviceIoControl(maniglia, 0x2D1400, domanda, len(domanda), risposta, lunghezza, ctypes.byref(letti), None)
            return risposta.raw[:letti.value] if ok else b""
        dispositivo = chiedi(0, 1024)   # STORAGE_DEVICE_DESCRIPTOR: il bus è il numero a 28 byte dall'inizio
        bus = BUS_DISCO.get(struct.unpack_from("<I", dispositivo, 28)[0]) if len(dispositivo) >= 32 else None
        ricerca = chiedi(7, 12)        # DEVICE_SEEK_PENALTY_DESCRIPTOR: versione, lunghezza, sì o no
        penalita = bool(ricerca[8]) if len(ricerca) >= 9 else None
        return bus, penalita
    finally:
        k.CloseHandle(maniglia)


def _disco_linux(cartella):
    try:
        numero = os.stat(cartella).st_dev
        percorso = os.path.realpath(f"/sys/dev/block/{os.major(numero)}:{os.minor(numero)}")
    except OSError:
        return None, None
    # una partizione sta dentro la cartella del suo disco: si risale fino a chi ha queue/rotational
    for _ in range(4):
        gira = _leggi(os.path.join(percorso, "queue", "rotational")).strip()
        if gira in ("0", "1"):
            nome = os.path.basename(percorso)
            if re.match(r"x?vd|dm-|loop|zram", nome):   # un disco virtuale: "gira" non vuol dire niente
                return "virtuale", None
            bus = "nvme" if nome.startswith("nvme") else "sd" if nome.startswith("mmcblk") else None
            if not bus and "/usb" in percorso:
                bus = "usb"
            return bus, gira == "1"
        percorso = os.path.dirname(percorso)
    return None, None


def disco_da_diskutil(testo):
    """macOS: da `diskutil info /` il protocollo e se il disco è a stato solido."""
    protocollo = re.search(r"^\s*Protocol:\s*(.+)$", testo or "", re.M)
    solido = re.search(r"^\s*Solid State:\s*(\w+)", testo or "", re.M)
    p = (protocollo.group(1).strip().lower() if protocollo else "")
    bus = "nvme" if ("pci" in p or "fabric" in p or "nvme" in p) else "usb" if "usb" in p else "sata" if "sata" in p else None
    return bus, (solido.group(1).lower() != "yes") if solido else None


def disco(cartella):
    """Lo spazio libero e il tipo del disco dove stanno (o staranno) i modelli."""
    esiste = cartella
    while esiste and not os.path.exists(esiste):
        su = os.path.dirname(esiste)
        esiste = su if su != esiste else ""
    esiste = esiste or os.path.expanduser("~")
    d = {"cartella": cartella, "libero_gb": None, "tipo": None}
    try:
        d["libero_gb"] = _gb(shutil.disk_usage(esiste).free)
    except OSError:
        pass
    try:
        nome = platform.system()
        if nome == "Windows":
            bus, penalita = _disco_windows(esiste)
        elif nome == "Darwin":
            bus, penalita = disco_da_diskutil(_esegui(["diskutil", "info", "/"]))
        else:
            bus, penalita = _disco_linux(esiste)
        d["tipo"], d["bus"] = tipo_disco(bus, penalita), bus
    except (OSError, AttributeError, struct.error):
        pass
    return d


def alimentazione_da_pmset(testo):
    return {"batteria": "InternalBattery" in (testo or ""), "a_batteria": "'Battery Power'" in (testo or "")}


def alimentazione():
    """Se il PC ha una batteria (un portatile: meno raffreddamento, potenza ridotta) e se la sta usando."""
    nome = platform.system()
    try:
        if nome == "Windows":
            class Stato(ctypes.Structure):
                _fields_ = [("rete", ctypes.c_ubyte), ("bandiere", ctypes.c_ubyte), ("percento", ctypes.c_ubyte),
                            ("risparmio", ctypes.c_ubyte), ("vita", ctypes.c_ulong), ("vita_piena", ctypes.c_ulong)]
            s = Stato()
            if ctypes.WinDLL("kernel32").GetSystemPowerStatus(ctypes.byref(s)):
                ha = s.bandiere != 255 and not s.bandiere & 128
                return {"batteria": ha, "a_batteria": ha and s.rete == 0, "risparmio": bool(s.risparmio)}
        elif nome == "Darwin":
            return alimentazione_da_pmset(_esegui(["pmset", "-g", "batt"]))
        else:
            base = "/sys/class/power_supply"
            nomi = os.listdir(base) if os.path.isdir(base) else []
            batterie = [n for n in nomi if _leggi(f"{base}/{n}/type").strip() == "Battery"
                        and _leggi(f"{base}/{n}/scope").strip() != "Device"]
            scarica = any(_leggi(f"{base}/{n}/status").strip() == "Discharging" for n in batterie)
            return {"batteria": bool(batterie), "a_batteria": scarica}
    except (OSError, AttributeError):
        pass
    return {"batteria": None, "a_batteria": None}


# ---------------------------------------------------------------- tutto insieme

def rileva(casa=None, misura=False):
    """Il PC come dati (JSON): ogni voce che non si è potuta leggere resta None, con una nota."""
    note = []

    def prova(nome, funzione, vuoto):
        try:
            return funzione()
        except Exception as e:   # una sonda rotta non deve fermare le altre
            note.append(f"{nome}: non letto ({type(e).__name__}: {e})")
            return vuoto
    hw = {"versione": VERSIONE, "sistema": prova("sistema", sistema, {"nome": platform.system(), "arch": arch_normale(platform.machine())})}
    hw["processore"] = prova("processore", processore, {"nome": None, "istruzioni": [], "fili": os.cpu_count()})
    hw["memoria"] = prova("memoria", memoria, {"totale_gb": None, "libera_gb": None})
    extra = prova("moduli di RAM e NPU", _windows_ps1, {}) if hw["sistema"]["nome"] == "Windows" else {}
    hw["memoria"]["moduli"] = moduli_da_windows(extra.get("moduli"))
    hw["memoria"]["canali"] = canali(hw["memoria"]["moduli"])
    hw["schede"] = prova("schede video", lambda: schede_video(note, hw["memoria"].get("totale_gb"), hw["sistema"].get("arch")), [])
    if hw["sistema"]["nome"] == "Windows":
        hw["npu"] = npu_vere(extra.get("npu"))
    else:
        hw["npu"] = prova("NPU", _npu_linux, []) if hw["sistema"]["nome"] == "Linux" else []
    hw["disco"] = prova("disco", lambda: disco(casa or os.path.expanduser("~")), {"cartella": casa, "libero_gb": None, "tipo": None})
    hw["alimentazione"] = prova("alimentazione", alimentazione, {"batteria": None, "a_batteria": None})
    if misura:
        hw["memoria"]["banda_gb_s"] = prova("banda di memoria", misura_banda, None)
    hw["note"] = note
    hw["impronta"] = impronta(hw)
    return hw


def impronta(hw):
    """Un'impronta delle parti che cambiano la scelta di motore e modelli: processore, RAM, schede
    e i loro driver. Se cambia (una scheda aggiunta, un driver aggiornato), il piano va rifatto."""
    parti = [hw.get("sistema", {}).get("nome"), hw.get("sistema", {}).get("arch"),
             hw.get("processore", {}).get("nome"), hw.get("processore", {}).get("core"),
             round(hw.get("memoria", {}).get("totale_gb") or 0)]
    parti += sorted(f"{s.get('nome')}|{s.get('memoria_gb')}|{s.get('driver')}|{s.get('driver_nvidia')}"
                    for s in hw.get("schede", []))
    return hashlib.sha256(json.dumps(parti, sort_keys=True).encode()).hexdigest()[:16]


def migliore_scheda(hw):
    """La scheda su cui conviene provare a far girare un modello: la dedicata con più memoria;
    senza dedicate, l'integrata (None se non ce ne sono)."""
    schede = hw.get("schede") or []
    dedicate = [s for s in schede if s.get("tipo") == "dedicata"]
    if dedicate:
        return max(dedicate, key=lambda s: s.get("memoria_gb") or 0)
    integrate = [s for s in schede if s.get("tipo") == "integrata"]
    return integrate[0] if integrate else None


def _num(v, unita="", niente="?"):
    return niente if v is None else (f"{v:g}".replace(".", ",") + unita)


def rapporto(hw):
    """Il PC in poche righe, in italiano."""
    s, p, m, d, a = hw["sistema"], hw["processore"], hw["memoria"], hw["disco"], hw["alimentazione"]
    righe = []
    nome = s["nome"] + (f" {s['windows']}" if s.get("windows") else "")
    righe.append(f"Sistema       {nome} ({s.get('versione') or '?'}), {s['arch']}"
                 + (", in emulazione" if s.get("emulato") else "") + (", WSL" if s.get("wsl") else ""))
    core = f"{_num(p.get('core'))} core"
    if p.get("core_lenti"):
        core = f"{p['core_veloci']} core veloci e {p['core_lenti']} lenti"
    righe.append(f"Processore    {p.get('nome') or '?'}: {core}, {_num(p.get('fili'))} fili"
                 + (f"; {', '.join(p['istruzioni']).upper()}" if p.get("istruzioni") else ""))
    ram = f"RAM           {_num(m.get('totale_gb'), ' GB')}, libera ora {_num(m.get('libera_gb'), ' GB')}"
    if m.get("moduli"):
        tipi = sorted({x["tipo"] for x in m["moduli"] if x.get("tipo")})
        mhz = sorted({x["mhz"] for x in m["moduli"] if x.get("mhz")})
        ram += f"; {len(m['moduli'])} modul{'o' if len(m['moduli']) == 1 else 'i'}"
        ram += (" " + "/".join(tipi) if tipi else "") + (f" a {mhz[-1]} MHz" if mhz else "")
        reggono = max((x.get("mhz_max") or 0 for x in m["moduli"]), default=0)
        if mhz and reggono > mhz[-1]:
            ram += f", ne reggono {reggono}"
        ram += f" (canale {m['canali']}" + (": metà della velocità possibile" if m["canali"] == "singolo" else "") + ")"
    righe.append(ram)
    if m.get("banda_gb_s"):
        righe.append(f"              letta a circa {_num(m['banda_gb_s'], ' GB/s')} (misurato)")
    if not hw["schede"]:
        righe.append("Scheda video  nessuna trovata: i modelli girano sul processore")
    for g in hw["schede"]:
        if g.get("unificata"):
            mem = f"usa la RAM del Mac ({_num(g.get('condivisa_gb'), ' GB')})"
        elif g["tipo"] == "dedicata":
            mem = f"{_num(g.get('memoria_gb'), ' GB')} sue" + (f", {_num(g['libera_gb'], ' GB')} libere ora" if g.get("libera_gb") is not None else "")
        else:
            mem = "usa la RAM del PC" + (f" (fino a {_num(g['condivisa_gb'], ' GB')})" if g.get("condivisa_gb") else "")
        driver = g.get("driver_nvidia") or g.get("driver")
        righe.append(f"Scheda video  {g['nome']} ({g['tipo']}): {mem}"
                     + (f"; driver {driver}" + (f" del {g['driver_data']}" if g.get("driver_data") else "") if driver else ""))
    if hw.get("npu"):
        righe.append(f"NPU           {', '.join(hw['npu'])} (per ora non usata)")
    tipi = {"nvme": "SSD NVMe", "ssd": "SSD", "hdd": "disco a piatti (lento per i modelli grandi)", "usb": "disco esterno"}
    righe.append(f"Disco         {_num(d.get('libero_gb'), ' GB')} liberi in {d.get('cartella')}"
                 + (f"; {tipi[d['tipo']]}" if d.get("tipo") in tipi else ""))
    if a.get("batteria"):
        righe.append("Alimentazione portatile, " + ("a batteria: i modelli vanno più piano" if a.get("a_batteria") else "collegato alla corrente"))
    for nota in hw.get("note", []):
        righe.append(f"Nota          {nota}")
    return "\n".join(righe)


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--casa", help="la cartella di MedAgent (per il disco dei modelli)")
    ap.add_argument("--misura", action="store_true", help="misura anche la banda di memoria (un paio di secondi)")
    ap.add_argument("--json", action="store_true")
    ap.add_argument("--sonda", choices=("dxgi",), help=argparse.SUPPRESS)
    a = ap.parse_args()
    for flusso in (sys.stdout, sys.stderr):   # su Windows la console non è in UTF-8
        try:
            flusso.reconfigure(encoding="utf-8")
        except (AttributeError, ValueError):
            pass
    if a.sonda == "dxgi":
        print(json.dumps(_sonda_dxgi()))
        return
    hw = rileva(a.casa, a.misura)
    print(json.dumps(hw, ensure_ascii=False, indent=2) if a.json else rapporto(hw))


if __name__ == "__main__":
    main()
