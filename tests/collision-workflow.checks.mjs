import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import path from 'node:path';

// Exercise the user's workflow against the actual renderer and pointer input.
export async function checkCollisionWorkflow({send,evaluate,stroke,output}) {
    const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
    const click = selector => evaluate(`document.querySelector(${JSON.stringify(selector)}).click()`);
    const current = () => evaluate('JSON.stringify(ZiapCollisionEditor.state.editing.map)');
    const screenshot = async name => {
        const shot = await send('Page.captureScreenshot', {format:'png'});
        await fs.writeFile(path.join(output, name + '.png'), Buffer.from(shot.data, 'base64'));
    };
    const before = await current();
    const channels = await evaluate(`({movement:document.getElementById('draft-movement').checked,projectiles:document.getElementById('draft-projectiles').checked,vision:document.getElementById('draft-vision').checked})`);
    await click('[data-view="projectiles"]');
    assert(await evaluate(`ZiapCollisionEditor.channels.projectile.visible && ZiapCollisionEditor.channels.draftProjectile.visible && !ZiapCollisionEditor.channels.grid.visible && !ZiapCollisionEditor.channels.draftMovement.visible`));
    await click('[data-view="vision"]');
    assert(await evaluate(`ZiapCollisionEditor.channels.vision.visible && !ZiapCollisionEditor.channels.projectile.visible`));
    assert.deepEqual(await evaluate(`({movement:document.getElementById('draft-movement').checked,projectiles:document.getElementById('draft-projectiles').checked,vision:document.getElementById('draft-vision').checked})`), channels, 'Changing the view must not change the new shape');
    assert.equal(await current(), before, 'Visibility must not edit collision data');

    await click('[data-preset="solid"]');
    assert.equal(await current(), before, 'Choosing a preset must not edit existing shapes');
    await evaluate(`document.getElementById('draft-tool').value='rect';document.getElementById('draft-label').value='Muretto';document.getElementById('draft-operation').value='add'`);
    const count = await evaluate(`ZiapCollisionEditor.state.editing.map.variants[13].shapes.length`);
    const center = await evaluate(`({x:Math.floor(ZiapCollisionEditor.state.camera.x),y:Math.floor(ZiapCollisionEditor.state.camera.y)})`);
    await stroke(center.x + 60, center.y + 60, center.x + 80, center.y + 70);
    assert.equal(await evaluate(`ZiapCollisionEditor.state.editing.map.variants[13].shapes.length`), count + 1);
    assert.deepEqual(await evaluate(`ZiapCollisionEditor.state.editing.map.variants[13].shapes.at(-1).channels`), ['movement','projectiles','vision']);
    assert.equal(await evaluate(`document.querySelectorAll('[data-local-id]').length`), count + 1, 'A shape shared by three channels must appear once in the local list');
    await click('[data-local-id]:last-child');
    assert(await evaluate(`!document.getElementById('tab-editing').hidden && !document.getElementById('draft-properties').hidden`), 'Selecting a local shape opens its editable properties');
    const edited = await current();
    await click('[data-view="projectiles"]'); await click('[data-view="vision"]');
    assert.equal(await current(), edited);

    // Space must pan while a drawing tool is active, with no accidental stroke.
    const camera = await evaluate('({...ZiapCollisionEditor.state.camera})');
    await send('Input.dispatchKeyEvent', {type:'keyDown',key:' ',code:'Space',windowsVirtualKeyCode:32});
    await stroke(center.x, center.y, center.x + 20, center.y + 10);
    await send('Input.dispatchKeyEvent', {type:'keyUp',key:' ',code:'Space',windowsVirtualKeyCode:32});
    assert.equal(await current(), edited);
    assert.notEqual((await evaluate('ZiapCollisionEditor.state.camera')).x, camera.x);
    await click('[data-view="movement"]'); await click('#fit'); await wait(100);
    await screenshot('workflow');

    // A resized panel must still collapse and return at its chosen width.
    const navWidth = () => evaluate(`document.querySelector('.navigator').getBoundingClientRect().width`);
    const originalWidth = await navWidth();
    await evaluate(`document.getElementById('navigator-splitter').dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight',bubbles:true}))`);
    assert.equal(await navWidth(), originalWidth + 16);
    const viewWidth = await evaluate(`document.getElementById('viewport').clientWidth`);
    await click('#ui-toggle-nav'); await wait(50);
    assert(await evaluate(`document.getElementById('viewport').clientWidth`) > viewWidth + originalWidth);
    await click('#ui-toggle-nav'); await wait(50); assert.equal(await navWidth(), originalWidth + 16);
    await evaluate(`document.getElementById('navigator-splitter').dispatchEvent(new KeyboardEvent('keydown',{key:'Home',bubbles:true}))`);

    // Source changes must remain explicit and block authoring, with a direct route to recovery.
    await evaluate(`window.__workflowEditing=ZiapCollisionEditor.state.editing;ZiapCollisionEditor.receive({type:'editing',state:{...window.__workflowEditing,error:'Sorgenti cambiate: confronta e riallinea la bozza.'}})`);
    assert(await evaluate(`!document.getElementById('editing-alert').hidden && document.querySelector('[data-preset="solid"]').disabled && document.getElementById('draft-tool').disabled`));
    await click('#open-recovery');
    assert(await evaluate(`!document.getElementById('tab-sources').hidden && document.getElementById('recovery-panel').open`));
    await screenshot('recovery');
    await evaluate(`ZiapCollisionEditor.receive({type:'editing',state:window.__workflowEditing});delete window.__workflowEditing`);
    await click('#draft-undo'); await wait(100);
    assert.equal(await current(), before, 'The preset stroke must undo as one operation');
    await click('[data-preset="movement"]');
    await evaluate(`document.getElementById('draft-tool').value='inspect';document.getElementById('draft-tool').dispatchEvent(new Event('change'));document.getElementById('draft-label').value='Fossa';document.querySelector('[data-tab="editing"]').click()`);
    const report = {viewDoesNotEdit:true,presetsOnlyAffectNewShapes:true,multipleChannelsOneShape:true,contextualProperties:true,spacePansWithoutPainting:true,resizablePanelsCollapse:true,blockedDraftRecovery:true};
    await fs.writeFile(path.join(output,'workflow.json'), JSON.stringify(report,null,2));
    return report;
}
