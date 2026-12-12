// Drives the production page with mouse/keyboard and a real C# authoring session.
import assert from 'node:assert/strict';import fs from 'node:fs/promises';import path from 'node:path';import os from 'node:os';import http from 'node:http';import readline from 'node:readline';
import {spawn} from 'node:child_process';import{createHash}from'node:crypto';import{fileURLToPath}from'node:url';
const studio=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..'),project=path.resolve(process.argv[2]||'.codex-temp/map-drawing/project'),output=path.dirname(project);
assert(project.startsWith(path.join(studio,'.codex-temp')+path.sep),'Isolated project required');
const nativePaths=['data/Map022.json','data/Map073.json','data/Tilesets.json'],hash=b=>createHash('sha256').update(b).digest('hex');
const before=Object.fromEntries(await Promise.all(nativePaths.map(async p=>[p,hash(await fs.readFile(path.join(project,p)))])));
let host,reader,responseWaiter,hostLog='',viewState={mapId:22},detached=false;
function startHost(){host=spawn('dotnet',[path.join(studio,'tools/ZiapStudio.MapLab/bin/Debug/net8.0/ZiapStudio.MapLab.dll'),'drawing-host',project],{env:{...process.env,ZIAP_MAP_DRAWING_FAKE_PROCESS:'1'},stdio:['pipe','pipe','pipe'],windowsHide:true});reader=readline.createInterface({input:host.stdout});reader.on('line',line=>{const wait=responseWaiter;responseWaiter=null;if(wait){try{wait.resolve(JSON.parse(line));}catch(e){wait.reject(Error(line));}}});host.stderr.on('data',b=>hostLog+=b);}
startHost();let queue=Promise.resolve();function ask(m){const task=queue.then(()=>new Promise((resolve,reject)=>{responseWaiter={resolve,reject};host.stdin.write(JSON.stringify(m)+'\n');}));queue=task.catch(()=>{});return task;}
const requests=[],errors=[];
const server=http.createServer(async(req,res)=>{try{
    const u=new URL(req.url,'http://localhost');if(u.pathname==='/host'){let body='';for await(const b of req)body+=b;const m=JSON.parse(body);requests.push(m);let reply=null;
        if(m.type==='viewState')viewState=m.state;
        else if(m.type==='toggleDetach'){viewState=m.viewState;detached=!detached;reply={type:'windowState',detached};}
        else{reply=await ask(m);if(reply?.type==='bootstrap'){reply.viewState=viewState;reply.detached=detached;}}
        res.setHeader('Content-Type','application/json');res.end(JSON.stringify(reply));return;}
    const shared=u.pathname.startsWith('/ui/'),game=u.pathname.startsWith('/project/');const base=shared?path.join(studio,'src/ZiapStudio/Assets'):game?project:path.join(studio,'src/ZiapStudio/Assets/MapDrawing');
    const relative=decodeURIComponent(shared?u.pathname.slice(4):game?u.pathname.slice(9):u.pathname==='/'?'index.html':u.pathname.slice(1));const file=path.resolve(base,relative);if(!file.startsWith(base+path.sep))throw Error('Rejected path');
    let bytes=await fs.readFile(file);if(file.endsWith('index.html'))bytes=Buffer.from(bytes.toString().replaceAll('https://studio.ziap/','/ui/').replace('<head>',`<head><script>window.ZIAP_PROJECT_ROOT=location.origin+'/project/';window.ZIAP_TEST_HOST=async m=>{const r=await fetch('/host',{method:'POST',body:JSON.stringify(m)});const reply=await r.json();if(reply)await ZiapMapDrawingEditor.receive(reply);};</script>`));
    if(file.endsWith('drawing-editor.js'))bytes=Buffer.from(bytes.toString().replaceAll('https://studio.ziap/',`http://127.0.0.1:${server.address().port}/ui/`));
    res.setHeader('Content-Type',({'.html':'text/html','.js':'text/javascript','.css':'text/css','.json':'application/json','.png':'image/png','.svg':'image/svg+xml'})[path.extname(file)]||'application/octet-stream');res.end(bytes);
}catch(e){res.writeHead(404);res.end(String(e));}});
await new Promise(r=>server.listen(0,'127.0.0.1',r));const port=server.address().port,profile=await fs.mkdtemp(path.join(os.tmpdir(),'ziap-map-drawing-'));
const browser=spawn('C:/Program Files/Google/Chrome/Application/chrome.exe',['--headless=new','--no-sandbox','--no-first-run','--enable-unsafe-swiftshader','--use-angle=swiftshader','--remote-debugging-port=0',`--user-data-dir=${profile}`,'about:blank'],{stdio:'ignore',windowsHide:true});
const delay=ms=>new Promise(r=>setTimeout(r,ms));let socket;
try{
    let dp;for(let i=0;i<200;i++){try{dp=+(await fs.readFile(path.join(profile,'DevToolsActivePort'),'utf8')).split('\n')[0];break;}catch{}await delay(50);}assert(dp);
    const targets=await(await fetch(`http://127.0.0.1:${dp}/json/list`)).json();socket=new WebSocket(targets.find(t=>t.type==='page').webSocketDebuggerUrl);await new Promise(r=>socket.onopen=r);
    let serial=0;const pending=new Map();socket.onmessage=e=>{const m=JSON.parse(e.data);if(m.id){const p=pending.get(m.id);pending.delete(m.id);m.error?p.reject(Error(JSON.stringify(m.error))):p.resolve(m.result);}if(m.method==='Runtime.exceptionThrown')errors.push(m.params.exceptionDetails.exception?.description||m.params.exceptionDetails.text);};
    const send=(method,params={})=>new Promise((resolve,reject)=>{const id=++serial;pending.set(id,{resolve,reject});socket.send(JSON.stringify({id,method,params}));});
    const evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);return r.result.value;};
    async function until(expression,label){for(let i=0;i<400;i++){if(await evaluate(expression))return;if(errors.length)throw Error(errors.join('\n'));await delay(30);}throw Error(label+': '+await evaluate(`document.body.innerText.slice(0,2000)`));}
    const idle=()=>until(`!!window.ZiapMapDrawingEditor?.state.model&&!ZiapMapDrawingEditor.state.loading&&!ZiapMapDrawingEditor.state.pending&&!ZiapMapDrawingEditor.state.paletteLoading&&!document.getElementById('palette-selection').hidden`,'Editor idle');
    const click=selector=>evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
    const state=()=>evaluate(`({revision:ZiapMapDrawingEditor.state.revision,dirty:ZiapMapDrawingEditor.state.dirty,error:ZiapMapDrawingEditor.state.error})`);
    const cell=(x,y,z)=>evaluate(`ZiapMapDrawingEditor.state.model.get(${x},${y},${z})`);
    const cells=()=>evaluate(`JSON.stringify([...ZiapMapDrawingEditor.state.model.cells].sort((a,b)=>a[0]-b[0]))`);
    async function point(x,y){return evaluate(`(()=>{const c=ZiapMapDrawingEditor.state.camera,r=document.getElementById('stage').getBoundingClientRect();return{x:r.left+(${x}+.5)*48*c.zoom-c.x*c.zoom,y:r.top+(${y}+.5)*48*c.zoom-c.y*c.zoom};})()`);}
    async function drag(from,to){await send('Input.dispatchMouseEvent',{type:'mouseMoved',...from});await send('Input.dispatchMouseEvent',{type:'mousePressed',...from,button:'left',clickCount:1});await send('Input.dispatchMouseEvent',{type:'mouseMoved',...to,button:'left',buttons:1});await send('Input.dispatchMouseEvent',{type:'mouseReleased',...to,button:'left',clickCount:1});await idle();}
    async function source(id){await evaluate(`document.getElementById('tilesets').value='${id}';document.getElementById('tilesets').dispatchEvent(new Event('change'))`);await until(`ZiapMapDrawingEditor.state.brush?.[0]?.[0]?.[0]===${id}`,'Palette source');}
    async function history(id,oldRevision){await click('#'+id);await until(`!ZiapMapDrawingEditor.state.pending&&ZiapMapDrawingEditor.state.revision>${oldRevision}`,'History');}
    await send('Runtime.enable');await send('Page.enable');await send('Emulation.setDeviceMetricsOverride',{width:1580,height:1000,deviceScaleFactor:1,mobile:false});await send('Page.navigate',{url:`http://127.0.0.1:${port}/`});await idle();
    await delay(100);{const shot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(output,'drawing-initial.png'),Buffer.from(shot.data,'base64'));}
    assert.equal(await evaluate(`document.getElementById('tilesets').options.length`),54);assert.equal((await state()).error,null);
    await source(2);await click('[data-layer="0"]');const initial=await cells(),rev=(await state()).revision;
    await drag(await point(9,5),await point(12,5));assert.equal((await cell(10,5,0))[0],2);assert((await state()).dirty);
    await history('undo',(await state()).revision);assert.equal(await cells(),initial);await history('redo',(await state()).revision);assert.equal((await cell(10,5,0))[0],2);
    let revision=(await state()).revision;await send('Input.dispatchKeyEvent',{type:'keyDown',key:'z',code:'KeyZ',windowsVirtualKeyCode:90,modifiers:2});await send('Input.dispatchKeyEvent',{type:'keyUp',key:'z',code:'KeyZ',windowsVirtualKeyCode:90});await until(`!ZiapMapDrawingEditor.state.pending&&ZiapMapDrawingEditor.state.revision>${revision}`,'Ctrl+Z');assert.equal(await cells(),initial);
    revision=(await state()).revision;await send('Input.dispatchKeyEvent',{type:'keyDown',key:'Z',code:'KeyZ',windowsVirtualKeyCode:90,modifiers:10});await send('Input.dispatchKeyEvent',{type:'keyUp',key:'Z',code:'KeyZ',windowsVirtualKeyCode:90});await until(`!ZiapMapDrawingEditor.state.pending&&ZiapMapDrawingEditor.state.revision>${revision}`,'Ctrl+Shift+Z');assert.equal((await cell(10,5,0))[0],2);
    await source(3);await drag(await point(15,5),await point(15,5));assert.equal((await cell(15,5,0))[0],3);
    // Strict MZ exclusivity: preserve accepted strokes, cancel the pending preview,
    // reject forged host commands, and require explicit validation after closure.
    const maker=async(running,failure=false)=>evaluate(`ZIAP_TEST_HOST({type:'testMaker',running:${running},failure:${failure}})`);
    const safeCells=await cells(),safeRev=(await state()).revision,from=await point(18,6),to=await point(19,6);
    await send('Input.dispatchMouseEvent',{type:'mousePressed',...from,button:'left',clickCount:1});await send('Input.dispatchMouseEvent',{type:'mouseMoved',...to,button:'left',buttons:1});
    await maker(true);await send('Input.dispatchMouseEvent',{type:'mouseReleased',...to,button:'left',clickCount:1});
    assert.equal(await cells(),safeCells);assert.equal((await state()).revision,safeRev);assert((await state()).dirty);
    assert.equal(await evaluate(`document.getElementById('safety-block').hidden`),false);
    {const shot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(output,'drawing-suspended.png'),Buffer.from(shot.data,'base64'));}
    for(const id of ['save','publish','undo','redo','revalidate'])assert.equal(await evaluate(`document.getElementById('${id}').disabled`),true,id+' blocked');
    const rejected=await ask({type:'edit',mapId:22,cells:[[18,6,0,2,2816]],revision:safeRev});assert.equal(rejected.type,'hostError');assert.equal(rejected.state.revision,safeRev);
    assert.equal((await ask({type:'save'})).status,'Failed');
    await maker(false);assert.equal(await evaluate('ZiapMapDrawingEditor.state.safety.blocked'),true);assert.equal(await evaluate(`document.getElementById('save').disabled`),false);
    await click('#revalidate');await idle();assert.equal(await cells(),safeCells);assert.equal(await evaluate('ZiapMapDrawingEditor.state.safety.blocked'),false);assert.equal((await state()).dirty,true);
    await maker(false,true);assert.equal(await evaluate('ZiapMapDrawingEditor.state.safety.checkFailed'),true);assert.equal(await evaluate(`document.getElementById('save').disabled`),true);
    await maker(false);await click('#revalidate');await idle();assert.equal(await cells(),safeCells);
    const picked=await cell(15,5,0),pickPoint=await point(15,5);await send('Input.dispatchMouseEvent',{type:'mousePressed',...pickPoint,button:'right',clickCount:1,modifiers:8});await send('Input.dispatchMouseEvent',{type:'mouseReleased',...pickPoint,button:'right',clickCount:1,modifiers:8});await idle();assert.deepEqual(await evaluate('ZiapMapDrawingEditor.state.brush[0][0]'),picked);assert.equal(await evaluate('ZiapMapDrawingEditor.state.fixedBrush'),true);
    await click('[data-sheet="B"]');await delay(100);
    const palette=await evaluate(`(()=>{const r=document.getElementById('palette').getBoundingClientRect();return{x:r.left,y:r.top};})()`);
    await drag({x:palette.x+48,y:palette.y+38},{x:palette.x+80,y:palette.y+70});
    assert.deepEqual(await evaluate('ZiapMapDrawingEditor.state.brush.map(r=>r.map(c=>c[1]))'),[[1,2],[9,10]]);
    await click('[data-layer="2"]');await drag(await point(16,10),await point(16,10));assert.deepEqual(await cell(17,11,2),[3,10]);
    const stamped=await cells();await click('[data-tool="erase"]');await drag(await point(16,10),await point(16,10));assert.equal((await cell(17,11,2))[1],0);
    await history('undo',(await state()).revision);assert.equal(await cells(),stamped);
    await click('[data-sheet="A"]');await click('[data-layer="0"]');await click('[data-tool="rectangle"]');await delay(80);
    await drag(await point(2,16),await point(6,18));assert.equal((await cell(4,17,0))[0],3);
    await source(2);await click('[data-tool="fill"]');await drag(await point(4,17),await point(4,17));assert.equal((await cell(4,17,0))[0],2);
    await click('[data-tool="ellipse"]');await drag(await point(10,16),await point(14,20));
    const beforeCancel=await cells(),cancelFrom=await point(8,19),cancelTo=await point(9,20);await click('[data-tool="pencil"]');await send('Input.dispatchMouseEvent',{type:'mousePressed',...cancelFrom,button:'left',clickCount:1});await send('Input.dispatchMouseEvent',{type:'mouseMoved',...cancelTo,button:'left',buttons:1});await send('Input.dispatchKeyEvent',{type:'keyDown',key:'Escape',code:'Escape',windowsVirtualKeyCode:27});await send('Input.dispatchMouseEvent',{type:'mouseReleased',...cancelTo,button:'left',clickCount:1});assert.equal(await cells(),beforeCancel);
    await source(11);await click('[data-sheet="D"]');await until(`!ZiapMapDrawingEditor.state.paletteLoading`,'Rift D palette');
    const riftPalette=await evaluate(`(()=>{const r=document.getElementById('palette').getBoundingClientRect();return{x:r.left+80,y:r.top+102};})()`);
    await drag(riftPalette,{x:riftPalette.x,y:riftPalette.y+32});assert.deepEqual(await evaluate('ZiapMapDrawingEditor.state.brush.map(r=>r.map(c=>c[1]))'),[[530],[538]]);
    await click('[data-layer="2"]');await drag(await point(19,9),await point(19,9));
    assert.deepEqual(await cell(19,9,2),[11,530]);assert.deepEqual(await cell(19,10,2),[11,538]);
    assert.equal(await evaluate(`document.getElementById('notice').textContent.includes('proprietà')`),false);
    // Sampling must reveal the actual source even if the palette search hides it,
    // activate D from A, and scroll the exact tile into the palette viewport.
    await source(2);await click('[data-sheet="A"]');
    await evaluate(`document.getElementById('tileset-search').value='Outside';document.getElementById('tileset-search').dispatchEvent(new Event('input'))`);await idle();
    const riftPoint=await point(19,9);await send('Input.dispatchMouseEvent',{type:'mousePressed',...riftPoint,button:'right',clickCount:1});await send('Input.dispatchMouseEvent',{type:'mouseReleased',...riftPoint,button:'right',clickCount:1});await idle();
    assert.deepEqual(await evaluate('ZiapMapDrawingEditor.state.brush[0][0]'),[11,530]);
    assert.equal(await evaluate(`document.getElementById('tilesets').value`),'11');assert.equal(await evaluate(`document.getElementById('tileset-search').value`),'');
    assert.equal(await evaluate(`document.querySelector('[data-sheet="D"]').getAttribute('aria-selected')`),'true');
    assert.equal(await evaluate(`document.querySelector('[data-sheet="A"]').classList.contains('active')`),false);
    assert(await evaluate(`(()=>{const box=document.getElementById('palette-selection').getBoundingClientRect(),scroll=document.getElementById('palette-scroll').getBoundingClientRect();return box.top>=scroll.top&&box.bottom<=scroll.bottom;})()`));
    await evaluate(`ZiapMapDrawingEditor.setTool('ellipse');ZiapMapDrawingEditor.setLayer('3');document.getElementById('size').value='4';document.getElementById('size').dispatchEvent(new Event('change'));ZiapMapDrawingEditor.state.camera={x:24,y:-48,zoom:.75};ZiapMapDrawingEditor.rebuild()`);
    await click('#grid');await click('#events');await click('#animations');
    const transfer=await evaluate('ZiapMapDrawingEditor.exportViewState()'),beforeTransfer=await cells();
    await click('#detach');await until('ZiapMapDrawingEditor.state.detached===true','Detached command');
    assert.equal(await evaluate(`document.getElementById('detach').getAttribute('aria-label')`),'Riaggancia a ZIAP Studio');
    await send('Page.reload',{ignoreCache:true});await idle();assert.deepEqual(await evaluate('ZiapMapDrawingEditor.exportViewState()'),transfer);assert.equal(await cells(),beforeTransfer);assert.equal((await state()).dirty,true);
    await history('undo',(await state()).revision);await history('redo',(await state()).revision);assert.equal(await cells(),beforeTransfer);
    await click('#detach');await until('ZiapMapDrawingEditor.state.detached===false','Reattach command');await send('Page.reload',{ignoreCache:true});await idle();
    assert.deepEqual(await evaluate('ZiapMapDrawingEditor.exportViewState()'),transfer);assert.equal(await cells(),beforeTransfer);
    const expected=await cells();await click('#save');await idle();assert.equal((await state()).dirty,false);
    const draft=JSON.parse(await fs.readFile(path.join(project,'.ziap/maps.draft.json'),'utf8'));assert(draft.maps[22].cells.length>41);
    await click('#publish');await idle();assert(!await evaluate(`document.getElementById('notice').textContent.includes('cambiat')`));
    const published=JSON.parse(await fs.readFile(path.join(project,'data/fusion/maps.json'),'utf8'));assert.deepEqual(published.maps[22].cells,draft.maps[22].cells);
    // Recreate the service process as well as the renderer: persistence must come from disk.
    await queue;host.stdin.end();await new Promise(r=>host.once('exit',r));startHost();await send('Page.reload',{ignoreCache:true});await idle();assert.equal(await cells(),expected);
    await evaluate(`document.getElementById('map-search').value='073';document.getElementById('map-search').dispatchEvent(new Event('input'))`);await click('#map-tree button');await until(`ZiapMapDrawingEditor.state.mapId===73&&!ZiapMapDrawingEditor.state.loading`,'Reference map');await delay(200);
    let shot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(output,'drawing-map073.png'),Buffer.from(shot.data,'base64'));
    await evaluate(`ZiapMapDrawingEditor.loadMap(91)`);await until(`ZiapMapDrawingEditor.state.mapId===91&&!ZiapMapDrawingEditor.state.loading`,'Largest map');await delay(200);assert.equal(await evaluate('ZiapMapDrawingEditor.state.map.width*ZiapMapDrawingEditor.state.map.height'),31800);
    await evaluate(`document.getElementById('tileset-search').value='Outside';document.getElementById('tileset-search').dispatchEvent(new Event('input'))`);assert((await evaluate(`document.getElementById('tilesets').options.length`))<54);
    await evaluate(`document.getElementById('tileset-search').value='';document.getElementById('tileset-search').dispatchEvent(new Event('input'));document.getElementById('map-search').value='022';document.getElementById('map-search').dispatchEvent(new Event('input'))`);await click('#map-tree button');await until(`ZiapMapDrawingEditor.state.mapId===22&&!ZiapMapDrawingEditor.state.loading`,'Return to draft');assert.equal(await cells(),expected);
    const old=await cell(10,5,0);await click('[data-visible="0"]');assert.equal(await evaluate(`ZiapMapDrawingEditor.tilemap._mapData[5*25+10]`),0);assert.deepEqual(await cell(10,5,0),old);await click('[data-visible="0"]');
    await send('Emulation.setDeviceMetricsOverride',{width:1100,height:760,deviceScaleFactor:1,mobile:false});await delay(150);assert.equal(await evaluate('document.documentElement.scrollWidth>innerWidth'),false);
    assert(await evaluate(`(()=>{const sidebar=document.querySelector('.sidebar').getBoundingClientRect();return [...document.querySelectorAll('[data-sheet]')].every(b=>{const r=b.getBoundingClientRect();return r.left>=sidebar.left&&r.right<=sidebar.right+1;});})()`),'All A–E tabs must stay visible with many source chips');
    shot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(output,'drawing-compact.png'),Buffer.from(shot.data,'base64'));
    for(const p of nativePaths)assert.equal(hash(await fs.readFile(path.join(project,p))),before[p],p+' must remain untouched');assert.deepEqual(errors,[]);
    const result={passed:true,tools:['pencil','erase','rectangle','ellipse','fill','multi-tile stamp'],history:true,reopen:true,publish:true,strictMakerSafety:true,failClosed:true,riftDSparseFlags:true,eyedropperRevealsFilteredSourceAndSheet:true,detachViewState:true,nativeFilesPreserved:true,previewSources:[2,3,11],requests:requests.filter(m=>m.type==='edit').length,errors};await fs.writeFile(path.join(output,'drawing-report.json'),JSON.stringify(result,null,2));console.log(JSON.stringify(result,null,2));
}finally{socket?.close();browser.kill();host.stdin.end();host.kill();reader?.close();server.close();if(hostLog)console.error(hostLog);}
