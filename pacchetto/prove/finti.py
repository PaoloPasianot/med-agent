"""finti.py: un modello e una tastiera finti, per provare la finestra senza MedGemma e senza Windows.

Il "modello" risponde con trascrizioni già scritte, scelte dal contenuto del documento; quella
della lettera di dimissione ha degli errori messi apposta (un valore di un altro esame, uno che
non esiste, una diagnosi inventata), per vedere i segni di controllo. La tastiera ricorda cosa
avrebbe battuto. Li usano prova_finestra.py e finestra_di_prova.py.
"""
import importlib.util
import os

QUI = os.path.dirname(os.path.abspath(__file__))
DOC = os.path.join(QUI, "documenti")


def carica(nome):
    spec = importlib.util.spec_from_file_location(nome, os.path.join(QUI, "..", nome + ".py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


ESAMI = """TIPO: referto di laboratorio
DATA: 12/11/2026
PAZIENTE: ROSSI MARIO
NATO: 03/05/1950
STRUTTURA: AZIENDA SANITARIA DI PROVA - Laboratorio analisi
ESAMI:
Globuli bianchi (WBC) | 6,84 | 10^3/uL | 4,00 - 10,00
Globuli rossi (RBC) | 3,92 | 10^6/uL | 4,50 - 5,90
Emoglobina (HGB) | 11,2 | g/dL | 13,5 - 17,5
Ematocrito (HCT) | 34,1 | % | 40,0 - 52,0
Piastrine (PLT) | 212 | 10^3/uL | 150 - 400
Glicemia | 138 | mg/dL | 70 - 100
Emoglobina glicata (HbA1c) | 58 | mmol/mol | 20 - 42
Creatinina | 1,48 | mg/dL | 0,70 - 1,20
eGFR (CKD-EPI) | 47 | mL/min/1,73m2 | > 60
Potassio | 5,3 | mmol/L | 3,5 - 5,1
Colesterolo LDL | 118 | mg/dL | < 100
TSH | 2,31 | mUI/L | 0,27 - 4,20
Glucosio urinario | assente | | assente
DIAGNOSI:
TERAPIE:
CONSIGLI:
"""

# Con tre errori messi apposta: l'emoglobina ha il valore del potassio, l'NT-proBNP ha due cifre
# scambiate, la terza diagnosi nel documento non c'è.
LETTERA = """TIPO: lettera di dimissione
DATA: 28/10/2026
PAZIENTE: VERDI ANNA
NATO: 14/02/1943
STRUTTURA: OSPEDALE DI PROVA - S.O.C. Medicina Interna
ESAMI:
peso | 68 | kg |
pressione arteriosa | 118/70 | mmHg |
creatinina | 1,62 | mg/dL |
potassio | 4,4 | mmol/L |
emoglobina | 4,4 | g/dL |
NT-proBNP | 2480 | pg/mL |
DIAGNOSI:
Scompenso cardiaco acuto in cardiopatia ischemica cronica (FE 35%)
Fibrillazione atriale permanente
Broncopneumopatia cronica ostruttiva
TERAPIE:
Furosemide 25 mg | 2 compresse ore 8, 1 compressa ore 14
Bisoprololo 2,5 mg | 1 compressa ore 8
Metformina | SOSPESA per riduzione della funzione renale
CONSIGLI:
Controllo di creatinina, elettroliti ed emocromo tra 7 giorni
"""

VISITA = """TIPO: referto specialistico
DATA: 04/12/2026
PAZIENTE: BIANCHI GIUSEPPE
NATO: 22/12/1961
STRUTTURA:
ESAMI:
Pressione arteriosa | 152/94 | mmHg |
Frequenza cardiaca | 68 | bpm |
DIAGNOSI:
ipertensione arteriosa non a target
TERAPIE:
amlodipina | 10 mg, 1 compressa al mattino
CONSIGLI:
controllo tra 3 mesi
"""


def trascrizione(testo):
    """La risposta del modello finto per un documento, scelta da quel che c'è scritto."""
    if "LETTERA DI DIMISSIONE" in testo:
        return LETTERA
    if "visita cardiologica" in testo:
        return VISITA
    return ESAMI


def estrattore(leggi, scheda, attesa=0.0, spento=None, coda=None):
    """Una funzione `estrai` per la coda: legge davvero il documento, ma lo fa "trascrivere" al
    modello finto. `spento` è una lista: se contiene qualcosa, il modello risulta spento."""
    import time

    def estrai(percorso, su_righe):
        if spento:
            raise coda.Spento()
        documento = leggi.leggi_documento(percorso)

        def chiedi(pezzo):
            risposta = trascrizione(pezzo)
            for i in range(1, risposta.count("\n") + 1):   # le righe arrivano una alla volta
                su_righe(i)
                time.sleep(attesa / max(risposta.count("\n"), 1))
            return risposta, "stop"

        risultato = scheda.da_documento(documento, chiedi, 7000, os.path.basename(percorso))
        mostrabile = leggi.originale(percorso)
        return risultato, documento.testo, mostrabile[1] if mostrabile else None

    return estrai


class TastieraFinta:
    """Una tastiera che non batte: ricorda cosa avrebbe scritto, e in quale programma."""

    def __init__(self, programma="millewin.exe", titolo="Millewin - ROSSI MARIO 03/05/1950"):
        self.programma, self.titolo = programma, titolo
        self.battuto, self.suoni, self.premuti, self.non_registrati = [], 0, False, []
        self.azioni = {}

    def in_primo_piano(self):
        return self.programma, self.titolo

    def rilasciati(self, attesa=2.0):
        return not self.premuti

    def scrivi(self, testo):
        self.battuto.append(testo)

    def tasto(self, nome):
        self.battuto.append(f"<{nome}>")

    def suono(self):
        self.suoni += 1

    def ascolta(self, azioni):
        self.azioni = dict(azioni)
        return self.non_registrati

    def premi(self, combinazione):
        """Come se il medico premesse la combinazione."""
        self.azioni[combinazione]()

    def smetti(self):
        pass
