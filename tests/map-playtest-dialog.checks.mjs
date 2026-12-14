import assert from 'node:assert/strict';import fs from 'node:fs/promises';import path from 'node:path';
// Read-only catalog for the two renderer tests. Persistence is exercised by the C# drawing host.
export async function playtestCatalog(project){
    const system=JSON.parse(await fs.readFile(path.join(project,'data/System.json'),'utf8')),actors=JSON.parse(await fs.readFile(path.join(project,'data/Actors.json'),'utf8'));
    return {hash:null,presets:[],actors:actors.filter(Boolean).map(a=>({id:a.id,name:a.name})),defaultActorId:system.partyMembers[0],switchNames:system.switches,variableNames:system.variables};
}
export async function checkMapPlaytestDialog({evaluate,send,mode}){
    const delay=ms=>new Promise(r=>setTimeout(r,ms));
    await evaluate(`document.getElementById('map-playtest').click()`);
    for(let i=0;i<200&&!await evaluate(`!!document.querySelector('#map-playtest-dialog[open]')&&!document.getElementById('mpt-launch').disabled`);i++)await delay(30);
    assert(await evaluate(`!!document.querySelector('#map-playtest-dialog[open]')&&!document.getElementById('mpt-launch').disabled`),mode+' shared dialog loads');
    assert(await evaluate(`document.getElementById('mpt-actor').options.length>0`));
    const before=await evaluate(`JSON.stringify(${mode==='lighting'?'ZiapLightingEditor.state.map':'ZiapCollisionEditor.state.map'})`);
    await evaluate(`document.querySelector('#map-playtest-dialog [data-action="pick"]').click()`);
    const p=await evaluate(`(()=>{const r=document.getElementById('viewport').getBoundingClientRect();return{x:r.x+r.width/2,y:r.y+r.height/2};})()`);
    await send('Input.dispatchMouseEvent',{type:'mousePressed',...p,button:'left',clickCount:1});await send('Input.dispatchMouseEvent',{type:'mouseReleased',...p,button:'left',clickCount:1});
    assert(await evaluate(`document.getElementById('map-playtest-dialog').open`),mode+' picking returns to dialog');
    assert(await evaluate(`+document.getElementById('mpt-x').value>=0&&+document.getElementById('mpt-x').value<=+document.getElementById('mpt-x').max`));
    assert.equal(await evaluate(`JSON.stringify(${mode==='lighting'?'ZiapLightingEditor.state.map':'ZiapCollisionEditor.state.map'})`),before,'Picking does not edit the map');
    await send('Input.dispatchKeyEvent',{type:'keyDown',key:'Escape',code:'Escape',windowsVirtualKeyCode:27});await send('Input.dispatchKeyEvent',{type:'keyUp',key:'Escape',code:'Escape',windowsVirtualKeyCode:27});
    await delay(50);assert.equal(await evaluate(`document.getElementById('map-playtest-dialog').open`),false);
    console.log('PASS: shared map playtest dialog, actor catalog and map-position picking in '+mode+'.');
}
