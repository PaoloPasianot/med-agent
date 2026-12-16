"""coda.py: la coda dei documenti e delle loro schede.

Il medico salva (o stampa in PDF) un documento nella cartella di arrivo; la coda se ne accorge,
lo fa trascrivere al modello, uno alla volta, e tiene la scheda finché il medico non ha finito:
la rilegge, corregge un valore letto male, sceglie le voci da scrivere, dichiara di aver
controllato il paziente. "Fatto" cancella la scheda e, se il medico vuole, il documento.

Su disco, nella cartella delle schede: indice.json (l'elenco) e un file per scheda, con il testo
del documento accanto. Sono dati dei pazienti: restano su questo PC e spariscono con "Fatto".
Come si estrae una scheda lo decide chi crea la coda (`estrai`), così nelle prove non serve il
modello. Solo libreria standard di Python (3.9 o più recente).
"""
import json
import os
import re
import secrets
import threading
import time

ATTESA, LETTURA, PRONTA, ERRORE, FATTA = "attesa", "lettura", "pronta", "errore", "fatta"
MAX_CARICATO = 50 * 1024 * 1024
# File che un programma sta ancora scrivendo, o che non sono documenti.
_DA_IGNORARE = re.compile(r"^(\.|~\$)|\.(crdownload|part|partial|download|tmp|temp|lnk|ini)$", re.I)


class Spento(Exception):
    """Il modello non risponde: il documento torna in attesa e si riprova più tardi."""


def _scrivi_json(percorso, dati):
    provvisorio = percorso + ".nuovo"
    with open(provvisorio, "w", encoding="utf-8") as f:
        json.dump(dati, f, ensure_ascii=False, indent=1)
    os.replace(provvisorio, percorso)   # o il file vecchio o quello nuovo, mai uno a metà


class Coda:
    def __init__(self, cartella, arrivo, estrai, controlla_modello=None, correggi=None, da_controllare=None,
                 registro=None, orologio=time.time):
        """cartella: dove stanno indice e schede. arrivo: la cartella sorvegliata.
        estrai(percorso, su_righe) restituisce (scheda, testo, originale) o solleva RuntimeError
        (documento illeggibile) o Spento (modello spento). Le altre funzioni vengono da scheda.py
        e tastiera.py."""
        self.cartella, self.arrivo, self.estrai = cartella, os.path.abspath(arrivo), estrai
        self.controlla_modello = controlla_modello or (lambda m: m)
        self.correggi = correggi or (lambda e, r: e.update(risultato=r) or e)
        self.da_controllare = da_controllare or (lambda s: [])
        self.registro, self.orologio = registro, orologio
        self._chiave = threading.RLock()
        self._visti = {}   # percorso -> (dimensione, mtime): un file è pronto quando non cambia più
        self._sveglia = threading.Event()
        self._fine = threading.Event()
        os.makedirs(self.cartella, exist_ok=True)
        os.makedirs(self.arrivo, exist_ok=True)
        try:
            with open(os.path.join(self.cartella, "indice.json"), encoding="utf-8") as f:
                self.voci = json.load(f)
        except (OSError, ValueError):
            self.voci = []
        for v in self.voci:   # una lettura interrotta dallo spegnimento riparte
            if v["stato"] == LETTURA:
                v["stato"] = ATTESA
        self._salva()

    # --- l'elenco

    def _salva(self):
        _scrivi_json(os.path.join(self.cartella, "indice.json"), self.voci)

    def _file_scheda(self, id_voce):
        return os.path.join(self.cartella, id_voce + ".json")

    def _voce(self, id_voce):
        for v in self.voci:
            if v["id"] == id_voce and v["stato"] != FATTA:
                return v
        raise KeyError(id_voce)

    def elenco(self):
        """Le voci da mostrare, la più recente in alto."""
        with self._chiave:
            return [dict(v, secondi=int(self.orologio() - v["inizio"]) if v["stato"] == LETTURA else v.get("secondi"))
                    for v in sorted(self.voci, key=lambda v: -v["aggiunta"]) if v["stato"] != FATTA]

    def _aggiungi(self, percorso, dimensione, mtime):
        voce = {"id": secrets.token_hex(6), "nome": os.path.basename(percorso), "percorso": percorso,
                "dimensione": dimensione, "mtime": mtime, "stato": ATTESA, "errore": None,
                "aggiunta": self.orologio(), "inizio": None, "secondi": None, "righe": 0, "versione": 1,
                "paziente": None, "tipo": None, "data": None, "voci": 0, "dubbi": 0, "originale": None}
        self.voci.append(voce)
        self._sveglia.set()
        return voce

    # --- la cartella di arrivo

    def guarda(self):
        """Un giro sulla cartella di arrivo: i file nuovi che hanno smesso di cambiare entrano in
        coda. Restituisce le voci aggiunte."""
        presenti, aggiunte = {}, []
        try:
            nomi = sorted(os.listdir(self.arrivo))
        except OSError:
            return aggiunte
        for nome in nomi:
            percorso = os.path.join(self.arrivo, nome)
            try:
                st = os.stat(percorso)
            except OSError:
                continue
            if not os.path.isfile(percorso) or _DA_IGNORARE.search(nome) or st.st_size == 0:
                continue
            presenti[percorso] = (st.st_size, int(st.st_mtime))
        with self._chiave:
            noti = {(v["percorso"], v["dimensione"], v["mtime"]) for v in self.voci}
            for percorso, (dimensione, mtime) in presenti.items():
                if (percorso, dimensione, mtime) in noti:
                    continue
                if self._visti.get(percorso) == (dimensione, mtime):   # fermo da un giro: è finito
                    aggiunte.append(self._aggiungi(percorso, dimensione, mtime))
            self._visti = presenti
            # Un documento già fatto e poi tolto dalla cartella non serve più ricordarlo.
            prima = len(self.voci)
            self.voci = [v for v in self.voci if not (v["stato"] == FATTA and v["percorso"] not in presenti)]
            if aggiunte or len(self.voci) != prima:
                self._salva()
        return aggiunte

    def carica(self, nome, dati):
        """Un documento arrivato dalla finestra (trascinato o scelto): finisce nella cartella di
        arrivo, senza sovrascrivere, ed entra subito in coda."""
        if not dati:
            raise ValueError("il file è vuoto")
        if len(dati) > MAX_CARICATO:
            raise ValueError("il file è troppo grande (più di 50 MB)")
        nome = re.sub(r'[\x00-\x1f<>:"/\\|?*]', "_", os.path.basename(nome.replace("\\", "/"))).strip(" .") or "documento"
        if _DA_IGNORARE.search(nome):
            nome = "documento-" + nome.lstrip(".~$")
        radice, estensione = os.path.splitext(nome)
        percorso, n = os.path.join(self.arrivo, nome), 1
        while os.path.exists(percorso):
            n += 1
            percorso = os.path.join(self.arrivo, f"{radice} ({n}){estensione}")
        with open(percorso, "wb") as f:
            f.write(dati)
        st = os.stat(percorso)
        with self._chiave:
            voce = self._aggiungi(percorso, st.st_size, int(st.st_mtime))
            self._salva()
        return voce

    # --- il lavoro

    def lavora(self):
        """Trascrive il prossimo documento in attesa. Vero se ha lavorato (anche con un errore),
        falso se non c'era niente da fare o il modello è spento."""
        with self._chiave:
            voce = next((v for v in sorted(self.voci, key=lambda v: v["aggiunta"]) if v["stato"] == ATTESA), None)
            if voce is None:
                return False
            voce.update(stato=LETTURA, inizio=self.orologio(), righe=0, errore=None)
            voce["versione"] += 1
            self._salva()
        id_voce = voce["id"]

        def su_righe(quante):
            voce["righe"] = quante

        try:
            scheda, testo, originale = self.estrai(voce["percorso"], su_righe)
        except Spento:
            with self._chiave:
                voce.update(stato=ATTESA, inizio=None)
                voce["versione"] += 1
                self._salva()
            return False
        except Exception as e:   # un documento che non si legge non deve fermare la coda
            with self._chiave:
                motivo = str(e) if isinstance(e, RuntimeError) else f"errore imprevisto: {e!r}"
                voce.update(stato=ERRORE, errore=motivo.replace(voce["percorso"] + ": ", ""), inizio=None)
                voce["versione"] += 1
                self._salva()
            return True
        with self._chiave:
            if voce not in self.voci or voce["stato"] != LETTURA:   # tolto dalla coda mentre si leggeva
                return True
            for esame in scheda["esami"]:   # di partenza si scrivono solo le voci ritrovate nel documento
                esame["scelto"] = esame["verifica"] == "ok" and not esame.get("sospetto")
            _scrivi_json(self._file_scheda(id_voce), {"scheda": scheda, "testo": testo, "battitura": "{risultato}",
                                                       "paziente_controllato": False})
            voce.update(stato=PRONTA, secondi=int(self.orologio() - voce["inizio"]), inizio=None,
                        paziente=scheda["paziente"]["nome"], tipo=scheda["documento"]["tipo"],
                        data=scheda["documento"]["data"], originale=originale,
                        voci=sum(len(scheda[k]) for k in ("esami", "diagnosi", "terapie", "consigli")),
                        dubbi=len(self.da_controllare(scheda)))
            voce["versione"] += 1
            self._salva()
        return True

    def avvia(self, pausa=2.0, modello_acceso=lambda: True):
        """Due fili: uno guarda la cartella (così un documento nuovo compare subito, anche mentre
        se ne sta leggendo un altro), uno trascrive."""
        def guardiano():
            while not self._fine.wait(pausa):
                self.guarda()

        def lavoratore():
            while not self._fine.is_set():
                if not (modello_acceso() and self.lavora()):
                    self._sveglia.wait(pausa)
                    self._sveglia.clear()

        self.guarda()
        for funzione in (guardiano, lavoratore):
            threading.Thread(target=funzione, name=funzione.__name__, daemon=True).start()

    def ferma(self):
        self._fine.set()
        self._sveglia.set()

    # --- le schede

    def scheda(self, id_voce):
        """{"voce", "scheda", "testo", "battitura", "paziente_controllato"} di una scheda pronta."""
        with self._chiave:
            voce = self._voce(id_voce)
            if voce["stato"] != PRONTA:
                return {"voce": dict(voce)}
            with open(self._file_scheda(id_voce), encoding="utf-8") as f:
                return dict(json.load(f), voce=dict(voce))

    def aggiorna(self, id_voce, modifiche):
        """Le modifiche del medico: {"esami": [{"i": riga, "risultato": ..., "scelto": ...}],
        "paziente_controllato": bool, "battitura": modello}. ValueError se qualcosa non va."""
        with self._chiave:
            voce = self._voce(id_voce)
            if voce["stato"] != PRONTA:
                raise ValueError("la scheda non è ancora pronta")
            with open(self._file_scheda(id_voce), encoding="utf-8") as f:
                dati = json.load(f)
            esami = dati["scheda"]["esami"]
            for m in modifiche.get("esami") or []:
                if not isinstance(m.get("i"), int) or not 0 <= m["i"] < len(esami):
                    raise ValueError("riga inesistente")
                if "risultato" in m:
                    risultato = re.sub(r"\s+", " ", str(m["risultato"])).strip()
                    if not risultato or len(risultato) > 60:
                        raise ValueError("il risultato non può essere vuoto né più lungo di 60 caratteri")
                    self.correggi(esami[m["i"]], risultato)
                if "scelto" in m:
                    esami[m["i"]]["scelto"] = bool(m["scelto"])
            if "paziente_controllato" in modifiche:
                dati["paziente_controllato"] = bool(modifiche["paziente_controllato"])
            if "battitura" in modifiche:
                dati["battitura"] = self.controlla_modello(modifiche["battitura"])
            _scrivi_json(self._file_scheda(id_voce), dati)
            voce["dubbi"] = len(self.da_controllare(dati["scheda"]))
            voce["versione"] += 1
            self._salva()
            return dict(dati, voce=dict(voce))

    def riprova(self, id_voce):
        with self._chiave:
            voce = self._voce(id_voce)
            if voce["stato"] != ERRORE:
                raise ValueError("si può riprovare solo un documento andato in errore")
            voce.update(stato=ATTESA, errore=None)
            voce["versione"] += 1
            self._salva()
            self._sveglia.set()

    def fatto(self, id_voce, cancella_documento):
        """Il medico ha finito: la scheda si cancella. Il documento si cancella solo se lo chiede
        e solo se sta nella cartella di arrivo; se resta, la coda ricorda di non rileggerlo."""
        with self._chiave:
            voce = self._voce(id_voce)
            try:
                os.remove(self._file_scheda(id_voce))
            except OSError:
                pass
            percorso = voce["percorso"]
            dentro = os.path.dirname(os.path.abspath(percorso)) == self.arrivo
            cancellato = False
            if cancella_documento and dentro and os.path.isfile(percorso):
                os.remove(percorso)
                cancellato = True
            if cancellato or not os.path.exists(percorso):
                self.voci.remove(voce)
            else:   # resta solo quanto basta a non rimetterlo in coda: niente dati del paziente
                for chiave in ("paziente", "tipo", "data", "errore"):
                    voce[chiave] = None
                voce["stato"] = FATTA
            self._salva()
            if self.registro:
                self.registro.annota("fatto", documento=voce["nome"], documento_cancellato=cancellato)
            return cancellato
