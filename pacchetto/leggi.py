#!/usr/bin/env python3
"""leggi.py FILE...: il testo di un documento (txt, pdf, docx, odt) su stdout, in UTF-8, senza
creare file. La versione di `leggi` per Windows, dove pdftotext di solito non c'è: i PDF passano
da pypdf (installato da installa.ps1 nel Python di MedAgent). chiedi lo importa per --file."""
import re
import sys
import zipfile


def _pulisci(testo):
    """I caratteri di controllo (il salto pagina dei PDF) tranne tabulazione e a capo: goose li rifiuta."""
    return re.sub(r"[\x00-\x08\x0b-\x1f]", "", testo.replace("\r\n", "\n"))


def _testo_pdf(percorso):
    try:
        from pypdf import PdfReader
    except ImportError:
        raise RuntimeError("manca pypdf: rilancia l'installazione di MedAgent")
    pagine = []
    for pagina in PdfReader(percorso).pages:
        try:
            pagine.append(pagina.extract_text(extraction_mode="layout") or "")
        except TypeError:   # pypdf vecchio, senza la modalità layout
            pagine.append(pagina.extract_text() or "")
    testo = "\n".join(pagine)
    if not testo.strip():
        raise RuntimeError("il PDF non contiene testo (probabilmente è una scansione): serve l'OCR, non ancora disponibile")
    return testo


def _testo_zip_xml(percorso, est):
    parte = "word/document.xml" if est == "docx" else "content.xml"
    xml = zipfile.ZipFile(percorso).read(parte).decode("utf-8", "replace")
    fine = r"</w:p>|<w:br/>|<w:tab/>" if est == "docx" else r"</text:p>|</text:h>|<text:line-break/>|<text:tab/>"
    xml = re.sub(fine, lambda m: "\t" if "tab" in m.group(0) else "\n", xml)
    testo = re.sub(r"<[^>]+>", "", xml)
    for a, b in (("&lt;", "<"), ("&gt;", ">"), ("&quot;", '"'), ("&apos;", "'"), ("&amp;", "&")):
        testo = testo.replace(a, b)
    return testo.strip()


def _testo_semplice(percorso):
    dati = open(percorso, "rb").read()
    for codifica in ("utf-8-sig", "cp1252"):   # i file di testo di Windows sono spesso in cp1252
        try:
            return dati.decode(codifica)
        except UnicodeDecodeError:
            pass
    return dati.decode("latin-1")


def testo_di(percorso):
    """Il testo del documento, o RuntimeError con il motivo in italiano."""
    est = percorso.rsplit(".", 1)[-1].lower() if "." in percorso else ""
    try:
        if est == "pdf":
            testo = _testo_pdf(percorso)
        elif est in ("docx", "odt"):
            testo = _testo_zip_xml(percorso, est)
        else:
            testo = _testo_semplice(percorso)
    except FileNotFoundError:
        raise RuntimeError(f"file non trovato: {percorso}")
    except (OSError, zipfile.BadZipFile, KeyError) as e:
        raise RuntimeError(f"non riesco a leggere {percorso}: {e}")
    return _pulisci(testo)


def main(argv):
    if not argv:
        print("Uso: leggi FILE...")
        return 2
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except (AttributeError, ValueError):
        pass
    stato = 0
    for percorso in argv:
        if len(argv) > 1:
            print(f"===== {percorso} =====")
        try:
            print(testo_di(percorso))
        except RuntimeError as e:
            print(f"Errore: {e}")
            stato = 1
    return stato


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
