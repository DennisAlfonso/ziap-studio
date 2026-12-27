// RP.6: scenario completo di Risonanza Psichica nel vero ZIAP Studio (WebView2 + C#) e nel vero gioco (NW.js).
// Lavora solo su una copia usa e getta del progetto, sotto una cartella «.codex-temp», con la mappa di prova 902
// (porte 4 e 6, nessun terminale). Compilare prima con -p:ZiapUiSmokeTest=true.
//   node tools/qa-psychic-resonance.mjs <ZiapStudio.exe> <copia-del-progetto> <nw.exe> <cartella-risultati>
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import assert from 'node:assert/strict';
import {spawn, execFileSync} from 'node:child_process';
import {createRequire} from 'node:module';

const [studioExe, project, nwExe, output] = process.argv.slice(2).map(p => path.resolve(p));
assert(project.includes(`${path.sep}.codex-temp${path.sep}`), 'Serve un progetto isolato.');
const require = createRequire(path.join(project, 'js', 'x.js'));
const Core = require('./plugins/zenkaiDevPlugins/FHD_PsychicResonanceCore.js');

const MAP = 902, wait = ms => new Promise(r => setTimeout(r, ms));
fs.mkdirSync(output, {recursive: true});
const report = {steps: [], exceptions: []};
const step = text => { report.steps.push(text); console.log('· ' + text); };
const read = name => fs.readFileSync(path.join(project, name), 'utf8');
const json = name => JSON.parse(read(name).replace(/^\uFEFF/, ''));

function hashes() {
    const out = {};
    const walk = folder => {
        for (const entry of fs.readdirSync(path.join(project, folder), {withFileTypes: true})) {
            const name = folder ? `${folder}/${entry.name}` : entry.name;
            if (entry.isDirectory()) { if (!['img', 'audio', 'effects', 'save', 'fonts'].includes(name)) walk(name); }
            else out[name] = crypto.createHash('sha256').update(fs.readFileSync(path.join(project, name))).digest('hex');
        }
    };
    walk('');
    return out;
}

async function connect(port, accept) {
    let target;
    for (let i = 0; i < 300 && !target; i++) {
        target = await fetch(`http://127.0.0.1:${port}/json`).then(r => r.json()).then(rows => rows.find(r => r.type === 'page' && accept(r.url))).catch(() => null);
        if (!target) await wait(200);
    }
    assert(target, 'Pagina non disponibile sulla porta ' + port);
    const socket = new WebSocket(target.webSocketDebuggerUrl);
    await new Promise((resolve, reject) => { socket.onopen = resolve; socket.onerror = reject; });
    const pending = new Map();
    let serial = 0;
    socket.onmessage = event => {
        const m = JSON.parse(event.data), entry = pending.get(m.id);
        if (entry) { pending.delete(m.id); m.error ? entry.reject(Error(JSON.stringify(m.error))) : entry.resolve(m.result); }
        else if (m.method === 'Runtime.exceptionThrown') report.exceptions.push(m.params.exceptionDetails.exception?.description || m.params.exceptionDetails.text);
    };
    const send = (method, params = {}) => new Promise((resolve, reject) => { const id = ++serial; pending.set(id, {resolve, reject}); socket.send(JSON.stringify({id, method, params})); });
    const evaluate = async expression => {
        const r = await send('Runtime.evaluate', {expression, awaitPromise: true, returnByValue: true});
        if (r.exceptionDetails) throw Error(r.exceptionDetails.exception?.description || JSON.stringify(r.exceptionDetails));
        return r.result.value;
    };
    const until = async (expression, label, tries = 400) => {
        for (let i = 0; i < tries; i++) { if (await evaluate(`!!(${expression})`).catch(() => false)) return; await wait(50); }
        throw Error('Timeout: ' + (label || expression));
    };
    const shot = async name => { await wait(300); const image = await send('Page.captureScreenshot', {format: 'png'}); fs.writeFileSync(path.join(output, name + '.png'), Buffer.from(image.data, 'base64')); };
    await send('Runtime.enable'); await send('Page.enable');
    return {send, evaluate, until, shot, close: () => socket.close()};
}

// --- Studio -----------------------------------------------------------------
let studio = null, page = null;
async function openStudio() {
    fs.rmSync(path.join(path.dirname(project), 'stop'), {force: true});
    studio = spawn(studioExe, ['--psychic-smoke'], {stdio: 'ignore', env: {...process.env, ZIAP_MAP_DRAWING_TEST_PROJECT: project,
        ZIAP_PSYCHIC_TEST_MAP: String(MAP), WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: '--remote-debugging-port=9378',
        WEBVIEW2_USER_DATA_FOLDER: path.join(output, 'webview')}});
    page = await connect(9378, url => url.includes('index.html'));
    await page.until("window.ZiapMapDrawingEditor?.state.model&&!ZiapMapDrawingEditor.state.loading&&!ZiapMapDrawingEditor.state.paletteLoading", 'editor', 1200);
    await page.evaluate("window.__sent=[];window.chrome.webview.addEventListener('message',e=>window.__sent.push(e.data));1");
    await click('[data-material-view="events"]');
    await page.until("ZiapMapDrawingEditor.prefabs.state.psychic&&document.getElementById('prefab-psychic-card')", 'scheda Eventi');
}
async function closeStudio() {
    fs.writeFileSync(path.join(path.dirname(project), 'stop'), '');
    await new Promise(resolve => { studio.once('exit', resolve); setTimeout(() => { studio.kill(); resolve(); }, 8000); });
    page.close();
}
const q = selector => `document.querySelector(${JSON.stringify(selector)})`;
const click = async selector => {
    await page.until(`${q(selector)}&&!${q(selector)}.disabled`, 'pulsante ' + selector);
    await page.evaluate(`${q(selector)}.click();1`);
};
const choose = async (selector, value) => {
    await page.until(`${q(selector)}&&!${q(selector)}.disabled`, 'campo ' + selector);
    await page.evaluate(`(()=>{const s=${q(selector)};s.value=${JSON.stringify(String(value))};s.dispatchEvent(new Event(s.tagName==='SELECT'?'change':'input',{bubbles:true}));return 1})()`);
};
// La scheda apre e chiude la scelta del rompicapo.
const chooser = async () => { if (await page.evaluate("document.getElementById('prefab-chooser').hidden")) await click('#prefab-psychic-card'); };
// Pulsante dell'editor per il testo che mostra.
const press = async (text, scope = '#psychic-dialog') => {
    const find = `[...document.querySelectorAll('${scope} button')].find(b=>b.textContent.trim()===${JSON.stringify(text)}&&!b.disabled)`;
    await page.until(find, 'pulsante «' + text + '»');
    await page.evaluate(`${find}.click();1`);
};
// Controllo di un anello dell'editor: etichetta che comincia per…
const ring = (index, label, value) => page.evaluate(`(()=>{const l=[...document.querySelectorAll('#psychic-dialog fieldset')[${index}].querySelectorAll('label')].find(l=>l.firstChild.textContent.startsWith(${JSON.stringify(label)}));const s=l.querySelector('select');s.value=${JSON.stringify(String(value))};s.dispatchEvent(new Event('change'));return 1})()`);
const idle = () => page.until("!ZiapMapDrawingEditor.state.pending", 'modifica completata');
const placed = count => page.until(`!ZiapMapDrawingEditor.state.pending&&ZiapMapDrawingEditor.prefabs.state.items.filter(i=>i.kind==='psychic').length===${count}`, 'terminale posato');
const items = () => page.evaluate("ZiapMapDrawingEditor.prefabs.state.items.filter(i=>i.kind==='psychic')");
const screen = (x, y) => page.evaluate(`(()=>{const c=ZiapMapDrawingEditor.state.camera,r=document.getElementById('stage').getBoundingClientRect();return{x:r.left+((${x}+.5)*48-c.x)*c.zoom,y:r.top+((${y}+.5)*48-c.y)*c.zoom}})()`);
const mouse = (type, point, extra = {}) => page.send('Input.dispatchMouseEvent', {type, x: point.x, y: point.y, button: 'left', buttons: type === 'mouseReleased' ? 0 : 1, clickCount: 1, ...extra});
const tap = async (x, y) => { const p = await screen(x, y); await mouse('mousePressed', p); await mouse('mouseReleased', p); };
const drag = async (from, to) => { const a = await screen(...from), b = await screen(...to); await mouse('mousePressed', a); await mouse('mouseMoved', b); await mouse('mouseReleased', b); };
const verdict = text => page.until(`document.getElementById('psy-verdict')?.textContent.includes(${JSON.stringify(text)})`, 'esito ' + text);
const events = () => json(`data/Map${MAP}.json`).events;

// --- Gioco ------------------------------------------------------------------
const killGames = () => execFileSync('powershell', ['-NoProfile', '-Command',
    `Get-CimInstance Win32_Process -Filter "Name='nw.exe'" | Where-Object { $_.CommandLine -like '*${path.dirname(project).replace(/'/g, "''")}*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }`]);
/** Riapre la sessione che Studio ha appena preparato in un NW.js con il debug remoto. */
async function game(folder, port) {
    const session = path.join(output, `session-${port}.json`);
    fs.copyFileSync(path.join(folder, 'session.json'), session);
    await wait(500);
    killGames();
    const child = spawn(nwExe, [project, 'test', `--remote-debugging-port=${port}`, `--user-data-dir=${path.join(output, 'nw-' + port)}`,
        '--disable-background-timer-throttling', '--disable-renderer-backgrounding', '--disable-backgrounding-occluded-windows',
        '--disable-features=CalculateNativeWinOcclusion', '--host-resolver-rules=MAP * ~NOTFOUND , EXCLUDE localhost'],
    {cwd: project, stdio: 'ignore', env: {...process.env, ZIAP_ARENA_PLAYTEST: session}});
    const g = await connect(port, url => !url.startsWith('devtools'));
    await g.send('Emulation.setFocusEmulationEnabled', {enabled: true});
    await g.until("window.SceneManager&&SceneManager._scene&&window.$gameMap&&$gameMap&&$gameMap.mapId()===" + MAP, 'mappa del gioco', 2400);
    g.frames = n => g.evaluate(`new Promise(r=>{const end=Graphics.frameCount+${n};const t=()=>Graphics.frameCount>=end?r(true):setTimeout(t,8);t()})`);
    g.key = async (code, key, vk) => {
        const e = {code, key, windowsVirtualKeyCode: vk, nativeVirtualKeyCode: vk};
        await g.send('Input.dispatchKeyEvent', {type: 'rawKeyDown', ...e}); await g.frames(4);
        await g.send('Input.dispatchKeyEvent', {type: 'keyUp', ...e}); await g.frames(4);
    };
    g.scene = () => g.evaluate("SceneManager._scene.constructor.name");
    g.armed = () => g.until("SceneManager._scene.constructor.name==='Scene_FHDPsychicResonance'&&SceneManager._scene._armed", 'rompicapo', 1200);
    g.onMap = () => g.until("SceneManager._scene.constructor.name==='Scene_Map'&&SceneManager._scene.isActive()&&!SceneManager.isSceneChanging()&&!$gamePlayer.isTransferring()", 'mappa', 1200);
    g.stop = async () => { g.close(); child.kill(); await wait(1200); killGames(); };
    await g.onMap(); await g.frames(60);
    return g;
}
/** La scena vera, risolta con la tastiera: prima un anello si sceglie, poi si ruota. */
async function solve(g) {
    const data = await g.evaluate("(()=>{const s=SceneManager._scene;return{puzzle:s._puzzle.id,phases:s._session.phases(),selected:s._selected,definition:FHD.PsychicResonance.database().puzzles.find(p=>p.id===s._puzzle.id),sectors:FHD.PsychicResonance.database().sectors}})()");
    const puzzle = Core.compile(data.definition, data.sectors);
    // Ricerca in ampiezza sul core del gioco, dalle fasi correnti.
    const seen = new Map([[data.phases.join(), []]]);
    let queue = [data.phases], moves = null;
    while (queue.length && !moves) {
        const next = [];
        for (const phases of queue) for (let r = 0; r < phases.length; r++) for (const direction of [1, -1]) {
            const result = Core.apply(puzzle, phases, r, direction), key = result.join();
            if (seen.has(key)) continue;
            const path_ = [...seen.get(phases.join()), {ring: r, direction}];
            seen.set(key, path_); next.push(result);
            if (result.every((p, i) => p === puzzle.target[i])) moves = path_;
        }
        queue = next;
    }
    assert(moves, 'soluzione non trovata');
    let selected = data.selected;
    for (const move of moves) {
        await g.until("SceneManager._scene._anim===null", 'animazione');
        while (selected !== move.ring) { if (selected < move.ring) { await g.key('ArrowDown', 'ArrowDown', 40); selected++; } else { await g.key('ArrowUp', 'ArrowUp', 38); selected--; } }
        if (move.direction > 0) await g.key('ArrowRight', 'ArrowRight', 39); else await g.key('ArrowLeft', 'ArrowLeft', 37);
    }
    await g.until("SceneManager._scene._modal&&SceneManager._scene._modal.kind==='result'", 'esito');
}
// «Prova da qui» dalla pagina: restituisce la cartella della sessione.
async function playHere(x, y, direction, tuner) {
    const count = await page.evaluate('__sent.length');
    await click('#map-playtest');
    await page.until("document.querySelector('#mpt-launch')&&!document.querySelector('#mpt-launch').disabled", 'dialogo di prova');
    await page.evaluate(`(()=>{const set=(id,v)=>document.getElementById(id).value=v;set('mpt-x',${x});set('mpt-y',${y});set('mpt-direction',${direction});document.getElementById('mpt-tuner').checked=${tuner};return 1})()`);
    await click('#mpt-launch');
    await page.until(`__sent.slice(${count}).some(m=>m.type==='mapPlaytest'&&(m.folder||m.error))`, 'avvio della prova', 1200);
    const answer = await page.evaluate(`__sent.slice(${count}).find(m=>m.type==='mapPlaytest'&&(m.folder||m.error))`);
    assert.equal(answer.error, undefined);
    return answer.folder;
}

const before = hashes();
let running = null;
try {
    await openStudio();
    await page.shot('01-eventi');
    assert.equal((await items()).length, 0);

    // 1. Prefabbricato con un livello esistente, collegato dalla lista.
    await chooser();
    await choose('#prefab-choose-puzzle', 'rp01');
    await tap(3, 4); await placed(1);
    await choose('#prefab-target', 4); await idle();
    let terminals = await items();
    assert.equal(terminals.length, 1);
    assert.deepEqual([terminals[0].puzzleId, terminals[0].targetEventId, terminals[0].channel, terminals[0].problems], ['rp01', 4, 'A', []]);
    await page.shot('02-terminale-collegato');
    step('terminale posato con un livello esistente e collegato alla porta A: OK');

    // 2. Rompicapo manuale valido e uno assistito.
    await chooser();
    await click('#prefab-new-puzzle');
    await page.until("document.getElementById('psy-name')", 'editor');
    await choose('#psy-name', 'Eco manuale');
    await choose('#psychic-dialog .psy-head label:nth-child(3) select', 2);
    await ring(0, 'Fase iniziale', 2); await ring(1, 'Fase iniziale', 1); await ring(0, 'Trascina', 1);
    await verdict('PASS');
    await page.shot('03-editor-manuale');
    await press('Salva');
    await page.until("!document.getElementById('psychic-dialog').open", 'salvataggio');
    await page.until("ZiapMapDrawingEditor.prefabs.state.placing==='psychic'", 'posa dopo il salvataggio');
    await page.evaluate("ZiapMapDrawingEditor.prefabs.cancel();1");
    const manual = json('data/FHD_PsychicResonance.json').puzzles.at(-1);
    assert.match(manual.id, /^rp-[0-9a-f]{12}$/);
    step('rompicapo manuale creato, verificato e salvato: OK');

    await chooser();
    await click('#prefab-catalog');
    await press('＋ Nuovo rompicapo');
    await choose('#psy-name', 'Eco assistita');
    await choose('#psychic-dialog .psy-head label:nth-child(2) select', 'easy2');
    await choose('#psychic-dialog .psy-generate select', 'loop');
    await press('Genera combinazione');
    await press('Accetta la proposta');
    await verdict('PASS');
    await page.shot('04-editor-assistito');
    await press('Salva');
    await page.until("[...document.querySelectorAll('.psy-row strong')].some(e=>e.textContent==='Eco assistita')", 'catalogo');
    await page.shot('05-catalogo');
    await press('Chiudi');
    step('rompicapo assistito generato, accettato e salvato: OK');

    // 3. Impossibile e bersaglio non valido: nessuna scrittura.
    const database = read('data/FHD_PsychicResonance.json');
    await chooser();
    await click('#prefab-new-puzzle');
    await choose('#psy-name', 'Eco bloccata');
    await choose('#psychic-dialog .psy-head label:nth-child(3) select', 2);
    await ring(0, 'Trascina', 1); await ring(1, 'Trascina', 1); await ring(0, 'Fase iniziale', 1);
    await verdict('FAIL');
    assert.equal(await page.evaluate("document.getElementById('psy-save').disabled"), true);
    await page.shot('06-impossibile');
    await press('Annulla'); await press('Scarta le modifiche');
    assert.equal(read('data/FHD_PsychicResonance.json'), database);
    await page.evaluate("ZiapMapDrawingEditor.prefabs.cancel();1");
    step('rompicapo impossibile: FAIL, salvataggio disattivato, nessuna scrittura: OK');

    // 4. Seconda istanza, collegata cliccando l'evento sulla mappa.
    await chooser();
    await choose('#prefab-choose-puzzle', manual.id);
    await tap(8, 4); await placed(2);
    const second = (await items()).find(i => i.x === 8);
    await click('#prefab-pick-target'); await tap(2, 10);
    await page.until("document.getElementById('prefab-psychic').textContent.includes('non ha una pagina con Self Switch')", 'bersaglio rifiutato');
    await click('#prefab-pick-target'); await tap(8, 2); await idle();
    assert.equal((await items()).find(i => i.id === second.id).targetEventId, 6);
    const first = terminals[0];
    await page.evaluate(`document.querySelector('[data-prefab-id="${first.id}"]').click();1`);
    await choose('#prefab-puzzle', manual.id); await idle();
    terminals = await items();
    assert.deepEqual(terminals.map(t => [t.puzzleId, t.targetEventId]), [[manual.id, 4], [manual.id, 6]]);
    assert.notEqual(terminals[0].instanceId, terminals[1].instanceId);
    step('due istanze della stessa definizione, ciascuna con la sua porta; bersaglio senza Self Switch rifiutato: OK');

    // 5. Spostamento, annulla e ripeti.
    await drag([3, 4], [4, 5]); await idle();
    assert.deepEqual([events()[first.id].x, events()[first.id].y], [4, 5]);
    await click('#undo'); await page.until(`ZiapMapDrawingEditor.prefabs.state.items.some(i=>i.id===${first.id}&&i.x===3&&i.y===4)`, 'annulla');
    assert.deepEqual([events()[first.id].x, events()[first.id].y], [3, 4]);
    await click('#redo'); await page.until(`ZiapMapDrawingEditor.prefabs.state.items.some(i=>i.id===${first.id}&&i.x===4)`, 'ripeti');
    await click('#undo'); await page.until(`ZiapMapDrawingEditor.prefabs.state.items.some(i=>i.id===${first.id}&&i.x===3)`, 'annulla');
    assert.equal((await items()).find(i => i.id === first.id).instanceId, first.instanceId);
    step('spostamento, annulla e ripeti conservano identità e collegamento: OK');

    // 6. Modifica di una definizione condivisa: proposta la copia, assegnata a un solo terminale.
    await page.evaluate(`document.querySelector('[data-prefab-id="${second.id}"]').click();1`);
    await click('#prefab-puzzle-edit');
    await page.until("document.getElementById('psy-name')", 'editor');
    await ring(1, 'Fase iniziale', 2);
    await verdict('PASS');
    await click('#psy-save');
    await page.until("document.querySelector('.psy-confirm')", 'conferma');
    assert((await page.evaluate("document.querySelector('.psy-confirm').textContent")).includes('2 terminale'));
    await page.shot('07-definizione-condivisa');
    await press('Duplica e assegna a questo terminale');
    await page.until(`!document.getElementById('psychic-dialog').open&&ZiapMapDrawingEditor.prefabs.state.items.find(i=>i.id===${second.id})?.puzzleId!==${JSON.stringify(manual.id)}`, 'copia assegnata', 600);
    await idle();
    terminals = await items();
    const copy = terminals.find(i => i.id === second.id).puzzleId;
    assert.equal(terminals.find(i => i.id === first.id).puzzleId, manual.id);
    assert.deepEqual(json('data/FHD_PsychicResonance.json').puzzles.find(p => p.id === manual.id), manual, "l'originale non cambia");
    step('definizione condivisa: elenco mostrato, duplicata e assegnata a un solo terminale: OK');

    // 7. «Prova rompicapo» con la bozza non pubblicata.
    await page.evaluate(`document.querySelector('[data-prefab-id="${first.id}"]').click();1`);
    await click('#prefab-puzzle-edit');
    await choose('#psy-name', 'Eco in bozza');
    await ring(1, 'Fase iniziale', 3);
    await verdict('PASS');
    const saved = read('data/FHD_PsychicResonance.json'), italian = read('locales/it/plugin.json');
    let count = await page.evaluate('__sent.length');
    await press('▶ Prova rompicapo');
    await page.until(`__sent.slice(${count}).some(m=>m.type==='psychic'&&m.action==='try')`, 'prova', 1200);
    let answer = await page.evaluate(`__sent.slice(${count}).find(m=>m.type==='psychic'&&m.action==='try')`);
    assert.equal(answer.error ?? null, null);
    running = await game(answer.folder, 9381);
    await running.armed();
    assert.deepEqual(await running.evaluate("[SceneManager._scene._puzzle.id,SceneManager._scene._session.phases()[1],FHD.PsychicResonance.titleOverrides[SceneManager._scene._puzzle.titleKey]]"), [manual.id, 3, 'Eco in bozza']);
    await running.shot('08-prova-bozza');
    await running.stop(); running = null;
    assert.equal(read('data/FHD_PsychicResonance.json'), saved);
    assert.equal(read('locales/it/plugin.json'), italian);
    assert.equal(await page.evaluate("document.getElementById('psy-name').value"), 'Eco in bozza');
    await press('Annulla'); await press('Scarta le modifiche');
    step('prova della bozza nella scena vera: niente scritto, bozza conservata al ritorno: OK');

    // 8. Dalla mappa, senza gadget.
    running = await game(await playHere(3, 5, 8, false), 9382);
    await running.key('Enter', 'Enter', 13); await running.frames(40);
    assert.equal(await running.scene(), 'Scene_Map');
    assert.match(await running.evaluate('$gameMessage.allText()'), /Richiede l/);
    await running.shot('09-senza-gadget');
    await running.stop(); running = null;
    step('prova da qui senza gadget: il terminale non si apre: OK');

    // 9. Con il gadget concesso: annulla, riprova, risolvi.
    running = await game(await playHere(3, 5, 8, true), 9383);
    const flags = () => running.evaluate(`[$gameSelfSwitches.value([${MAP},4,'A']),$gameSelfSwitches.value([${MAP},6,'A'])]`);
    await running.key('Enter', 'Enter', 13); await running.armed();
    await running.key('Escape', 'Escape', 27); await running.onMap(); await running.frames(30);
    assert.deepEqual(await flags(), [false, false]);
    await running.key('Enter', 'Enter', 13); await running.armed();
    await solve(running);
    await running.key('Enter', 'Enter', 13); await running.onMap(); await running.frames(60);
    assert.deepEqual(await flags(), [true, false]);
    await running.shot('10-porta-a-aperta');
    step('con il gadget concesso: annulla lascia chiuso, poi la soluzione apre solo la porta A: OK');

    // Persistenza: stesso contenuto di uno slot, ricaricato in memoria, poi uscita e rientro sulla mappa.
    await running.evaluate(`(()=>{const text=JsonEx.stringify(DataManager.makeSaveContents());DataManager.createGameObjects();DataManager.extractSaveContents(JsonEx.parse(text));$gamePlayer.reserveTransfer(2,8,8,2,0);return 1})()`);
    await running.until("$gameMap.mapId()===2&&!$gamePlayer.isTransferring()&&SceneManager._scene.isActive()", 'uscita', 1200);
    await running.frames(30);
    await running.evaluate(`$gamePlayer.reserveTransfer(${MAP},3,5,8,0);1`);
    await running.until(`$gameMap.mapId()===${MAP}&&!$gamePlayer.isTransferring()&&SceneManager._scene.isActive()`, 'rientro', 1200);
    await running.frames(60);
    assert.deepEqual(await flags(), [true, false]);
    assert.deepEqual(await running.evaluate(`[FHD.PsychicTerminals.stateOf($gameMap.event(${first.id})),FHD.PsychicTerminals.stateOf($gameMap.event(${second.id}))]`), ['solved', 'ready']);
    await running.stop(); running = null;
    step('salvataggio ricaricato e rientro sulla mappa: resta risolto solo il primo terminale: OK');

    // 10. Finestra compatta, poi Studio riaperto.
    await page.send('Emulation.setDeviceMetricsOverride', {width: 900, height: 620, deviceScaleFactor: 1, mobile: false});
    await page.evaluate(`document.querySelector('[data-prefab-id="${first.id}"]').click();1`);
    await page.shot('11-eventi-compatto');
    await click('#prefab-puzzle-edit'); await verdict('PASS');
    assert(await page.evaluate("(()=>{const d=document.getElementById('psychic-dialog'),b=d.querySelector('.psy-body');return d.scrollWidth<=d.clientWidth+1&&b.scrollWidth<=b.clientWidth+1})()"), 'sborda in orizzontale');
    await page.shot('12-editor-compatto');
    await press('Annulla');
    await closeStudio();

    await openStudio();
    terminals = await items();
    assert.deepEqual(terminals.map(t => [t.id, t.puzzleId, t.targetEventId, t.editable, t.problems.length]).sort(), [[first.id, manual.id, 4, true, 0], [second.id, copy, 6, true, 0]].sort());
    await page.evaluate(`document.querySelector('[data-prefab-id="${second.id}"]').click();1`);
    await click('#prefab-remove'); await idle();
    assert.equal(events()[second.id], null);
    assert.equal(events()[6].name, 'Porta B');
    assert(json('data/FHD_PsychicResonance.json').puzzles.some(p => p.id === copy), 'la definizione resta');
    await click('#undo'); await page.until("ZiapMapDrawingEditor.prefabs.state.items.filter(i=>i.kind==='psychic').length===2", 'annulla rimozione');
    await page.shot('13-riaperto');
    await closeStudio();
    step('Studio riaperto: riferimenti, modifica, rimozione e annulla: OK');

    const after = hashes();
    const changed = [...new Set([...Object.keys(before), ...Object.keys(after)])].filter(k => before[k] !== after[k]).sort();
    report.changedFiles = changed;
    const allowed = [`data/Map${MAP}.json`, 'data/FHD_PsychicResonance.json', ...['it', 'en', 'de', 'jp'].map(l => `locales/${l}/plugin.json`)];
    assert.deepEqual(changed.filter(k => !allowed.includes(k)), [], 'file modificati senza autorizzazione');
    step('file modificati: solo mappa di prova, database dei rompicapi e testi: OK');
    report.result = 'PASS';
} catch (error) {
    report.result = 'FAIL';
    report.error = error.stack;
    console.error(error);
    if (page) await Promise.race([page.shot('errore-studio').catch(() => {}), wait(3000)]);
    if (running) await running.shot('errore-gioco').catch(() => {});
    process.exitCode = 1;
} finally {
    if (running) await running.stop().catch(() => {});
    killGames();
    fs.writeFileSync(path.join(path.dirname(project), 'stop'), '');
    fs.writeFileSync(path.join(output, 'report.json'), JSON.stringify(report, null, 2));
    setTimeout(() => process.exit(), 1500);
}
