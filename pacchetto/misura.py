#!/usr/bin/env python3
"""misura.py: prova sul PC vero i modi del piano e tiene, per ogni modello, quelli che rispondono
giusto, dal più veloce.

    misura.py --casa DIR [--porta 8000] [--ctx 8192] [--modello ID] [--token 120]

Il piano (piano.py) dice in quali modi un modello può girare su questo PC, ma le sue velocità
sono stime. Qui ogni modo si accende davvero, uno alla volta, e riceve la stessa richiesta: un
referto di laboratorio finto di cui elencare i valori fuori norma. Si misurano l'accensione, la
lettura del prompt e la scrittura, e si controlla la risposta: un modo che scrive in fretta ma
non ritrova i valori del referto (una scheda con un driver difettoso può farlo) è scartato.
I modi si ordinano dal tempo di un lavoro tipico (un referto: 900 token letti, 300 scritti), e
il risultato va in piano.json, che il router legge alla prossima accensione. Va rifatto quando
cambia il PC (una scheda aggiunta, un driver aggiornato): `medagent hardware` lo dice.

Durante la misura i modelli sono spenti: un modello acceso occuperebbe RAM e scheda. Per un
modello ci vogliono da uno a qualche minuto per modo, soprattutto per leggerlo dal disco.
Solo libreria standard di Python.
"""
import argparse
import http.client
import importlib.util
import json
import os
import re
import secrets
import subprocess
import sys
import time

QUI = os.path.dirname(os.path.abspath(__file__))
LETTI_TIPICI, SCRITTI_TIPICI = 900, 300   # il lavoro tipico: un referto letto e commentato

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
SISTEMA = ("Sei l'assistente di un medico. Rispondi in italiano. Non inventare dati che non sono nel documento. "
           "Prova numero {numero}.")
COMPITO = ("Referto:\n```\n{referto}```\n\nElenca i valori fuori dall'intervallo di riferimento, uno per riga, nel formato "
           "«esame: valore unità». Solo l'elenco, senza commenti.")


def accanto(nome):
    spec = importlib.util.spec_from_file_location(nome, os.path.join(QUI, nome + ".py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


def messaggi():
    # Un numero diverso a ogni prova, in testa: nessun motore può riusare la lettura di una prova precedente
    return [{"role": "system", "content": SISTEMA.format(numero=secrets.randbelow(10**9))},
            {"role": "user", "content": COMPITO.format(referto=REFERTO)}]


def richiesta(porta, modello, chiave, max_token):
    """Manda la richiesta di prova e restituisce (testo, token letti, token scritti, secondi fino al
    primo token, secondi di scrittura)."""
    corpo = json.dumps({"model": modello, "messages": messaggi(), "stream": True, "max_tokens": max_token,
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


def prova_modo(router, voce, casa, porta, ctx, modo, max_token, registra):
    """Accende il modello in un modo, lo misura e lo spegne. Restituisce la misura."""
    motore = router.Motore(voce, casa, porta, ctx, "", registra, [modo])
    inizio = time.time()
    try:
        if not motore.avvia():
            return {"ok": False, "errore": motore.errore or "non è partito"}
        avvio = time.time() - inizio
        richiesta(motore.porta, motore.id, motore.chiave, 4)   # una prima richiesta breve: il modello arriva in memoria
        testo, letti, scritti, t_lettura, t_scrittura = richiesta(motore.porta, motore.id, motore.chiave, max_token)
    except (OSError, RuntimeError, ValueError) as e:
        return {"ok": False, "errore": str(e)}
    finally:
        motore.ferma()
    lettura = round(letti / t_lettura, 1) if t_lettura > 0 else None
    scrittura = round((scritti - 1) / t_scrittura, 2) if t_scrittura > 0 and scritti > 1 else None
    giusta, perche = giudica(testo)
    return {"ok": giusta and bool(lettura and scrittura), "errore": perche, "avvio_s": round(avvio, 1), "lettura": lettura,
            "scrittura": scrittura, "letti": letti, "scritti": scritti, "tipico_s": tempo_tipico(lettura, scrittura)}


def ordina(modi):
    """I modi che hanno risposto giusto, dal lavoro tipico più breve; il nostro motore sul
    processore resta comunque in fondo, come ultima risorsa."""
    buoni = sorted((m for m in modi if m.get("misura", {}).get("ok")), key=lambda m: m["misura"]["tipico_s"])
    if not any(m["motore"] == "colibri" for m in buoni):
        buoni += [m for m in modi if m["motore"] == "colibri"][:1]
    return buoni


def misura(casa, porta=8000, ctx=8192, solo=None, max_token=120, stampa=print):
    """Scansione, piano, prove; scrive piano.json e lo restituisce."""
    hardware, piano, motori, router = accanto("hardware"), accanto("piano"), accanto("motori"), accanto("router")
    hw = hardware.rileva(casa, misura=True)
    p = piano.piano(hw)
    stampa(hardware.rapporto(hw))
    stampa("")
    # I modelli accesi si spengono: occuperebbero la RAM e la scheda che si vogliono misurare
    subprocess.run([sys.executable, "-I", os.path.join(QUI, "router.py"), "ferma", "--casa", casa, "--porta", str(porta)],
                   stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    installato = motori.llama_installato(casa)
    viste = motori.dispositivi_llama(casa) if installato else []
    registro = open(os.path.join(casa, "log", "misura.log"), "a", encoding="utf-8")

    def registra(riga):
        registro.write(time.strftime("%Y-%m-%d %H:%M:%S ") + riga + "\n")
        registro.flush()
    risultato = {"versione": piano.VERSIONE, "quando": time.strftime("%Y-%m-%d %H:%M"), "impronta": hw["impronta"],
                 "scheda": p["scheda"], "modelli": {}}
    for voce in router.CATALOGO:
        modello = voce["id"]
        if solo and modello != solo:
            continue
        if not os.path.isfile(os.path.join(casa, "modelli", modello, "config.json")):
            continue
        stampa(f"{piano.MODELLI[modello]['nome']}:")
        provati = []
        for modo in p["modelli"][modello]["modi"]:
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
                         f"un referto tipico in {m['tipico_s']:g} s").replace(".", ",")
                stampa(f"  {modo['id']:18s} {esito}" + ("" if m["ok"] else f" -- SCARTATO: {m['errore']}"))
            else:
                stampa(f"  {modo['id']:18s} non provato: {m['errore']}")
            provati.append(modo)
        buoni = ordina(provati)
        risultato["modelli"][modello] = {"scelto": buoni[0]["id"], "modi": buoni,
                                         "scartati": [{"id": m["id"], "perche": m["misura"].get("errore", "")}
                                                      for m in provati if m not in buoni]}
        scelto = buoni[0]
        stampa(f"  -> {scelto['id']}" + ("" if scelto.get("misura", {}).get("ok") else " (non misurato: è l'ultima risorsa)"))
    registro.close()
    temporaneo = os.path.join(casa, "piano.json.tmp")
    with open(temporaneo, "w", encoding="utf-8") as f:
        json.dump(risultato, f, ensure_ascii=False, indent=1)
    os.replace(temporaneo, os.path.join(casa, "piano.json"))
    for nota in p["note"]:
        stampa(f"Nota: {nota}")
    return risultato


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--casa", required=True)
    ap.add_argument("--porta", type=int, default=8000)
    ap.add_argument("--ctx", type=int, default=8192)
    ap.add_argument("--modello", help="solo questo modello (medgemma-2-e4b o medgemma-2-26b)")
    ap.add_argument("--token", type=int, default=120, help="i token scritti nella prova")
    a = ap.parse_args()
    a.casa = os.path.abspath(a.casa)
    os.makedirs(os.path.join(a.casa, "log"), exist_ok=True)
    for flusso in (sys.stdout, sys.stderr):
        try:
            flusso.reconfigure(encoding="utf-8")
        except (AttributeError, ValueError):
            pass
    risultato = misura(a.casa, a.porta, a.ctx, a.modello, a.token, lambda riga: print(riga, flush=True))
    if not risultato["modelli"]:
        sys.exit("Nessun modello installato da misurare.")
    print(f"\nScritto {os.path.join(a.casa, 'piano.json')}: i modelli si accenderanno così.")


if __name__ == "__main__":
    main()
