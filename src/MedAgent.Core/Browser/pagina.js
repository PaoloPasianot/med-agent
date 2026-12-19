// Gli occhi e le mani dell'agente dentro una pagina web (FR-320). Gira nella pagina aperta in MedAgent e
// riceve un comando: "guarda" la descrive come testo con i controlli numerati, "agisci" ne usa uno,
// "stato" dice se ha finito di cambiare. Una casella di password si vede ma non ha numero: non si può
// né leggere né scrivere da qui (FR-322).
(function (comando) {
  'use strict';

  const CHIAVE = Symbol.for('medagent.pagina');
  const MAX_NOME = 80;
  const MAX_SCELTE = 15;
  const MAX_RIGHE = 4000;
  const SALTA = new Set(['SCRIPT', 'STYLE', 'NOSCRIPT', 'TEMPLATE', 'HEAD', 'OBJECT', 'EMBED', 'CANVAS', 'VIDEO', 'AUDIO', 'SVG']);
  const RUOLI = {
    button: 'pulsante', link: 'collegamento', checkbox: 'spunta', switch: 'spunta', radio: 'scelta', tab: 'scheda', menuitem: 'voce',
    menuitemcheckbox: 'spunta', menuitemradio: 'scelta', option: 'voce', treeitem: 'voce', combobox: 'elenco', textbox: 'casella',
    searchbox: 'casella',
  };

  const stato = window[CHIAVE] ?? crea();
  switch (comando.fai) {
    case 'guarda': return guarda();
    case 'agisci': return agisci();
    default: return { ready: document.readyState === 'complete', quiet: performance.now() - stato.cambiata, url: location.href };
  }

  function crea() {
    const nuovo = { numeri: new WeakMap(), elementi: new Map(), ultimo: 0, cambiata: performance.now() };
    Object.defineProperty(window, CHIAVE, { value: nuovo });
    new MutationObserver(() => { nuovo.cambiata = performance.now(); })
      .observe(document, { childList: true, subtree: true, attributes: true, characterData: true });
    return nuovo;
  }

  // ---------------------------------------------------------------- leggere un elemento

  function pulisci(testo) { return String(testo ?? '').replace(/\s+/g, ' ').trim(); }

  function corto(testo, limite = MAX_NOME) {
    const pulito = pulisci(testo);
    return pulito.length > limite ? pulito.slice(0, limite) + '…' : pulito;
  }

  function stile(e) { return e.ownerDocument.defaultView?.getComputedStyle(e); }

  function visibile(e) {
    const s = stile(e);
    return !!s && s.display !== 'none' && (s.display === 'contents' || e.checkVisibility());
  }

  function ruolo(e) { return pulisci(e.getAttribute('role')).split(' ')[0].toLowerCase(); }

  function testoDi(e) { return pulisci(e.innerText ?? e.textContent); }

  /** Che controllo è, o null se non lo è. */
  function tipoDi(e) {
    switch (e.tagName) {
      case 'INPUT': {
        const tipo = e.type;
        return tipo === 'hidden' ? null
          : tipo === 'checkbox' ? 'spunta'
            : tipo === 'radio' ? 'scelta'
              : ['button', 'submit', 'reset', 'image'].includes(tipo) ? 'pulsante' : 'casella';
      }
      case 'TEXTAREA': return 'casella';
      case 'SELECT': return 'elenco';
      case 'BUTTON': return RUOLI[ruolo(e)] ?? 'pulsante';
      case 'SUMMARY': return 'pulsante';
      case 'A': if (e.hasAttribute('href')) return RUOLI[ruolo(e)] ?? 'collegamento'; break;
    }
    if (e.isContentEditable && !e.parentElement?.isContentEditable) return 'casella';
    const r = ruolo(e);
    if (Object.hasOwn(RUOLI, r)) return RUOLI[r];
    if (e.hasAttribute('onclick')) return 'elemento';
    // Un riquadro che reagisce al clic senza dichiararlo: si riconosce dalla manina del puntatore.
    if (e.tagName !== 'LABEL' && e.tagName !== 'BODY' && e.parentElement && stile(e)?.cursor === 'pointer'
      && stile(e.parentElement)?.cursor !== 'pointer' && !e.closest('label')
      && !e.querySelector('a[href],button,input,select,textarea,[role=button],[role=link]')) return 'elemento';
    return null;
  }

  function scrivibile(e) {
    return e.tagName === 'TEXTAREA' || e.isContentEditable
      || (e.tagName === 'INPUT' && !['checkbox', 'radio', 'button', 'submit', 'reset', 'image', 'file', 'hidden', 'password'].includes(e.type));
  }

  /** Le caselle che riguardano solo il medico: password, codici, carte, file. */
  function riservata(e) {
    if (e.tagName !== 'INPUT') return null;
    const completa = pulisci(e.autocomplete).toLowerCase();
    if (e.type === 'password' || completa.includes('password')) return 'password: la scrive il medico';
    if (completa.includes('one-time-code')) return 'codice di accesso: lo scrive il medico';
    if (completa.includes('cc-')) return 'dati di una carta: li scrive il medico';
    return e.type === 'file' ? 'scelta di un file: la fa il medico' : null;
  }

  /** Tutti i nomi di un controllo: quello che si legge per primo, gli altri servono a riconoscere le azioni delicate. */
  function nomiDi(e) {
    const radice = e.getRootNode();
    const nomi = [];
    const aggiungi = testo => { const t = corto(testo, 300); if (t && !nomi.includes(t)) nomi.push(t); };
    const tipo = e.tagName === 'INPUT' ? e.type : '';
    if (tipo === 'submit') aggiungi(e.value || 'Invia');
    if (tipo === 'button' || tipo === 'reset') aggiungi(e.value);
    const campo = scrivibile(e) || e.tagName === 'SELECT' || tipo === 'checkbox' || tipo === 'radio' || riservata(e);
    if (!campo) aggiungi(testoDi(e));
    for (const id of pulisci(e.getAttribute('aria-labelledby')).split(' ')) if (id) aggiungi(testoDi(radice.getElementById?.(id) ?? { textContent: '' }));
    aggiungi(e.getAttribute('aria-label'));
    for (const etichetta of e.labels ?? []) aggiungi(testoEtichetta(etichetta));
    aggiungi(e.getAttribute('title'));
    aggiungi(e.getAttribute('alt'));
    if (campo) aggiungi(e.getAttribute('placeholder'));
    for (const figura of e.querySelectorAll?.('img[alt],[aria-label],svg title') ?? []) {
      aggiungi(figura.getAttribute('alt') ?? figura.getAttribute('aria-label') ?? figura.textContent);
    }
    if (campo && nomi.length === 0) aggiungi(vicino(e));
    if (campo && nomi.length === 0) aggiungi(e.getAttribute('name') || e.id);
    return nomi;
  }

  function testoEtichetta(etichetta) {
    const copia = etichetta.cloneNode(true);
    for (const dentro of copia.querySelectorAll('select,textarea,script,style')) dentro.remove();
    return copia.textContent;
  }

  /** Nei moduli vecchi l'etichetta è solo il testo prima della casella, o la cella accanto. */
  function vicino(e) {
    for (let n = e.previousSibling; n; n = n.previousSibling) {
      const t = pulisci(n.nodeType === 1 ? testoDi(n) : n.nodeValue);
      if (t) return t;
      if (n.nodeType === 1 && tipoDi(n)) return '';
    }
    return testoDi(e.closest('td')?.previousElementSibling ?? { textContent: '' });
  }

  function assoluto(indirizzo, e) {
    try { return new URL(indirizzo, e.ownerDocument.baseURI).href; } catch { return null; }
  }

  /** Dove porta: il collegamento, o il modulo che il pulsante manda. */
  function destinazione(e, invio) {
    const collegamento = e.closest('a[href]');
    if (collegamento) {
      const indirizzo = assoluto(collegamento.getAttribute('href'), e);
      return indirizzo && !indirizzo.toLowerCase().startsWith('javascript:') ? indirizzo : null;
    }
    const manda = invio || (e.tagName === 'BUTTON' && e.type === 'submit') || (e.tagName === 'INPUT' && ['submit', 'image'].includes(e.type));
    if (!manda || !e.form) return null;
    return assoluto((!invio && e.getAttribute('formaction')) || e.form.getAttribute('action') || e.ownerDocument.URL, e);
  }

  function pulsanteDiInvio(modulo) {
    return [...modulo.elements].find(c => !c.disabled && ((c.tagName === 'BUTTON' && c.type === 'submit')
      || (c.tagName === 'INPUT' && ['submit', 'image'].includes(c.type)))) ?? null;
  }

  function valoreDi(e) {
    if (e.tagName === 'SELECT') return corto([...e.selectedOptions].map(o => o.text).join(', '));
    if (e.tagName === 'INPUT' && (e.type === 'checkbox' || e.type === 'radio')) return e.checked ? 'sì' : 'no';
    if (e.isContentEditable) return corto(testoDi(e));
    if (scrivibile(e)) return corto(e.value);
    const acceso = e.getAttribute('aria-checked') ?? e.getAttribute('aria-selected') ?? e.getAttribute('aria-pressed');
    return acceso === 'true' ? 'sì' : acceso === 'false' && ['spunta', 'scelta'].includes(tipoDi(e)) ? 'no' : '';
  }

  function descrivi(e) {
    const nomi = nomiDi(e);
    const modulo = e.form;
    const invio = modulo && pulsanteDiInvio(modulo);
    return {
      kind: tipoDi(e),
      name: corto(nomi[0]),
      names: nomi.join(' / '),
      destination: destinazione(e, false),
      // Che cosa succede premendo Invio qui: il pulsante del modulo e dove lo manda.
      enterNames: invio ? nomiDi(invio).join(' / ') : null,
      enterDestination: modulo ? (invio && destinazione(invio, false)) || destinazione(e, true) : null,
      search: e.type === 'search' || ruolo(e) === 'searchbox' || !!e.closest('search,[role=search]'),
    };
  }

  // ---------------------------------------------------------------- guardare

  function guarda() {
    const righe = [];
    const controlli = [];
    let riga = '';
    stato.elementi.clear();

    const aCapo = () => {
      const pulita = riga.replace(/\s+/g, ' ').trim().replace(/^(\| ?)+|( ?\|)+$/g, '').trim();
      if (pulita && pulita !== '-' && righe.length < MAX_RIGHE) righe.push(pulita);
      riga = '';
    };

    function numera(e) {
      let n = stato.numeri.get(e);
      if (!n) stato.numeri.set(e, n = ++stato.ultimo);
      stato.elementi.set(n, new WeakRef(e));
      return n;
    }

    function controllo(e, tipo) {
      const cosa = descrivi(e);
      const spento = e.disabled || e.getAttribute('aria-disabled') === 'true' || (scrivibile(e) && e.readOnly);
      const perche = riservata(e);
      const n = spento || perche ? 0 : numera(e);
      let testo = n ? `[${n}] ${tipo}` : tipo;
      testo += cosa.name ? ` «${cosa.name}»` : ` senza nome${e.id ? ' (' + corto(e.id, 30) + ')' : ''}`;
      const valore = perche ? '' : valoreDi(e);
      if (valore) testo += ['spunta', 'scelta'].includes(tipo) ? (valore === 'sì' ? ' [x]' : ' [ ]') : `: ${valore}`;
      if (e.tagName === 'SELECT') {
        const scelte = [...e.options].map(o => corto(o.text, 40)).filter(Boolean);
        testo += ` (scelte: ${scelte.slice(0, MAX_SCELTE).join('; ')}${scelte.length > MAX_SCELTE ? `; … ${scelte.length} in tutto` : ''})`;
      }
      if (perche) testo += ` (${perche})`; else if (spento) testo += ' (spento)';
      riga += ' ' + testo + ' ';
      if (n) controlli.push({ id: n, ...cosa });
    }

    function nodo(n, inEtichetta) {
      if (n.nodeType === 3) {
        if (!inEtichetta && stile(n.parentElement ?? n.getRootNode().host)?.visibility === 'visible') riga += n.nodeValue;
        return;
      }
      if (n.nodeType !== 1 || SALTA.has(n.tagName.toUpperCase()) || !visibile(n)) return;
      if (n.tagName === 'BR' || n.tagName === 'HR') { aCapo(); return; }
      if (n.tagName === 'IFRAME' || n.tagName === 'FRAME') { riquadro(n); return; }
      if (n.tagName === 'IMG') { if (n.alt) riga += ` (immagine: ${corto(n.alt)}) `; return; }

      const s = stile(n);
      const cella = s.display === 'table-cell';
      const blocco = !cella && !/^(inline|contents|ruby)/.test(s.display);
      if (blocco) aCapo();
      const tipo = s.visibility === 'visible' || s.display === 'contents' ? tipoDi(n) : null;
      if (tipo) {
        controllo(n, tipo);
        // Una riga o un riquadro da premere può contenere altri controlli.
        if (['elemento', 'voce', 'scheda'].includes(tipo)) {
          for (const dentro of n.querySelectorAll('a[href],button,input,select,textarea')) if (visibile(dentro) && tipoDi(dentro)) controllo(dentro, tipoDi(dentro));
        }
      } else {
        if (/^H[1-6]$/.test(n.tagName)) riga += '# ';
        if (n.tagName === 'LI') riga += '- ';
        figli(n, inEtichetta || (n.tagName === 'LABEL' && !!n.control && n.control.type !== 'hidden' && visibile(n.control)));
      }
      if (cella) riga += ' | ';
      if (blocco) aCapo();
    }

    function figli(e, inEtichetta) {
      if (e.tagName === 'SLOT') {
        const messi = e.assignedNodes({ flatten: true });
        for (const n of messi.length ? messi : e.childNodes) nodo(n, inEtichetta);
        return;
      }
      for (const n of (e.shadowRoot ?? e).childNodes) nodo(n, inEtichetta);
    }

    function riquadro(e) {
      aCapo();
      let dentro = null;
      try { dentro = e.contentDocument; } catch { /* altro sito */ }
      if (dentro?.body) {
        osserva(dentro);
        figli(dentro.body, false);
        for (const f of dentro.querySelectorAll('frameset frame')) riquadro(f);
      } else {
        const sito = e.src ? new URL(e.src, document.baseURI).host : '';
        if (sito && e.clientWidth > 50 && e.clientHeight > 50) righe.push(`(riquadro di ${sito}: da qui non si legge)`);
      }
      aCapo();
    }

    // Una finestra in primo piano copre il resto: si mostra quella, come la vede chi guarda.
    const finestra = [...document.querySelectorAll('dialog[open],[aria-modal=true]')].filter(visibile).at(-1);
    if (finestra) { righe.push('Finestra in primo piano:'); figli(finestra, false); }
    else if (document.body?.tagName === 'FRAMESET') for (const f of document.querySelectorAll('frame')) riquadro(f);
    else if (document.body) figli(document.body, false);
    aCapo();
    return { url: location.href, host: location.hostname, title: document.title, type: document.contentType, lines: righe, items: controlli };
  }

  function osserva(documento) {
    if (documento[CHIAVE]) return;
    Object.defineProperty(documento, CHIAVE, { value: true });
    new MutationObserver(() => { stato.cambiata = performance.now(); })
      .observe(documento, { childList: true, subtree: true, attributes: true, characterData: true });
  }

  // ---------------------------------------------------------------- agire

  function agisci() {
    const e = stato.elementi.get(comando.id)?.deref();
    // Si agisce solo su quello che era scritto nella richiesta: stesso sito, stesso controllo, stessa destinazione.
    if (location.hostname !== comando.host || !e?.isConnected || !visibile(e)) return { error: 'changed' };
    const adesso = descrivi(e);
    if (['kind', 'names', 'destination', 'enterNames', 'enterDestination'].some(k => (adesso[k] ?? null) !== (comando.expected[k] ?? null))) return { error: 'changed' };
    if (e.disabled || riservata(e)) return { error: 'disabled' };

    e.scrollIntoView({ block: 'center', inline: 'nearest', behavior: 'instant' });
    const sopra = copertoDa(e);
    if (sopra) return { error: 'covered', by: corto(testoDi(sopra), 120) };
    switch (comando.action) {
      case 'type': return e.tagName === 'SELECT' ? scegli(e) : scrivi(e);   // in un elenco si sceglie
      case 'select': return scegli(e);
      case 'enter': return invio(e);
      default: return premi(e);
    }
  }

  /** La finestra che sta davanti al controllo, se c'è: chi guarda non potrebbe premerlo. */
  function copertoDa(e) {
    const r = e.getBoundingClientRect();
    const davanti = e.getRootNode().elementFromPoint?.(r.left + r.width / 2, r.top + r.height / 2);
    if (!davanti || davanti.contains(e) || e.contains(davanti)) return null;
    for (let d = davanti; d; d = d.parentElement) {
      if (d.contains(e)) return null;
      if (d.matches('dialog,[role=dialog],[role=alertdialog],[aria-modal=true]') || stile(d)?.position === 'fixed') return d;
    }
    return null;
  }

  function premi(e) {
    const r = e.getBoundingClientRect();
    const dove = { bubbles: true, cancelable: true, composed: true, view: e.ownerDocument.defaultView, button: 0, clientX: r.left + r.width / 2, clientY: r.top + r.height / 2 };
    // I menu di molti portali reagiscono alla pressione, non al clic.
    for (const [tipo, giu] of [['pointerdown', 1], ['mousedown', 1], ['pointerup', 0], ['mouseup', 0]]) {
      const Evento = tipo.startsWith('pointer') ? dove.view.PointerEvent : dove.view.MouseEvent;
      e.dispatchEvent(new Evento(tipo, { ...dove, buttons: giu, detail: 1, pointerType: 'mouse', isPrimary: true, pointerId: 1 }));
      if (tipo === 'mousedown') e.focus?.({ preventScroll: true });
    }
    e.click();
    return { done: true };
  }

  function scrivi(e) {
    if (!scrivibile(e) || e.readOnly) return { error: 'notext' };
    let testo = comando.text;
    const prima = corto(e.isContentEditable ? testoDi(e) : e.value, 200);
    e.focus({ preventScroll: true });
    if (e.isContentEditable) {
      const d = e.ownerDocument;
      d.getSelection().selectAllChildren(e);
      if (testo) d.execCommand('insertText', false, testo); else d.execCommand('delete');
      return { done: true, value: corto(testoDi(e), 200), before: prima };
    }
    // Le caselle di data vogliono anno-mese-giorno; il medico e il modello scrivono giorno/mese/anno.
    const data = e.type === 'date' && /^(\d{1,2})[\/.-](\d{1,2})[\/.-](\d{4})$/.exec(testo.trim());
    if (data) testo = `${data[3]}-${data[2].padStart(2, '0')}-${data[1].padStart(2, '0')}`;
    if (e.maxLength > 0 && testo.length > e.maxLength) return { error: 'toolong', max: e.maxLength };
    const vista = e.ownerDocument.defaultView;
    const classe = e.tagName === 'TEXTAREA' ? vista.HTMLTextAreaElement : vista.HTMLInputElement;
    // Il valore passa dalla proprietà originale: le pagine fatte con React e simili si accorgono solo così.
    Object.getOwnPropertyDescriptor(classe.prototype, 'value').set.call(e, testo);
    e.dispatchEvent(new vista.InputEvent('input', { bubbles: true, composed: true, inputType: 'insertText', data: testo }));
    e.dispatchEvent(new vista.KeyboardEvent('keyup', { bubbles: true, composed: true, key: testo.at(-1) ?? 'Backspace' }));
    e.dispatchEvent(new vista.Event('change', { bubbles: true }));
    return { done: true, value: corto(e.value, 200), same: e.value === testo, before: prima };
  }

  function scegli(e) {
    if (e.tagName !== 'SELECT') return { error: 'noselect' };
    const semplice = t => pulisci(t).normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
    const voluta = semplice(comando.text);
    const scelte = [...e.options].filter(o => !o.disabled);
    const uguali = scelte.filter(o => semplice(o.text) === voluta || semplice(o.value) === voluta);
    const simili = uguali.length ? uguali : scelte.filter(o => voluta && semplice(o.text).includes(voluta));
    if (simili.length !== 1) return { error: 'nochoice', choices: scelte.map(o => corto(o.text, 60)).filter(Boolean).slice(0, 60) };
    const vista = e.ownerDocument.defaultView;
    e.focus({ preventScroll: true });
    if (e.multiple) simili[0].selected = true; else e.value = simili[0].value, simili[0].selected = true;
    e.dispatchEvent(new vista.Event('input', { bubbles: true, composed: true }));
    e.dispatchEvent(new vista.Event('change', { bubbles: true }));
    return { done: true, value: corto(simili[0].text), selected: true };
  }

  function invio(e) {
    const vista = e.ownerDocument.defaultView;
    const tasto = { bubbles: true, cancelable: true, composed: true, key: 'Enter', code: 'Enter', keyCode: 13, which: 13 };
    e.focus({ preventScroll: true });
    const libero = e.dispatchEvent(new vista.KeyboardEvent('keydown', tasto)) && e.dispatchEvent(new vista.KeyboardEvent('keypress', tasto));
    // Se la pagina non ha già fatto da sé, Invio manda il modulo, come da tastiera.
    if (libero && e.form && e.tagName === 'INPUT') e.form.requestSubmit(pulsanteDiInvio(e.form));
    e.dispatchEvent(new vista.KeyboardEvent('keyup', tasto));
    return { done: true };
  }
})
