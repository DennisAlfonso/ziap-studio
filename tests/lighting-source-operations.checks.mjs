import assert from 'node:assert/strict';

export async function checkSourceOperations({ evaluate, send, ready, mapId, controlled = false }) {
    const delay = ms => new Promise(resolve => setTimeout(resolve, ms));
    const original = await evaluate(`({key:ZiapLightingEditor.state.selected.key,id:ZiapLightingEditor.state.selected.eventId,tag:ZiapLightingEditor.state.selected.tag,when:ZiapLightingEditor.state.selected.when,event:JSON.stringify($dataMap.events[ZiapLightingEditor.state.selected.eventId]),count:$dataMap.events.length})`);
    const key = async(key, extra={}) => evaluate(`document.body.dispatchEvent(new KeyboardEvent('keydown',{key:${JSON.stringify(key)},bubbles:true,cancelable:true,...${JSON.stringify(extra)}}))`);
    async function pendingCopy() {
        for(let i=0;i<100;i++){if(await evaluate(`!!ZiapLightingEditor.state.pendingCopy`))return;await delay(20);}
        throw new Error('Copy acknowledgement did not arrive');
    }
    async function selectOriginal(){await evaluate(`document.querySelector('[data-key="${original.key}"]').click();document.activeElement?.blur();window.getSelection()?.removeAllRanges()`);}
    async function place(x,y) {
        const point=await evaluate(`(()=>{const r=ZiapLightingRuntime;r.navigation.moveTo((${x}+.5)*$gameMap.tileWidth(),(${y}+.5)*$gameMap.tileHeight());const c=document.getElementById('stage').getBoundingClientRect();return{x:c.left+($gameMap.adjustX(${x})+.5)*$gameMap.tileWidth()*c.width/Graphics.width,y:c.top+($gameMap.adjustY(${y})+.5)*$gameMap.tileHeight()*c.height/Graphics.height};})()`);
        await send('Input.dispatchMouseEvent',{type:'mousePressed',...point,button:'left',buttons:1,clickCount:1});
        await send('Input.dispatchMouseEvent',{type:'mouseReleased',...point,button:'left',buttons:0,clickCount:1});await ready(mapId);
    }
    if(!controlled){
        assert.equal(await evaluate(`document.getElementById('delete-light').disabled`),true,'Existing gameplay events are protected');
        await key('Delete');assert.equal(await evaluate(`JSON.stringify($dataMap.events[${original.id}])`),original.event);
    }
    // Esc must cancel even before the asynchronous copy acknowledgement is delivered.
    await evaluate(`document.getElementById('copy-light').click();document.body.dispatchEvent(new KeyboardEvent('keydown',{key:'Escape',bubbles:true}))`);
    await delay(60);assert.equal(await evaluate(`ZiapLightingEditor.state.pendingCopy`),null);assert.equal(await evaluate(`ZiapLightingRuntime.state.placing`),false);
    await evaluate(`document.getElementById('copy-light').click()`);await pendingCopy();
    assert.equal(await evaluate(`$dataMap.events.length`),original.count,'Copying alone does not create an event');
    await place(12,12);
    const copied=await evaluate(`({id:ZiapLightingEditor.state.selected.eventId,tag:ZiapLightingEditor.state.selected.tag,when:ZiapLightingEditor.state.selected.when})`);
    assert.equal(copied.id,original.count);assert.equal(await evaluate(`$dataMap.events[${copied.id}].x`),12);assert.equal(await evaluate(`$dataMap.events[${copied.id}].y`),12);
    assert.equal(await evaluate(`JSON.stringify($dataMap.events[${original.id}])`),original.event,'The source event is preserved');
    assert.equal(await evaluate(`document.getElementById('delete-light').disabled`),false);
    if(controlled){
        assert.notEqual(copied.when.lightId,original.when.lightId,'Copied controllers use independent light IDs');
        assert.deepEqual(copied.when.conditions,original.when.conditions);
        assert.equal(await evaluate(`ZiapLightingRuntime.isEnabled($gameMap.event(${copied.id}))`),true);
        await evaluate(`ZiapLightingRuntime.command('activateById',{id:${JSON.stringify(original.when.lightId)},enabled:'false'});ZiapLightingRuntime.tick(false)`);
        assert.equal(await evaluate(`ZiapLightingRuntime.isEnabled($gameMap.event(${copied.id}))`),true,'Switching the original ID does not disable its copy');
        await evaluate(`ZiapLightingRuntime.command('activateById',{id:${JSON.stringify(original.when.lightId)},enabled:'true'});ZiapLightingRuntime.tick(false)`);
    }else{
        assert.equal(copied.tag,original.tag);
        assert.deepEqual(await evaluate(`$dataMap.events[${copied.id}].pages[0].list.map(c=>c.code)`),[108,0],'Gameplay commands are never duplicated');
    }
    await evaluate(`document.getElementById('raw-tag').focus();document.getElementById('raw-tag').dispatchEvent(new KeyboardEvent('keydown',{key:'Delete',bubbles:true}))`);
    assert.equal(await evaluate(`!!$dataMap.events[${copied.id}]`),true,'Delete inside an input never deletes an event');
    await evaluate(`document.activeElement.blur()`);
    if(controlled)await key('Delete');else await evaluate(`document.getElementById('delete-light').click()`);
    await ready(mapId);
    assert.equal(await evaluate(`$dataMap.events[${copied.id}]`),null);assert.equal(await evaluate(`$dataMap.events.length`),original.count+1,'Deletion preserves event slots');
    assert.equal(await evaluate(`ZiapLightingEditor.state.selected`),null,'Deletion clears selection');
    await evaluate(`document.getElementById('undo').click()`);await ready(mapId);assert.equal(await evaluate(`!!$dataMap.events[${copied.id}]`),true);
    await evaluate(`document.getElementById('redo').click()`);await ready(mapId);assert.equal(await evaluate(`$dataMap.events[${copied.id}]`),null);
    await selectOriginal();await key('c',{ctrlKey:true});await pendingCopy();
    // The clipboard is owned by the document; detaching must preserve pending placement.
    const wasDetached=await evaluate(`ZiapLightingEditor.state.detached`);
    await evaluate(`document.getElementById('detach').click()`);
    for(let i=0;i<100;i++){if(await evaluate(`ZiapLightingEditor.state.detached`)!==wasDetached)break;await delay(20);}
    await send('Page.reload');await ready(mapId);
    assert.equal(await evaluate(`!!ZiapLightingEditor.state.pendingCopy&&ZiapLightingRuntime.state.placing`),true,'Pending copy survives window transfer');
    await place(14,12);
    const next=await evaluate(`ZiapLightingEditor.state.selected.eventId`);
    assert.equal(next,copied.id+1,'A deleted ID is never reused by a copy');
    if(controlled){
        assert.notEqual(await evaluate(`ZiapLightingEditor.state.selected.when.lightId`),copied.when.lightId);
        assert.equal(await evaluate(`ZiapLightingRuntime.isEnabled($gameMap.event(${next}))`),true);
    }else{
        await key('Delete');await ready(mapId);assert.equal(await evaluate(`$dataMap.events[${next}]`),null);
    }
    assert.equal(await evaluate(`JSON.stringify($dataMap.events[${original.id}])`),original.event);
    await selectOriginal();
    console.log('PASS: '+(controlled?'managed':'gameplay')+' source copy, click placement, protected deletion, keyboard guards, undo/redo and pending-copy window transfer.');
}
