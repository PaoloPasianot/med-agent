#!/usr/bin/env python3
"""Le prove della finestra: scrittura guidata, coda dei documenti, servizio. Senza modello e
senza Windows (un modello e una tastiera finti: vedi finti.py).

    python3 pacchetto/prove/prova_finestra.py

La battitura vera nei programmi di Windows la prova prova_windows.py, su Windows.
"""
import http.client
import json
import os
import shutil
import tempfile
import threading
import time
import unittest

import importlib.util

QUI = os.path.dirname(os.path.abspath(__file__))
spec = importlib.util.spec_from_file_location("finti", os.path.join(QUI, "finti.py"))
finti = importlib.util.module_from_spec(spec)
spec.loader.exec_module(finti)

finestra = finti.carica("finestra")
tastiera, coda, scheda, leggi = finestra.tastiera, finestra.coda, finestra.scheda, finestra.leggi
DOC = finti.DOC
HA_PDF = bool(shutil.which("pdftotext") or importlib.util.find_spec("pypdf"))
VOCI = [{"riga": 0, "nome": "Creatinina", "risultato": "1,48", "unita": "mg/dL", "riferimento": "0,70 - 1,20", "data": "12/11/2026"},
        {"riga": 2, "nome": "Potassio", "risultato": "5,3", "unita": "mmol/L", "riferimento": "3,5 - 5,1", "data": "12/11/2026"},
        {"riga": 5, "nome": "Glucosio", "risultato": "assente", "unita": "", "riferimento": "assente", "data": "12/11/2026"}]
ROSSI = {"nome": "ROSSI MARIO", "codice_fiscale": "RSSMRA50E03X000I"}


def aspetta(condizione, secondi=10):
    fine = time.time() + secondi
    while time.time() < fine:
        if condizione():
            return True
        time.sleep(0.02)
    return False


class ModelloDiBattitura(unittest.TestCase):
    def test_validi(self):
        for modello, _ in tastiera.MODELLI:
            self.assertEqual(tastiera.controlla_modello(modello), modello)
        self.assertEqual(tastiera.controlla_modello("  {data}{TAB}{nome}: {risultato} {unita}{INVIO} "),
                         "{data}{TAB}{nome}: {risultato} {unita}{INVIO}")

    def test_sbagliati(self):
        for modello in ("", "   ", "{TAB}{INVIO}", "{risultato}{CANC}", "{valore}", "{risultato", "risultato}", "x" * 300):
            with self.assertRaises(ValueError, msg=modello):
                tastiera.controlla_modello(modello)

    def test_passi(self):
        self.assertEqual(tastiera.passi("{risultato}", VOCI[0]), [("testo", "1,48")])
        self.assertEqual(tastiera.passi("{nome}{TAB}{risultato} {unita}{INVIO}", VOCI[0]),
                         [("testo", "Creatinina"), ("tasto", "TAB"), ("testo", "1,48"), ("testo", " "),
                          ("testo", "mg/dL"), ("tasto", "INVIO")])
        self.assertEqual(tastiera.passi("{risultato}{TAB}{unita}{TAB}", VOCI[2]),   # un campo vuoto non batte niente
                         [("testo", "assente"), ("tasto", "TAB"), ("tasto", "TAB")])
        self.assertEqual(tastiera.anteprima("{nome}{TAB}{risultato}{GIU}", VOCI[1]), "Potassio [Tab] 5,3 [↓]")

    def test_un_a_capo_nel_valore_non_diventa_un_invio(self):
        voce = {"nome": "Nota", "risultato": "prima riga\nseconda\triga\x07 \r\n fine"}
        self.assertEqual(tastiera.passi("{risultato}", voce), [("testo", "prima riga seconda riga fine")])

    def test_tasti(self):
        self.assertEqual(tastiera.analizza_tasto("ctrl+alt+v"), (0x0003, ord("V")))
        self.assertEqual(tastiera.analizza_tasto("Ctrl + Shift + F9"), (0x0006, 0x78))
        self.assertEqual(tastiera.analizza_tasto("f8"), (0, 0x77))
        for sbagliato in ("v", "ctrl+alt", "ctrl+alt+canc", ""):
            with self.assertRaises(ValueError, msg=sbagliato):
                tastiera.analizza_tasto(sbagliato)
        self.assertEqual(tastiera.mostra_tasto("ctrl+alt+v"), "Ctrl+Alt+V")
        self.assertEqual(tastiera.mostra_tasto("shift+f9"), "Shift+F9")
        self.assertEqual(tastiera.tasti_scelti({}), tastiera.TASTI_PREDEFINITI)
        self.assertEqual(tastiera.tasti_scelti({"MEDAGENT_TASTI": "scrivi=f9, salta = ctrl+f10"}),
                         {"scrivi": "f9", "salta": "ctrl+f10", "indietro": "ctrl+alt+z"})
        with self.assertRaises(ValueError):
            tastiera.tasti_scelti({"MEDAGENT_TASTI": "scrivi=v"})

    def test_nome_nel_titolo(self):
        self.assertIs(tastiera.nome_nel_titolo("ROSSI MARIO", "Millewin - Rossi Mario 03/05/1950"), True)
        self.assertIs(tastiera.nome_nel_titolo("NICOLÒ D'ANDREA", "Cartella di Nicolo D Andrea"), True)
        self.assertIs(tastiera.nome_nel_titolo("ROSSI MARIO", "Millewin - VERDI ANNA"), False)
        self.assertIsNone(tastiera.nome_nel_titolo("ROSSI MARIO", "Millewin - ROSSI ANNA"))    # solo il cognome
        self.assertIsNone(tastiera.nome_nel_titolo("ROSSI MARIO", ""))
        self.assertIsNone(tastiera.nome_nel_titolo(None, "Millewin"))


class ScritturaGuidata(unittest.TestCase):
    def setUp(self):
        self.cartella = tempfile.mkdtemp(prefix="medagent-prova-")
        self.t = finti.TastieraFinta()
        self.s = tastiera.Scrittura(self.t, tastiera.Registro(self.cartella))

    def tearDown(self):
        shutil.rmtree(self.cartella)

    def attiva(self, modello="{risultato}{TAB}"):
        self.s.attiva("abc", VOCI, modello, ROSSI, "referto.pdf", controllato=True)

    def registro(self):
        righe = []
        for nome in sorted(os.listdir(self.cartella)):
            with open(os.path.join(self.cartella, nome), encoding="utf-8") as f:
                righe += [json.loads(r) for r in f]
        return righe

    def test_senza_controllo_del_paziente_non_parte(self):
        with self.assertRaises(ValueError):
            self.s.attiva("abc", VOCI, "{risultato}", ROSSI, "referto.pdf", controllato=False)
        with self.assertRaises(ValueError):
            self.s.attiva("abc", [], "{risultato}", ROSSI, "referto.pdf", controllato=True)
        self.s.premi()
        self.assertEqual((self.t.battuto, self.t.suoni, self.s.stato()["esito"]), ([], 1, "no"))

    def test_una_pressione_un_valore(self):
        self.attiva()
        self.assertEqual(self.s.stato()["prossima"], {"nome": "Creatinina", "riga": 0, "battuto": "1,48 [Tab]"})
        self.s.premi()
        self.assertEqual(self.t.battuto, ["1,48", "<TAB>"])
        stato = self.s.stato()
        self.assertEqual((stato["indice"], stato["scritti"], stato["programma"], stato["prossima"]["nome"]),
                         (1, [0], "millewin.exe", "Potassio"))
        self.assertIs(stato["titolo_con_paziente"], True)
        self.s.premi()
        self.s.premi()
        self.assertEqual(self.t.battuto, ["1,48", "<TAB>", "5,3", "<TAB>", "assente", "<TAB>"])
        self.assertIsNone(self.s.stato()["prossima"])
        self.s.premi()   # finito: non scrive più
        self.assertEqual((len(self.t.battuto), self.t.suoni), (6, 1))
        self.assertEqual([(r["azione"], r["voce"], r["battuto"], r["programma"], r["codice_fiscale"], r["documento"])
                          for r in self.registro()],
                         [("scritto", "Creatinina", "1,48 [Tab]", "millewin.exe", "RSSMRA50E03X000I", "referto.pdf"),
                          ("scritto", "Potassio", "5,3 [Tab]", "millewin.exe", "RSSMRA50E03X000I", "referto.pdf"),
                          ("scritto", "Glucosio", "assente [Tab]", "millewin.exe", "RSSMRA50E03X000I", "referto.pdf")])

    def test_un_altro_programma_non_si_scrive(self):
        self.attiva()
        self.s.premi()
        self.t.programma, self.t.titolo = "chrome.exe", "Posta in arrivo"
        self.s.premi()
        self.assertEqual((self.t.battuto, self.t.suoni, self.s.stato()["indice"]), (["1,48", "<TAB>"], 1, 1))
        self.assertIn("chrome.exe", self.s.stato()["messaggio"])
        self.s.sblocca()   # il medico dice che va bene: il prossimo programma diventa quello
        self.s.premi()
        self.assertEqual((self.t.battuto[-2:], self.s.stato()["programma"]), (["5,3", "<TAB>"], "chrome.exe"))
        self.assertEqual(len(self.registro()), 2)

    def test_programma_sconosciuto_e_tasti_premuti(self):
        self.attiva()
        self.t.programma = ""
        self.s.premi()
        self.t.programma, self.t.premuti = "millewin.exe", True
        self.s.premi()
        self.assertEqual((self.t.battuto, self.t.suoni, self.registro()), ([], 2, []))

    def test_titolo_di_un_altro_paziente(self):
        self.attiva()
        self.t.titolo = "Millewin - VERDI ANNA 14/02/1943"
        self.s.premi()
        self.assertIs(self.s.stato()["titolo_con_paziente"], False)

    def test_salta_indietro_vai(self):
        self.attiva("{risultato}")
        self.s.salta()
        self.s.premi()
        self.assertEqual((self.t.battuto, self.s.stato()["scritti"]), (["5,3"], [2]))
        self.s.indietro()
        self.s.indietro()
        self.s.indietro()
        self.assertEqual(self.s.stato()["indice"], 0)
        self.s.vai(5)
        self.s.premi()
        self.assertEqual(self.t.battuto, ["5,3", "assente"])
        self.s.salta()
        self.assertIsNone(self.s.stato()["prossima"])

    def test_la_scheda_cambia_mentre_si_scrive(self):
        self.attiva("{risultato}")
        self.s.premi()                                   # scritta la riga 0, ora tocca alla 2
        corrette = [dict(VOCI[0]), dict(VOCI[1], risultato="5,8"), dict(VOCI[2])]
        self.s.aggiorna(corrette, "{risultato}{INVIO}")  # il medico corregge il potassio
        self.s.premi()
        self.assertEqual(self.t.battuto, ["1,48", "5,8", "<INVIO>"])
        self.s.aggiorna([VOCI[0]], "{risultato}")        # toglie le righe dopo: non resta niente da scrivere
        self.assertIsNone(self.s.stato()["prossima"])
        self.s.aggiorna([], "{risultato}")
        self.assertIsNone(self.s.stato()["attiva"])

    def test_ferma(self):
        self.attiva()
        self.s.ferma()
        self.s.premi()
        self.assertEqual((self.t.battuto, self.s.stato()["attiva"]), ([], None))


class CodaDeiDocumenti(unittest.TestCase):
    def setUp(self):
        self.casa = tempfile.mkdtemp(prefix="medagent-prova-")
        self.arrivo = os.path.join(self.casa, "arrivo")
        self.spento = []
        self.coda = self.nuova()

    def tearDown(self):
        shutil.rmtree(self.casa)

    def nuova(self):
        return coda.Coda(os.path.join(self.casa, "schede"), self.arrivo,
                         finti.estrattore(leggi, scheda, spento=self.spento, coda=coda),
                         tastiera.controlla_modello, scheda.correggi_esame, scheda.da_controllare,
                         tastiera.Registro(os.path.join(self.casa, "registro")))

    def metti(self, nome, come=None):
        shutil.copy(os.path.join(DOC, nome), os.path.join(self.arrivo, come or nome))

    def entra(self, nome, come=None):
        """Un documento nella cartella di arrivo, visto due volte fermo: entra in coda."""
        self.metti(nome, come)
        self.coda.guarda()
        aggiunte = self.coda.guarda()
        self.assertEqual(len(aggiunte), 1)
        return aggiunte[0]["id"]

    def test_un_file_entra_quando_smette_di_cambiare(self):
        self.metti("lettera-dimissione.txt")
        self.assertEqual(self.coda.guarda(), [])                  # appena arrivato: potrebbe essere a metà
        with open(os.path.join(self.arrivo, "lettera-dimissione.txt"), "ab") as f:
            f.write(b"\nancora una riga")
        self.assertEqual(self.coda.guarda(), [])                  # è cambiato: si aspetta ancora
        self.assertEqual(len(self.coda.guarda()), 1)
        self.assertEqual(self.coda.guarda(), [])                  # e non entra due volte
        self.assertEqual([v["stato"] for v in self.coda.elenco()], ["attesa"])

    def test_file_da_ignorare(self):
        for nome in ("referto.pdf.crdownload", "~$lettera.docx", ".nascosto", "scarico.part", "desktop.ini"):
            self.metti("lettera-dimissione.txt", nome)
        open(os.path.join(self.arrivo, "vuoto.pdf"), "w").close()
        os.mkdir(os.path.join(self.arrivo, "una-cartella"))
        self.coda.guarda()
        self.assertEqual(self.coda.guarda(), [])

    def test_dalla_coda_alla_scheda(self):
        id_voce = self.entra("lettera-dimissione.txt")
        self.assertTrue(self.coda.lavora())
        voce = self.coda.elenco()[0]
        self.assertEqual((voce["stato"], voce["paziente"], voce["tipo"], voce["voci"], voce["dubbi"], voce["originale"]),
                         ("pronta", "VERDI ANNA", "lettera di dimissione", 13, 3, None))
        dati = self.coda.scheda(id_voce)
        self.assertEqual((dati["battitura"], dati["paziente_controllato"]), ("{risultato}", False))
        self.assertIn("LETTERA DI DIMISSIONE", dati["testo"])
        # di partenza si scrivono solo gli esami ritrovati nel documento
        self.assertEqual([(e["nome"], e["verifica"], e["scelto"]) for e in dati["scheda"]["esami"]][-3:],
                         [("potassio", "ok", True), ("emoglobina", "controlla", False), ("NT-proBNP", "assente", False)])
        self.assertFalse(self.coda.lavora())                      # non c'è altro da fare

    @unittest.skipUnless(HA_PDF, "né pdftotext né pypdf")
    def test_originale_da_mostrare(self):
        self.entra("esami-tabella.pdf.p7m")
        self.coda.lavora()
        self.assertEqual(self.coda.elenco()[0]["originale"], "application/pdf")

    def test_documento_illeggibile(self):
        with open(os.path.join(self.arrivo, "rotto.docx"), "wb") as f:
            f.write(b"PK\x03\x04" + b"\0" * 40)
        self.coda.guarda()
        id_voce = self.coda.guarda()[0]["id"]
        self.assertTrue(self.coda.lavora())                       # ha lavorato, con un errore: la coda va avanti
        voce = self.coda.elenco()[0]
        self.assertEqual(voce["stato"], "errore")
        self.assertIn("documento rovinato", voce["errore"])
        self.assertNotIn(self.arrivo, voce["errore"])             # il motivo, senza il percorso
        self.assertEqual(self.coda.guarda(), [])                  # non rientra da solo
        self.coda.riprova(id_voce)
        self.assertEqual(self.coda.elenco()[0]["stato"], "attesa")

    def test_modello_spento(self):
        self.entra("lettera-dimissione.txt")
        self.spento.append(True)
        self.assertFalse(self.coda.lavora())
        self.assertEqual(self.coda.elenco()[0]["stato"], "attesa")   # torna in attesa, non in errore
        self.spento.clear()
        self.assertTrue(self.coda.lavora())
        self.assertEqual(self.coda.elenco()[0]["stato"], "pronta")

    def test_correzioni_del_medico(self):
        id_voce = self.entra("lettera-dimissione.txt")
        self.coda.lavora()
        esami = self.coda.scheda(id_voce)["scheda"]["esami"]
        i = next(n for n, e in enumerate(esami) if e["nome"] == "emoglobina")
        dati = self.coda.aggiorna(id_voce, {"esami": [{"i": i, "risultato": " 11,8 ", "scelto": True}],
                                            "paziente_controllato": True, "battitura": "{risultato}{TAB}"})
        e = dati["scheda"]["esami"][i]
        self.assertEqual((e["risultato"], e["risultato_letto"], e["corretto"], e["scelto"], e["valore"]),
                         ("11,8", "4,4", True, True, 11.8))
        # il valore corretto dal medico non è più tra quelli da controllare: ne restano due
        self.assertEqual((dati["paziente_controllato"], dati["battitura"], dati["voce"]["dubbi"]), (True, "{risultato}{TAB}", 2))
        self.assertEqual(self.coda.scheda(id_voce)["scheda"]["esami"][i]["risultato"], "11,8")   # è su disco
        versione = dati["voce"]["versione"]
        for sbagliata in ({"esami": [{"i": 99, "scelto": True}]}, {"esami": [{"i": i, "risultato": "  "}]},
                          {"battitura": "{CANC}"}, {"esami": [{"i": "0", "scelto": True}]}):
            with self.assertRaises(ValueError, msg=str(sbagliata)):
                self.coda.aggiorna(id_voce, sbagliata)
        self.assertEqual(self.coda.elenco()[0]["versione"], versione)   # una modifica rifiutata non cambia niente
        with self.assertRaises(KeyError):
            self.coda.aggiorna("000000000000", {})

    def test_fatto_cancella_il_documento(self):
        id_voce = self.entra("lettera-dimissione.txt")
        self.coda.lavora()
        self.assertTrue(self.coda.fatto(id_voce, True))
        self.assertEqual((self.coda.elenco(), os.listdir(self.arrivo)), ([], []))
        self.assertEqual([n for n in os.listdir(os.path.join(self.casa, "schede")) if n != "indice.json"], [])
        with self.assertRaises(KeyError):
            self.coda.scheda(id_voce)

    def test_fatto_lascia_il_documento_e_non_lo_rilegge(self):
        id_voce = self.entra("lettera-dimissione.txt")
        self.coda.lavora()
        self.assertFalse(self.coda.fatto(id_voce, False))
        self.assertEqual((self.coda.elenco(), os.listdir(self.arrivo)), ([], ["lettera-dimissione.txt"]))
        self.coda.guarda()
        self.assertEqual(self.coda.guarda(), [])                  # resta nella cartella, ma è fatto
        with open(os.path.join(self.casa, "schede", "indice.json"), encoding="utf-8") as f:
            self.assertNotIn("VERDI", f.read())                   # nell'indice non resta il nome del paziente
        self.assertEqual(self.nuova().guarda(), [])               # anche dopo un riavvio
        os.remove(os.path.join(self.arrivo, "lettera-dimissione.txt"))
        self.coda.guarda()
        self.assertEqual(self.coda.voci, [])                      # tolto il file, non serve più ricordarlo

    def test_non_cancella_fuori_dalla_cartella_di_arrivo(self):
        fuori = os.path.join(self.casa, "altrove.txt")
        shutil.copy(os.path.join(DOC, "lettera-dimissione.txt"), fuori)
        voce = self.coda._aggiungi(fuori, 1, 1)
        self.coda.lavora()
        self.assertFalse(self.coda.fatto(voce["id"], True))
        self.assertTrue(os.path.exists(fuori))

    def test_caricare_dalla_finestra(self):
        with open(os.path.join(DOC, "lettera-dimissione.txt"), "rb") as f:
            dati = f.read()
        nomi = [self.coda.carica(nome, dati)["nome"] for nome in
                ("lettera.txt", "lettera.txt", "..\\..\\Windows\\cattivo.txt", "/etc/passwd", "a:b*c?.txt", ".nascosto", "")]
        self.assertEqual(nomi, ["lettera.txt", "lettera (2).txt", "cattivo.txt", "passwd", "a_b_c_.txt",
                                "nascosto", "documento"])
        self.assertEqual(sorted(os.listdir(self.arrivo)), sorted(nomi))   # tutti dentro la cartella di arrivo
        self.coda.guarda()
        self.assertEqual(self.coda.guarda(), [])                  # sono già in coda: non entrano due volte
        for sbagliato in (b"", b"x" * (coda.MAX_CARICATO + 1)):
            with self.assertRaises(ValueError):
                self.coda.carica("grande.pdf", sbagliato)

    def test_una_lettura_interrotta_riparte(self):
        self.entra("lettera-dimissione.txt")
        self.coda.voci[0]["stato"] = "lettura"
        self.coda._salva()
        self.assertEqual(self.nuova().elenco()[0]["stato"], "attesa")

    def test_i_fili(self):
        self.coda.avvia(pausa=0.05)
        self.metti("lettera-dimissione.txt")
        self.metti("referto-pagina.html")
        self.assertTrue(aspetta(lambda: [v["stato"] for v in self.coda.elenco()] == ["pronta", "pronta"]))
        self.coda.ferma()
        self.assertEqual(sorted(v["paziente"] for v in self.coda.elenco()), ["BIANCHI GIUSEPPE", "VERDI ANNA"])


class Servizio(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.casa = tempfile.mkdtemp(prefix="medagent-prova-")
        cls.t = finti.TastieraFinta(titolo="Millewin - VERDI ANNA 14/02/1943")
        cls.app = finestra.Applicazione(cls.casa, os.path.join(cls.casa, "arrivo"), "finto", "1",
                                        estrai=finti.estrattore(leggi, scheda), tastiera_di_prova=cls.t)
        cls.app.modello.stato = "pronto"   # il filo che segue il modello vero qui non parte
        cls.server, cls.gettone = finestra.servizio(cls.app, 0, 1)
        cls.porta = cls.server.server_address[1]
        threading.Thread(target=cls.server.serve_forever, daemon=True).start()
        cls.app.coda.avvia(pausa=0.05)
        cls.app.non_registrati = cls.t.ascolta({"ctrl+alt+v": cls.app.scrittura.premi})

    @classmethod
    def tearDownClass(cls):
        cls.app.ferma()
        cls.server.shutdown()
        cls.server.server_close()
        shutil.rmtree(cls.casa)

    def chiedi(self, metodo, percorso, corpo=None, intestazioni=None, biscotto=True, grezzo=False):
        tutte = {"Host": f"127.0.0.1:{self.porta}"}
        if biscotto:
            tutte["Cookie"] = f"altro=1; medagent={self.gettone}"
        if metodo == "POST":
            tutte["X-MedAgent"] = "1"
        tutte.update(intestazioni or {})
        tutte = {k: v for k, v in tutte.items() if v is not None}
        if corpo is not None and not grezzo:
            corpo = json.dumps(corpo).encode()
        c = http.client.HTTPConnection("127.0.0.1", self.porta, timeout=10)
        c.request(metodo, percorso, corpo, tutte)
        r = c.getresponse()
        dati = r.read()
        c.close()
        if (r.getheader("Content-Type") or "").startswith("application/json"):
            dati = json.loads(dati)
        return r.status, dati, r

    def carica(self, nome):
        with open(os.path.join(DOC, nome), "rb") as f:
            stato, dati, _ = self.chiedi("POST", f"/api/carica?nome={nome}", f.read(), grezzo=True)
        self.assertEqual(stato, 200)
        id_voce = dati["voce"]["id"]
        self.assertTrue(aspetta(lambda: self.chiedi("GET", f"/api/scheda/{id_voce}")[1]["voce"]["stato"] == "pronta"))
        return id_voce

    def test_senza_gettone_niente(self):
        for percorso in ("/", "/api/stato", "/pagina.js", "/api/scheda/000000000000"):
            self.assertEqual(self.chiedi("GET", percorso, biscotto=False)[0], 403, percorso)
        self.assertEqual(self.chiedi("GET", "/api/stato", intestazioni={"Cookie": "medagent=sbagliato"}, biscotto=False)[0], 403)
        self.assertEqual(self.chiedi("GET", "/?g=sbagliato", biscotto=False)[0], 403)
        self.assertEqual(self.chiedi("POST", "/api/carica?nome=x.txt", b"ciao", biscotto=False, grezzo=True)[0], 403)

    def test_ingresso_con_il_gettone(self):
        stato, _, r = self.chiedi("GET", f"/?g={self.gettone}", biscotto=False)
        self.assertEqual((stato, r.getheader("Location")), (303, "/"))
        biscotto = r.getheader("Set-Cookie")
        self.assertIn(f"medagent={self.gettone}", biscotto)
        self.assertIn("HttpOnly", biscotto)
        self.assertIn("SameSite=Strict", biscotto)

    def test_solo_richieste_per_questo_pc(self):
        """Un sito qualunque che punta il suo nome a 127.0.0.1 non passa: conta l'intestazione Host."""
        for host in ("cattivo.example:%d" % self.porta, "127.0.0.1", "127.0.0.1:1"):
            self.assertEqual(self.chiedi("GET", "/api/stato", intestazioni={"Host": host})[0], 403, host)
            self.assertEqual(self.chiedi("GET", f"/?g={self.gettone}", intestazioni={"Host": host}, biscotto=False)[0], 403, host)
        self.assertEqual(self.chiedi("GET", "/api/stato", intestazioni={"Host": f"localhost:{self.porta}"})[0], 200)

    def test_le_modifiche_solo_dalla_pagina(self):
        self.assertEqual(self.chiedi("POST", "/api/scrittura", {"azione": "ferma"}, {"X-MedAgent": None})[0], 403)
        self.assertEqual(self.chiedi("POST", "/api/scrittura", {"azione": "ferma"}, {"Origin": "https://cattivo.example"})[0], 403)
        self.assertEqual(self.chiedi("POST", "/api/scrittura", {"azione": "ferma"},
                                     {"Origin": f"http://127.0.0.1:{self.porta}"})[0], 200)

    def test_la_pagina(self):
        stato, dati, r = self.chiedi("GET", "/")
        self.assertEqual(stato, 200)
        self.assertIn(b"<title>MedAgent</title>", dati)
        regole = r.getheader("Content-Security-Policy")
        self.assertIn("default-src 'none'", regole)
        self.assertNotIn("unsafe", regole)
        self.assertEqual((r.getheader("Cache-Control"), r.getheader("X-Content-Type-Options")), ("no-store", "nosniff"))
        for percorso, tipo in (("/pagina.css", "text/css"), ("/pagina.js", "text/javascript")):
            stato, dati, r = self.chiedi("GET", percorso)
            self.assertEqual((stato, r.getheader("Content-Type").split(";")[0]), (200, tipo))
            self.assertNotIn(b"http://", dati.replace(b"http://127.0.0.1", b""))   # niente da fuori
            self.assertNotIn(b"https://", dati)
        for percorso in ("/pagina/index.html", "/../finestra.py", "/finestra.py", "/api/niente"):
            self.assertEqual(self.chiedi("GET", percorso)[0], 404, percorso)

    def test_dal_documento_alla_scrittura(self):
        id_voce = self.carica("lettera-dimissione.txt")
        stato, dati, _ = self.chiedi("GET", f"/api/scheda/{id_voce}")
        self.assertEqual((stato, dati["scheda"]["paziente"]["nome"]), (200, "VERDI ANNA"))
        esami = dati["scheda"]["esami"]
        # senza il controllo del paziente la scrittura non parte
        stato, dati, _ = self.chiedi("POST", f"/api/scheda/{id_voce}/scrivi", {})
        self.assertEqual(stato, 400)
        self.assertIn("controllato", dati["errore"])
        self.assertEqual(self.chiedi("POST", f"/api/scheda/{id_voce}", {"paziente_controllato": True, "battitura": "{risultato}{TAB}"})[0], 200)
        stato, dati, _ = self.chiedi("POST", f"/api/scheda/{id_voce}/scrivi", {})
        self.assertEqual((stato, dati["scrittura"]["attiva"], dati["scrittura"]["totale"]), (200, id_voce, 4))
        self.assertEqual(dati["scrittura"]["tasti"]["scrivi"], "Ctrl+Alt+V")
        del self.t.battuto[:]
        self.t.premi("ctrl+alt+v")
        self.t.premi("ctrl+alt+v")
        self.assertEqual(self.t.battuto, ["68", "<TAB>", "118/70", "<TAB>"])
        # il medico corregge un valore non ancora scritto e ne aggiunge uno: la scrittura lo segue
        i = next(n for n, e in enumerate(esami) if e["nome"] == "emoglobina")
        self.chiedi("POST", f"/api/scheda/{id_voce}", {"esami": [{"i": i, "risultato": "11,8", "scelto": True}]})
        _, dati, _ = self.chiedi("GET", "/api/stato")
        self.assertEqual((dati["scrittura"]["totale"], dati["scrittura"]["prossima"]["nome"], dati["scrittura"]["scritti"]),
                         (5, "creatinina", [0, 1]))
        self.chiedi("POST", "/api/scrittura", {"azione": "vai", "riga": i})
        self.t.premi("ctrl+alt+v")
        self.assertEqual(self.t.battuto[-2:], ["11,8", "<TAB>"])
        # tolto il controllo del paziente, la scrittura si ferma
        self.chiedi("POST", f"/api/scheda/{id_voce}", {"paziente_controllato": False})
        self.assertIsNone(self.chiedi("GET", "/api/stato")[1]["scrittura"]["attiva"])
        self.t.premi("ctrl+alt+v")
        self.assertEqual(len(self.t.battuto), 6)
        self.assertEqual(self.chiedi("POST", "/api/scrittura", {"azione": "formatta"})[0], 400)
        # fatto: via la scheda e il documento
        stato, dati, _ = self.chiedi("POST", f"/api/scheda/{id_voce}/fatto", {"cancella_documento": True})
        self.assertEqual((stato, dati), (200, {"documento_cancellato": True}))
        self.assertEqual(self.chiedi("GET", f"/api/scheda/{id_voce}")[0], 404)
        self.assertNotIn("lettera-dimissione.txt", os.listdir(os.path.join(self.casa, "arrivo")))

    @unittest.skipUnless(HA_PDF, "né pdftotext né pypdf")
    def test_il_documento_accanto(self):
        id_pdf = self.carica("esami-tabella.pdf")
        stato, dati, r = self.chiedi("GET", f"/api/documento/{id_pdf}")
        self.assertEqual((stato, r.getheader("Content-Type"), dati[:5]), (200, "application/pdf", b"%PDF-"))
        self.assertEqual(r.getheader("X-Content-Type-Options"), "nosniff")
        # una pagina web arrivata da fuori non viene mai servita come pagina: solo il suo testo
        id_html = self.carica("referto-pagina.html")
        self.assertEqual(self.chiedi("GET", f"/api/documento/{id_html}")[0], 404)
        self.assertIn("Pressione arteriosa", self.chiedi("GET", f"/api/scheda/{id_html}")[1]["testo"])
        for id_voce in (id_pdf, id_html):
            self.chiedi("POST", f"/api/scheda/{id_voce}/fatto", {"cancella_documento": True})

    def test_richieste_sbagliate(self):
        self.assertEqual(self.chiedi("POST", "/api/scheda/000000000000", {})[0], 404)
        self.assertEqual(self.chiedi("POST", "/api/scheda/000000000000/fatto", {})[0], 404)
        self.assertEqual(self.chiedi("POST", "/api/scrittura", b"non json", grezzo=True)[0], 400)
        self.assertEqual(self.chiedi("POST", "/api/scrittura", [1, 2])[0], 400)
        self.assertEqual(self.chiedi("POST", "/api/carica?nome=vuoto.pdf", b"", grezzo=True)[0], 400)
        self.assertEqual(self.chiedi("POST", "/api/altro", {})[0], 404)
        self.assertEqual(self.chiedi("GET", "/api/vivo", biscotto=False)[1], {"medagent": True})


if __name__ == "__main__":
    unittest.main(verbosity=1)
