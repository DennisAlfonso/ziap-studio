// Runs the real game (all configured plugins) in a hidden NW.js window using a temporary map snapshot.
// node tests/lighting-runtime.reference.mjs <game> <nw.exe>
import fs from 'node:fs/promises';
import path from 'node:path';
import http from 'node:http';
import {spawn} from 'node:child_process';
import {pathToFileURL,fileURLToPath} from 'node:url';
import assert from 'node:assert/strict';
const studio=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..');
const project=path.resolve(process.argv[2]),executable=process.argv[3];
const output=path.join(studio,'.codex-temp/lighting-tests');
const folder=path.join(output,'reference',String(Date.now()));await fs.mkdir(folder,{recursive:true});
const snapshot=JSON.parse(await fs.readFile(path.join(output,'preview.state.json'),'utf8'));
const frozen=process.env.ZIAP_LIGHTING_REFERENCE_LIVE!=='1';
const dummy=http.createServer();await new Promise(resolve=>dummy.listen(0,'127.0.0.1',resolve));const port=dummy.address().port;await new Promise(resolve=>dummy.close(resolve));
await fs.copyFile(path.join(project,'index.html'),path.join(folder,'index.html'));
for(const name of ['js','data','img','audio','fonts','movies','effects','css','icon','lib','locales','lang','character','native']){
 try{await fs.access(path.join(project,name));await fs.symlink(path.join(project,name),path.join(folder,name),'junction');}catch(error){if(!['ENOENT','EEXIST'].includes(error.code))throw error;}
}
await fs.writeFile(path.join(folder,'package.json'),JSON.stringify({name:'ziap-lighting-reference',main:'index.html',window:{show:false,width:1920,height:1080},'chromium-args':`--force-color-profile=srgb --remote-debugging-port=${port}`}));
const session={schemaVersion:1,sessionId:'lighting-reference',expiresAt:new Date(Date.now()+900000).toISOString(),arenaId:'lighting-preview',mode:'mapOnly',mapId:snapshot.mapId,playerX:snapshot.playerX,playerY:snapshot.playerY,direction:snapshot.direction,
 lightingPreview:{mapPath:path.join(output,'preview.map.json'),statePath:path.join(output,'preview.state.json'),outputPath:folder,freeze:frozen}};
const sessionPath=path.join(folder,'session.json');await fs.writeFile(sessionPath,JSON.stringify(session));
const env={...process.env,ZIAP_ARENA_PLAYTEST:sessionPath};delete env.ZIAP_ARENA_PLAYTEST_PAYLOAD;
const processHandle=spawn(executable,[folder,'test'],{cwd:project,env,stdio:['ignore','pipe','pipe'],windowsHide:true});
let log='';processHandle.stdout.on('data',s=>log+=s);processHandle.stderr.on('data',s=>log+=s);
const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));let socket;
try{
 let targets;for(let i=0;i<200;i++){try{targets=await(await fetch(`http://127.0.0.1:${port}/json/list`)).json();if(targets.some(t=>t.type==='page'&&t.url.includes('index.html')))break;}catch{}await delay(100);}
 assert(targets?.some(t=>t.type==='page'),'NW.js did not expose a page: '+log.slice(-2000));
 socket=new WebSocket(targets.find(t=>t.type==='page'&&t.url.includes('index.html')).webSocketDebuggerUrl);await new Promise(resolve=>socket.onopen=resolve);let seq=0;const pending=new Map();const errors=[],network=[],requestUrls=new Map();
 socket.onmessage=e=>{const m=JSON.parse(e.data);if(m.id){pending.get(m.id)?.(m.result);pending.delete(m.id);}if(m.method==='Runtime.exceptionThrown')errors.push(m.params.exceptionDetails.exception?.description||m.params.exceptionDetails.text);if(m.method==='Network.requestWillBeSent')requestUrls.set(m.params.requestId,m.params.request.url);if(m.method==='Network.loadingFailed')network.push({url:requestUrls.get(m.params.requestId),error:m.params.errorText});};
 const send=(method,params={})=>new Promise(resolve=>{const id=++seq;pending.set(id,resolve);socket.send(JSON.stringify({id,method,params}));});
 const evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});if(r.exceptionDetails)throw new Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);return r.result.value;};
 await send('Runtime.enable');await send('Network.enable');
 let status;for(let i=0;i<450;i++){
  status=await evaluate(`({state:window.ZiapArenaPlaytest?.status,error:String(window.ZiapArenaPlaytest?.error||''),scene:window.SceneManager?._scene?.constructor.name,loading:document.getElementById('errorPrinter')?.textContent})`);
  if(status.state==='running')break;if(status.state==='failed'||status.loading)break;await delay(100);
 }
 assert.equal(status.state,'running',JSON.stringify({status,errors,network,book:await evaluate(`({file:window.$dataBooks?._bookFile,parameter:window.TAA?.bm.Parameters.JsonConfig.File})`),log:log.slice(-2000)}));
 await delay(1200);
 await evaluate(`document.getElementById('ziap-lighting-capture').click()`);
 for(let i=0;i<100;i++){try{await fs.stat(path.join(folder,'runtime.png'));break;}catch{}await delay(100);}
 const png=await fs.readFile(path.join(folder,'runtime.png'));assert(png.length>1000);
 const expected=(await fs.readFile(path.join(output,'preview.lightmask.png'))).toString('base64');
 const comparison=await evaluate(`(async()=>{const image=new Image();image.src='data:image/png;base64,${expected}';await image.decode();const mask=SceneManager._scene._spriteset._lightmask._maskBitmap;const c=document.createElement('canvas');c.width=image.width;c.height=image.height;const context=c.getContext('2d');context.drawImage(image,0,0);const a=context.getImageData(0,0,c.width,c.height).data,b=mask.context.getImageData(0,0,mask.width,mask.height).data;let above2=0,maxError=0;for(let i=0;i<a.length;i+=4){let d=0;for(let k=0;k<4;k++)d=Math.max(d,Math.abs(a[i+k]-b[i+k]));if(d>2)above2++;maxError=Math.max(maxError,d);}return{width:mask.width,height:mask.height,above2,maxError};})()`);
 const conditions=await evaluate(`(()=>{
  const reports=[];
  for(const event of $gameMap.events()){
   const list=event.page()?.list,text=list?.[0]?.parameters?.[0];
   if(typeof text!=='string'||!text.startsWith('ZIAP_LIGHT_CONDITIONS_V1 '))continue;
   const metadata=JSON.parse(text.slice('ZIAP_LIGHT_CONDITIONS_V1 '.length));
   const satisfy=(rule,pass)=>{
    if(rule.kind==='switch')$gameSwitches.setValue(rule.targetId,(rule.operator==='on')===pass);
    else if(rule.kind==='selfSwitch')$gameSelfSwitches.setValue([$gameMap.mapId(),rule.targetId,rule.letter],(rule.operator==='on')===pass);
    else {const offsets={eq:[0,1],ne:[1,0],ge:[0,-1],gt:[1,0],le:[0,1],lt:[-1,0]};$gameVariables.setValue(rule.targetId,rule.value+offsets[rule.operator][pass?0:1]);}
   };
   for(let fail=-1;fail<metadata.conditions.length;fail++){
    metadata.conditions.forEach(rule=>satisfy(rule,true));if(fail>=0)satisfy(metadata.conditions[fail],false);
    const interpreter=new Game_Interpreter();interpreter.setup(list,event.eventId());interpreter.update();
    const index=$gameVariables.GetLightArrayId().indexOf(metadata.lightId);
    reports.push({eventId:event.eventId(),failedCondition:fail,actual:!!$gameVariables.GetLightArrayState()[index],expected:fail<0});
   }
  }
  return reports;
 })()`);
 for(const condition of conditions)assert.equal(condition.actual,condition.expected,'Full-game native condition mismatch: '+JSON.stringify(condition));
 const tileControllers=await evaluate(`(()=>{
  const reports=[];
  for(const event of $gameMap.events()){
   const list=event.page()?.list;if(list?.[0]?.parameters?.[0]!=='ZIAP_TILE_LIGHT_V1')continue;
   const original=PluginManager.callCommand;let calls=0;
   PluginManager.callCommand=function(self,name,command,args){if(self._eventId===event.eventId()&&command==='tileLight')calls++;return original.call(this,self,name,command,args);};
   try{const interpreter=new Game_Interpreter();interpreter.setup(list,event.eventId());for(let frame=0;frame<181;frame++){Graphics.frameCount++;interpreter.update();}reports.push({eventId:event.eventId(),calls,waiting:interpreter._waitCount>0,running:interpreter.isRunning()});}finally{PluginManager.callCommand=original;}
  }
  return reports;
 })()`);
 for(const controller of tileControllers){assert.equal(controller.calls,1,'Tile rule is applied once on map entry');assert(controller.waiting&&controller.running,'Tile controller must remain in its native wait loop');}
 await fs.writeFile(path.join(folder,'tile-controllers.json'),JSON.stringify(tileControllers,null,2));
 await fs.writeFile(path.join(folder,'report.json'),JSON.stringify({status,errors,comparison,conditions,geometry:await evaluate(`({width:Graphics.width,height:Graphics.height,tileWidth:$gameMap.tileWidth(),tileHeight:$gameMap.tileHeight(),screenTileX:$gameMap.screenTileX(),screenTileY:$gameMap.screenTileY(),displayX:$gameMap.displayX(),displayY:$gameMap.displayY()})`),log:log.slice(-5000)},null,2));
 if(frozen)assert.equal(comparison.above2,0,'Lightmask differs from the actual game beyond 2/255 raster rounding: '+JSON.stringify(comparison));
 console.log(frozen?'PASS: real NW.js game started with all plugins; captured PNG/state; lightmask parity: '+JSON.stringify(comparison):'PASS: live map started with all plugins and events; runtime image and state captured.');
 if(conditions.length)console.log('PASS: '+conditions.length+' native lighting condition cases with the full game plugin stack.');
 console.log(path.join(folder,'runtime.png'));
 await evaluate(`nw.App.quit()`);
}catch(error){await fs.writeFile(path.join(folder,'failure.log'),log+'\n'+error.stack);throw error;}
finally{socket?.close();processHandle.kill();}
