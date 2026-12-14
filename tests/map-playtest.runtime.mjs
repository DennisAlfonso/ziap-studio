// Full game plugin stack in hidden NW.js, fed a session prepared by the C# service.
// node tests/map-playtest.runtime.mjs <isolated-project> <session.json> <nw.exe>
import assert from 'node:assert/strict';
import fs from 'node:fs/promises';import path from 'node:path';import http from 'node:http';import {spawn,spawnSync} from 'node:child_process';import {createHash} from 'node:crypto';import {fileURLToPath} from 'node:url';
const project=path.resolve(process.argv[2]),executable=process.argv[4],variant=process.argv[5]||'drawing';let sessionPath=path.resolve(process.argv[3]);
assert(project.includes(`${path.sep}.codex-temp${path.sep}`),'An isolated project is required');
const source=JSON.parse(await fs.readFile(sessionPath,'utf8')),map=JSON.parse(await fs.readFile(source.mapPreview.mapPath,'utf8'));
const scene={mapId:source.mapId,map,maps:JSON.parse(await fs.readFile(source.mapPreview.mapsPath,'utf8'))};
const request={mapId:source.mapId,x:source.playerX,y:source.playerY,direction:source.direction,actorId:source.mapPreview.actorId,switches:source.mapPreview.switches,variables:source.mapPreview.variables};
if(variant==='lighting'){
    scene.map.note+='\nZIAP TEMP LIGHTING';scene.lighting={schemaVersion:1,mapId:source.mapId,previewScenario:{switches:{1:true},variables:{1:99}}};
}
if(variant==='collisions'){
    const data=JSON.parse(await fs.readFile(path.join(project,'data/fusion/collisions.json'),'utf8'));
    data.bridgeVersion='1.2.0';data.draftHash='unsaved-playtest';data.actors[request.actorId]={body:{type:'c',radius:11,dx:0,dy:12}};
    data.maps[source.mapId]={width:map.width,height:map.height,tileWidth:48,tileHeight:48,sourceMapHash:createHash('sha256').update(await fs.readFile(path.join(project,`data/Map${String(source.mapId).padStart(3,'0')}.json`))).digest('hex').toUpperCase(),variants:{[map.tilesetId]:{shapes:[{id:'temporary-wall',label:'Unsaved wall',channels:['movement','vision'],condition:{switchId:1,value:false},shape:{type:'rect',x:48,y:48,width:48,height:48}}],groundOverrides:[]}}};
    scene.collisions=data;
}
const inputs=path.join(path.dirname(project),'playtest-inputs-'+variant);await fs.mkdir(inputs,{recursive:true});await fs.writeFile(path.join(inputs,'request.json'),JSON.stringify(request));await fs.writeFile(path.join(inputs,'scene.json'),JSON.stringify(scene));
const studio=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const prepared=spawnSync('dotnet',[path.join(studio,'tools/ZiapStudio.MapLab/bin/Debug/net8.0/ZiapStudio.MapLab.dll'),'prepare-playtest',project,path.join(inputs,'request.json'),path.join(inputs,'scene.json')],{encoding:'utf8',windowsHide:true});
assert.equal(prepared.status,0,prepared.stderr);sessionPath=prepared.stdout.trim();
const session=JSON.parse(await fs.readFile(sessionPath,'utf8')),folder=path.join(path.dirname(sessionPath),'nw-'+Date.now());await fs.mkdir(folder,{recursive:true});
const tracked=['data/System.json','data/Actors.json','data/Tilesets.json',`data/Map${String(session.mapId).padStart(3,'0')}.json`,'js/plugins.js','data/fusion/maps.json','data/fusion/collisions.json'];
const hash=async p=>{try{return createHash('sha256').update(await fs.readFile(path.join(project,p))).digest('hex');}catch(e){if(e.code==='ENOENT')return null;throw e;}};
const before=await Promise.all(tracked.map(hash));
const server=http.createServer();await new Promise(r=>server.listen(0,'127.0.0.1',r));const port=server.address().port;await new Promise(r=>server.close(r));
await fs.copyFile(path.join(project,'index.html'),path.join(folder,'index.html'));
for(const name of ['js','data','img','audio','fonts','movies','effects','css','icon','lib','locales','lang','character','native']){try{await fs.access(path.join(project,name));await fs.symlink(path.join(project,name),path.join(folder,name),'junction');}catch(e){if(e.code!=='ENOENT')throw e;}}
await fs.writeFile(path.join(folder,'package.json'),JSON.stringify({name:'ziap-map-playtest-check',main:'index.html',window:{show:false,width:1280,height:800},'chromium-args':`--remote-debugging-port=${port}`}));
const env={...process.env,ZIAP_ARENA_PLAYTEST:sessionPath};delete env.ZIAP_ARENA_PLAYTEST_PAYLOAD;
const child=spawn(executable,[folder,'test'],{cwd:project,env,stdio:['ignore','pipe','pipe'],windowsHide:true});let log='',socket;child.stdout.on('data',s=>log+=s);child.stderr.on('data',s=>log+=s);
const delay=ms=>new Promise(r=>setTimeout(r,ms));
try{
    let targets;for(let i=0;i<200;i++){try{targets=await(await fetch(`http://127.0.0.1:${port}/json/list`)).json();if(targets.some(t=>t.type==='page'&&t.url.includes('index.html')))break;}catch{}await delay(100);}
    assert(targets?.some(t=>t.type==='page'),'NW.js page missing: '+log.slice(-3000));
    socket=new WebSocket(targets.find(t=>t.type==='page'&&t.url.includes('index.html')).webSocketDebuggerUrl);await new Promise(r=>socket.onopen=r);
    let seq=0;const pending=new Map(),errors=[];socket.onmessage=e=>{const m=JSON.parse(e.data);if(m.id){pending.get(m.id)?.(m.result);pending.delete(m.id);}if(m.method==='Runtime.exceptionThrown')errors.push(m.params.exceptionDetails.exception?.description||m.params.exceptionDetails.text);};
    const send=(method,params={})=>new Promise(r=>{const id=++seq;pending.set(id,r);socket.send(JSON.stringify({id,method,params}));});
    const evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);return r.result.value;};
    await send('Runtime.enable');let status;
    for(let i=0;i<450;i++){status=await evaluate(`({state:window.ZiapArenaPlaytest?.status,error:String(window.ZiapArenaPlaytest?.error||''),scene:window.SceneManager?._scene?.constructor.name,loading:document.getElementById('errorPrinter')?.textContent})`);if(status.state==='running'||status.state==='failed'||status.loading)break;await delay(100);}
    assert.equal(status.state,'running',JSON.stringify({status,errors,log:log.slice(-4000)}));
    const actual=await evaluate(`({mapId:$gameMap.mapId(),x:$gamePlayer.x,y:$gamePlayer.y,direction:$gamePlayer.direction(),actor:$gameParty.leader().actorId(),level:$gameParty.leader().level,party:$gameParty._actors,switches:Object.fromEntries(Object.keys(ZiapArenaPlaytest.session.mapPreview.switches).map(id=>[id,$gameSwitches.value(+id)])),variables:Object.fromEntries(Object.keys(ZiapArenaPlaytest.session.mapPreview.variables).map(id=>[id,$gameVariables.value(+id)])),maps:!!FHD.FusionMaps?.planFor(),collision:window.FHD?.FusionCollisions?.status?.()})`);
    assert.equal(actual.mapId,session.mapId);assert.equal(actual.x,session.playerX);assert.equal(actual.y,session.playerY);assert.equal(actual.direction,session.direction);assert.equal(await evaluate(`$gamePlayer.isTransparent()`),false,'The tested character is visible');assert.deepEqual(actual.party,[session.mapPreview.actorId]);
    assert.deepEqual(actual.switches,session.mapPreview.switches);assert.deepEqual(actual.variables,session.mapPreview.variables);
    assert.equal(actual.level,await evaluate(`$dataActors[${session.mapPreview.actorId}].initialLevel`),'Native actor level, no arena loadout');
    if(session.mapPreview.mapsPath)assert(actual.maps,'Unsaved drawing uses the multi-tileset runtime');
    if(variant==='collisions'){
        assert.equal(actual.collision.shapes,1);assert.equal(actual.collision.draftHash,'unsaved-playtest');
        assert.equal(await evaluate(`$dataFusionCollisions.actors[${request.actorId}].body.radius`),11);
        assert.equal(await evaluate(`FHD.FusionCollisions.isLocalVisionFree({x:0,y:1},{x:3,y:1})`),false,'OFF preset enables the temporary wall');
        await evaluate(`$gameSwitches.setValue(1,true)`);assert.equal(await evaluate(`FHD.FusionCollisions.isLocalVisionFree({x:0,y:1},{x:3,y:1})`),true,'Changing switch releases the wall');
    }
    if(variant==='lighting'){
        assert.equal(await evaluate(`$dataMap.note.includes('ZIAP TEMP LIGHTING')`),true,'Unsaved lighting map loaded');
        await evaluate(`document.getElementById('ziap-lighting-capture').click()`);
        const capture=JSON.parse(await fs.readFile(path.join(path.dirname(sessionPath),'runtime.state.json'),'utf8'));assert.equal(capture.mapId,session.mapId);assert.equal(capture.switches[1],false);assert.equal(capture.variables[1],0);
        assert((await fs.stat(path.join(path.dirname(sessionPath),'runtime.lightmask.png'))).size>1000,'F7 still captures the real lightmask');
    }
    assert.equal(await evaluate('DataManager.saveGame(99)'),false,'Manual saving is disabled for this temporary session');
    const screenshot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(folder,'runtime.png'),Buffer.from(screenshot.data,'base64'));
    await fs.writeFile(path.join(folder,'report.json'),JSON.stringify({status,actual,errors},null,2));
    assert.deepEqual(await Promise.all(tracked.map(hash)),before,'Game data and plugin registry preserved');
    console.log(JSON.stringify({passed:true,variant,status,actual,errors,screenshot:path.join(folder,'runtime.png')},null,2));await evaluate('nw.App.quit()');
}catch(error){await fs.writeFile(path.join(folder,'failure.log'),log+'\n'+error.stack);throw error;}
finally{socket?.close();child.kill();}
