// Visual comparison and exact area restoration with the production page and real C# session.
import assert from 'node:assert/strict';import fs from 'node:fs/promises';import path from 'node:path';import os from 'node:os';import http from 'node:http';import readline from 'node:readline';
import {spawn} from 'node:child_process';import{createHash}from'node:crypto';import{fileURLToPath}from'node:url';
const studio=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..'),project=path.resolve(process.argv[2]||'.codex-temp/map-drawing/project'),output=path.dirname(project);
assert(project.startsWith(path.join(studio,'.codex-temp')+path.sep),'Isolated project required');
const nativePaths=['data/Map022.json','data/Map073.json','data/Tilesets.json'],hash=b=>createHash('sha256').update(b).digest('hex');
const before=Object.fromEntries(await Promise.all(nativePaths.map(async p=>[p,hash(await fs.readFile(path.join(project,p)))])));
let host,reader,responseWaiter,hostLog='',viewState={mapId:22},detached=false,clipboard=null;
function startHost(){host=spawn('dotnet',[path.join(studio,'tools/ZiapStudio.MapLab/bin/Debug/net8.0/ZiapStudio.MapLab.dll'),'drawing-host',project],{env:{...process.env,ZIAP_MAP_DRAWING_FAKE_PROCESS:'1'},stdio:['pipe','pipe','pipe'],windowsHide:true});reader=readline.createInterface({input:host.stdout});reader.on('line',line=>{const wait=responseWaiter;responseWaiter=null;if(wait){try{wait.resolve(JSON.parse(line));}catch(e){wait.reject(Error(line));}}});host.stderr.on('data',b=>hostLog+=b);}
startHost();let queue=Promise.resolve();function ask(m){const task=queue.then(()=>new Promise((resolve,reject)=>{responseWaiter={resolve,reject};host.stdin.write(JSON.stringify(m)+'\n');}));queue=task.catch(()=>{});return task;}
const requests=[],errors=[];
const server=http.createServer(async(req,res)=>{try{
    const u=new URL(req.url,'http://localhost');if(u.pathname==='/host'){let body='';for await(const b of req)body+=b;const m=JSON.parse(body);requests.push(m);let reply=null;
        if(m.type==='viewState')viewState=m.state;
        else if(m.type==='clipboard')clipboard=m.clipboard;
        else if(m.type==='toggleDetach'){viewState=m.viewState;detached=!detached;reply={type:'windowState',detached};}
        else{reply=await ask(m);if(reply?.type==='bootstrap'){reply.viewState=viewState;reply.clipboard=clipboard;reply.detached=detached;}}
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
    const idle=()=>until(`!!window.ZiapMapDrawingEditor?.state.model&&!ZiapMapDrawingEditor.state.loading&&!ZiapMapDrawingEditor.state.pending&&!ZiapMapDrawingEditor.state.paletteLoading&&!ZiapMapDrawingEditor.sharedContext.pending&&!!ZiapMapDrawingEditor.state.brush`,'Editor idle');
    async function sameView(expected){
        const actual=await evaluate('ZiapMapDrawingEditor.exportViewState()'),saved=structuredClone(expected);
        for(const key of ['centerX','centerY','zoom','focusX','focusY']){assert(Math.abs(actual.sharedContext[key]-saved.sharedContext[key])<.000001,key+' survives renderer recreation');delete actual.sharedContext[key];delete saved.sharedContext[key];}
        // Camera pixels adapt to the viewport; the world center is the durable reference.
        delete actual.cameras[String(actual.mapId)];delete saved.cameras[String(saved.mapId)];assert.deepEqual(actual,saved);
    }
    const click=selector=>evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
    const state=()=>evaluate(`({revision:ZiapMapDrawingEditor.state.revision,dirty:ZiapMapDrawingEditor.state.dirty,error:ZiapMapDrawingEditor.state.error})`);
    const cell=(x,y,z)=>evaluate(`ZiapMapDrawingEditor.state.model.get(${x},${y},${z})`);
    const cells=()=>evaluate(`JSON.stringify([...ZiapMapDrawingEditor.state.model.cells].sort((a,b)=>a[0]-b[0]))`);
    async function point(x,y){return evaluate(`(()=>{const c=ZiapMapDrawingEditor.state.camera,r=document.getElementById('stage').getBoundingClientRect();return{x:r.left+(${x}+.5)*48*c.zoom-c.x*c.zoom,y:r.top+(${y}+.5)*48*c.zoom-c.y*c.zoom};})()`);}
    async function drag(from,to){await send('Input.dispatchMouseEvent',{type:'mouseMoved',...from});await send('Input.dispatchMouseEvent',{type:'mousePressed',...from,button:'left',clickCount:1});await send('Input.dispatchMouseEvent',{type:'mouseMoved',...to,button:'left',buttons:1});await send('Input.dispatchMouseEvent',{type:'mouseReleased',...to,button:'left',clickCount:1});await idle();}
    async function source(id){await evaluate(`document.getElementById('tilesets').value='${id}';document.getElementById('tilesets').dispatchEvent(new Event('change'))`);await until(`ZiapMapDrawingEditor.state.brush?.[0]?.[0]?.[0]===${id}`,'Palette source');}
    async function history(id,oldRevision){await click('#'+id);await until(`!ZiapMapDrawingEditor.state.pending&&ZiapMapDrawingEditor.state.revision>${oldRevision}`,'History');}
    await send('Runtime.enable');await send('Page.enable');await send('Emulation.setDeviceMetricsOverride',{width:1580,height:1000,deviceScaleFactor:1,mobile:false});await send('Page.navigate',{url:`http://127.0.0.1:${port}/`});await idle();

    const editor='ZiapMapDrawingEditor',view=selector=>click(`[data-review-view="${selector}"]`),native=JSON.parse(await fs.readFile(path.join(project,'data/Map022.json'),'utf8'));
    await until(`${editor}.state.applied!==null`,'Applied snapshot');
    const applied=await evaluate(`JSON.stringify([...${editor}.state.applied.cells])`);assert((await evaluate(`${editor}.state.applied.cells.size`))>0);
    async function edit(){await evaluate(`(()=>{const e=${editor},s=e.state,before=s.model.fork();for(let z=0;z<4;z++)for(let y=8;y<11;y++)for(let x=8;x<12;x++)s.model.set(x,y,z,[2,z===0?2816:1+z]);s.model.set(14,8,0,[2,2816]);e.rebuild();e.commit(before);})()`);await idle();}
    await edit();const edited=await cells(),revision=(await state()).revision;
    await click('#review-toggle');await until(`!document.getElementById('review-panel').hidden`,'Comparison opened');
    assert((await evaluate(`document.getElementById('review-summary').textContent`)).includes('caselle'));
    const camera=await evaluate(`${editor}.sharedContext.capture()`);
    for(const mode of ['original','applied','draft']){
        await view(mode);await idle();assert.equal((await state()).revision,revision);assert.equal(await cells(),edited);assert.equal(await evaluate(`${editor}.state.review.view`),mode);
        assert.equal(await evaluate(`JSON.stringify(${editor}.tilemap._mapData)`),await evaluate(`JSON.stringify((${mode==='draft'?editor+'.state.model':editor+'.state.'+mode}).render(${editor}.state.visible).data)`),'Rendered version matches its snapshot');
        const current=await evaluate(`${editor}.sharedContext.capture()`);for(const key of ['centerX','centerY','zoom'])assert(Math.abs(camera[key]-current[key])<.000001,'Comparison preserves '+key);
    }
    await view('original');await idle();await drag(await point(8,8),await point(11,10));assert.equal(await cells(),edited,'Selecting an original area never paints the draft');
    await evaluate(`(()=>{const s=${editor}.state;s.copyLayers=[true,true,false,true];document.querySelector('[data-visible="1"]').checked=false;document.querySelector('[data-visible="1"]').dispatchEvent(new Event('change'));document.querySelectorAll('[data-copy-layer]').forEach((el,z)=>{el.checked=s.copyLayers[z];});${editor}.setTool('select');})()`);
    await idle();assert.equal(await evaluate(`document.getElementById('restore-original').disabled`),false);
    const area=await evaluate(`${editor}.state.area`);assert.deepEqual(area,{x:8,y:8,width:4,height:3});const beforeRestore=await cells();
    const hidden=await cell(8,8,1),excluded=await cell(8,8,2),outside=await cell(14,8,0);
    await click('#restore-original');await until(`!${editor}.state.pending&&${editor}.state.revision>${revision}`,'Host restoration');await idle();
    for(const z of [0,3])for(let y=8;y<11;y++)for(let x=8;x<12;x++)assert.deepEqual(await cell(x,y,z),[native.tilesetId,native.data[(z*native.height+y)*native.width+x]],'Exact native reference restored');
    assert.deepEqual(await cell(8,8,1),hidden);assert.deepEqual(await cell(8,8,2),excluded);assert.deepEqual(await cell(14,8,0),outside);assert.deepEqual(await evaluate(`${editor}.state.area`),area);
    const restored=await cells();await history('undo',(await state()).revision);assert.equal(await cells(),beforeRestore,'One Undo restores the entire operation');await history('redo',(await state()).revision);assert.equal(await cells(),restored);
    assert.equal(await evaluate(`JSON.stringify([...${editor}.state.applied.cells])`),applied,'Restoring a draft does not publish it');
    await click('#save');await until(`!${editor}.state.pending&&!${editor}.state.dirty`,'Save draft');assert.equal(await evaluate(`JSON.stringify([...${editor}.state.applied.cells])`),applied,'Saving a draft does not change Applied');
    await click('#publish');await until(`!${editor}.state.pending&&document.getElementById('notice').textContent.includes('applicato')`,'Publish');await idle();
    assert.equal(await evaluate(`ZiapMapReview.analyze(${editor}.state.model,${editor}.state.applied).tiles.length`),0,'Applied snapshot follows successful publication');
    assert((await evaluate(`ZiapMapReview.analyze(${editor}.state.model,${editor}.state.original).tiles.length`))>0,'Native original remains a separate baseline');
    await evaluate(`document.getElementById('review-baseline').value='original';document.getElementById('review-baseline').dispatchEvent(new Event('change'))`);await view('applied');await idle();
    await evaluate(`document.getElementById('animations').checked=false;Graphics._app.ticker.stop()`);
    const overlayOn=await evaluate(`Graphics._app.renderer.render(Graphics._app.stage);document.getElementById('stage').toDataURL()`);
    await click('#review-highlight');const overlayOff=await evaluate(`Graphics._app.renderer.render(Graphics._app.stage);document.getElementById('stage').toDataURL()`);assert.notEqual(overlayOn,overlayOff,'Changed-cell overlay visibly changes the canvas');await click('#review-highlight');await evaluate(`Graphics._app.ticker.start()`);
    {const shot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(output,'map-review.png'),Buffer.from(shot.data,'base64'));}
    const expected=await evaluate(`${editor}.exportViewState()`);await send('Page.reload');await idle();await sameView(expected);assert.equal(await evaluate(`${editor}.state.review.view`),'applied');
    for(const p of nativePaths)assert.equal(hash(await fs.readFile(path.join(project,p))),before[p],p+' stays native');assert.deepEqual(errors,[]);
    console.log(JSON.stringify({passed:true,realCSharpSession:true,threeRenderedVersions:true,overlayPixelDifference:true,sourceIdentity:true,readOnlyComparison:true,cameraPreserved:true,hiddenAndExcludedLayersProtected:true,restoreExactNativeReferences:true,singleUndoRedo:true,draftSaveDoesNotPublish:true,appliedRefreshAfterPublication:true,comparisonSurvivesRecreation:true,nativeFilesPreserved:true,errors},null,2));
}finally{socket?.close();browser.kill();host.stdin.end();host.kill();reader?.close();server.close();if(hostLog)console.error(hostLog);}
