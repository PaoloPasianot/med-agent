#!/usr/bin/env python3
"""genera_schede.py: scrive schede.json, i casi con cui le prove confrontano la versione .NET
della scheda con quella Python che oggi funziona (pacchetto/scheda.py).

Ogni caso ha gli ingressi (testo del documento, trascrizione del modello) e quello che scheda.py
ne ricava. Le prove .NET devono ottenere lo stesso. Si rilancia quando cambia scheda.py:

    python3 tests/MedAgent.Core.Tests/Dati/genera_schede.py
"""
import datetime
import importlib.util
import json
import os

QUI = os.path.dirname(os.path.abspath(__file__))
PACCHETTO = os.path.normpath(os.path.join(QUI, "..", "..", "..", "pacchetto"))
OGGI = datetime.date(2026, 12, 17)


def carica(nome, cartella=PACCHETTO):
    spec = importlib.util.spec_from_file_location(nome, os.path.join(cartella, nome + ".py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


scheda = carica("scheda")
leggi = carica("leggi")
finti = carica("finti", os.path.join(PACCHETTO, "prove"))

casi = []


def caso(nome, testo, risposta, formato="", note=(), ocr=False):
    voci = scheda.interpreta(risposta)
    s = scheda.componi(voci, testo, formato, list(note), ocr, OGGI)
    casi.append({"nome": nome, "testo": testo, "risposta": risposta, "formato": formato, "note": list(note), "ocr": ocr,
                 "voci": voci, "scheda": s, "da_controllare": [list(v) for v in scheda.da_controllare(s)]})


# I documenti finti del pacchetto, con le trascrizioni del modello finto.
for file in sorted(os.listdir(os.path.join(PACCHETTO, "prove", "documenti"))):
    try:
        d = leggi.leggi_documento(os.path.join(PACCHETTO, "prove", "documenti", file))
    except RuntimeError:
        continue   # qui manca il programma che legge quel formato (OCR, pdftotext)
    caso("documento " + file, d.testo, finti.trascrizione(d.testo), d.formato, d.note, d.ocr)

# Casi scritti apposta, uno per ramo del codice.
caso("segni del laboratorio",
     "Sodio 131 L mmol/L 136 - 145\nGlobuli rossi (RBC) 3,92 * 10^6/uL 4,50 - 5,90\nPotassio 5,9 ↑ mmol/L 3,5 - 5,1\n"
     "Ferritina 12 ng/mL *\nDiuresi 1,5 L nelle 24 ore\nProteine 30 mg/dL assenti\nGlucosio assente (assente)",
     "ESAMI:\nSodio | 131 L | mmol/L | 136 - 145\nGlobuli rossi (RBC) | 3,92 * | 10^6/uL | 4,50 - 5,90\n"
     "Potassio | 5,9 | mmol/L | 3,5 - 5,1\nFerritina | 12 | * ng/mL |\nDiuresi | 1,5 L\nProteine | 30 | mg/dL | assenti\n"
     "Glucosio | assente | assente | assente")
caso("valore e unità in una colonna, valori non accanto al nome, valori inventati",
     "Alla dimissione peso 68 kg, pressione arteriosa 118/70 mmHg. Potassio 4,4 mmol/L. Creatinina 1,2.\nGlicemia: vedi allegato. 98 mg/dL",
     "ESAMI:\npeso | 68 kg\npressione arteriosa | 118/70 mmHg | - | -\npotassio | 4,4 mmol/L |\nGlicemia | 1,2 | mg/dL | 70 - 100\n"
     "Colesterolo | 245 | mg/dL | < 200\nEsame senza risultato | | |\nTSH | < 0,01 | mUI/L | 0,27 - 4,20")
caso("intervalli scritti in tanti modi",
     "A 5 (da 3 a 7)\nB 9 (tra 3 e 7)\nC 250 fino a 200\nD 4 inferiore a 5\nE 61 superiore a 60\nF 100 < 100\nG 100 <= 100\n"
     "H 2.310 (1.000 - 3.000)\nI 1.234,5 max 1.000\nL 7 3÷7\nM 0,5 min. 1\nN 12 ≥ 12\nO 3 (vedi nota)",
     "ESAMI:\nA | 5 | | da 3 a 7\nB | 9 | | tra 3 e 7\nC | 250 | | fino a 200\nD | 4 | | inferiore a 5\nE | 61 | | superiore a 60\n"
     "F | 100 | | < 100\nG | 100 | | <= 100\nH | 2.310 | | 1.000 - 3.000\nI | 1.234,5 | | max 1.000\nL | 7 | | 3÷7\n"
     "M | 0,5 | | min. 1\nN | 12 | | ≥ 12\nO | 3 | | vedi nota")
caso("virgola persa dall'OCR", "Emoglobina 112 g/dL 13,5 - 17,5\nTSH 2,31 mUI/L 0,27 - 4,20\nSodio 14 mmol/L 136 - 145",
     "ESAMI:\nEmoglobina | 112 | g/dL | 13,5 - 17,5\nTSH | 2,31 | mUI/L | 0,27 - 4,20\nSodio | 14 | mmol/L | 136 - 145",
     "pdf", ["testo letto con l'OCR"], True)
caso("nome a capo nei PDF",
     "Globuli bianchi      6,84      10^3/uL     4,00 - 10,00\n(WBC)\nGlobuli rossi   3,92 *  10^6/uL  4,50 - 5,90\n(RBC)",
     "ESAMI:\nGlobuli bianchi (WBC) | 6,84 | 10^3/uL | 4,00 - 10,00\nGlobuli rossi (RBC) | 3,92 | 10^6/uL | 4,50 - 5,90")
LETTERA = ("OSPEDALE DI PROVA - Medicina interna\nLettera di dimissione del 28/10/2026\n"
           "Paziente: VERDI ANNA, nata il 14/02/1943, codice fiscale VRDNNA43B54X000O\n"
           "Diagnosi: scompenso cardiaco in cardiopatia ischemica; diabete mellito tipo 2.\n"
           "Terapia alla dimissione: Furosemide 25 mg 1 cp al mattino; Metformina 500 mg: SOSPESA; Bisoprololo 2,5 mg 1 cp.\n"
           "Si consiglia controllo cardiologico tra 30 giorni e dieta iposodica.")
TRASCRITTA = ("```\n**TIPO:** lettera di dimissione\nDATA: 28/10/2026\n**PAZIENTE**: VERDI ANNA\nNATO: 14/02/1943\n"
              "STRUTTURA: OSPEDALE DI PROVA - Medicina interna\nESAMI:\nnessuno\nDIAGNOSI:\n- scompenso cardiaco in cardiopatia ischemica\n"
              "- diabete mellito tipo 2\n* insufficienza renale cronica\nTERAPIE:\n1. Furosemide 25 mg | 1 cp al mattino\n"
              "2. Metformina 500 mg | SOSPESA\n3) Bisoprololo 2,5 mg | una compressa la sera\n4. Ramipril 5 mg | -\nCONSIGLI:\n"
              "controllo cardiologico tra 30 giorni\nDieta povera di sale\ncontrollo tra 60 giorni\n```")
caso("lettera con grassetti, elenchi e voci riscritte o inventate", LETTERA, TRASCRITTA, "testo")
caso("data di nascita diversa dal codice fiscale", LETTERA, TRASCRITTA.replace("14/02/1943", "14/02/1953"))
caso("senza codice fiscale", LETTERA.replace(", codice fiscale VRDNNA43B54X000O", ""), TRASCRITTA)
caso("senza data di nascita trascritta", LETTERA, TRASCRITTA.replace("NATO: 14/02/1943", "NATO: non indicata"))
caso("codice fiscale scritto male", LETTERA.replace("VRDNNA43B54X000O", "VRDNNA43B54X000A"), TRASCRITTA)
caso("due codici fiscali", LETTERA + "\nAccompagnata dal figlio (C.F. RSSMRA50E03H501S).", TRASCRITTA)
caso("senza nome e con data sbagliata", LETTERA, TRASCRITTA.replace("**PAZIENTE**: VERDI ANNA", "PAZIENTE: -").replace("DATA: 28/10/2026", "DATA: 29/10/2026"))
caso("nome che nel documento non c'è", LETTERA, TRASCRITTA.replace("VERDI ANNA", "BIANCHI LUCIA"))
caso("risposta vuota", "Documento senza dati.", "Non ho trovato niente da trascrivere.")
caso("sezioni scritte in tanti modi",
     "Visita del 03/11/2026. PA 130/80. Diagnosi: ipertensione arteriosa. Terapia: Amlodipina 5 mg 1 cp/die. Controllo tra 6 mesi.",
     "## TIPO: referto specialistico\n> DATA : 03/11/2026\n- PAZIENTE: n.d.\nNATO: /\nSTRUTTURA: non specificata nel documento\n"
     "ESAMI:\n`PA | 130/80`\nDIAGNOSI: ipertensione arteriosa\nTERAPIE:\n• Amlodipina 5 mg | 1 cp/die |\nCONSIGLI: Controllo tra 6 mesi\nvoce assente nel documento\nNOTE: da ignorare")

ESAME = dict(casi[1]["scheda"]["esami"][2])
correzioni = []
for nuovo in ("5,2", " 5,9 ", "3", "assente", "6.1"):
    correzioni.append({"esame": dict(ESAME), "risultato": nuovo, "corretto": scheda.correggi_esame(dict(ESAME), nuovo)})
doppia = scheda.correggi_esame(scheda.correggi_esame(dict(ESAME), "7"), "5,9")
correzioni.append({"esame": scheda.correggi_esame(dict(ESAME), "7"), "risultato": "5,9", "corretto": doppia})

LUNGO = "\n\n".join(f"Paragrafo {i}\n" + "riga di testo\n" * 30 for i in range(20))
tutto = {
    "oggi": OGGI.isoformat(),
    "casi": casi,
    "intervalli": [[r, scheda.intervallo(r)] for r in (
        "4,00 - 10,00", "< 100", "> 60", "<= 5", ">= 12", "≤ 5", "≥ 12", "da 3 a 7", "tra 3,5 e 5,1", "fino a 200", "inferiore a 5",
        "minore di 5", "superiore a 60", "maggiore di 60", "oltre 60", "max 1.000", "max. 40", "min 1", "min. 1", "3÷7", "3 – 7", "3 — 7",
        "3 a 7", "7 - 3", "assente", "", "vedi nota", "1.000 - 3.000", "1.234,5 - 2.000,0", "-5 - 5", "< di 10", "> a 2", "0,27-4,20",
        "  13,5 - 17,5  ", "Fino A 200", "2.310", "< 2.310")],
    "numeri": [[t, scheda._numero(t)] for t in (
        "11,2", "11.2", "138", "-3", "-3,5", "1.234,5", "1.234.567", "2.310", "12.345", "1 234", " 7 ", "", "abc", "118/70", "< 5", "5,", "1,2,3",
        "1.234.567,89", "0,0", "007")],
    "codici": [{"cf": cf, "valido": scheda.cf_valido(cf),
                "nascita": (lambda n: [n[0].isoformat() if n[0] else None, n[1]])(scheda.cf_nascita(cf, OGGI)) if scheda._CF.fullmatch(cf.upper()) else None}
               for cf in ("VRDNNA43B54X000O", "RSSMRA50E03H501S", "VRDNNA43B54X000A", "vrdnna43b54x000o", "RSSMRA30E03H501D",
                          "RSSMRA5LE03H501H", "BNCLCU99B31F205X", "TROPPOCORTO", "RSSMRA27A01H501C")],
    "nel_testo": [[t, scheda.codici_fiscali(t)] for t in (
        "cf VRDNNA43B54X000O e di nuovo vrdnna43b54x000o, poi RSSMRA50E03H501S e uno sbagliato VRDNNA43B54X000A", "nessuno qui",
        "attaccatoVRDNNA43B54X000Oinsieme")],
    "pezzi": [{"testo": t, "massimo": m, "pezzi": scheda.a_pezzi(t, m)} for t, m in (
        (LUNGO, 7000), (LUNGO, 3000), ("corto", 7000), ("x" * 2500, 1000), ("riga\n" * 400, 500), ("a\n\n" * 300 + "fine", 400),
        ("uno\n\n\n\ndue\n" * 200, 333), ("   \n\n  ", 5))],
    "per_il_modello": [[t, scheda.per_il_modello(t)] for t in ("Globuli bianchi      6,84   10^3/uL  4,00", "a  b", "a\u00a0\u00a0\u00a0\u00a0b")],
    "unioni": [{"parti": [scheda.interpreta(a), scheda.interpreta(b)], "unite": scheda.unisci([scheda.interpreta(a), scheda.interpreta(b)])}
               for a, b in (("TIPO: esami\nESAMI:\nA | 1\nB | 2\nDIAGNOSI:\nuna", "TIPO: altro\nPAZIENTE: ROSSI\nESAMI:\nB | 2\nC | 3"),)],
    "correzioni": correzioni,
}
with open(os.path.join(QUI, "schede.json"), "w", encoding="utf-8") as f:
    json.dump(tutto, f, ensure_ascii=False, indent=1)
print(len(casi), "casi;", sum(len(c["scheda"]["esami"]) for c in casi), "esami;", os.path.getsize(os.path.join(QUI, "schede.json")) // 1024, "KB")
print("documenti letti:", [c["nome"][10:] for c in casi if c["nome"].startswith("documento ")])
