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


# --- la trascrizione a pezzi, con un modello finto che si ferma al limite sopra una certa lunghezza

def trascrizione(testo, massimo, soglia):
    chiesti = []

    def chiedi(pezzo):
        chiesti.append(pezzo)
        prima = next((r.strip() for r in pezzo.splitlines() if r.strip()), "")
        return f"ESAMI:\nPezzo {len(chiesti)} | {len(pezzo)}\nDIAGNOSI:\n{prima}", "length" if len(pezzo) > soglia else "stop"

    voci, troncato = scheda.trascrivi(testo, chiedi, massimo)
    return {"testo": testo, "massimo": massimo, "soglia": soglia, "chiesti": [len(c) for c in chiesti], "voci": voci, "troncato": troncato}


# --- la scrittura guidata, con una tastiera finta

tastiera = carica("tastiera")


class TastieraFinta:
    def __init__(self):
        self.battuto, self.suoni = [], 0
        self.liberi, self.programma, self.titolo, self.errore = True, "gestionale.exe", "Cartella clinica", None

    def scrivi(self, testo):
        if self.errore:
            raise OSError(self.errore)
        self.battuto.append(["testo", testo])

    def tasto(self, nome):
        if self.errore:
            raise OSError(self.errore)
        self.battuto.append(["tasto", nome])

    def rilasciati(self):
        return self.liberi

    def in_primo_piano(self):
        return self.programma, self.titolo

    def suono(self):
        self.suoni += 1


def scrittura(nome, comandi):
    """Esegue i comandi su una Scrittura vera e annota lo stato dopo ognuno."""
    finta = TastieraFinta()
    s = tastiera.Scrittura(finta)
    passi = []
    for comando in comandi:
        cosa, errore = comando[0], None
        try:
            if cosa == "tastiera":
                for chiave, valore in comando[1].items():
                    setattr(finta, chiave, valore)
            elif cosa == "attiva":
                s.attiva(*comando[1:])
            elif cosa == "aggiorna":
                s.aggiorna(comando[1], comando[2])
            elif cosa == "vai":
                s.vai(comando[1])
            else:
                getattr(s, cosa)()
        except ValueError as e:
            errore = str(e)
        passi.append({"comando": comando, "errore": errore, "stato": s.stato(), "battuto": [list(b) for b in finta.battuto],
                      "suoni": finta.suoni})
    return {"nome": nome, "passi": passi}


def voce(riga, nome, risultato, unita="", riferimento="", data="03/11/2026"):
    return {"riga": riga, "nome": nome, "risultato": risultato, "unita": unita, "riferimento": riferimento, "data": data}


VOCI = [voce(0, "Emoglobina", "13,8", "g/dL", "13,5 - 17,5"), voce(2, "Glicemia", "92", "mg/dL", "70 - 100"),
        voce(5, "Creatinina", "1,48", "mg/dL", "0,70 - 1,20")]
ROSSI = {"nome": "ROSSI MARIO", "codice_fiscale": "RSSMRA50E03H501S"}


def prova(funzione, *argomenti):
    try:
        return [funzione(*argomenti), None]
    except ValueError as e:
        return [None, str(e)]


MODELLI = ("{risultato}", "  {risultato}{TAB} ", "{nome}{TAB}{risultato}{INVIO}", "{risultato} {unita}", "valore: {risultato}{GIU}", "",
           "   ", "{TAB}", "testo e basta", "{risultato", "risultato}", "{sconosciuto}", "{risultato}{tab}", "{}{risultato}", "x" * 201,
           "{data}{SU}{DESTRA}{SINISTRA}{riferimento}", "{risultato}{{", "{ris{ultato}}")
STRANA = voce(7, "  Proteine\ttotali ", " 7,1\n\n", "g/dL\x00\x07", "", "")
battitura = {
    "modelli": [[m] + prova(tastiera.controlla_modello, m) for m in MODELLI],
    "passi": [{"modello": m, "voce": v, "passi": [list(p) for p in tastiera.passi(m, v)], "anteprima": tastiera.anteprima(m, v)}
              for m in ("{risultato}", "{nome}{TAB}{risultato}{INVIO}", "{risultato} {unita}{GIU}", "{data}{SU}{riferimento}{DESTRA}{SINISTRA}",
                        "valore: {risultato}", "{}{risultato}")
              for v in (VOCI[0], STRANA)],
    "tasti": [[t] + prova(tastiera.analizza_tasto, t) for t in (
        "ctrl+alt+v", "Ctrl + Alt + V", "f9", "F24", "f25", "shift+f1", "maiusc+7", "win+alt+k", "control+0", "v", "ctrl", "ctrl+alt",
        "ctrl+alt+è", "ctrl+tab", "", "alt+f0", "ctrl+shift+alt+win+z")],
    "mostra": [[t, tastiera.mostra_tasto(t)] for t in ("ctrl+alt+v", "f9", "maiusc+7", "win+shift+k", "Control + F12")],
    "titoli": [[n, t, tastiera.nome_nel_titolo(n, t)] for n, t in (
        ("ROSSI MARIO", "Millewin - Rossi Mario (12/05/1950)"), ("ROSSI MARIO", "Millewin - Bianchi Luca"), ("ROSSI MARIO", "Scheda di Rossi"),
        ("ROSSI MARIO", ""), (None, "Millewin"), ("", "Millewin"), ("D'ANGELO NICOLÒ", "cartella: d angelo nicolo"),
        ("DE LUCA A.", "De Luca"), ("Rossi", "ROSSINI GIOACHINO"))],
    "scritture": [
        scrittura("tutto di seguito", [["attiva", "a1", VOCI, "{risultato}{TAB}", ROSSI, "esami.pdf", True], ["premi"],
                                       ["tastiera", {"titolo": "Millewin - Rossi Mario"}], ["premi"], ["premi"], ["premi"], ["salta"]]),
        scrittura("senza conferma del paziente", [["attiva", "a1", VOCI, "{risultato}", ROSSI, "esami.pdf", False], ["premi"], ["salta"],
                                                    ["indietro"]]),
        scrittura("niente da scrivere o modello sbagliato", [["attiva", "a1", [], "{risultato}", ROSSI, "esami.pdf", True],
                                                             ["attiva", "a1", VOCI, "{TAB}", ROSSI, "esami.pdf", True],
                                                             ["attiva", "a1", VOCI, "{risultato}", None, "", True], ["premi"]]),
        scrittura("un altro programma", [["attiva", "a2", VOCI, "{nome}{TAB}{risultato}{INVIO}", ROSSI, "esami.pdf", True], ["premi"],
                                         ["tastiera", {"programma": "winword.exe", "titolo": "Documento1 - Word"}], ["premi"], ["sblocca"],
                                         ["premi"], ["tastiera", {"programma": "gestionale.exe"}], ["premi"],
                                         ["tastiera", {"programma": ""}], ["premi"]]),
        scrittura("tasti premuti e Windows che rifiuta", [["attiva", "a3", VOCI, "{risultato}", ROSSI, "esami.pdf", True],
                                                         ["tastiera", {"liberi": False}], ["premi"], ["tastiera", {"liberi": True}],
                                                         ["tastiera", {"errore": "SendInput ha accettato 0 eventi su 2, errore 5"}], ["premi"],
                                                         ["tastiera", {"errore": None}], ["premi"]]),
        scrittura("salta, indietro, vai", [["attiva", "a4", VOCI, "{risultato}", ROSSI, "esami.pdf", True], ["salta"], ["premi"], ["indietro"],
                                           ["indietro"], ["indietro"], ["vai", 5], ["premi"], ["vai", 99], ["salta"], ["vai", 0], ["premi"]]),
        scrittura("la scheda cambia mentre si scrive", [["attiva", "a5", VOCI, "{risultato}", ROSSI, "esami.pdf", True], ["premi"],
                                                         ["aggiorna", [VOCI[0], voce(2, "Glicemia", "95", "mg/dL"), VOCI[2]], "{risultato}{TAB}"],
                                                         ["premi"], ["aggiorna", [VOCI[0]], "{risultato}"], ["premi"],
                                                         ["aggiorna", [VOCI[0], voce(9, "TSH", "2,1")], "{risultato}"], ["premi"],
                                                         ["aggiorna", [], "{risultato}"], ["premi"]]),
        scrittura("ferma e riparti", [["premi"], ["aggiorna", VOCI, "{risultato}"], ["vai", 2],
                                      ["attiva", "a6", VOCI, "{risultato}", ROSSI, "esami.pdf", True], ["premi"], ["ferma"], ["premi"],
                                      ["attiva", "a7", VOCI[1:], "{risultato}", {"nome": "VERDI ANNA"}, "lettera.pdf", True],
                                      ["tastiera", {"titolo": "Verdi Anna - cartella"}], ["premi"]]),
    ],
}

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
    "trascrizioni": [trascrizione(t, m, soglia) for t, m, soglia in (
        (LUNGO, 7000, 10 ** 9), (LUNGO, 7000, 4000), (LUNGO, 7000, 100), (LUNGO, 3000, 2000), ("x" * 5000, 7000, 1000),
        ("riga corta\n" * 100, 7000, 500), ("riga\n" * 400, 7000, 900), ("Glicemia      92   mg/dL\n\n" * 200, 2000, 1800))],
    "battitura": battitura,
}
with open(os.path.join(QUI, "schede.json"), "w", encoding="utf-8") as f:
    json.dump(tutto, f, ensure_ascii=False, indent=1)
print(len(casi), "casi;", sum(len(c["scheda"]["esami"]) for c in casi), "esami;", os.path.getsize(os.path.join(QUI, "schede.json")) // 1024, "KB")
print("documenti letti:", [c["nome"][10:] for c in casi if c["nome"].startswith("documento ")])
