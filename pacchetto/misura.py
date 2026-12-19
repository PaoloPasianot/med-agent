#!/usr/bin/env python3
"""misura.py: prova sul PC vero i modi del piano e tiene, per ogni modello, quelli che rispondono
giusto, dal più veloce.

    misura.py --casa DIR [--porta 8000] [--ctx 8192] [--modello ID] [--modo ID] [--scheda-gb N] [--token 120]

    --prepara                 ciò che fa l'installatore: se il PC ha una scheda video che vale la
                              prova, scarica llama.cpp nei pacchetti che servono e misura; se è già
                              stato misurato così com'è, non rifà niente; senza scheda non fa niente
    --modo llama-cuda-cache   riprova un modo solo, e lo rimette in ordine tra quelli già misurati
    --scheda-gb 8             prova come se la scheda video avesse solo 8 GB liberi: per vedere su una
                              scheda grande come andrebbe una piccola; non tocca piano.json

Il piano (piano.py) dice in quali modi un modello può girare su questo PC, ma le sue velocità
sono stime. Qui ogni modo si accende davvero, uno alla volta, e riceve la stessa richiesta: un
referto di laboratorio finto di cui elencare i valori fuori norma. Si misurano l'accensione, la
lettura del prompt e la scrittura, e si controlla la risposta: un modo che scrive in fretta ma
non ritrova i valori del referto (una scheda con un driver difettoso può farlo) è scartato.
I modi si ordinano dal tempo di un lavoro tipico (un referto: 900 token letti, 300 scritti), e
il risultato va in piano.json, che il router legge alla prossima accensione. Va rifatto quando
cambia il PC (una scheda aggiunta, un driver aggiornato): `medagent hardware` lo dice.

Durante la misura i modelli sono spenti: un modello acceso occuperebbe RAM e scheda. Per un
modello ci vogliono da uno a qualche minuto per modo, soprattutto per leggerlo dal disco. Il
ragionamento in prova è tenuto corto (64 token): un modello che si mettesse a ragionare a lungo,
sul processore, allungherebbe la prova di minuti. Il registro del motore di ogni prova resta in
log/misura-MODELLO-MODO.log, e di un modo che non parte si vedono subito le ultime righe.
Solo libreria standard di Python.
"""
import argparse
import http.client
import importlib.util
import json
import os
import re
import secrets
import shutil
import subprocess
import sys
import time

QUI = os.path.dirname(os.path.abspath(__file__))
LETTI_TIPICI, SCRITTI_TIPICI = 900, 300   # il lavoro tipico: un referto letto e commentato
RAGIONAMENTO_IN_PROVA = 64                # il tetto ai token di ragionamento durante una prova

# Un referto finto. I valori con l'asterisco sono quelli che la risposta deve ritrovare.
REFERTO = """LABORATORIO DI PROVA - DOCUMENTO FINTO PER LA MISURA DI MEDAGENT

REFERTO DI LABORATORIO
Paziente: PROVA PAZIENTE        Sesso: M        Nato il: 01/01/1950
Data prelievo: 12/11/2026 07:42 Data referto: 12/11/2026

ESAME                            RISULTATO    U.M.             VALORI DI RIFERIMENTO
EMATOLOGIA
  Globuli bianchi (WBC)             6,84      10^3/uL          4,00 - 10,00
  Globuli rossi (RBC)               3,92 *    10^6/uL          4,50 - 5,90
  Emoglobina (HGB)                  11,2 *    g/dL             13,5 - 17,5
  Ematocrito (HCT)                  34,1 *    %                40,0 - 52,0
  MCV                               87,0      fL               80,0 - 98,0
  Piastrine (PLT)                   212       10^3/uL          150 - 400
CHIMICA CLINICA
  Glicemia                          138 *     mg/dL            70 - 100
  Emoglobina glicata (HbA1c)        58 *      mmol/mol         20 - 42
  Creatinina                        1,48 *    mg/dL            0,70 - 1,20
  eGFR (CKD-EPI)                    47 *      mL/min/1,73m2    > 60
  Sodio                             139       mmol/L           136 - 145
  Potassio                          5,3 *     mmol/L           3,5 - 5,1
  Colesterolo totale                184       mg/dL            < 200
  Colesterolo HDL                   41        mg/dL            > 40
  Colesterolo LDL                   118 *     mg/dL            < 100
  Trigliceridi                      126       mg/dL            < 150
  AST (GOT)                         24        U/L              < 40
  ALT (GPT)                         31        U/L              < 41
  TSH                               2,31      mUI/L            0,27 - 4,20
  Ferritina                         18 *      ng/mL            30 - 400
ESAME URINE
  Proteine                          30 *      mg/dL            assenti
  Glucosio                          assente                    assente

I valori contrassegnati con * sono fuori dall'intervallo di riferimento.
"""
FUORI_NORMA = ("3,92", "11,2", "34,1", "138", "58", "1,48", "47", "5,3", "118", "18", "30")
IN_NORMA = ("6,84", "87,0", "212", "139", "184", "126", "2,31")
SISTEMA = ("Prova numero {numero}. Sei l'assistente di un medico. Rispondi in italiano. "
           "Non inventare dati che non sono nel documento.")
COMPITO = ("Referto:\n```\n{referto}```\n\nElenca i valori fuori dall'intervallo di riferimento, uno per riga, nel formato "
           "«esame: valore unità». Solo l'elenco, senza commenti.")


def accanto(nome):
    spec = importlib.util.spec_from_file_location(nome, os.path.join(QUI, nome + ".py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


def messaggi():
    # Un numero diverso a ogni prova, proprio in testa: nessun motore può riusare la lettura di un'altra prova
    return [{"role": "system", "content": SISTEMA.format(numero=secrets.randbelow(10**9))},
            {"role": "user", "content": COMPITO.format(referto=REFERTO)}]


def richiesta(porta, modello, chiave, max_token, da_mandare=None):
    """Manda la richiesta di prova (o i messaggi dati) e restituisce (testo, token letti, token
    scritti, secondi fino al primo token, secondi di scrittura)."""
    corpo = json.dumps({"model": modello, "messages": da_mandare or messaggi(), "stream": True, "max_tokens": max_token,
                        "temperature": 0, "stream_options": {"include_usage": True}})
    intestazioni = {"Content-Type": "application/json"}
    if chiave:
        intestazioni["Authorization"] = "Bearer " + chiave
    c = http.client.HTTPConnection("127.0.0.1", porta, timeout=3600)
    inizio = time.time()
    c.request("POST", "/v1/chat/completions", body=corpo, headers=intestazioni)
    r = c.getresponse()
    if r.status != 200:
        dettaglio = r.read().decode("utf-8", "replace")[:300]
        c.close()
        raise RuntimeError(f"il motore ha risposto {r.status}: {dettaglio}")
    testo, uso, primo = [], None, None
    for riga in r:
        riga = riga.decode("utf-8", "replace").strip()
        if not riga.startswith("data: ") or riga == "data: [DONE]":
            continue
        dati = json.loads(riga[6:])
        if "error" in dati:
            raise RuntimeError(f"errore dal motore: {dati['error']}")
        uso = dati.get("usage") or uso
        for scelta in dati.get("choices", []):
            delta = scelta.get("delta", {})
            if (delta.get("content") or delta.get("reasoning_content")) and primo is None:
                primo = time.time()
            if delta.get("content"):
                testo.append(delta["content"])
    fine = time.time()
    c.close()
    if not uso or primo is None:
        raise RuntimeError("il motore non ha scritto niente")
    return "".join(testo), uso.get("prompt_tokens", 0), uso.get("completion_tokens", 0), primo - inizio, fine - primo


def giudica(testo):
    """(giusta?, perché no): la risposta deve ritrovare i valori fuori norma del referto, non
    quelli in norma, e non essere un carattere ripetuto (ciò che scrive un motore guasto)."""
    if re.search(r"(.)\1{30,}", testo) or len(set(testo)) < 12:
        return False, "risposta senza senso (caratteri ripetuti)"
    trovati = sum(1 for v in FUORI_NORMA if re.search(r"(?<![\d,.])" + re.escape(v) + r"(?![\d,])", testo))
    sbagliati = sum(1 for v in IN_NORMA if re.search(r"(?<![\d,.])" + re.escape(v) + r"(?![\d,])", testo))
    if trovati < 5:
        return False, f"ritrova solo {trovati} degli {len(FUORI_NORMA)} valori fuori norma del referto di prova"
    if sbagliati > 2:
        return False, f"elenca come fuori norma {sbagliati} valori che non lo sono"
    return True, ""


def tempo_tipico(lettura, scrittura):
    """I secondi di un lavoro tipico a queste velocità."""
    if not lettura or not scrittura:
        return None
    return round(LETTI_TIPICI / lettura + SCRITTI_TIPICI / scrittura, 1)


def riscalda(porta, modello, chiave, lungo=False):
    """Una prima richiesta, perché il modello arrivi in memoria prima della misura. Conta solo che
    il motore risponda: in pochi token può non aver ancora scritto niente che si veda (il 26B apre
    spesso un ragionamento), e non è un errore.

    Su una scheda video la prima lettura di un prompt lungo paga cose che si fanno una volta sola
    (la memoria per un blocco grande): lì il riscaldamento è lungo quanto la prova, e costa meno di
    un secondo. Sul processore resta breve: una seconda lettura lunga raddoppierebbe l'attesa."""
    try:
        richiesta(porta, modello, chiave, 8, None if lungo else [{"role": "user", "content": "Rispondi solo: ok"}])
    except RuntimeError as e:
        if "non ha scritto niente" not in str(e):
            raise


def coda_del_registro(percorso, righe=12):
    """Le ultime righe del registro di un motore, per dire perché non è partito."""
    try:
        with open(percorso, encoding="utf-8", errors="replace") as f:
            testo = [r.rstrip()[:300] for r in f.read().splitlines() if r.strip()]
    except OSError:
        return []
    return testo[-righe:]


def prova_modo(router, voce, casa, porta, ctx, modo, max_token, registra):
    """Accende il modello in un modo, lo misura e lo spegne. Restituisce la misura."""
    # In prova: il ragionamento corto, e per il nostro motore niente stato del turno di sistema su
    # disco (ogni prova ha un prompt suo: resterebbero solo file inutili).
    di_prova = dict(modo, ragionamento=RAGIONAMENTO_IN_PROVA, ambiente=dict(modo.get("ambiente") or {}, GEMMA4_KV_DIR=None))
    motore = router.Motore(voce, casa, porta, ctx, "", registra, [di_prova])
    registro = os.path.join(casa, "log", f"misura-{voce['id']}-{modo['id']}.log")
    # Quanta memoria della scheda prende davvero il modo: la libera prima di accenderlo e a modello acceso
    sulla_scheda = modo["motore"] == "llama" and modo.get("dispositivo") != "cpu"
    libera_prima = router.motori.memoria_libera(casa, modo.get("device")) if sulla_scheda else None
    usata = None
    inizio, esito = time.time(), None
    try:
        if not motore.avvia():
            esito = {"ok": False, "errore": motore.errore or "non è partito"}
        else:
            avvio = time.time() - inizio
            riscalda(motore.porta, motore.id, motore.chiave, lungo=sulla_scheda)
            testo, letti, scritti, t_lettura, t_scrittura = richiesta(motore.porta, motore.id, motore.chiave,
                                                                      max_token + RAGIONAMENTO_IN_PROVA + 16)
            if libera_prima is not None:
                libera_ora = router.motori.memoria_libera(casa, modo.get("device"))
                usata = round(libera_prima - libera_ora, 1) if libera_ora is not None else None
    except (OSError, RuntimeError, ValueError) as e:
        esito = {"ok": False, "errore": str(e)}
    finally:
        motore.ferma()
        try:
            shutil.copyfile(motore._file_log(), registro)   # il prossimo modo lo sovrascriverebbe
        except OSError:
            pass
    if esito:
        esito["errore"] = esito["errore"].replace(motore._file_log(), registro)
        esito["registro"] = coda_del_registro(registro)
        return esito
    lettura = round(letti / t_lettura, 1) if t_lettura > 0 else None
    scrittura = round((scritti - 1) / t_scrittura, 2) if t_scrittura > 0 and scritti > 1 else None
    giusta, perche = giudica(testo)
    misurato = {"ok": giusta and bool(lettura and scrittura), "errore": perche, "avvio_s": round(avvio, 1), "lettura": lettura,
                "scrittura": scrittura, "letti": letti, "scritti": scritti, "tipico_s": tempo_tipico(lettura, scrittura)}
    if usata is not None:
        misurato["scheda_usata_gb"] = usata
    return misurato


def ordina(modi):
    """I modi che hanno risposto giusto, dal lavoro tipico più breve; il nostro motore sul
    processore resta comunque in fondo, come ultima risorsa."""
    buoni = sorted((m for m in modi if m.get("misura", {}).get("ok")), key=lambda m: m["misura"]["tipico_s"])
    if not any(m["motore"] == "colibri" for m in buoni):
        buoni += [m for m in modi if m["motore"] == "colibri"][:1]
    return buoni


def leggi_misurato(casa):
    try:
        with open(os.path.join(casa, "piano.json"), encoding="utf-8") as f:
            dati = json.load(f)
    except (OSError, ValueError):
        return {}
    return dati if isinstance(dati, dict) and isinstance(dati.get("modelli"), dict) else {}


def misura(casa, porta=8000, ctx=8192, solo=None, max_token=120, stampa=print, solo_modo=None, scheda_gb=None, rilevato=None):
    """Scansione, piano, prove; scrive piano.json e lo restituisce.

    solo: si prova solo quel modello; gli altri restano com'erano, se il PC è lo stesso di allora.
    solo_modo: si prova solo quel modo, e il risultato si unisce a quelli già in piano.json.
    scheda_gb: come se la scheda avesse solo quei GB liberi; il risultato va in
    log/misura-scheda-NNgb.json e piano.json non si tocca.
    rilevato: (hardware, piano) già letti da chi chiama, per non rifare e ristampare la scansione."""
    hardware, piano, motori, router = accanto("hardware"), accanto("piano"), accanto("motori"), accanto("router")
    if rilevato:
        hw, p = rilevato
    else:
        hw = hardware.rileva(casa, misura=True)
        p = piano.piano(hw, scheda_gb)
        stampa(hardware.rapporto(hw))
        stampa("")
    ridotta = bool(p["scheda"] and p["scheda"].get("ridotta_da_gb"))
    if scheda_gb and not ridotta:
        stampa(f"Non posso provare una scheda da {scheda_gb:g} GB: serve una scheda dedicata con più memoria libera di così.")
        return {"modelli": {}}
    if ridotta:
        stampa(f"PROVA: come se la scheda avesse {_n(p['scheda']['utile_gb'])} GB liberi (ne ha {_n(p['scheda']['ridotta_da_gb'])}). "
               "Il calcolo resta quello della scheda vera: la scrittura del 26B, che dipende dalla RAM, somiglia a quella "
               "di una scheda piccola; la lettura del prompt viene più veloce. piano.json non cambia.")
    # I modelli accesi si spengono: occuperebbero la RAM e la scheda che si vogliono misurare
    subprocess.run([sys.executable, "-I", os.path.join(QUI, "router.py"), "ferma", "--casa", casa, "--porta", str(porta)],
                   stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    installato = motori.llama_installato(casa)
    viste = motori.dispositivi_llama(casa) if installato else []
    registro = open(os.path.join(casa, "log", "misura.log"), "a", encoding="utf-8")

    def registra(riga):
        registro.write(time.strftime("%Y-%m-%d %H:%M:%S ") + riga + "\n")
        registro.flush()
    # Misurando una parte sola (un modello, un modo) il resto resta com'era, ma solo se la misura di
    # prima è di questo stesso PC: con una scheda o un driver cambiati non vale più.
    prima = leggi_misurato(casa) if (solo or solo_modo) and not ridotta else {}
    if prima and prima.get("impronta") != hw["impronta"]:
        stampa("Dopo la misura precedente il PC è cambiato: il resto di quella misura non vale più, conviene rifarla tutta.")
        prima = {}
    risultato = {"versione": piano.VERSIONE, "quando": time.strftime("%Y-%m-%d %H:%M"), "impronta": hw["impronta"],
                 "llama": installato["build"] if installato else None,
                 "scheda": p["scheda"], "modelli": dict(prima.get("modelli") or {})}
    trovato = False
    for voce in router.CATALOGO:
        modello = voce["id"]
        if solo and modello != solo:
            continue
        if not os.path.isfile(os.path.join(casa, "modelli", modello, "config.json")):
            continue
        da_provare = [m for m in p["modelli"][modello]["modi"] if not solo_modo or m["id"] == solo_modo]
        if not da_provare:
            continue
        trovato = True
        stampa(f"{piano.MODELLI[modello]['nome']}:")
        provati = []
        for modo in da_provare:
            modo = dict(modo)
            if modo["motore"] == "llama":
                if not installato or modo["variante"] not in installato["varianti"]:
                    nome = piano.NOMI_VARIANTI.get(modo["variante"], modo["variante"])
                    modo["misura"] = {"ok": False, "errore": f"llama.cpp ({nome}) non è installato: medagent motore installa"}
                elif modo["dispositivo"] != "cpu":
                    modo["device"] = piano.risolvi_device(modo, viste)
                    if not modo["device"]:
                        modo["misura"] = {"ok": False, "errore": "llama.cpp non vede la scheda con questo pacchetto (driver?)"}
            if "misura" not in modo:
                stampa(f"  provo {modo['id']} ({modo['perche']})...")
                modo["misura"] = prova_modo(router, voce, casa, porta + 20, ctx, modo, max_token, registra)
            m = modo["misura"]
            if m.get("lettura") and m.get("scrittura"):
                esito = (f"legge {m['lettura']:g} token/s, scrive {m['scrittura']:g}; accensione {m['avvio_s']:g} s; "
                         f"un referto tipico in {m['tipico_s']:g} s"
                         + (f"; {m['scheda_usata_gb']:g} GB di scheda" if m.get("scheda_usata_gb") is not None else "")).replace(".", ",")
                stampa(f"  {modo['id']:18s} {esito}" + ("" if m["ok"] else f" -- SCARTATO: {m['errore']}"))
            else:
                stampa(f"  {modo['id']:18s} non provato: {m['errore']}")
                for riga in m.get("registro") or []:
                    stampa(f"      | {riga}")
            provati.append(modo)
        # Con un modo solo riprovato, gli altri restano com'erano nella misura precedente
        vecchia = ((prima.get("modelli") or {}).get(modello) or {}) if solo_modo else {}
        riprovati = {m["id"] for m in provati}
        tutti = provati + [m for m in vecchia.get("modi") or [] if m.get("id") not in riprovati]
        buoni = ordina(tutti)
        scartati = [{"id": m["id"], "perche": m["misura"].get("errore", "")} for m in provati if m not in buoni]
        scartati += [x for x in vecchia.get("scartati") or [] if x.get("id") not in riprovati]
        risultato["modelli"][modello] = {"scelto": buoni[0]["id"], "modi": buoni, "scartati": scartati}
        scelto = buoni[0]
        stampa(f"  -> {scelto['id']}" + ("" if scelto.get("misura", {}).get("ok") else " (non misurato: è l'ultima risorsa)"))
    registro.close()
    if solo_modo and not trovato:
        stampa(f"Nessun modello installato ha un modo \"{solo_modo}\" su questo PC (medagent hardware li elenca).")
        return {"modelli": {}}
    destinazione = os.path.join(casa, "log", f"misura-scheda-{scheda_gb:g}gb.json") if ridotta else os.path.join(casa, "piano.json")
    with open(destinazione + ".tmp", "w", encoding="utf-8") as f:
        json.dump(risultato, f, indent=1)   # solo ASCII: si legge uguale con qualunque programma
    os.replace(destinazione + ".tmp", destinazione)
    risultato["scritto"] = destinazione
    for nota in p["note"]:
        stampa(f"Nota: {nota}")
    return risultato


def _n(numero):
    return f"{numero:g}".replace(".", ",")


def prepara(casa, porta=8000, ctx=8192, stampa=print):
    """Ciò che fa l'installatore dopo aver installato i modelli: mette al lavoro la scheda video, se c'è.

    Mostra com'è fatto il PC e il piano. Se il piano non chiede llama.cpp (nessuna scheda che valga
    la prova) non fa altro. Altrimenti scarica i pacchetti di llama.cpp che mancano e misura i
    modelli installati, a meno che il PC sia già stato misurato così com'è (stessa scheda, stessi
    driver, stessa versione di llama.cpp): rilanciare l'installatore non rifà una misura di minuti.
    Con MEDAGENT_SCHEDA=no si salta tutto. Restituisce cosa è successo: "saltato", "niente",
    "non riuscito", "già misurato" o "misurato"."""
    hardware, piano, motori, router = accanto("hardware"), accanto("piano"), accanto("motori"), accanto("router")
    hw = hardware.rileva(casa, misura=True)
    p = piano.piano(hw)
    stampa(hardware.rapporto(hw))
    stampa("")
    stampa(piano.rapporto(p))
    stampa("")
    misurato = leggi_misurato(casa)
    file_piano = os.path.join(casa, "piano.json")
    if not p.get("llama"):
        if misurato and misurato.get("impronta") != hw["impronta"]:
            # una misura fatta quando il PC aveva una scheda che ora non c'è più: non vale
            try:
                os.remove(file_piano)
                stampa("La misura di prima era di un PC con un'altra scheda video: la tolgo, i modelli girano sul processore.")
            except OSError:
                pass
        return "niente"
    if os.environ.get("MEDAGENT_SCHEDA", "").strip().lower() in ("no", "0"):
        stampa("MEDAGENT_SCHEDA=no: la scheda video resta com'è. Per metterla al lavoro: medagent motore installa, poi medagent misura.")
        return "saltato"
    varianti = p["llama"]["varianti"]
    try:
        presente = motori.llama_installato(casa)
        mancano = [v for v in varianti if not presente or presente.get("build") != motori.LLAMA_BUILD or v not in presente["varianti"]]
        if mancano:
            sistema = motori.sistema_e_arch()
            mb = sum(b for v in mancano for _, b, _ in motori.PACCHETTI.get(sistema + (v,), [])) / 1e6
            stampa(f"Su questo PC i modelli possono girare anche con llama.cpp (vedi il piano sopra): lo scarico "
                   f"({', '.join(piano.NOMI_VARIANTI.get(v, v) for v in mancano)}; {mb:.0f} MB).")
            motori.installa_llama(casa, varianti, avanti=stampa)
        senza = motori.manca_a_windows(casa)
        if senza:
            stampa(f"Su questo PC mancano le librerie Visual C++ di Microsoft ({', '.join(senza)}): senza, llama.cpp non parte. "
                   f"Si installano da {motori.VC_REDIST} (serve un amministratore); poi: medagent misura. "
                   "Intanto i modelli girano sul processore.")
            return "non riuscito"
    except motori.ErroreMotore as e:
        stampa(f"Non riesco a installare llama.cpp ({e}). I modelli girano comunque sul processore; "
               "per riprovare: medagent motore installa, poi medagent misura.")
        return "non riuscito"
    installati = [v["id"] for v in router.CATALOGO if os.path.isfile(os.path.join(casa, "modelli", v["id"], "config.json"))]
    attuale = bool(misurato) and misurato.get("impronta") == hw["impronta"] and misurato.get("versione") == piano.VERSIONE \
        and misurato.get("llama") == motori.LLAMA_BUILD
    da_misurare = [m for m in installati if not attuale or m not in misurato["modelli"]]
    if not da_misurare:
        stampa(f"Questo PC è già stato misurato così com'è ({misurato.get('quando', '?')}): niente da rifare. "
               "Per rifarlo comunque: medagent misura.")
        return "già misurato"
    stampa("Ora provo i modelli su questo PC in ognuno dei modi del piano, e tengo per ognuno il più veloce "
           "che risponde giusto: qualche minuto.")
    if attuale:   # un modello aggiunto dopo: si misura solo quello, gli altri restano
        for modello in da_misurare:
            misura(casa, porta, ctx, solo=modello, stampa=stampa, rilevato=(hw, p))
    else:
        misura(casa, porta, ctx, stampa=stampa, rilevato=(hw, p))
    return "misurato"


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--casa", required=True)
    ap.add_argument("--porta", type=int, default=8000)
    ap.add_argument("--ctx", type=int, default=8192)
    ap.add_argument("--modello", help="solo questo modello (medgemma-2-e4b o medgemma-2-26b)")
    ap.add_argument("--prepara", action="store_true", help="per l'installatore: scarica llama.cpp e misura, se il PC ha una scheda adatta")
    ap.add_argument("--modo", help="solo questo modo (per esempio llama-cuda-cache), unito alla misura già fatta")
    ap.add_argument("--scheda-gb", type=float, help="come se la scheda video avesse solo questi GB liberi; non tocca piano.json")
    ap.add_argument("--token", type=int, default=120, help="i token scritti nella prova")
    a = ap.parse_args()
    a.casa = os.path.abspath(a.casa)
    os.makedirs(os.path.join(a.casa, "log"), exist_ok=True)
    for flusso in (sys.stdout, sys.stderr):
        try:
            flusso.reconfigure(encoding="utf-8")
        except (AttributeError, ValueError):
            pass
    if a.prepara:
        # Dentro l'installatore: qualunque cosa vada storta qui, l'installazione è riuscita lo stesso
        try:
            esito = prepara(a.casa, a.porta, a.ctx, lambda riga: print(riga, flush=True))
        except Exception as e:
            print(f"La scheda video non è stata messa al lavoro ({type(e).__name__}: {e}). I modelli girano comunque sul "
                  "processore; per riprovare: medagent motore installa, poi medagent misura.", flush=True)
            return
        if esito == "misurato":
            print(f"\nScritto {os.path.join(a.casa, 'piano.json')}: i modelli si accenderanno così.")
        return
    risultato = misura(a.casa, a.porta, a.ctx, a.modello, a.token, lambda riga: print(riga, flush=True), a.modo, a.scheda_gb)
    if not risultato["modelli"]:
        sys.exit("Niente da misurare." if a.modo or a.scheda_gb else "Nessun modello installato da misurare.")
    if risultato["scritto"].endswith("piano.json"):
        print(f"\nScritto {risultato['scritto']}: i modelli si accenderanno così.")
    else:
        print(f"\nScritto {risultato['scritto']} (una prova: piano.json non è cambiato).")


if __name__ == "__main__":
    main()
