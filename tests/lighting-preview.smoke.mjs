import {playtestCatalog,checkMapPlaytestDialog} from './map-playtest-dialog.checks.mjs';
// Integration test against an installed Chromium and a real RPG Maker MZ project. No game files are written.
// node tests/lighting-preview.smoke.mjs D:/path/to/game [path/to/chrome.exe]
import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import path from 'node:path';
import os from 'node:os';
import http from 'node:http';
import { createHash } from 'node:crypto';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { checkNavigation } from './lighting-navigation.checks.mjs';
import { checkSourceOperations } from './lighting-source-operations.checks.mjs';
import { checkTiles } from './lighting-tiles.checks.mjs';
import { checkEditorUi } from './editor-ui.checks.mjs';

const project=path.resolve(process.argv[2]||'../Fusion-Hexella-Dive');
const browser=process.argv[3]||'C:/Program Files/Google/Chrome/Application/chrome.exe';
const studio=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const assets=path.join(studio,'src/ZiapStudio/Assets/LightingPreview');
const output=path.join(studio,'.codex-temp/lighting-tests');await fs.mkdir(output,{recursive:true});
const conditionsFixture=JSON.parse(await fs.readFile(process.env.ZIAP_LIGHTING_CONDITIONS_FIXTURE||path.join(studio,'tests/ZiapStudio.Services.Tests/bin/Debug/net8.0/lighting-conditions.fixture.json'),'utf8'));
const operationsFixture=JSON.parse(await fs.readFile(path.join(studio,'tests/ZiapStudio.Services.Tests/bin/Debug/net8.0/lighting-operations.fixture.json'),'utf8'));
const tilesFixture=JSON.parse(await fs.readFile(path.join(studio,'tests/ZiapStudio.Services.Tests/bin/Debug/net8.0/lighting-tiles.fixture.json'),'utf8'));
let clipboard=null,copySerial=0,controlledCopyIndex=0;
const whenStates=new Map();
const sourceUndo=[],sourceRedo=[];
const rulesKey=rules=>JSON.stringify(rules.map(r=>[r.kind,r.targetId,r.operator,r.value,r.letter]));
const registryText=await fs.readFile(path.join(project,'js/plugins.js'),'utf8');
const registry=JSON.parse(registryText.slice(registryText.indexOf('[')).trim().replace(/;$/,''));
const plugin=registry.find(p=>p.name==='Community_Lighting_MZ'&&p.status);assert(plugin);
const source=await fs.readFile(path.join(project,'js/plugins',plugin.name+'.js'));
const maps=(JSON.parse(await fs.readFile(path.join(project,'data/MapInfos.json'),'utf8'))).filter(m=>m&&m.id).map(m=>({...m,displayName:`${String(m.id).padStart(3,'0')} · ${m.name}`}));
const workspace={projectPath:project,pluginName:plugin.name,pluginVersion:source.toString().match(/Community\.Lighting\.version\s*=\s*([\d.]+)/)[1],pluginHash:createHash('sha256').update(source).digest('hex').toUpperCase(),parameters:plugin.parameters,maps,visualPlugins:[]};
const key=plugin.parameters['Note Tag Key'],tagRegex=new RegExp('<'+key+':[ ]*([^>]+)>','i');
const requests=[],runtimeErrors=[];
const workingMaps=new Map(),dirtyMaps=new Set();let rememberedView=null,detached=false;
async function workingMap(id){if(!workingMaps.has(id))workingMaps.set(id,JSON.parse(await fs.readFile(path.join(project,`data/Map${String(id).padStart(3,'0')}.json`),'utf8')));return workingMaps.get(id);}
function sourceActions(id,source){return{canDelete:source.pageIndex===null&&whenStates.has(`${id}:${source.eventId}`),deleteReason:'Eliminabile solo una fonte ZIAP dedicata senza altri contenuti.'};}
function mapMessage(id,map,selectedSourceKey,clearSelection=false){return{type:'map',mapId:id,map,sources:sources(map).map(source=>({...source,when:whenStates.get(`${id}:${source.eventId}`)||{supported:false,reason:'Evento esistente con altri contenuti.',conditions:[],lightId:null},actions:sourceActions(id,source)})),commands:commands(map),tileRules:tileRules(map),dirty:dirtyMaps.has(id),canUndo:dirtyMaps.has(id),canRedo:sourceRedo.length>0,selectedSourceKey,clearSelection};}
function tileRules(map){return commands(map).filter(c=>c.command==='tileLight').map(c=>({...c,eventName:map.events[c.eventId].name,managed:map.events[c.eventId].pages[c.pageIndex].list[0]?.parameters[0]==='ZIAP_TILE_LIGHT_V1',legacy:false}));}
function tileArgs(settings,old={brightness:'0'}){return{...old,tileType:settings.tileType,lightType:settings.lightType,id:String(settings.id),enabled:String(settings.enabled),color:settings.color,radius:String(settings.radius)};}
function rememberSourceOperation(id,map){sourceUndo.push({id,map:structuredClone(map),when:structuredClone([...whenStates])});sourceRedo.length=0;}
function sources(map){const result=[];for(let ei=0;ei<map.events.length;ei++){const event=map.events[ei];if(!event||event.pages[0]?.list[0]?.parameters[0]==='ZIAP_TILE_LIGHT_V1')continue;const add=(k,pageIndex,text)=>{const tag=text.match(tagRegex)?.[1].trim()||'';if(/^(light|fire|flashlight) /i.test(tag))result.push({key:k,eventId:event.id,eventName:event.name,pageIndex,tag});};add(`${ei}:note`,null,event.note);event.pages.forEach((p,pi)=>{if(p.list[0]?.code!==108)return;let count=1;while(p.list[count]?.code===408)count++;add(`${ei}:page:${pi}`,pi,p.list.slice(0,count).map(c=>c.parameters[0]).join('\n'));});}return result;}
function commands(map){const result=[];map.events.forEach((ev,ei)=>ev?.pages.forEach((p,pi)=>p.list.forEach((c,ci)=>{if(c.code===357&&c.parameters[0]==='Community_Lighting_MZ')result.push({key:`${ei}:${pi}:${ci}`,eventId:ev.id,pageIndex:pi,commandIndex:ci,command:c.parameters[1],arguments:c.parameters[3],indent:c.indent});})));return result;}
const mime={'.html':'text/html','.js':'text/javascript','.css':'text/css','.json':'application/json','.png':'image/png','.svg':'image/svg+xml'};
const server=http.createServer(async(req,res)=>{try{
    const target=new URL(req.url,'http://localhost');
    if(target.pathname==='/host'){
        let body='';for await(const data of req)body+=data;const m=JSON.parse(body);requests.push(m);
        let response=null;
        if(m.type==='mapPlaytest')response={type:'mapPlaytest',action:'load',catalog:await playtestCatalog(project)};
        if(m.type==='ready')response={type:'bootstrap',workspace,viewState:rememberedView,detached};
        if(m.type==='loadMap')response=mapMessage(m.mapId,await workingMap(m.mapId));
        if(m.type==='viewState')rememberedView=m.state;
        if(m.type==='toggleDetach'){rememberedView=m.viewState;detached=!detached;response={type:'windowState',detached};}
        if(m.type==='tag'){
            const map=await workingMap(m.mapId),[ei,kind,pi]=m.key.split(':'),event=map.events[+ei];
            const replace=text=>text.replace(tagRegex,()=>`<${key}: ${m.tag}>`);
            if(kind==='note')event.note=replace(event.note);else{const list=event.pages[+pi].list;let count=1;while(list[count]?.code===408)count++;const lines=replace(list.slice(0,count).map(c=>c.parameters[0]).join('\n')).split('\n');list.splice(0,count,...lines.map((line,i)=>({code:i?408:108,indent:0,parameters:[line]})));}
            dirtyMaps.add(m.mapId);response={type:'ack',dirty:true,canUndo:true,canRedo:false};
        }
        if(m.type==='command'){const map=await workingMap(m.mapId),[ei,pi,ci]=m.key.split(':').map(Number);Object.assign(map.events[ei].pages[pi].list[ci].parameters[3],m.arguments);dirtyMaps.add(m.mapId);response={type:'ack',dirty:true,canUndo:true,canRedo:false};}
        if(m.type==='addTileRule'){
            const map=await workingMap(m.mapId);rememberSourceOperation(m.mapId,map);const event=structuredClone(tilesFixture.event);event.id=map.events.length;event.pages[0].list[1].parameters[3]=tileArgs(m.settings);map.events.push(event);if(m.cell)map.data[(5*map.height+m.cell.y)*map.width+m.cell.x]=m.settings.id;dirtyMaps.add(m.mapId);
            response=mapMessage(m.mapId,map);response.selectedTileKey=`${event.id}:0:1`;
        }
        if(m.type==='setTileRule'){
            const map=await workingMap(m.mapId);rememberSourceOperation(m.mapId,map);const [ei,pi,ci]=m.key.split(':').map(Number),c=map.events[ei].pages[pi].list[ci];c.parameters[3]=tileArgs(m.settings,c.parameters[3]);dirtyMaps.add(m.mapId);response={type:'tileAck',tileRules:tileRules(map),requestId:m.requestId,dirty:true,canUndo:true,canRedo:false};
        }
        if(m.type==='removeTileRule'){
            const map=await workingMap(m.mapId);rememberSourceOperation(m.mapId,map);map.events[+m.key.split(':')[0]]=null;dirtyMaps.add(m.mapId);response=mapMessage(m.mapId,map);
        }
        if(m.type==='paintRegions'){
            const map=await workingMap(m.mapId);rememberSourceOperation(m.mapId,map);
            for(const c of m.cells){const i=(5*map.height+c.y)*map.width+c.x,old=map.data[i];if(m.eraseOnly!==null?old===m.eraseOnly:m.replace||old===0||old===m.regionId)map.data[i]=m.regionId;}
            dirtyMaps.add(m.mapId);response=mapMessage(m.mapId,map);
        }
        if(m.type==='copyLight'){
            const map=await workingMap(m.mapId),source=sources(map).find(s=>s.key===m.key),when=whenStates.get(`${m.mapId}:${source.eventId}`);
            clipboard={mapId:m.mapId,tag:when?.lightId?source.tag.slice(0,-when.lightId.length-1):source.tag,direction:m.direction,when:structuredClone(when),token:'copy-'+ ++copySerial};
            response={type:'copyReady',mapId:m.mapId,eventId:source.eventId,token:clipboard.token,requestId:m.requestId};
        }
        if(m.type==='pasteLight'){
            assert(clipboard&&clipboard.token===m.token&&clipboard.mapId===m.mapId);
            const map=await workingMap(m.mapId);rememberSourceOperation(m.mapId,map);
            const template=clipboard.when?.conditions.length?operationsFixture.controlledCopies[controlledCopyIndex++]:conditionsFixture.versions.find(v=>v.when.conditions.length===0);
            assert(template,'Native copy fixture is required');
            const event=structuredClone(template.event);Object.assign(event,{id:map.events.length,x:m.x,y:m.y});
            event.pages[0].image.direction=clipboard.direction||2;
            if(!clipboard.when?.conditions.length)event.note=`<${key}: ${clipboard.tag}>`;
            map.events.push(event);whenStates.set(`${m.mapId}:${event.id}`,template.when);dirtyMaps.add(m.mapId);response=mapMessage(m.mapId,map,`${event.id}:note`);
        }
        if(m.type==='deleteLight'){
            const map=await workingMap(m.mapId),source=sources(map).find(s=>s.key===m.key);assert(sourceActions(m.mapId,source).canDelete);
            rememberSourceOperation(m.mapId,map);map.events[source.eventId]=null;whenStates.delete(`${m.mapId}:${source.eventId}`);dirtyMaps.add(m.mapId);response=mapMessage(m.mapId,map,undefined,true);
        }
        if(m.type==='undo'||m.type==='redo'){
            const from=m.type==='undo'?sourceUndo:sourceRedo,to=m.type==='undo'?sourceRedo:sourceUndo,previous=from.pop();assert(previous&&previous.id===m.mapId);
            to.push({id:m.mapId,map:structuredClone(await workingMap(m.mapId)),when:structuredClone([...whenStates])});workingMaps.set(m.mapId,previous.map);whenStates.clear();for(const [id,when]of previous.when)whenStates.set(id,when);response=mapMessage(m.mapId,previous.map);
        }
        if(m.type==='addLight'){
            const map=await workingMap(m.mapId),template=conditionsFixture.versions.find(v=>v.when.conditions.length===0),event=structuredClone(template.event);
            event.id=map.events.length;event.x=m.x;event.y=m.y;map.events.push(event);whenStates.set(`${m.mapId}:${event.id}`,template.when);dirtyMaps.add(m.mapId);response=mapMessage(m.mapId,map,`${event.id}:note`);
        }
        if(m.type==='when'){
            const map=await workingMap(m.mapId),ei=+m.key.split(':')[0],event=map.events[ei];
            const version=conditionsFixture.versions.find(v=>rulesKey(v.when.conditions)===rulesKey(m.conditions));assert(version,'Use a native C# controller fixture for '+rulesKey(m.conditions));
            const replacement=structuredClone(version.event);Object.assign(replacement,{id:event.id,x:event.x,y:event.y});map.events[ei]=replacement;
            whenStates.set(`${m.mapId}:${event.id}`,version.when);dirtyMaps.add(m.mapId);response=mapMessage(m.mapId,map,m.key);
        }
        if(m.type==='attachLight'){
            const map=await workingMap(m.mapId),ei=map.events.findIndex(event=>event?.id===m.eventId),event=map.events[ei],sourceKey=m.pageIndex===null?`${ei}:note`:`${ei}:page:${m.pageIndex}`;
            if(!sources(map).some(source=>source.key===sourceKey)){
                const tag=`<${key}: light 150 #ffe599 B25>`;
                if(m.pageIndex===null)event.note+=(event.note?'\n':'')+tag;
                else{const list=event.pages[m.pageIndex].list;if(list[0]?.code===108){let count=1;while(list[count]?.code===408)count++;list.splice(count,0,{code:408,indent:0,parameters:[tag]});}else list.unshift({code:108,indent:0,parameters:[tag]});}
                dirtyMaps.add(m.mapId);
            }
            response=mapMessage(m.mapId,map,sourceKey);
        }
        res.setHeader('Content-Type','application/json');res.end(JSON.stringify(response));return;
    }
    const shared=target.pathname.startsWith('/ui/'),inProject=target.pathname.startsWith('/project/'),base=shared?path.join(studio,'src/ZiapStudio/Assets'):inProject?project:assets;
    const filename=path.resolve(base,'.'+decodeURIComponent(shared?target.pathname.slice(3):inProject?target.pathname.slice(8):target.pathname==='/'?'/index.html':target.pathname));
    if(!filename.startsWith(base+path.sep)){res.writeHead(403);res.end();return;}
    let content=await fs.readFile(filename);
    if(filename.endsWith('index.html'))content=Buffer.from(content.toString().replaceAll('https://studio.ziap/','/ui/'));
    if(filename.endsWith('index.html'))content=Buffer.from(content.toString().replace('<head>',`<head><script>window.ZIAP_PROJECT_ROOT=location.origin+'/project/';window.ZIAP_TEST_HOST=m=>fetch('/host',{method:'POST',body:JSON.stringify(m)}).then(r=>r.json()).then(m=>{if(m)return window.ZiapLightingEditor.receive(m);});</script>`));
    res.setHeader('Content-Type',mime[path.extname(filename)]||'application/octet-stream');res.end(content);
}catch(error){res.writeHead(404);res.end(error.message);}});
await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));
const port=server.address().port,profile=await fs.mkdtemp(path.join(os.tmpdir(),'ziap-lighting-chromium-'));
const child=spawn(browser,['--headless=new','--no-sandbox','--no-first-run','--no-default-browser-check','--enable-unsafe-swiftshader','--use-angle=swiftshader','--remote-debugging-port=0',`--user-data-dir=${profile}`,'about:blank'],{stdio:'ignore',windowsHide:true});
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
let socket;
try{
    let debugPort;
    for(let i=0;i<200;i++){try{debugPort=+(await fs.readFile(path.join(profile,'DevToolsActivePort'),'utf8')).split('\n')[0];break;}catch{}await delay(50);}
    assert(debugPort,'Chromium failed to start');
    const targets=await(await fetch(`http://127.0.0.1:${debugPort}/json/list`)).json();
    socket=new WebSocket(targets.find(t=>t.type==='page').webSocketDebuggerUrl);await new Promise(resolve=>socket.onopen=resolve);
    let seq=0;const pending=new Map();
    socket.onmessage=event=>{const msg=JSON.parse(event.data);if(msg.id){const p=pending.get(msg.id);pending.delete(msg.id);msg.error?p.reject(new Error(JSON.stringify(msg.error))):p.resolve(msg.result);}if(msg.method==='Runtime.exceptionThrown')runtimeErrors.push(msg.params.exceptionDetails.exception?.description||msg.params.exceptionDetails.text);};
    const send=(method,params={})=>new Promise((resolve,reject)=>{const id=++seq;pending.set(id,{resolve,reject});socket.send(JSON.stringify({id,method,params}));});
    const evaluate=async expression=>{const response=await send('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true});if(response.exceptionDetails)throw new Error(response.exceptionDetails.exception?.description||response.exceptionDetails.text);return response.result.value;};
    await send('Runtime.enable');await send('Page.enable');await send('Emulation.setDeviceMetricsOverride',{width:1510,height:950,deviceScaleFactor:1,mobile:false});
    await send('Page.navigate',{url:`http://127.0.0.1:${port}/`});
    async function ready(id){for(let i=0;i<400;i++){const r=await evaluate(`({ready:!!window.ZiapLightingRuntime?.state.sprites&&!window.ZiapLightingEditor?.state.loading,id:window.ZiapLightingEditor?.state.mapId,error:document.getElementById('loading')?.textContent})`);if(r.ready&&(!id||r.id===id))return;await delay(50);}throw new Error('Preview timeout: '+await evaluate(`document.getElementById('loading').textContent+' | '+document.getElementById('notice').textContent`));}
    await ready();
    await checkEditorUi({send,evaluate,output,mode:'lighting',width:1510,height:950});
    assert.deepEqual(await evaluate(`({version:Community.Lighting.version,width:Graphics.width,height:Graphics.height,mask:ZiapLightingRuntime.state.sprites._lightmask._maskBitmap.width})`),{version:4.6,width:1920,height:1080,mask:1952});
    for(const id of [7,8,9,28,69]){
        await evaluate(`document.getElementById('maps').value='${id}';document.getElementById('maps').dispatchEvent(new Event('change'))`);await ready(id);
        console.log(`Map ${id}: ${await evaluate(`document.getElementById('scene-status').textContent`)}; diagnostics: ${await evaluate(`ZiapLightingRuntime.state.diagnostics.length`)}`);
        if(id===7){await evaluate(`document.querySelector('[data-tab="tile"]').click()`);assert((await evaluate(`document.getElementById('tile-rule-list').textContent`)).includes('12 caselle'));assert.equal(await evaluate(`document.getElementById('tile-type').value`),'terrain');await evaluate(`document.querySelector('[data-tab="light"]').click()`);}
        if(id===28){
            await evaluate(`document.querySelector('[data-tab="tile"]').click()`);assert((await evaluate(`document.getElementById('tile-rule-list').textContent`)).includes('177 caselle'));
            await evaluate(`document.getElementById('tile-preview').click()`);assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),177);
            assert.equal(await evaluate(`document.getElementById('tile-remove').disabled`),true,'Existing gameplay events cannot be deleted as tile rules');
            await evaluate(`document.getElementById('tile-preview-clear').click();document.querySelector('[data-tab="light"]').click()`);
        }
    }
    const cuts=await evaluate(`(()=>{const b=new Bitmap(500,500);b.radialgradientFillRect(200,200,0,150,'#ffe599','#000000',false,.25,4);const c=b.context;const left=c.getImageData(120,200,1,1).data[3],right=c.getImageData(310,200,1,1).data[3];b.destroy();return{left,right};})()`);
    assert.equal(cuts.left,0);assert.equal(cuts.right,255);
    const finalMap=+(process.env.ZIAP_LIGHTING_TEST_MAP||8);
    await evaluate(`document.getElementById('map-search').value='${String(finalMap).padStart(3,'0')}';document.getElementById('map-search').dispatchEvent(new Event('input'))`);
    assert(await evaluate(`Array.from(document.getElementById('maps').options).some(o=>o.value==='${finalMap}')`),'Search accepts padded map IDs');
    await evaluate(`document.getElementById('maps').value='${finalMap}';document.getElementById('maps').dispatchEvent(new Event('change'))`);await ready(finalMap);
    await checkMapPlaytestDialog({evaluate,send,mode:'lighting'});
    const selected=await evaluate(`ZiapLightingEditor.state.selected?.key`);assert(selected);
    await evaluate(`document.getElementById('radius').value='237';document.getElementById('radius').dispatchEvent(new Event('input'));document.getElementById('direction').value='4';document.getElementById('direction').dispatchEvent(new Event('input'));ZiapLightingRuntime.state.playing=false;ZiapLightingRuntime.tick(false)`);
    assert.equal(await evaluate(`ZiapLightingRuntime.parse(ZiapLightingEditor.state.selected.tag).getLightRadius()`),237);
    assert.equal(await evaluate(`ZiapLightingRuntime.parse(ZiapLightingEditor.state.selected.tag).getLightDirection()`),4);
    await evaluate(`document.getElementById('brightness').value='25';document.getElementById('brightness').dispatchEvent(new Event('input'));document.getElementById('offset-x').value='0.25';document.getElementById('offset-x').dispatchEvent(new Event('input'));document.getElementById('offset-y').value='-0.5';document.getElementById('offset-y').dispatchEvent(new Event('input'));document.getElementById('color-hex').value='#ffe599';document.getElementById('color-hex').dispatchEvent(new Event('change'));ZiapLightingRuntime.tick(false)`);
    await delay(100);assert(requests.some(m=>m.type==='tag'&&m.tag.includes('237')&&m.tag.includes('d4')));
    const comparison=await evaluate(`(async()=>{const r=ZiapLightingRuntime;const blob=await(await fetch(r.capture())).blob();return r.compare(blob)})()`);
    assert.equal(comparison.changed,0,'A capture must compare identically with itself');
    await evaluate(`ZiapLightingRuntime.clearComparison()`);
    const before=await evaluate(`ZiapLightingRuntime.capture()`);await send('Emulation.setDeviceMetricsOverride',{width:1250,height:800,deviceScaleFactor:1,mobile:false});await delay(100);
    const after=await evaluate(`ZiapLightingRuntime.capture()`);assert.equal(before,after,'Resizing the editor must not change logical rendering');
    // Screen formats: the mask follows the chosen frame and 16:9 comes back identical.
    const pick=id=>evaluate(`(async()=>{const s=document.getElementById('screen-format');s.value='${id}';await s.onchange();return{width:Graphics.width,height:Graphics.height,canvas:document.getElementById('stage').width,mask:ZiapLightingRuntime.state.sprites._lightmask._maskBitmap.width,image:ZiapLightingRuntime.capture()}})()`);
    await evaluate(`ZiapLightingRuntime.state.playing=false`);
    const native=await pick('project'),wide=await pick('21x9'),tall=await pick('16x10'),back=await pick('project');
    assert.equal(wide.width,2560);assert.equal(wide.canvas,2560);assert(wide.mask>=2560,`mask ${wide.mask}`);
    assert.equal(tall.height,1200);assert.equal(back.width,native.width);assert.equal(back.canvas,native.width);
    await fs.writeFile(path.join(output,'format-21x9.png'),Buffer.from(wide.image.split(',')[1],'base64'));
    await checkNavigation({evaluate,send});
    await evaluate(`(async()=>{const r=ZiapLightingRuntime,snapshot=r.snapshot();await r.loadMap(${finalMap},$dataMap,{runtime:snapshot});r.state.playing=false;})()`);
    assert.equal(await evaluate(`ZiapLightingRuntime.state.diagnostics.length`),0,'Imported runtime state resolves partial initialization');
    const attachTarget=await evaluate(`$dataMap.events.find(event=>event&&!ZiapLightingEditor.state.sources.some(source=>source.eventId===event.id)&&$gameMap.event(event.id)?.page()?.trigger===0&&!$gameMap.event(event.id)._erased)?.id`);
    assert(attachTarget,'The fixture must contain an existing non-light event');
    const eventCount=await evaluate(`$dataMap.events.length`),sourceCount=await evaluate(`ZiapLightingEditor.state.sources.length`);
    await evaluate(`document.getElementById('attach-event').click();document.getElementById('event-picker').value='${attachTarget}';document.getElementById('event-picker').dispatchEvent(new Event('change'));document.getElementById('event-scope').value='note';document.getElementById('event-scope').dispatchEvent(new Event('change'));document.getElementById('confirm-event').click()`);await ready(finalMap);
    assert.equal(await evaluate(`$dataMap.events.length`),eventCount,'Attaching light must not create an event');
    assert.equal(await evaluate(`ZiapLightingEditor.state.sources.length`),sourceCount+1);
    assert.equal(await evaluate(`ZiapLightingEditor.state.selected.eventId`),attachTarget);
    await evaluate(`document.getElementById('attach-event').click();document.getElementById('event-picker').value='${attachTarget}';document.getElementById('event-picker').dispatchEvent(new Event('change'));document.getElementById('event-scope').value='note';document.getElementById('event-scope').dispatchEvent(new Event('change'))`);
    assert.equal(await evaluate(`document.getElementById('confirm-event').textContent`),'Seleziona luce esistente');
    await evaluate(`document.getElementById('confirm-event').click()`);await ready(finalMap);
    assert.equal(await evaluate(`ZiapLightingEditor.state.sources.length`),sourceCount+1,'Existing lights must not be duplicated');
    await evaluate(`ZiapLightingRuntime.state.playing=false;ZiapLightingRuntime.zoom(.75);ZiapLightingRuntime.navigation.moveTo(-100000,-100000);document.getElementById('grid').checked=true;document.getElementById('switches').value='{"42":true}';document.getElementById('markers').checked=false;ZiapLightingRuntime.tick(false);document.getElementById('detach').click()`);
    for(let i=0;i<100&&!detached;i++)await delay(20);assert(detached,'Detach must reach the native host');
    const transfer=structuredClone(rememberedView),expectedMask=await evaluate(`ZiapLightingRuntime.captureMask()`);
    await send('Page.reload');await ready(finalMap);
    assert.equal(await evaluate(`document.getElementById('detach').textContent`),'Riaggancia a ZIAP Studio');
    assert.equal(await evaluate(`ZiapLightingEditor.state.selected.key`),transfer.selectedKey);
    assert.equal(await evaluate(`ZiapLightingRuntime.state.playing`),false);
    assert.equal(await evaluate(`ZiapLightingRuntime.state.zoom`),.75);
    assert.deepEqual(await evaluate(`ZiapLightingRuntime.state.pan`),transfer.transfer.camera.pan,'Cropped frame navigation survives window transfer');
    assert.equal(await evaluate(`document.getElementById('switches').value`),'{"42":true}','Unapplied form drafts survive window transfer');
    assert.equal(await evaluate(`document.getElementById('grid').checked`),true);
    assert.equal(await evaluate(`document.getElementById('markers').checked`),false);
    assert.equal(await evaluate(`document.getElementById('save').disabled`),false,'The same unsaved map remains editable after detaching');
    const restoredMask=await evaluate(`ZiapLightingRuntime.captureMask()`);
    await fs.writeFile(path.join(output,'detach-before.png'),Buffer.from(expectedMask.split(',')[1],'base64'));
    await fs.writeFile(path.join(output,'detach-after.png'),Buffer.from(restoredMask.split(',')[1],'base64'));
    await fs.writeFile(path.join(output,'detach-state.json'),JSON.stringify({before:transfer,after:await evaluate(`ZiapLightingEditor.exportViewState()`)},null,2));
    assert.equal(createHash('sha256').update(restoredMask).digest('hex'),createHash('sha256').update(expectedMask).digest('hex'),'Window transfer preserves the light frame');
    await evaluate(`document.getElementById('detach').click()`);for(let i=0;i<100&&detached;i++)await delay(20);assert(!detached);
    await send('Page.reload');await ready(finalMap);
    assert.equal(await evaluate(`document.getElementById('detach').textContent`),'Sgancia da ZIAP Studio');
    assert.equal(await evaluate(`ZiapLightingEditor.state.selected.eventId`),attachTarget);
    assert.equal(await evaluate(`document.getElementById('add-condition').hidden`),true,'Gameplay events cannot author additional conditions');
    await checkSourceOperations({evaluate,send,ready,mapId:finalMap});
    if(finalMap===conditionsFixture.mapId){
        await evaluate(`window.ZIAP_TEST_HOST({type:'addLight',mapId:${finalMap},x:10,y:10})`);await ready(finalMap);
        const dedicated=await evaluate(`ZiapLightingEditor.state.selected.eventId`),untouchedEvent=await evaluate(`JSON.stringify($dataMap.events[1])`);
        const clickAdd=async()=>{await evaluate(`document.getElementById('add-condition').click()`);await ready(finalMap);};
        const change=async(index,selector,value)=>{await evaluate(`(()=>{const el=document.querySelectorAll('#when-rules .when-rule')[${index}].querySelector(${JSON.stringify(selector)});el.value=${JSON.stringify(String(value))};el.dispatchEvent(new Event('change'));})()`);await ready(finalMap);};
        const setInputs=async(switchValue,variableValue,selfValue)=>evaluate(`(()=>{ZiapLightingRuntime.state.playing=false;$gameSwitches.setValue(1,${switchValue});$gameVariables.setValue(1,${variableValue});$gameSelfSwitches.setValue([${finalMap},1,'A'],${selfValue});for(let i=0;i<4;i++)ZiapLightingRuntime.tick(true);return ZiapLightingRuntime.isEnabled($gameMap.event(${dedicated}));})()`);
        await clickAdd();
        assert.equal(await evaluate(`ZiapLightingRuntime.state.managedEvents.length`),1,'The native C# controller is recognized by the real-engine preview');
        assert.equal(await setInputs(false,0,false),false);assert.equal(await setInputs(true,0,false),true);
        await change(0,'select[aria-label^="Confronto"]','off');
        assert.equal(await setInputs(false,0,false),true);assert.equal(await setInputs(true,0,false),false);
        await change(0,'select[aria-label^="Confronto"]','on');
        await clickAdd();await change(1,'select[aria-label^="Tipo"]','variable');await change(1,'input','5');
        await clickAdd();await change(2,'select[aria-label^="Tipo"]','selfSwitch');
        assert.equal(await evaluate(`document.querySelectorAll('#when-rules .when-rule').length`),3);
        assert.equal(await evaluate(`document.getElementById('light-id').readOnly`),true,'Managed IDs are protected');
        assert.equal(await setInputs(false,5,true),false,'All conditions must be met');
        assert.equal(await setInputs(true,4,true),false);assert.equal(await setInputs(true,5,false),false);assert.equal(await setInputs(true,5,true),true);
        for(const [op,expected]of [['eq',true],['ne',false],['ge',true],['gt',false],['le',true],['lt',false]]){
            await change(1,'select[aria-label^="Confronto"]',op);assert.equal(await setInputs(true,5,true),expected,'Native variable comparison '+op);
        }
        await change(1,'select[aria-label^="Confronto"]','ge');
        await change(2,'select[aria-label^="Confronto"]','off');assert.equal(await setInputs(true,5,false),true);assert.equal(await setInputs(true,5,true),false);
        await change(2,'select[aria-label^="Confronto"]','on');
        await setInputs(true,5,true);
        await evaluate(`ZiapLightingEditor.state.scenario.runtime=ZiapLightingRuntime.snapshot()`);
        await change(1,'select[aria-label^="Confronto"]','ne');
        assert.equal(await evaluate(`ZiapLightingRuntime.isEnabled($gameMap.event(${dedicated}))`),false,'Editing conditions re-evaluates imported state immediately while paused');
        await change(1,'select[aria-label^="Confronto"]','ge');
        assert.equal(await evaluate(`ZiapLightingRuntime.isEnabled($gameMap.event(${dedicated}))`),true);
        await evaluate(`ZiapLightingEditor.state.scenario={}`);
        // Apply the same inputs through the actual Stato form as a user would.
        const scenarioCamera=await evaluate(`ZiapLightingRuntime.navigation.camera()`);
        await evaluate(`(async()=>{document.getElementById('switches').value='{"1":true}';document.getElementById('variables').value='{"1":5}';document.getElementById('self-switches').value='{"1,A":true}';await document.getElementById('apply-state').onclick();ZiapLightingRuntime.state.playing=false;})()`);
        assert.deepEqual(await evaluate(`ZiapLightingRuntime.navigation.camera()`),scenarioCamera,'Changing preview state preserves camera and canvas pan');
        assert.equal(await evaluate(`ZiapLightingRuntime.isEnabled($gameMap.event(${dedicated}))`),true);
        const mask=await evaluate(`ZiapLightingRuntime.captureMask()`);
        await evaluate(`document.getElementById('detach').click()`);for(let i=0;i<100&&!detached;i++)await delay(20);
        await send('Page.reload');await ready(finalMap);
        assert.equal(await evaluate(`document.querySelectorAll('#when-rules .when-rule').length`),3,'Conditions survive a detached window transfer');
        assert.equal(createHash('sha256').update(await evaluate(`ZiapLightingRuntime.captureMask()`)).digest('hex'),createHash('sha256').update(mask).digest('hex'),'Conditional light frame survives transfer');
        for(let count=3;count>0;count--){await evaluate(`document.querySelectorAll('#when-rules .when-rule')[${count-1}].querySelector('button').click()`);await ready(finalMap);}
        assert.equal(await evaluate(`$dataMap.events[${dedicated}].pages[0].trigger`),0,'Removing every rule restores the dedicated empty event');
        assert.equal(await evaluate(`$gameMap.event(${dedicated}).getLightId()`),0);
        assert.equal(await evaluate(`JSON.stringify($dataMap.events[1])`),untouchedEvent,'Referenced gameplay events are never rewritten');
        await evaluate(`window.ZIAP_TEST_HOST({type:'when',mapId:${finalMap},key:'${dedicated}:note',conditions:${JSON.stringify(conditionsFixture.versions.find(v=>v.when.conditions.length===3&&v.when.conditions[1].operator==='ge'&&v.when.conditions[2].kind==='selfSwitch'&&v.when.conditions[2].operator==='on').when.conditions)}})`);await ready(finalMap);
        assert.equal(await setInputs(true,5,true),true);
        await checkSourceOperations({evaluate,send,ready,mapId:finalMap,controlled:true});
    }
    await checkTiles({evaluate,send,ready,mapId:finalMap,tilesFixture});
    await evaluate(`document.querySelector('.inspector-scroll').scrollTop=0`);
    const sourceActionsScreenshot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(output,'preview.source-actions.png'),Buffer.from(sourceActionsScreenshot.data,'base64'));
    if(finalMap===conditionsFixture.mapId)await evaluate(`document.getElementById('when-conditions').scrollIntoView({block:'center'})`);
    const screenshot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(output,'preview.png'),Buffer.from(screenshot.data,'base64'));
    await fs.writeFile(path.join(output,'preview.state.json'),JSON.stringify(await evaluate(`ZiapLightingRuntime.snapshot()`),null,2));
    await fs.writeFile(path.join(output,'preview.game.png'),Buffer.from((await evaluate(`ZiapLightingRuntime.capture()`)).split(',')[1],'base64'));
    await fs.writeFile(path.join(output,'preview.lightmask.png'),Buffer.from((await evaluate(`ZiapLightingRuntime.captureMask()`)).split(',')[1],'base64'));
    await fs.writeFile(path.join(output,'preview.map.json'),JSON.stringify(await evaluate(`$dataMap`)));
    assert.deepEqual(runtimeErrors,[],'No uncaught browser errors');
    console.log('PASS: original rendering, live edits, attachment, native switch/variable/cross-event Self Switch conditions, event protection, window transfer and logical resolution.');
    console.log('Screenshot: '+path.join(output,'preview.png'));
}finally{
    if(runtimeErrors.length)console.error(runtimeErrors.join('\n'));
    socket?.close();child.kill();server.close();
    // Temporary browser profiles are retained for failure diagnosis and removed by OS temp cleanup.
}
