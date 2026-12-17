// La prova della finestra con un browser vero: dall'elenco dei documenti alla scrittura guidata.
//
//     node pacchetto/prove/finestra_e2e.js [cartella per le fotografie]
//
// Serve Node con Playwright e Chromium. Non serve il modello né Windows: accende
// finestra_di_prova.py (modello e tastiera finti) e ne "preme" i tasti. Esce con 1 se una
// prova fallisce.
const { chromium } = require('playwright');
const { spawn } = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');

const foto = process.argv[2];
let falliti = 0;
function prova(nome, vero, dettaglio) {
  if (!vero) falliti++;
  console.log((vero ? '  ok   ' : '  NO   ') + nome + (!vero && dettaglio !== undefined ? `  [${dettaglio}]` : ''));
}

(async () => {
  const finta = spawn('python3', [path.join(__dirname, 'finestra_di_prova.py'), '--porta', '8031'], { stdio: ['pipe', 'pipe', 'inherit'] });
  let uscita = '';
  finta.stdout.on('data', (d) => { uscita += d; });
  const aspettaUscita = async (cosa, da) => {
    for (let i = 0; i < 200; i++) {
      if (cosa.test(uscita.slice(da))) return uscita.slice(da);
      await new Promise((r) => setTimeout(r, 50));
    }
    throw new Error(`la finestra di prova non ha risposto: ${uscita.slice(da)}`);
  };
  const tasto = async (comando) => {   // un tasto premuto "nel gestionale"
    const da = uscita.length;
    finta.stdin.write(comando + '\n');
    return /^[vsz]$/.test(comando) ? aspettaUscita(/battuto:.*\n/, da) : new Promise((r) => setTimeout(r, 100));
  };
  const indirizzo = (await aspettaUscita(/http:\S+/, 0)).match(/http:\S+/)[0];
  const origine = new URL(indirizzo).origin + '/';   // la porta può non essere quella chiesta, se è occupata

  const browser = await chromium.launch();
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: foto ? 2 : 1 });
  await ctx.grantPermissions(['clipboard-read', 'clipboard-write']);
  const page = await ctx.newPage();
  const errori = [], fuori = [];
  page.on('pageerror', (e) => errori.push(e.message));
  page.on('console', (m) => { if (m.type() === 'error' && !/ERR_ABORTED|Failed to load resource/.test(m.text())) errori.push(m.text()); });
  page.on('request', (r) => { if (!r.url().startsWith(origine)) fuori.push(r.url()); });
  const scatta = async (nome) => { if (foto) await page.screenshot({ path: path.join(foto, nome + '.png') }); };
  const appunti = () => page.evaluate(() => navigator.clipboard.readText());
  const testo = (selettore) => page.locator(selettore).first().innerText();
  const voce = (chi) => page.locator('.voce', { hasText: chi });

  console.log('Ingresso ed elenco');
  await page.goto(indirizzo);
  prova("il gettone sparisce dall'indirizzo", page.url() === origine, page.url());
  await page.waitForFunction(() => document.querySelectorAll('.voce .stato.pronta').length === 3, null, { timeout: 20000 });
  prova('tre documenti pronti, con il nome del paziente', await voce('ROSSI MARIO').count() === 1 && await voce('BIANCHI GIUSEPPE').count() === 1);
  prova('la lettera con gli errori è segnata nell\'elenco', /3 da controllare/.test(await voce('VERDI ANNA').innerText()), await voce('VERDI ANNA').innerText());

  console.log('La scheda');
  await voce('VERDI ANNA').click();
  await page.waitForSelector('#esami tr');
  prova('il paziente in testa', (await testo('.paziente h2')) === 'VERDI ANNA' && /nata il 14\/02\/1943/.test(await testo('.anagrafe')));
  prova('il codice fiscale', /VRDNNA43B54X000O/.test(await testo('.anagrafe')));
  prova('un esame da controllare e uno non trovato', await page.locator('#esami .segno.dubbio').count() === 1 && await page.locator('#esami .segno.no').count() === 1);
  prova('le righe dubbie non sono scelte', await page.locator('#esami input[type=checkbox]:checked').count() === 4);
  prova('la diagnosi inventata è segnata', await page.locator('.frasi li', { hasText: 'Broncopneumopatia' }).locator('.segno.no').count() === 1);
  prova('il farmaco sospeso è segnato', /SOSPESA/.test(await page.locator('.frasi li', { hasText: 'Metformina' }).innerText()));
  prova('nessun "null" sulla pagina', !/\bnull\b|\bundefined\b/.test(await testo('#scheda')));
  await page.locator('#esami tr', { hasText: 'creatinina' }).hover();
  prova('passando su un esame si evidenzia la sua riga nel testo', /creatinina 1,62/.test(await testo('.riga.evidenza')));
  await scatta('1-scheda');

  console.log('Copiare');
  await page.locator('#esami tr', { hasText: 'creatinina' }).getByRole('button', { name: 'Copia' }).click();
  prova('Copia mette il risultato negli appunti', (await appunti()) === '1,62', await appunti());
  await page.getByRole('button', { name: 'Copia gli esami scelti' }).click();
  prova('Copia gli esami scelti: una riga per esame', (await appunti()) === 'Esami del 28/10/2026\npeso: 68 kg\npressione arteriosa: 118/70 mmHg\ncreatinina: 1,62 mg/dL\npotassio: 4,4 mmol/L', JSON.stringify(await appunti()));
  await page.locator('.blocco', { hasText: 'Terapie' }).getByRole('button', { name: 'Copia tutte' }).click();
  prova('Copia tutte le terapie, con la sospesa marcata', /Furosemide 25 mg: 2 compresse ore 8, 1 compressa ore 14\n[\s\S]*Metformina: SOSPESA per riduzione della funzione renale \[SOSPESA\]$/.test(await appunti()), JSON.stringify(await appunti()));

  console.log('Correggere e scrivere');
  const inizia = page.locator('#inizia');
  prova('senza il controllo del paziente non si inizia', await inizia.isDisabled());
  await page.locator('#controllato').check();
  await page.waitForFunction(() => !document.querySelector('#inizia').disabled);
  prova('con il controllo, quattro esami da scrivere', /4 esami/.test(await inizia.innerText()), await inizia.innerText());
  const emoglobina = page.locator('#esami tr', { hasText: 'emoglobina' });
  await emoglobina.locator('input[type=text]').fill('11,8');
  await emoglobina.locator('input[type=text]').blur();
  await emoglobina.locator('.segno.mano').waitFor();
  prova('un valore corretto a mano resta segnato, con quello letto', /letto: 4,4/.test(await emoglobina.innerText()));
  await emoglobina.locator('input[type=checkbox]').check();
  await page.waitForFunction(() => /5 esami/.test(document.querySelector('#inizia').textContent));
  await page.locator('#battitura').selectOption('{risultato}{TAB}');
  await inizia.click();
  await page.waitForSelector('#prossimo-valore');
  prova('il prossimo valore in grande', /1 di 5 · peso/.test(await testo('.prossimo')) && (await testo('#prossimo-valore')) === '68 [Tab]', await testo('.prossimo'));
  let battuto = await tasto('v');
  prova('il tasto batte il valore e il Tab', /battuto: 68 <TAB>/.test(battuto), battuto);
  await page.waitForFunction(() => document.querySelector('#esami tr.scritta'));
  prova('la riga scritta è segnata e si passa alla successiva', /2 di 5 · pressione arteriosa/.test(await testo('.prossimo')) && await page.locator('#esami tr.prossima', { hasText: 'pressione' }).count() === 1);
  prova('dice in quale programma scrive e che il titolo ha il nome', /Scrive in millewin\.exe\. Il titolo della finestra contiene il nome del paziente/.test(await testo('#dove-scrive')), await testo('#dove-scrive'));
  await scatta('2-scrittura');
  await tasto('p chrome.exe');
  battuto = await tasto('v');
  await page.waitForFunction(() => /chrome\.exe/.test(document.querySelector('#messaggio').textContent));
  prova('in un altro programma non scrive, e lo dice', /battuto: \(niente\)/.test(battuto) && /messaggio no/.test(await page.locator('#messaggio').getAttribute('class')), battuto);
  await tasto('p millewin.exe');
  await tasto('s');
  await page.waitForFunction(() => /3 di 5/.test(document.querySelector('.prossimo').textContent));
  prova('Salta passa alla voce dopo senza scrivere', /creatinina/.test(await testo('.prossimo')));
  await tasto('t Millewin - ROSSI MARIO 03/05/1950');
  await tasto('v');
  await page.waitForFunction(() => /ATTENZIONE/.test(document.querySelector('#dove-scrive').textContent));
  prova('se il titolo della finestra è di un altro paziente, avvisa', true);
  await page.setViewportSize({ width: 720, height: 900 });
  await page.waitForTimeout(300);
  prova('in una finestra stretta la tabella non esce dallo schermo', await page.evaluate(() => document.querySelector('#esami').closest('table').getBoundingClientRect().right <= window.innerWidth + 1));
  prova('e il prossimo valore resta in vista', await page.locator('.scrittura').isVisible() && await page.evaluate(() => { const r = document.querySelector('.scrittura').getBoundingClientRect(); return r.bottom <= window.innerHeight + 1 && r.top >= 0; }));
  await scatta('3-stretta');
  await page.setViewportSize({ width: 1440, height: 900 });
  await page.getByRole('button', { name: 'Ferma' }).click();
  await page.waitForSelector('#inizia');
  prova('Ferma torna alla scheda', await page.locator('#inizia').isVisible());

  console.log('Aggiungere un documento, un documento ostile, e Fatto');
  const ostile = path.join(os.tmpdir(), `medagent-ostile-${process.pid}.txt`);
  fs.writeFileSync(ostile, 'Paziente: <img src=x onerror="window.rotto=1"> ROSSI <script>window.rotto=1</script>\nNato il: 03/05/1950\nGlicemia 138 mg/dL\n');
  await page.locator('#file').setInputFiles(ostile);
  await page.waitForFunction((nome) => [...document.querySelectorAll('.voce')].some((v) => v.textContent.includes(nome) && v.querySelector('.stato.pronta')), path.basename(ostile), { timeout: 20000 });
  fs.unlinkSync(ostile);   // solo ora: il browser legge il file quando lo manda
  await voce(path.basename(ostile)).click();
  await page.waitForSelector('#testo');
  await page.waitForTimeout(300);
  prova('il testo di un documento resta testo: niente viene eseguito', await page.evaluate(() => window.rotto === undefined && !document.querySelector('#scheda img, #documento img, #scheda script')));
  prova('e si legge così com\'è', /<img src=x onerror=/.test(await testo('#testo')));
  await page.getByRole('button', { name: 'Fatto: cancella scheda e documento' }).click();
  prova('Fatto chiede conferma', await page.locator('#conferma').isVisible() && /Non si può annullare/.test(await testo('#conferma-testo')));
  await page.locator('#conferma-si').click();
  await page.waitForFunction((nome) => ![...document.querySelectorAll('.voce')].some((v) => v.textContent.includes(nome)), path.basename(ostile));
  prova('e toglie il documento dall\'elenco', await page.locator('.voce').count() === 3);

  console.log('Il documento accanto');
  await voce('ROSSI MARIO').click();
  await page.waitForSelector('#documento iframe');
  prova('di un PDF si vede l\'originale', /\/api\/documento\/[0-9a-f]{12}/.test(await page.locator('#documento iframe').getAttribute('src')));
  await page.getByRole('tab', { name: 'Testo letto' }).click();
  prova('e il testo letto', /REFERTO DI LABORATORIO/.test(await testo('#testo')));
  await scatta('4-esami');

  prova('nessuna richiesta fuori da questo PC', fuori.length === 0, fuori.join(' '));
  prova('nessun errore nella pagina', errori.length === 0, errori.join(' | '));
  await browser.close();
  finta.stdin.write('q\n');
  console.log(falliti ? `\n${falliti} prove fallite.` : '\nTutte le prove riuscite.');
  process.exit(falliti ? 1 : 0);
})().catch((e) => { console.log('FALLITO:', e.message); process.exit(1); });
