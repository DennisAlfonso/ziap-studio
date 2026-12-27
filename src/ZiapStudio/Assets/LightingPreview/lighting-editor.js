(() => {
    "use strict";
    const $ = id => document.getElementById(id), runtime = window.ZiapLightingRuntime;
    function commandLabel(button,label,icon){if(window.ZiapEditorUi)window.ZiapEditorUi.setButtonLabel(button,label,icon);else button.textContent=label;}
    const state = { workspace: null, mapId: 0, map: null, sources: [], commands: [], selected: null, ambient: null, command: null,
        dirty: false, scenario: {}, loading: false, newLight: false, activeTab: "light", detached: false, restoredView: null, copying: false, copyRequest: null, pendingCopy: null, scenarioDrafts: {} };
    let queue = Promise.resolve();
    const tileUi=window.ZiapLightingTiles.create({state,runtime,post,notice,tab,remember,cancelPlacement});
    const mapPlaytest=window.ZiapMapPlaytest.create({post,notice,viewport:$('viewport'),point:e=>{const p=runtime.navigation.pointer(e);if(p.x<0||p.y<0||p.x>=Graphics.width||p.y>=Graphics.height)return null;return {x:$gameMap.roundX(Math.floor($gameMap.displayX()+p.x/$gameMap.tileWidth())),y:$gameMap.roundY(Math.floor($gameMap.displayY()+p.y/$gameMap.tileHeight()))};},context:()=>state.map?{...state.scenario,mapId:state.mapId,width:state.map.width,height:state.map.height,x:$gamePlayer.x,y:$gamePlayer.y,direction:$gamePlayer.direction(),snapshot:()=>({...runtime.snapshot(),previewScenario:state.scenario}),busy:state.loading||state.copying}:null});
    const sharedContext=window.ZiapMapContext.create({tool:'lighting',post,notice,viewport:$('viewport'),adapter:{
        ready:()=>!!state.map&&!state.loading&&!state.copying&&!state.pendingCopy&&!!runtime.state.sprites,
        exportState:exportViewState,
        mapId:()=>state.mapId,canLoad:id=>!!state.workspace?.maps.some(m=>m.id===id),
        load(id){cancelPlacement(false);state.loading=true;fillSourceActions();post({type:'loadMap',mapId:id});},
        capture(base){
            const center=runtime.navigation.center(),source=state.selected,selection=base?.mapId===state.mapId?structuredClone(base.selection||{}):{};
            let focusX=base?.mapId===state.mapId?base.focusX:center.x/$gameMap.tileWidth(),focusY=base?.mapId===state.mapId?base.focusY:center.y/$gameMap.tileHeight();
            if(source&&source.eventId!==selection.eventId){const event=state.map.events[source.eventId];if(event){focusX=event.x+.5;focusY=event.y+.5;delete selection.area;selection.eventId=event.id;selection.page=(source.pageIndex??0)+1;}}
            return{mapId:state.mapId,centerX:center.x/$gameMap.tileWidth(),centerY:center.y/$gameMap.tileHeight(),zoom:runtime.navigation.scale(),focusX,focusY,selection,
                scenario:{...(base?.mapId===state.mapId?base.scenario:{}),...state.scenario,actorId:state.scenario.actorId??$gameParty.leader()?.actorId(),playerX:state.scenario.playerX??$gamePlayer.x,playerY:state.scenario.playerY??$gamePlayer.y,direction:state.scenario.direction??$gamePlayer.direction(),hour:state.scenario.hour??Community.Lighting.hours()+Community.Lighting.minutes()/60,enabled:state.scenario.enabled??ConfigManager.cLighting!==false,switches:state.scenario.switches||{},variables:state.scenario.variables||{},selfSwitches:state.scenario.selfSwitches||{},lights:state.scenario.lights||{}}};
        },
        async apply(ctx){
            captureScenarioDrafts();runtime.state.playing=false;state.scenario=ZiapMapContext.scenarioFor('lighting',ctx.scenario||{});state.loading=true;
            try{await runtime.loadMap(state.mapId,currentMap(),state.scenario);state.selected=state.sources.find(s=>s.eventId===ctx.selection?.eventId&&(s.pageIndex===null||s.pageIndex+1===(ctx.selection?.page||1)))||null;
                fillState();restoreScenarioDrafts();buildSources();runtime.select(state.selected,false);tileUi.sceneChanged();runtime.zoom(ctx.zoom);runtime.navigation.moveTo(ctx.centerX*$gameMap.tileWidth(),ctx.centerY*$gameMap.tileHeight());updateSceneStatus();
            }finally{state.loading=false;}remember();
        },
        restore(ctx){const c=runtime.navigation.center();if(Math.abs(c.x/$gameMap.tileWidth()-ctx.centerX)>.00001||Math.abs(c.y/$gameMap.tileHeight()-ctx.centerY)>.00001||Math.abs(runtime.navigation.scale()-ctx.zoom)>.00001){runtime.zoom(ctx.zoom);runtime.navigation.moveTo(ctx.centerX*$gameMap.tileWidth(),ctx.centerY*$gameMap.tileHeight());}},
        project(ctx){const c=$('stage').getBoundingClientRect(),v=$('viewport').getBoundingClientRect(),z=runtime.navigation.scale(),a=ctx.selection?.area||{x:ctx.focusX-.5,y:ctx.focusY-.5,width:1,height:1};return{x:c.left-v.left+(a.x-$gameMap.displayX())*$gameMap.tileWidth()*z,y:c.top-v.top+(a.y-$gameMap.displayY())*$gameMap.tileHeight()*z,width:a.width*$gameMap.tileWidth()*z,height:a.height*$gameMap.tileHeight()*z};}
    }});
    const regionPalette=ZiapRegionPalette.create({post,onState:()=>remember(),mount:document.querySelector('header .document-actions')||document.querySelector('header'),viewport:$('viewport'),adapter:{
        map:()=>state.map&&!state.loading&&runtime.state.sprites?{id:state.mapId,source:state.map.data,loopX:[2,3].includes(state.map.scrollType),loopY:[1,3].includes(state.map.scrollType),width:state.map.width,height:state.map.height,region:(x,y)=>state.map.data?.[(5*state.map.height+y)*state.map.width+x]||0}:null,
        clip:()=>{const c=$('stage').getBoundingClientRect(),v=$('viewport').getBoundingClientRect();return{x:c.left-v.left,y:c.top-v.top,width:c.width,height:c.height};},
        project:(x,y)=>{if(!runtime.state.sprites)return null;const c=$('stage').getBoundingClientRect(),v=$('viewport').getBoundingClientRect(),z=runtime.navigation.scale();return{x:c.left-v.left+(x-$gameMap.displayX())*$gameMap.tileWidth()*z,y:c.top-v.top+(y-$gameMap.displayY())*$gameMap.tileHeight()*z};}
    },onChange:()=>tileUi.refreshRegionLabels(),onUse:id=>{tab('tile');tileUi.useRegion(id);}});
    state.regionLabel=id=>regionPalette.label(id)+(regionPalette.catalog?.regions[id]?.reserved?' · riservata':'');
    state.regionAvailable=id=>{const r=regionPalette.catalog?.regions[id];return !r||!r.registered&&!r.reserved&&!r.maps.length&&!r.consumers.length;};
    const mapNavigation=ZiapMapNavigation.create({post,mount:document.querySelector('header .document-actions')||document.querySelector('header'),viewport:$('viewport'),context:sharedContext,onState:()=>remember(),adapter:{
        map:()=>state.map&&!state.loading&&runtime.state.sprites?{id:state.mapId,width:state.map.width,height:state.map.height,tw:$gameMap.tileWidth(),th:$gameMap.tileHeight(),loopX:[2,3].includes(state.map.scrollType),loopY:[1,3].includes(state.map.scrollType),wrapDisplay:true}:null,
        clip:()=>{const c=$('stage').getBoundingClientRect(),v=$('viewport').getBoundingClientRect();return{x:c.left-v.left,y:c.top-v.top,width:c.width,height:c.height};},
        project:(x,y)=>{if(!runtime.state.sprites)return null;const c=$('stage').getBoundingClientRect(),v=$('viewport').getBoundingClientRect(),z=runtime.navigation.scale();return{x:c.left-v.left+(x-$gameMap.displayX())*$gameMap.tileWidth()*z,y:c.top-v.top+(y-$gameMap.displayY())*$gameMap.tileHeight()*z};},
        screen:()=>({width:window.Graphics?.width||816,height:window.Graphics?.height||624})
    }});
    function post(message) { const m = {mapId:state.mapId,...message}; if(window.chrome?.webview)window.chrome.webview.postMessage(m); else window.ZIAP_TEST_HOST?.(m); }
    function notice(message, error = false) { $("notice").textContent = message || ""; $("notice").classList.toggle("error", error); }
    function escape(text) { const node=document.createElement("span"); node.textContent=String(text); return node.innerHTML.replace(/"/g,"&quot;").replace(/'/g,"&#39;"); }
    function tab(name) { state.activeTab=name; document.querySelectorAll("[data-panel]").forEach(p=>p.hidden=p.dataset.panel!==name);document.querySelectorAll("[data-tab]").forEach(b=>b.classList.toggle("active",b.dataset.tab===name));tileUi.active(name==='tile'); }
    function updateHistory(message) { state.dirty=!!message.dirty;$("save").disabled=!state.dirty;$("discard").disabled=!state.map||!state.dirty;$("undo").disabled=!message.canUndo;$("redo").disabled=!message.canRedo;$("attach-event").disabled=!state.map||state.loading;$("detach").disabled=!state.map||state.loading;fillSourceActions(); }
    function memoryKey(){return `ziap-lighting:${state.workspace.projectPath}`;}
    function remember(){ if(!state.map)return;const view={navigation:mapNavigation.exportState(),regions:regionPalette.exportState(),scenarioDrafts:state.scenarioDrafts,sharedContext:sharedContext.exportContext(),mapId:state.mapId,selectedKey:state.selected?.key,scenario:state.scenario,activeTab:state.activeTab,tiles:tileUi.export()};post({type:"viewState",state:view}); }
    function exportViewState(){
        captureScenarioDrafts();
        const view={navigation:mapNavigation.exportState(),regions:regionPalette.exportState(),scenarioDrafts:structuredClone(state.scenarioDrafts),sharedContext:sharedContext.exportContext(),mapId:state.mapId,selectedKey:state.selected?.key,scenario:structuredClone(state.scenario),activeTab:state.activeTab};
        if(!state.map||state.loading||!runtime.state.sprites)return view;
        view.transfer={scene:runtime.snapshot(),diagnostics:[...runtime.state.diagnostics],playing:runtime.state.playing,
            camera:runtime.navigation.camera(),zoom:runtime.state.zoom,fit:runtime.state.fit,
            pendingCopy:state.pendingCopy,
            tiles:tileUi.export(),
            grid:$("grid").checked,markers:$("markers").checked,bounds:$("map-bounds").checked,pinned:$("pin-page").checked,
            mapSearch:$("map-search").value,lightSearch:$("light-search").value,
            ambientKey:state.ambient?.key,commandKey:state.command?.key,
            inspectorScroll:document.querySelector('.inspector-scroll').scrollTop,sourceScroll:$("sources").scrollTop,
            drafts:Object.fromEntries([...document.querySelectorAll('.inspector input[id],.inspector textarea[id]')].map(input=>[input.id,{value:input.value,checked:input.checked}]))};
        return view;
    }
    function updateWindowState(detached){state.detached=!!detached;commandLabel($("detach"),state.detached?"Riaggancia a ZIAP Studio":"Sgancia da ZIAP Studio",state.detached?"contract-outline":"open-outline");}
    async function receive(message) {
        if(mapNavigation.receive(message))return;
        if(regionPalette.receive(message))return;
        if(sharedContext.receive(message))return;
        if(mapPlaytest.receive(message))return;
        if(message.type==="bootstrap") { mapNavigation.restore(message.viewState?.navigation);mapNavigation.load(); regionPalette.restore(message.viewState?.regions);regionPalette.load();
            state.workspace=message.workspace; state.scenarioDrafts=message.viewState?.scenarioDrafts||{}; sharedContext.configure(message); state.scenario=message.viewState?.scenario||{};
            state.restoredView=message.viewState||null;updateWindowState(message.detached);
            state.restoredTiles=message.viewState?.tiles;
            $("identity").textContent=`Community Lighting ${state.workspace.pluginVersion} · rendering MZ originale`;
            $("plugin-version").textContent=`Community Lighting ${state.workspace.pluginVersion}`;
            $("parameters").innerHTML=Object.entries(state.workspace.parameters).filter(([key])=>!key.startsWith("---")).map(([k,v])=>`<dt>${escape(k)}</dt><dd>${escape(v)}</dd>`).join("");
            $("hash").textContent=`SHA-256 plugin: ${state.workspace.pluginHash}`;
            $("visual-plugins").textContent=state.workspace.visualPlugins.join("\n")||"Nessun altro plugin visivo rilevato.";
            buildMaps(); await runtime.initialize(state.workspace); fillFormats();
            const id=sharedContext.pending?.mapId||message.viewState?.mapId||state.workspace.maps[0]?.id;
            if(id){$("maps").value=String(id);post({type:"loadMap",mapId:id});}else $("loading").textContent="Il progetto non contiene mappe.";
            if(message.viewState?.activeTab)tab(message.viewState.activeTab);
            state.restoredSource=message.viewState?.selectedKey;
            return;
        }
        if(message.type==="map") {
            const transfer=state.restoredView?.mapId===message.mapId?state.restoredView.transfer:null;state.restoredView=null;
            const same=message.mapId===state.mapId, camera=transfer?.camera||(same&&runtime.state.sprites?runtime.navigation.camera():null);
            const rules=sources=>JSON.stringify(sources.map(s=>[s.key,s.when?.lightId||null,s.when?.conditions||[]]));
            const refreshManaged=same&&!transfer&&rules(state.sources)!==rules(message.sources);
            const tileChanges=same&&!transfer?tileUi.changes(message.tileRules||[]):[];
            const key=message.selectedSourceKey||state.restoredSource||state.selected?.key;state.restoredSource=null;
            if(!same&&state.map)state.selected=null;
            cancelPlacement(false);state.copying=false;
            state.mapId=message.mapId;state.map=message.map;state.sources=message.sources;state.commands=message.commands;state.loading=true;
            $("maps").value=String(state.mapId);$("loading").hidden=false;$("loading").textContent="Caricamento della mappa…";$("light-fields").disabled=true;
            try {
                if(transfer)runtime.state.playing=false;
                await runtime.loadMap(state.mapId,state.map,transfer?{...state.scenario,runtime:transfer.scene}:state.scenario,camera,{refreshManaged,tileChanges,hasMapDrawingData:message.hasMapDrawingData??true});
                $("loading").hidden=true;state.loading=false;
                state.selected=message.clearSelection?null:state.newLight?state.sources.at(-1):state.sources.find(s=>s.key===key)||state.sources[0]||null;state.newLight=false;
                buildSources();buildCommands();fillState();selectSource(state.selected,!!message.selectedSourceKey);
                tileUi.onMap(message.tileRules||[]);
                if(message.selectedTileKey){tab('tile');tileUi.select(message.selectedTileKey);}
                if(state.restoredTiles){tileUi.restore(state.restoredTiles);state.restoredTiles=null;}
                if(transfer){
                    runtime.state.diagnostics=transfer.diagnostics||[];runtime.state.playing=transfer.playing;
                    runtime.state.fit=transfer.fit;runtime.state.zoom=transfer.zoom;runtime.resize();
                    $("grid").checked=transfer.grid;$("markers").checked=transfer.markers;$("map-bounds").checked=transfer.bounds!==false;
                    runtime.navigation.restore(transfer.camera?.pan);
                    tileUi.restore(transfer.tiles);
                    if(transfer.pendingCopy){state.pendingCopy=transfer.pendingCopy;runtime.state.placing=true;viewportPlacement(true);notice("Copia pronta. Clicca una casella per posizionarla; Esc annulla.");}
                    $("map-search").value=transfer.mapSearch||"";buildMaps();$("light-search").value=transfer.lightSearch||"";
                    $("pin-page").checked=!!transfer.pinned;runtime.select(state.selected,!!transfer.pinned);
                    if(transfer.ambientKey){state.ambient=state.commands.find(c=>c.key===transfer.ambientKey)||state.ambient;if(state.ambient)$("ambient-sources").value=state.ambient.key;fillAmbient();}
                    if(transfer.commandKey){state.command=state.commands.find(c=>c.key===transfer.commandKey)||state.command;if(state.command)$("commands").value=state.command.key;fillCommand();}
                    for(const [id,draft]of Object.entries(transfer.drafts||{})){if($(id)){$(id).value=draft.value;$(id).checked=draft.checked;}}
                    buildSources();document.querySelector('.inspector-scroll').scrollTop=transfer.inspectorScroll||0;$("sources").scrollTop=transfer.sourceScroll||0;
                    updateSceneStatus();
                }
                restoreScenarioDrafts();await sharedContext.tick();updateHistory(message);remember();
            } catch(error){state.loading=false;$("loading").textContent=String(error.stack||error);notice(error.message,true);}
        } else if(tileUi.receive(message)){if(message.dirty!==undefined)updateHistory(message);return;}
        else if(message.type==="windowState")updateWindowState(message.detached);
        else if(message.type==="ack")updateHistory(message);
        else if(message.type==="saved")notice(message.message,!message.ok);
        else if(message.type==="notice")notice(message.message);
        else if(message.type==="copyReady"){
            if(message.requestId!==state.copyRequest)return;
            state.copying=false;
            state.copyRequest=null;
            if(message.mapId===state.mapId){state.pendingCopy={mapId:message.mapId,token:message.token,eventId:message.eventId};runtime.state.placing=true;viewportPlacement(true);notice(`Luce dell’evento ${message.eventId} copiata. Clicca una casella per posizionarla; Esc annulla.`);}
            fillSourceActions();
        }
        else if(message.type==="hostError"){state.copying=false;cancelPlacement(false);fillSourceActions();notice(message.message,true);}
    }
    function handle(message){queue=queue.then(()=>receive(message)).catch(error=>{notice(error.message,true);$("loading").hidden=true;});return queue;}
    window.chrome?.webview?.addEventListener("message",event=>handle(event.data));
    window.ZiapLightingEditor={mapNavigation,regionPalette,sharedContext,receive:handle,state,exportViewState};

    function buildMaps(){
        const search=$("map-search").value.toLowerCase(), maps=state.workspace.maps, children=new Map();
        for(const m of maps){const p=maps.some(v=>v.id===m.parentId)?m.parentId:0;if(!children.has(p))children.set(p,[]);children.get(p).push(m);}
        const result=[],seen=new Set();
        function visit(map,depth){if(seen.has(map.id))return;seen.add(map.id);if(!search||`${map.id} ${map.name} ${map.displayName}`.toLowerCase().includes(search))result.push(`<option value="${map.id}" title="${escape(map.displayName)}">${escape("　".repeat(Math.min(depth,6))+map.displayName)}</option>`);for(const child of children.get(map.id)||[])visit(child,depth+1);}
        for(const map of children.get(0)||[])visit(map,0);for(const map of maps)visit(map,0);
        $("maps").innerHTML=result.join("");if(state.mapId)$("maps").value=String(state.mapId);
    }
    function sourceActive(source){
        if(!runtime.state.sprites)return false;const event=$gameMap.event(source.eventId);if(!event)return false;
        const pin=runtime.state.pins.get(source.eventId);if(pin)return pin.tag.toLowerCase()===source.tag.toLowerCase()&&runtime.isEnabled(event);
        const pageTag=Community.Lighting.getCLTag(Community.Lighting.getFirstComment.call(event));
        const chosen=source.pageIndex===null?!pageTag:event._pageIndex===source.pageIndex;
        return chosen&&event.getCLTag().toLowerCase()===source.tag.toLowerCase()&&runtime.isEnabled(event);
    }
    function buildSources(){
        const query=$("light-search").value.toLowerCase();$("sources").replaceChildren();
        for(const source of state.sources.filter(s=>`${s.eventId} ${s.eventName} ${s.tag}`.toLowerCase().includes(query))){
            const button=document.createElement("button");button.className=`source ${source.key===state.selected?.key?"selected":""} ${sourceActive(source)?"":"inactive"}`;button.dataset.key=source.key;
            button.innerHTML=`<strong><span class="dot">●</span>${source.eventId} · ${escape(source.eventName||"Evento")}</strong><small>${source.pageIndex===null?"Nota evento":`Pagina ${source.pageIndex+1} · primo commento`}</small><small>${escape(source.tag)}</small>`;
            button.onclick=()=>selectSource(source,true);$("sources").appendChild(button);
        }
        if(!$("sources").children.length)$("sources").innerHTML='<p class="empty">Nessuna sorgente luce trovata. Premi ＋ e scegli una casella sulla mappa.</p>';
    }
    function selectSource(source,focus){
        state.selected=source;$("light-fields").disabled=!source;$("pin-page").checked=false;
        if(!source)$("source-state").textContent="";
        $("source-title").textContent=source?`${source.eventId} · ${source.eventName||"Evento"}`:"Seleziona una luce";
        $("source-origin").textContent=source?`Map${String(state.mapId).padStart(3,"0")}.json → ${source.pageIndex===null?"nota evento":`pagina ${source.pageIndex+1}, primo commento`}`:"";
        fillSourceActions();
        if(source)fillLight();runtime.select(source,false);if(source&&focus){runtime.focus(source);tab("light");}buildSources();remember();
    }
    function fillLight(){
        if(!state.selected)return;const parsed=runtime.parse(state.selected.tag);
        const values={type:parsed.getLightType(),radius:parsed.getLightRadius(),brightness:Math.round(parsed.getLightBrightness()*100),direction:parsed.getLightDirection(),"offset-x":parsed.getLightXOffset(),"offset-y":parsed.getLightYOffset(),"light-id":parsed.getLightId()||"",period:parsed._clSwitch||"","beam-length":parsed.getLightFlashlightLength(),"beam-width":parsed.getLightFlashlightWidth(),"beam-direction":parsed.getLightFlashlightDirection()};
        for(const [id,value]of Object.entries(values))$(id).value=value;
        $("beam-on").checked=parsed._clOnOff===1;$("brightness-value").textContent=`B${values.brightness}`;
        $("color").value=parsed.getLightColor();$("color-hex").value=parsed.getLightColor();
        const cycle=parsed.getLightCycle();$("cycle").value=cycle?cycle.map(p=>`${p.color} ${p.duration}`).join(" "):"";
        $("color").disabled=!!cycle;$("color-hex").disabled=!!cycle;
        $("raw-tag").value=wrap(state.selected.tag);$("radial-fields").hidden=values.type==="flashlight";$("beam-fields").hidden=values.type!=="flashlight";
        fillWhen();
    }
    function fillSourceActions(){
        const source=state.selected,busy=state.loading||state.copying;
        $("detach").disabled=!state.map||busy;
        $("copy-light").disabled=!source||busy;
        $("delete-light").disabled=!source?.actions?.canDelete||busy;
        $("delete-light").title=source?.actions?.deleteReason||"Eliminabile solo una fonte luce ZIAP dedicata.";
        $("source-actions-hint").textContent=source&&!source.actions?.canDelete?source.actions?.deleteReason||"Questo evento è protetto. Copia crea una nuova fonte ZIAP con la sola luce.":"";
    }
    function viewportPlacement(active){document.getElementById("viewport").classList.toggle("placing-light",active);}
    function cancelPlacement(clearNotice=true){
        state.pendingCopy=null;state.copying=false;state.copyRequest=null;runtime.state.placing=false;viewportPlacement(false);
        if(clearNotice)notice("");
    }
    function copyLight(){
        if(!state.selected||state.loading||state.copying)return;
        cancelPlacement(false);state.copying=true;state.copyRequest=crypto.randomUUID();fillSourceActions();post({type:"copyLight",key:state.selected.key,requestId:state.copyRequest,direction:$gameMap.event(state.selected.eventId)?.direction()||2});
    }
    function deleteLight(){
        if(!state.selected?.actions?.canDelete||state.loading||state.copying)return;
        cancelPlacement();state.loading=true;$("light-fields").disabled=true;fillSourceActions();
        post({type:"deleteLight",key:state.selected.key});
    }
    $("copy-light").onclick=copyLight;$("delete-light").onclick=deleteLight;
    function history(type){
        if(state.loading)return;cancelPlacement(false);state.loading=true;$("light-fields").disabled=true;fillSourceActions();post({type});
    }
    function fillWhen(){
        const when=state.selected?.when;
        $("when-hint").textContent=when?.reason||"Le condizioni aggiuntive richiedono un evento luce dedicato gestito da ZIAP.";
        $("add-condition").hidden=!when?.supported;$("add-condition").disabled=state.loading||(when?.conditions.length||0)>=8;
        $("light-id").readOnly=!!when?.lightId;$("light-id").title=when?.lightId?"ID riservato alle condizioni Quando. Rimuovi le condizioni per cambiarlo.":"";
        const container=$("when-rules");container.replaceChildren();
        if(!when?.supported)return;
        const option=(value,text)=>new Option(text,String(value));
        when.conditions.forEach((rule,index)=>{
            const row=document.createElement("div");row.className="when-rule";
            const kind=document.createElement("select");kind.setAttribute("aria-label",`Tipo condizione ${index+1}`);
            for(const [value,text]of [["switch","Switch"],["variable","Variabile"],["selfSwitch","Self Switch evento"]])kind.add(option(value,text));kind.value=rule.kind;
            const target=document.createElement("select");target.setAttribute("aria-label",`Riferimento condizione ${index+1}`);
            const entries=rule.kind==="selfSwitch"?state.map.events.filter(Boolean).map(e=>[e.id,e.name]):(rule.kind==="switch"?$dataSystem.switches:$dataSystem.variables).map((name,id)=>[id,name]).slice(1);
            for(const [id,name]of entries)target.add(option(id,`${String(id).padStart(3,"0")} · ${name||"Senza nome"}`));target.value=String(rule.targetId);
            const letter=document.createElement("select");letter.setAttribute("aria-label",`Lettera Self Switch ${index+1}`);for(const value of ["A","B","C","D"])letter.add(option(value,value));letter.value=rule.letter;letter.hidden=rule.kind!=="selfSwitch";
            const operator=document.createElement("select");operator.setAttribute("aria-label",`Confronto condizione ${index+1}`);
            for(const [value,text]of rule.kind==="variable"?[["eq","="],["ne","≠"],["ge","≥"],["gt",">"],["le","≤"],["lt","<"]]:[["on","ON"],["off","OFF"]])operator.add(option(value,text));operator.value=rule.operator;
            const value=document.createElement("input");value.type="number";value.step="1";value.min="-2147483648";value.max="2147483647";value.value=String(rule.value);value.hidden=rule.kind!=="variable";value.setAttribute("aria-label",`Valore variabile ${index+1}`);
            const remove=document.createElement("button");remove.type="button";remove.textContent="Rimuovi";remove.setAttribute("aria-label",`Rimuovi condizione ${index+1}`);
            const commit=()=>{
                const next={kind:kind.value,targetId:+target.value,operator:operator.value,value:+value.value,letter:letter.value};
                if(!Number.isInteger(next.value)||next.value < -2147483648 || next.value > 2147483647){notice("Inserisci un valore intero valido.",true);return;}
                const rules=structuredClone(when.conditions);rules[index]=next;saveWhen(rules);
            };
            kind.onchange=()=>{const rules=structuredClone(when.conditions);rules[index]={kind:kind.value,targetId:kind.value==="selfSwitch"?state.map.events.find(Boolean).id:1,operator:kind.value==="variable"?"ge":"on",value:0,letter:"A"};saveWhen(rules);};
            target.onchange=operator.onchange=letter.onchange=value.onchange=commit;
            remove.onclick=()=>saveWhen(when.conditions.filter((_,i)=>i!==index));
            row.append(kind,target,letter,operator,value,remove);container.append(row);
        });
    }
    function saveWhen(conditions){
        if(state.loading||!state.selected?.when?.supported)return;
        const key=state.selected.key;state.loading=true;$("light-fields").disabled=true;
        $("detach").disabled=true;$("attach-event").disabled=true;
        post({type:"when",key,conditions});
    }
    $("add-condition").onclick=()=>{if(state.selected?.when?.supported)saveWhen([...state.selected.when.conditions,{kind:"switch",targetId:1,operator:"on",value:0,letter:"A"}]);};
    function wrap(tag){const key=state.workspace.parameters["Note Tag Key"];return key?`<${key}: ${tag}>`:tag;}
    function editTag(tag,gesture){
        if(!state.selected||state.loading)return;
        state.selected.tag=tag;post({type:"tag",key:state.selected.key,tag,gesture});
        runtime.updateTag(state.selected.key,tag);fillLight();remember();
        const sourceButton=$("sources").querySelector(`[data-key="${state.selected.key}"] small:last-child`);if(sourceButton)sourceButton.textContent=tag;
    }
    function tokens(field,value){
        const source=state.selected;if(!source)return;const list=source.tag.split(" "),parsed=runtime.parse(source.tag);let index=-1;
        const numeric=t=>t!==""&&Number.isFinite(+t);
        if(field==="type"){
            const color=parsed.getLightColor(),x=parsed.getLightXOffset(),y=parsed.getLightYOffset(),id=parsed.getLightId(),period=parsed._clSwitch;
            return `${value} ${value==="flashlight"?"L8 W12":"150"} ${color} ${value==="flashlight"?"on":"B25"}${x?` x${x}`:""}${y?` y${y}`:""}${period?` ${period}`:""}${id?` ${id}`:""}`;
        }
        if(field==="radius")index=list.findIndex((v,i)=>i>0&&numeric(v));
        else if(field==="color")index=list.findIndex((v,i)=>i>0&&v.startsWith("#"));
        else if(field==="period")index=list.findIndex(v=>/^(day|night)$/i.test(v));
        else if(field==="id")index=list.findIndex((v,i)=>i>1&&v.toLowerCase()===String(parsed.getLightId()).toLowerCase());
        else if(field==="on"){
            index=list.findIndex(v=>/^(on|off)$/i.test(v));
            if(index<0){const ns=list.map((v,i)=>numeric(v)?i:-1).filter(i=>i>0);index=ns[2]??-1;}
        } else if(field==="l"||field==="w"){
            const ns=list.map((v,i)=>numeric(v)?i:-1).filter(i=>i>0);
            index=list.findIndex(v=>v[0]?.toLowerCase()===field);if(index<0)index=ns[field==="l"?0:1]??-1;
        } else index=list.findIndex((v,i)=>i>0&&v[0]?.toLowerCase()===field);
        const token=["radius","color","period","id","on"].includes(field)?String(value):field+value;
        if(index>=0){if(token)list[index]=token;else list.splice(index,1);}else if(token){if(field==="radius")list.splice(1,0,token);else list.push(token);}
        return list.join(" ");
    }
    const gestures=new Map();
    function gestureFor(id){if(!gestures.has(id))gestures.set(id,crypto.randomUUID());return gestures.get(id);}
    for(const [id,field]of Object.entries({type:"type",radius:"radius",brightness:"b",direction:"d","offset-x":"x","offset-y":"y","light-id":"id",period:"period","beam-length":"l","beam-width":"w","beam-direction":"d"})){
        const input=$(id);input.addEventListener("input",()=>{
            if(input.type==="number"&&(!input.value||!Number.isFinite(+input.value)))return;
            if(id==="light-id"&&input.value&&/^[bdxy]/i.test(input.value)){notice("Un ID luce non può iniziare con b, d, x o y: il plugin li interpreta come parametri.",true);return;}
            editTag(tokens(field,input.value),gestureFor(id));
        });input.addEventListener("change",()=>gestures.delete(id));input.addEventListener("blur",()=>gestures.delete(id));
    }
    $("beam-on").onchange=()=>editTag(tokens("on",$("beam-on").checked?"on":"off"));
    for(const id of ["color","color-hex"])$(id).addEventListener(id==="color"?"input":"change",()=>{const value=$(id).value;if(/^#(?:[0-9a-f]{3}){1,2}$/i.test(value))editTag(tokens("color",value),gestureFor(id));else notice("Usa un colore #RGB o #RRGGBB.",true);});
    $("color").addEventListener("change",()=>gestures.delete("color"));
    $("apply-tag").onclick=()=>{let tag=$("raw-tag").value.trim();if(tag.startsWith("<")){const colon=tag.indexOf(":");tag=tag.slice(colon+1,-1).trim();}editTag(tag);};
    function cycleTag(value){const list=state.selected.tag.split(" ");const start=list.findIndex(v=>v.toLowerCase()==="cycle");if(start>=0){let end=start+1;while(/^#[0-9a-f]+$/i.test(list[end]||"")){end++;if(Number.isFinite(+list[end]))end++;else break;}list.splice(start,end-start,...(value?value.split(/\s+/):["#ffe599"]));}else if(value){const color=list.findIndex(v=>v.startsWith("#"));list.splice(color>=0?color:2,color>=0?1:0,...value.split(/\s+/));}return list.join(" ");}
    $("apply-cycle").onclick=()=>{const list=$("cycle").value.trim().split(/\s+/);if(list.length<2||list.length%2||list.some((v,i)=>i%2?!Number.isFinite(+v)||+v<1:!/^#(?:[0-9a-f]{3}){1,2}$/i.test(v))){notice("Inserisci coppie colore + durata positiva in frame.",true);return;}editTag(cycleTag("cycle "+list.join(" ")));};
    $("remove-cycle").onclick=()=>{if(state.selected)editTag(cycleTag(""));};
    $("pin-page").onchange=()=>{runtime.select(state.selected,$("pin-page").checked);updateSceneStatus();};

    function buildCommands(){
        const previous=state.ambient?.key,ambient=state.commands.filter(c=>c.command==="setTint");
        $("ambient-sources").innerHTML=ambient.map(c=>`<option value="${c.key}">Evento ${c.eventId} · Pagina ${c.pageIndex+1} · #${c.commandIndex+1}</option>`).join("");
        state.ambient=ambient.find(c=>c.key===previous)||ambient.find(c=>$gameMap.event(c.eventId)?._pageIndex===c.pageIndex)||ambient[0]||null;
        if(state.ambient)$("ambient-sources").value=state.ambient.key;
        $("daynight").checked=Community.Lighting.getCLTag(state.map.note||"").toLowerCase().startsWith("daynight");
        fillAmbient();
        const otherCommands=state.commands.filter(c=>c.command!=='tileLight');
        $("commands").innerHTML=otherCommands.map(c=>`<option value="${c.key}">EV${c.eventId} / P${c.pageIndex+1} · ${escape(c.command)}</option>`).join("");
        state.command=otherCommands[0]||null;fillCommand();
        const called=new Set();for(const ev of state.map.events.filter(Boolean))for(const page of ev.pages)for(const c of page.list)if(c.code===117)called.add(c.parameters[0]);
        const common=runtime.getCommonEvents().filter(c=>c&&called.has(c.id));
        $("common-sources").textContent=common.map(c=>{const light=c.list.filter(v=>v.code===357&&v.parameters[0]==="Community_Lighting_MZ");return `${c.id} · ${c.name}: ${light.map(v=>v.parameters[1]).join(", ")||"nessun comando CL diretto"}`;}).join("\n")||"Nessun evento comune richiamato direttamente.";
    }
    function fillAmbient(){
        const source=state.ambient;$("ambient-origin").textContent=source?`Map${String(state.mapId).padStart(3,"0")}.json → Evento ${source.eventId}, Pagina ${source.pageIndex+1}, comando ${source.commandIndex+1}${source.indent?" · condizionale":""}`:"Nessun Set Tint presente. Puoi creare un evento di inizializzazione eseguito una volta per ingresso.";
        if(Community.Lighting.daynightset)$("ambient-origin").textContent+=" Il ciclo giorno/notte controlla la tinta effettiva; Set Tint verrà usato quando il ciclo sarà disattivato.";
        const color=source?.arguments.color||"#29241e";$("ambient-hex").value=color;$("ambient-color").value=/^#[0-9a-f]{6}$/i.test(color)?color:"#29241e";$("ambient-fade").value=source?.arguments.fadeSpeed||"0";
        $("ambient-color").disabled=!source;$("ambient-hex").disabled=!source;$("ambient-fade").disabled=!source;$("create-ambient").hidden=!!source;
    }
    function editCommand(source,args,gesture){
        if(!source)return;Object.assign(source.arguments,args);const [ei,pi,ci]=source.key.split(":").map(Number);
        state.map.events[ei].pages[pi].list[ci].parameters[3]=structuredClone(source.arguments);$dataMap.events[ei].pages[pi].list[ci].parameters[3]=structuredClone(source.arguments);
        post({type:"command",key:source.key,arguments:args,gesture});runtime.command(source.command,source.arguments);runtime.refresh();
        notice(`${source.command} applicato allo stato di anteprima${source.indent?" · sorgente condizionale":""}.`);
    }
    $("ambient-sources").onchange=()=>{state.ambient=state.commands.find(c=>c.key===$("ambient-sources").value);fillAmbient();};
    for(const id of ["ambient-color","ambient-hex"])$(id).addEventListener(id==="ambient-color"?"input":"change",()=>{const value=$(id).value;if(value===""||/^#(?:[0-9a-f]{3}){1,2}$/i.test(value)){editCommand(state.ambient,{color:value},gestureFor(id));if(id==="ambient-color")$("ambient-hex").value=value;else if(value.length===7)$("ambient-color").value=value;}});
    $("ambient-color").addEventListener("change",()=>gestures.delete("ambient-color"));
    $("ambient-fade").onchange=()=>editCommand(state.ambient,{fadeSpeed:$("ambient-fade").value});
    $("daynight").onchange=()=>post({type:"daynight",enabled:$("daynight").checked});
    $("create-ambient").onclick=()=>post({type:"addAmbient",color:$("ambient-color").value});
    $("commands").onchange=()=>{state.command=state.commands.find(c=>c.key===$("commands").value);fillCommand();};
    function fillCommand(){
        $("command-fields").replaceChildren();if(!state.command)return;
        for(const [key,value] of Object.entries(state.command.arguments)){
            const label=document.createElement("label");label.textContent=key;const input=document.createElement("input");input.type="text";input.value=value;input.spellcheck=false;
            input.oninput=()=>editCommand(state.command,{[key]:input.value},gestureFor("command-"+key));input.onblur=()=>gestures.delete("command-"+key);label.appendChild(input);$("command-fields").appendChild(label);
        }
    }
    $("preview-command").onclick=()=>{if(state.command){runtime.command(state.command.command,state.command.arguments);runtime.refresh();notice(`${state.command.command} eseguito solo nell’anteprima.`);}};

    const draftScenarioFields={switches:'switches',variables:'variables','self-switches':'selfSwitches','light-states':'lights','player-x':'playerX','player-y':'playerY','player-direction':'direction','lighting-enabled':'enabled'};
    function captureScenarioDrafts(){
        if(!state.map||state.loading||!runtime.state.sprites)return;
        const s=state.scenario,drafts={};
        for(const [id,key]of Object.entries(draftScenarioFields)){const input=$(id);let expected;
            if(['switches','variables','selfSwitches','lights'].includes(key))expected=JSON.stringify(s[key]||{});
            else if(key==='enabled')expected=s.enabled!==false;
            else expected=String(s[key]??(key==='direction'?2:key==='playerX'?$gamePlayer.x:$gamePlayer.y));
            const value=key==='enabled'?input.checked:input.value;if(value!==expected)drafts[id]=value;
        }
        if(Object.keys(drafts).length)state.scenarioDrafts[state.mapId]=drafts;else delete state.scenarioDrafts[state.mapId];
    }
    function restoreScenarioDrafts(){
        const drafts=state.scenarioDrafts[state.mapId]||{};
        for(const [id,value]of Object.entries(drafts))if(draftScenarioFields[id]){if(id==='lighting-enabled')$(id).checked=!!value;else $(id).value=value;}
        $('scenario-draft-status').hidden=!Object.keys(drafts).length;
    }
    for(const id of Object.keys(draftScenarioFields))$(id).addEventListener('input',()=>{captureScenarioDrafts();restoreScenarioDrafts();remember();});
    function fillState(){const s=state.scenario;for(const [id,key]of Object.entries({switches:"switches",variables:"variables","self-switches":"selfSwitches","light-states":"lights"}))$(id).value=JSON.stringify(s[key]||{});
        $("player-x").value=s.playerX??$gamePlayer.x;$("player-y").value=s.playerY??$gamePlayer.y;$("player-direction").value=s.direction||2;$("lighting-enabled").checked=s.enabled!==false;$("hour").value=s.hour??Community.Lighting.hours()+Community.Lighting.minutes()/60;updateHourLabel();}
    function readState(){const {runtime:captured,...retained}=state.scenario;const result={...retained,playerX:+$("player-x").value,playerY:+$("player-y").value,direction:+$("player-direction").value,hour:+$("hour").value,enabled:$("lighting-enabled").checked};
        for(const [id,key]of Object.entries({switches:"switches",variables:"variables","self-switches":"selfSwitches","light-states":"lights"})){const value=JSON.parse($(id).value);if(!value||typeof value!=="object"||Array.isArray(value))throw new Error("Lo stato deve contenere oggetti JSON.");result[key]=value;}
        if(result.playerX<0||result.playerY<0||result.playerX>=state.map.width||result.playerY>=state.map.height)throw new Error("La posizione del giocatore è fuori dalla mappa.");return result;}
    async function applyState(){try{const camera=runtime.navigation.camera();state.scenario=readState();delete state.scenarioDrafts[state.mapId];await runtime.loadMap(state.mapId,currentMap(),state.scenario,camera);runtime.select(state.selected,$("pin-page").checked);buildSources();tileUi.sceneChanged();remember();}catch(error){notice(error.message,true);}}
    function currentMap(){const map=structuredClone($dataMap);if(FHD.FusionMaps.planFor($dataMap)&&state.map?.data?.length===map.data.length)for(let i=0;i<map.width*map.height*4;i++)map.data[i]=state.map.data[i];return map;}
    $("apply-state").onclick=applyState;
    function updateHourLabel(){const value=+$("hour").value;$("hour-value").textContent=`${String(Math.floor(value)).padStart(2,"0")}:${String(Math.round(value%1*60)).padStart(2,"0")}`;}
    $("hour").oninput=()=>{updateHourLabel();if(!state.map)return;state.scenario.hour=+$("hour").value;runtime.setHour(state.scenario.hour);runtime.refresh();remember();};
    $("save-scenario").onclick=()=>{try{state.scenario=readState();localStorage.setItem(memoryKey()+":"+state.mapId,JSON.stringify(state.scenario));remember();notice("Scenario salvato nelle preferenze locali di Studio.");}catch(e){notice(e.message,true);}};
    $("reset-state").onclick=async()=>{const camera=runtime.navigation.camera();delete state.scenarioDrafts[state.mapId];state.scenario={switches:{},variables:{},selfSwitches:{},lights:{},actorId:$dataSystem.partyMembers?.[0]||1,playerX:0,playerY:0,direction:2,hour:Number(state.workspace.parameters["Daynight Initial Hour"])||0,enabled:true,skillId:null,tilesetId:state.map.tilesetId};await runtime.loadMap(state.mapId,currentMap(),state.scenario,camera);fillState();buildSources();runtime.select(state.selected);tileUi.sceneChanged();remember();};
    $("import-state").onclick=async()=>{try{const snapshot=JSON.parse($("runtime-state").value);state.scenario={...state.scenario,runtime:snapshot};await runtime.loadMap(state.mapId,currentMap(),state.scenario);runtime.state.playing=false;commandLabel($("play"),"Riproduci","play-outline");fillState();runtime.select(state.selected);tileUi.sceneChanged();notice("Stato runtime importato. Anteprima in pausa.");remember();}catch(e){notice(e.message,true);}};
    runtime.setCallbacks({change:updateSceneStatus,select:eventId=>{const candidates=state.sources.filter(s=>s.eventId===eventId);selectSource(candidates.find(sourceActive)||candidates[0],false);},drag:(values,gesture)=>{
        if("placeX"in values){
            const copy=state.pendingCopy;cancelPlacement();state.loading=true;$("light-fields").disabled=true;fillSourceActions();
            if(copy){state.newLight=false;post({type:"pasteLight",token:copy.token,x:values.placeX,y:values.placeY});}
            else {state.newLight=true;post({type:"addLight",x:values.placeX,y:values.placeY});}
            return;
        }
        if(!state.selected)return;let tag;
        if("radius"in values)tag=tokens("radius",values.radius);else{tag=tokens("x",values.x);state.selected.tag=tag;tag=tokens("y",values.y);}editTag(tag,gesture);
    }});
    function updateSceneStatus(){
        if(!runtime.state.sprites)return;
        const allCount=$gameMap.events().filter(e=>["light","fire","flashlight"].includes(e.getLightType())).length;
        const count=$gameMap.events().filter(e=>!runtime.tiles.managed(e)&&["light","fire","flashlight"].includes(e.getLightType())).length;
        const paused=!runtime.state.playing;$("scene-status").textContent=`${Graphics.width} × ${Graphics.height} · ${$gameMap.tileWidth()} px/tile · ${count} eventi luce · ${runtime.tiles.count()} luci tile · frame ${runtime.state.frame}`;
        let badge="";if(!ConfigManager.cLighting)badge="Effetti luce disattivati nelle opzioni";else if(!$gameVariables.GetScriptActive())badge="Plugin disattivato da un comando";else if(!allCount&&state.workspace.parameters["Light event required"]==="true")badge="Maschera inattiva: il plugin richiede almeno un evento luce";
        if(runtime.tiles.isForced())badge+="\nRegola tile eseguita in anteprima. Termina la prova nella scheda Tile per tornare allo stato ricostruito.";
        if(runtime.state.diagnostics.length)badge+="\nStato iniziale parziale: controlla la scheda Stato o importa uno stato dal gioco.";
        if($("pin-page").checked)badge+="\nSorgente isolata: stato di prova forzato";
        $("scene-badge").textContent=badge.trim();$("scene-badge").hidden=!badge.trim();
        $("diagnostics").textContent=runtime.state.diagnostics.join("\n")||"Inizializzazioni supportate risolte dal runtime MZ. Movimento ed eventi di storia si verificano nel playtest.";
        if(state.selected){const ev=$gameMap.event(state.selected.eventId),active=sourceActive(state.selected);$("source-state").textContent=active?`Attiva · pagina ${ev._pageIndex+1}`:`Non attiva in questo stato · pagina evento ${ev?ev._pageIndex+1:"—"}`;$("source-state").classList.toggle("warn",!active);}
        for(const source of state.sources){const button=$("sources").querySelector(`[data-key="${source.key}"]`);if(button)button.classList.toggle("inactive",!sourceActive(source));}
        commandLabel($("play"),paused?"Riproduci":"Pausa",paused?"play-outline":"pause-outline");
        tileUi.refresh();
    }
    $("maps").onchange=()=>{if(!$("maps").value)return;cancelPlacement(false);state.scenario=JSON.parse(localStorage.getItem(memoryKey()+":"+$("maps").value)||"{}");state.loading=true;fillSourceActions();$("light-fields").disabled=true;$("loading").hidden=false;$("loading").textContent="Caricamento della mappa…";post({type:"loadMap",mapId:+$("maps").value});};
    $("map-search").oninput=buildMaps;$("light-search").oninput=buildSources;
    document.querySelectorAll("[data-tab]").forEach(b=>b.onclick=()=>{tab(b.dataset.tab);remember();});
    $("fit").onclick=()=>runtime.zoom("fit");$("one").onclick=()=>runtime.zoom(1);
    $("zoom-in").onclick=()=>runtime.zoom(canvasScale()*1.2);$("zoom-out").onclick=()=>runtime.zoom(Math.max(.05,canvasScale()/1.2));
    for(const id of ["grid","markers","map-bounds"])$(id).onchange=()=>runtime.tick(false);
    function canvasScale(){return $("stage").getBoundingClientRect().width/Graphics.width;}
    function formatKey(){return memoryKey()+":screen";}
    function chosenFormat(){const formats=runtime.frameFormats();return formats.find(f=>f.id===$("screen-format").value)||formats[0];}
    function fillFormats(){
        $("screen-format").innerHTML=runtime.frameFormats().map(f=>`<option value="${f.id}">${escape(`${f.label} · ${f.width}×${f.height}`)}</option>`).join("");
        $("screen-format").value=localStorage.getItem(formatKey())||"project";if(!$("screen-format").value)$("screen-format").value="project";
        const format=chosenFormat();runtime.setFrame(format.width,format.height);
    }
    $("screen-format").onchange=async()=>{
        const format=chosenFormat();localStorage.setItem(formatKey(),format.id);
        if(!state.map||!runtime.state.sprites){runtime.setFrame(format.width,format.height);return;}
        if(state.loading)return;
        const {fit,zoom,playing}=runtime.state,center=runtime.navigation.center(),scene=runtime.snapshot(),diagnostics=[...runtime.state.diagnostics];
        if(!runtime.setFrame(format.width,format.height))return;
        state.loading=true;$("screen-format").disabled=true;runtime.state.playing=false;
        try{
            await runtime.loadMap(state.mapId,currentMap(),{...state.scenario,runtime:scene});
            runtime.state.diagnostics=diagnostics;runtime.select(state.selected,$("pin-page").checked);tileUi.sceneChanged();
            runtime.zoom(fit?"fit":zoom);runtime.navigation.moveTo(center.x,center.y);
        }catch(error){notice(error.message,true);}
        finally{state.loading=false;$("screen-format").disabled=false;runtime.state.playing=playing;updateSceneStatus();}
        remember();
    };
    $("play").onclick=()=>{runtime.state.playing=!runtime.state.playing;updateSceneStatus();};$("step").onclick=()=>{runtime.state.playing=false;runtime.tick(true);updateSceneStatus();};
    $("save").onclick=()=>post({type:"save"});$("undo").onclick=()=>history("undo");$("redo").onclick=()=>history("redo");
    $("discard").onclick=()=>$("discard-dialog").showModal();$("cancel-discard").onclick=()=>$("discard-dialog").close();$("confirm-discard").onclick=()=>{post({type:"discard"});$("discard-dialog").close();};
    $("add-light").onclick=()=>{if(state.loading||state.copying||!state.map)return;cancelPlacement(false);runtime.state.placing=true;viewportPlacement(true);notice("Clicca sulla casella in cui creare la luce. Esc annulla.");};
    function selectedExistingEvent(){return state.map?.events.find(event=>event&&event.id===+$("event-picker").value);}
    function buildEventPicker(){
        const previous=$("event-picker").value,query=$("event-search").value.toLowerCase();
        const events=(state.map?.events||[]).filter(event=>event&&`${event.id} ${String(event.id).padStart(3,"0")} ${event.name}`.toLowerCase().includes(query));
        $("event-picker").innerHTML=events.map(event=>`<option value="${event.id}">${escape(`${String(event.id).padStart(3,"0")} · ${event.name||"Evento"} (${event.x}, ${event.y})${state.sources.some(source=>source.eventId===event.id)?" · ha già luci":""}`)}</option>`).join("");
        if(events.some(event=>String(event.id)===previous))$("event-picker").value=previous;
        buildEventScopes();
    }
    function buildEventScopes(){
        const event=selectedExistingEvent(),previous=$("event-scope").value;
        $("event-scope").innerHTML='<option value="note">Nota evento · predefinita per tutte le pagine</option>';
        if(event&&state.workspace.parameters["Note Tag Key"])
            event.pages.forEach((_,index)=>{const option=document.createElement("option");option.value=String(index);option.textContent=`Solo pagina ${index+1} · primo commento`;$("event-scope").appendChild(option);});
        if([...$("event-scope").options].some(option=>option.value===previous))$("event-scope").value=previous;
        updateEventHint();
    }
    function updateEventHint(){
        const event=selectedExistingEvent(),page=$("event-scope").value;
        $("confirm-event").disabled=!event;$("confirm-event").textContent="Aggiungi luce";
        if(!event){$("event-hint").textContent="Nessun evento corrisponde alla ricerca.";return;}
        const index=state.map.events.indexOf(event),key=page==="note"?`${index}:note`:`${index}:page:${page}`;
        if(state.sources.some(source=>source.key===key)){
            $("confirm-event").textContent="Seleziona luce esistente";
            $("event-hint").textContent="Questa destinazione ha già una sorgente luce: verrà selezionata senza aggiungere altri tag.";return;
        }
        const current=$dataMap.events[index];let text=current.note||"";
        if(page!=="note"){
            const list=current.pages[+page].list;text="";
            if(list[0]?.code===108){let end=1;while(list[end]?.code===408)end++;text=list.slice(0,end).map(command=>command.parameters[0]).join("\n");}
        }
        const tag=Community.Lighting.getCLTag(text);
        if(tag){$("confirm-event").disabled=true;$("event-hint").textContent="Questa destinazione contiene un altro tag di Community Lighting. Scegli una pagina o una destinazione diversa.";}
        else $("event-hint").textContent=page==="note"?"La luce segue l’evento. I tag nel primo commento di una pagina hanno la precedenza sulla nota dell’evento.":"La luce sarà attiva con questa pagina. I commenti e i comandi già presenti vengono conservati.";
    }
    $("attach-event").onclick=()=>{if(!state.map||state.loading)return;$("event-search").value="";buildEventPicker();$("event-dialog").showModal();$("event-search").focus();};
    $("event-search").oninput=buildEventPicker;$("event-picker").onchange=buildEventScopes;$("event-scope").onchange=updateEventHint;
    $("cancel-event").onclick=()=>$("event-dialog").close();
    $("confirm-event").onclick=()=>{
        const event=selectedExistingEvent();if(!event||$("confirm-event").disabled)return;
        const page=$("event-scope").value;state.loading=true;$("light-fields").disabled=true;$("event-dialog").close();
        post({type:"attachLight",eventId:event.id,pageIndex:page==="note"?null:+page});
    };
    $("detach").onclick=()=>{if(!state.map||state.loading)return;post({type:"toggleDetach",viewState:exportViewState()});};
    $("capture").onclick=()=>{if(state.map)post({type:"capture",png:runtime.capture()});};
    $("compare").onchange=async()=>{try{const file=$("compare").files[0];if(!file)return;const result=await runtime.compare(file);$("comparison-badge").hidden=false;$("comparison-badge").textContent=`Differenza: ${result.percent.toFixed(3)}% dei pixel · soglia 2/255 · errore medio ${result.mean.toFixed(3)}`;$("clear-comparison").hidden=false;updateSceneStatus();}catch(e){notice(e.message,true);}};
    $("clear-comparison").onclick=()=>{runtime.clearComparison();$("comparison-badge").hidden=true;$("clear-comparison").hidden=true;$("compare").value="";};
    function launch(freeze){if(!state.map)return;runtime.state.playing=false;runtime.tick(false);post({type:"playtest",snapshot:{...runtime.snapshot(),freeze,previewScenario:state.scenario}});updateSceneStatus();}
    $("reference").onclick=()=>launch(true);
    document.addEventListener("keydown",event=>{
        if(event.key==="Escape"){cancelPlacement();tileUi.cancelTool();fillSourceActions();}
        if(event.ctrlKey&&event.key.toLowerCase()==="s"){event.preventDefault();post({type:"save"});return;}
        if(event.target.closest("input,textarea,select,[contenteditable=true]")||document.querySelector("dialog[open]"))return;
        if(state.activeTab==='tile'&&event.key==='Delete'&&!event.repeat){event.preventDefault();tileUi.deleteSelected();return;}
        if(state.activeTab==="light"&&!event.repeat){
            if(event.key==="Delete"&&state.selected?.actions?.canDelete){event.preventDefault();deleteLight();return;}
            if(event.ctrlKey&&event.key.toLowerCase()==="c"&&!window.getSelection()?.toString()){event.preventDefault();copyLight();return;}
        }
        if(event.ctrlKey&&event.key.toLowerCase()==="z"){event.preventDefault();history("undo");}
        if(event.ctrlKey&&event.key.toLowerCase()==="y"){event.preventDefault();history("redo");}
    });
    post({type:"ready"});
})();
