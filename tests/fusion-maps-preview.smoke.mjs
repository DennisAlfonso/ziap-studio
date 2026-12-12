// Real Studio preview pages + original MZ/PIXI/Community Lighting, isolated lab data.
import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import path from 'node:path';
import http from 'node:http';
import os from 'node:os';
import vm from 'node:vm';
import {createHash} from 'node:crypto';
import {spawn} from 'node:child_process';
import {fileURLToPath} from 'node:url';
const studio=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const lab=path.resolve(process.argv[2]||'.codex-temp/fusion-maps-lab'),project=path.join(lab,'project');
const fixture=JSON.parse(await fs.readFile(path.join(lab,'workspace.json'),'utf8'));
const map=fixture.maps[22].map,tilesets=JSON.parse(await fs.readFile(path.join(project,'data/Tilesets.json'),'utf8'));
const e={};vm.runInNewContext(await fs.readFile(path.join(project,'js/plugins.js'),'utf8'),e);
const light=e.$plugins.find(p=>p.name==='Community_Lighting_MZ'&&p.status),lightSource=await fs.readFile(path.join(project,'js/plugins/Community_Lighting_MZ.js'));
const lightWorkspace={projectPath:project,pluginName:light.name,pluginVersion:4.6,pluginHash:createHash('sha256').update(lightSource).digest('hex').toUpperCase(),parameters:light.parameters,
    visualPlugins:[],maps:[{id:22,name:'Laboratorio tileset',displayName:'022 · Laboratorio tileset',parentId:0,order:0}]};
const modes={arena:'ArenaPreview',lighting:'LightingPreview',collisions:'CollisionPreview',plain:null,encrypted:null},errors=[],requests=[];
const server=http.createServer(async(req,res)=>{
    try{
        const u=new URL(req.url,'http://localhost');
        if(u.pathname==='/host'){
            let body='';for await(const b of req)body+=b;const m=JSON.parse(body);let response=null;
            if(m.type==='ready'){
                if(m.mode==='lighting')response={type:'bootstrap',workspace:lightWorkspace};
                if(m.mode==='collisions')response={type:'bootstrap',workspace:{...fixture.workspace,maps:fixture.workspace.maps.filter(m=>m.id===22)}};
                if(m.mode==='arena')response={type:'loadScene',scene:{mapId:22,width:map.width,height:map.height,scrollType:0,tilesetId:13,tileWidth:48,tileHeight:48,tilesetNames:tilesets[13].tilesetNames,tilesetFlags:tilesets[13].flags,mapData:map.data,markers:[]}};
            }
            if(m.type==='loadMap')response=m.mode==='lighting'?{type:'map',mapId:22,map,sources:[],commands:[],tileRules:[]}:{type:'map',requestId:m.requestId,data:fixture.maps[22]};
            res.setHeader('Content-Type','application/json');res.end(JSON.stringify(response));return;
        }
        const segments=decodeURIComponent(u.pathname).split('/').filter(Boolean),mode=segments[0];
        const base=mode==='plain'||mode==='encrypted'?path.join(lab,'deploy-'+mode):mode==='project'?project:mode==='ui'?path.join(studio,'src/ZiapStudio/Assets'):path.join(studio,'src/ZiapStudio/Assets',modes[mode]||'missing');
        const file=path.resolve(base,segments.slice(1).join('/')||'index.html');
        if(!file.startsWith(base+path.sep))throw Error('Path rejected');requests.push(u.pathname);
        let content=await fs.readFile(file);
        if(file.endsWith('.html'))content=Buffer.from(content.toString().replaceAll('https://studio.ziap/','/ui/').replaceAll('https://project.ziap/','/project/').replace('<head>',`<head><script>
            window.ZIAP_PROJECT_ROOT=location.origin+'/project/';window.__messages=[];window.__listeners=[];
            window.chrome=window.chrome||{};window.chrome.webview={addEventListener:(name,cb)=>window.__listeners.push(cb),postMessage:async m=>{
                window.__messages.push(m);const r=await fetch('/host',{method:'POST',body:JSON.stringify({...m,mode:'${mode}'})});const result=await r.json();if(result)for(const cb of window.__listeners)cb({data:result});
            }};</script>`));
        if(file.endsWith('arena-preview.js'))content=Buffer.from(content.toString().replaceAll('https://project.ziap/',`http://127.0.0.1:${server.address().port}/project/`));
        if(file.endsWith('ZDP_FusionMaps.js'))content=Buffer.from(content.toString()+`\n{const configure=FHD.FusionMaps.configureTilemap;FHD.FusionMaps.configureTilemap=(tilemap,plan,...args)=>{window.__configuredSources=plan.sources.map(s=>s.id);return configure(tilemap,plan,...args);};}`);
        res.setHeader('Content-Type',({'.html':'text/html','.js':'text/javascript','.css':'text/css','.json':'application/json','.png':'image/png','.svg':'image/svg+xml'})[path.extname(file)]||'application/octet-stream');res.end(content);
    }catch(e){res.writeHead(404);res.end(String(e));}
});
await new Promise(r=>server.listen(0,'127.0.0.1',r));const port=server.address().port;
const profile=await fs.mkdtemp(path.join(os.tmpdir(),'ziap-fusion-maps-'));
const browser=spawn('C:/Program Files/Google/Chrome/Application/chrome.exe',['--headless=new','--no-sandbox','--no-first-run','--enable-unsafe-swiftshader','--use-angle=swiftshader','--remote-debugging-port=0',`--user-data-dir=${profile}`,'about:blank'],{stdio:'ignore',windowsHide:true});
const delay=ms=>new Promise(r=>setTimeout(r,ms));let socket;
try{
    let debugPort;for(let i=0;i<200;i++){try{debugPort=+(await fs.readFile(path.join(profile,'DevToolsActivePort'),'utf8')).split('\n')[0];break;}catch{}await delay(50);}
    assert(debugPort);const targets=await(await fetch(`http://127.0.0.1:${debugPort}/json/list`)).json();
    socket=new WebSocket(targets.find(t=>t.type==='page').webSocketDebuggerUrl);await new Promise(r=>socket.onopen=r);
    let serial=0;const pending=new Map();
    socket.onmessage=event=>{const m=JSON.parse(event.data);if(m.id){const p=pending.get(m.id);pending.delete(m.id);m.error?p.reject(Error(JSON.stringify(m.error))):p.resolve(m.result);}if(m.method==='Runtime.exceptionThrown')errors.push(m.params.exceptionDetails.exception?.description||m.params.exceptionDetails.text);};
    const send=(method,params={})=>new Promise((resolve,reject)=>{const id=++serial;pending.set(id,{resolve,reject});socket.send(JSON.stringify({id,method,params}));});
    const evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);return r.result.value;};
    await send('Runtime.enable');await send('Page.enable');await send('Emulation.setDeviceMetricsOverride',{width:1540,height:1000,deviceScaleFactor:1,mobile:false});
    const results=[];
    for(const mode of process.env.ZIAP_MAPS_PREVIEW_MODES?.split(',')||Object.keys(modes)){
        await send('Page.navigate',{url:`http://127.0.0.1:${port}/${mode}/`});let ready=false;
        for(let i=0;i<400;i++){
            ready=await evaluate(`(${mode==='plain'||mode==='encrypted'?`!!window.__deployment?.passed`:mode==='arena'?`window.__messages?.some(m=>m.type==='sceneLoaded')`:mode==='lighting'?`!!window.ZiapLightingRuntime?.state.sprites&&!window.ZiapLightingEditor?.state.loading`:`!!window.ZiapCollisionEditor?.state.scene&&!window.ZiapCollisionEditor.state.loading`})`);
            if(ready||errors.length)break;await delay(50);
        }
        assert(ready,mode+' failed: '+await evaluate(`JSON.stringify({body:document.body.innerText.slice(-2500),stage:window.__deploymentStage,plugins:window.PluginManager?._scripts,errors:window.DataManager?._errors,images:window.ImageManager&&Object.entries(ImageManager._cache).filter(([k,b])=>!b.isReady()).map(([k,b])=>[k,b._loadingState])})`)+JSON.stringify(errors));
        assert.deepEqual(await evaluate(mode==='arena'?'window.__configuredSources':'FHD.FusionMaps.planFor()?.sources.map(s=>s.id)'),[13,2,4]);
        if(mode!=='arena')assert.equal(await evaluate('$gameMap.terrainTag(10,3)'),3);
        if(mode==='collisions'){
            const cell=await evaluate('ZiapCollisionEditor.state.scene.inspectCell(5,3)');
            assert(cell.decisions.some(d=>!d.pass&&d.tilesetId===2));
        }
        if(mode==='lighting')assert(await evaluate('!!ZiapLightingRuntime.state.sprites._lightmask._maskBitmap'));
        await delay(150);
        const shot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(lab,mode+'.png'),Buffer.from(shot.data,'base64'));
        results.push({mode,sources:[13,2,4],passed:true});
    }
    assert.deepEqual(errors,[]);await fs.writeFile(path.join(lab,'preview-report.json'),JSON.stringify({results,errors,requests},null,2));
    console.log(JSON.stringify({results,errors},null,2));
}finally{socket?.close();browser.kill();server.close();}
