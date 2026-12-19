#!/usr/bin/env python3
"""motori.py: i motori che fanno girare i modelli: come si installano e come si lanciano.

    motori.py installa --casa DIR [--varianti vulkan,cuda-12.4]   scarica llama.cpp (build fissata);
                                                                  senza varianti, quelle che il piano
                                                                  chiede per questo PC (piano.py)
    motori.py stato --casa DIR                                    cosa c'è e quali schede vede

I motori sono due. "colibri" è il nostro gemma4 nel fork di Colibri: gira sul processore, tiene
in RAM gli esperti del 26B che ci stanno e legge gli altri dal disco. "llama" è llama.cpp
(llama-server): gira anche sulle schede video (CUDA per NVIDIA, Vulkan per tutte, Metal sui Mac)
e sa tenere sulla scheda la parte densa e gli esperti più usati di un modello a esperti.
Tutti e due parlano l'API OpenAI su una porta di 127.0.0.1: il router sta davanti e sceglie.

llama.cpp si scarica dalle sue pubblicazioni su GitHub, in una build fissata qui con l'impronta
SHA-256 di ogni pacchetto: un file diverso da quello provato non si installa. Dalla cartella si
tolgono i programmi che aprono connessioni di rete (tunnel e calcolo distribuito), che a MedAgent
non servono. Solo libreria standard di Python.
"""
import argparse
import hashlib
import importlib.util
import json
import os
import platform
import re
import secrets
import shutil
import subprocess
import sys
import tarfile
import time
import urllib.request
import zipfile

# llama.cpp v1.2.0 (16 dicembre 2026, commit 7b923e60): la build delle sue pubblicazioni
LLAMA_BUILD = "b13368"
LLAMA_URL = "https://github.com/ggml-org/llama.cpp/releases/download/" + LLAMA_BUILD + "/"
# (sistema, architettura, variante) -> pacchetti (nome, byte, SHA-256). Su Windows ogni pacchetto
# è quello del processore più la libreria della sua scheda: più varianti stanno nella stessa cartella.
PACCHETTI = {
    ("Windows", "x86_64", "cpu"): [("llama-b13368-bin-win-cpu-x64.zip", 27446602, "6ddc1b22f4d41c191097cb1474e6ccc64d76f006c2b178cb04c61e64cddc103f")],
    ("Windows", "x86_64", "vulkan"): [("llama-b13368-bin-win-vulkan-x64.zip", 30696248, "77549767d85ad0fa04d8c5823394baad7b24ee032e2f444b065c65d51e125a07")],
    ("Windows", "x86_64", "cuda-12.4"): [("llama-b13368-bin-win-cuda-12.4-x64.zip", 389543210, "3295675782a69300436556f588fc56c3bd09200c6c9a259aca1114c0bcd56654"),
                                         ("cudart-llama-bin-win-cuda-12.4-x64.zip", 391443627, "8c79a9b226de4b3cacfd1f83d24f962d0773be79f1e7b75c6af4ded7e32ae1d6")],
    ("Windows", "x86_64", "cuda-13.5"): [("llama-b13368-bin-win-cuda-13.5-x64.zip", 229711961, "587ec596e095bfdfa796197e47a8cd7116e580bf654d853f46fa5dd6e4efe70e"),
                                         ("cudart-llama-bin-win-cuda-13.5-x64.zip", 426314199, "c2bf4cc202bfbaaa7a0b75f5082457c3811326947bb216059b72839d844e9cba")],
    ("Windows", "arm64", "cpu"): [("llama-b13368-bin-win-cpu-arm64.zip", 15285060, "657c75770f99e64ad1be8714244af0889e68fa77cb12fc080867e497286c7598")],
    ("Windows", "arm64", "vulkan"): [("llama-b13368-bin-win-vulkan-arm64.zip", 18888251, "2ec662c8493b390b331fd7ac5162a7841f8c41555422f30767326817c0947400")],
    ("macOS", "arm64", "metal"): [("llama-b13368-bin-macos-arm64.tar.gz", 17629551, "615d610946ca893197d29d6fe4fced29db4a65aafc06c6883617902cdf8b066c")],
    ("Linux", "x86_64", "cpu"): [("llama-b13368-bin-ubuntu-x64.tar.gz", 24501903, "20bc773e5520fd593df1cd7f51d9845f4b7e565296fbda940db739727358ba83")],
    ("Linux", "x86_64", "vulkan"): [("llama-b13368-bin-ubuntu-vulkan-x64.tar.gz", 29003767, "cf3808175fe69d93f2b5283a9585638603cb61a7b4e6bb7e03fc2f8994ebddd5")],
    ("Linux", "arm64", "cpu"): [("llama-b13368-bin-ubuntu-arm64.tar.gz", 19904357, "d8d87879ea308f4f3e6bfcd2ed2b913e39da20d1da890958607be6aa51494580")],
}
# Tolti dopo l'estrazione: il tunnel verso l'esterno e il calcolo distribuito in rete
DA_TOGLIERE = re.compile(r"^(llama-connect|ggml-rpc-server)(\.exe)?$|^(lib)?ggml-rpc\.(dll|so|dylib)$")
# I GGUF dei modelli, come li scarica l'installatore in modelli/
GGUF = {"medgemma-2-e4b": "medgemma-2-E4B-it-UD-Q4_K_XL.gguf", "medgemma-2-26b": "medgemma-2-26B-A4B-it-UD-Q4_K_XL.gguf"}
RAGIONAMENTO = {"veloce": 256, "clinico": 512}   # il tetto ai token di ragionamento, come nel nostro motore


class ErroreMotore(Exception):
    """Un motore non si installa o non parte; il messaggio è in italiano."""


def sistema_e_arch():
    nome = {"Windows": "Windows", "Darwin": "macOS", "Linux": "Linux"}.get(platform.system(), platform.system())
    m = platform.machine().lower()
    return nome, "x86_64" if m in ("amd64", "x86_64", "x64") else "arm64" if m in ("arm64", "aarch64") else m


# ---------------------------------------------------------------- llama.cpp: installazione

def dir_llama(casa):
    return os.path.join(casa, "llama")


def llama_server(casa):
    return os.path.join(dir_llama(casa), "llama-server.exe" if os.name == "nt" else "llama-server")


def llama_installato(casa):
    """{"build": ..., "varianti": [...]} di ciò che è installato, o None."""
    try:
        with open(os.path.join(dir_llama(casa), "build.json"), encoding="utf-8") as f:
            dati = json.load(f)
    except (OSError, ValueError):
        return None
    return dati if os.path.isfile(llama_server(casa)) and isinstance(dati, dict) else None


def _scarica(url, destinazione, byte, sha, avanti=None):
    """Scarica riprendendo un download interrotto, e verifica lunghezza e impronta."""
    parte = destinazione + ".part"
    for tentativo in range(4):
        fatto = os.path.getsize(parte) if os.path.exists(parte) else 0
        if fatto > byte:
            os.remove(parte)
            fatto = 0
        if fatto < byte:
            richiesta = urllib.request.Request(url, headers={"User-Agent": "medagent", **({"Range": f"bytes={fatto}-"} if fatto else {})})
            try:
                with urllib.request.urlopen(richiesta, timeout=60) as risposta, open(parte, "ab" if fatto and risposta.status == 206 else "wb") as f:
                    if risposta.status != 206:
                        fatto = 0
                    while True:
                        pezzo = risposta.read(1 << 20)
                        if not pezzo:
                            break
                        f.write(pezzo)
                        fatto += len(pezzo)
                        if avanti:
                            avanti(fatto, byte)
            except OSError as e:
                if tentativo == 3:
                    raise ErroreMotore(f"download non riuscito: {url} ({e})")
                time.sleep(3)
                continue
        impronta = hashlib.sha256()
        with open(parte, "rb") as f:
            for pezzo in iter(lambda: f.read(1 << 20), b""):
                impronta.update(pezzo)
        if os.path.getsize(parte) == byte and impronta.hexdigest() == sha:
            os.replace(parte, destinazione)
            return
        os.remove(parte)   # un file diverso da quello provato: non si installa
        if tentativo == 3:
            raise ErroreMotore(f"il file scaricato non è quello atteso (impronta diversa): {url}")
    raise ErroreMotore(f"download non riuscito: {url}")


def _nome_sicuro(nome):
    """Il nome di un file dentro un archivio, senza la cartella di testa; None se esce dalla cartella."""
    parti = [p for p in nome.replace("\\", "/").split("/") if p not in ("", ".")]
    if not parti or ".." in parti or re.match(r"^[A-Za-z]:", parti[0]):
        return None
    if len(parti) > 1 and re.fullmatch(r"llama-b\d+", parti[0]):
        parti = parti[1:]
    return "/".join(parti)


def _estrai(archivio, cartella):
    """Estrae un pacchetto di llama.cpp nella cartella (piatta), saltando i programmi di rete."""
    radice = os.path.realpath(cartella)

    def meta(nome):
        nome = _nome_sicuro(nome)
        if not nome or DA_TOGLIERE.match(os.path.basename(nome)):
            return None
        percorso = os.path.realpath(os.path.join(radice, nome))
        return percorso if percorso.startswith(radice + os.sep) else None
    if archivio.endswith(".zip"):
        with zipfile.ZipFile(archivio) as z:
            for voce in z.infolist():
                percorso = None if voce.is_dir() else meta(voce.filename)
                if percorso:
                    os.makedirs(os.path.dirname(percorso), exist_ok=True)
                    with z.open(voce) as origine, open(percorso, "wb") as f:
                        shutil.copyfileobj(origine, f)
        return
    with tarfile.open(archivio) as t:
        collegamenti = []
        for voce in t:
            percorso = meta(voce.name)
            if not percorso:
                continue
            if voce.isfile():
                os.makedirs(os.path.dirname(percorso), exist_ok=True)
                with t.extractfile(voce) as origine, open(percorso, "wb") as f:
                    shutil.copyfileobj(origine, f)
                os.chmod(percorso, 0o755 if voce.mode & 0o100 else 0o644)
            elif voce.issym() and "/" not in voce.linkname and voce.linkname not in ("", ".", ".."):
                collegamenti.append((percorso, voce.linkname))   # libllama.so -> libllama.so.1, nella stessa cartella
        for percorso, a in collegamenti:
            if DA_TOGLIERE.match(a):
                continue
            if os.path.lexists(percorso):
                os.remove(percorso)
            try:
                os.symlink(a, percorso)
            except OSError:   # dove i collegamenti non si possono creare, una copia
                origine = os.path.join(os.path.dirname(percorso), a)
                if os.path.isfile(origine):
                    shutil.copyfile(origine, percorso)


def installa_llama(casa, varianti, avanti=print):
    """Scarica ed estrae llama.cpp nelle varianti chieste (quelle già installate non si riscaricano)."""
    nome, arch = sistema_e_arch()
    for v in varianti:
        if (nome, arch, v) not in PACCHETTI:
            possibili = sorted(k[2] for k in PACCHETTI if k[:2] == (nome, arch))
            raise ErroreMotore(f"llama.cpp non ha un pacchetto \"{v}\" per {nome} {arch}"
                               + (f" (ci sono: {', '.join(possibili)})" if possibili else ""))
    cartella = dir_llama(casa)
    presente = llama_installato(casa)
    if presente and presente.get("build") != LLAMA_BUILD:
        shutil.rmtree(cartella, ignore_errors=True)   # un'altra build: le librerie non si mescolano
        presente = None
    fatte = list(presente["varianti"]) if presente else []
    os.makedirs(cartella, exist_ok=True)
    scarichi = os.path.join(casa, "scarichi")
    os.makedirs(scarichi, exist_ok=True)
    for v in varianti:
        if v in fatte:
            continue
        if v.startswith("cuda-") and any(f.startswith("cuda-") for f in fatte):
            raise ErroreMotore("due versioni di CUDA non stanno insieme: togli la cartella llama e reinstalla")
        for file, byte, sha in PACCHETTI[(nome, arch, v)]:
            avanti(f"  scarico {file} ({byte / 1e6:.0f} MB)")
            archivio = os.path.join(scarichi, file)
            _scarica(LLAMA_URL + file, archivio, byte, sha)
            _estrai(archivio, cartella)
            os.remove(archivio)
        fatte.append(v)
        with open(os.path.join(cartella, "build.json"), "w", encoding="utf-8") as f:
            json.dump({"build": LLAMA_BUILD, "varianti": fatte}, f)
    try:
        os.rmdir(scarichi)
    except OSError:
        pass
    if not os.path.isfile(llama_server(casa)):
        raise ErroreMotore("nel pacchetto di llama.cpp manca llama-server")
    return {"build": LLAMA_BUILD, "varianti": fatte}


def manca_a_windows(casa):
    """Le librerie Visual C++ di Microsoft che llama.cpp per Windows vuole e che questo PC non ha
    (quasi tutti le hanno già, portate da altri programmi): senza, llama-server non parte."""
    if os.name != "nt":
        return []
    cartelle = [os.path.join(os.environ.get("SystemRoot", r"C:\Windows"), "System32"), dir_llama(casa)]
    return [n for n in ("vcruntime140.dll", "vcruntime140_1.dll", "msvcp140.dll")
            if not any(os.path.isfile(os.path.join(c, n)) for c in cartelle)]


VC_REDIST = "https://aka.ms/vs/17/release/vc_redist.x64.exe"


# ---------------------------------------------------------------- llama.cpp: le schede che vede

def dispositivi_da_elenco(testo):
    """Da `llama-server --list-devices`: [{"id": "Vulkan0", "nome": ..., "totale_gb": ..., "libera_gb": ...}]."""
    trovati = []
    for riga in (testo or "").splitlines():
        m = re.match(r"\s+(\w+):\s+(.*)\s+\((\d+) MiB, (\d+) MiB free\)\s*$", riga)
        if m:
            trovati.append({"id": m.group(1), "nome": m.group(2).strip(), "totale_gb": round(int(m.group(3)) / 1024, 1),
                            "libera_gb": round(int(m.group(4)) / 1024, 1)})
    return trovati


def ambiente_llama(casa, base=None):
    """L'ambiente di llama-server: le sue librerie accanto a lui, e nessuna telemetria o rete sua."""
    ambiente = dict(base if base is not None else os.environ)
    if os.name != "nt":
        chiave = "DYLD_LIBRARY_PATH" if platform.system() == "Darwin" else "LD_LIBRARY_PATH"
        ambiente[chiave] = dir_llama(casa) + (os.pathsep + ambiente[chiave] if ambiente.get(chiave) else "")
    return ambiente


def dispositivi_llama(casa, attesa=40):
    """Le schede che llama.cpp può usare su questo PC, viste da lui (None se non è installato)."""
    if not llama_installato(casa):
        return None
    opzioni = {"creationflags": 0x08000000} if os.name == "nt" else {}
    try:
        r = subprocess.run([llama_server(casa), "--list-devices"], stdin=subprocess.DEVNULL, stdout=subprocess.PIPE,
                           stderr=subprocess.STDOUT, timeout=attesa, env=ambiente_llama(casa), **opzioni)
    except (OSError, subprocess.SubprocessError):
        return []
    return dispositivi_da_elenco(r.stdout.decode("utf-8", "replace"))


def memoria_libera(casa, device):
    """I GB liberi adesso sulla scheda che llama.cpp chiama `device` ("CUDA0"); None se non si sa."""
    if not device:
        return None
    for d in dispositivi_llama(casa) or []:
        if d["id"] == device:
            return d["libera_gb"]
    return None


# ---------------------------------------------------------------- i comandi di avvio

def file_gguf(casa, modello):
    """Il GGUF di un modello: quello che l'importazione di Colibri ha registrato, o quello in modelli/."""
    try:
        with open(os.path.join(casa, "modelli", modello, "gguf.json"), encoding="utf-8") as f:
            percorso = json.load(f).get("gguf")
        if percorso and os.path.isfile(percorso):
            return percorso
    except (OSError, ValueError):
        pass
    percorso = os.path.join(casa, "modelli", GGUF.get(modello, modello + ".gguf"))
    return percorso if os.path.isfile(percorso) else None


def comando_colibri(casa, modello, profilo, porta, ctx, modo):
    """`coli serve` per un modello, come lo ha sempre lanciato il router."""
    coli = os.path.join(casa, "colibri", "c", "coli")
    comando = [sys.executable, coli, "serve", "--model", os.path.join(casa, "modelli", modello), "--ctx", str(ctx),
               "--port", str(porta), "--model-id", modello]
    if modo.get("cap"):
        comando += ["--cap", str(modo["cap"])]
    # Lo stato già letto del prompt di sistema (istruzioni e strumenti, mai il testo dei messaggi)
    # va su disco, così una nuova sessione non lo rilegge: `medagent pulisci` lo cancella.
    cache = os.path.join(casa, "cache")
    os.makedirs(cache, exist_ok=True)
    ambiente = dict(os.environ, GEMMA4_KV_DIR=cache)
    # Il modello veloce legge e usa gli strumenti: il suo ragionamento si ferma a 256 token (il
    # clinico ne ha 512, il tetto del motore), salvo una scelta a mano. Più lungo girava a vuoto.
    if profilo == "veloce" and "GEMMA4_THINK_BUDGET" not in os.environ:
        ambiente["GEMMA4_THINK_BUDGET"] = str(RAGIONAMENTO["veloce"])
    if modo.get("ragionamento") is not None:   # un tetto chiesto dal modo (la misura lo tiene corto)
        ambiente["GEMMA4_THINK_BUDGET"] = str(modo["ragionamento"])
    return comando, _con_ambiente(ambiente, modo)


def _con_ambiente(ambiente, modo):
    """Le variabili d'ambiente che un modo aggiunge o, con None, toglie (per le prove e la misura)."""
    for nome, valore in (modo.get("ambiente") or {}).items():
        if valore is None:
            ambiente.pop(nome, None)
        else:
            ambiente[nome] = str(valore)
    return ambiente


def comando_llama(casa, modello, profilo, porta, ctx, modo, chiave):
    """llama-server per un modello, secondo il modo scelto dal piano.

    Ascolta solo su 127.0.0.1, senza la sua pagina di chat e senza l'elenco delle conversazioni in
    corso, con una chiave che conosce solo il router: senza, una pagina web aperta nel browser
    potrebbe interrogare il modello. Un contesto fisso (altrimenti llama.cpp lo riduce da sé per
    far stare il modello sulla scheda), una conversazione alla volta, lo stesso tetto al
    ragionamento del nostro motore. Quanti strati e quali esperti vanno sulla scheda lo decide
    llama.cpp dalla memoria libera in quel momento; il modo dice solo su quale scheda e come.

    La cache degli esperti fa eccezione: la build fissata (v1.2.0) non ha ancora l'opzione che la
    dimensiona da sé (--moe-cache-fit è del giorno dopo), quindi la misura in MiB la dà il piano.
    Ogni opzione usata qui è controllata sul programma vero da prova_llama_vero.py."""
    gguf = file_gguf(casa, modello)
    if not gguf:
        raise ErroreMotore(f"non trovo il file GGUF di {modello} in {os.path.join(casa, 'modelli')}")
    comando = [llama_server(casa), "-m", gguf, "--alias", modello, "--host", "127.0.0.1", "--port", str(porta),
               "-c", str(ctx), "-np", "1", "--no-ui", "--no-slots", "--offline",
               "--cache-ram", str(modo.get("cache_ram_mb", 0)),
               "--reasoning", "off",
               "--reasoning-budget", str(modo["ragionamento"] if modo.get("ragionamento") is not None else RAGIONAMENTO.get(profilo, 512))]
    if modo.get("fili"):
        comando += ["-t", str(modo["fili"])]
    if modo.get("dispositivo") == "cpu":
        comando += ["--device", "none"]
    elif modo.get("device"):
        comando += ["--device", modo["device"]]
    if modo.get("margine_mb"):
        comando += ["--fit-target", str(modo["margine_mb"])]
    esperti = modo.get("esperti")
    if esperti == "cache" and modo.get("cache_mb"):
        # Tutti gli esperti in RAM, i più usati copiati in una cache sulla scheda. Con "carica" gli
        # esperti si leggono in memoria bloccata (none) o con letture dirette (dio): è ciò che fa
        # andare la cache al massimo con CUDA, se la RAM libera basta.
        comando += ["--cpu-moe", "--moe-cache-mib", str(int(modo["cache_mb"]))]
        if modo.get("carica"):
            comando += ["--load-mode", modo["carica"]]
    elif esperti in ("cache", "ram"):   # la parte densa sulla scheda, tutti gli esperti in RAM
        comando += ["--cpu-moe"]
    comando += [str(a) for a in modo.get("argomenti", [])]
    ambiente = ambiente_llama(casa)
    ambiente["LLAMA_API_KEY"] = chiave
    return comando, _con_ambiente(ambiente, modo)


def argomenti_accettati(comando, ambiente=None, attesa=60):
    """(sì o no, perché no): se llama-server accetta tutti gli argomenti di un comando. Con
    --version in coda li legge tutti e poi esce senza caricare niente: un'opzione che quella build
    non ha, o un valore che non conosce, è un errore subito e non un modello che non parte."""
    opzioni = {"creationflags": 0x08000000} if os.name == "nt" else {}
    try:
        r = subprocess.run(list(comando) + ["--version"], stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                           timeout=attesa, env=ambiente, **opzioni)
    except (OSError, subprocess.SubprocessError) as e:
        return False, str(e)
    if r.returncode == 0:
        return True, ""
    righe = [x.strip() for x in r.stdout.decode("utf-8", "replace").splitlines() if x.strip()]
    errore = next((x for x in righe if x.lower().startswith("error")), righe[-1] if righe else f"uscita {r.returncode}")
    return False, errore


def nuova_chiave():
    return secrets.token_urlsafe(24)


def comando(casa, modello, profilo, porta, ctx, modo, chiave=""):
    """(comando, ambiente) per accendere un modello nel modo dato."""
    if modo.get("motore") == "llama":
        if not llama_installato(casa):
            raise ErroreMotore("llama.cpp non è installato (medagent motore installa)")
        return comando_llama(casa, modello, profilo, porta, ctx, modo, chiave)
    return comando_colibri(casa, modello, profilo, porta, ctx, modo)


# ---------------------------------------------------------------- riga di comando

def _accanto(nome):
    spec = importlib.util.spec_from_file_location(nome, os.path.join(os.path.dirname(os.path.abspath(__file__)), nome + ".py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


def main():
    p = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    p.add_argument("azione", choices=("installa", "stato"))
    p.add_argument("--casa", required=True)
    p.add_argument("--varianti", default="", help="separate da virgole: cpu, vulkan, cuda-12.4, cuda-13.5, metal")
    a = p.parse_args()
    a.casa = os.path.abspath(a.casa)
    for flusso in (sys.stdout, sys.stderr):
        try:
            flusso.reconfigure(encoding="utf-8")
        except (AttributeError, ValueError):
            pass
    try:
        if a.azione == "installa":
            varianti = [v.strip() for v in a.varianti.split(",") if v.strip()]
            if not varianti:   # quelle che servono a questo PC, dalla scansione
                hardware, piano = _accanto("hardware"), _accanto("piano")
                proposta = piano.piano(hardware.rileva(a.casa))
                varianti = (proposta.get("llama") or {}).get("varianti") or []
                if not varianti:
                    print("Su questo PC llama.cpp non serve: i modelli girano sul processore con il nostro motore.")
                    for nota in proposta["note"]:
                        print(f"Nota: {nota}")
                    return
                grandi = sum(b for v in varianti for _, b, _ in PACCHETTI.get(sistema_e_arch() + (v,), []))
                print(f"Per questo PC: {', '.join(varianti)} ({grandi / 1e6:.0f} MB da scaricare)")
            fatto = installa_llama(a.casa, varianti)
            print(f"llama.cpp {fatto['build']} installato in {dir_llama(a.casa)} ({', '.join(fatto['varianti'])}).")
            print("Ora `medagent misura` prova i modelli su questo PC e sceglie come farli girare.")
        presente = llama_installato(a.casa)
        if not presente:
            print("llama.cpp non è installato.")
            return
        print(f"llama.cpp {presente['build']}: {', '.join(presente['varianti'])}")
        mancanti = manca_a_windows(a.casa)
        if mancanti:
            print(f"ATTENZIONE: su questo PC mancano le librerie Visual C++ di Microsoft ({', '.join(mancanti)}): senza, "
                  f"llama.cpp non parte. Si installano da {VC_REDIST} (serve un amministratore); poi rilancia questo comando.")
            return
        viste = dispositivi_llama(a.casa)
        for d in viste or []:
            print(f"  {d['id']}: {d['nome']} ({d['totale_gb']:g} GB, {d['libera_gb']:g} liberi)")
        if not viste:
            print("  nessuna scheda video che llama.cpp possa usare: girerebbe sul processore")
    except ErroreMotore as e:
        sys.exit(f"Errore: {e}")


if __name__ == "__main__":
    main()
