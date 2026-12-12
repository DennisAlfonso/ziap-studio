import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import path from 'node:path';

export async function checkEditorUi({send,evaluate,output,mode,width,height}) {
    const wait=ms=>new Promise(r=>setTimeout(r,ms));
    assert(await evaluate(`!!window.ZiapEditorUi`),'Shared command UI must load');
    await send('Emulation.setFocusEmulationEnabled',{enabled:true});
    const icons=await evaluate(`(async()=>{
        const nodes=[...document.querySelectorAll('button[data-ui-icon]')];
        const missing=nodes.filter(b=>!b.getAttribute('aria-label')||!b.querySelector('.ion-icon')).map(b=>b.id);
        const urls=[...new Set(nodes.map(b=>getComputedStyle(b.querySelector('.ion-icon')).maskImage.match(/url\\("?([^"\\)]+)"?\\)/)?.[1]).filter(Boolean))];
        const resources=await Promise.all(urls.map(async url=>({url,ok:(await fetch(url)).ok})));
        return {count:nodes.length,missing,resources};
    })()`);
    assert(icons.count>=15);assert.deepEqual(icons.missing,[]);assert(icons.resources.length>=10&&icons.resources.every(r=>r.ok),'Every icon must resolve locally');
    const hidden=await evaluate(`['clear-runtime','clear-comparison'].filter(id=>document.getElementById(id)?.hidden).map(id=>({id,display:getComputedStyle(document.getElementById(id)).display}))`);
    assert(hidden.every(x=>x.display==='none'),'Icon styling must preserve hidden actions');
    const layouts=[];
    for(const viewportWidth of [900,600]){
        await send('Emulation.setDeviceMetricsOverride',{width:viewportWidth,height:650,deviceScaleFactor:1,mobile:false});await wait(150);
        const layout=await evaluate(`(()=>{const main=document.querySelector('main').getBoundingClientRect(),actions=document.querySelector('.ui-header-actions').getBoundingClientRect(),view=document.getElementById('viewport').getBoundingClientRect();return{width:innerWidth,mainRight:main.right,actionsRight:actions.right,canvasWidth:view.width,nav:getComputedStyle(document.querySelector('aside.navigator')).display,inspector:getComputedStyle(document.querySelector('aside.inspector')).display};})()`);
        assert(layout.mainRight<=viewportWidth+1&&layout.actionsRight<=viewportWidth+1,'Commands must fit without clipping');assert(layout.canvasWidth>200);
        if(viewportWidth===600)assert.equal(layout.inspector,'none');layouts.push(layout);
    }
    assert(await evaluate(`(()=>{document.body.dataset.uiNav='open';document.body.dataset.uiInspector='open';ZiapEditorUi.syncPanels();const nav=getComputedStyle(document.querySelector('aside.navigator')).display!=='none',inspector=getComputedStyle(document.querySelector('aside.inspector')).display!=='none';return nav!==inspector&&document.getElementById('viewport').getBoundingClientRect().width>200})()`),'Previously open sidebars must adapt without squeezing the map');
    await evaluate(`delete document.body.dataset.uiNav;delete document.body.dataset.uiInspector;ZiapEditorUi.syncPanels()`);
    await evaluate(`document.getElementById('ui-toggle-inspector').click()`);await wait(80);
    assert(await evaluate(`document.getElementById('ui-toggle-inspector').getAttribute('aria-expanded')==='true'&&getComputedStyle(document.querySelector('aside.inspector')).display!=='none'`));
    const keyboard=await evaluate(`(()=>{const trace=[];for(const type of ['focusin','focusout'])document.addEventListener(type,e=>trace.push({type,id:e.target.id,tooltip:e.target.dataset.uiTooltip,hidden:document.getElementById('ui-command-tooltip').hidden}),{once:true});const tabs=[...document.querySelectorAll('button[data-tab]')],current=tabs.find(b=>b.getAttribute('aria-selected')==='true');const next=tabs[(tabs.indexOf(current)+1)%tabs.length];current.focus();current.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight',bubbles:true}));return {expected:next.dataset.tab,actual:document.activeElement.dataset.tab,trace};})()`);
    assert.equal(keyboard.actual,keyboard.expected);assert(await evaluate(`!document.getElementById('ui-command-tooltip').hidden`),'Keyboard focus must expose the command tooltip: '+JSON.stringify(keyboard));
    await evaluate(`document.getElementById('ui-toggle-nav').click()`);await wait(80);
    assert(await evaluate(`getComputedStyle(document.querySelector('aside.navigator')).display!=='none'&&getComputedStyle(document.querySelector('aside.inspector')).display==='none'`),'Compact layouts keep one sidebar open');
    const shot=await send('Page.captureScreenshot',{format:'png'});await fs.writeFile(path.join(output,`${mode}-compact.png`),Buffer.from(shot.data,'base64'));
    await evaluate(`delete document.body.dataset.uiNav;delete document.body.dataset.uiInspector;localStorage.removeItem('ziap-editor-panels');document.querySelector('button[data-tab]').click()`);
    await send('Emulation.setDeviceMetricsOverride',{width,height,deviceScaleFactor:1,mobile:false});await wait(150);await evaluate(`ZiapEditorUi.syncPanels()`);
    const report={icons:icons.count,localIconResources:icons.resources.length,hiddenActionsPreserved:true,layouts,wideSidebarPreferencesAdapt:true,keyboardTabs:true,keyboardTooltip:true};
    await fs.writeFile(path.join(output,'editor-ui.json'),JSON.stringify(report,null,2));return report;
}
