#!/usr/bin/env python3
"""piano.py: da com'è fatto il PC a come farci girare ogni modello.

    piano.py --casa DIR [--misura] [--json]     la scansione di questo PC e il piano che ne segue

Per ogni modello il piano elenca i "modi" in cui può girare su questo PC, dal più promettente:
con quale motore (colibri: il nostro, sul processore; llama: llama.cpp, anche sulla scheda
video), su quale scheda, con gli esperti del 26B dove (sulla scheda i più usati, in RAM, sul
disco), quanta RAM e quanta memoria della scheda occupa, che velocità ci si può aspettare e
perché. Dice anche quali pacchetti di llama.cpp servono e se un modello conviene installarlo.

Il piano propone, non decide: le velocità sono stime da misure pubblicate su PC simili, e una
scheda video può deludere per cento ragioni (driver vecchio, memoria occupata dal browser,
scheda integrata lenta). Decide misura.py, che prova i modi sul PC vero e tiene il più veloce
tra quelli che rispondono giusto. Funzioni pure sui dati di hardware.py: le provano le prove,
con PC finti. Solo libreria standard di Python.
"""
import argparse
import importlib.util
import json
import os
import re
import sys

VERSIONE = 1
RISERVA_GB = 8.0   # la RAM lasciata a Windows, al browser e ai programmi dello studio (come nel router)
# I due modelli (GGUF UD-Q4_K_XL). per_token_gb: i pesi letti per scrivere un token, misurati con il
# nostro motore; scheda_gb: la memoria di scheda per tenerlo tutto lì, con contesto di 8K e buffer;
# densa_gb: per il 26B, la parte che non sono esperti (attenzione, MLP denso, contesto).
MODELLI = {
    "medgemma-2-e4b": {"profilo": "veloce", "nome": "MedGemma 2 E4B", "disco_gb": 5.2, "per_token_gb": 3.3,
                       "scheda_gb": 4.3, "ram_su_scheda_gb": 3.0, "ram_gb": 4.0},
    "medgemma-2-26b": {"profilo": "clinico", "nome": "MedGemma 2 26B-A4B", "disco_gb": 17.1, "per_token_gb": 4.7,
                       "scheda_gb": 18.5, "densa_gb": 3.7, "esperti_gb": 14.5, "ram_su_scheda_gb": 3.0, "ram_gb": 17.8},
}
MARGINE_CACHE_GB = 1.5   # la memoria di scheda lasciata libera accanto alla cache degli esperti
NOMI_VARIANTI = {"cuda-12.4": "CUDA 12.4", "cuda-13.5": "CUDA 13.5", "vulkan": "Vulkan", "metal": "Metal", "cpu": "solo processore"}


def _hardware():
    spec = importlib.util.spec_from_file_location("hardware", os.path.join(os.path.dirname(os.path.abspath(__file__)), "hardware.py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


# ---------------------------------------------------------------- il nostro motore, sul processore

def cap_esperti(ram_gb):
    """Gli esperti per strato del 26B tenuti in RAM (su 128), lasciando spazio agli altri programmi:
    tutti con 32 GB (il modello ne usa circa 17), 64 con 24 (circa 9), 32 con 16 (circa 6), 16 sotto."""
    ram = ram_gb or 0
    return 128 if ram >= 30 else 64 if ram >= 22 else 32 if ram >= 14 else 16


def ram_colibri(modello, cap=128):
    """La RAM del nostro motore con un modello acceso (misurata: E4B 3,6 GB; 26B 2,9 GB più 3,78 MB
    per esperto e strato, su 30 strati)."""
    return 4.0 if modello == "medgemma-2-e4b" else round(3.3 + 0.1134 * cap, 1)


def stima_processore(hw, modello, cap=128):
    """(da, a) token al secondo scritti sul processore: una stima, per dire cosa aspettarsi prima
    di scaricare un modello. Scrivere un token è leggere i pesi una volta: lo limita la RAM (la
    banda misurata da hardware.py, di cui un motore vero usa circa metà) e, con pochi core, il calcolo."""
    m, p = MODELLI[modello], hw.get("processore", {})
    banda = hw.get("memoria", {}).get("banda_gb_s")
    core = p.get("core_veloci") or p.get("core") or 4
    if banda:
        da, a = 0.4 * banda / m["per_token_gb"], 0.7 * banda / m["per_token_gb"]
    else:
        da, a = (3.0, 9.0) if modello == "medgemma-2-e4b" else (2.0, 6.0)
        if hw.get("memoria", {}).get("canali") == "singolo":
            da, a = da / 2, a / 2
    tetto = core * 1.9 * 3.3 / m["per_token_gb"]
    da, a = min(da, tetto), min(a, tetto)
    if modello == "medgemma-2-26b" and cap < 128:
        # gli esperti fuori dalla RAM arrivano dal disco: misurato 1,8 / 2,2 / 3,3 token/s con 16 / 32 / 64
        lento = {16: 1.8, 32: 2.2, 64: 3.3}.get(cap, 2.0)
        da, a = min(da, lento * 0.6), min(a, lento * 1.3)
    if hw.get("alimentazione", {}).get("a_batteria"):
        da *= 0.6
    return round(da, 1), round(a, 1)


# ---------------------------------------------------------------- la scheda video

def driver_nvidia(scheda):
    """La versione del driver NVIDIA come numero (566.36), da nvidia-smi o da quella di Windows
    (32.0.15.6636: le ultime cinque cifre)."""
    testo = scheda.get("driver_nvidia")
    if not testo:
        parti = (scheda.get("driver") or "").split(".")
        if len(parti) == 4 and all(x.isdigit() for x in parti):
            cifre = (parti[2] + parti[3].zfill(4))[-5:]
            testo = f"{cifre[:3]}.{cifre[3:]}"
    try:
        return float(testo)
    except (TypeError, ValueError):
        return None


def variante_cuda(scheda):
    """Il pacchetto CUDA di llama.cpp per una scheda NVIDIA, o None se il driver è troppo vecchio.

    CUDA 13.5 vuole una scheda dalla serie RTX 20 / GTX 16 in poi e il driver 580 o più recente;
    CUDA 12.4 copre anche le GTX 900 e 1000 e si accontenta del driver 528 (la tabella di
    compatibilità di NVIDIA). Un driver che non si legge si prova con la 12.4: decide la misura."""
    nome = (scheda.get("nome") or "").lower()
    driver = driver_nvidia(scheda)
    recente = bool(re.search(r"\brtx\b|gtx\s?16\d\d|\bmx\s?[45]\d\d|\bt\d{3,4}\b|\ba\d{3,4}\b|\bl4\b", nome))
    if driver is None:
        return "cuda-12.4"
    if recente and driver >= 580:
        return "cuda-13.5"
    return "cuda-12.4" if driver >= 528.33 else None


def amd_integrata_recente(nome_scheda, nome_processore):
    """Se la scheda integrata di un Ryzen è una Radeon recente (dalla 660M/680M in poi) e non una
    Vega o la piccola scheda dei Ryzen da tavolo. Windows spesso la chiama solo "AMD Radeon(TM)
    Graphics": allora lo dice il processore (Ryzen 6000, 7x35, 7x40, 8x40, 8000G, Ryzen AI)."""
    scheda, cpu = (nome_scheda or "").lower(), (nome_processore or "").lower()
    if re.search(r"vega|\br[3457]\s+graphics|hd\s+graphics|\b610m\b", scheda):
        return False
    if re.search(r"\b[6-9][4-9]0m\b|80[456]0s", scheda):
        return True
    if "ryzen ai" in cpu or re.search(r"ryzen\s+\d\s+(pro\s+)?8\d00g", cpu):
        return True
    m = re.search(r"ryzen\s+\d\s+(?:pro\s+)?(\d)(\d)(\d)(\d)[a-z]", cpu)
    if not m:
        return False
    serie, _, architettura, variante = (int(x) for x in m.groups())
    if serie == 6:
        return True
    return serie >= 7 and (architettura >= 4 or (architettura == 3 and variante == 5))


def scheda_utile(hw):
    """La scheda su cui provare i modelli e con quale pacchetto di llama.cpp, o None.

    Una scheda dedicata con almeno 3,5 GB vale sempre la prova. Una integrata usa la RAM del PC:
    non aggiunge memoria né banda, aiuta soprattutto a leggere il prompt, e solo quelle recenti
    (Radeon dalla 680M, Arc dei Core Ultra): si prova, come esperimento. Le Intel UHD e Iris Xe
    con Vulkan vanno come il processore o peggio, e non si provano. Su un Mac con Apple Silicon
    la scheda è la RAM stessa (Metal)."""
    hardware = _hardware()
    s = hardware.migliore_scheda(hw)
    if not s:
        return None
    ram = hw.get("memoria", {}).get("totale_gb") or 0
    nome = (s.get("nome") or "").lower()
    if s.get("unificata"):
        return {"nome": s["nome"], "tipo": "unificata", "variante": "metal", "utile_gb": round(ram * 0.7, 1),
                "sperimentale": False, "note": []}
    if s["tipo"] == "dedicata":
        totale = s.get("memoria_gb") or 0
        if totale < 3.5:
            return None
        # ciò che è libero adesso se si sa, altrimenti la memoria meno ciò che di solito tiene il desktop
        utile = s["libera_gb"] if s.get("libera_gb") is not None else max(totale - 0.6, 0)
        note, variante = [], "vulkan"
        if s.get("marca") == "nvidia" and hw.get("sistema", {}).get("nome") != "Windows":
            pass   # per Linux fissiamo solo il pacchetto Vulkan di llama.cpp: una NVIDIA lì gira con quello
        elif s.get("marca") == "nvidia":
            variante = variante_cuda(s)
            if variante is None:
                variante = "vulkan"
                note.append(f"il driver NVIDIA ({driver_nvidia(s):g}) è troppo vecchio per CUDA: si usa Vulkan; "
                            "aggiornandolo i modelli andrebbero più veloci")
        return {"nome": s["nome"], "tipo": "dedicata", "variante": variante, "utile_gb": round(min(utile, totale), 1),
                "totale_gb": totale, "sperimentale": False, "note": note}
    # integrata
    promettente = (s.get("marca") == "amd" and amd_integrata_recente(nome, hw.get("processore", {}).get("nome"))) \
        or (s.get("marca") == "intel" and "arc" in nome)
    if not promettente or hw.get("sistema", {}).get("arch") != "x86_64":
        return None
    condivisa = s.get("condivisa_gb") or ram / 2
    return {"nome": s["nome"], "tipo": "integrata", "variante": "vulkan", "utile_gb": round(min(condivisa, ram / 2), 1),
            "sperimentale": True, "note": []}


# ---------------------------------------------------------------- i modi di un modello

def _n(numero):
    """Un numero come si scrive in italiano: 3,5."""
    return f"{numero:g}".replace(".", ",")


def _modo_colibri(hw, modello):
    ram = hw.get("memoria", {}).get("totale_gb") or 0
    cap = cap_esperti(ram) if modello == "medgemma-2-26b" else None
    da, a = stima_processore(hw, modello, cap or 128)
    modo = {"id": "colibri-cpu", "motore": "colibri", "dispositivo": "cpu", "ram_gb": ram_colibri(modello, cap or 128),
            "vram_gb": 0.0, "sperimentale": False, "attesa": {"scrittura": [da, a]},
            "perche": "sul processore con il nostro motore"}
    if cap:
        modo["cap"] = cap
        if cap < 128:
            modo["perche"] += f": {cap} esperti per strato su 128 in RAM, gli altri letti dal disco quando servono"
        else:
            modo["perche"] += ": tutti gli esperti in RAM"
    return modo


def _modo_llama(hw, scheda, modello, **extra):
    p = hw.get("processore", {})
    ram = hw.get("memoria", {}).get("totale_gb") or 0
    famiglia = scheda["variante"].split("-")[0] if scheda else "cpu"
    modo = {"id": "llama-" + famiglia, "motore": "llama", "dispositivo": famiglia,
            "variante": scheda["variante"] if scheda else "cpu",
            "fili": max(1, p.get("core_veloci") or p.get("core") or 4), "cache_ram_mb": 512 if ram >= 12 else 0,
            "sperimentale": bool(scheda and scheda["sperimentale"])}
    if scheda and scheda.get("margine_mb"):
        modo["margine_mb"] = scheda["margine_mb"]
    modo.update(extra)
    return modo


def modi(hw, modello, scheda=None):
    """I modi in cui il modello può girare su questo PC, dal più promettente al più sicuro."""
    m = MODELLI[modello]
    sistema = hw.get("sistema", {})
    ram = hw.get("memoria", {}).get("totale_gb") or 0
    disco = hw.get("disco", {}).get("tipo")
    budget = max(ram - RISERVA_GB, 0)
    cpu_da, cpu_a = stima_processore(hw, modello)
    elenco = []
    if scheda and scheda["tipo"] == "unificata":
        if ram >= m["scheda_gb"] + 5:
            veloce = [11, 100] if modello == "medgemma-2-e4b" else [20, 58]
            elenco.append(_modo_llama(hw, scheda, modello, ram_gb=round(m["scheda_gb"] + 1, 1), vram_gb=0.0,
                                      attesa={"scrittura": veloce},
                                      perche="sulla scheda del Mac (Metal), nella sua memoria unificata"))
    elif scheda and scheda["tipo"] == "dedicata":
        utile = scheda["utile_gb"]
        if modello == "medgemma-2-e4b":
            if utile >= m["scheda_gb"]:
                elenco.append(_modo_llama(hw, scheda, modello, ram_gb=m["ram_su_scheda_gb"], vram_gb=m["scheda_gb"],
                                          attesa={"scrittura": [40, 130], "lettura": [1000, 7000]},
                                          perche=f"tutto sulla scheda ({scheda['nome']}): in RAM restano solo le tabelle per strato"))
            elif utile >= 2.5:
                elenco.append(_modo_llama(hw, scheda, modello, ram_gb=4.5, vram_gb=round(utile, 1), vram_min_gb=2.5,
                                          perche=f"sulla scheda ({scheda['nome']}) gli strati che ci stanno in {_n(utile)} GB, "
                                                 "gli altri sul processore: quanto rende va misurato"))
        elif utile >= m["scheda_gb"]:
            elenco.append(_modo_llama(hw, scheda, modello, ram_gb=m["ram_su_scheda_gb"], vram_gb=m["scheda_gb"],
                                      attesa={"scrittura": [50, 120]},
                                      perche=f"tutto sulla scheda ({scheda['nome']}), esperti compresi"))
        elif utile >= 3.0:
            # La parte densa sulla scheda, gli esperti dove stanno. Due vie, e quale renda di più su
            # una scheda lo dice solo la misura: la cache (tutti gli esperti in RAM, i più usati
            # copiati sulla scheda; provata solo con CUDA) e la ripartizione fissa di llama.cpp
            # (sulla scheda gli esperti degli strati che ci stanno, gli altri in RAM).
            in_ram = m["esperti_gb"] + 2.0   # tutti gli esperti in RAM, più il resto del processo
            sulla = max(utile - m["densa_gb"], 0)
            # La cache: ciò che resta sulla scheda dopo la parte densa e un margine. La build fissata
            # di llama.cpp non la dimensiona da sé, quindi la misura la dà il piano (e il router la
            # stringe se all'accensione la scheda è più occupata).
            cache_gb = min(utile - m["densa_gb"] - MARGINE_CACHE_GB, m["esperti_gb"])
            if scheda["variante"].startswith("cuda") and cache_gb >= 1.0 and (budget >= in_ram or disco == "nvme"):
                libera = hw.get("memoria", {}).get("libera_gb") or max(ram - 4, 0)
                # gli esperti in memoria bloccata (la via più veloce con CUDA) se la RAM libera tiene
                # anche la copia del file che Windows si tiene; con letture dirette se tiene solo loro
                carica = "none" if libera >= 2 * in_ram + 4 else "dio" if libera >= in_ram + 4 else None
                dove = "tutti gli esperti in RAM" if budget >= in_ram else \
                    "gli esperti letti dal disco NVMe con letture dirette, perché in RAM non stanno tutti"
                elenco.append(_modo_llama(
                    hw, scheda, modello, id="llama-cuda-cache", esperti="cache", cache_mb=round(cache_gb * 1024), carica=carica,
                    densa_gb=m["densa_gb"], ram_gb=round(min(in_ram, max(budget, 6.0)), 1),
                    vram_gb=round(m["densa_gb"] + cache_gb, 1), vram_min_gb=round(m["densa_gb"] + 1.0, 1), sperimentale=budget < in_ram,
                    # misurati su una RTX 4080: 66 token/s con una cache di 2,8 GB, 106 con 9,6; una scheda
                    # più lenta fa meno. Con gli esperti dal disco nessuno l'ha mai misurato: niente stima
                    **({"attesa": {"scrittura": [round(20 + 30 * cache_gb / m["esperti_gb"]),
                                                 round(50 + 85 * cache_gb / m["esperti_gb"])]}} if budget >= in_ram else {}),
                    perche=f"sulla scheda ({scheda['nome']}) la parte densa e una cache di {_n(round(cache_gb, 1))} GB "
                           f"con gli esperti più usati, {dove}"))
            if budget >= in_ram - sulla:
                # più esperti stanno sulla scheda, più si avvicina alla scheda piena: misurati su una
                # RTX 4080 73 token/s con tre quarti degli esperti sulla scheda e 28 con un quarto;
                # pubblicati 20-35 con i soli esperti in RAM
                parte = min(sulla / m["esperti_gb"], 1.0)
                elenco.append(_modo_llama(
                    hw, scheda, modello, ram_gb=round(in_ram - sulla, 1), vram_gb=round(utile, 1), vram_min_gb=m["densa_gb"],
                    attesa={"scrittura": [round(12 + 30 * parte), round(30 + 58 * parte)]},
                    perche=f"sulla scheda ({scheda['nome']}) la parte densa e gli esperti degli strati che ci stanno "
                           f"(circa {sulla:.0f} GB su {_n(m['esperti_gb'])}), gli altri in RAM"))
    elif scheda and scheda["tipo"] == "integrata":
        # Tutto nella RAM condivisa: serve che il modello ci stia insieme al resto del PC
        if scheda["utile_gb"] >= m["scheda_gb"] and budget >= m["scheda_gb"]:
            elenco.append(_modo_llama(hw, scheda, modello, ram_gb=round(m["scheda_gb"] + 1, 1), vram_gb=0.0,
                                      attesa={"scrittura": [round(cpu_da * 0.9, 1), round(cpu_a * 1.5, 1)]},
                                      perche=f"sulla scheda integrata ({scheda['nome']}), che usa la RAM del PC: di solito legge "
                                             "il prompt da 3 a 10 volte più in fretta del processore e scrive più o meno uguale"))
    emulato = sistema.get("nome") == "Windows" and sistema.get("arch") == "arm64"
    if emulato and budget + RISERVA_GB / 2 >= m["ram_gb"]:
        # Il nostro motore per Windows è x64 e su un PC ARM girerebbe in emulazione: llama.cpp ha la versione ARM
        elenco.append(_modo_llama(hw, None, modello, variante="cpu", ram_gb=m["ram_gb"] if modello != "medgemma-2-e4b" else 5.5,
                                  vram_gb=0.0, attesa={"scrittura": [cpu_da, cpu_a]},
                                  perche="sul processore con llama.cpp, che su Windows ARM gira senza emulazione"))
    elenco.append(_modo_colibri(hw, modello))
    return elenco


def consiglio(hw, modello, elenco):
    """(conviene installarlo?, perché no): il 26B su un PC che lo farebbe solo arrancare non si propone."""
    if modello != "medgemma-2-26b":
        return True, ""
    ram = hw.get("memoria", {}).get("totale_gb") or 0
    disco = hw.get("disco", {}).get("tipo")
    if any(m["motore"] == "llama" and not m["sperimentale"] for m in elenco):
        return True, ""
    if ram >= 30:
        return True, ""
    if disco == "hdd":
        return False, ("con meno di 32 GB di RAM gli esperti si leggono dal disco, e questo è un disco a piatti: "
                       "una risposta richiederebbe decine di minuti")
    if ram < 14:
        return False, (f"con {ram:.0f} GB di RAM e senza una scheda video dedicata scriverebbe 1-2 token al secondo: "
                       "va bene solo per analisi lasciate in coda")
    return True, ""


def scheda_ridotta(scheda, gb):
    """La stessa scheda come se avesse solo `gb` GB liberi: per provare su una scheda grande come
    andrebbe una piccola. llama.cpp lascia libero il resto (--fit-target); il calcolo resta quello
    della scheda vera, quindi la lettura del prompt viene più veloce che su una scheda piccola vera,
    mentre la scrittura del 26B, che dipende dalla RAM, le somiglia."""
    if not scheda or scheda["tipo"] != "dedicata" or not gb or gb >= scheda["utile_gb"]:
        return scheda
    return dict(scheda, utile_gb=float(gb), ridotta_da_gb=scheda["utile_gb"],
                margine_mb=int((scheda["utile_gb"] - gb) * 1024) + 1024)


def piano(hw, scheda_gb=None):
    """Il piano per questo PC: la scheda scelta, i pacchetti di llama.cpp che servono, i modi di ogni
    modello. scheda_gb: come se la scheda dedicata avesse solo quei GB liberi (vedi scheda_ridotta)."""
    scheda = scheda_ridotta(scheda_utile(hw), scheda_gb)
    risultato = {"versione": VERSIONE, "impronta": hw.get("impronta"), "scheda": scheda, "modelli": {}, "note": []}
    varianti = []
    for modello in MODELLI:
        elenco = modi(hw, modello, scheda)
        conviene, perche = consiglio(hw, modello, elenco)
        risultato["modelli"][modello] = {"consigliato": conviene, "perche": perche, "modi": elenco}
        for m in elenco:
            if m["motore"] == "llama" and m["variante"] not in varianti:
                varianti.append(m["variante"])
    # Con CUDA si installa anche Vulkan (30 MB): se CUDA non parte con quel driver, resta la stessa scheda
    if any(v.startswith("cuda") for v in varianti) and hw.get("sistema", {}).get("nome") == "Windows":
        varianti.append("vulkan")
        for modello, voce in risultato["modelli"].items():
            con_cuda = [m for m in voce["modi"] if m.get("variante", "").startswith("cuda")]
            base = next((m for m in con_cuda if not m.get("esperti")), None)   # la cache degli esperti è provata solo con CUDA
            if base:
                riserva = dict(base, id="llama-vulkan", dispositivo="vulkan", variante="vulkan",
                               perche=base["perche"] + " (con Vulkan, se CUDA non parte)")
                riserva.pop("attesa", None)
                voce["modi"].insert(voce["modi"].index(con_cuda[-1]) + 1, riserva)
    risultato["llama"] = {"varianti": varianti} if varianti else None
    if scheda:
        risultato["note"] += scheda["note"]
    schede = hw.get("schede") or []
    if not scheda and any(s.get("tipo") == "integrata" for s in schede):
        risultato["note"].append("la scheda integrata di questo PC con i modelli non va più veloce del processore: non si usa")
    if not scheda and any(s.get("tipo") == "dedicata" for s in schede):
        risultato["note"].append("la scheda video dedicata ha meno di 3,5 GB: troppo pochi per questi modelli, non si usa")
    if hw.get("npu"):
        risultato["note"].append("la NPU non si usa: oggi nessun motore ci fa girare questi modelli meglio della scheda o del processore")
    if hw.get("memoria", {}).get("canali") == "singolo":
        risultato["note"].append("un solo modulo di RAM: aggiungerne un secondo uguale può quasi raddoppiare la velocità sul processore")
    if hw.get("alimentazione", {}).get("a_batteria"):
        risultato["note"].append("il PC è a batteria: collegato alla corrente i modelli vanno più veloci")
    moduli = hw.get("memoria", {}).get("moduli") or []
    lavorano = max((x.get("mhz") or 0 for x in moduli), default=0)
    reggono = max((x.get("mhz_max") or 0 for x in moduli), default=0)
    if lavorano and reggono >= 1.15 * lavorano:
        risultato["note"].append(f"i moduli di RAM reggono {reggono} MHz ma lavorano a {lavorano}: attivando nel BIOS il loro "
                                 "profilo (XMP, DOCP o EXPO) il processore leggerebbe i pesi più in fretta, e i modelli "
                                 "sul processore e gli esperti in RAM ne guadagnano")
    return risultato


def risolvi_device(modo, dispositivi):
    """Il nome con cui llama.cpp chiama la scheda di un modo ("CUDA0", "Vulkan0", "MTL0"), tra quelli
    che vede (motori.dispositivi_llama); None se quella scheda, con quel pacchetto, non la vede."""
    prefisso = {"cuda": "CUDA", "vulkan": "Vulkan", "metal": "MTL"}.get(modo.get("dispositivo"))
    if not prefisso:
        return None
    adatti = [d for d in dispositivi or [] if d["id"].upper().startswith(prefisso.upper())]
    if not adatti:
        return None
    return max(adatti, key=lambda d: d.get("totale_gb") or 0)["id"]   # la scheda con più memoria


# ---------------------------------------------------------------- in italiano

def _intervallo(v, unita=" token/s"):
    return f"{v[0]:g}-{v[1]:g}{unita}".replace(".", ",")


def rapporto(p):
    """Il piano in italiano, per chi installa."""
    righe = []
    for modello, voce in p["modelli"].items():
        righe.append(f"{MODELLI[modello]['nome']} (profilo {MODELLI[modello]['profilo']})"
                     + ("" if voce["consigliato"] else ": sconsigliato su questo PC"))
        if voce["perche"]:
            righe.append(f"    {voce['perche']}")
        for i, m in enumerate(voce["modi"], 1):
            attesa = m.get("attesa", {})
            stima = f"; stima: scrive {_intervallo(attesa['scrittura'])}" if attesa.get("scrittura") else "; da misurare"
            if attesa.get("lettura"):
                stima += f", legge {_intervallo(attesa['lettura'])}"
            memoria = f"RAM {m['ram_gb']:g} GB".replace(".", ",") + (f", scheda {m['vram_gb']:g} GB".replace(".", ",") if m.get("vram_gb") else "")
            righe.append(f"  {i}. {m['perche']}" + (" [esperimento]" if m["sperimentale"] else ""))
            righe.append(f"     {m['id']}: {memoria}{stima}")
    if p.get("llama"):
        righe.append("Serve llama.cpp: " + ", ".join(NOMI_VARIANTI.get(v, v) for v in p["llama"]["varianti"]))
    else:
        righe.append("Basta il nostro motore: su questo PC llama.cpp non porterebbe niente.")
    for nota in p["note"]:
        righe.append(f"Nota: {nota}")
    return "\n".join(righe)


def stato_misura(casa, hw, p, llama_installato):
    """Le righe che dicono a che punto è questo PC: cosa ha scelto la misura, se va rifatta, cosa
    manca per usare la scheda video. llama_installato: {"varianti": [...]} o None."""
    righe = []
    try:
        with open(os.path.join(casa, "piano.json"), encoding="utf-8") as f:
            misurato = json.load(f)
    except (OSError, ValueError):
        misurato = None
    servono = (p.get("llama") or {}).get("varianti") or []
    mancano = [v for v in servono if v not in ((llama_installato or {}).get("varianti") or [])]
    if misurato and isinstance(misurato.get("modelli"), dict):
        righe.append(f"Misurato il {misurato.get('quando', '?')}:")
        for modello, voce in misurato["modelli"].items():
            scelto = next((m for m in voce.get("modi", []) if m.get("id") == voce.get("scelto")), {})
            m = scelto.get("misura") or {}
            velocita = (f": legge {m['lettura']:g} token/s, scrive {m['scrittura']:g}".replace(".", ",")
                        if m.get("lettura") and m.get("scrittura") else "")
            righe.append(f"  {MODELLI.get(modello, {}).get('nome', modello)} gira con {voce.get('scelto')}{velocita}")
        if misurato.get("impronta") != hw.get("impronta"):
            righe.append("  ATTENZIONE: dopo la misura il PC è cambiato (scheda video, driver o RAM): rifalla con `medagent misura`")
    if mancano:
        righe.append("Per usare la scheda video: `medagent motore installa` (scarica llama.cpp: "
                     + ", ".join(NOMI_VARIANTI.get(v, v) for v in mancano) + "), poi `medagent misura`")
    elif servono and not misurato:
        righe.append("llama.cpp è installato ma questo PC non è ancora stato misurato: `medagent misura`")
    return righe


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--casa", help="la cartella di MedAgent")
    ap.add_argument("--misura", action="store_true", help="misura anche la banda di memoria (un paio di secondi)")
    ap.add_argument("--hardware", help="un file JSON di hardware.py al posto della scansione di questo PC")
    ap.add_argument("--json", action="store_true")
    a = ap.parse_args()
    for flusso in (sys.stdout, sys.stderr):
        try:
            flusso.reconfigure(encoding="utf-8")
        except (AttributeError, ValueError):
            pass
    hardware = _hardware()
    if a.hardware:
        with open(a.hardware, encoding="utf-8") as f:
            hw = json.load(f)
    else:
        hw = hardware.rileva(a.casa, a.misura)
    p = piano(hw)
    if a.json:
        print(json.dumps({"hardware": hw, "piano": p}, ensure_ascii=False, indent=2))
    else:
        print(hardware.rapporto(hw))
        print()
        print(rapporto(p))
        if a.casa:
            spec = importlib.util.spec_from_file_location("motori", os.path.join(os.path.dirname(os.path.abspath(__file__)), "motori.py"))
            motori = importlib.util.module_from_spec(spec)
            spec.loader.exec_module(motori)
            for riga in stato_misura(os.path.abspath(a.casa), hw, p, motori.llama_installato(os.path.abspath(a.casa))):
                print(riga)


if __name__ == "__main__":
    main()
