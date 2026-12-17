"""tastiera.py: la scrittura guidata.

Il medico mette il cursore in un campo del gestionale e preme un tasto: MedAgent scrive lì il
prossimo valore della scheda, come se lo battesse lui. Non serve sapere com'è fatto il
gestionale: funziona con qualunque programma che accetti la tastiera.

Le regole, tutte qui:
- si scrive solo dopo che il medico ha dichiarato di aver controllato il paziente;
- il primo programma in cui si scrive diventa quello della scheda: se poi il cursore è in un
  altro programma, non si scrive;
- si aspetta che i tasti della combinazione siano rilasciati, altrimenti cambierebbero quel che
  si scrive;
- ogni valore scritto finisce nel registro.

Cosa si batte per ogni voce lo dice un modello di battitura: "{risultato}", oppure
"{nome}{TAB}{risultato}{INVIO}". Lo strato che parla con Windows (tasto globale, battitura) è
in fondo; il resto non dipende dal sistema e si prova con una tastiera finta. Solo libreria
standard di Python (3.9 o più recente).
"""
import datetime
import json
import os
import re
import threading
import time
import unicodedata

CAMPI = ("nome", "risultato", "unita", "riferimento", "data")
TASTI = ("TAB", "INVIO", "GIU", "SU", "DESTRA", "SINISTRA")
MODELLI = (   # quelli proposti nella finestra; se ne può scrivere uno proprio
    ("{risultato}", "solo il risultato"),
    ("{risultato}{TAB}", "il risultato, poi Tab"),
    ("{risultato}{INVIO}", "il risultato, poi Invio"),
    ("{risultato}{GIU}", "il risultato, poi freccia giù"),
    ("{nome}{TAB}{risultato}{TAB}", "nome, Tab, risultato, Tab"),
)
_PEZZO = re.compile(r"\{([^{}]*)\}|([^{}]+)|([{}])")


def controlla_modello(modello):
    """Il modello di battitura ripulito, o ValueError con il motivo in italiano."""
    modello = (modello or "").strip()
    if not modello:
        raise ValueError("il modello di battitura è vuoto")
    if len(modello) > 200:
        raise ValueError("il modello di battitura è troppo lungo")
    for nome, _, graffa in _PEZZO.findall(modello):
        if graffa:
            raise ValueError("nel modello di battitura c'è una parentesi graffa spaiata")
        if nome and nome not in CAMPI and nome not in TASTI:
            raise ValueError(f"{{{nome}}} non esiste: i campi sono " + ", ".join("{%s}" % c for c in CAMPI)
                             + "; i tasti " + ", ".join("{%s}" % t for t in TASTI))
    if not any(nome in CAMPI for nome, _, _ in _PEZZO.findall(modello)):
        raise ValueError("il modello di battitura non scrive nessun campo della scheda")
    return modello


def _una_riga(testo):
    """Un valore su una riga sola e senza caratteri di controllo: un a capo sarebbe un Invio."""
    return re.sub(r"\s+", " ", "".join(c for c in str(testo or "") if c >= " " or c in "\t\n\r")).strip()


def passi(modello, voce):
    """Cosa battere per una voce: una lista di ("testo", stringa) e ("tasto", nome)."""
    lista = []
    for nome, testo, _ in _PEZZO.findall(controlla_modello(modello)):
        if nome in TASTI:
            lista.append(("tasto", nome))
        else:
            scritto = _una_riga(voce.get(nome, "")) if nome else testo
            if scritto:
                lista.append(("testo", scritto))
    return lista


def anteprima(modello, voce):
    """Gli stessi passi, leggibili: 1,48 [Tab]"""
    nomi = {"TAB": "Tab", "INVIO": "Invio", "GIU": "↓", "SU": "↑", "DESTRA": "→", "SINISTRA": "←"}
    return " ".join(cosa if tipo == "testo" else f"[{nomi[cosa]}]" for tipo, cosa in passi(modello, voce))


class Registro:
    """Il registro delle scritture: una riga JSON per ogni valore che MedAgent ha battuto in un
    programma, in un file per mese. Serve a ricostruire cosa è stato scritto, dove e quando."""

    def __init__(self, cartella):
        self.cartella, self._chiave = cartella, threading.Lock()

    def annota(self, azione, **campi):
        adesso = datetime.datetime.now()
        riga = {"quando": adesso.isoformat(timespec="seconds"), "azione": azione, **campi}
        with self._chiave:
            os.makedirs(self.cartella, exist_ok=True)
            with open(os.path.join(self.cartella, f"{adesso:%Y-%m}.jsonl"), "a", encoding="utf-8") as f:
                f.write(json.dumps(riga, ensure_ascii=False) + "\n")


def _senza_accenti(s):
    return "".join(c for c in unicodedata.normalize("NFD", s) if unicodedata.category(c) != "Mn").lower()


def nome_nel_titolo(nome, titolo):
    """Molti gestionali mettono il nome del paziente nel titolo della finestra. Vero se nel
    titolo ci sono tutte le parole del nome, falso se non ce n'è nessuna, None se non si può
    dire (titolo vuoto, nome mancante, solo alcune parole). È un indizio in più per il medico,
    non un controllo: il gestionale può non scrivere il nome nel titolo."""
    parole = [p for p in re.findall(r"[a-z]+", _senza_accenti(nome or "")) if len(p) >= 2]
    nel_titolo = set(re.findall(r"[a-z]+", _senza_accenti(titolo or "")))
    if not parole or not nel_titolo:
        return None
    trovate = sum(1 for p in parole if p in nel_titolo)
    return True if trovate == len(parole) else False if trovate == 0 else None


class Scrittura:
    """Lo stato della scrittura guidata: quale scheda è attiva, qual è il prossimo valore, in
    quale programma si sta scrivendo. `tastiera` è lo strato del sistema (o una finta, nelle
    prove); `registro` può mancare."""

    def __init__(self, tastiera, registro=None):
        self.tastiera, self.registro = tastiera, registro
        self._chiave = threading.RLock()
        self._ferma()
        self.messaggio, self.esito, self.versione = "", "", 0

    def _ferma(self):
        self.id, self.voci, self.modello, self.indice = None, [], MODELLI[0][0], 0
        self.programma, self.paziente, self.documento, self.scritti = None, {}, "", set()
        self.titolo_con_paziente = None

    # --- comandi dalla finestra

    def attiva(self, id_scheda, voci, modello, paziente, documento="", controllato=False):
        """Prepara la scrittura delle `voci` di una scheda: dizionari con i CAMPI e con "riga",
        il numero della riga nella scheda, che serve alla finestra per mostrare a che punto si è."""
        with self._chiave:
            if not controllato:
                raise ValueError("prima conferma di aver controllato che nel gestionale sia aperto questo paziente")
            if not voci:
                raise ValueError("non c'è nessuna voce scelta da scrivere")
            modello = controlla_modello(modello)
            self._ferma()
            self.id, self.voci, self.modello = id_scheda, [dict(v) for v in voci], modello
            self.paziente, self.documento = dict(paziente or {}), documento
            self._dico("ok", "Pronto: metti il cursore nel campo del gestionale e premi il tasto.")

    def ferma(self, messaggio="Scrittura fermata."):
        with self._chiave:
            self._ferma()
            self._dico("", messaggio)

    def sblocca(self):
        """Dimentica il programma di destinazione: il prossimo in cui si scrive diventa quello nuovo."""
        with self._chiave:
            self.programma = None
            self._dico("ok", "Il prossimo programma in cui scrivi diventa quello della scheda.")

    def vai(self, riga):
        """Il prossimo valore da scrivere diventa quello della riga indicata."""
        with self._chiave:
            for i, voce in enumerate(self.voci):
                if voce.get("riga") == riga:
                    self.indice = i
                    return self._dico("ok", "")

    def aggiorna(self, voci, modello):
        """Il medico ha cambiato la scheda mentre scriveva (un valore corretto, una riga tolta):
        le voci si sostituiscono e si resta sulla stessa riga, o sulla prima che viene dopo."""
        with self._chiave:
            if self.id is None:
                return
            if not voci:
                return self.ferma("Non ci sono più voci scelte: scrittura fermata.")
            riga = self.voci[self.indice].get("riga") if self.indice < len(self.voci) else None
            self.voci, self.modello = [dict(v) for v in voci], controlla_modello(modello)
            dopo = [i for i, v in enumerate(self.voci) if riga is not None and v.get("riga", -1) >= riga]
            self.indice = dopo[0] if dopo else len(self.voci)
            self._dico(self.esito, self.messaggio)

    def salta(self):
        with self._chiave:
            if self.id is None:
                return self._rifiuta("Nessuna scheda attiva.")
            if self.indice < len(self.voci):
                self.indice += 1
            self._dico("ok", "Saltato." if self.indice < len(self.voci) else "Finito: non ci sono altre voci.")

    def indietro(self):
        with self._chiave:
            if self.id is None:
                return self._rifiuta("Nessuna scheda attiva.")
            self.indice = max(self.indice - 1, 0)
            self._dico("ok", "Tornato indietro di una voce.")

    # --- il tasto

    def premi(self):
        """Il medico ha premuto il tasto: scrive la voce corrente nel campo che ha il cursore."""
        with self._chiave:
            if self.id is None:
                return self._rifiuta("Nessuna scheda attiva: apri una scheda nella finestra di MedAgent e premi «Inizia a scrivere».")
            if self.indice >= len(self.voci):
                return self._rifiuta("Finito: tutte le voci scelte sono state scritte.")
            if not self.tastiera.rilasciati():
                return self._rifiuta("Rilascia i tasti e riprova.")
            programma, titolo = self.tastiera.in_primo_piano()
            if not programma:
                return self._rifiuta("Non riesco a capire in quale programma è il cursore (gira come amministratore?).")
            if self.programma and programma != self.programma:
                return self._rifiuta(f"Il cursore è in {programma}, ma questa scheda si scrive in {self.programma}: "
                                     "clicca nel campo giusto, oppure premi «Cambia programma» nella finestra.")
            voce = self.voci[self.indice]
            try:
                for tipo, cosa in passi(self.modello, voce):
                    (self.tastiera.scrivi if tipo == "testo" else self.tastiera.tasto)(cosa)
            except OSError as e:
                return self._rifiuta(f"Windows ha rifiutato la scrittura ({e}): il programma gira come amministratore?")
            self.programma = programma
            self.scritti.add(voce.get("riga", self.indice))
            if self.registro:
                self.registro.annota("scritto", documento=self.documento, paziente=self.paziente.get("nome"),
                                     codice_fiscale=self.paziente.get("codice_fiscale"), voce=voce.get("nome"),
                                     battuto=anteprima(self.modello, voce), programma=programma)
            self.indice += 1
            self.titolo_con_paziente = nome_nel_titolo(self.paziente.get("nome"), titolo)
            self._dico("ok", f"Scritto: {voce.get('nome')} = {voce.get('risultato')}"
                       + ("" if self.indice < len(self.voci) else ". Finito: era l'ultima voce."))

    def _rifiuta(self, motivo):
        self.tastiera.suono()
        self._dico("no", motivo)

    def _dico(self, esito, messaggio):
        self.esito, self.messaggio, self.versione = esito, messaggio, self.versione + 1

    def stato(self):
        """Quel che la finestra mostra."""
        with self._chiave:
            prossima = self.voci[self.indice] if self.id is not None and self.indice < len(self.voci) else None
            return {
                "attiva": self.id, "indice": self.indice, "totale": len(self.voci), "scritti": sorted(self.scritti),
                "righe": [v.get("riga") for v in self.voci],
                "modello": self.modello, "programma": self.programma, "messaggio": self.messaggio,
                "esito": self.esito, "versione": self.versione, "titolo_con_paziente": self.titolo_con_paziente,
                "prossima": prossima and {"nome": prossima.get("nome"), "riga": prossima.get("riga"),
                                          "battuto": anteprima(self.modello, prossima)},
            }


# ------------------------------------------------------------------ tasti globali

def analizza_tasto(combinazione):
    """"ctrl+alt+v" in (modificatori, codice del tasto) di Windows, o ValueError."""
    modificatori, codice = 0, None
    for parte in combinazione.lower().replace(" ", "").split("+"):
        if parte in ("ctrl", "control"):
            modificatori |= 0x0002
        elif parte == "alt":
            modificatori |= 0x0001
        elif parte in ("shift", "maiusc"):
            modificatori |= 0x0004
        elif parte == "win":
            modificatori |= 0x0008
        elif re.fullmatch(r"f([1-9]|1[0-9]|2[0-4])", parte):
            codice = 0x70 + int(parte[1:]) - 1
        elif re.fullmatch(r"[a-z0-9]", parte):
            codice = ord(parte.upper())
        else:
            raise ValueError(f"tasto non riconosciuto: {parte!r} in {combinazione!r}")
    if codice is None:
        raise ValueError(f"in {combinazione!r} manca il tasto (una lettera, una cifra o F1-F24)")
    if not modificatori and not 0x70 <= codice <= 0x87:
        raise ValueError(f"{combinazione!r}: una lettera da sola non può essere un tasto globale, aggiungi ctrl o alt")
    return modificatori, codice


def mostra_tasto(combinazione):
    """ctrl+alt+v come lo legge una persona: Ctrl+Alt+V"""
    return "+".join(p.upper() if len(p) <= 3 and p not in ("ctrl", "alt", "win") else p.capitalize()
                    for p in combinazione.lower().replace(" ", "").split("+"))


TASTI_PREDEFINITI = {"scrivi": "ctrl+alt+v", "salta": "ctrl+alt+s", "indietro": "ctrl+alt+z"}


def tasti_scelti(ambiente=None):
    """I tre tasti globali: quelli predefiniti, o quelli di MEDAGENT_TASTI ("scrivi=f9,salta=f10")."""
    scelti = dict(TASTI_PREDEFINITI)
    for coppia in ((ambiente if ambiente is not None else os.environ).get("MEDAGENT_TASTI") or "").split(","):
        if "=" in coppia:
            azione, tasto = (x.strip().lower() for x in coppia.split("=", 1))
            if azione in scelti:
                analizza_tasto(tasto)
                scelti[azione] = tasto
    return scelti


# ------------------------------------------------------------------ Windows

def tastiera_di_sistema():
    """La tastiera di questo sistema, o None dove la scrittura guidata non c'è (per ora solo Windows)."""
    return TastieraWindows() if os.name == "nt" else None


class TastieraWindows:
    """Batte testo e tasti nel programma in primo piano e ascolta i tasti globali, con le funzioni
    di Windows (user32). Niente da installare."""

    _TASTI = {"TAB": (0x09, False), "INVIO": (0x0D, False), "GIU": (0x28, True), "SU": (0x26, True),
              "DESTRA": (0x27, True), "SINISTRA": (0x25, True)}

    def __init__(self, pausa=0.004):
        import ctypes
        from ctypes import wintypes
        self.ct, self.wt, self.pausa = ctypes, wintypes, pausa
        self.u = ctypes.WinDLL("user32", use_last_error=True)
        self.k = ctypes.WinDLL("kernel32", use_last_error=True)
        ulong_ptr = ctypes.c_size_t

        class MOUSEINPUT(ctypes.Structure):
            _fields_ = [("dx", wintypes.LONG), ("dy", wintypes.LONG), ("mouseData", wintypes.DWORD),
                        ("dwFlags", wintypes.DWORD), ("time", wintypes.DWORD), ("dwExtraInfo", ulong_ptr)]

        class KEYBDINPUT(ctypes.Structure):
            _fields_ = [("wVk", wintypes.WORD), ("wScan", wintypes.WORD), ("dwFlags", wintypes.DWORD),
                        ("time", wintypes.DWORD), ("dwExtraInfo", ulong_ptr)]

        class UNIONE(ctypes.Union):   # con il mouse dentro, altrimenti la struttura è più corta di quella di Windows
            _fields_ = [("mi", MOUSEINPUT), ("ki", KEYBDINPUT)]

        class INPUT(ctypes.Structure):
            _fields_ = [("type", wintypes.DWORD), ("u", UNIONE)]

        self.INPUT, self.KEYBDINPUT = INPUT, KEYBDINPUT
        u, k = self.u, self.k
        u.SendInput.argtypes = (wintypes.UINT, ctypes.POINTER(INPUT), ctypes.c_int)
        u.SendInput.restype = wintypes.UINT
        u.GetForegroundWindow.restype = wintypes.HWND
        u.GetWindowThreadProcessId.argtypes = (wintypes.HWND, ctypes.POINTER(wintypes.DWORD))
        u.GetWindowTextW.argtypes = (wintypes.HWND, wintypes.LPWSTR, ctypes.c_int)
        u.GetAsyncKeyState.argtypes = (ctypes.c_int,)
        u.GetAsyncKeyState.restype = ctypes.c_short
        u.MapVirtualKeyW.argtypes = (wintypes.UINT, wintypes.UINT)
        u.RegisterHotKey.argtypes = (wintypes.HWND, ctypes.c_int, wintypes.UINT, wintypes.UINT)
        u.UnregisterHotKey.argtypes = (wintypes.HWND, ctypes.c_int)
        u.GetMessageW.argtypes = (ctypes.POINTER(wintypes.MSG), wintypes.HWND, wintypes.UINT, wintypes.UINT)
        u.PostThreadMessageW.argtypes = (wintypes.DWORD, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM)
        u.MessageBeep.argtypes = (wintypes.UINT,)
        k.OpenProcess.argtypes = (wintypes.DWORD, wintypes.BOOL, wintypes.DWORD)
        k.OpenProcess.restype = wintypes.HANDLE
        k.QueryFullProcessImageNameW.argtypes = (wintypes.HANDLE, wintypes.DWORD, wintypes.LPWSTR,
                                                 ctypes.POINTER(wintypes.DWORD))
        k.CloseHandle.argtypes = (wintypes.HANDLE,)
        k.GetCurrentThreadId.restype = wintypes.DWORD
        self._filo, self._id_filo, self.non_registrati = None, None, []

    # --- battere

    def _manda(self, tasti):
        """tasti: (codice virtuale, codice di scansione, opzioni). Tutti insieme, nell'ordine."""
        eventi = (self.INPUT * len(tasti))()
        for evento, (vk, scan, opzioni) in zip(eventi, tasti):
            evento.type = 1   # tastiera
            evento.u.ki = self.KEYBDINPUT(vk, scan, opzioni, 0, 0)
        mandati = self.u.SendInput(len(tasti), eventi, self.ct.sizeof(self.INPUT))
        if mandati != len(tasti):
            raise OSError(f"SendInput ha accettato {mandati} eventi su {len(tasti)}, errore {self.ct.get_last_error()}")

    def scrivi(self, testo):
        """Batte il testo un carattere alla volta, come caratteri e non come tasti: non dipende
        dalla tastiera italiana o inglese."""
        unita = testo.encode("utf-16-le")
        for i in range(0, len(unita), 2):
            codice = unita[i] | unita[i + 1] << 8
            self._manda([(0, codice, 0x0004), (0, codice, 0x0004 | 0x0002)])   # giù e su
            time.sleep(self.pausa)

    def tasto(self, nome):
        vk, esteso = self._TASTI[nome]
        scan, opzioni = self.u.MapVirtualKeyW(vk, 0), (0x0001 if esteso else 0)
        self._manda([(vk, scan, opzioni), (vk, scan, opzioni | 0x0002)])
        time.sleep(0.03)   # il programma sposta il cursore prima che arrivi il resto

    def rilasciati(self, attesa=2.0):
        """Aspetta che Ctrl, Alt, Maiusc e Windows siano rilasciati: tenuti giù, trasformerebbero
        i caratteri in comandi. Falso se dopo `attesa` secondi sono ancora premuti."""
        fine = time.time() + attesa
        while any(self.u.GetAsyncKeyState(v) & 0x8000 for v in (0x10, 0x11, 0x12, 0x5B, 0x5C)):
            if time.time() > fine:
                return False
            time.sleep(0.02)
        return True

    def in_primo_piano(self):
        """(nome del programma che ha il cursore, titolo della sua finestra); ("", "") se non si sa."""
        finestra = self.u.GetForegroundWindow()
        if not finestra:
            return "", ""
        titolo = self.ct.create_unicode_buffer(512)
        self.u.GetWindowTextW(finestra, titolo, 512)
        processo = self.wt.DWORD()
        self.u.GetWindowThreadProcessId(finestra, self.ct.byref(processo))
        maniglia = self.k.OpenProcess(0x1000, False, processo.value)   # solo per chiederne il nome
        if not maniglia:
            return "", titolo.value
        try:
            percorso, lunghezza = self.ct.create_unicode_buffer(1024), self.wt.DWORD(1024)
            if not self.k.QueryFullProcessImageNameW(maniglia, 0, percorso, self.ct.byref(lunghezza)):
                return "", titolo.value
            return os.path.basename(percorso.value.replace("\\", "/")).lower(), titolo.value
        finally:
            self.k.CloseHandle(maniglia)

    def suono(self):
        self.u.MessageBeep(0x30)

    # --- ascoltare

    def ascolta(self, azioni):
        """Registra i tasti globali: azioni è {"ctrl+alt+v": funzione, ...}. Le funzioni girano in
        un filo a parte. I tasti che Windows non concede (già usati da un altro programma)
        finiscono in self.non_registrati."""
        pronto = threading.Event()

        def ciclo():
            self._id_filo = self.k.GetCurrentThreadId()
            funzioni = {}
            for numero, (combinazione, funzione) in enumerate(azioni.items(), 1):
                modificatori, codice = analizza_tasto(combinazione)
                if self.u.RegisterHotKey(None, numero, modificatori | 0x4000, codice):   # senza ripetizione
                    funzioni[numero] = funzione
                else:
                    self.non_registrati.append(combinazione)
            pronto.set()
            messaggio = self.wt.MSG()
            while self.u.GetMessageW(self.ct.byref(messaggio), None, 0, 0) > 0:
                if messaggio.message == 0x0312 and messaggio.wParam in funzioni:   # WM_HOTKEY
                    try:
                        funzioni[messaggio.wParam]()
                    except Exception:   # un errore in una scrittura non deve spegnere i tasti
                        pass
            for numero in funzioni:
                self.u.UnregisterHotKey(None, numero)

        self._filo = threading.Thread(target=ciclo, name="tasti", daemon=True)
        self._filo.start()
        pronto.wait(5)
        return self.non_registrati

    def smetti(self):
        if self._id_filo:
            self.u.PostThreadMessageW(self._id_filo, 0x0012, 0, 0)   # WM_QUIT
