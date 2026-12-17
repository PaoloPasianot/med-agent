#!/usr/bin/env python3
"""La prova della scrittura guidata su Windows: batte davvero in una finestra.

    python pacchetto\\prove\\prova_windows.py        (dal Python di Windows; non servono altri programmi)

Apre una finestrella di prova con un campo di testo, registra il tasto globale, lo "preme" e
controlla che i valori di una scheda finta arrivino nel campo, uno per pressione, e finiscano
nel registro. Dura pochi secondi; mentre gira non toccare tastiera e mouse. Prova lo strato di
tastiera.py che parla con Windows, quello che le prove senza Windows non possono toccare.
"""
import ctypes
import importlib.util
import json
import os
import sys
import tempfile
import threading
import time
from ctypes import wintypes

QUI = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("tastiera", os.path.join(QUI, "..", "tastiera.py"))
tastiera = importlib.util.module_from_spec(spec)
spec.loader.exec_module(tastiera)

u = ctypes.WinDLL("user32", use_last_error=True)
u.CreateWindowExW.argtypes = (wintypes.DWORD, wintypes.LPCWSTR, wintypes.LPCWSTR, wintypes.DWORD, ctypes.c_int,
                              ctypes.c_int, ctypes.c_int, ctypes.c_int, wintypes.HWND, wintypes.HMENU,
                              wintypes.HINSTANCE, wintypes.LPVOID)
u.CreateWindowExW.restype = wintypes.HWND
u.GetWindowTextLengthW.argtypes = (wintypes.HWND,)
u.GetWindowTextW.argtypes = (wintypes.HWND, wintypes.LPWSTR, ctypes.c_int)
u.SetWindowTextW.argtypes = (wintypes.HWND, wintypes.LPCWSTR)
u.SetForegroundWindow.argtypes = (wintypes.HWND,)
u.SetFocus.argtypes = (wintypes.HWND,)
u.MapVirtualKeyW.argtypes = (wintypes.UINT, wintypes.UINT)
u.PostThreadMessageW.argtypes = (wintypes.DWORD, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM)
u.GetForegroundWindow.restype = wintypes.HWND
u.GetMessageW.argtypes = (ctypes.POINTER(wintypes.MSG), wintypes.HWND, wintypes.UINT, wintypes.UINT)
u.TranslateMessage.argtypes = (ctypes.POINTER(wintypes.MSG),)
u.DispatchMessageW.argtypes = (ctypes.POINTER(wintypes.MSG),)
u.DestroyWindow.argtypes = (wintypes.HWND,)
u.PostMessageW.argtypes = (wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM)


class Campo:
    """Una finestra con dentro un campo di testo a più righe, e il suo filo dei messaggi."""

    def __init__(self):
        self.maniglia, self.campo, pronto = None, None, threading.Event()

        def ciclo():
            # La finestra (WS_OVERLAPPEDWINDOW | WS_VISIBLE), con il nome del paziente nel titolo come
            # fanno molti gestionali; dentro, il campo (WS_CHILD | WS_VISIBLE | ES_MULTILINE | ES_WANTRETURN).
            self.maniglia = u.CreateWindowExW(0, "#32770", "MedAgent - prova della scrittura - ROSSI MARIO",
                                              0x00CF0000 | 0x10000000, 80, 80, 660, 300, None, None, None, None)
            self.campo = u.CreateWindowExW(0, "EDIT", "", 0x40000000 | 0x10000000 | 0x0004 | 0x1000,
                                           10, 10, 620, 230, self.maniglia, None, None, None)
            u.SetForegroundWindow(self.maniglia)
            u.SetFocus(self.campo)
            pronto.set()
            m = wintypes.MSG()
            while u.GetMessageW(ctypes.byref(m), None, 0, 0) > 0:
                u.TranslateMessage(ctypes.byref(m))
                u.DispatchMessageW(ctypes.byref(m))

        threading.Thread(target=ciclo, daemon=True).start()
        pronto.wait(10)
        if not self.maniglia or not self.campo:
            sys.exit("non riesco a creare la finestra di prova")

    def testo(self):
        lungo = u.GetWindowTextLengthW(self.campo)
        spazio = ctypes.create_unicode_buffer(lungo + 1)
        u.GetWindowTextW(self.campo, spazio, lungo + 1)
        return spazio.value

    def vuota(self):
        u.SetWindowTextW(self.campo, "")

    def davanti(self):
        for _ in range(50):
            if u.GetForegroundWindow() == self.maniglia:
                return True
            u.SetForegroundWindow(self.maniglia)
            time.sleep(0.1)
        return False


def aspetta(condizione, secondi=5):
    fine = time.time() + secondi
    while time.time() < fine:
        if condizione():
            return True
        time.sleep(0.05)
    return False


esiti = []


def prova(nome, vero, dettaglio=""):
    esiti.append(bool(vero))
    print(("  ok   " if vero else "  NO   ") + nome + (f"  [{dettaglio}]" if dettaglio and not vero else ""), flush=True)


def main():
    if os.name != "nt":
        sys.exit("Questa prova gira solo su Windows (o sotto Wine).")
    for flusso in (sys.stdout, sys.stderr):
        try:
            flusso.reconfigure(encoding="utf-8")
        except (AttributeError, ValueError):
            pass
    # Sotto Wine (Windows rifatto per Linux, usato per provare senza un PC Windows) simulare la
    # pressione di un tasto globale manda in crash Wine stesso: lì il messaggio del tasto si
    # consegna direttamente. Su Windows vero si preme davvero la combinazione.
    wine = hasattr(ctypes.WinDLL("ntdll"), "wine_get_version")
    campo = Campo()
    t = tastiera.TastieraWindows()
    if not campo.davanti():
        sys.exit("La finestra di prova non viene in primo piano: clicca dentro la finestra e rilancia.")

    print("Battitura")
    programma, titolo = t.in_primo_piano()
    prova("il programma in primo piano è questo Python", programma.startswith("python"), programma)
    prova("il titolo della finestra si legge", "ROSSI MARIO" in titolo, titolo)
    t.scrivi("Creatinina 1,48 mg/dL")
    prova("un valore con la virgola", aspetta(lambda: campo.testo() == "Creatinina 1,48 mg/dL"), repr(campo.testo()))
    campo.vuota()
    t.scrivi("è già così: perché più giù €µ³")
    prova("lettere accentate e simboli", aspetta(lambda: campo.testo() == "è già così: perché più giù €µ³"), repr(campo.testo()))
    campo.vuota()
    t.scrivi("a")
    t.tasto("TAB")
    t.scrivi("b")
    t.tasto("INVIO")
    t.scrivi("c")
    prova("Tab e Invio", aspetta(lambda: campo.testo() == "a\tb\r\nc"), repr(campo.testo()))
    t.tasto("SINISTRA")
    t.scrivi("x")
    prova("le frecce", aspetta(lambda: campo.testo() == "a\tb\r\nxc"), repr(campo.testo()))
    prova("nessun modificatore premuto", t.rilasciati(0.5))

    print("Tasto globale e scheda")
    campo.vuota()
    cartella = tempfile.mkdtemp(prefix="medagent-prova-")
    scrittura = tastiera.Scrittura(t, tastiera.Registro(cartella))
    voci = [{"nome": "Creatinina", "risultato": "1,48"}, {"nome": "Potassio", "risultato": "5,3"},
            {"nome": "Glucosio", "risultato": "assente"}]
    scrittura.attiva("prova", voci, "{nome}{TAB}{risultato}{INVIO}", {"nome": "ROSSI MARIO", "codice_fiscale": "RSSMRA50E03X000I"},
                     "referto-di-prova.pdf", controllato=True)
    tasti = tastiera.tasti_scelti({})
    falliti = t.ascolta({tasti["scrivi"]: scrittura.premi, tasti["salta"]: scrittura.salta})
    prova("Windows concede i tasti " + ", ".join(tastiera.mostra_tasto(x) for x in (tasti["scrivi"], tasti["salta"])),
          not falliti, ", ".join(falliti))

    def premi(combinazione):
        """Preme la combinazione come farebbe una persona: giù i modificatori, il tasto, su tutto."""
        if wine:
            numero = [tasti["scrivi"], tasti["salta"]].index(combinazione) + 1
            u.PostThreadMessageW(t._id_filo, 0x0312, numero, 0)   # WM_HOTKEY
            return
        modificatori, codice = tastiera.analizza_tasto(combinazione)
        giu = [v for bit, v in ((0x0002, 0x11), (0x0001, 0x12), (0x0004, 0x10)) if modificatori & bit] + [codice]
        t._manda([(v, u.MapVirtualKeyW(v, 0), 0) for v in giu])
        time.sleep(0.05)
        t._manda([(v, u.MapVirtualKeyW(v, 0), 0x0002) for v in reversed(giu)])

    premi(tasti["scrivi"])
    prova("prima pressione: nome, Tab, risultato, Invio",
          aspetta(lambda: campo.testo() == "Creatinina\t1,48\r\n"), repr(campo.testo()))
    premi(tasti["salta"])
    prova("il tasto Salta passa alla voce dopo", aspetta(lambda: scrittura.stato()["indice"] == 2), str(scrittura.stato()["indice"]))
    premi(tasti["scrivi"])
    prova("terza voce scritta dopo quella saltata",
          aspetta(lambda: campo.testo() == "Creatinina\t1,48\r\nGlucosio\tassente\r\n"), repr(campo.testo()))
    stato = scrittura.stato()
    prova("il programma di destinazione è fissato", (stato["programma"] or "").startswith("python"), str(stato["programma"]))
    prova("il titolo contiene il nome del paziente", stato["titolo_con_paziente"] is True, str(stato["titolo_con_paziente"]))
    premi(tasti["scrivi"])
    prova("a scheda finita non scrive più",
          aspetta(lambda: scrittura.stato()["esito"] == "no") and campo.testo().count("\r\n") == 2, repr(campo.testo()))
    righe = []
    for nome in os.listdir(cartella):
        with open(os.path.join(cartella, nome), encoding="utf-8") as f:
            righe += [json.loads(r) for r in f]
        os.remove(os.path.join(cartella, nome))
    os.rmdir(cartella)
    prova("il registro ha le due scritture",
          [r["voce"] for r in righe] == ["Creatinina", "Glucosio"] and righe[0]["battuto"] == "Creatinina [Tab] 1,48 [Invio]",
          json.dumps(righe, ensure_ascii=False))
    t.smetti()
    u.PostMessageW(campo.maniglia, 0x0010, 0, 0)   # WM_CLOSE
    if wine:
        print("  (sotto Wine: il tasto globale è stato registrato, ma la sua pressione è simulata con un messaggio)")
    print(f"\n{sum(esiti)} prove su {len(esiti)} riuscite." + ("" if all(esiti) else " Manda questo risultato a chi sviluppa MedAgent."))
    return 0 if all(esiti) else 1


if __name__ == "__main__":
    sys.exit(main())
