"""modello.py: una richiesta al modello locale (Colibri su 127.0.0.1), con la risposta man mano
che arriva. Lo usano chiedi ed estrai. Solo libreria standard di Python."""
import json
import urllib.error
import urllib.request


class ErroreModello(Exception):
    """Il modello non risponde o ha risposto con un errore; il messaggio è in italiano."""


def genera(porta, modello, messaggi, max_token=2048, temperatura=0.2, su_testo=None, su_ragionamento=None):
    """Manda i messaggi al modello e restituisce (testo, motivo della fine, token usati).

    su_testo(pezzo) è chiamata a ogni pezzo di risposta, su_ragionamento() la prima volta che il
    modello ragiona prima di rispondere. Il motivo è "length" se la risposta si è fermata al
    limite di token."""
    corpo = json.dumps({"model": modello, "messages": messaggi, "stream": True, "max_tokens": max_token,
                        "temperature": temperatura, "stream_options": {"include_usage": True}}).encode()
    richiesta = urllib.request.Request(f"http://127.0.0.1:{porta}/v1/chat/completions", corpo,
                                       {"Content-Type": "application/json"})
    # Il modello è su questo PC: nessun proxy.
    apri = urllib.request.build_opener(urllib.request.ProxyHandler({})).open
    testo, motivo, uso, ragiona = [], None, None, False
    try:
        with apri(richiesta, timeout=3600) as risposta:
            for riga in risposta:
                riga = riga.decode("utf-8", "replace").strip()
                if not riga.startswith("data: ") or riga == "data: [DONE]":
                    continue
                dati = json.loads(riga[6:])
                if "error" in dati:
                    raise ErroreModello(f"errore dal modello: {dati['error']}")
                uso = dati.get("usage") or uso
                for scelta in dati.get("choices", []):
                    delta = scelta.get("delta", {})
                    if delta.get("reasoning_content") and not ragiona:
                        ragiona = True
                        if su_ragionamento:
                            su_ragionamento()
                    if delta.get("content"):
                        testo.append(delta["content"])
                        if su_testo:
                            su_testo(delta["content"])
                    motivo = scelta.get("finish_reason") or motivo
    except urllib.error.HTTPError as e:
        dettaglio = e.read().decode("utf-8", "replace")[:300]
        raise ErroreModello(f"il modello ha rifiutato la richiesta ({e.code}): {dettaglio}")
    except OSError as e:
        raise ErroreModello(f"il modello non risponde ({e}). È acceso? Prova: medagent avvia")
    return "".join(testo), motivo, uso
