// Production page + real C# scan/append service, exclusively against an isolated game copy.
import assert from 'node:assert/strict';import fs from 'node:fs/promises';import path from 'node:path';import os from 'node:os';import http from 'node:http';import readline from 'node:readline';
import {spawn} from 'node:child_process';import {createHash} from 'node:crypto';import {fileURLToPath} from 'node:url';
const studio=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..'),project=path.resolve(process.argv[2]),output=path.dirname(project);
assert(project.startsWith(path.join(studio,'.codex-temp')+path.sep),'Isolated project required');
const tracked=(await fs.readdir(path.join(project,'data'))).filter(n=>/^Map\d+\.json$/.test(n)||['MapInfos.json','CommonEvents.json'].includes(n)),hash=async n=>createHash('sha256').update(await fs.readFile(path.join(project,'data',n))).digest('hex');
const before=Object.fromEntries(await Promise.all(tracked.map(async n=>[n,await hash(n)])));
const host=spawn('dotnet',[path.join(studio,'tools/ZiapStudio.MapLab/bin/Debug/net8.0/ZiapStudio.MapLab.dll'),'links-host',project],{stdio:['pipe','pipe','pipe'],windowsHide:true});
const reader=readline.createInterface({input:host.stdout});let waiter,queue=Promise.resolve(),hostLog='';reader.on('line',line=>{const wait=waiter;waiter=null;if(wait){try{wait.resolve(JSON.parse(line));}catch(e){wait.reject(Error(line));}}});host.stderr.on('data',b=>hostLog+=b);
function ask(m){const task=queue.then(()=>new Promise((resolve,reject)=>{waiter={resolve,reject};host.stdin.write(JSON.stringify(m)+'\n');}));queue=task.catch(()=>{});return task;}
const requests=[],errors=[];
const server=http.createServer(async(req,res)=>{try{
    const url=new URL(req.url,'http://localhost');if(url.pathname==='/host'){let body='';for await(const b of req)body+=b;const m=JSON.parse(body);requests.push(m);const reply=m.type==='viewState'?null:await ask(m);res.setHeader('Content-Type','application/json');res.end(JSON.stringify(reply));return;}
    const shared=url.pathname.startsWith('/ui/'),game=url.pathname.startsWith('/project/'),base=shared?path.join(studio,'src/ZiapStudio/Assets'):game?project:path.join(studio,'src/ZiapStudio/Assets/MapLinks');
    const relative=decodeURIComponent(shared?url.pathname.slice(4):game?url.pathname.slice(9):url.pathname==='/'?'index.html':url.pathname.slice(1)),file=path.resolve(base,relative);if(!file.startsWith(base+path.sep))throw Error('Rejected path');
    let bytes=await fs.readFile(file);if(file.endsWith('index.html'))bytes=Buffer.from(bytes.toString().replaceAll('https://studio.ziap/','/ui/').replace('<head>',`<head><script>window.ZIAP_PROJECT_ROOT=location.origin+'/project/';window.ZIAP_TEST_HOST=async m=>{const r=await fetch('/host',{method:'POST',body:JSON.stringify(m)});const reply=await r.json();if(reply)await ZiapMapLinks.receive(reply);};</script>`));
    res.setHeader('Content-Type',({'.html':'text/html','.js':'text/javascript','.css':'text/css','.json':'application/json','.png':'image/png','.svg':'image/svg+xml'})[path.extname(file)]||'application/octet-stream');res.end(bytes);
}catch(e){res.writeHead(404);res.end(String(e));}});
await new Promise(r=>server.listen(0,'127.0.0.1',r));const profile=await fs.mkdtemp(path.join(os.tmpdir(),'ziap-map-links-'));
const browser=spawn('C:/Program Files/Google/Chrome/Application/chrome.exe',['--headless=new','--no-sandbox','--no-first-run','--enable-unsafe-swiftshader','--use-angle=swiftshader','--remote-debugging-port=0',`--user-data-dir=${profile}`,'about:blank'],{stdio:'ignore',windowsHide:true});
const delay=ms=>new Promise(r=>setTimeout(r,ms));let socket;
try{
    let port;for(let i=0;i<200;i++){try{port=+(await fs.readFile(path.join(profile,'DevToolsActivePort'),'utf8')).split('\n')[0];break;}catch{}await delay(50);}assert(port);
    const targets=await(await fetch(`http://127.0.0.1:${port}/json/list`)).json();socket=new WebSocket(targets.find(t=>t.type==='page').webSocketDebuggerUrl);await new Promise(r=>socket.onopen=r);
    let serial=0;const pending=new Map();socket.onmessage=e=>{const m=JSON.parse(e.data);if(m.id){const p=pending.get(m.id);pending.delete(m.id);m.error?p.reject(Error(JSON.stringify(m.error))):p.resolve(m.result);}if(m.method==='Runtime.exceptionThrown')errors.push(m.params.exceptionDetails.exception?.description||m.params.exceptionDetails.text);};
    const send=(method,params={})=>new Promise((resolve,reject)=>{const id=++serial;pending.set(id,{resolve,reject});socket.send(JSON.stringify({id,method,params}));});
    const evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);return r.result.value;};
    async function until(expression,label){for(let i=0;i<800;i++){if(await evaluate(expression))return;if(errors.length)throw Error(errors.join('\n'));await delay(30);}throw Error(label+': '+await evaluate('document.body.innerText.slice(0,2500)'));}
    const click=selector=>evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
    await send('Runtime.enable');await send('Page.enable');await send('Emulation.setDeviceMetricsOverride',{width:1640,height:1040,deviceScaleFactor:1,mobile:false});await send('Page.navigate',{url:`http://127.0.0.1:${server.address().port}/`});
    await until(`!!window.ZiapMapLinks?.state.catalog`,'Catalog');assert.equal(await evaluate('ZiapMapLinks.state.catalog.maps.length'),90);
    assert(await evaluate(`ZiapMapLinks.state.catalog.links.some(l=>l.sourceMapId===69&&l.eventId===41&&l.issues.some(i=>i.includes('147')))`) ,'Known out-of-bounds destination identified');
    await click('[data-map-id="69"]');await evaluate(`document.getElementById('filter').value='issues';document.getElementById('filter').dispatchEvent(new Event('change'))`);assert.equal(await evaluate(`document.querySelectorAll('.link').length`),1);
    assert(await evaluate(`document.getElementById('issues').textContent.includes('39 × 76')`));await until(`!!document.getElementById('target-map')._mapGeometry`,'Native tile preview');
    {const shot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(output,'links-navigator.png'),Buffer.from(shot.data,'base64'));}
    await click('#open-event');await until(`document.getElementById('notice').hidden===true`,'Event navigation');assert(requests.some(m=>m.type==='openEvent'&&m.root));
    await click('[data-map-id="-1"]');await evaluate(`document.getElementById('filter').value='dynamic';document.getElementById('filter').dispatchEvent(new Event('change'))`);assert(await evaluate(`document.querySelectorAll('.link').length>=12`));assert.equal(await evaluate(`document.getElementById('prepare-return').disabled`),true);
    await evaluate(`document.getElementById('filter').value='all';document.getElementById('filter').dispatchEvent(new Event('change'))`);
    const chosen=await evaluate(`(()=>{const l=ZiapMapLinks.state.catalog.links.find(l=>l.kind==='direct'&&!l.issues.length&&l.sourceMapId>0&&l.targetMapId!==l.sourceMapId&&!l.returnCandidates.length);document.querySelectorAll('.link').forEach(e=>{if(e.dataset.linkId===l.id)e.click();});return l;})()`);assert(chosen);
    const target=await evaluate(`ZiapMapLinks.getMap(${chosen.targetMapId})`),source=await evaluate(`ZiapMapLinks.getMap(${chosen.sourceMapId})`);
    await click('#prepare-return');await until(`document.getElementById('return-dialog').open&&!document.getElementById('return-preview').disabled`,'Return wizard');
    await evaluate(`document.getElementById('return-event-x').value=${chosen.x};document.getElementById('return-event-y').value=${chosen.y};document.getElementById('return-trigger').value='1'`);
    await click('#return-preview');await until(`document.getElementById('return-error').textContent.includes('subito')`,'Touch loop blocked');
    const free=(map,points)=>points.find(p=>p.x>=0&&p.y>=0&&p.x<map.width&&p.y<map.height&&!map.events.some(e=>e&&e.x===p.x&&e.y===p.y));
    const around=(x,y)=>[{x,y},{x:x+1,y},{x:x-1,y},{x,y:y+1},{x,y:y-1}],placement=free(target,around(chosen.x,chosen.y))||free(target,Array.from({length:target.width*target.height},(_,i)=>({x:i%target.width,y:Math.floor(i/target.width)}))),arrival=free(source,around(chosen.eventX,chosen.eventY).slice(1))||{x:chosen.eventX,y:chosen.eventY};
    await evaluate(`document.getElementById('return-event-x').value=${placement.x};document.getElementById('return-event-y').value=${placement.y};document.getElementById('return-x').value=${arrival.x};document.getElementById('return-y').value=${arrival.y};document.getElementById('return-trigger').value='0';document.getElementById('return-name').value='Ritorno · Città';document.getElementById('return-trigger').dispatchEvent(new Event('input'))`);
    await click('#return-preview');await until(`!!ZiapMapLinks.state.proposal`,'Native event proposal');const proposal=await evaluate('ZiapMapLinks.state.proposal');assert.equal(proposal.mapId,chosen.targetMapId);
    assert.equal(proposal.nativeEvent.name,'Ritorno · Città','Unicode names survive the C# boundary');
    for(const n of tracked)assert.equal(await hash(n),before[n],'Preparation is read-only: '+n);
    {const shot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(output,'links-return-preview.png'),Buffer.from(shot.data,'base64'));}
    const sourcePath=path.join(project,`data/Map${String(chosen.sourceMapId).padStart(3,'0')}.json`),sourceBytes=await fs.readFile(sourcePath);await fs.appendFile(sourcePath,' ');
    await click('#return-create');await until(`document.getElementById('return-error').textContent.includes('cambiato')`,'Stale source blocked');await fs.writeFile(sourcePath,sourceBytes);
    await ask({type:'testMaker',running:true});await click('#return-create');await until(`document.getElementById('return-error').textContent.includes('RPG Maker')`,'MZ coexistence blocks native write');
    assert.equal(await hash(`Map${String(chosen.targetMapId).padStart(3,'0')}.json`),before[`Map${String(chosen.targetMapId).padStart(3,'0')}.json`]);
    await ask({type:'testMaker',running:false});await click('#return-revalidate');await until(`document.getElementById('return-feedback').textContent.includes('verificate')`,'Explicit revalidation');await click('#return-preview');await until(`!!ZiapMapLinks.state.proposal`,'Fresh preview after revalidation');await click('#return-create');await until(`!document.getElementById('return-dialog').open`,'Return event created');
    const saved=JSON.parse(await fs.readFile(path.join(project,`data/Map${String(chosen.targetMapId).padStart(3,'0')}.json`),'utf8'));assert.deepEqual(saved.events[proposal.eventId],proposal.nativeEvent);assert.deepEqual(saved.events.slice(0,proposal.eventId),target.events);
    assert.deepEqual(saved.events[proposal.eventId].pages[0].list[0].parameters.slice(0,4),[0,chosen.sourceMapId,arrival.x,arrival.y]);
    for(const n of tracked)if(n!==`Map${String(chosen.targetMapId).padStart(3,'0')}.json`)assert.equal(await hash(n),before[n],'Only destination map changed: '+n);
    assert(await evaluate(`ZiapMapLinks.state.catalog.links.some(l=>l.sourceMapId===${proposal.mapId}&&l.eventId===${proposal.eventId})`));assert.deepEqual(errors,[]);
    console.log(JSON.stringify({passed:true,maps:90,links:await evaluate('ZiapMapLinks.state.catalog.links.length'),nativePreview:true,filters:true,eventNavigation:true,returnPreview:true,immediateLoopBlocked:true,staleSourceBlocked:true,makerBlocksNativeWrites:true,appendOnly:true,nativeFilesPreserved:true,created:{mapId:proposal.mapId,eventId:proposal.eventId},errors},null,2));
}catch(e){await fs.writeFile(path.join(output,'links-failure.log'),hostLog+'\n'+e.stack);throw e;}
finally{socket?.close();browser.kill();host.stdin.end();reader.close();host.kill();await new Promise(r=>server.close(r));}
