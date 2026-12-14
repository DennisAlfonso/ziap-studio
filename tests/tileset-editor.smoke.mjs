// Production page, real C# edit sessions, pointer input; all writes stay in .codex-temp.
import assert from 'node:assert/strict';
import fs from 'node:fs/promises';import path from 'node:path';import os from 'node:os';import http from 'node:http';import readline from 'node:readline';
import {spawn} from 'node:child_process';import{createHash}from'node:crypto';import{fileURLToPath}from'node:url';
const studio=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..'),original=path.resolve('../Fusion-Hexella-Dive'),project=path.join(studio,'.codex-temp/tilesets-tests/project'),output=path.dirname(project);
assert(project.startsWith(path.join(studio,'.codex-temp')+path.sep));
for(const rel of ['data/Tilesets.json','js/plugins.js','js/plugins/zenkaiDevPlugins/ZDP_FusionCollisions.js'])await fs.copyFile(path.join(original,rel),path.join(project,rel));
for(const rel of ['.ziap/tileset-collisions.draft.json','data/fusion/tileset-collisions.json'])await fs.unlink(path.join(project,rel)).catch(e=>{if(e.code!=='ENOENT')throw e;});
const hash=b=>createHash('sha256').update(b).digest('hex'),protectedFiles=['data/Tilesets.json','js/plugins.js','data/fusion/collisions.json'];
const originalHashes=await Promise.all(protectedFiles.map(async p=>[p,hash(await fs.readFile(path.join(original,p)))]));
const nativeBefore=JSON.parse(await fs.readFile(path.join(project,'data/Tilesets.json'),'utf8'));
const localBefore=await fs.readFile(path.join(project,'data/fusion/collisions.json'));
const host=spawn('dotnet',[path.join(studio,'tools/ZiapStudio.TilesetLab/bin/Debug/net8.0/ZiapStudio.TilesetLab.dll'),project,path.join(studio,'src/ZiapStudio/Assets/CollisionPreview/ZDP_FusionCollisions.js')],{stdio:['pipe','pipe','pipe'],windowsHide:true});
let waiter,hostErrors='';const reader=readline.createInterface({input:host.stdout});reader.on('line',line=>{const w=waiter;waiter=null;if(w){try{w.resolve(JSON.parse(line));}catch(e){w.reject(Error(line));}}});host.stderr.on('data',b=>hostErrors+=b);
let queue=Promise.resolve();function ask(m){const task=queue.then(()=>new Promise((resolve,reject)=>{waiter={resolve,reject};host.stdin.write(JSON.stringify(m)+'\n');}));queue=task.catch(()=>{});return task;}
const errors=[];
const server=http.createServer(async(req,res)=>{try{
    const u=new URL(req.url,'http://localhost');if(u.pathname==='/host'){let body='';for await(const b of req)body+=b;const reply=await ask(JSON.parse(body));res.setHeader('Content-Type','application/json');res.end(JSON.stringify(reply));return;}
    const shared=u.pathname.startsWith('/ui/'),game=u.pathname.startsWith('/project/'),base=shared?path.join(studio,'src/ZiapStudio/Assets'):game?project:path.join(studio,'src/ZiapStudio/Assets/TilesetEditor');
    const relative=decodeURIComponent(shared?u.pathname.slice(4):game?u.pathname.slice(9):u.pathname==='/'?'index.html':u.pathname.slice(1)),file=path.resolve(base,relative);if(!file.startsWith(base+path.sep))throw Error('Rejected path');let bytes=await fs.readFile(file);
    if(file.endsWith('index.html'))bytes=Buffer.from(bytes.toString().replaceAll('https://studio.ziap/','/ui/').replace('<head>',`<head><script>window.ZIAP_PROJECT_ROOT=location.origin+'/project/';window.ZIAP_TEST_HOST=async m=>{const r=await fetch('/host',{method:'POST',body:JSON.stringify(m)});const reply=await r.json();if(reply){if(['tileset','addTileset','undo','redo'].includes(m.type)){const change=ZiapTilesetEditor.receive({type:'state',state:reply.state});await ZiapTilesetEditor.receive(reply);await change;}else await ZiapTilesetEditor.receive(reply);}};</script>`));
    if(file.endsWith('tileset-editor.js'))bytes=Buffer.from(bytes.toString().replaceAll('https://studio.ziap/',`http://127.0.0.1:${server.address().port}/ui/`));
    res.setHeader('Content-Type',({'.html':'text/html','.js':'text/javascript','.css':'text/css','.json':'application/json','.png':'image/png','.svg':'image/svg+xml'})[path.extname(file)]||'application/octet-stream');res.end(bytes);
}catch(e){res.writeHead(404);res.end(String(e));}});
await new Promise(r=>server.listen(0,'127.0.0.1',r));const port=server.address().port,profile=await fs.mkdtemp(path.join(os.tmpdir(),'ziap-tilesets-'));
const browser=spawn('C:/Program Files/Google/Chrome/Application/chrome.exe',['--headless=new','--no-sandbox','--no-first-run','--enable-unsafe-swiftshader','--use-angle=swiftshader','--remote-debugging-port=0',`--user-data-dir=${profile}`,'about:blank'],{stdio:'ignore',windowsHide:true});
const delay=ms=>new Promise(r=>setTimeout(r,ms));let socket;
try{
    let dp;for(let i=0;i<200;i++){try{dp=+(await fs.readFile(path.join(profile,'DevToolsActivePort'),'utf8')).split('\n')[0];break;}catch{}await delay(50);}assert(dp);
    const page=(await(await fetch(`http://127.0.0.1:${dp}/json`)).json())[0];socket=new WebSocket(page.webSocketDebuggerUrl);await new Promise(r=>socket.onopen=r);
    let serial=0;const pending=new Map();socket.onmessage=e=>{const m=JSON.parse(e.data);if(m.id){const p=pending.get(m.id);pending.delete(m.id);if(p)m.error?p.reject(Error(JSON.stringify(m.error))):p.resolve(m.result);}if(m.method==='Runtime.exceptionThrown')errors.push(m.params.exceptionDetails.exception?.description||m.params.exceptionDetails.text);};
    const send=(method,params={})=>new Promise((resolve,reject)=>{const id=++serial;pending.set(id,{resolve,reject});socket.send(JSON.stringify({id,method,params}));});
    const evaluate=async expression=>{const r=await send('Runtime.evaluate',{expression,awaitPromise:true,returnByValue:true});if(r.exceptionDetails)throw Error(r.exceptionDetails.exception?.description||r.exceptionDetails.text);return r.result.value;};
    async function until(expression,label){for(let i=0;i<400;i++){if(await evaluate(expression))return;await delay(30);}throw Error(label+': '+await evaluate(`document.getElementById('notice')?.textContent`)+' '+hostErrors);}
    async function idle(){await until(`!!window.ZiapTilesetEditor?.state.data&&!ZiapTilesetEditor.state.loading&&!ZiapTilesetEditor.state.pending`,'Editor ready');}
    const state=()=>evaluate('ZiapTilesetEditor.state.data');
    async function click(selector){await evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);await idle();}
    async function selectImage(name){
        await evaluate(`(()=>{const name=${JSON.stringify(name)},tree=document.getElementById('image-picker-tree'),parts=name.split('/');for(let i=1;i<parts.length;i++){const folder=[...tree.querySelectorAll('[data-folder]')].find(row=>row.dataset.folder===parts.slice(0,i).join('/'));if(!folder)throw Error('Missing folder '+parts.slice(0,i).join('/'));if(folder.getAttribute('aria-expanded')==='false')folder.click();}const row=[...tree.querySelectorAll('[data-image-name]')].find(row=>row.dataset.imageName===name);if(!row)throw Error('Missing image '+name);row.click();})()`);
        await until(`!document.getElementById('image-picker-canvas').hidden||document.getElementById('image-picker-status').textContent!=='Caricamento…'`,'Image preview');
    }
    async function chooseImage(slot,name){await click('#image-slot-'+slot);await selectImage(name);await click('#image-picker-ok');}
    async function point(x,y){return evaluate(`(()=>{const r=document.getElementById('stage').getBoundingClientRect(),z=ZiapTilesetEditor.state.zoom;return{x:r.x+${x}*z,y:r.y+${y}*z}})()`);}
    async function drag(from,to){await send('Input.dispatchMouseEvent',{type:'mousePressed',...from,button:'left',clickCount:1});await send('Input.dispatchMouseEvent',{type:'mouseMoved',...to,button:'left',buttons:1});await send('Input.dispatchMouseEvent',{type:'mouseReleased',...to,button:'left',clickCount:1});await idle();}
    async function shot(name){await delay(100);const r=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(output,name+'.png'),Buffer.from(r.data,'base64'));}
    await send('Runtime.enable');await send('Page.enable');await send('Emulation.setDeviceMetricsOverride',{width:1540,height:1000,deviceScaleFactor:1,mobile:false});await send('Page.navigate',{url:`http://127.0.0.1:${port}/`});await idle();
    assert.equal(await evaluate(`document.querySelectorAll('[data-tileset-id]').length`),nativeBefore.filter(Boolean).length);
    await evaluate('ZiapTilesetEditor.chooseTileset(13)');await idle();
    const first=await evaluate(`ZiapTilesetAuthoring.layout(ZiapTilesetEditor.state.data.native[13],'A',48).records.find(r=>r.id>0)`);assert(first);
    const old=(await state()).native[13].flags[first.id]||0;
    await click('[data-native-tool="ladder"]');const center=await point(first.x+24,first.y+24);await drag(center,center);
    const edited=(await state()).native[13].flags[first.id];assert.equal(edited,old^32);assert((await state()).nativeDirty);
    await click('#undo');assert.equal((await state()).native[13].flags[first.id],old);await click('#redo');assert.equal((await state()).native[13].flags[first.id],edited);
    await shot('native');await click('#save');assert.equal((await state()).nativeDirty,false);
    const saved=JSON.parse(await fs.readFile(path.join(project,'data/Tilesets.json'),'utf8'));assert.equal(saved[13].flags[first.id],edited);assert.equal(saved[13].note,nativeBefore[13].note);
    const noFlags={...saved[13]},originalNoFlags={...nativeBefore[13]};delete noFlags.flags;delete originalNoFlags.flags;assert.deepEqual(noFlags,originalNoFlags);
    await click('button[data-mode="pixel"]');await click('[data-tool="rect"]');
    await drag(await point(8,30),await point(39,44));
    let pixel=(await state()).pixel.tilesets[13].tiles;assert.equal(pixel[first.id].movement.mode,'shapes');assert.deepEqual(pixel[first.id].movement.shapes[0],{type:'rect',x:8,y:30,width:32,height:15});
    const variants=await evaluate(`ZiapTilesetAuthoring.variants(${first.id})`);if(variants.length>1)assert.equal(pixel[variants[1]],undefined,'A single-variant edit must not affect its family');
    await click('#all-variants');await drag(await point(12,10),await point(20,18));pixel=(await state()).pixel.tilesets[13].tiles;assert(variants.every(id=>pixel[id]?.movement?.mode==='shapes'));
    await click('#all-variants');
    // Select two adjacent materials and draw across their boundary.
    const palette=await evaluate(`(()=>{const r=document.getElementById('palette').getBoundingClientRect();return{x:r.x,y:r.y};})()`);
    const records=await evaluate(`ZiapTilesetAuthoring.layout(ZiapTilesetEditor.state.data.native[13],'A',32).records.slice(0,2)`);
    await drag({x:palette.x+records[0].x+16,y:palette.y+records[0].y+16},{x:palette.x+records[1].x+16,y:palette.y+records[1].y+16});
    assert.equal(await evaluate('ZiapTilesetEditor.state.selection[0].length'),2);
    await drag(await point(36,20),await point(60,31));pixel=(await state()).pixel.tilesets[13].tiles;assert(pixel[records[0].id].movement.shapes.some(s=>s.x===36&&s.width===12));assert(pixel[records[1].id].movement.shapes.some(s=>s.x===0&&s.width===13));
    const movement=JSON.stringify(pixel[records[0].id].movement);
    await click('[data-channel="vision"]');await evaluate(`document.getElementById('collision-mode').value='clear';document.getElementById('collision-mode').dispatchEvent(new Event('change'))`);await idle();
    assert.equal((await state()).pixel.tilesets[13].tiles[records[0].id].vision.mode,'clear');assert.equal(JSON.stringify((await state()).pixel.tilesets[13].tiles[records[0].id].movement),movement);
    await evaluate(`document.getElementById('collision-mode').value='inherit';document.getElementById('collision-mode').dispatchEvent(new Event('change'))`);await idle();assert.equal((await state()).pixel.tilesets[13].tiles[records[0].id].vision,undefined);
    await click('[data-channel="movement"]');await shot('pixel-free');await click('#save');assert.equal((await state()).pixelDirty,false);assert.equal(await evaluate(`document.getElementById('publish').disabled`),true);
    await click('#install-bridge');assert((await state()).bridgeReady);await click('#publish');
    const runtime=JSON.parse(await fs.readFile(path.join(project,'data/fusion/tileset-collisions.json'),'utf8'));assert.equal(runtime.schema,'fusion.tileset-collisions/v1');assert(runtime.tilesets[13].tiles[records[0].id]);assert.deepEqual(await fs.readFile(path.join(project,'data/fusion/collisions.json')),localBefore);
    const safe=JSON.stringify((await state()).pixel);
    await evaluate(`ZIAP_TEST_HOST({type:'testMaker',running:true})`);await idle();assert((await state()).safety.blocked);assert.equal(await evaluate(`document.getElementById('save').disabled`),true);
    const rejected=await ask({type:'pixel',tilesetId:13,changes:{1:{movement:{mode:'clear',shapes:[]}}},revision:(await state()).revision});assert.equal(rejected.type,'error');assert.equal(JSON.stringify((await state()).pixel),safe);
    await evaluate(`ZIAP_TEST_HOST({type:'testMaker',running:false})`);await idle();assert((await state()).safety.blocked);await click('#revalidate');assert.equal((await state()).safety.blocked,false);
    await evaluate(`ZIAP_TEST_HOST({type:'reopen'})`);await idle();assert.deepEqual((await state()).pixel.tilesets,runtime.tilesets);
    // Authoring uses the production controls and real C# history/persistence.
    await click('#add-tileset');const newId=(await state()).native.length-1;
    assert.equal(await evaluate('ZiapTilesetEditor.state.tilesetId'),newId);assert.equal((await state()).mode,'native');
    assert.deepEqual((await state()).native[newId].tilesetNames,Array(9).fill(''));
    assert.match(await evaluate(`document.getElementById('asset-warnings').textContent`),/Tileset vuoto/);
    assert.equal(await evaluate(`document.querySelectorAll('#image-slots select').length`),0);
    assert.equal(await evaluate(`document.querySelectorAll('#image-slots button[data-image-slot]').length`),9);
    await click('#undo');assert.equal((await state()).native.length,newId);await click('#redo');
    await evaluate(`ZiapTilesetEditor.chooseTileset(${newId})`);await idle();
    for(const [id,value] of [['set-name','Tileset di prova'],['set-mode','0'],['set-note','<Test: note conservate>']]){
        await evaluate(`document.getElementById(${JSON.stringify(id)}).value=${JSON.stringify(value)};document.getElementById(${JSON.stringify(id)}).dispatchEvent(new Event('change'))`);await idle();
    }
    const image=(await state()).images.names[0];assert(image);
    const pickerRevision=(await state()).revision;
    await click('#image-slot-0');assert.equal(await evaluate(`document.getElementById('image-picker').dataset.selected`),'');
    assert.equal(await evaluate(`document.querySelector('#image-picker-tree [aria-selected="true"]').textContent`),'(Nessuno)');
    await selectImage(image);assert.equal(await evaluate(`document.getElementById('image-picker-canvas').hidden`),false);
    assert.equal((await state()).native[newId].tilesetNames[0],'');assert.equal((await state()).revision,pickerRevision);
    await click('#image-picker-cancel');assert.equal((await state()).native[newId].tilesetNames[0],'');
    assert.equal(await evaluate('document.activeElement.id'),'image-slot-0');
    await click('#image-slot-0');assert.equal(await evaluate(`document.getElementById('image-picker').dataset.selected`),'');
    await click('#image-picker-close');assert.equal((await state()).revision,pickerRevision);
    for(let slot=0;slot<9;slot++){
        await chooseImage(slot,image);
        assert.equal((await state()).native[newId].tilesetNames[slot],image);
    }
    await click('#undo');assert.equal((await state()).native[newId].tilesetNames[8],'');await click('#redo');assert.equal((await state()).native[newId].tilesetNames[8],image);
    const nested=(await state()).images.names.find(name=>name==='Mondo/World_A1')||(await state()).images.names.find(name=>name.includes('/'));assert(nested);
    await click('#image-slot-8');assert.equal(await evaluate(`document.getElementById('image-picker').dataset.selected`),image);
    await selectImage(nested);assert.equal((await state()).native[newId].tilesetNames[8],image);await shot('image-picker');
    await click('#image-picker-ok');assert.equal((await state()).native[newId].tilesetNames[8],nested);
    await click('#image-slot-8');assert.equal(await evaluate(`document.getElementById('image-picker').dataset.selected`),nested);
    assert.equal(await evaluate(`document.querySelector('#image-picker-tree [aria-selected="true"]').dataset.imageName`),nested);
    assert(await evaluate(`!!document.querySelector('#image-picker-tree [data-folder][aria-expanded="true"]')`));
    const noOpRevision=(await state()).revision;await click('#image-picker-ok');assert.equal((await state()).revision,noOpRevision);
    await click('#image-slot-8');await selectImage('');
    await send('Input.dispatchKeyEvent',{type:'keyDown',key:'Escape',code:'Escape',windowsVirtualKeyCode:27});await send('Input.dispatchKeyEvent',{type:'keyUp',key:'Escape',code:'Escape',windowsVirtualKeyCode:27});
    await until(`!document.getElementById('image-picker').open`,'Escape closes picker');assert.equal((await state()).native[newId].tilesetNames[8],nested);
    await click('#image-slot-8');const keyboardRevision=(await state()).revision;
    await evaluate(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:'z',ctrlKey:true,bubbles:true,cancelable:true}))`);assert.equal((await state()).revision,keyboardRevision);
    await evaluate(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:'Home',bubbles:true,cancelable:true}))`);assert.equal(await evaluate(`document.getElementById('image-picker').dataset.selected`),'');
    await evaluate(`document.activeElement.dispatchEvent(new KeyboardEvent('keydown',{key:'Enter',bubbles:true,cancelable:true}))`);await idle();assert.equal((await state()).native[newId].tilesetNames[8],'');
    await click('#undo');assert.equal((await state()).native[newId].tilesetNames[8],nested);
    await click('#image-slot-8');await selectImage(image);
    const imageAt=await evaluate(`(()=>{const row=[...document.querySelectorAll('#image-picker-tree [data-image-name]')].find(row=>row.dataset.imageName===${JSON.stringify(image)});row.scrollIntoView({block:'nearest'});const r=row.getBoundingClientRect();return{x:r.x+r.width/2,y:r.y+r.height/2}})()`);
    for(const clickCount of [1,2]){await send('Input.dispatchMouseEvent',{type:'mousePressed',...imageAt,button:'left',clickCount});await send('Input.dispatchMouseEvent',{type:'mouseReleased',...imageAt,button:'left',clickCount});}
    await until(`!document.getElementById('image-picker').open`,'Double click confirms image');await idle();assert.equal((await state()).native[newId].tilesetNames[8],image);
    await click('#undo');assert.equal((await state()).native[newId].tilesetNames[8],nested);
    const missingNames=[...(await state()).native[newId].tilesetNames];missingNames[0]='ZIAP_Missing_Outside';
    await evaluate(`ZIAP_TEST_HOST({type:'tileset',tilesetId:${newId},changes:{tilesetNames:${JSON.stringify(missingNames)}},revision:ZiapTilesetEditor.state.data.revision})`);await idle();
    assert.match(await evaluate(`document.getElementById('asset-warnings').textContent`),/ZIAP_Missing_Outside.png non trovato in/);
    assert((await evaluate(`document.getElementById('asset-warnings').textContent`)).includes(path.join(project,'img','tilesets')));
    assert.equal(await evaluate('ZiapTilesetEditor.state.loading'),false);assert.equal(await evaluate(`document.getElementById('save').disabled`),false);
    await click('#image-slot-0');await until(`document.getElementById('image-picker-status').textContent.includes('non trovato')`,'Missing picker image');
    assert.equal(await evaluate(`document.getElementById('image-picker').dataset.selected`),'ZIAP_Missing_Outside');await click('#image-picker-cancel');
    await click('[data-preview-slot="3"]');assert.equal(await evaluate('ZiapTilesetAuthoring.slot(ZiapTilesetEditor.state.selection[0][0])'),3);
    await click('[data-preview-slot="5"]');assert.equal(await evaluate('ZiapTilesetEditor.state.sheet'),'B');
    await shot('authoring-missing-image');
    // Repairing a resource and refreshing clears its warning without reopening.
    const sourcePath=path.join(project,'img/tilesets',image+'.png'),repairedPath=path.join(project,'img/tilesets/ZIAP_Missing_Outside.png');
    await fs.writeFile(repairedPath,'invalid image');
    try{
        await click('#refresh-images');assert.match(await evaluate(`document.getElementById('asset-warnings').textContent`),/non caricabile/);assert.equal(await evaluate('ZiapTilesetEditor.state.loading'),false);
        await fs.copyFile(sourcePath,repairedPath);await click('#refresh-images');assert(!/ZIAP_Missing_Outside/.test(await evaluate(`document.getElementById('asset-warnings').textContent`)));
    }
    finally{await fs.unlink(repairedPath);}
    await chooseImage(0,'');
    assert.equal((await state()).native[newId].tilesetNames[0],'');await click('#save');
    await evaluate(`ZIAP_TEST_HOST({type:'reopen'})`);await idle();
    const created=(await state()).native[newId];assert.equal(created.name,'Tileset di prova');assert.equal(created.mode,0);assert.equal(created.note,'<Test: note conservate>');assert.equal(created.tilesetNames[0],'');assert.equal(created.tilesetNames[8],nested);
    // Saving also commits a field that still has focus, including Ctrl+S.
    await evaluate(`const nameInput=document.getElementById('set-name');nameInput.focus();nameInput.value='Salvato senza blur';nameInput.dispatchEvent(new Event('input'))`);
    assert.equal(await evaluate(`document.getElementById('save').disabled`),false);await click('#save');
    assert.equal(JSON.parse(await fs.readFile(path.join(project,'data/Tilesets.json'),'utf8'))[newId].name,'Salvato senza blur');
    await evaluate(`const noteInput=document.getElementById('set-note');noteInput.focus();noteInput.value='Note con Ctrl+S';noteInput.dispatchEvent(new Event('input'));noteInput.dispatchEvent(new KeyboardEvent('keydown',{key:'s',ctrlKey:true,bubbles:true,cancelable:true}))`);await idle();
    assert.equal(JSON.parse(await fs.readFile(path.join(project,'data/Tilesets.json'),'utf8'))[newId].note,'Note con Ctrl+S');assert.equal((await state()).nativeDirty,false);
    const sizes=[];for(const width of [1100,900,600]){
        await send('Emulation.setDeviceMetricsOverride',{width,height:750,deviceScaleFactor:1,mobile:false});await delay(100);sizes.push(await evaluate(`({width:innerWidth,mainRight:document.querySelector('main').getBoundingClientRect().right,canvasWidth:document.getElementById('viewport').clientWidth})`));assert(sizes.at(-1).mainRight<=width+1);assert(sizes.at(-1).canvasWidth>200);
        if(width<=900)await click('#toggle-inspector');await click('#image-slot-8');
        await until(`!document.getElementById('image-picker-canvas').hidden`,'Responsive picker preview');
        assert(await evaluate(`(()=>{const r=document.getElementById('image-picker').getBoundingClientRect();return r.left>=0&&r.top>=0&&r.right<=innerWidth&&r.bottom<=innerHeight})()`));
        if(width===600)await shot('image-picker-compact');await click('#image-picker-cancel');if(width<=900)await click('#toggle-inspector');
    }
    await shot('compact');
    assert.deepEqual(errors,[],'Browser exceptions');assert.deepEqual(await Promise.all(protectedFiles.map(async p=>[p,hash(await fs.readFile(path.join(original,p)))])),originalHashes,'Original Fusion files must not change');
    const report={passed:true,nativeFlagsPreserved:true,strokeHistory:true,autotileScope:true,groupGeometry:true,inheritanceAndClear:true,realDraftAndPublication:true,bridgeInstall:true,makerSafety:true,reopen:true,blankIds:true,nineSheetAssignments:true,imagePicker:true,pickerPreselection:true,folderTreeAndPreview:true,pickerCancelAndEscape:true,metadataPersistence:true,missingImageWarning:true,resourceRefresh:true,sizes,errors};await fs.writeFile(path.join(output,'report.json'),JSON.stringify(report,null,2));console.log(JSON.stringify(report,null,2));
}finally{socket?.close();browser.kill();host.kill();server.close();if(path.dirname(profile)===path.resolve(os.tmpdir())&&path.basename(profile).startsWith('ziap-tilesets-'))await fs.rm(profile,{recursive:true,force:true,maxRetries:3,retryDelay:100}).catch(()=>{});}
