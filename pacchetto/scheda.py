"""scheda.py: dalla trascrizione del modello alla scheda di un documento, controllata sul testo.

Il modello trascrive il documento in un formato a righe (compiti/scheda.md). Qui, senza modello:
- si legge quel formato e se ne fa una scheda (un dizionario, salvabile in JSON);
- ogni voce si cerca nel testo del documento: un valore deve stare accanto al nome del suo esame,
  una diagnosi o un farmaco devono essere scritti nel documento. Quel che non si trova è segnato;
- il codice fiscale si cerca nel testo e si controlla con il suo carattere di controllo, e la
  data di nascita che contiene si confronta con quella trascritta;
- "fuori intervallo" si calcola dal valore e dall'intervallo scritti nel documento: è aritmetica,
  non un giudizio clinico.

La scheda è il formato di scambio tra chi legge i documenti e chi scriverà nel gestionale: prima
di trascriverla va sempre riletta dal medico. Solo libreria standard di Python (3.9 o più recente).
"""
import datetime
import re
import unicodedata

VERSIONE = 1
OK, CONTROLLA, ASSENTE = "ok", "controlla", "assente"

SEZIONI = ("TIPO", "DATA", "PAZIENTE", "NATO", "STRUTTURA", "ESAMI", "DIAGNOSI", "TERAPIE", "CONSIGLI")
ELENCHI = ("ESAMI", "DIAGNOSI", "TERAPIE", "CONSIGLI")
_TITOLO = re.compile(r"^[\s#*_>-]*(" + "|".join(SEZIONI) + r")[\s*_]*:[\s*_]*(.*)$", re.I)
_VUOTO = re.compile(r"^(-+|–|—|n\.?\s?d\.?|/+|nessun[oa']?\b.*|non (indicat|present|specificat|riportat|disponibil|rilevat|applicabil)\w*.*|"
                    r"(sezione |voce )?(vuot|assent)[oaie]( nel documento)?)\.?$", re.I)
_TRATTINO = re.compile(r"^(-+|–|—|n\.?\s?d\.?|/+)?$", re.I)   # una casella lasciata vuota
# Il segno con cui il laboratorio marca un valore fuori intervallo: asterischi e frecce; H e L
# solo dopo un numero e quando l'unità sta nella sua colonna ("131 L | mmol/L"), perché da sole
# "1,5 L" sono litri.
_SEGNO = re.compile(r"^(.*?\S)\s*(\*+|[↑↓]+)$")
_SEGNO_LETTERA = re.compile(r"^(.*?\d)\s+(H|L|\((?:alto|basso|H|L)\))$")
_VALORE_E_UNITA = re.compile(r"^([<>]?\s?-?\d[\d.,/]*)\s+([^\d\s*].*)$")
_NUMERO = r"-?\d+(?:[.,]\d+)?"
_SOSPESA = re.compile(r"\b(sospes[oaie]|sospender[e]|sospensione|interrott[oaie]|interromper[e]|stop|non (più )?assumere)\b", re.I)


# ------------------------------------------------------------------ codice fiscale

_CF = re.compile(r"(?<![A-Z0-9])[A-Z]{6}[0-9LMNPQRSTUV]{2}[ABCDEHLMPRST][0-9LMNPQRSTUV]{2}[A-Z][0-9LMNPQRSTUV]{3}[A-Z](?![A-Z0-9])")
_CF_DISPARI = dict(zip("0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ",
                       [1, 0, 5, 7, 9, 13, 15, 17, 19, 21, 1, 0, 5, 7, 9, 13, 15, 17, 19, 21,
                        2, 4, 18, 20, 11, 3, 6, 8, 12, 14, 16, 10, 22, 25, 24, 23]))
_CF_OMOCODIA = dict(zip("LMNPQRSTUV", "0123456789"))
_CF_MESI = "ABCDEHLMPRST"


def cf_valido(cf):
    """Vero se il carattere di controllo del codice fiscale torna."""
    cf = cf.upper()
    if not _CF.fullmatch(cf):
        return False
    somma = sum(_CF_DISPARI[c] if i % 2 == 0 else (int(c) if c.isdigit() else ord(c) - 65)
                for i, c in enumerate(cf[:15]))
    return chr(65 + somma % 26) == cf[15]


def cf_nascita(cf, oggi=None):
    """(data di nascita, sesso) scritti nel codice fiscale. Il secolo non c'è: si prende la data
    più recente che non sia nel futuro."""
    cf = cf.upper()
    cifre = "".join(_CF_OMOCODIA.get(c, c) for c in cf[6:8] + cf[9:11])
    anno2, giorno = int(cifre[:2]), int(cifre[2:])
    sesso = "F" if giorno > 40 else "M"
    giorno -= 40 if giorno > 40 else 0
    oggi = oggi or datetime.date.today()
    anno = oggi.year - oggi.year % 100 + anno2
    try:
        nascita = datetime.date(anno, _CF_MESI.index(cf[8]) + 1, giorno)
        if nascita > oggi:
            nascita = nascita.replace(year=anno - 100)
    except ValueError:
        return None, sesso
    return nascita, sesso


def codici_fiscali(testo):
    """I codici fiscali validi scritti nel testo, senza ripetizioni, nell'ordine in cui compaiono."""
    trovati = []
    for m in _CF.finditer(testo.upper()):
        if cf_valido(m.group()) and m.group() not in trovati:
            trovati.append(m.group())
    return trovati


# ------------------------------------------------------------------ il testo per il modello

def per_il_modello(testo):
    """Lo stesso testo con meno caratteri: le file di spazi delle colonne diventano due spazi.
    Su un PC senza scheda grafica ogni token letto costa tempo."""
    return re.sub(r"[ \u00a0]{3,}", "  ", testo)


def a_pezzi(testo, massimo=7000):
    """Il testo diviso in pezzi di al più `massimo` caratteri, tagliato tra una riga e l'altra
    (meglio se su una riga vuota). Un documento lungo non sta nel contesto del modello."""
    if len(testo) <= massimo:
        return [testo]
    pezzi, corrente = [], ""
    for blocco in re.split(r"(?<=\n)", testo):   # le righe, ognuna con il suo a capo
        while len(blocco) > massimo:             # una riga sola più lunga del limite
            pezzi.append(blocco[:massimo])
            blocco = blocco[massimo:]
        if len(corrente) + len(blocco) > massimo:
            taglio = corrente.rfind("\n\n", massimo // 2)   # una riga vuota nella seconda metà, se c'è
            if taglio > 0:
                pezzi.append(corrente[:taglio])
                corrente = corrente[taglio:].lstrip("\n")
            else:
                pezzi.append(corrente)
                corrente = ""
        corrente += blocco
    if corrente.strip():
        pezzi.append(corrente)
    return [p for p in pezzi if p.strip()]


# ------------------------------------------------------------------ dal formato a righe alla scheda

def _pulita(riga):
    riga = riga.strip().strip("`").strip()
    riga = re.sub(r"^(?:[-*•·]\s+|\d{1,2}[.)]\s+)", "", riga)      # punti elenco
    return riga.strip().strip("|").strip()


def interpreta(risposta):
    """La risposta del modello (compiti/scheda.md) in un dizionario: una stringa per le voci
    singole, una lista di righe per gli elenchi. Tollera grassetti, punti elenco e blocchi di codice."""
    voci = {s: ([] if s in ELENCHI else None) for s in SEZIONI}
    corrente = None
    for riga in risposta.splitlines():
        if riga.strip().startswith("```"):
            continue
        m = _TITOLO.match(riga)
        if m:
            corrente = m.group(1).upper()
            riga = m.group(2)
            if corrente not in ELENCHI:
                valore = _pulita(riga).strip("*_ ")
                voci[corrente] = None if not valore or _VUOTO.match(valore) else valore
                corrente = None
                continue
        if corrente is None:
            continue
        riga = _pulita(riga)
        if riga and not _VUOTO.match(riga):
            voci[corrente].append(riga)
    return voci


def unisci(parti):
    """Le voci di più pezzi dello stesso documento: per le voci singole vale il primo pezzo che
    le ha, gli elenchi si accodano senza righe ripetute."""
    tutto = {s: ([] if s in ELENCHI else None) for s in SEZIONI}
    for voci in parti:
        for s in SEZIONI:
            if s in ELENCHI:
                tutto[s] += [r for r in voci[s] if r not in tutto[s]]
            elif tutto[s] is None:
                tutto[s] = voci[s]
    return tutto


def _numero(testo):
    """Il numero scritto in `testo`, all'italiana (1.234,5) o con il punto decimale; None se non
    è un numero o se è ambiguo (2.310 può essere duemilatrecentodieci o due virgola trentuno)."""
    t = testo.strip().replace(" ", "")
    if re.fullmatch(r"-?\d{1,3}(\.\d{3})+,\d+", t) or re.fullmatch(r"-?\d{1,3}(\.\d{3}){2,}", t):
        return float(t.replace(".", "").replace(",", "."))
    if re.fullmatch(r"-?\d{1,3}\.\d{3}", t):
        return None
    if re.fullmatch(_NUMERO, t):
        return float(t.replace(",", "."))
    return None


def _data(testo):
    """Una data gg/mm/aaaa (anche con punti o trattini) come datetime.date, o None."""
    m = re.search(r"(?<!\d)(\d{1,2})[/.\-](\d{1,2})[/.\-](\d{4})(?!\d)", testo or "")
    if not m:
        return None
    try:
        return datetime.date(int(m.group(3)), int(m.group(2)), int(m.group(1)))
    except ValueError:
        return None


def intervallo(riferimento):
    """(minimo, massimo, estremi compresi) dall'intervallo di riferimento scritto nel documento;
    None dove manca o non si capisce."""
    r = riferimento.strip().lower().replace("≤", "<=").replace("≥", ">=")
    r = re.sub(r"^(da|tra)\s+", "", r).replace(" e ", " - ") if re.match(r"(da|tra)\s", r) else r
    r = re.sub(r"\bfino\s+a\b", "<=", r)
    r = re.sub(r"\b(inferiore|minore)\s+(a|di)\b|\bmax\.?", "<", r)
    r = re.sub(r"\b(superiore|maggiore|oltre)\s*(a|di)?\b|\bmin\.?", ">", r)
    m = re.fullmatch(rf"({_NUMERO})\s*(?:-|–|—|÷|\ba\b)\s*({_NUMERO})", r)
    if m:
        basso, alto = _numero(m.group(1)), _numero(m.group(2))
        return (basso, alto, True) if basso is not None and alto is not None and basso <= alto else None
    m = re.fullmatch(rf"(<=?|>=?)\s*(?:a|di)?\s*({_NUMERO})", r)
    if m and _numero(m.group(2)) is not None:
        n, compreso = _numero(m.group(2)), m.group(1).endswith("=")
        return (None, n, compreso) if m.group(1)[0] == "<" else (n, None, compreso)
    return None


def _fuori(valore, limiti):
    if valore is None or limiti is None:
        return None
    basso, alto, compreso = limiti
    if basso is not None and (valore < basso or (valore == basso and not compreso)):
        return True
    if alto is not None and (valore > alto or (valore == alto and not compreso)):
        return True
    return False


def _esame(riga):
    campi = [c.strip() for c in riga.split("|")]
    campi += [""] * (4 - len(campi))
    nome, risultato, unita, riferimento = campi[:4]
    segno = ""
    unita, riferimento = ("" if _TRATTINO.match(c) else c for c in (unita, riferimento))
    m = _SEGNO.match(risultato) or (_SEGNO_LETTERA.match(risultato) if unita else None)
    if m:
        risultato, segno = m.group(1), m.group(2)
    if not unita:   # "68 kg" in una colonna sola
        m = _VALORE_E_UNITA.match(risultato)
        if m:
            risultato, unita = m.group(1), m.group(2)
    m = re.match(r"(\*+)\s*(.*)$", unita)   # il segno del laboratorio finito nella colonna dell'unità
    if m:
        segno, unita = segno or m.group(1), m.group(2)
    if unita and unita.lower() == risultato.lower() and _numero(risultato) is None:
        unita = ""   # "assente | assente": il modello ha ripetuto il risultato dove l'unità non c'è
    valore = _numero(risultato)
    fuori = _fuori(valore, intervallo(riferimento))
    if fuori is None and valore is None and riferimento and risultato:
        if _base(risultato) == _base(riferimento):   # "assente" con riferimento "assenti"
            fuori = False
    return {"nome": nome, "risultato": risultato, "unita": unita, "riferimento": riferimento, "segno": segno,
            "valore": valore, "fuori_intervallo": fuori}


def _terapia(riga):
    campi = [c.strip() for c in riga.split("|")]
    posologia = " | ".join(c for c in campi[1:] if not _TRATTINO.match(c))
    # Un farmaco sospeso sta nell'elenco delle terapie, ma non va trascritto come terapia in corso.
    return {"farmaco": campi[0], "posologia": posologia, "sospesa": bool(_SOSPESA.search(riga))}


# ------------------------------------------------------------------ il controllo sul testo

def _senza_accenti(s):
    return "".join(c for c in unicodedata.normalize("NFD", s) if unicodedata.category(c) != "Mn")


def _base(s):
    """Per confrontare parole: minuscole, senza accenti, senza la vocale finale (assente, assenti)."""
    return re.sub(r"[aeiou]$", "", _senza_accenti(s.strip().lower()))


def _piano(s):
    """Minuscole, senza accenti; parentesi, due punti e spazi ripetuti diventano uno spazio."""
    s = _senza_accenti(s.lower()).replace("\u00b5", "u").replace("\u03bc", "u")
    return re.sub(r"[\s()\[\]{}:;|=\"'\u2018\u2019\u201c\u201d]+", " ", s).strip()


def _lettere(s):
    """Solo lettere e cifre: per vedere se una frase è copiata dal documento, a parte la punteggiatura."""
    return re.sub(r"[^a-z0-9]+", "", _senza_accenti(s.lower()))


_GETTONE = re.compile(r"(?<![\w.,/])[<>]?\s?\d[\d.,/]*")


def _uguali(a, b):
    a, b = a.strip().rstrip(".,/").replace(" ", ""), b.strip().rstrip(".,/").replace(" ", "")
    if a == b:
        return True
    na, nb = _numero(a), _numero(b)
    return na is not None and na == nb


class Testo:
    """Il testo del documento, preparato per cercarci le voci della scheda."""

    def __init__(self, testo):
        self.piano = _piano(testo)
        self.lettere = _lettere(testo)
        self.parole = set(re.findall(r"[a-z]{4,}", _senza_accenti(testo.lower())))
        self.numeri = set(n.rstrip(".,/") for n in re.findall(r"\d[\d.,/]*", testo))

    def _dopo(self, nome, risultato, entro=70):
        """Se dopo un punto in cui è scritto `nome` il primo valore che segue è `risultato`: il
        segno che il laboratorio ha messo accanto al valore (asterischi, frecce; "" se non c'è).
        Altrimenti None."""
        numerico = bool(re.match(r"[<>]?\s?\d", risultato))
        for m in re.finditer(r"(?<![a-z0-9])" + re.escape(nome) + r"(?![a-z0-9])", self.piano):
            seguito = self.piano[m.end():m.end() + entro]
            if numerico:
                trovato = _GETTONE.search(seguito.replace("*", " "))   # un asterisco prima del valore non conta
                if not (trovato and _uguali(trovato.group(), risultato)):
                    continue
            else:
                trovato = re.match(r"[\W]*" + re.escape(_piano(risultato)) + r"(?![a-z0-9])", seguito)
                if not trovato:
                    continue
            segno = re.match(r"\s?(\*+|[\u2191\u2193]+)", seguito[trovato.end():])
            return segno.group(1) if segno else ""
        return None

    def esame(self, nome, risultato):
        """(esito, segno del laboratorio). OK se nel documento il risultato è il primo valore dopo
        il nome dell'esame; CONTROLLA se il valore c'è ma non accanto a quel nome; ASSENTE se quel
        valore nel documento non c'è."""
        if not risultato:
            return ASSENTE, ""
        parole = _piano(nome).replace("*", " ").split()
        # Il nome intero; se nel documento va a capo a metà, le sue prime parole.
        for quante in range(len(parole), 0, -1):
            inizio = " ".join(parole[:quante])
            if len(inizio) >= 3:
                segno = self._dopo(inizio, risultato)
                if segno is not None:
                    return OK, segno
        r = _piano(risultato)
        if re.match(r"[<>]?\s?\d", r):
            presente = any(_uguali(g.group(), r) for g in _GETTONE.finditer(self.piano))
        else:
            presente = bool(r) and r in self.piano
        return (CONTROLLA if presente else ASSENTE), ""

    def frase(self, frase):
        """OK se la frase è copiata dal documento; CONTROLLA se è riscritta con parole e numeri del
        documento; ASSENTE se contiene parole o numeri che nel documento non ci sono."""
        if not frase.strip():
            return ASSENTE
        if _lettere(frase) in self.lettere:
            return OK
        parole = re.findall(r"[a-z]{4,}", _senza_accenti(frase.lower()))
        numeri = [n.rstrip(".,/") for n in re.findall(r"\d[\d.,/]*", frase)]
        if all(p in self.parole for p in parole) and all(n in self.numeri for n in numeri):
            return CONTROLLA
        return ASSENTE


def componi(voci, testo, formato="", note=(), ocr=False, oggi=None):
    """La scheda: le voci trascritte dal modello, controllate una per una sul testo del documento."""
    t = Testo(testo)
    avvisi = list(note)
    scheda = {
        "versione": VERSIONE,
        "documento": {"formato": formato, "ocr": ocr, "tipo": voci["TIPO"], "data": voci["DATA"],
                      "struttura": voci["STRUTTURA"]},
        "paziente": {"nome": voci["PAZIENTE"], "nato": voci["NATO"], "codice_fiscale": None, "sesso": None},
        "esami": [], "diagnosi": [], "terapie": [], "consigli": [], "avvisi": avvisi,
    }
    doc, paz = scheda["documento"], scheda["paziente"]
    data = _data(doc["data"])
    doc["data_iso"] = data.isoformat() if data else None
    if doc["data"] and t.frase(doc["data"]) != OK:
        avvisi.append(f"la data del documento ({doc['data']}) non è scritta così nel documento: controllala")
    if paz["nome"] and t.frase(paz["nome"]) == ASSENTE:
        avvisi.append(f"il nome del paziente ({paz['nome']}) non è scritto così nel documento: controllalo")
    if not paz["nome"]:
        avvisi.append("nel documento non ho trovato il nome del paziente")

    # Il codice fiscale non lo trascrive il modello: si cerca nel testo e si controlla.
    nato = _data(paz["nato"])
    paz["nato_iso"] = nato.isoformat() if nato else None
    codici = codici_fiscali(testo)
    coerenti = [c for c in codici if nato and cf_nascita(c, oggi)[0] == nato]
    scelto = (coerenti or codici or [None])[0]
    if scelto:
        paz["codice_fiscale"] = scelto
        nascita, paz["sesso"] = cf_nascita(scelto, oggi)
        if len(set(coerenti or codici)) > 1:
            avvisi.append("nel documento ci sono più codici fiscali (" + ", ".join(codici)
                          + "): controlla quale è del paziente")
        if nato and nascita and nascita != nato:
            avvisi.append(f"la data di nascita trascritta ({paz['nato']}) non è quella del codice fiscale "
                          f"{scelto} ({nascita:%d/%m/%Y}): controlla che il documento sia di un solo paziente")
        elif not nato and nascita:
            paz["nato"], paz["nato_iso"] = f"{nascita:%d/%m/%Y}", nascita.isoformat()
            avvisi.append("la data di nascita viene dal codice fiscale: nel documento non l'ho trovata")
    else:
        if re.search(r"codice\s+fiscale|\bc\.?\s?f\.?\b", testo, re.I) and _CF.search(testo.upper()):
            avvisi.append("nel documento c'è un codice fiscale che non supera il controllo: forse è scritto male")
        else:
            avvisi.append("nel documento non c'è il codice fiscale: il paziente va riconosciuto da nome e data di nascita")
        if paz["nato"] and t.frase(paz["nato"]) != OK:
            avvisi.append(f"la data di nascita ({paz['nato']}) non è scritta così nel documento: controllala")

    for riga in voci["ESAMI"]:
        e = _esame(riga)
        e["verifica"], segno = t.esame(e["nome"], e["risultato"])
        e["segno"] = e["segno"] or segno   # il segno del laboratorio, trascritto o ritrovato nel testo
        if e["fuori_intervallo"] is None and e["segno"]:
            e["fuori_intervallo"] = True   # segnato dal laboratorio, anche se l'intervallo non si calcola
        # Con l'OCR una virgola persa moltiplica il valore per dieci o per cento.
        limiti = intervallo(e["riferimento"])
        e["sospetto"] = bool(ocr and e["valore"] is not None and limiti and (
            (limiti[1] and e["valore"] >= 5 * limiti[1]) or (limiti[0] and e["valore"] * 5 <= limiti[0])))
        scheda["esami"].append(e)
    for riga in voci["DIAGNOSI"]:
        scheda["diagnosi"].append({"testo": riga, "verifica": t.frase(riga)})
    for riga in voci["TERAPIE"]:
        f = _terapia(riga)
        esiti = [t.frase(f["farmaco"])] + ([t.frase(f["posologia"])] if f["posologia"] else [])
        f["verifica"] = ASSENTE if ASSENTE in esiti else CONTROLLA if CONTROLLA in esiti else OK
        scheda["terapie"].append(f)
    for riga in voci["CONSIGLI"]:
        scheda["consigli"].append({"testo": riga, "verifica": t.frase(riga)})
    if ocr and scheda["esami"]:
        avvisi.append("il testo viene da una scansione: confronta ogni numero con l'originale, il controllo "
                      "sul testo non vede gli errori dell'OCR")
    return scheda


def trascrivi(testo, chiedi, massimo=7000):
    """Le voci di un documento, fatto trascrivere al modello un pezzo alla volta.

    `chiedi(pezzo)` manda un pezzo al modello e restituisce (risposta, motivo della fine). Se
    una risposta si ferma al limite di token ("length") il pezzo si divide in due e si riprova:
    meglio più lento che perdere delle righe. Restituisce (voci, troncato): troncato è vero se
    una risposta è rimasta a metà anche dopo le divisioni."""
    troncato = []

    def pezzo(testo, livello):
        risposta, motivo = chiedi(testo)
        if motivo == "length" and livello < 3 and len(testo) > 1500:
            meta = a_pezzi(testo, len(testo) // 2 + 200)
            if len(meta) > 1:
                return [voci for parte in meta for voci in pezzo(parte, livello + 1)]
        if motivo == "length":
            troncato.append(True)
        return [interpreta(risposta)]

    parti = [voci for p in a_pezzi(per_il_modello(testo), massimo) for voci in pezzo(p, 0)]
    return unisci(parti), bool(troncato)


def da_documento(documento, chiedi, massimo=7000, file="", oggi=None):
    """La scheda di un documento letto da leggi.py (testo, formato, note, ocr): trascritto dal
    modello attraverso `chiedi` (vedi trascrivi) e poi controllato sul suo testo."""
    voci, troncato = trascrivi(documento.testo, chiedi, massimo)
    note = list(documento.note)
    if troncato:
        note.append("una risposta del modello si è fermata al limite di token: alcune voci possono mancare")
    scheda = componi(voci, documento.testo, documento.formato, note, documento.ocr, oggi)
    scheda["documento"]["file"] = file
    return scheda


def correggi_esame(esame, risultato):
    """Il medico ha corretto a mano il risultato di un esame: resta quello letto dal documento
    (risultato_letto), e numero e "fuori intervallo" si ricalcolano dal valore nuovo."""
    risultato = re.sub(r"\s+", " ", risultato).strip()
    esame.setdefault("risultato_letto", esame["risultato"])
    esame["risultato"] = risultato
    esame["corretto"] = risultato != esame["risultato_letto"]
    esame["valore"] = _numero(risultato)
    esame["fuori_intervallo"] = _fuori(esame["valore"], intervallo(esame["riferimento"]))
    if esame["fuori_intervallo"] is None and esame.get("segno") and not esame["corretto"]:
        esame["fuori_intervallo"] = True
    esame["sospetto"] = False if esame["corretto"] else esame.get("sospetto", False)
    return esame


def da_controllare(scheda):
    """Le voci che il medico deve guardare prima delle altre: (sezione, voce, motivo)."""
    voci = []
    for e in scheda["esami"]:
        nome = f"{e['nome']} = {e['risultato']} {e['unita']}".strip()
        if e.get("corretto"):   # l'ha già guardato e corretto il medico
            continue
        if e["verifica"] == ASSENTE:
            voci.append(("esame", nome, "questo valore nel documento non c'è"))
        elif e["verifica"] == CONTROLLA:
            voci.append(("esame", nome, "il valore c'è nel documento, ma non subito dopo questo nome"))
        elif e.get("sospetto"):
            voci.append(("esame", nome, "valore molto lontano dall'intervallo: forse l'OCR ha perso una virgola"))
    for sezione, chiave in (("diagnosi", "diagnosi"), ("terapia", "terapie"), ("consiglio", "consigli")):
        for v in scheda[chiave]:
            testo = v.get("testo") or f"{v['farmaco']} | {v['posologia']}".rstrip(" |")
            if v["verifica"] == ASSENTE:
                voci.append((sezione, testo, "contiene parole o numeri che nel documento non ci sono"))
            elif v["verifica"] == CONTROLLA:
                voci.append((sezione, testo, "non è copiata alla lettera dal documento"))
    return voci


# ------------------------------------------------------------------ la scheda da leggere

_MARCA = {OK: "ok", CONTROLLA: "??", ASSENTE: "NO"}


def _tabella(righe):
    larghezze = [max(len(r[i]) for r in righe) for i in range(len(righe[0]))]
    return ["  " + "  ".join(c.ljust(n) for c, n in zip(r, larghezze)).rstrip() for r in righe]


def mostra(scheda):
    """La scheda come testo, da rileggere accanto al documento."""
    doc, paz = scheda["documento"], scheda["paziente"]
    righe = ["SCHEDA DEL DOCUMENTO (trascrizione automatica: da rileggere prima di usarla)", ""]
    righe.append("Documento:      " + " - ".join(x for x in (doc["tipo"], doc["data"], doc["struttura"]) if x))
    nato = "nata il" if paz["sesso"] == "F" else "nato il" if paz["sesso"] == "M" else "nato/a il"
    righe.append("Paziente:       " + (paz["nome"] or "non trovato") + (f", {nato} {paz['nato']}" if paz["nato"] else ""))
    righe.append("Codice fiscale: " + (paz["codice_fiscale"] + " (carattere di controllo corretto)" if paz["codice_fiscale"] else "non trovato"))
    righe.append("")
    righe.append("La prima colonna dice se la voce è stata ritrovata nel documento: ok = sì, ?? = da controllare, NO = non c'è.")
    if scheda["esami"]:
        fuori = sum(1 for e in scheda["esami"] if e["fuori_intervallo"])
        righe += ["", f"ESAMI ({len(scheda['esami'])}, di cui {fuori} fuori intervallo)"]
        righe += _tabella([(_MARCA[e["verifica"]], e["nome"], e["risultato"], e["unita"], e["riferimento"],
                            "FUORI INTERVALLO" if e["fuori_intervallo"] else "") for e in scheda["esami"]])
    if scheda["diagnosi"]:
        righe += ["", f"DIAGNOSI ({len(scheda['diagnosi'])})"] + _tabella([(_MARCA[d["verifica"]], d["testo"]) for d in scheda["diagnosi"]])
    if scheda["terapie"]:
        righe += ["", f"TERAPIE ({len(scheda['terapie'])})"]
        righe += _tabella([(_MARCA[f["verifica"]], f["farmaco"], f["posologia"],
                            "SOSPESA: non è una terapia in corso" if f["sospesa"] else "") for f in scheda["terapie"]])
    if scheda["consigli"]:
        righe += ["", f"CONSIGLI ({len(scheda['consigli'])})"] + _tabella([(_MARCA[c["verifica"]], c["testo"]) for c in scheda["consigli"]])
    if not any(scheda[k] for k in ("esami", "diagnosi", "terapie", "consigli")):
        righe += ["", "Nel documento non ho trovato esami, diagnosi, terapie o consigli."]
    dubbi = da_controllare(scheda)
    if dubbi:
        righe += ["", f"DA CONTROLLARE PER PRIME ({len(dubbi)})"]
        righe += [f"  - {sezione}: {voce}\n      {motivo}" for sezione, voce, motivo in dubbi]
    if scheda["avvisi"]:
        righe += ["", "AVVISI"] + [f"  - {a}" for a in scheda["avvisi"]]
    righe += ["", "Il controllo sul testo trova le voci inventate o scambiate; non trova quelle saltate:",
              "scorri il documento per vedere che non manchi nulla."]
    return "\n".join(righe)
