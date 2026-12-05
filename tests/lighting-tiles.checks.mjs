import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';

export async function checkTiles({evaluate,send,ready,mapId,tilesFixture}){
    const delay=ms=>new Promise(resolve=>setTimeout(resolve,ms));
    const digest=value=>createHash('sha256').update(value).digest('hex');
    const tilePoint=async(x,y)=>evaluate(`(()=>{ZiapLightingRuntime.navigation.moveTo((${x}+.5)*48,(${y}+.5)*48);const r=document.getElementById('stage').getBoundingClientRect();return{x:r.left+($gameMap.adjustX(${x})+.5)*48*r.width/Graphics.width,y:r.top+($gameMap.adjustY(${y})+.5)*48*r.height/Graphics.height};})()`);
    async function click(x,y){const p=await tilePoint(x,y);await send('Input.dispatchMouseEvent',{type:'mousePressed',...p,button:'left',buttons:1,clickCount:1});await send('Input.dispatchMouseEvent',{type:'mouseReleased',...p,button:'left',buttons:0,clickCount:1});}
    await evaluate(`document.querySelector('[data-tab="tile"]').click();document.getElementById('tile-new').click()`);
    const id=await evaluate(`+document.getElementById('tile-new-id').value`),count=await evaluate(`$dataMap.events.length`),sources=await evaluate(`ZiapLightingEditor.state.sources.length`);
    await evaluate(`document.getElementById('tile-new-color').value='#44ccff';document.getElementById('tile-new-radius').value='120';document.getElementById('tile-new-confirm').click()`);await ready(mapId);
    assert.equal(await evaluate(`$dataMap.events.length`),count+1,'A dedicated native helper is created automatically');
    assert.equal(await evaluate(`ZiapLightingEditor.state.sources.length`),sources,'Support helpers are hidden from event light sources');
    assert.equal(await evaluate(`document.getElementById('tile-id').value`),String(id));
    const cells=await evaluate(`(()=>{for(let y=5;y<$gameMap.height()-5;y++)for(let x=5;x<$gameMap.width()-6;x++)if($gameMap.regionId(x,y)===0&&$gameMap.regionId(x+1,y)===0)return[{x,y},{x:x+1,y}];})()`);assert(cells);
    await evaluate(`document.getElementById('tile-brush').click()`);
    for(const c of cells){await click(c.x,c.y);await ready(mapId);}
    assert.equal(await evaluate(`$gameMap.regionId(${cells[0].x},${cells[0].y})`),id);
    assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),2);
    await evaluate(`document.getElementById('undo').click()`);await ready(mapId);assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),1);
    await evaluate(`document.getElementById('redo').click()`);await ready(mapId);assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),2);
    const protectedCell=await evaluate(`(()=>{for(let y=0;y<$gameMap.height();y++)for(let x=0;x<$gameMap.width();x++){const n=$gameMap.regionId(x,y);if(n&&n!==${id})return{x,y,id:n};}})()`);
    if(protectedCell){await click(protectedCell.x,protectedCell.y);await ready(mapId);assert.equal(await evaluate(`$gameMap.regionId(${protectedCell.x},${protectedCell.y})`),protectedCell.id,'Existing regions are protected');}
    await evaluate(`document.getElementById('tile-inspect').click()`);await click(cells[0].x,cells[0].y);
    assert((await evaluate(`document.getElementById('tile-cell').textContent`)).includes(`Regione ${id}`));
    async function setLight(type){await evaluate(`document.getElementById('tile-light-type').value='${type}';document.getElementById('tile-light-type').dispatchEvent(new Event('change'))`);await delay(50);}
    for(const type of ['fire','glow','light']){await setLight(type);assert.equal(await evaluate(`$gameVariables.GetTileArray().filter(r=>+r.split(';')[1]===${id}).length`),1,'Changing type removes the old native rule');assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),2);}
    await evaluate(`document.getElementById('tile-enabled').checked=false;document.getElementById('tile-enabled').dispatchEvent(new Event('change'))`);assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),0);
    await evaluate(`document.getElementById('tile-enabled').checked=true;document.getElementById('tile-enabled').dispatchEvent(new Event('change'))`);assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),2);
    await evaluate(`document.getElementById('tile-radius-range').value='180';document.getElementById('tile-radius-range').dispatchEvent(new Event('input'))`);await delay(50);
    assert.equal(await evaluate(`+$gameVariables.GetLightTags()[0].split(';')[3]`),180);
    await evaluate(`document.getElementById('tile-erase').click()`);await click(cells[1].x,cells[1].y);await ready(mapId);assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),1);
    await evaluate(`document.getElementById('undo').click()`);await ready(mapId);assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),2);
    // Native tile lights render even with no ordinary light event, using the support helper.
    await evaluate(`window.__tileTest={map:structuredClone($dataMap),snapshot:ZiapLightingRuntime.snapshot(),camera:ZiapLightingRuntime.navigation.camera()}`);
    await evaluate(`(async()=>{const m=structuredClone($dataMap),e=m.events[${count}];e.id=1;m.events=[null,e];await ZiapLightingRuntime.loadMap(${mapId},m,{});ZiapLightingRuntime.state.playing=false;})()`);
    assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),2);
    assert.equal(await evaluate(`ZiapLightingRuntime.state.sprites._lightmask._sprites.length>0`),true,'The native mask is active on a tile-only map');
    await evaluate(`(async()=>{const t=window.__tileTest;await ZiapLightingRuntime.loadMap(${mapId},t.map,{runtime:t.snapshot},t.camera);delete window.__tileTest;})()`);
    await setLight('glow');
    await evaluate(`ZiapLightingRuntime.state.playing=false;for(let i=0;i<420;i++)ZiapLightingRuntime.tick(true);document.getElementById('tile-inspect').click()`);
    assert(await evaluate(`(()=>{const i=$gameMap.event(${count})._interpreter;return i.isRunning()&&i._index===4&&i._freezeChecker<20;})()`),'Native helper waits inside the loop instead of reaching the engine spin limit');
    const phase=await evaluate(`ZiapLightingRuntime.snapshot().tileGlowPhase`);assert(phase>10,'A noninitial glow phase is captured');
    const mask=await evaluate(`ZiapLightingRuntime.captureMask()`),view=await evaluate(`ZiapLightingEditor.exportViewState()`),detached=await evaluate(`ZiapLightingEditor.state.detached`);
    await evaluate(`document.getElementById('detach').click()`);
    for(let i=0;i<100;i++){if(await evaluate(`ZiapLightingEditor.state.detached`)!==detached)break;await delay(20);}
    await send('Page.reload');await ready(mapId);
    assert.equal(await evaluate(`ZiapLightingEditor.state.activeTab`),'tile');
    assert.equal(await evaluate(`document.getElementById('tile-id').value`),String(id));
    assert.equal(await evaluate(`ZiapLightingRuntime.snapshot().tileGlowPhase`),phase,'Native glow animation phase survives transfer');
    assert.equal(digest(await evaluate(`ZiapLightingRuntime.captureMask()`)),digest(mask),'Glow mask is identical after window transfer');
    assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),2);
    // Removal is restricted to the generated controller, with full undo support.
    await evaluate(`document.getElementById('tile-remove').click()`);await ready(mapId);assert.equal(await evaluate(`$dataMap.events[${count}]`),null);
    assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),0,'Removing the rule removes its rendered sources');
    await evaluate(`document.getElementById('undo').click()`);await ready(mapId);assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),2);
    const empty=await evaluate(`(()=>{for(let y=7;y<$gameMap.height()-5;y++)for(let x=7;x<$gameMap.width()-5;x++)if($gameMap.regionId(x,y)===0)return{x,y};})()`);
    await evaluate(`document.getElementById('tile-inspect').click()`);await click(empty.x,empty.y);
    await evaluate(`document.getElementById('tile-from-region').click();document.getElementById('tile-new-confirm').click()`);await ready(mapId);
    assert(await evaluate(`$gameMap.regionId(${empty.x},${empty.y})>0`),'Creation from a picked tile assigns its region immediately');
    assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),3);
    await evaluate(`document.getElementById('undo').click()`);await ready(mapId);assert.equal(await evaluate(`$gameMap.regionId(${empty.x},${empty.y})`),0);assert.equal(await evaluate(`ZiapLightingRuntime.tiles.count()`),2);
    console.log('PASS: guided tile creation, protected region brush/eraser, typed controls, type changes without duplicates, tile-only native mask, glow transfer and undo.');
}
