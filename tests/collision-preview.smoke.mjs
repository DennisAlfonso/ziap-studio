import {playtestCatalog,checkMapPlaytestDialog} from './map-playtest-dialog.checks.mjs';
// Real project, production C# payload and original MZ renderer. Never writes game files.
// First export the payload with CollisionWorkspaceTests (see docs/CollisionWorkspace.md).
import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import path from 'node:path';
import os from 'node:os';
import http from 'node:http';
import { spawn } from 'node:child_process';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { checkEditorUi } from './editor-ui.checks.mjs';
import { checkCollisionWorkflow } from './collision-workflow.checks.mjs';
const studio = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const project = path.resolve(process.argv[2] || '../Fusion-Hexella-Dive');
const assets = path.join(studio, 'src/ZiapStudio/Assets/CollisionPreview');
const output = path.join(studio, '.codex-temp/collision-tests'); await fs.mkdir(output, { recursive: true });
const fixture = JSON.parse(await fs.readFile(path.join(output, 'workspace.fixture.json'), 'utf8'));
const hash = data => createHash('sha256').update(data).digest('hex').toUpperCase();
const tracked = ['js/plugins.js', 'data/Tilesets.json', 'data/Actors.json', ...Object.keys(fixture.maps).map(id => `data/Map${id.padStart(3, '0')}.json`)];
const before = await Promise.all(tracked.map(async f => [f, hash(await fs.readFile(path.join(project, f)))]));
const errors = [], requests = []; let remembered = null, runtimeSnapshot = null, importedNative = false;
const drafts = {}, undo = {}, redo = {}; let revision = 0, selectedMap = 0, saved = '{}', published = null;
const editing = () => ({ mapId: selectedMap, map: drafts[selectedMap] || null, revision, dirty: JSON.stringify(drafts) !== saved,
    canUndo: !!undo[selectedMap]?.length, canRedo: !!redo[selectedMap]?.length, saving: false, runtimeInstalled: true, published: published!==null&&published===JSON.stringify(drafts)&&saved===published });
const mime = { '.js': 'text/javascript', '.css': 'text/css', '.html': 'text/html', '.json': 'application/json', '.png': 'image/png', '.svg':'image/svg+xml' };
const server = http.createServer(async (req, res) => {
    try {
        const url = new URL(req.url, 'http://localhost');
        if (url.pathname === '/host') {
            let body = ''; for await (const chunk of req) body += chunk;
            const message = JSON.parse(body); requests.push(message); let response = null;
            if(message.type==='mapPlaytest')response={type:'mapPlaytest',action:'load',catalog:await playtestCatalog(project)};
            if (message.type === 'ready') response = { type: 'bootstrap', workspace: fixture.workspace, viewState: remembered, runtimeSnapshot };
            if (message.type === 'loadMap') { assert(fixture.maps[message.mapId], 'Map must be exported by the production service'); selectedMap = message.mapId; response = { type: 'map', requestId: message.requestId, data: fixture.maps[message.mapId], editing: editing() }; }
            if (message.type === 'edit') {
                assert.equal(message.mapId, selectedMap); assert.equal(message.revision, revision);
                (undo[selectedMap] ||= []).push(structuredClone(drafts[selectedMap] || null)); redo[selectedMap] = [];
                drafts[selectedMap] ||= { variants: {} }; drafts[selectedMap].variants[message.tilesetId] = message.variant; revision++;
                response = { type: 'editing', state: editing() };
            }
            if (message.type === 'undo' || message.type === 'redo') {
                const from = message.type === 'undo' ? undo : redo, to = message.type === 'undo' ? redo : undo;
                if (from[selectedMap]?.length) { (to[selectedMap] ||= []).push(structuredClone(drafts[selectedMap] || null)); const value = from[selectedMap].pop(); if (value) drafts[selectedMap] = value; else delete drafts[selectedMap]; revision++; }
                response = { type: 'editing', state: editing() };
            }
            if (message.type === 'save') { saved = JSON.stringify(drafts); response = { type: 'saved', state: editing(), success: true }; }
            if (message.type === 'publish') { saved = JSON.stringify(drafts); published=saved; response={type:'published',state:editing(),success:true}; }
            if (message.type === 'viewState') remembered = message.state;
            if (message.type === 'runtimeState') runtimeSnapshot = message.state;
            res.setHeader('Content-Type', 'application/json'); res.end(JSON.stringify(response)); return;
        }
        const shared=url.pathname.startsWith('/ui/');
        const inProject = url.pathname.startsWith('/project/'); const base = shared?path.join(studio,'src/ZiapStudio/Assets'):inProject ? project : assets;
        const relative = decodeURIComponent(shared?url.pathname.slice(4):inProject ? url.pathname.slice(9) : url.pathname === '/' ? 'index.html' : url.pathname.slice(1));
        const file = path.resolve(base, relative);
        if (!file.startsWith(base + path.sep)) { res.writeHead(403); res.end(); return; }
        let content=await fs.readFile(file);if(file.endsWith('index.html'))content=Buffer.from(content.toString().replaceAll('https://studio.ziap/','/ui/'));
        res.setHeader('Content-Type', mime[path.extname(file)] || 'application/octet-stream'); res.end(content);
    } catch (e) { res.writeHead(404); res.end(e.message); }
});
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve)); const port = server.address().port;
const profile = await fs.mkdtemp(path.join(os.tmpdir(), 'ziap-collisions-chrome-'));
const child = spawn(process.argv[3] || 'C:/Program Files/Google/Chrome/Application/chrome.exe', ['--headless=new', '--no-sandbox', '--no-first-run', '--no-default-browser-check', '--enable-unsafe-swiftshader', '--use-angle=swiftshader', '--remote-debugging-port=0', `--user-data-dir=${profile}`, 'about:blank'], { stdio: 'ignore', windowsHide: true });
const delay = ms => new Promise(resolve => setTimeout(resolve, ms)); let socket;
try {
    let debugPort;
    for (let i = 0; i < 200; i++) { try { debugPort = +(await fs.readFile(path.join(profile, 'DevToolsActivePort'), 'utf8')).split('\n')[0]; break; } catch {} await delay(50); }
    assert(debugPort, 'Chromium did not start');
    const targets = await (await fetch(`http://127.0.0.1:${debugPort}/json/list`)).json();
    socket = new WebSocket(targets.find(t => t.type === 'page').webSocketDebuggerUrl); await new Promise(resolve => socket.onopen = resolve);
    let serial = 0; const pending = new Map();
    socket.onmessage = event => { const m = JSON.parse(event.data); if (m.id) { const p = pending.get(m.id); pending.delete(m.id); m.error ? p.reject(Error(JSON.stringify(m.error))) : p.resolve(m.result); } if (m.method === 'Runtime.exceptionThrown') errors.push(m.params.exceptionDetails.exception?.description || m.params.exceptionDetails.text); };
    const send = (method, params = {}) => new Promise((resolve, reject) => { const id = ++serial; pending.set(id, { resolve, reject }); socket.send(JSON.stringify({ id, method, params })); });
    const evaluate = async expression => { const r = await send('Runtime.evaluate', { expression, awaitPromise: true, returnByValue: true }); if (r.exceptionDetails) throw Error(r.exceptionDetails.exception?.description || r.exceptionDetails.text); return r.result.value; };
    await send('Runtime.enable'); await send('Page.enable');
    await send('Page.addScriptToEvaluateOnNewDocument', { source: `window.ZIAP_PROJECT_ROOT=location.origin+'/project/';window.ZIAP_TEST_HOST=async m=>{const r=await fetch('/host',{method:'POST',body:JSON.stringify(m)});const result=await r.json();if(result)await window.ZiapCollisionEditor.receive(result);};` });
    await send('Emulation.setDeviceMetricsOverride', { width: 1540, height: 1000, deviceScaleFactor: 1, mobile: false });
    await send('Page.navigate', { url: `http://127.0.0.1:${port}/` });
    async function ready(id) {
        for (let i = 0; i < 400; i++) { const r = await evaluate(`({ready:!!window.ZiapCollisionEditor?.state.scene&&!ZiapCollisionEditor.state.loading,id:window.ZiapCollisionEditor?.state.scene?.mapId,notice:document.getElementById('notice')?.textContent})`);
            if (r.notice) throw Error(r.notice); if (r.ready && (!id || r.id === id)) return; await delay(50); }
        throw Error('Editor timeout: ' + await evaluate(`document.getElementById('loading').textContent`));
    }
    await ready(22);
    await checkMapPlaytestDialog({evaluate,send,mode:'collisions'});
    await checkEditorUi({send,evaluate,output,mode:'collisions',width:1540,height:1000});
    assert.equal(await evaluate(`document.getElementById('maps').options.length`), fixture.workspace.maps.length);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.scene.tw`), 48);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.scene.records.find(r=>r.id==='actor:1:aCollider').shape.radius`), 10);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.scene.records.find(r=>r.id==='actor:1:aHitbox').shape.width`), 36);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.scene.records.filter(r=>r.channel==='projectile').length`), 0);
    await evaluate(`document.querySelector('[data-source-id="actor:1:aCollider"]').click()`);
    assert((await evaluate(`document.getElementById('selection').textContent`)).includes('actorDefaultColliderConfig'));
    await evaluate(`document.getElementById('map-search').value='059';document.getElementById('map-search').dispatchEvent(new Event('input'))`);
    assert.equal(await evaluate(`document.getElementById('maps').options.length`), 1);
    await evaluate(`document.getElementById('maps').value='59';document.getElementById('maps').dispatchEvent(new Event('change'))`); await ready(59);
    assert.deepEqual(await evaluate(`ZiapCollisionEditor.state.scene.inspectCell(8,15).decisions.map(d=>d.pass)`), [false, true, true, true]);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.scene.inspectCell(8,15).gridBlocked`), true, 'Fusion bridge includes the MZ down-only restriction verified in the native game');
    await evaluate(`ZiapCollisionEditor.inspectCell(8,15)`); assert((await evaluate(`document.getElementById('selection').textContent`)).includes('Tile'));
    await evaluate(`ZiapCollisionEditor.loadMap(1)`); await ready(1);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.scene.records.filter(r=>r.channel==='enhancer').length`), 2);
    await evaluate(`ZiapCollisionEditor.loadMap(30)`); await ready(30);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.scene.records.find(r=>r.id==='event:4:interaction').shape.width`), 768);
    await evaluate(`document.querySelector('[data-tab="state"]').click();document.getElementById('event').value='4';document.getElementById('event').dispatchEvent(new Event('change'));document.getElementById('event-page').value='0';document.getElementById('event-page').dispatchEvent(new Event('change'))`); await ready(30);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.pins[4]`), 0);
    await evaluate(`ZiapCollisionEditor.loadMap(51)`); await ready(51);
    const beforePage = await evaluate(`ZiapCollisionEditor.state.scene.events.find(e=>e.id===8).pageIndex`);
    await evaluate(`document.getElementById('switch-id').value='116';document.getElementById('switch-value').value='true';document.getElementById('set-switch').click()`); await ready(51);
    assert.notEqual(await evaluate(`ZiapCollisionEditor.state.scene.events.find(e=>e.id===8).pageIndex`), beforePage);
    await evaluate(`ZiapCollisionEditor.loadMap(24)`); await ready(24);
    await evaluate(`document.getElementById('switch-id').value='127';document.getElementById('switch-value').value='true';document.getElementById('set-switch').click()`); await ready(24);
    assert(await evaluate(`ZiapCollisionEditor.state.scene.records.some(r=>r.owner?.eventId===12&&r.active&&r.channel==='body')`));
    await evaluate(`ZiapCollisionEditor.loadMap(22)`); await ready(22);
    await evaluate(`document.getElementById('tileset').value='4';document.getElementById('tileset').dispatchEvent(new Event('change'))`); await ready(22);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.scene.tilesetId`), 4);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.map.tilesetId`), 13);
    await evaluate(`document.getElementById('tileset').value='13';document.getElementById('tileset').dispatchEvent(new Event('change'))`); await ready(22);
    const runtimeFile = path.join(output, 'native-snapshot.json');
    try {
        await fs.access(runtimeFile); const doc = await send('DOM.getDocument'); const node = await send('DOM.querySelector', { nodeId: doc.root.nodeId, selector: '#import-runtime' });
        await send('DOM.setFileInputFiles', { nodeId: node.nodeId, files: [runtimeFile] });
        for (let i = 0; i < 200 && !await evaluate(`!!ZiapCollisionEditor.state.runtime`); i++) await delay(30);
        assert(await evaluate(`!!ZiapCollisionEditor.state.runtime`), 'Native snapshot import');
        importedNative = true;
        assert.equal(await evaluate(`document.getElementById('mode').textContent`), 'Cattura dal gioco · sola lettura');
        assert(await evaluate(`document.getElementById('draft-tool').disabled`), 'Editing must be disabled over runtime snapshots');
        assert(await evaluate(`ZiapCollisionEditor.state.runtime.records.some(r=>r.certainty==='runtime'&&r.channel==='grid')`));
        await evaluate(`document.getElementById('clear-runtime').click()`);
    } catch (e) { if (e.code !== 'ENOENT') throw e; console.log('Native import skipped: run the capture fixture to include it.'); }
    await evaluate(`document.querySelector('[data-tab="sources"]').click();document.querySelector('[data-source-id="actor:1:aCollider"]').click();document.getElementById('one').click()`);
    await delay(180);
    const frame = await evaluate(`ZiapCollisionEditor.frame()`);
    const rect = await evaluate(`(()=>{const r=document.getElementById('viewport').getBoundingClientRect();return{x:r.x,y:r.y,width:r.width,height:r.height}})()`);
    await send('Input.dispatchMouseEvent', { type: 'mouseWheel', x: rect.x + rect.width / 2, y: rect.y + rect.height / 2, deltaY: -120, deltaX: 0 }); await delay(50);
    assert(await evaluate(`ZiapCollisionEditor.state.camera.zoom>1`));
    await evaluate(`document.getElementById('one').click()`);
    // Pointer-driven authoring. Host persistence is in memory here; C# atomic writes are tested separately.
    const worldToScreen = async (x, y) => evaluate(`(()=>{const r=document.getElementById('viewport').getBoundingClientRect(),f=ZiapCollisionEditor.frame(),z=ZiapCollisionEditor.state.camera.zoom;return{x:r.x+(${x}-f.left)*z,y:r.y+(${y}-f.top)*z}})()`);
    const stroke = async (x1, y1, x2, y2, button = 'left') => {
        const a = await worldToScreen(x1, y1), b = await worldToScreen(x2, y2);
        await send('Input.dispatchMouseEvent', { type: 'mousePressed', ...a, button, clickCount: 1 });
        await send('Input.dispatchMouseEvent', { type: 'mouseMoved', ...b, button, buttons: button === 'left' ? 1 : 4 });
        await send('Input.dispatchMouseEvent', { type: 'mouseReleased', ...b, button, clickCount: 1 }); await delay(100);
    };
    await evaluate(`document.getElementById('draft-tool').value='rect';document.getElementById('draft-tool').dispatchEvent(new Event('change'));document.getElementById('draft-label').value='Fossa';document.getElementById('draft-operation').value='replace'`);
    const center = await evaluate(`({x:Math.floor(ZiapCollisionEditor.state.camera.x),y:Math.floor(ZiapCollisionEditor.state.camera.y)})`);
    await stroke(center.x, center.y, center.x + 19, center.y + 11);
    assert.equal(drafts[22].variants[13].shapes.length, 1); assert.deepEqual(drafts[22].variants[13].shapes[0].channels, ['movement']);
    assert(drafts[22].variants[13].groundOverrides.length > 0);
    assert(await evaluate(`!document.getElementById('draft-save').disabled && !ZiapCollisionEditor.state.editPending`));
    await evaluate(`document.getElementById('draft-undo').click()`); await delay(80); assert(!drafts[22]);
    await evaluate(`document.getElementById('draft-redo').click()`); await delay(80); assert.equal(drafts[22].variants[13].shapes.length, 1);
    await evaluate(`document.getElementById('draft-operation').value='restore'`); await stroke(center.x, center.y, center.x + 19, center.y + 11);
    assert.equal(drafts[22].variants[13].groundOverrides.length, 0); assert.equal(drafts[22].variants[13].shapes.length, 1);
    await evaluate(`document.getElementById('draft-tool').value='brush';document.getElementById('draft-operation').value='add';document.getElementById('draft-brush').value='1'`);
    await stroke(center.x + 30, center.y + 30, center.x + 49, center.y + 30);
    assert.equal(drafts[22].variants[13].shapes.length, 2, 'Straight brush stroke must merge into a single rectangle');
    const brushShape = drafts[22].variants[13].shapes[1]; assert.equal(brushShape.shape.width, 20); assert.equal(brushShape.shape.height, 1);
    const countBeforePan = drafts[22].variants[13].shapes.length;
    await stroke(center.x, center.y, center.x + 10, center.y + 10, 'middle'); assert.equal(drafts[22].variants[13].shapes.length, countBeforePan);
    await evaluate(`document.getElementById('draft-tool').value='inspect';document.querySelector('[data-source-id^="draft:movement:"]').click();document.querySelector('[data-tab="editing"]').click()`);
    await evaluate(`(()=>{const p=document.getElementById('draft-properties');p.querySelector('input[type=text]').value='Fossa locale';[...p.querySelectorAll('button')].find(b=>b.textContent==='Applica proprietà').click()})()`); await delay(80);
    assert.equal(drafts[22].variants[13].shapes[0].label, 'Fossa locale');
    await checkCollisionWorkflow({send,evaluate,stroke,output});
    await evaluate(`document.getElementById('draft-save').click()`); await delay(80); assert(await evaluate(`document.getElementById('draft-save').disabled`));
    assert(await evaluate(`!document.getElementById('draft-publish').disabled`));
    await evaluate(`document.getElementById('draft-publish').click()`); await delay(80);
    assert(await evaluate(`ZiapCollisionEditor.state.editing.published && document.getElementById('draft-publish').disabled && !ZiapCollisionEditor.state.editPending`));
    assert((await evaluate(`document.getElementById('notice').textContent`)).includes('Collisioni applicate'));
    await evaluate(`document.getElementById('notice').hidden=true;document.getElementById('notice').textContent='';document.getElementById('tileset').value='4';document.getElementById('tileset').dispatchEvent(new Event('change'))`); await ready(22);
    assert.equal(await evaluate(`document.querySelectorAll('[data-source-id^="draft:"]').length`), 0);
    await evaluate(`document.getElementById('tileset').value='13';document.getElementById('tileset').dispatchEvent(new Event('change'))`); await ready(22);
    assert.equal(await evaluate(`document.querySelectorAll('[data-source-id^="draft:movement:"]').length`), 2);
    const shot = await send('Page.captureScreenshot', { format: 'png' }); await fs.writeFile(path.join(output, 'editor.png'), Buffer.from(shot.data, 'base64'));
    const cameraBefore = await evaluate(`ZiapCollisionEditor.state.camera`); await delay(180); await send('Page.reload'); await ready(22);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.camera.zoom`), cameraBefore.zoom, JSON.stringify({cameraBefore,remembered,restored:await evaluate(`ZiapCollisionEditor.exportViewState()`)}));
    await evaluate(`ZiapCollisionEditor.loadMap(29)`);await ready(29);
    await evaluate(`(()=>{const e=ZiapCollisionEditor.state.editing;ZiapCollisionEditor.receive({type:'editing',state:{...e,map:{variants:{4:{shapes:[],groundOverrides:[{x:56,y:26,channels:['movement']}]}}}}});ZiapCollisionEditor.inspectCell(56,26)})()`);
    assert((await evaluate(`document.getElementById('selection').textContent`)).includes('cella riservata a evento/puzzle'), 'Inactive bridge page must keep its inherited ground in preview');
    for (const id of [56, 91, 21]) { await evaluate(`ZiapCollisionEditor.loadMap(${id})`); await ready(id); }
    assert.equal(await evaluate(`ZiapCollisionEditor.state.scene.events.find(e=>e.id===20).isAbs`), true);
    assert(await evaluate(`ZiapCollisionEditor.state.scene.records.some(r=>r.owner?.eventId===20&&r.channel==='body'&&!r.active&&!r.shape)`));
    assert.equal(await evaluate(`ZiapCollisionEditor.state.scene.records.find(r=>r.id==='event:20:hit:0').shape.width`), 36);
    // A forged capture must be rejected without executing any embedded text.
    assert(await evaluate(`(()=>{try{ZiapCollisionBridge.validateSnapshot({schema:'ziap.collision-snapshot/v1',mapId:21,width:ZiapCollisionEditor.state.map.width,height:ZiapCollisionEditor.state.map.height,tw:48,th:48,records:[{id:'bad',channel:'body',shape:{type:'box',x:0,y:0,width:-2,height:10}}]},21,ZiapCollisionEditor.state.map);return false}catch{return true}})()`));
    assert.deepEqual(errors, [], 'Browser exceptions');
    const after = await Promise.all(tracked.map(async f => [f, hash(await fs.readFile(path.join(project, f)))])); assert.deepEqual(after, before, 'Game files changed');
    const report = { mapsInNavigator: fixture.workspace.maps.length, testedMaps: [1, 21, 22, 24, 29, 30, 51, 56, 59, 91], runtimeImported: importedNative,
        errors, readOnly: true, editingVerified: true, screenshot: path.join(output, 'editor.png') };
    await fs.writeFile(path.join(output, 'report.json'), JSON.stringify(report, null, 2)); console.log(JSON.stringify(report, null, 2));
} finally {
    socket?.close(); child.kill(); server.close();
    if (path.dirname(profile) === path.resolve(os.tmpdir()) && path.basename(profile).startsWith('ziap-collisions-chrome-')) await fs.rm(profile, { recursive: true, force: true, maxRetries: 3, retryDelay: 100 }).catch(() => {});
}
