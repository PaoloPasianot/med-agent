#!/usr/bin/env python3
"""leggi.py FILE...: il testo di un documento su stdout, in UTF-8, senza creare file.

Formati: testo; PDF, anche scansionati (OCR); Word (.docx, .doc, .rtf) e OpenDocument (.odt), con le
tabelle una riga per riga; pagine web e XML (.html, .xml); immagini (.jpg, .png, .tif, .bmp: OCR);
file firmati (.p7m: legge il documento che contengono, senza verificare la firma).

Il formato si riconosce dal contenuto, non dal nome del file. Lo usano `medagent referto`,
`medagent estrai` e il modello dalla shell di goose. Solo libreria standard di Python (3.9 o più
recente); per i PDF serve pdftotext (poppler) oppure pypdf, per l'OCR tesseract con l'italiano
oppure, su Windows, l'OCR di sistema (ocr.ps1).
"""
import base64
import binascii
import html.parser
import io
import os
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
import zipfile

QUI = os.path.dirname(os.path.abspath(__file__))
MAX_PARTE = 200 * 1024 * 1024   # una parte XML più grande di così non è un documento: è una bomba zip
NOTA_OCR = "testo ottenuto con l'OCR (riconoscimento dei caratteri): può contenere errori, soprattutto nei numeri"
NOTA_P7M = "file firmato (.p7m): letto il documento contenuto, firma non verificata"


class Documento:
    """Il testo di un documento, il formato riconosciuto e le note per chi lo userà."""

    def __init__(self, testo, formato, note=(), ocr=False):
        self.testo, self.formato, self.note, self.ocr = testo, formato, list(note), ocr


def _pulisci(testo):
    """Via i caratteri di controllo (il salto pagina dei PDF) tranne tabulazione e a capo: goose li
    rifiuta. Via gli spazi in fondo alle righe e le righe vuote ripetute."""
    testo = testo.replace("\r\n", "\n").replace("\r", "\n").replace("\f", "\n")
    testo = re.sub(r"[\x00-\x08\x0b-\x1f\x7f\ufeff]", "", testo)
    testo = re.sub(r"[ \t]+\n", "\n", testo)
    return re.sub(r"\n{3,}", "\n\n", testo).strip()


def _decodifica(dati):
    for codifica in ("utf-8-sig", "cp1252"):   # i file di testo di Windows sono spesso in cp1252
        try:
            return dati.decode(codifica)
        except UnicodeDecodeError:
            pass
    return dati.decode("latin-1")


# ------------------------------------------------------------------ OCR

def _esegui(comando, ingresso=None):
    creazione = 0x08000000 if os.name == "nt" else 0   # su Windows senza aprire una finestra
    return subprocess.run(comando, input=ingresso, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                          creationflags=creazione)


_lingua_ocr = None


def _tesseract():
    """La lingua da passare a tesseract, o None se tesseract non c'è."""
    global _lingua_ocr
    if not shutil.which("tesseract"):
        return None
    if _lingua_ocr is None:
        lingue = _esegui(["tesseract", "--list-langs"]).stdout.decode("utf-8", "replace").split()
        _lingua_ocr = "ita" if "ita" in lingue else "eng"
    return _lingua_ocr


def _ocr_windows():
    script = os.path.join(QUI, "ocr.ps1")
    return script if os.name == "nt" and os.path.isfile(script) else None


def _senza_ocr():
    if os.name == "nt":
        return "serve l'OCR di Windows (ocr.ps1 accanto a leggi.py: rilancia l'installazione di MedAgent)"
    return ("serve l'OCR: installa tesseract con l'italiano "
            "(Linux: sudo apt install tesseract-ocr tesseract-ocr-ita; macOS: brew install tesseract tesseract-lang)")


def _ocr_tesseract(immagine, lingua):
    # --psm 4: una colonna di testo, riga per riga. Tiene insieme le righe delle tabelle (nome,
    # valore, unità), che l'impaginazione automatica spezzerebbe in colonne separate.
    r = _esegui(["tesseract", "stdin", "stdout", "-l", lingua, "--psm", "4", "-c", "preserve_interword_spaces=1"],
                immagine)
    if r.returncode != 0:
        raise RuntimeError("l'OCR non è riuscito: " + r.stderr.decode("utf-8", "replace").strip()[-300:])
    return r.stdout.decode("utf-8", "replace")


def _ocr_windows_file(script, percorso):
    """L'OCR di sistema di Windows su un'immagine o su un PDF: una stringa per pagina."""
    r = _esegui(["powershell", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, percorso])
    if r.returncode != 0:
        raise RuntimeError("l'OCR di Windows non è riuscito: " + (r.stderr or r.stdout).decode("utf-8", "replace").strip()[-300:])
    return r.stdout.decode("utf-8", "replace").split("\f")


def _ocr_windows_dati(script, dati, suffisso):
    # L'OCR di Windows vuole un file: uno temporaneo, cancellato subito dopo.
    tmp = tempfile.NamedTemporaryFile(suffix=suffisso, delete=False)
    try:
        tmp.write(dati)
        tmp.close()
        return _ocr_windows_file(script, tmp.name)
    finally:
        try:
            os.unlink(tmp.name)
        except OSError:
            pass


def _immagine(dati, suffisso):
    lingua, script = _tesseract(), _ocr_windows()
    if lingua:
        testo = _ocr_tesseract(dati, lingua)
    elif script:
        testo = "\n".join(_ocr_windows_dati(script, dati, suffisso))
    else:
        raise RuntimeError("è un'immagine: " + _senza_ocr())
    if not testo.strip():
        raise RuntimeError("l'OCR non ha trovato testo nell'immagine")
    return Documento(testo, "immagine", [NOTA_OCR], ocr=True)


# ------------------------------------------------------------------ PDF

def _pagine_pdf(dati):
    """Il testo di ogni pagina del PDF: con pdftotext se c'è (rispetta meglio le colonne), altrimenti con pypdf."""
    if shutil.which("pdftotext"):
        r = _esegui(["pdftotext", "-layout", "-", "-"], dati)
        if r.returncode == 0:
            pagine = r.stdout.decode("utf-8", "replace").split("\f")
            return pagine[:-1] if len(pagine) > 1 and not pagine[-1].strip() else pagine
        errore = r.stderr.decode("utf-8", "replace")
        # Non basta "password": il pdftotext di Xpdf (quello di Git per Windows) non legge dall'ingresso, risponde
        # con le istruzioni, e fra le sue opzioni c'è la password. In quel caso si passa a pypdf.
        if "incorrect password" in errore.lower():
            raise RuntimeError("il PDF è protetto da password")
    try:
        from pypdf import PdfReader
    except ImportError:
        if shutil.which("pdftotext"):
            raise RuntimeError("pdftotext non riesce a leggere il PDF: " + errore.strip()[-300:])
        raise RuntimeError("per i PDF serve pdftotext (Linux: sudo apt install poppler-utils; macOS: brew install poppler) "
                           "oppure pypdf (Windows: rilancia l'installazione di MedAgent)")
    lettore = PdfReader(io.BytesIO(dati))
    if lettore.is_encrypted:
        # Molti PDF sono "protetti" solo contro la copia, con la password vuota: quelli si aprono.
        try:
            aperto = lettore.decrypt("")
        except Exception:
            aperto = False
        if not aperto:
            raise RuntimeError("il PDF è protetto da password")
    pagine = []
    for pagina in lettore.pages:
        try:
            pagine.append(pagina.extract_text(extraction_mode="layout") or "")
        except TypeError:   # pypdf vecchio, senza la modalità layout
            pagine.append(pagina.extract_text() or "")
    return pagine


def _pdf(dati):
    try:
        pagine = _pagine_pdf(dati)
    except RuntimeError:
        raise
    except Exception as e:   # pypdf su un PDF rovinato
        raise RuntimeError(f"PDF non leggibile: {e}")
    vuote = [i for i, p in enumerate(pagine) if len(re.sub(r"\s", "", p)) < 20]
    if not vuote:
        return Documento("\n\n".join(pagine), "pdf")
    # Pagine senza testo: scansioni. Solo quelle passano dall'OCR.
    lingua, script = _tesseract(), _ocr_windows()
    note = []
    if lingua and shutil.which("pdftoppm"):
        for i in vuote:
            r = _esegui(["pdftoppm", "-f", str(i + 1), "-l", str(i + 1), "-r", "300", "-gray", "-png", "-"], dati)
            if r.returncode == 0 and r.stdout:
                pagine[i] = _ocr_tesseract(r.stdout, lingua)
        if lingua != "ita":
            note.append("a tesseract manca l'italiano (tesseract-ocr-ita): le lettere accentate sono meno affidabili")
    elif script:
        lette = _ocr_windows_dati(script, dati, ".pdf")
        for i in vuote:
            if i < len(lette):
                pagine[i] = lette[i]
    elif len(vuote) == len(pagine):
        raise RuntimeError("il PDF non contiene testo (è una scansione): " + _senza_ocr())
    else:
        note.append(f"{len(vuote)} pagine su {len(pagine)} sono scansioni e non sono state lette: " + _senza_ocr())
        return Documento("\n\n".join(pagine), "pdf", note)
    if not "".join(pagine).strip():
        raise RuntimeError("il PDF è una scansione e l'OCR non ci ha trovato testo")
    quante = "tutte le pagine" if len(vuote) == len(pagine) else f"{len(vuote)} pagine su {len(pagine)}"
    return Documento("\n\n".join(pagine), "pdf scansionato", [NOTA_OCR + f" ({quante})"] + note, ocr=True)


# ------------------------------------------------------------------ Word .docx e OpenDocument .odt

def _xml(dati):
    if len(dati) > MAX_PARTE or b"<!ENTITY" in dati:   # niente entità: non servono, e sono un attacco noto
        raise RuntimeError("il documento contiene XML non valido")
    return ET.fromstring(dati)


def _nome(tag):
    return tag.rsplit("}", 1)[-1]


def _docx_blocchi(el, righe):
    """Paragrafi e tabelle di un contenitore Word, in ordine: una riga per paragrafo e per riga di tabella."""
    for figlio in el:
        nome = _nome(figlio.tag)
        if nome == "p":
            righe.append(_docx_paragrafo(figlio))
        elif nome == "tbl":
            for riga in figlio:
                if _nome(riga.tag) == "tr":
                    celle = []
                    for cella in _figli_per_nome(riga, "tc"):
                        dentro = []
                        _docx_blocchi(cella, dentro)
                        celle.append(" ".join(r.strip() for r in dentro if r.strip()))
                    righe.append("\t".join(celle))
        elif nome == "Fallback":   # la copia per i programmi vecchi di una casella di testo: già letta
            continue
        else:
            _docx_blocchi(figlio, righe)


def _figli_per_nome(el, nome):
    """I discendenti con quel nome, senza scendere dentro altri dello stesso tipo né nelle tabelle annidate."""
    for figlio in el:
        n = _nome(figlio.tag)
        if n == nome:
            yield figlio
        elif n not in ("tbl", "Fallback"):
            yield from _figli_per_nome(figlio, nome)


def _docx_paragrafo(p):
    pezzi = []

    def visita(el):
        for figlio in el:
            nome = _nome(figlio.tag)
            if nome == "t":
                pezzi.append(figlio.text or "")
            elif nome == "tab":
                pezzi.append("\t")
            elif nome in ("br", "cr"):
                pezzi.append("\n")
            elif nome == "noBreakHyphen":
                pezzi.append("-")
            elif nome in ("Fallback", "del", "moveFrom", "instrText"):   # copie, testo cancellato, codici di campo
                continue
            elif nome == "txbxContent":   # una casella di testo ancorata al paragrafo
                dentro = []
                _docx_blocchi(figlio, dentro)
                pezzi.append("\n" + "\n".join(dentro) + "\n")
            else:
                visita(figlio)
    visita(p)
    return "".join(pezzi)


def _docx(archivio):
    nomi = archivio.namelist()

    def parte(nome):
        righe = []
        _docx_blocchi(_xml(archivio.read(nome)), righe)
        return "\n".join(righe).strip()
    # Intestazioni e piè di pagina: spesso i dati del paziente e dell'ospedale stanno lì.
    testate = [parte(n) for n in sorted(nomi) if re.fullmatch(r"word/header\d*\.xml", n)]
    piedi = [parte(n) for n in sorted(nomi) if re.fullmatch(r"word/footer\d*\.xml", n)]
    pezzi = list(dict.fromkeys(t for t in testate if t)) + [parte("word/document.xml")] \
        + list(dict.fromkeys(p for p in piedi if p))
    return Documento("\n\n".join(pezzi), "docx")


def _odt_testo(el, pezzi):
    """Il testo di un paragrafo OpenDocument: testo, spazi ripetuti, tabulazioni, a capo."""
    if el.text:
        pezzi.append(el.text)
    for figlio in el:
        nome = _nome(figlio.tag)
        if nome == "s":
            pezzi.append(" " * int(next((v for k, v in figlio.attrib.items() if _nome(k) == "c"), "1")))
        elif nome == "tab":
            pezzi.append("\t")
        elif nome == "line-break":
            pezzi.append("\n")
        elif nome not in ("note", "annotation", "tracked-changes"):
            _odt_testo(figlio, pezzi)
        if figlio.tail:
            pezzi.append(figlio.tail)


def _odt_blocchi(el, righe):
    for figlio in el:
        nome = _nome(figlio.tag)
        if nome in ("p", "h"):
            pezzi = []
            _odt_testo(figlio, pezzi)
            righe.append("".join(pezzi))
        elif nome == "table-row":
            celle = []
            for cella in figlio:
                if _nome(cella.tag) in ("table-cell", "covered-table-cell"):
                    dentro = []
                    _odt_blocchi(cella, dentro)
                    celle.append(" ".join(r.strip() for r in dentro if r.strip()))
            righe.append("\t".join(celle))
        elif nome not in ("tracked-changes", "annotation"):
            _odt_blocchi(figlio, righe)


def _odt(archivio):
    pezzi = []
    for nome in ("styles.xml", "content.xml"):   # in styles.xml le intestazioni e i piè di pagina
        if nome in archivio.namelist():
            righe = []
            _odt_blocchi(_xml(archivio.read(nome)), righe)
            pezzi.append("\n".join(righe).strip())
    return Documento("\n\n".join(p for p in pezzi if p), "odt")


def _zip(dati):
    try:
        archivio = zipfile.ZipFile(io.BytesIO(dati))
        nomi = archivio.namelist()
        if "word/document.xml" in nomi:
            return _docx(archivio)
        if "content.xml" in nomi:
            return _odt(archivio)
    except (zipfile.BadZipFile, KeyError, ET.ParseError) as e:
        raise RuntimeError(f"documento rovinato: {e}")
    if any(n.startswith("xl/") for n in nomi):
        raise RuntimeError("è un foglio Excel (.xlsx): formato non ancora letto, salvalo come PDF")
    raise RuntimeError("è un archivio zip, non un documento: estrai i file e leggili uno per uno")


# ------------------------------------------------------------------ Word .doc (97-2003)

class _Ole:
    """Quel che serve di un file composito OLE2 (il contenitore dei .doc): i flussi della radice."""

    def __init__(self, dati):
        self.d = dati
        self.settore = 1 << struct.unpack_from("<H", dati, 30)[0]
        self.mini = 1 << struct.unpack_from("<H", dati, 32)[0]
        n_fat, primo_dir, _, self.soglia, primo_minifat, _, primo_difat, n_difat = struct.unpack_from("<8I", dati, 44)
        difat = list(struct.unpack_from("<109I", dati, 76))
        visti = set()
        while primo_difat < 0xFFFFFFFC and primo_difat not in visti:   # i file grandi hanno altri settori DIFAT
            visti.add(primo_difat)
            voci = struct.unpack_from(f"<{self.settore // 4}I", dati, self._pos(primo_difat))
            difat += voci[:-1]
            primo_difat = voci[-1]
        self.fat = []
        for s in difat[:n_fat]:
            if s < 0xFFFFFFFC:
                self.fat += struct.unpack_from(f"<{self.settore // 4}I", dati, self._pos(s))
        cartella = self._catena(primo_dir)
        self.voci = {}
        voci = [cartella[i:i + 128] for i in range(0, len(cartella) - 127, 128)]
        radice = voci[0]
        self.ministream = self._catena(struct.unpack_from("<I", radice, 116)[0])
        minifat = self._catena(primo_minifat) if primo_minifat < 0xFFFFFFFC else b""
        self.minifat = struct.unpack(f"<{len(minifat) // 4}I", minifat)
        # I figli della radice: un albero binario, visitato tutto.
        da_vedere, fatti = [struct.unpack_from("<I", radice, 76)[0]], set()
        while da_vedere:
            i = da_vedere.pop()
            if i >= len(voci) or i in fatti:
                continue
            fatti.add(i)
            v = voci[i]
            lung = struct.unpack_from("<H", v, 64)[0]
            nome = v[:max(lung - 2, 0)].decode("utf-16-le", "replace")
            sinistro, destro = struct.unpack_from("<2I", v, 68)
            if v[66] == 2:
                self.voci[nome] = (struct.unpack_from("<I", v, 116)[0], struct.unpack_from("<I", v, 120)[0])
            da_vedere += [sinistro, destro]

    def _pos(self, settore):
        return (settore + 1) * self.settore

    def _catena(self, settore, fat=None, limite=1 << 22):
        pezzi, visti = [], set()
        while settore < 0xFFFFFFFC and settore not in visti and len(visti) < limite:
            visti.add(settore)
            if fat is None:
                pezzi.append(self.d[self._pos(settore):self._pos(settore) + self.settore])
                settore = self.fat[settore] if settore < len(self.fat) else 0xFFFFFFFE
            else:
                pezzi.append(self.ministream[settore * self.mini:(settore + 1) * self.mini])
                settore = fat[settore] if settore < len(fat) else 0xFFFFFFFE
        return b"".join(pezzi)

    def flusso(self, nome):
        if nome not in self.voci:
            return None
        inizio, lunghezza = self.voci[nome]
        dati = self._catena(inizio, self.minifat) if lunghezza < self.soglia else self._catena(inizio)
        return dati[:lunghezza]


def _doc_fine_riga(doc, tabella, pezzi):
    """Le posizioni (nel testo) dei segni di fine riga di tabella: i paragrafi con la proprietà
    sprmPFTtp. Senza, una cella vuota non si distingue dalla fine di una riga."""
    fc, lcb = struct.unpack_from("<2I", doc, 0x9A + 13 * 8)   # PlcfBtePapx
    n = (lcb - 4) // 8
    fini = set()
    for k in range(n):
        pagina = struct.unpack_from("<I", tabella, fc + 4 * (n + 1) + 4 * k)[0] * 512
        fkp = doc[pagina:pagina + 512]
        if len(fkp) < 512:
            continue
        quanti = fkp[511]
        for j in range(quanti):
            fine_fc = struct.unpack_from("<I", fkp, 4 * (j + 1))[0]
            sposta = fkp[4 * (quanti + 1) + 13 * j] * 2
            if not sposta:
                continue
            cb = fkp[sposta]
            proprieta = fkp[sposta + 1:sposta + 2 * cb] if cb else fkp[sposta + 2:sposta + 2 + 2 * fkp[sposta + 1]]
            if _doc_ha_fttp(proprieta[2:]):   # dopo l'indice dello stile
                for cp0, cp1, inizio, compresso in pezzi:   # dalla posizione nel file a quella nel testo
                    passo = 1 if compresso else 2
                    if inizio < fine_fc <= inizio + (cp1 - cp0) * passo:
                        fini.add(cp0 + (fine_fc - inizio) // passo - 1)
    return fini


def _doc_ha_fttp(grpprl):
    i = 0
    while i + 2 <= len(grpprl):
        sprm = struct.unpack_from("<H", grpprl, i)[0]
        i += 2
        tipo = sprm >> 13
        if tipo == 6:
            lung = (struct.unpack_from("<H", grpprl, i)[0] + 1 if sprm == 0xD608 else grpprl[i] + 1) if i < len(grpprl) else 0
        else:
            lung = (1, 1, 2, 4, 2, 2, 0, 3)[tipo]
        if sprm == 0x2417 and i < len(grpprl) and grpprl[i]:
            return True
        i += max(lung, 1)
    return False


def _doc(dati):
    try:
        ole = _Ole(dati)
        doc = ole.flusso("WordDocument")
    except (struct.error, IndexError) as e:
        raise RuntimeError(f"file .doc rovinato: {e}")
    if doc is None:
        if "Workbook" in ole.voci or "Book" in ole.voci:
            raise RuntimeError("è un foglio Excel (.xls): formato non ancora letto, salvalo come PDF")
        raise RuntimeError("è un file di Office che non è un documento Word: formato non ancora letto")
    try:
        ident, _, _, _, _, flag = struct.unpack_from("<6H", doc, 0)
        if ident != 0xA5EC:
            raise RuntimeError("è un documento Word precedente al 97: aprilo con Word e salvalo come .docx")
        if flag & 0x0100:
            raise RuntimeError("il documento Word è protetto da password")
        tabella = ole.flusso("1Table" if flag & 0x0200 else "0Table")
        fc_clx, lcb_clx = struct.unpack_from("<2I", doc, 0x1A2)
        clx, i = tabella[fc_clx:fc_clx + lcb_clx], 0
        while i < len(clx) and clx[i] == 1:   # proprietà, prima della tabella dei pezzi
            i += 3 + struct.unpack_from("<H", clx, i + 1)[0]
        if i >= len(clx) or clx[i] != 2:
            raise RuntimeError("documento Word senza la tabella del testo")
        lcb = struct.unpack_from("<I", clx, i + 1)[0]
        plc = clx[i + 5:i + 5 + lcb]
        n = (lcb - 4) // 12
        cp = struct.unpack_from(f"<{n + 1}I", plc, 0)
        pezzi, testo = [], []
        for k in range(n):
            fc = struct.unpack_from("<I", plc, 4 * (n + 1) + 8 * k + 2)[0]
            compresso, inizio, lung = bool(fc & 0x40000000), fc & 0x3FFFFFFF, cp[k + 1] - cp[k]
            if compresso:   # un byte per carattere, in cp1252
                inizio //= 2
                testo.append(doc[inizio:inizio + lung].decode("cp1252", "replace"))
            else:
                testo.append(doc[inizio:inizio + 2 * lung].decode("utf-16-le", "replace"))
            pezzi.append((cp[k], cp[k + 1], inizio, compresso))
        testo = "".join(testo)
        corpo = struct.unpack_from("<I", doc, 0x4C)[0]   # ccpText: dopo vengono note, intestazioni, piè di pagina
        try:
            fini = _doc_fine_riga(doc, tabella, pezzi)
        except (struct.error, IndexError):
            fini = None
    except (struct.error, IndexError, TypeError) as e:
        raise RuntimeError(f"file .doc rovinato: {e}")
    caratteri = list(testo)
    if fini:
        for i in fini:
            if i < len(caratteri) and caratteri[i] == "\x07":
                # la cella prima della fine riga ha già messo la sua tabulazione: la tolgo
                if i and caratteri[i - 1] == "\x07":
                    caratteri[i - 1] = ""
                caratteri[i] = "\n"
    else:   # senza le proprietà dei paragrafi: due segni di cella di fila chiudono la riga
        caratteri = list(testo.replace("\x07\x07", "\x00\n"))
    # Il corpo, poi il resto: intestazioni e piè di pagina ci sono una volta per tipo di pagina
    # (prima, pari, dispari), quindi senza le righe ripetute.
    resto = re.sub(r"[\x00-\x06\x08\x0e-\x1f]", "", "".join(caratteri[corpo:])).replace("\r", "\n").split("\n")
    resto = list(dict.fromkeys(r.strip() for r in resto if r.strip()))
    testo = "".join(caratteri[:corpo]) + "\n\n" + "\n".join(resto)
    testo = testo.replace("\x07", "\t")
    testo = re.sub(r"\x13[^\x13\x14\x15]*\x14", "", testo)          # i codici di campo: resta il risultato
    testo = re.sub(r"\x13[^\x13\x14\x15]*\x15", "", testo)          # campi senza risultato
    testo = testo.replace("\x0b", "\n").replace("\x0c", "\n").replace("\x1e", "-").replace("\x1f", "")
    testo = re.sub(r"[\x00-\x08\x0e-\x1f]", "", testo)             # ancore di immagini, note, segni di campo
    return Documento(testo, "doc")


# ------------------------------------------------------------------ RTF

_RTF_SALTA = {
    "fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "themedata", "colorschememapping",
    "datastore", "latentstyles", "listtable", "listoverridetable", "rsidtbl", "generator", "xmlnstbl",
    "mmathPr", "fldinst", "filetbl", "revtbl", "pgdsctbl", "operator", "author", "title", "company",
    "template", "bkmkstart", "bkmkend", "nonshppict", "shpinst", "panose", "falt", "fontemb", "fontfile",
    "wgrffmtfilter", "pnseclvl", "ftnsep", "ftnsepc", "aftnsep", "aftnsepc", "defchp", "defpap", "atnid",
    "atnauthor", "annotation", "comment", "userprops", "xe", "tc", "private", "passwordhash",
}
_RTF_CARATTERI = {
    "par": "\n", "line": "\n", "sect": "\n", "page": "\n", "row": "\n", "tab": "\t", "cell": "\t",
    "nestcell": "\t", "nestrow": "\n", "emdash": "\u2014", "endash": "\u2013", "emspace": " ", "enspace": " ",
    "lquote": "\u2018", "rquote": "\u2019", "ldblquote": "\u201c", "rdblquote": "\u201d", "bullet": "\u2022",
}
_RTF_TOKEN = re.compile(rb"\\([a-zA-Z]{1,32})(-?\d{1,10})?[ ]?|\\'([0-9a-fA-F]{2})|\\([^a-zA-Z])|([{}])|[\r\n]+|([^\\{}\r\n]+)")


def _rtf(dati):
    codifica, uscita, attesa = "cp1252", [], bytearray()
    pila, salta, uc, da_saltare = [], False, 1, 0

    def svuota():
        if attesa:
            uscita.append(attesa.decode(codifica, "replace"))
            attesa.clear()
    for m in _RTF_TOKEN.finditer(dati):
        parola, numero, esa, simbolo, graffa, testo = m.groups()
        if graffa == b"{":
            pila.append((salta, uc))
            da_saltare = 0
        elif graffa == b"}":
            svuota()
            if pila:
                salta, uc = pila.pop()
            da_saltare = 0
        elif parola is not None:
            parola = parola.decode("ascii")
            if parola in _RTF_SALTA:
                salta = True
            elif parola == "ansicpg" and numero:
                codifica = "cp" + numero.decode()
                try:
                    "".encode(codifica)
                except LookupError:
                    codifica = "cp1252"
            elif parola == "uc" and numero:
                uc = int(numero)
            elif parola == "u" and numero:
                if not salta:
                    svuota()
                    uscita.append(chr(int(numero) % 65536))
                da_saltare = uc
            elif parola == "bin" and numero:
                pass   # dati binari: stanno nelle immagini, già saltate
            elif not salta and parola in _RTF_CARATTERI:
                svuota()
                uscita.append(_RTF_CARATTERI[parola])
        elif esa is not None:
            if da_saltare:
                da_saltare -= 1
            elif not salta:
                attesa += bytes([int(esa, 16)])
        elif simbolo is not None:
            if simbolo == b"*":   # un gruppo che un lettore può ignorare: lo ignoro
                salta = True
            elif not salta:
                svuota()
                uscita.append({b"~": "\u00a0", b"_": "-", b"-": ""}.get(simbolo, simbolo.decode("latin-1")))
        elif testo is not None:
            if da_saltare:   # i caratteri di riserva dopo \uN
                testo, da_saltare = testo[da_saltare:], max(da_saltare - len(testo), 0)
            if not salta and testo:
                attesa += testo
    svuota()
    testo = "".join(uscita)
    # le coppie surrogate arrivano come due \u: le ricompongo
    testo = testo.encode("utf-16-le", "surrogatepass").decode("utf-16-le", "replace")
    return Documento(testo, "rtf")


# ------------------------------------------------------------------ pagine web e XML

_IN_LINEA = {"a", "b", "i", "u", "em", "strong", "span", "font", "sub", "sup", "small", "big", "content",
             "abbr", "code", "s", "mark", "label", "linkhtml", "renderfootnoteref"}
_CDA_NOME = {"name", "family", "given", "prefix", "suffix"}   # le parti di un nome, su una riga sola
_CF_OID = "2.16.840.1.113883.2.9.4.3.2"   # il codice fiscale nei documenti clinici HL7 CDA2


class _Marcatura(html.parser.HTMLParser):
    """Il testo di una pagina web o di un XML: ogni elemento su una riga sua, le celle di tabella
    separate da tabulazioni. Dei documenti clinici CDA2 legge anche codice fiscale e data di
    nascita del paziente, che stanno negli attributi."""

    def __init__(self, cda):
        super().__init__(convert_charrefs=True)
        self.pezzi, self.muto, self.paziente, self.cda, self.datato = [], 0, 0, cda, False
        # In una pagina web <title> è il titolo della scheda del browser; in un CDA2 è il titolo di una sezione.
        self.muti = ("script", "style") if cda else ("script", "style", "head", "title")

    def handle_starttag(self, tag, attributi):
        a = dict(attributi)
        if tag in self.muti:
            self.muto += 1
        elif tag in ("patientrole", "patient"):
            self.paziente += 1
            if tag == "patient":
                self.pezzi.append("\nPaziente: ")
                return
        elif self.cda and tag in _CDA_NOME:
            return
        elif tag == "effectivetime" and self.cda and not self.datato and re.match(r"\d{8}", a.get("value") or ""):
            v, self.datato = a["value"], True   # la prima è quella del documento
            self.pezzi.append(f"\nData del documento: {v[6:8]}/{v[4:6]}/{v[0:4]}\n")
        elif tag == "id" and self.paziente and a.get("root") == _CF_OID and a.get("extension"):
            self.pezzi.append(f"\nCodice fiscale: {a['extension']}\n")
        elif tag == "birthtime" and self.paziente and re.match(r"\d{8}", a.get("value") or ""):
            v = a["value"]
            self.pezzi.append(f"\nData di nascita: {v[6:8]}/{v[4:6]}/{v[0:4]}\n")
        if tag not in _IN_LINEA and tag not in ("td", "th"):
            self.pezzi.append("\n")

    def handle_endtag(self, tag):
        if tag in self.muti:
            self.muto = max(self.muto - 1, 0)
        elif tag in ("patientrole", "patient"):
            self.paziente = max(self.paziente - 1, 0)
        if self.cda and tag in _CDA_NOME:
            self.pezzi.append(" ")
        elif tag in ("td", "th"):
            self.pezzi.append("\t")
        elif tag not in _IN_LINEA:
            self.pezzi.append("\n")

    def handle_data(self, dati):
        if not self.muto:
            self.pezzi.append(re.sub(r"\s+", " ", dati))


def _marcatura(dati):
    m = re.search(rb"""(?:encoding|charset)\s*=\s*["']?([A-Za-z0-9_\-]+)""", dati[:2000])
    testo = None
    if m:
        try:
            testo = dati.decode(m.group(1).decode("ascii"), "replace")
        except LookupError:
            pass
    if testo is None:
        testo = _decodifica(dati)
    cda = "<ClinicalDocument" in testo[:5000]
    lettore = _Marcatura(cda)
    lettore.feed(testo)
    lettore.close()
    righe = [re.sub(r" *\t *", "\t", r).strip(" ") for r in "".join(lettore.pezzi).split("\n")]
    return Documento("\n".join(r.rstrip("\t") for r in righe if r.strip()), "cda" if cda else "html")


# ------------------------------------------------------------------ file firmati .p7m

def _ber(d, i):
    """Un elemento BER a partire da i: (etichetta, inizio del contenuto, fine del contenuto o None
    se la lunghezza è indefinita)."""
    etichetta = d[i]
    i += 1
    if etichetta & 0x1F == 0x1F:
        while d[i] & 0x80:
            i += 1
        i += 1
    lung = d[i]
    i += 1
    if lung == 0x80:
        return etichetta, i, None
    if lung & 0x80:
        n = lung & 0x7F
        lung = int.from_bytes(d[i:i + n], "big")
        i += n
    if i + lung > len(d):
        raise ValueError("lunghezza oltre la fine del file")
    return etichetta, i, i + lung


def _ber_figli(d, i, fine):
    """Gli elementi contenuti tra i e fine (o fino al segno di chiusura, se fine è None)."""
    while (fine is None or i < fine) and i < len(d):
        if fine is None and d[i:i + 2] == b"\x00\x00":
            return
        etichetta, inizio, termine = _ber(d, i)
        if termine is None:
            termine = _ber_salta(d, inizio)
            yield etichetta, inizio, None
            i = termine
        else:
            yield etichetta, inizio, termine
            i = termine


def _ber_salta(d, i):
    """La posizione dopo il segno di chiusura di un contenuto di lunghezza indefinita che inizia in i."""
    for _ in _ber_figli(d, i, None):
        pass
    while d[i:i + 2] != b"\x00\x00":
        _, inizio, termine = _ber(d, i)
        i = _ber_salta(d, inizio) if termine is None else termine
    return i + 2


def _ber_ottetti(d, etichetta, inizio, fine):
    if not etichetta & 0x20:
        return d[inizio:fine]
    return b"".join(_ber_ottetti(d, e, a, b) for e, a, b in _ber_figli(d, inizio, fine))   # a pezzi


def _p7m_contenuto(d):
    """Il documento dentro una busta CMS SignedData (CAdES): ContentInfo > [0] > SignedData >
    encapContentInfo > [0] > OCTET STRING."""
    if d[:5] == b"-----":   # PEM
        d = b"".join(r for r in d.splitlines() if not r.startswith(b"-----"))
    if d[:1] != b"\x30":
        try:
            d = base64.b64decode(re.sub(rb"\s", b"", d), validate=True)
        except (binascii.Error, ValueError):
            raise RuntimeError("file .p7m non riconosciuto")
    try:
        _, inizio, fine = _ber(d, 0)
        info = list(_ber_figli(d, inizio, fine))
        if d[info[0][1]:info[0][2]] != bytes.fromhex("2a864886f70d010702"):
            raise RuntimeError("il file .p7m non è una busta firmata (forse è cifrato)")
        _, inizio, fine = info[1]
        _, inizio, fine = next(_ber_figli(d, inizio, fine))          # SignedData
        firmato = list(_ber_figli(d, inizio, fine))
        _, inizio, fine = firmato[2]                                  # encapContentInfo
        incapsulato = list(_ber_figli(d, inizio, fine))
        if len(incapsulato) < 2:
            raise RuntimeError("il file .p7m contiene solo la firma: il documento è in un file separato")
        _, inizio, fine = incapsulato[1]
        etichetta, inizio, fine = next(_ber_figli(d, inizio, fine))
        return _ber_ottetti(d, etichetta, inizio, fine)
    except (IndexError, ValueError, StopIteration) as e:
        raise RuntimeError(f"file .p7m rovinato: {e}")


# ------------------------------------------------------------------ riconoscimento del formato

def _leggi_dati(dati, nome, livello=0):
    testa = dati[:16]
    senza_spazi = dati[:400].lstrip(b"\xef\xbb\xbf \t\r\n")
    est = nome.rsplit(".", 1)[-1].lower() if "." in nome else ""
    if testa.startswith(b"%PDF") or (est == "pdf" and b"%PDF" in dati[:1024]):
        return _pdf(dati)
    if testa.startswith(b"PK\x03\x04"):
        return _zip(dati)
    if testa.startswith(b"\xd0\xcf\x11\xe0\xa1\xb1\x1a\xe1"):
        return _doc(dati)
    if senza_spazi.startswith(b"{\\rtf"):
        return _rtf(dati)
    if testa.startswith(b"\xff\xd8\xff"):
        return _immagine(dati, ".jpg")
    if testa.startswith(b"\x89PNG"):
        return _immagine(dati, ".png")
    if testa[:4] in (b"II*\x00", b"MM\x00*"):
        return _immagine(dati, ".tif")
    if testa.startswith(b"BM") and est == "bmp":
        return _immagine(dati, ".bmp")
    if testa[4:12] in (b"ftypheic", b"ftypheix", b"ftypmif1", b"ftypheif"):
        raise RuntimeError("è una foto in formato HEIC (iPhone): convertila in JPG e riprova")
    if est == "p7m" or (testa[:1] == b"\x30" and bytes.fromhex("2a864886f70d010702") in dati[:64]):
        if livello > 3:
            raise RuntimeError("troppe buste .p7m una dentro l'altra")
        doc = _leggi_dati(_p7m_contenuto(dati), re.sub(r"\.p7m$", "", nome, flags=re.I), livello + 1)
        if NOTA_P7M not in doc.note:
            doc.note.insert(0, NOTA_P7M)
        return doc
    if senza_spazi[:1] == b"<" and re.match(rb"<(\?xml|!doctype|html|clinicaldocument|[a-z][\w:.-]*[\s>])", senza_spazi, re.I):
        return _marcatura(dati)
    if b"\x00" in dati[:4096] and not testa.startswith((b"\xff\xfe", b"\xfe\xff")):
        raise RuntimeError(f"formato non riconosciuto (.{est}): salvalo come PDF e riprova" if est
                           else "formato non riconosciuto: salvalo come PDF e riprova")
    if testa.startswith((b"\xff\xfe", b"\xfe\xff")):
        return Documento(dati.decode("utf-16", "replace"), "testo")
    return Documento(_decodifica(dati), "testo")


def leggi_documento(percorso):
    """Il Documento (testo, formato, note) di un file, o RuntimeError con il motivo in italiano."""
    try:
        with open(percorso, "rb") as f:
            dati = f.read()
    except FileNotFoundError:
        raise RuntimeError(f"file non trovato: {percorso}")
    except OSError as e:
        raise RuntimeError(f"non riesco a leggere {percorso}: {e.strerror or e}")
    if not dati:
        raise RuntimeError(f"il file è vuoto: {percorso}")
    try:
        doc = _leggi_dati(dati, os.path.basename(percorso))
    except RuntimeError as e:
        raise RuntimeError(f"{percorso}: {e}")
    except RecursionError:
        raise RuntimeError(f"{percorso}: documento troppo annidato")
    doc.testo = _pulisci(doc.testo)
    if not doc.testo:
        raise RuntimeError(f"{percorso}: il documento non contiene testo")
    return doc


def originale(percorso):
    """Il documento così com'è, per mostrarlo accanto alla scheda: (dati, tipo MIME) se un
    browser lo sa mostrare (PDF, JPEG, PNG), altrimenti None. Di un file firmato .p7m, il
    documento che contiene."""
    try:
        with open(percorso, "rb") as f:
            dati = f.read()
        for _ in range(4):
            if dati[:4] == b"%PDF":
                return dati, "application/pdf"
            if dati[:3] == b"\xff\xd8\xff":
                return dati, "image/jpeg"
            if dati[:4] == b"\x89PNG":
                return dati, "image/png"
            if not (percorso.lower().endswith(".p7m") or bytes.fromhex("2a864886f70d010702") in dati[:64]):
                return None
            dati = _p7m_contenuto(dati)
    except (OSError, RuntimeError):
        pass
    return None


def testo_di(percorso):
    """Il testo del documento, o RuntimeError con il motivo in italiano."""
    return leggi_documento(percorso).testo


def main(argv):
    if not argv:
        print("Uso: leggi FILE...")
        return 2
    for flusso in (sys.stdout, sys.stderr):
        try:
            flusso.reconfigure(encoding="utf-8")
        except (AttributeError, ValueError):
            pass
    stato = 0
    for percorso in argv:
        if len(argv) > 1:
            print(f"===== {percorso} =====")
        try:
            doc = leggi_documento(percorso)
        except RuntimeError as e:
            print(f"Errore: {e}")
            stato = 1
            continue
        for nota in doc.note:   # su stderr: il testo del documento resta pulito
            print(f"Nota: {nota}", file=sys.stderr)
        print(doc.testo)
    return stato


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
