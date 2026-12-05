// Real MZ camera + DOM input regressions. Called by lighting-preview.smoke.mjs.
import assert from 'node:assert/strict';

export async function checkNavigation({ evaluate, send }) {
    await evaluate(`window.__navigationFixture={map:structuredClone($dataMap),snapshot:ZiapLightingRuntime.snapshot(),zoom:ZiapLightingRuntime.state.zoom,fit:ZiapLightingRuntime.state.fit,pan:{...ZiapLightingRuntime.state.pan},playing:ZiapLightingRuntime.state.playing};ZiapLightingRuntime.state.playing=false`);
    const close = (actual, expected, label) => assert(Math.abs(actual - expected) < .1, `${label}: ${actual} vs ${expected}`);
    const geometry = () => evaluate(`(()=>{const r=ZiapLightingRuntime,v=document.getElementById('viewport').getBoundingClientRect();return{visible:r.navigation.visible(),center:r.navigation.center(),scale:r.navigation.scale(),pan:r.state.pan,x:$gameMap.displayX(),y:$gameMap.displayY(),width:$gameMap.width()*$gameMap.tileWidth(),height:$gameMap.height()*$gameMap.tileHeight(),viewport:{x:v.left,y:v.top,width:v.width,height:v.height},frame:{width:Graphics.width,height:Graphics.height}}})()`);
    async function fixture(width, height, scrollType = 0) {
        await evaluate(`(async()=>{const map=structuredClone(window.__navigationFixture.map);Object.assign(map,{width:${width},height:${height},scrollType:${scrollType},events:[null],data:Array(${width*height*6}).fill(0)});await ZiapLightingRuntime.loadMap(window.__navigationFixture.snapshot.mapId,map,{});ZiapLightingRuntime.state.playing=false;ZiapLightingRuntime.zoom(1);ZiapLightingRuntime.navigation.centerMap();})()`);
    }
    async function edgeChecks(width, height) {
        await fixture(width, height);
        for (const zoom of [.15, 1, 2.5, 4]) {
            await evaluate(`ZiapLightingRuntime.zoom(${zoom});ZiapLightingRuntime.navigation.moveTo(-100000,-100000)`);
            let g = await geometry();
            assert(g.visible.x <= .1 && g.visible.y <= .1, `North/west reachable at ${zoom}× on ${width}×${height}`);
            assert(g.visible.x + g.visible.width >= -.1 && g.visible.y + g.visible.height >= -.1);
            await evaluate(`ZiapLightingRuntime.navigation.moveTo(100000,100000)`); g = await geometry();
            assert(g.visible.x + g.visible.width >= g.width - .1 && g.visible.y + g.visible.height >= g.height - .1, `South/east reachable at ${zoom}× on ${width}×${height}`);
            close(g.frame.width, 1920, 'Original logical width'); close(g.frame.height, 1080, 'Original logical height');
            // Native MZ clamps remain unchanged, including centering maps smaller than the game screen.
            if (g.width < 1920) close(g.x * 48, (g.width - 1920) / 2, 'Native small-map horizontal camera');
            else assert(g.x >= 0 && g.x * 48 <= g.width - 1920 + .1);
            if (g.height < 1080) close(g.y * 48, (g.height - 1080) / 2, 'Native small-map vertical camera');
            else assert(g.y >= 0 && g.y * 48 <= g.height - 1080 + .1);
        }
    }
    await edgeChecks(120, 90); await edgeChecks(12, 8); await edgeChecks(70, 8); await edgeChecks(12, 70);
    await fixture(12, 8); await evaluate(`ZiapLightingRuntime.zoom('fit')`);
    let g = await geometry();
    assert(Math.abs(g.width * g.scale - g.viewport.width) < 1 || Math.abs(g.height * g.scale - g.viewport.height) < 1, 'Fit uses the small map rather than its surrounding empty game frame');

    await fixture(120, 90);
    async function wheel(options = {}) {
        return evaluate(`(()=>{const view=document.getElementById('viewport'),r=view.getBoundingClientRect(),event=new WheelEvent('wheel',{bubbles:true,cancelable:true,clientX:r.left+r.width*.7,clientY:r.top+r.height*.4,deltaY:-80,...${JSON.stringify(options)}});view.dispatchEvent(event);return event.defaultPrevented;})()`);
    }
    const worldAnchor = () => evaluate(`(()=>{const n=ZiapLightingRuntime.navigation,c=n.center(),v=document.getElementById('viewport'),r=v.getBoundingClientRect(),x=Math.trunc(r.left+r.width*.7)-r.left,y=Math.trunc(r.top+r.height*.4)-r.top;return{x:c.x+(x-v.clientWidth/2)/n.scale(),y:c.y+(y-v.clientHeight/2)/n.scale()};})()`);
    const anchor = await worldAnchor(), original = await geometry();
    assert(await wheel(), 'Wheel navigation consumes browser scrolling');
    const anchored = await worldAnchor(); close(anchored.x, anchor.x, 'Cursor-anchored zoom X'); close(anchored.y, anchor.y, 'Cursor-anchored zoom Y');
    assert((await geometry()).scale > original.scale, 'Wheel zooms in');
    await wheel({ deltaY: 80 }); close((await geometry()).scale, original.scale, 'Wheel zooms out symmetrically');
    let before = await geometry(); await wheel({ shiftKey: true, deltaY: 100 }); let after = await geometry();
    close(after.center.x - before.center.x, 100 / before.scale, 'Shift-wheel horizontal pan'); close(after.center.y, before.center.y, 'Shift-wheel preserves vertical position');
    before = after; await wheel({ altKey: true, deltaY: 100 }); after = await geometry();
    close(after.center.y - before.center.y, 100 / before.scale, 'Alt-wheel vertical pan'); close(after.center.x, before.center.x, 'Alt-wheel preserves horizontal position');
    before = after; await wheel({ deltaX: 30, deltaY: 50 }); after = await geometry();
    close(after.center.x - before.center.x, 30 / before.scale, 'Trackpad horizontal pan'); close(after.center.y - before.center.y, 50 / before.scale, 'Trackpad vertical pan');
    before = after; await wheel({ shiftKey: true, deltaMode: 1, deltaY: 2 }); after = await geometry();
    close(after.center.x - before.center.x, 32 / before.scale, 'Line-mode wheel normalization');

    // Middle-button panning uses viewport coordinates, so moving the canvas cannot feed back into a drag.
    await evaluate(`ZiapLightingRuntime.navigation.centerMap()`); before = await geometry();
    const x = before.viewport.x + before.viewport.width / 2, y = before.viewport.y + before.viewport.height / 2;
    await send('Input.dispatchMouseEvent', { type: 'mouseMoved', x, y });
    await send('Input.dispatchMouseEvent', { type: 'mousePressed', x, y, button: 'middle', buttons: 4, clickCount: 1 });
    await send('Input.dispatchMouseEvent', { type: 'mouseMoved', x: x + 95, y: y + 67, buttons: 4 });
    await send('Input.dispatchMouseEvent', { type: 'mouseReleased', x: x + 95, y: y + 67, button: 'middle', buttons: 0, clickCount: 1 });
    after = await geometry(); close(after.center.x - before.center.x, -95 / before.scale, 'Middle-button pan X'); close(after.center.y - before.center.y, -67 / before.scale, 'Middle-button pan Y');
    assert.equal(await evaluate(`document.getElementById('viewport').classList.contains('dragging')`), false);

    const destination = await evaluate(`(()=>{const svg=document.getElementById('map-navigator'),p=svg.createSVGPoint();p.x=$gameMap.width()*48*.65;p.y=$gameMap.height()*48*.6;const q=p.matrixTransform(svg.getScreenCTM());return{x:q.x,y:q.y};})()`);
    await send('Input.dispatchMouseEvent', { type: 'mousePressed', ...destination, button: 'left', buttons: 1, clickCount: 1 });
    await send('Input.dispatchMouseEvent', { type: 'mouseReleased', ...destination, button: 'left', buttons: 0, clickCount: 1 });
    after = await geometry(); close(after.center.x, after.width * .65, 'Overview jumps to map X'); close(after.center.y, after.height * .6, 'Overview jumps to map Y');
    const next = await evaluate(`(()=>{const svg=document.getElementById('map-navigator'),p=svg.createSVGPoint();p.x=$gameMap.width()*48*.7;p.y=$gameMap.height()*48*.65;const q=p.matrixTransform(svg.getScreenCTM());return{x:q.x,y:q.y};})()`);
    await send('Input.dispatchMouseEvent', { type: 'mousePressed', ...destination, button: 'left', buttons: 1, clickCount: 1 });
    await send('Input.dispatchMouseEvent', { type: 'mouseMoved', ...next, buttons: 1 });
    await send('Input.dispatchMouseEvent', { type: 'mouseReleased', ...next, button: 'left', buttons: 0, clickCount: 1 });
    after = await geometry(); close(after.center.x, after.width * .7, 'Overview drag X'); close(after.center.y, after.height * .65, 'Overview drag Y');
    await evaluate(`document.getElementById('center-map').click()`); after = await geometry(); close(after.center.x, after.width / 2, 'Center map X'); close(after.center.y, after.height / 2, 'Center map Y');

    await evaluate(`ZiapLightingRuntime.zoom(.2)`); before = await geometry();
    const margin = { x: before.viewport.x + 4, y: before.viewport.y + 4 };
    assert.equal(await evaluate(`document.elementFromPoint(${margin.x},${margin.y}).id`), 'viewport', 'Regression exercises a margin outside the canvas');
    await send('Input.dispatchMouseEvent', { type: 'mousePressed', ...margin, button: 'left', buttons: 1, clickCount: 1 });
    await send('Input.dispatchMouseEvent', { type: 'mouseMoved', x: margin.x + 30, y: margin.y + 20, buttons: 1 });
    await send('Input.dispatchMouseEvent', { type: 'mouseReleased', x: margin.x + 30, y: margin.y + 20, button: 'left', buttons: 0, clickCount: 1 });
    after = await geometry(); close(after.center.x - before.center.x, -150, 'Drag from canvas margin X'); close(after.center.y - before.center.y, -100, 'Drag from canvas margin Y');

    await fixture(120, 90, 3);
    await evaluate(`ZiapLightingRuntime.navigation.moveTo(5800,4380)`); after = await geometry();
    close(((after.center.x % after.width) + after.width) % after.width, 40, 'Horizontal loop wraps'); close(((after.center.y % after.height) + after.height) % after.height, 60, 'Vertical loop wraps');
    assert(await evaluate(`Array.from(document.querySelectorAll('#map-navigator .map-visible-area')).every(r=>+r.getAttribute('x')>=0&&+r.getAttribute('y')>=0&&+r.getAttribute('x')+ +r.getAttribute('width')<=$gameMap.width()*48+.1&&+r.getAttribute('y')+ +r.getAttribute('height')<=$gameMap.height()*48+.1)`), 'Overview wraps visible rectangles at loop boundaries');

    await evaluate(`(async()=>{const f=window.__navigationFixture,r=ZiapLightingRuntime;r.state.zoom=f.zoom;r.state.fit=f.fit;await r.loadMap(f.snapshot.mapId,f.map,{runtime:f.snapshot},{x:f.snapshot.displayX,y:f.snapshot.displayY,pan:f.pan});r.state.playing=f.playing;r.resize();delete window.__navigationFixture;})()`);
    console.log('PASS: all map edges at four zooms, small/mixed maps, cursor zoom, wheel pan, middle-button drag, overview and looping maps.');
}
