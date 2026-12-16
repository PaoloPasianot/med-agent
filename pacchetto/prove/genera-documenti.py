#!/usr/bin/env python3
"""Rigenera i documenti finti di pacchetto/prove/documenti nei formati che leggi.py deve leggere.

Serve solo a chi cambia i documenti di prova: i file generati sono nel repository. Richiede
python-docx, LibreOffice (soffice), poppler (pdftoppm), Pillow e openssl.

    python3 pacchetto/prove/genera-documenti.py

Parte da un Word con intestazione e tabella (una colonna quasi sempre vuota, come nei referti
veri) e ne ricava .doc, .rtf, .odt, .pdf, un PDF scansionato, un'immagine e due buste firmate .p7m.
I dati sono inventati: il paziente non esiste.
"""
import os
import subprocess
import sys
import tempfile

from docx import Document
from docx.shared import Pt
from PIL import Image

QUI = os.path.dirname(os.path.abspath(__file__))
DOC = os.path.join(QUI, "documenti")

ESAMI = [  # nome, risultato, segno, unità, riferimento
    ("Globuli bianchi (WBC)", "6,84", "", "10^3/uL", "4,00 - 10,00"),
    ("Globuli rossi (RBC)", "3,92", "*", "10^6/uL", "4,50 - 5,90"),
    ("Emoglobina (HGB)", "11,2", "*", "g/dL", "13,5 - 17,5"),
    ("Ematocrito (HCT)", "34,1", "*", "%", "40,0 - 52,0"),
    ("Piastrine (PLT)", "212", "", "10^3/uL", "150 - 400"),
    ("Glicemia", "138", "*", "mg/dL", "70 - 100"),
    ("Emoglobina glicata (HbA1c)", "58", "*", "mmol/mol", "20 - 42"),
    ("Creatinina", "1,48", "*", "mg/dL", "0,70 - 1,20"),
    ("eGFR (CKD-EPI)", "47", "*", "mL/min/1,73m2", "> 60"),
    ("Potassio", "5,3", "*", "mmol/L", "3,5 - 5,1"),
    ("Colesterolo LDL", "118", "*", "mg/dL", "< 100"),
    ("TSH", "2,31", "", "mUI/L", "0,27 - 4,20"),
    ("Glucosio urinario", "assente", "", "", "assente"),
]


def word():
    d = Document()
    d.styles["Normal"].font.size = Pt(10)
    testata = d.sections[0].header.paragraphs[0]
    testata.text = "AZIENDA SANITARIA DI PROVA - Laboratorio analisi - DOCUMENTO FINTO PER I TEST DI MEDAGENT"
    d.sections[0].footer.paragraphs[0].text = "Referto di prova, pagina unica"
    d.add_heading("REFERTO DI LABORATORIO", level=1)
    d.add_paragraph("Paziente: ROSSI MARIO\tSesso: M")
    d.add_paragraph("Nato il: 03/05/1950\tCodice fiscale: RSSMRA50E03X000I")
    d.add_paragraph("Data prelievo: 12/11/2026\tMedico richiedente: Dott.ssa Bianchi Laura")
    t = d.add_table(rows=1, cols=5)
    t.style = "Table Grid"
    for cella, titolo in zip(t.rows[0].cells, ("ESAME", "RISULTATO", "", "U.M.", "VALORI DI RIFERIMENTO")):
        cella.text = titolo
    for riga in ESAMI:
        for cella, valore in zip(t.add_row().cells, riga):
            cella.text = valore
    d.add_paragraph("I valori contrassegnati con * sono fuori dall'intervallo di riferimento.")
    d.add_paragraph("Città di prova: è già così, perché più giù non c'è.")   # lettere accentate in ogni formato
    percorso = os.path.join(DOC, "esami-tabella.docx")
    d.save(percorso)
    return percorso


def converti(percorso, formato, filtro):
    subprocess.run(["soffice", "--headless", "--convert-to", f"{formato}:{filtro}", "--outdir", DOC, percorso],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def main():
    docx = word()
    for formato, filtro in (("doc", "MS Word 97"), ("rtf", "Rich Text Format"), ("odt", "writer8"),
                            ("pdf", "writer_pdf_Export")):
        converti(docx, formato, filtro)
    pdf = os.path.join(DOC, "esami-tabella.pdf")
    with tempfile.TemporaryDirectory() as tmp:
        # La "scansione": la pagina come immagine in grigio a 200 punti per pollice, un po' sbiadita.
        subprocess.run(["pdftoppm", "-r", "200", "-gray", "-png", "-singlefile", pdf, os.path.join(tmp, "pagina")], check=True)
        pagina = Image.open(os.path.join(tmp, "pagina.png")).convert("L").rotate(0.6, fillcolor=255, resample=Image.BICUBIC)
        pagina.save(os.path.join(DOC, "esami-scansione.pdf"), "PDF", resolution=200.0)
        pagina.save(os.path.join(DOC, "esami-foto.jpg"), "JPEG", quality=70)
        # Le buste firmate, con un certificato fatto qui e buttato: una DER con lunghezze definite,
        # una a pezzi (lunghezza indefinita), come le scrivono alcuni programmi di firma.
        chiave, cert = os.path.join(tmp, "k.pem"), os.path.join(tmp, "c.pem")
        subprocess.run(["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-keyout", chiave, "-out", cert,
                        "-days", "2", "-subj", "/CN=Firmatario di prova"], check=True, stderr=subprocess.DEVNULL)
        base = ["openssl", "cms", "-sign", "-binary", "-nodetach", "-signer", cert, "-inkey", chiave, "-outform", "DER"]
        subprocess.run(base + ["-in", pdf, "-out", os.path.join(DOC, "esami-tabella.pdf.p7m")], check=True)
        subprocess.run(base + ["-stream", "-in", os.path.join(DOC, "lettera-dimissione.txt"),
                               "-out", os.path.join(DOC, "lettera-dimissione.txt.p7m")], check=True)
    for nome in sorted(os.listdir(DOC)):
        print(f"{os.path.getsize(os.path.join(DOC, nome)):>8}  {nome}")


if __name__ == "__main__":
    sys.exit(main())
