#!/usr/bin/env python3
"""Le prove di leggi.py e scheda.py sui documenti finti di prove/documenti. Senza modello.

    python3 pacchetto/prove/prova.py

Le prove dell'OCR si saltano se tesseract non c'è; quelle dei PDF se mancano pdftotext e pypdf.
"""
import datetime
import importlib.util
import os
import shutil
import unittest

QUI = os.path.dirname(os.path.abspath(__file__))
DOC = os.path.join(QUI, "documenti")


def carica(nome):
    spec = importlib.util.spec_from_file_location(nome, os.path.join(QUI, "..", nome + ".py"))
    modulo = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(modulo)
    return modulo


leggi, scheda = carica("leggi"), carica("scheda")
OGGI = datetime.date(2026, 12, 16)
HA_PDF = bool(shutil.which("pdftotext") or importlib.util.find_spec("pypdf"))
HA_OCR = bool(shutil.which("tesseract") and shutil.which("pdftoppm"))

# Una riga di tabella: le celle separate da tabulazioni, anche quella vuota del segno.
RIGA_NORMALE = "Globuli bianchi (WBC)\t6,84\t\t10^3/uL\t4,00 - 10,00"
RIGA_SEGNATA = "Creatinina\t1,48\t*\tmg/dL\t0,70 - 1,20"
RIGA_VUOTA = "Glucosio urinario\tassente\t\t\tassente"


class Lettura(unittest.TestCase):
    def tabella(self, nome, formato):
        d = leggi.leggi_documento(os.path.join(DOC, nome))
        self.assertEqual(d.formato, formato)
        for riga in (RIGA_NORMALE, RIGA_SEGNATA, RIGA_VUOTA):
            self.assertIn(riga, d.testo.split("\n"), f"{nome}: manca la riga {riga!r}")
        self.assertIn("Codice fiscale: RSSMRA50E03X000I", d.testo)
        self.assertIn("Città di prova: è già così, perché più giù non c'è.", d.testo)   # le accentate
        self.assertIn("AZIENDA SANITARIA DI PROVA", d.testo)                            # l'intestazione
        self.assertEqual(d.testo.count("AZIENDA SANITARIA DI PROVA"), 1)
        self.assertFalse(d.ocr)
        return d

    def test_docx(self):
        self.tabella("esami-tabella.docx", "docx")

    def test_doc(self):
        self.tabella("esami-tabella.doc", "doc")

    def test_rtf(self):
        self.tabella("esami-tabella.rtf", "rtf")

    def test_odt(self):
        self.tabella("esami-tabella.odt", "odt")

    def test_formato_dal_contenuto_non_dal_nome(self):
        """Un .doc che in realtà è un RTF (capita spesso) si legge lo stesso."""
        with open(os.path.join(DOC, "esami-tabella.rtf"), "rb") as f:
            self.assertEqual(leggi._leggi_dati(f.read(), "lettera.doc").formato, "rtf")

    @unittest.skipUnless(HA_PDF, "né pdftotext né pypdf")
    def test_pdf(self):
        d = leggi.leggi_documento(os.path.join(DOC, "esami-tabella.pdf"))
        self.assertEqual(d.formato, "pdf")
        self.assertRegex(d.testo, r"Creatinina +1,48 +\* +mg/dL +0,70 - 1,20")
        self.assertIn("RSSMRA50E03X000I", d.testo)

    @unittest.skipUnless(HA_PDF, "né pdftotext né pypdf")
    def test_p7m_con_un_pdf(self):
        d = leggi.leggi_documento(os.path.join(DOC, "esami-tabella.pdf.p7m"))
        self.assertEqual(d.formato, "pdf")
        self.assertEqual(d.note, [leggi.NOTA_P7M])
        self.assertIn("RSSMRA50E03X000I", d.testo)

    def test_p7m_a_pezzi(self):
        """Una busta con lunghezze indefinite e il contenuto a pezzi: lo stesso testo dell'originale."""
        d = leggi.leggi_documento(os.path.join(DOC, "lettera-dimissione.txt.p7m"))
        self.assertEqual(d.testo, leggi.testo_di(os.path.join(DOC, "lettera-dimissione.txt")))
        self.assertEqual(d.note, [leggi.NOTA_P7M])

    def test_html(self):
        d = leggi.leggi_documento(os.path.join(DOC, "referto-pagina.html"))
        self.assertIn("Pressione arteriosa\t152/94\tmmHg", d.testo)
        self.assertNotIn("non va letto", d.testo)       # uno script
        self.assertNotIn("Portale di prova", d.testo)   # il titolo della scheda del browser
        self.assertIn("Misura\tValore\tUnità", d.testo)

    def test_cda(self):
        d = leggi.leggi_documento(os.path.join(DOC, "referto-cda.xml"))
        self.assertEqual(d.formato, "cda")
        for riga in ("Paziente: ROSSI MARIO", "Codice fiscale: RSSMRA50E03X000I", "Data di nascita: 03/05/1950",
                     "Data del documento: 12/11/2026", "Creatinina\t1,48\tmg/dL\t0,70 - 1,20"):
            self.assertIn(riga, d.testo.split("\n"))

    @unittest.skipUnless(HA_OCR, "tesseract o pdftoppm non ci sono")
    def test_pdf_scansionato(self):
        d = leggi.leggi_documento(os.path.join(DOC, "esami-scansione.pdf"))
        self.assertTrue(d.ocr)
        self.assertEqual(d.formato, "pdf scansionato")
        self.assertIn("OCR", d.note[0])
        self.assertIn("RSSMRA50E03X000I", d.testo)
        self.assertRegex(d.testo, r"Creatinina\s+1,48")

    @unittest.skipUnless(shutil.which("tesseract"), "tesseract non c'è")
    def test_immagine(self):
        d = leggi.leggi_documento(os.path.join(DOC, "esami-foto.jpg"))
        self.assertTrue(d.ocr)
        self.assertIn("REFERTO DI LABORATORIO", d.testo)

    def test_errori_in_italiano(self):
        for percorso, atteso in ((os.path.join(DOC, "non-esiste.pdf"), "file non trovato"),):
            with self.assertRaises(RuntimeError) as e:
                leggi.leggi_documento(percorso)
            self.assertIn(atteso, str(e.exception))
        for dati, nome, atteso in ((b"PK\x03\x04" + b"\0" * 40, "x.docx", "rovinato"),
                                   (b"\x00\x01\x02\x03" * 50, "x.bin", "formato non riconosciuto"),
                                   (b"\x30\x03\x02\x01\x00", "x.p7m", ".p7m")):
            with self.assertRaises(RuntimeError) as e:
                leggi._leggi_dati(dati, nome)
            self.assertIn(atteso, str(e.exception))


class CodiceFiscale(unittest.TestCase):
    def test_controllo(self):
        self.assertTrue(scheda.cf_valido("RSSMRA85T10A562S"))    # l'esempio dell'Agenzia delle Entrate
        self.assertTrue(scheda.cf_valido("rssmra50e03x000i"))
        self.assertFalse(scheda.cf_valido("RSSMRA50E03X000T"))   # ultimo carattere sbagliato
        self.assertFalse(scheda.cf_valido("RSSMRA50E03X000"))

    def test_nascita_e_sesso(self):
        self.assertEqual(scheda.cf_nascita("RSSMRA50E03X000I", OGGI), (datetime.date(1950, 5, 3), "M"))
        self.assertEqual(scheda.cf_nascita("VRDNNA43B54X000O", OGGI), (datetime.date(1943, 2, 14), "F"))

    def test_nel_testo(self):
        testo = "CF: RSSMRA50E03X000I, medico BNCGPP61T22X000A; sbagliato RSSMRA50E03X000T; di nuovo rssmra50e03x000i"
        self.assertEqual(scheda.codici_fiscali(testo), ["RSSMRA50E03X000I", "BNCGPP61T22X000A"])


class Numeri(unittest.TestCase):
    def test_numero(self):
        for testo, atteso in (("6,84", 6.84), ("11.2", 11.2), ("1.234,5", 1234.5), ("1.250.000", 1250000.0),
                              ("250.000", None), ("2.310", None), ("152/94", None), ("assente", None)):
            self.assertEqual(scheda._numero(testo), atteso, testo)

    def test_intervallo(self):
        for testo, atteso in (("4,00 - 10,00", (4.0, 10.0, True)), ("0,27-4,20", (0.27, 4.2, True)),
                              ("20 – 42", (20.0, 42.0, True)), ("da 3,5 a 5,1", (3.5, 5.1, True)),
                              ("< 200", (None, 200.0, False)), ("> 60", (60.0, None, False)),
                              ("<= 5", (None, 5.0, True)), ("fino a 40", (None, 40.0, True)),
                              ("inferiore a 100", (None, 100.0, False)), ("superiore a 40", (40.0, None, False)),
                              ("assenti", None), ("", None), ("vedi nota", None)):
            self.assertEqual(scheda.intervallo(testo), atteso, testo)

    def test_fuori(self):
        self.assertTrue(scheda._esame("Colesterolo LDL | 118 | mg/dL | < 100")["fuori_intervallo"])
        self.assertTrue(scheda._esame("LDL | 100 | mg/dL | < 100")["fuori_intervallo"])       # estremo escluso
        self.assertFalse(scheda._esame("Potassio | 5,1 | mmol/L | 3,5 - 5,1")["fuori_intervallo"])  # estremo compreso
        self.assertIsNone(scheda._esame("Pressione | 152/94 | mmHg |")["fuori_intervallo"])
        self.assertFalse(scheda._esame("Glucosio | assente | | assenti")["fuori_intervallo"])


class RigaDiEsame(unittest.TestCase):
    """Il modello non riempie sempre le colonne allo stesso modo."""

    def campi(self, riga):
        e = scheda._esame(riga)
        return e["risultato"], e["unita"], e["riferimento"], e["segno"]

    def test_colonne(self):
        for riga, atteso in (
                ("Creatinina | 1,48 | mg/dL | 0,70 - 1,20", ("1,48", "mg/dL", "0,70 - 1,20", "")),
                ("Creatinina | 1,48 * | mg/dL | 0,70 - 1,20", ("1,48", "mg/dL", "0,70 - 1,20", "*")),
                ("Creatinina | 1,48* | mg/dL | 0,70 - 1,20", ("1,48", "mg/dL", "0,70 - 1,20", "*")),
                ("Creatinina | 1,48 | * mg/dL | 0,70 - 1,20", ("1,48", "mg/dL", "0,70 - 1,20", "*")),
                ("Sodio | 131 L | mmol/L | 136 - 145", ("131", "mmol/L", "136 - 145", "L")),
                ("peso | 68 kg", ("68", "kg", "", "")),
                ("potassio | 4,4 mmol/L |", ("4,4", "mmol/L", "", "")),     # la L dell'unità non è un segno
                ("Diuresi | 1,5 L", ("1,5", "L", "", "")),                   # litri, non "basso"
                ("pressione arteriosa | 118/70 mmHg | - | -", ("118/70", "mmHg", "", "")),
                ("Glucosio | assente | assente | assente", ("assente", "", "assente", "")),
                ("Proteine | 30 | mg/dL | assenti", ("30", "mg/dL", "assenti", "")),
                ("TSH | < 0,01 | mUI/L | 0,27 - 4,20", ("< 0,01", "mUI/L", "0,27 - 4,20", ""))):
            self.assertEqual(self.campi(riga), atteso, riga)

    def test_valore_con_unita_ritrovato(self):
        testo = "Alla dimissione peso 68 kg, pressione arteriosa 118/70 mmHg. Potassio 4,4 mmol/L."
        voci = scheda.interpreta("ESAMI:\npeso | 68 kg\npressione arteriosa | 118/70 mmHg\npotassio | 4,4 mmol/L")
        s = scheda.componi(voci, testo, oggi=OGGI)
        self.assertEqual([e["verifica"] for e in s["esami"]], [scheda.OK] * 3)
        self.assertEqual([e["fuori_intervallo"] for e in s["esami"]], [None] * 3)


TRASCRIZIONE = """```
**TIPO:** lettera di dimissione
DATA: 28/10/2026
PAZIENTE: VERDI ANNA
NATO: 14/02/1943
STRUTTURA: OSPEDALE DI PROVA - S.O.C. Medicina Interna
ESAMI:
- creatinina | 1,62 | mg/dL | -
- eGFR | 31 | mL/min
potassio | 4,4 * | mmol/L |
emoglobina | 4,4 | g/dL |
NT-proBNP | 2480 | pg/mL |
pressione arteriosa | 118/70 | mmHg |
DIAGNOSI:
1. Scompenso cardiaco acuto in cardiopatia ischemica cronica (FE 35%)
2. Insufficienza renale cronica, fibrillazione atriale
3. Broncopneumopatia cronica ostruttiva
TERAPIE:
Furosemide 25 mg | 2 compresse ore 8, 1 compressa ore 14
Bisoprololo 5 mg | 1 compressa ore 8
Warfarin 5 mg | secondo INR
Metformina | SOSPESA per riduzione della funzione renale
CONSIGLI:
Nessun consiglio specifico
```"""


class Scheda(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.testo = leggi.testo_di(os.path.join(DOC, "lettera-dimissione.txt"))
        cls.scheda = scheda.componi(scheda.interpreta(TRASCRIZIONE), cls.testo, "testo", oggi=OGGI)

    def voce(self, sezione, inizio):
        chiave = "nome" if sezione == "esami" else "farmaco" if sezione == "terapie" else "testo"
        return next(v for v in self.scheda[sezione] if v[chiave].startswith(inizio))

    def test_formato(self):
        """Grassetti, punti elenco, trattini al posto dei campi vuoti e "nessun consiglio" non contano."""
        self.assertEqual(self.scheda["documento"]["tipo"], "lettera di dimissione")
        self.assertEqual(self.scheda["documento"]["data_iso"], "2026-10-28")
        self.assertEqual(len(self.scheda["esami"]), 6)
        self.assertEqual(self.voce("esami", "creatinina")["riferimento"], "")
        self.assertEqual(self.voce("diagnosi", "Scompenso")["testo"][:9], "Scompenso")
        self.assertEqual(self.scheda["consigli"], [])

    def test_paziente(self):
        p = self.scheda["paziente"]
        self.assertEqual((p["nome"], p["nato_iso"], p["codice_fiscale"], p["sesso"]),
                         ("VERDI ANNA", "1943-02-14", "VRDNNA43B54X000O", "F"))
        self.assertEqual(self.scheda["avvisi"], [])

    def test_esami_ritrovati(self):
        for nome in ("creatinina", "eGFR", "potassio", "pressione arteriosa"):
            self.assertEqual(self.voce("esami", nome)["verifica"], scheda.OK, nome)
        self.assertEqual(self.voce("esami", "potassio")["segno"], "*")

    def test_valore_di_un_altro_esame(self):
        """4,4 nel documento c'è, ma è il potassio: accanto all'emoglobina c'è 11,8."""
        self.assertEqual(self.voce("esami", "emoglobina")["verifica"], scheda.CONTROLLA)

    def test_valore_che_non_esiste(self):
        """2480 al posto di 2840: due cifre scambiate."""
        self.assertEqual(self.voce("esami", "NT-proBNP")["verifica"], scheda.ASSENTE)

    def test_diagnosi(self):
        self.assertEqual(self.voce("diagnosi", "Scompenso")["verifica"], scheda.OK)
        self.assertEqual(self.voce("diagnosi", "Insufficienza")["verifica"], scheda.CONTROLLA)   # riscritta
        self.assertEqual(self.voce("diagnosi", "Broncopneumopatia")["verifica"], scheda.ASSENTE)  # inventata

    def test_terapie(self):
        self.assertEqual(self.voce("terapie", "Furosemide")["verifica"], scheda.OK)
        self.assertEqual(self.voce("terapie", "Bisoprololo")["verifica"], scheda.CONTROLLA)   # la dose è un'altra
        self.assertEqual(self.voce("terapie", "Warfarin")["verifica"], scheda.ASSENTE)        # farmaco inventato
        self.assertTrue(self.voce("terapie", "Metformina")["sospesa"])
        self.assertFalse(self.voce("terapie", "Furosemide")["sospesa"])

    def test_da_controllare(self):
        dubbi = [voce.split(" ")[0] for _, voce, _ in scheda.da_controllare(self.scheda)]
        self.assertEqual(dubbi, ["emoglobina", "NT-proBNP", "Insufficienza", "Broncopneumopatia", "Bisoprololo", "Warfarin"])
        testo = scheda.mostra(self.scheda)
        self.assertIn("DA CONTROLLARE PER PRIME (6)", testo)
        self.assertIn("nata il 14/02/1943", testo)

    def test_paziente_diverso(self):
        """La data di nascita trascritta non è quella del codice fiscale: va detto."""
        voci = scheda.interpreta(TRASCRIZIONE.replace("14/02/1943", "14/02/1953"))
        avvisi = scheda.componi(voci, self.testo, oggi=OGGI)["avvisi"]
        self.assertTrue(any("non è quella del codice fiscale" in a for a in avvisi), avvisi)

    def test_senza_codice_fiscale(self):
        testo = self.testo.replace("VRDNNA43B54X000O", "")
        s = scheda.componi(scheda.interpreta(TRASCRIZIONE), testo, oggi=OGGI)
        self.assertIsNone(s["paziente"]["codice_fiscale"])
        self.assertTrue(any("non c'è il codice fiscale" in a for a in s["avvisi"]))

    def test_virgola_persa_dall_ocr(self):
        testo = "Emoglobina 112 g/dL 13,5 - 17,5\nTSH 2,31 mUI/L 0,27 - 4,20"
        voci = scheda.interpreta("ESAMI:\nEmoglobina | 112 | g/dL | 13,5 - 17,5\nTSH | 2,31 | mUI/L | 0,27 - 4,20")
        s = scheda.componi(voci, testo, ocr=True, oggi=OGGI)
        self.assertEqual([e["sospetto"] for e in s["esami"]], [True, False])
        self.assertEqual(len(scheda.da_controllare(s)), 1)

    def test_nome_a_capo(self):
        """Nei PDF un nome lungo va a capo dopo i valori: bastano le sue prime parole."""
        testo = "Globuli bianchi      6,84      10^3/uL     4,00 - 10,00\n(WBC)\nGlobuli rossi   3,92 *  10^6/uL  4,50 - 5,90\n(RBC)"
        voci = scheda.interpreta("ESAMI:\nGlobuli bianchi (WBC) | 6,84 | 10^3/uL | 4,00 - 10,00\nGlobuli rossi (RBC) | 3,92 | 10^6/uL | 4,50 - 5,90")
        s = scheda.componi(voci, testo, oggi=OGGI)
        self.assertEqual([e["verifica"] for e in s["esami"]], [scheda.OK, scheda.OK])
        self.assertEqual([e["segno"] for e in s["esami"]], ["", "*"])

    def test_a_pezzi(self):
        testo = "\n\n".join(f"Paragrafo {i}\n" + "riga di testo\n" * 30 for i in range(20))
        pezzi = scheda.a_pezzi(testo, 2000)
        self.assertTrue(all(len(p) <= 2000 for p in pezzi))
        self.assertEqual("".join(p.replace("\n", "") for p in pezzi), testo.replace("\n", ""))
        self.assertEqual(scheda.a_pezzi("corto", 2000), ["corto"])

    def test_unisci(self):
        a = scheda.interpreta("PAZIENTE: ROSSI MARIO\nESAMI:\nSodio | 139 | mmol/L | 136 - 145")
        b = scheda.interpreta("PAZIENTE: -\nESAMI:\nSodio | 139 | mmol/L | 136 - 145\nPotassio | 5,3 | mmol/L | 3,5 - 5,1")
        tutto = scheda.unisci([a, b])
        self.assertEqual(tutto["PAZIENTE"], "ROSSI MARIO")
        self.assertEqual(len(tutto["ESAMI"]), 2)


if __name__ == "__main__":
    unittest.main(verbosity=1)
