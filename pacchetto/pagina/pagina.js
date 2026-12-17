// La pagina della finestra di MedAgent. Niente librerie e niente rete: parla solo con il
// servizio su questo PC (finestra.py). I testi dei documenti entrano nella pagina sempre come
// testo, mai come HTML: un documento arriva da fuori e non deve poter comandare niente.
"use strict";

let stato = null;        // l'ultimo /api/stato
let scelta = null;       // l'id del documento scelto
let dati = null;         // la scheda scelta: {voce, scheda, testo, battitura, paziente_controllato}
let vista = "";          // "id:versione:stato" di quel che è disegnato
let linguetta = null;    // "originale" o "testo", nel pannello del documento
let giro = null;
let spento = false;      // spento da qui: la pagina smette di chiedere

const $ = (id) => document.getElementById(id);

// Un elemento: el("button", {class: "x", onclick: f}, "testo", altroElemento)
function el(nome, attributi, ...figli) {
  const e = document.createElement(nome);
  for (const [chiave, valore] of Object.entries(attributi || {})) {
    if (valore === null || valore === undefined || valore === false) continue;
    if (chiave.startsWith("on")) e.addEventListener(chiave.slice(2), valore);
    else if (chiave === "class") e.className = valore;
    else if (valore === true) e.setAttribute(chiave, "");
    else e.setAttribute(chiave, valore);
  }
  for (const figlio of figli.flat()) {
    if (figlio === null || figlio === undefined || figlio === false) continue;
    e.append(figlio instanceof Node ? figlio : document.createTextNode(String(figlio)));
  }
  return e;
}

// Sostituisce il contenuto di un elemento, saltando i figli vuoti (replaceChildren scriverebbe "null").
function metti(elemento, ...figli) {
  elemento.replaceChildren(...figli.flat().filter((f) => f !== null && f !== undefined && f !== false));
}

async function chiedi(percorso, corpo, grezzo) {
  const opzioni = corpo === undefined ? {} : {
    method: "POST",
    headers: Object.assign({"X-MedAgent": "1"}, grezzo ? {} : {"Content-Type": "application/json"}),
    body: grezzo ? corpo : JSON.stringify(corpo),
  };
  const risposta = await fetch(percorso, opzioni);
  let json = {};
  try { json = await risposta.json(); } catch (e) { /* risposta senza corpo */ }
  if (!risposta.ok) throw new Error(json.errore || `errore ${risposta.status}`);
  return json;
}

let scadenza = null;
function avvisa(testo, male) {
  const a = $("avviso");
  a.textContent = testo;
  a.className = "avviso" + (male ? " male" : "");
  a.hidden = false;
  clearTimeout(scadenza);
  scadenza = setTimeout(() => { a.hidden = true; }, male ? 7000 : 2500);
}

async function copia(testo, cosa) {
  try {
    await navigator.clipboard.writeText(testo);
  } catch (e) {   // senza il permesso degli appunti: il vecchio modo
    const area = el("textarea", {class: "nascosta"});
    area.value = testo;
    document.body.append(area);
    area.select();
    document.execCommand("copy");
    area.remove();
  }
  avvisa(`Copiato: ${cosa || testo}`);
}

function conferma(titolo, testo, si) {
  return new Promise((risolvi) => {
    const d = $("conferma");
    $("conferma-titolo").textContent = titolo;
    $("conferma-testo").textContent = testo;
    $("conferma-si").textContent = si;
    const chiudi = (esito) => () => { d.close(); risolvi(esito); };
    $("conferma-si").onclick = chiudi(true);
    $("conferma-no").onclick = chiudi(false);
    d.oncancel = chiudi(false);
    d.showModal();
  });
}

// ---------------------------------------------------------------- l'elenco dei documenti

const ETICHETTE = {attesa: "in attesa", lettura: "in lettura", pronta: "pronta", errore: "non letto"};

function durata(secondi) {
  if (secondi === null || secondi === undefined) return "";
  return secondi < 60 ? `${secondi} s` : `${Math.floor(secondi / 60)} min ${secondi % 60} s`;
}

function disegnaElenco() {
  const documenti = stato.documenti;
  const lista = $("documenti");
  lista.replaceChildren(...documenti.map((v) => {
    let etichetta = ETICHETTE[v.stato];
    if (v.stato === "pronta" && v.dubbi) etichetta = `${v.dubbi} da controllare`;
    if (v.stato === "lettura") etichetta = `in lettura, ${durata(v.secondi)}`;
    return el("button", {type: "button", class: "voce", "aria-current": v.id === scelta ? "true" : null,
                         onclick: () => scegli(v.id)},
      el("span", {class: "chi"}, v.paziente || v.nome),
      el("span", {class: "cosa"}, [v.tipo, v.data, v.paziente ? v.nome : null].filter(Boolean).join(" · ")),
      el("span", {class: `stato ${v.stato}${v.stato === "pronta" && v.dubbi ? " dubbi" : ""}`}, etichetta));
  }));
  if (!documenti.length) lista.append(el("p", {class: "vuoto"}, "Nessun documento."));
  $("arrivo").replaceChildren("Cartella di arrivo: ", el("code", {}, stato.arrivo));
  const m = $("modello");
  const testi = {pronto: "Modello pronto", accensione: "Il modello si sta accendendo: qualche minuto…",
                 spento: "Modello spento: avvialo con medagent avvia"};
  m.textContent = testi[stato.modello] + (stato.modello === "spento" && stato.errore_modello ? ` (${stato.errore_modello})` : "");
  m.className = `modello ${stato.modello}`;
}

function scegli(id) {
  scelta = id;
  dati = null;
  vista = "";
  linguetta = null;
  aggiorna();
}

// ---------------------------------------------------------------- la scheda

const SEGNI = {ok: ["ok", "nel documento"], controlla: ["dubbio", "da controllare"], assente: ["no", "non trovato"]};
const MOTIVI = {
  esame: {controlla: "Il valore c'è nel documento, ma non subito dopo questo nome.",
          assente: "Questo valore nel documento non c'è."},
  frase: {controlla: "Non è copiata alla lettera dal documento.",
          assente: "Contiene parole o numeri che nel documento non ci sono."},
};

function segno(verifica, tipo, sospetto) {
  if (sospetto) return el("span", {class: "segno dubbio", title: "Valore molto lontano dall'intervallo: forse l'OCR ha perso una virgola."}, "da controllare");
  const [classe, testo] = SEGNI[verifica];
  // Ritrovata: basta la spunta. Per le altre, la parola intera.
  return el("span", {class: `segno ${classe}`, title: (MOTIVI[tipo] || {})[verifica] || "Ritrovato nel documento.",
                     "aria-label": testo}, classe === "ok" ? "" : testo);
}

function segnoEsame(e) {
  return e.corretto ? el("span", {class: "segno mano", title: "Hai corretto tu questo valore."}, "corretto a mano")
                    : segno(e.verifica, "esame", e.sospetto);
}

function testoEsame(e) {
  return `${e.nome}: ${e.risultato}${e.unita ? " " + e.unita : ""}${e.riferimento ? ` (rif. ${e.riferimento})` : ""}${e.fuori_intervallo ? " *" : ""}`;
}

async function modifica(cambi) {
  try {
    dati = await chiedi(`/api/scheda/${scelta}`, cambi);
    vista = chiave(dati.voce);   // l'abbiamo cambiata noi: non serve ridisegnarla
    return true;
  } catch (e) {
    avvisa(e.message, true);
    return false;
  }
}

function rigaEsame(e, i) {
  const campo = el("input", {type: "text", value: e.risultato, "aria-label": `Risultato di ${e.nome}`,
                             class: e.corretto ? "corretto" : null});
  const nota = el("span", {class: "nota"}, e.corretto ? `letto: ${e.risultato_letto}` : "");
  const fuori = el("span", {class: "fuori", hidden: !e.fuori_intervallo}, "fuori intervallo");
  const scelto = el("input", {type: "checkbox", checked: e.scelto, "aria-label": `Scrivi ${e.nome}`});
  const cellaSegno = el("span", {}, segnoEsame(e));
  const mostra = () => evidenzia(e.risultato_letto || e.risultato, e.nome);
  campo.addEventListener("focus", mostra);
  campo.addEventListener("change", async () => {
    if (!(await modifica({esami: [{i, risultato: campo.value}]}))) { campo.value = dati.scheda.esami[i].risultato; return; }
    const nuovo = dati.scheda.esami[i];
    campo.value = nuovo.risultato;
    campo.className = nuovo.corretto ? "corretto" : "";
    nota.textContent = nuovo.corretto ? `letto: ${nuovo.risultato_letto}` : "";
    fuori.hidden = !nuovo.fuori_intervallo;
    metti(cellaSegno, segnoEsame(nuovo));
    disegnaScrittura();
  });
  scelto.addEventListener("change", async () => {
    if (!(await modifica({esami: [{i, scelto: scelto.checked}]}))) scelto.checked = !scelto.checked;
    disegnaScrittura();
  });
  return el("tr", {"data-riga": i, onmouseenter: mostra},
    el("td", {class: "stretta"}, scelto),
    el("th", {scope: "row"}, e.nome,
      el("span", {class: "sotto"}, [e.unita, e.riferimento ? `rif. ${e.riferimento}` : ""].filter(Boolean).join(" · "))),
    el("td", {class: "valore"}, campo, nota),
    el("td", {class: "segni"}, cellaSegno, fuori),
    el("td", {class: "stretta"}, el("button", {type: "button", class: "piccolo", onclick: () => copia(dati.scheda.esami[i].risultato, `${e.nome} ${dati.scheda.esami[i].risultato}`)}, "Copia")));
}

function sezione(titolo, voci, comeTesto, extra) {
  if (!voci.length) return null;
  return el("section", {class: "blocco"},
    el("div", {class: "titolo"},
      el("h3", {}, `${titolo} (${voci.length})`),
      el("button", {type: "button", class: "piccolo", onclick: () => copia(voci.map(comeTesto).join("\n"), `${titolo.toLowerCase()}, ${voci.length} righe`)}, "Copia tutte")),
    extra || null,
    el("ul", {class: "frasi"}, voci.map((v) => el("li", {onmouseenter: () => evidenzia(v.testo || v.farmaco)},
      segno(v.verifica, "frase"),
      el("span", {class: "frase"}, v.farmaco ? [el("strong", {}, v.farmaco), v.posologia ? ` — ${v.posologia}` : ""] : v.testo,
        v.sospesa ? el("span", {class: "fuori"}, "SOSPESA: non è una terapia in corso") : null),
      el("button", {type: "button", class: "piccolo", onclick: () => copia(comeTesto(v))}, "Copia")))));
}

function chiave(voce) {
  return `${voce.id}:${voce.versione}:${voce.stato}`;
}

function disegnaScheda() {
  const dove = $("scheda");
  const voce = stato.documenti.find((v) => v.id === scelta);
  if (!voce) {
    vista = "";
    metti(dove, el("div", {class: "vuoto grande"},
      el("h2", {}, stato.documenti.length ? "Scegli un documento dall'elenco" : "Nessun documento in attesa"),
      el("p", {}, "Salva o stampa in PDF un documento nella cartella di arrivo, oppure trascinalo in questa finestra. ",
        "MedAgent lo legge e ne prepara la scheda: paziente, esami, diagnosi, terapie."),
      el("p", {}, el("code", {}, stato.arrivo))));
    disegnaDocumento(null);
    return;
  }
  if (voce.stato !== "pronta") {
    const quanto = $("quanto");
    if (vista === chiave(voce) && quanto) {   // solo il tempo che passa
      quanto.textContent = `${durata(voce.secondi)}, ${voce.righe} righe trascritte`;
      return;
    }
    vista = chiave(voce);
    const corpo = {
      attesa: [el("h2", {}, "In attesa"), el("p", {}, stato.modello === "pronto"
        ? "Il modello sta leggendo un altro documento: questo è in coda."
        : "Il modello non è ancora pronto: appena lo è, questo documento viene letto.")],
      lettura: [el("h2", {}, "Il modello sta leggendo il documento"),
        el("p", {}, "Di solito uno o due minuti. Puoi lasciare aperta la finestra e fare altro."),
        el("p", {id: "quanto", class: "quanto"}, `${durata(voce.secondi)}, ${voce.righe} righe trascritte`)],
      errore: [el("h2", {}, "Questo documento non si è potuto leggere"), el("p", {class: "errore"}, voce.errore),
        el("div", {class: "pulsanti"},
          el("button", {type: "button", onclick: () => chiedi(`/api/scheda/${voce.id}/riprova`, {}).then(aggiorna, (e) => avvisa(e.message, true))}, "Riprova"),
          el("button", {type: "button", onclick: () => fatto(false)}, "Toglilo dall'elenco"))],
    }[voce.stato];
    metti(dove, el("div", {class: "vuoto grande"}, el("p", {class: "nomefile"}, voce.nome), corpo));
    disegnaDocumento(null);
    return;
  }
  if (!dati || vista === chiave(voce)) return;
  vista = chiave(voce);
  const s = dati.scheda, paz = s.paziente, doc = s.documento;
  const nato = paz.sesso === "F" ? "nata il" : paz.sesso === "M" ? "nato il" : "nato/a il";
  const controllato = el("input", {type: "checkbox", id: "controllato", checked: dati.paziente_controllato});
  controllato.addEventListener("change", async () => {
    if (!(await modifica({paziente_controllato: controllato.checked}))) controllato.checked = !controllato.checked;
    aggiorna();
  });
  const dubbi = s.esami.filter((e) => !e.corretto && (e.verifica !== "ok" || e.sospetto)).length
    + [...s.diagnosi, ...s.terapie, ...s.consigli].filter((v) => v.verifica !== "ok").length;
  const tabella = s.esami.length ? el("section", {class: "blocco"},
    el("div", {class: "titolo"},
      el("h3", {}, `Esami (${s.esami.length})`),
      el("button", {type: "button", class: "piccolo", onclick: () => {
        const scelti = dati.scheda.esami.filter((e) => e.scelto);
        copia((doc.data ? `Esami del ${doc.data}\n` : "") + scelti.map(testoEsame).join("\n"), `${scelti.length} esami`);
      }}, "Copia gli esami scelti")),
    el("p", {class: "regola"}, el("span", {class: "segno ok"}), " ritrovato nel documento  ·  ",
      el("span", {class: "segno dubbio"}, "da controllare"), "  ·  ", el("span", {class: "segno no"}, "non trovato"),
      "  ·  per correggere un risultato, scrivici sopra"),
    el("div", {class: "scorri"}, el("table", {},
      el("thead", {}, el("tr", {},
        el("th", {scope: "col", class: "stretta", title: "Da scrivere nel gestionale"}, "Scrivi"),
        el("th", {scope: "col"}, "Esame"), el("th", {scope: "col"}, "Risultato"),
        el("th", {scope: "col"}, "Controllo"), el("th", {scope: "col", class: "stretta"}, ""))),
      el("tbody", {id: "esami"}, s.esami.map(rigaEsame))))) : null;
  metti(dove, 
    el("section", {class: "paziente"},
      el("p", {class: "tipo"}, [doc.tipo, doc.data, doc.struttura].filter(Boolean).join(" · ") || voce.nome),
      el("h2", {}, paz.nome || "Paziente non trovato nel documento"),
      el("p", {class: "anagrafe"},
        paz.nato ? `${nato} ${paz.nato}` : "data di nascita non trovata", " · ",
        paz.codice_fiscale ? ["codice fiscale ", el("code", {}, paz.codice_fiscale), " ",
          el("button", {type: "button", class: "piccolo", onclick: () => copia(paz.codice_fiscale)}, "Copia")] : "codice fiscale non trovato"),
      el("label", {class: "controllo", for: "controllato"}, controllato,
        " Ho controllato: nel gestionale è aperto questo paziente")),
    dubbi ? el("p", {class: "richiamo"}, `${dubbi} ${dubbi === 1 ? "voce" : "voci"} da controllare sul documento prima di usarle: sono segnate qui sotto.`) : null,
    s.avvisi.length ? el("ul", {class: "avvisi"}, s.avvisi.map((a) => el("li", {}, a))) : null,
    tabella,
    el("section", {class: "blocco scrittura", id: "scrittura"}),
    sezione("Diagnosi", s.diagnosi, (v) => v.testo),
    sezione("Terapie", s.terapie, (v) => `${v.farmaco}${v.posologia ? ": " + v.posologia : ""}${v.sospesa ? " [SOSPESA]" : ""}`,
      el("p", {class: "regola"}, "Le terapie non si ricopiano da sole: una lettera può elencare farmaci sospesi o solo proposti. Decidi tu, voce per voce.")),
    sezione("Consigli", s.consigli, (v) => v.testo),
    !(s.esami.length + s.diagnosi.length + s.terapie.length + s.consigli.length)
      ? el("p", {class: "richiamo"}, "Nel documento non ho trovato esami, diagnosi, terapie o consigli.") : null,
    el("section", {class: "blocco fine"},
      el("p", {}, "La trascrizione trova le voci inventate o scambiate, non quelle saltate: scorri il documento per vedere che non manchi nulla."),
      el("div", {class: "pulsanti"},
        el("button", {type: "button", class: "primario", onclick: () => fatto(true)}, "Fatto: cancella scheda e documento"),
        el("button", {type: "button", onclick: () => fatto(false)}, "Fatto: lascia il documento nella cartella"))));
  disegnaScrittura(true);
  disegnaDocumento(voce);
}

async function fatto(cancella) {
  const voce = stato.documenti.find((v) => v.id === scelta);
  if (!voce) return;
  const ok = await conferma(
    cancella ? "Cancellare scheda e documento?" : "Togliere la scheda dall'elenco?",
    cancella ? `La scheda viene cancellata, e anche il file «${voce.nome}» dalla cartella di arrivo. Non si può annullare.`
             : `La scheda viene cancellata. Il file «${voce.nome}» resta nella cartella di arrivo e non verrà riletto.`,
    cancella ? "Cancella tutti e due" : "Togli la scheda");
  if (!ok) return;
  try {
    await chiedi(`/api/scheda/${voce.id}/fatto`, {cancella_documento: cancella});
    scelta = null; dati = null; vista = "";
    avvisa("Fatto.");
    aggiorna();
  } catch (e) { avvisa(e.message, true); }
}

// ---------------------------------------------------------------- la scrittura guidata

function disegnaScrittura(daCapo) {
  const dove = $("scrittura");
  if (!dove || !dati || !dati.scheda) return;
  const sc = stato.scrittura;
  const scelti = dati.scheda.esami.filter((e) => e.scelto).length;
  if (!dati.scheda.esami.length) { dove.hidden = true; return; }
  dove.hidden = false;
  if (!sc.disponibile) {
    if (daCapo) metti(dove, el("h3", {}, "Scrivere nel gestionale"),
      el("p", {}, "La scrittura con un tasto funziona su Windows. Su questo computer copia i valori con i pulsanti Copia e incollali nel gestionale."));
    return;
  }
  const attiva = sc.attiva === scelta;
  const modo = attiva ? "attiva" : "ferma";
  if (daCapo || dove.dataset.modo !== modo) {
    dove.dataset.modo = modo;
    if (!attiva) {
      const scegli = el("select", {id: "battitura", "aria-label": "Cosa scrivere per ogni esame"},
        stato.modelli_battitura.map(([m, descrizione]) => el("option", {value: m, selected: m === dati.battitura}, descrizione)),
        stato.modelli_battitura.some(([m]) => m === dati.battitura) ? null : el("option", {value: dati.battitura, selected: true}, dati.battitura));
      scegli.addEventListener("change", () => modifica({battitura: scegli.value}));
      metti(dove, 
        el("h3", {}, "Scrivere nel gestionale"),
        el("p", {}, "Per ogni esame scelto scrivi ", scegli),
        el("p", {}, el("button", {type: "button", class: "primario", id: "inizia", onclick: async () => {
          try {
            stato = await chiedi(`/api/scheda/${scelta}/scrivi`, {});
            disegnaScrittura();
            $("esami").closest(".blocco").scrollIntoView({block: "start"});   // la tabella in vista, il riquadro sotto
          }
          catch (e) { avvisa(e.message, true); }
        }}, "Inizia a scrivere")),
        el("p", {id: "come", class: "regola"}),
        sc.non_registrati.length ? el("p", {class: "errore"}, `Windows non concede ${sc.non_registrati.join(", ")}: lo usa già un altro programma. Scegli altri tasti (vedi la guida).`) : null,
        sc.errore ? el("p", {class: "errore"}, sc.errore) : null);
    } else {
      metti(dove, 
        el("h3", {}, "Scrittura in corso"),
        el("p", {class: "prossimo"}, el("span", {id: "prossimo-nome"}), el("strong", {id: "prossimo-valore"})),
        el("p", {id: "messaggio", class: "messaggio", role: "status"}),
        el("p", {id: "dove-scrive", class: "regola"}),
        el("div", {class: "pulsanti"},
          el("button", {type: "button", onclick: () => comando("indietro")}, `Indietro (${sc.tasti.indietro})`),
          el("button", {type: "button", onclick: () => comando("salta")}, `Salta (${sc.tasti.salta})`),
          el("button", {type: "button", id: "cambia", onclick: () => comando("sblocca")}, "Cambia programma"),
          el("button", {type: "button", onclick: () => comando("ferma")}, "Ferma")));
    }
  }
  if (!attiva) {
    const inizia = $("inizia");
    inizia.disabled = !dati.paziente_controllato || !scelti;
    inizia.textContent = `Inizia a scrivere (${scelti} ${scelti === 1 ? "esame" : "esami"})`;
    $("come").textContent = !dati.paziente_controllato
      ? "Prima spunta in alto «Ho controllato: nel gestionale è aperto questo paziente»."
      : `Poi metti il cursore nel campo del gestionale e premi ${sc.tasti.scrivi}: MedAgent scrive il valore. ${sc.tasti.salta} salta una voce, ${sc.tasti.indietro} torna indietro.`;
  } else {
    $("prossimo-nome").textContent = sc.prossima ? `${sc.indice + 1} di ${sc.totale} · ${sc.prossima.nome}  →  ` : "Finito: ";
    $("prossimo-valore").textContent = sc.prossima ? sc.prossima.battuto : `${sc.scritti.length} valori scritti`;
    const m = $("messaggio");
    m.textContent = sc.messaggio;
    m.className = `messaggio ${sc.esito}`;
    $("dove-scrive").textContent = sc.programma
      ? `Scrive in ${sc.programma}.` + (sc.titolo_con_paziente === true ? " Il titolo della finestra contiene il nome del paziente." :
          sc.titolo_con_paziente === false ? " ATTENZIONE: nel titolo della finestra non c'è il nome di questo paziente." : "")
      : `Metti il cursore nel campo e premi ${sc.tasti.scrivi}. Il primo programma in cui scrivi diventa quello della scheda.`;
    $("dove-scrive").className = "regola" + (sc.titolo_con_paziente === false ? " errore" : "");
    $("cambia").hidden = !sc.programma;
  }
  // Le righe: scritta, prossima.
  for (const riga of document.querySelectorAll("#esami tr")) {
    const i = Number(riga.dataset.riga);
    riga.classList.toggle("scritta", attiva && sc.scritti.includes(i));
    riga.classList.toggle("prossima", attiva && !!sc.prossima && sc.prossima.riga === i);
  }
}

async function comando(azione, riga) {
  try { stato = await chiedi("/api/scrittura", {azione, riga}); disegnaScrittura(); }
  catch (e) { avvisa(e.message, true); }
}

// ---------------------------------------------------------------- il documento accanto

function disegnaDocumento(voce) {
  const dove = $("documento");
  if (!voce || !dati) { metti(dove); dove.hidden = true; return; }
  dove.hidden = false;
  if (!linguetta) linguetta = voce.originale ? "originale" : "testo";
  const scegli = (quale) => () => { linguetta = quale; disegnaDocumento(voce); };
  const righe = el("div", {class: "testo", id: "testo", tabindex: "0", "aria-label": "Il testo letto dal documento"},
    dati.testo.split("\n").map((r) => el("div", {class: "riga"}, r || "\u00a0")));
  let corpo = righe;
  if (linguetta === "originale" && voce.originale) {
    corpo = voce.originale === "application/pdf"
      ? el("iframe", {src: `/api/documento/${voce.id}#navpanes=0&view=FitH`, title: "Il documento originale"})
      : el("div", {class: "immagine"}, el("img", {src: `/api/documento/${voce.id}`, alt: "Il documento originale"}));
  }
  metti(dove, 
    el("div", {class: "linguette", role: "tablist"},
      voce.originale ? el("button", {type: "button", role: "tab", "aria-selected": String(linguetta === "originale"), onclick: scegli("originale")}, "Originale") : null,
      el("button", {type: "button", role: "tab", "aria-selected": String(linguetta === "testo"), onclick: scegli("testo")}, "Testo letto"),
      el("span", {class: "nomefile"}, voce.nome)),
    corpo);
}

// Evidenzia nel testo letto la riga da cui viene una voce.
function evidenzia(valore, nome) {
  const testo = $("testo");
  if (!testo) return;
  const piano = (s) => s.toLowerCase().replace(/\s+/g, " ");
  const cerca = piano(valore || "").slice(0, 40);
  const parola = nome ? piano(nome).split(" ")[0] : "";
  let trovata = null;
  for (const riga of testo.children) {
    riga.classList.remove("evidenza");
    const r = piano(riga.textContent);
    if (!trovata && cerca && r.includes(cerca) && (!parola || r.includes(parola))) trovata = riga;
  }
  if (trovata) {
    trovata.classList.add("evidenza");
    trovata.scrollIntoView({block: "nearest"});
  }
}

// ---------------------------------------------------------------- caricare un documento

async function carica(file) {
  for (const f of file) {
    try {
      const esito = await chiedi(`/api/carica?nome=${encodeURIComponent(f.name)}`, f, true);
      scelta = esito.voce.id; dati = null; vista = "";
      avvisa(`Aggiunto: ${f.name}`);
    } catch (e) { avvisa(`${f.name}: ${e.message}`, true); }
  }
  aggiorna();
}

$("spegni").addEventListener("click", async () => {
  const ok = await conferma("Spegnere MedAgent?",
    "Il modello si ferma e libera la memoria del computer. Le schede restano: le ritrovi alla prossima accensione.", "Spegni");
  if (!ok) return;
  clearTimeout(giro);
  spento = true;
  try { await chiedi("/api/spegni", {tutto: true}); } catch (e) { /* si è già spento */ }
  document.body.classList.add("staccata");
  $("modello").textContent = "MedAgent è spento. Puoi chiudere questa finestra.";
  $("modello").className = "modello spento";
});
$("aggiungi").addEventListener("click", () => $("file").click());
$("file").addEventListener("change", (e) => { carica([...e.target.files]); e.target.value = ""; });
let sopra = 0;
window.addEventListener("dragenter", (e) => { if (e.dataTransfer.types.includes("Files")) { sopra++; $("rilascia").hidden = false; } });
window.addEventListener("dragleave", () => { sopra = Math.max(sopra - 1, 0); if (!sopra) $("rilascia").hidden = true; });
window.addEventListener("dragover", (e) => e.preventDefault());
window.addEventListener("drop", (e) => {
  e.preventDefault();
  sopra = 0;
  $("rilascia").hidden = true;
  if (e.dataTransfer.files.length) carica([...e.dataTransfer.files]);
});

// ---------------------------------------------------------------- il giro

async function aggiorna() {
  clearTimeout(giro);
  if (spento) return;
  try {
    stato = await chiedi("/api/stato");
    document.body.classList.remove("staccata");
    if (scelta && !stato.documenti.some((v) => v.id === scelta)) { scelta = null; dati = null; vista = ""; }
    if (!scelta && stato.documenti.length === 1) scelta = stato.documenti[0].id;
    const voce = stato.documenti.find((v) => v.id === scelta);
    if (voce && voce.stato === "pronta" && (!dati || dati.voce.id !== voce.id || (dati.voce.versione !== voce.versione && vista !== chiave(voce)))) {
      dati = await chiedi(`/api/scheda/${voce.id}`);
    }
    disegnaElenco();
    disegnaScheda();
    disegnaScrittura();
  } catch (e) {
    document.body.classList.add("staccata");
    $("modello").textContent = /non è più valida/.test(e.message) ? e.message
      : "La finestra non risponde: MedAgent è stato spento? Riaprila con l'icona di MedAgent.";
    $("modello").className = "modello spento";
  }
  const svelto = stato && stato.scrittura.attiva;
  giro = setTimeout(aggiorna, svelto ? 400 : 1200);
}

aggiorna();
