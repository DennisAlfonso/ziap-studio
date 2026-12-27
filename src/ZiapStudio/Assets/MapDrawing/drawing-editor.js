(() => {
    'use strict';
    const $=id=>document.getElementById(id),author=window.ZiapMapAuthoring,root=window.ZIAP_PROJECT_ROOT||'https://project.ziap/';
    const names={pencil:'Matita',erase:'Gomma',rectangle:'Rettangolo',ellipse:'Ellisse',fill:'Riempimento',pick:'Contagocce',pan:'Sposta la vista',select:'Seleziona area',paste:'Incolla area'};
    const state={workspace:null,mapId:0,map:null,model:null,revision:0,request:0,pending:false,loading:true,error:null,dirty:false,
        safety:{blocked:true,canSave:false},tool:'pencil',layer:'auto',visible:[true,true,true,true],tilesetId:0,sheet:'A',brush:null,fixedBrush:false,size:1,camera:{x:0,y:0,zoom:1},cameras:{},recent:[],stroke:null,hover:null,space:false,
        area:null,clipboard:null,copyLayers:[true,true,true,true],ignoreEmpty:false,pasteAnchor:null,review:{open:false,view:'draft',baseline:'applied',highlight:true,cursor:0},comparison:null,original:null,applied:null};
    let app,world,tilemap,grid,ink,markers,areaInk,changeInk,reviewCache,pastePreview,planKey='',eventSprites=[],paletteRecords=[],paletteSelection=null,paletteGeneration=0,visualGeneration=0,serial=0,materialIntent=0,prefabs=null,prefabInk=null;
    const bitmapCache=new Map(),palettes=new Map();let viewState=null;
    const library=window.ZiapMapMaterialLibrary.create({post,getStamp:libraryStamp,getMaterial:()=>state.brush?{brush:structuredClone(state.brush),fixed:!!state.fixedBrush}:null,use:useLibrary,thumbnail:libraryThumbnail,remember,viewChanged:view=>{$('prefab-panel').hidden=view!=='events';if(view==='events'&&['paste','select'].includes(state.tool))setTool('pencil');if(view==='events'){ink?.clear();if(state.area){state.area=null;drawArea();}}prefabs?.setActive(view==='events');if(state.map)controls();}});
    const psychic=window.ZiapPsychicEditor.create({post,mapId:()=>state.mapId,assign:(event,id)=>prefabs.assignPuzzle(event,id),closed:()=>{if(prefabs?.active&&state.mapId)post({type:'prefabs',mapId:state.mapId});}});
    // Scheda «Eventi»: mentre è aperta i clic sulla mappa lavorano sui prefabbricati, non sui tile.
    window.ZiapMapPrefabs.editor=psychic;
    prefabs=window.ZiapMapPrefabs.create({post,requestId:()=>++serial,
        ready:()=>!!state.model&&!state.loading&&!state.pending&&!state.safety.blocked&&!state.error&&state.review.view==='draft',
        mapId:()=>state.mapId,mapSize:()=>state.map||{width:0,height:0},occupied:p=>state.map.events.some(e=>e&&e.x===p.x&&e.y===p.y),
        toWorld:()=>state.camera,refresh:()=>{if(prefabInk)prefabs.draw(prefabInk);},remember:()=>remember(),busy:()=>{state.pending=true;controls();},animating:()=>$('animations').checked,
        imageOf:id=>{const page=state.map.events[id]?.pages[0];return page?{image:page.image,speed:page.moveSpeed}:null;},
        thumbnail:eventThumbnail,
        focus:item=>{const c=state.camera,z=c.zoom,x=(item.x+.5)*48,y=(item.y+.5)*48;if(x<c.x||y<c.y||x>c.x+app.screen.width/z||y>c.y+app.screen.height/z){c.x=x-app.screen.width/z/2;c.y=y-app.screen.height/z/2;camera();remember();}}});
    // Il fotogramma di un evento (personaggio o tile) al centro della scheda. Falso finché l'immagine non è pronta.
    function eventThumbnail(canvas,image,pattern){
        if(!state.map)return false;const context=canvas.getContext('2d');context.imageSmoothingEnabled=false;
        if(image.tileId){const set=state.workspace.tilesets[state.map.tilesetId];if(!set?.tilesetNames[FHD.FusionMaps.tileSlot(image.tileId)])return false;
            const sheet=bitmap(set.tilesetNames[FHD.FusionMaps.tileSlot(image.tileId)]);if(!sheet.isReady())return false;
            context.clearRect(0,0,canvas.width,canvas.height);drawTile(context,state.map.tilesetId,image.tileId,(canvas.width-72)/2,(canvas.height-72)/2,72);return true;}
        if(!image.characterName)return false;
        const sheet=ImageManager.loadCharacter(image.characterName);if(!sheet.isReady())return false;
        const big=ImageManager.isBigCharacter(image.characterName),w=sheet.width/(big?3:12),h=sheet.height/(big?4:8),index=big?0:image.characterIndex;
        const sx=((index%4)*3+pattern)*w,sy=(Math.floor(index/4)*4+image.direction/2-1)*h,scale=Math.min(2,(canvas.width-8)/w,(canvas.height-8)/h);
        context.clearRect(0,0,canvas.width,canvas.height);context.drawImage(sheet._canvas||sheet._image,sx,sy,w,h,(canvas.width-w*scale)/2,(canvas.height-h*scale)/2,w*scale,h*scale);return true;
    }
    async function showEvents(events){
        state.map.events=events;$dataMap=structuredClone(state.map);DataManager.onLoad($dataMap);$gameMap.setup(state.mapId);
        await rebuild(true);
    }
    const mapPlaytest=window.ZiapMapPlaytest.create({post,notice,viewport:$('stage'),point:position,context:()=>state.map?{mapId:state.mapId,width:state.map.width,height:state.map.height,x:state.hover?.x??state.area?.x,y:state.hover?.y??state.area?.y,busy:state.review.view!=='draft'||state.pending||state.loading||state.paletteLoading||!!state.stroke||state.safety.blocked||!!state.error}:null});
    const sharedContext=window.ZiapMapContext.create({tool:'drawing',post,notice,viewport:$('viewport'),adapter:{
        ready:()=>!!state.map&&!!app&&!state.loading&&!state.pending&&!state.paletteLoading&&!state.stroke&&!state.safety.blocked&&!state.error,
        exportState:exportViewState,
        mapId:()=>state.mapId,canLoad:id=>!!state.workspace?.maps.some(m=>m.id===id&&m.exists),load:loadMap,
        capture(base){
            const c=state.camera,z=c.zoom,centerX=(c.x+app.screen.width/(2*z))/48,centerY=(c.y+app.screen.height/(2*z))/48;
            const area=state.area,selection={};if(area){selection.area={...area};const events=state.map.events.filter(e=>e&&e.x>=area.x&&e.y>=area.y&&e.x<area.x+area.width&&e.y<area.y+area.height);if(events.length===1){selection.eventId=events[0].id;if(base?.selection?.eventId===events[0].id&&base.selection.page)selection.page=base.selection.page;}}
            const retained=base?.mapId===state.mapId&&area&&JSON.stringify(base.selection?.area)===JSON.stringify(area);
            return{mapId:state.mapId,centerX,centerY,zoom:z,focusX:retained?base.focusX:area?area.x+area.width/2:centerX,focusY:retained?base.focusY:area?area.y+area.height/2:centerY,selection,scenario:base?.mapId===state.mapId?base.scenario:undefined};
        },
        async apply(ctx){
            if(state.tool!=='paste'){const a=ctx.selection?.area||{x:Math.floor(ctx.focusX),y:Math.floor(ctx.focusY),width:1,height:1};state.area=author.area(a,{x:a.x+a.width-1,y:a.y+a.height-1},state.map.width,state.map.height);}
            controls();resize();
            state.camera={x:ctx.centerX*48-app.screen.width/(2*ctx.zoom),y:ctx.centerY*48-app.screen.height/(2*ctx.zoom),zoom:ctx.zoom};
            camera();remember();
        },
        restore(ctx){resize();state.camera={x:ctx.centerX*48-app.screen.width/(2*ctx.zoom),y:ctx.centerY*48-app.screen.height/(2*ctx.zoom),zoom:ctx.zoom};camera();},
        project(ctx){const a=ctx.selection?.area||{x:ctx.focusX-.5,y:ctx.focusY-.5,width:1,height:1},c=state.camera;return{x:(a.x*48-c.x)*c.zoom,y:(a.y*48-c.y)*c.zoom,width:a.width*48*c.zoom,height:a.height*48*c.zoom};}
    }});
    const regionPalette=ZiapRegionPalette.create({post,onState:()=>remember(),mount:document.querySelector('.layerbar'),viewport:$('viewport'),adapter:{
        map:()=>state.map&&!state.loading?{id:state.mapId,source:state.map.data,loopX:[2,3].includes(state.map.scrollType),loopY:[1,3].includes(state.map.scrollType),width:state.map.width,height:state.map.height,region:(x,y)=>state.map.data?.[(5*state.map.height+y)*state.map.width+x]||0}:null,
        project:(x,y)=>({x:(x*48-state.camera.x)*state.camera.zoom,y:(y*48-state.camera.y)*state.camera.zoom})
    }});
    const mapNavigation=ZiapMapNavigation.create({post,mount:document.querySelector('.layerbar'),viewport:$('viewport'),context:sharedContext,onState:()=>remember(),adapter:{
        map:()=>state.map&&!state.loading?{id:state.mapId,width:state.map.width,height:state.map.height,tw:48,th:48,loopX:[2,3].includes(state.map.scrollType),loopY:[1,3].includes(state.map.scrollType),wrapDisplay:true}:null,
        project:(x,y)=>app?{x:(x*48-state.camera.x)*state.camera.zoom,y:(y*48-state.camera.y)*state.camera.zoom}:null,
        screen:()=>({width:window.$dataSystem?.advanced?.screenWidth||816,height:window.$dataSystem?.advanced?.screenHeight||624})
    }});
    function post(m){if(window.chrome?.webview)window.chrome.webview.postMessage(m);else window.ZIAP_TEST_HOST?.(m);}
    function notice(text){$('notice').hidden=!text;$('notice').textContent=text||'';}
    const url=p=>new URL(p,root).href;
    async function json(p){const r=await fetch(url(p),{cache:'no-store'});if(!r.ok)throw Error('Sorgente non disponibile: '+p);return r.json();}
    async function script(p){await new Promise((resolve,reject)=>{const s=document.createElement('script');s.src=url(p);s.onload=resolve;s.onerror=()=>reject(Error('Script non disponibile: '+p));document.head.appendChild(s);});}
    function icon(button,name){const span=document.createElement('span');span.className='icon';span.style.setProperty('--icon',`url("https://studio.ziap/Icons/Ionicons/${name}.svg")`);button.prepend(span);}
    document.querySelectorAll('[data-icon]').forEach(b=>icon(b,b.dataset.icon));
    function controls(){prefabs?.sync();
        const busy=state.pending||state.loading,locked=state.safety.blocked,blocked=busy||locked||!!state.error;
        $('save').disabled=busy||!state.safety.canSave||!state.map||!state.dirty;$('publish').disabled=state.review.view!=='draft'||blocked||!state.map||!state.canPublish;
        $('undo').disabled=state.review.view!=='draft'||blocked||!state.canUndo;$('redo').disabled=state.review.view!=='draft'||blocked||!state.canRedo;
        $('detach').disabled=busy||state.paletteLoading||!state.map;
        $('draft-state').textContent=state.pending?'Attendi…':state.dirty?'Bozza modificata':'Nessuna modifica';
        $('viewport').classList.toggle('pan',state.tool==='pan'||state.space);
        // A map whose sources changed stays blocked until the user decides what happens to the drawing.
        $('stale').hidden=!state.error;$('stale-message').textContent=state.error||'';
        $('stale-keep').disabled=$('stale-discard').disabled=busy||locked;
        if(!state.error)$('stale-discard').textContent='Scarta il disegno';
        document.body.classList.toggle('safety-locked',locked);$('safety-block').hidden=!locked;
        $('safety-message').textContent=state.safety.message||'Verifica della chiusura di RPG Maker MZ…';
        $('revalidate').disabled=state.pending||state.safety.makerRunning||state.safety.checkFailed;
        for(const node of document.querySelectorAll('.sidebar,.layerbar'))node.inert=locked;
        document.querySelectorAll('[data-tool],#size,.zoom-tools button').forEach(b=>b.disabled=locked||busy||(state.review.view!=='draft'&&b.dataset.tool&&!['select','pan'].includes(b.dataset.tool)));
        const layers=areaLayers(),available=state.clipboard?.layers.some(l=>layers.includes(l.z));
        $('copy-area').disabled=blocked||!state.area||!layers.length||!!state.stroke||state.tool==='paste';
        $('paste-area').disabled=state.review.view!=='draft'||blocked||!available||!!state.stroke;
        $('paste-area').classList.toggle('active',state.tool==='paste');
        $('selectionbar').hidden=!state.area&&!['select','paste'].includes(state.tool);
        $('selectionbar').inert=locked;
        for(const input of document.querySelectorAll('[data-copy-layer]'))input.disabled=blocked||!!state.stroke||!state.visible[+input.dataset.copyLayer]||(state.tool==='paste'&&!state.clipboard?.layers.some(l=>l.z===+input.dataset.copyLayer));
        $('paste-ignore-empty').disabled=blocked||!!state.stroke;$('clear-area').disabled=blocked;
        const box=state.tool==='paste'?state.clipboard:state.area;
        $('area-info').textContent=box?`${state.tool==='paste'?'Anteprima incolla':'Selezione'} · ${box.width} × ${box.height} tile${state.tool==='paste'&&state.pasteAnchor?` · (${state.pasteAnchor.x}, ${state.pasteAnchor.y})`:''}`:'Trascina sulla mappa per selezionare un’area.';
        $('area-hint').textContent=state.tool==='paste'?'Clic: applica · Esc: annulla · fuori dal bordo viene ritagliato':'Livelli nascosti protetti · solo tile, senza eventi, ombre o Regioni.';
        $('brush-card').hidden=['select','paste'].includes(state.tool);
        updateReviewControls();
        library.setState({blocked:state.review.view!=='draft'||blocked||!!state.stroke||!!state.paletteLoading,canStamp:!!state.area&&!!layers.length||!!state.clipboard,canMaterial:!!state.brush});
    }
    function applySafety(safety){if(!safety)return;state.safety=safety;if(safety.blocked){cancelStroke();state.space=false;state.hover=null;if(ink)ink.clear();}controls();}
    function tables(){return{floor:Tilemap.FLOOR_AUTOTILE_TABLE};}
    function updateWindowState(detached){
        state.detached=!!detached;const label=state.detached?'Riaggancia a ZIAP Studio':'Sgancia da ZIAP Studio';
        $('detach-label').textContent=label;$('detach').title=label;$('detach').setAttribute('aria-label',label);
        $('detach').querySelector('.icon').style.setProperty('--icon',`url("https://studio.ziap/Icons/Ionicons/${state.detached?'contract-outline':'open-outline'}.svg")`);
    }
    async function initialize(message){
        mapNavigation.restore(message.viewState?.navigation);mapNavigation.load();regionPalette.load();state.workspace=message.workspace;viewState=message.viewState||{};regionPalette.restore(viewState.regions);sharedContext.configure(message);state.review={...state.review,...viewState.review};applySafety(message.safety);updateWindowState(message.detached);
        state.clipboard=author.validClipboard(message.clipboard)?message.clipboard:null;
        state.copyLayers=Array.isArray(viewState.copyLayers)&&viewState.copyLayers.length===4?viewState.copyLayers.map(Boolean):state.copyLayers;state.ignoreEmpty=!!viewState.ignoreEmpty;
        document.querySelectorAll('[data-copy-layer]').forEach(c=>c.checked=state.copyLayers[+c.dataset.copyLayer]);$('paste-ignore-empty').checked=state.ignoreEmpty;
        for(const p of ['js/libs/pixi.js',...['core','managers','objects','scenes','sprites','windows'].map(n=>`js/rmmz_${n}.js`)])await script(p);
        const dbNames=['System','Actors','Classes','Skills','Items','Weapons','Armors','Enemies','Troops','States','Animations','CommonEvents','MapInfos'];
        const data=await Promise.all(dbNames.map(n=>json('data/'+n+'.json')));dbNames.forEach((n,i)=>{window['$data'+n]=data[i];DataManager.onLoad(data[i]);});
        $dataTilesets=state.workspace.tilesets;DataManager.onLoad($dataTilesets);
        Utils.setEncryptionInfo(!!$dataSystem.hasEncryptedImages,!!$dataSystem.hasEncryptedAudio,$dataSystem.encryptionKey||'');
        const load=ImageManager.loadBitmap;ImageManager.loadBitmap=function(folder,file){return load.call(this,new URL(folder,root).href,file);};
        library.initialize(message.library,viewState.library);
        app=new PIXI.Application({view:$('stage'),width:800,height:600,backgroundColor:0x101419,antialias:false,resolution:1,autoDensity:false});
        Graphics._app=app;world=new PIXI.Container();grid=new PIXI.Graphics();ink=new PIXI.Graphics();markers=new PIXI.Graphics();prefabInk=new PIXI.Graphics();areaInk=new PIXI.Graphics();changeInk=new PIXI.Graphics();app.stage.addChild(world);world.addChild(grid);world.addChild(markers);world.addChild(changeInk);world.addChild(ink);world.addChild(areaInk);world.addChild(prefabInk);
        app.ticker.add(()=>{if(tilemap&&!state.safety.blocked){prefabs?.tick();if($('animations').checked)tilemap.update();for(const sprite of eventSprites){if($('animations').checked)sprite._character.updateAnimation();sprite.update();sprite.x=(sprite._character.x+.5)*48-state.camera.x;sprite.y=(sprite._character.y+1)*48-sprite._character.shiftY()-state.camera.y;sprite.visible=$('events').checked;}}});
        new ResizeObserver(resize).observe($('viewport'));
        state.layer=viewState.layer??'auto';state.visible=viewState.visible||state.visible;state.cameras=viewState.cameras||{};
        state.recent=viewState.recent||[];state.size=viewState.size||1;$('size').value=String(state.size);
        for(const id of ['grid','events','animations'])if(typeof viewState[id]==='boolean')$(id).checked=viewState[id];
        $('map-search').value=viewState.mapSearch||'';$('tileset-search').value=viewState.tilesetSearch||'';
        if(viewState.sidebarWidth)document.documentElement.style.setProperty('--sidebar',Math.min(440,Math.max(224,viewState.sidebarWidth))+'px');
        document.querySelectorAll('[data-visible]').forEach(c=>c.checked=state.visible[+c.dataset.visible]);setLayer(state.layer);
        fillTilesets();showMaps();resize();
        const id=sharedContext.pending?.mapId||viewState.mapId||state.workspace.maps.find(m=>m.exists)?.id;if(id&&!state.safety.blocked)loadMap(id);else{state.loading=false;controls();$('loading').textContent='Il progetto non contiene mappe.';}
    }
    function loadMap(id){
        if(state.pending||state.safety.blocked)return;cancelStroke();materialIntent++;state.loading=true;state.error=null;state.stroke=null;state.area=null;state.hover=null;state.pasteAnchor=null;pastePreview=null;if(state.tool==='paste')state.tool='select';controls();$('loading').hidden=false;
        if(state.mapId)state.cameras[state.mapId]={...state.camera};
        post({type:'loadMap',mapId:id,requestId:++state.request});
    }
    async function receive(message){
        if(mapNavigation.receive(message))return;
        if(regionPalette.receive(message))return;
        if(sharedContext.receive(message))return;
        try{
            if(message.type==='library'||message.type==='libraryError'){library.receive(message);return;}
            if(psychic.receive(message))return;
            if(message.type==='quotes'){notice(message.message);return;}
            if(message.type==='prefabs'){
                applySafety(message.state?.safety);state.pending=false;applyEditing(message.state);
                if(prefabs.receive(message.data))await showEvents(message.data.events);
                controls();return;
            }
            if(mapPlaytest.receive(message))return;
            if(message.type==='bootstrap'){await initialize(message);return;}
            if(message.type==='realigned'){state.pending=false;state.afterLoad=message.message;state.error=null;loadMap(state.mapId);return;}
            if(message.type==='windowState'){state.pending=false;updateWindowState(message.detached);controls();return;}
            if(message.type==='revalidated'){applySafety(message.state?.safety);state.pending=false;state.loading=true;remember();controls();location.reload();return;}
            if(message.type==='map'){
                if(message.requestId!==state.request)return;
                const data=message.data;state.mapId=data.mapId;state.map=data.map;state.revision=data.revision;state.error=data.error;
                state.model=new author.Model(state.map,state.workspace.tilesets,data.entry.cells,tables());setComparison(data.comparison);
                state.camera=state.cameras[state.mapId]||{x:0,y:0,zoom:1};
                DataManager.createGameObjects();$dataMap=structuredClone(state.map);DataManager.onLoad($dataMap);$gameMap.setup(state.mapId);
                const restore=viewState?.mapId===state.mapId?viewState:null;viewState=null;
                revealTileset(restore?.tilesetId&&state.workspace.tilesets[restore.tilesetId]?restore.tilesetId:state.map.tilesetId);
                setSheet(restore?.sheet||state.sheet);showMaps();
                $('map-name').textContent=`${String(state.mapId).padStart(3,'0')} · ${state.workspace.maps.find(m=>m.id===state.mapId)?.name||'Mappa'}`;
                $('map-dimensions').textContent=`${state.map.width} × ${state.map.height} · 48 px`;
                applyEditing(message.state);await rebuild(true);
                if(!state.cameras[state.mapId])fit();else camera();
                await palette();
                if(restore?.brush){state.brush=structuredClone(restore.brush);state.fixedBrush=!!restore.fixedBrush;paletteSelection=restore.paletteSelection||null;paletteBox();brushCard();}
                if(restore?.paletteScroll!=null)$('palette-scroll').scrollTop=restore.paletteScroll;
                if(restore?.area&&author.area(restore.area,{x:restore.area.x+restore.area.width-1,y:restore.area.y+restore.area.height-1},state.map.width,state.map.height))state.area=author.area(restore.area,{x:restore.area.x+restore.area.width-1,y:restore.area.y+restore.area.height-1},state.map.width,state.map.height);
                const restoredTool=restore?.tool&&names[restore.tool]?restore.tool:state.tool;
                if(restoredTool==='paste'&&state.clipboard&&Number.isInteger(restore?.pasteAnchor?.x)&&Number.isInteger(restore?.pasteAnchor?.y)){state.pasteAnchor={...restore.pasteAnchor};setTool('paste');await rebuild();}
                else setTool(restoredTool==='paste'?'select':restoredTool);
                state.loading=false;$('loading').hidden=true;notice(state.afterLoad);state.afterLoad=null;await sharedContext.tick();controls();prefabs.mapLoaded();remember();return;
            }
            if(message.type==='editing'||message.type==='ack'||message.type==='result'||message.type==='hostError'){
                if(message.comparison)setComparison(message.comparison);
                applySafety(message.state?.safety);
                if(message.type==='editing'&&state.historyPending){state.historyPending=false;state.pending=false;}
                if(message.state?.mapId===state.mapId&&state.map&&message.state.entry){applyEditing(message.state);state.model=new author.Model(state.map,state.workspace.tilesets,message.state.entry.cells,tables());await rebuild();}
                if(message.type!=='editing')state.pending=false;
                if(message.type==='result')notice(message.message);
                if(message.type==='hostError'){state.loading=false;state.stroke=null;$('loading').hidden=true;notice(message.message);}
                controls();
            }
        }catch(e){state.loading=false;state.pending=false;$('loading').hidden=true;notice(e.message||String(e));controls();console.error(e);}
    }
    function applyEditing(edit){if(!edit)return;state.revision=edit.revision;state.dirty=edit.dirty;state.canUndo=edit.canUndo;state.canRedo=edit.canRedo;state.canPublish=edit.canPublish;state.error=edit.error;applySafety(edit.safety);controls();}
    function setComparison(value){
        state.comparison=value||{error:'Confronto Applicato non disponibile. Riapri la mappa.'};
        state.original=new author.Model(state.map,state.workspace.tilesets,[],tables());
        state.applied=state.comparison.error?null:new author.Model(state.map,state.workspace.tilesets,state.comparison.appliedEntry?.cells||[],tables());
        if(!state.applied){if(state.review.view==='applied')state.review.view='draft';if(state.review.baseline==='applied')state.review.baseline='original';}
        reviewCache=null;
    }
    function reviewMetrics(){
        if(!state.model||!state.original)return null;
        const baseline=state.review.baseline==='applied'&&state.applied?state.applied:state.original,key=state.visible.join(':');
        if(reviewCache?.model===state.model&&reviewCache.baseline===baseline&&reviewCache.key===key)return reviewCache;
        const delta=ZiapMapReview.analyze(state.model,baseline,state.visible),original=baseline===state.original?delta:ZiapMapReview.analyze(state.model,state.original,state.visible);
        return reviewCache={model:state.model,baseline,key,delta,original,ordered:[...delta.cells.values()].sort((a,b)=>a.y-b.y||a.x-b.x)};
    }
    function updateReviewControls(){
        const busy=state.pending||state.loading||state.safety.blocked||!!state.stroke,metrics=reviewMetrics(),restore=metrics?ZiapMapReview.inArea(metrics.original.tiles,state.area,areaLayers()).length:0;
        $('review-panel').hidden=!state.review.open;$('review-toggle').setAttribute('aria-expanded',String(state.review.open));$('review-toggle').disabled=busy||!state.map||state.tool==='paste';
        document.body.classList.toggle('review-readonly',state.review.view!=='draft');
        for(const b of document.querySelectorAll('[data-review-view]')){b.disabled=busy||state.tool==='paste'||b.dataset.reviewView==='applied'&&!state.applied;b.classList.toggle('active',b.dataset.reviewView===state.review.view);b.setAttribute('aria-pressed',String(b.dataset.reviewView===state.review.view));}
        $('review-baseline').value=state.review.baseline;$('review-baseline').disabled=busy||!metrics;$('review-baseline').querySelector('[value=applied]').disabled=!state.applied;
        $('review-highlight').checked=state.review.highlight;$('review-highlight').disabled=busy||!metrics;$('review-next').disabled=busy||!metrics?.delta.cells.size;
        $('restore-original').disabled=busy||!!state.error||state.tool==='paste'||!restore;$('restore-original').textContent=restore?'Ripristina originale · '+restore+' tile':'Ripristina dall’originale';
        $('review-summary').textContent=metrics?`${metrics.delta.cells.size} caselle · ${metrics.delta.tiles.length} tile diversi · ${metrics.delta.layers.map((n,z)=>'L'+(z+1)+': '+n).join(' · ')} · livelli nascosti esclusi`:'Apri una mappa per confrontare le versioni.';
        const source=state.comparison?.hasAppliedMap?'Ultima versione applicata nel gioco.':'Nessuna estensione applicata: Applicato coincide con la mappa nativa.';
        $('review-hint').textContent=state.comparison?.error||`${source} Originale = tile del file RPG Maker; ripristino esatto dei soli livelli selezionati e visibili, con un solo Annulla.`;
        $('review-badge').hidden=state.review.view==='draft';$('review-badge').textContent=(state.review.view==='original'?'Originale RPG Maker':'Applicato nel gioco')+' · sola lettura';
    }
    function drawChanges(){
        if(!changeInk)return;changeInk.clear();const metrics=reviewMetrics();if(!metrics||!state.review.open||!state.review.highlight||state.safety.blocked)return;
        const c=state.camera,z=c.zoom,colors={added:0x57d5bc,removed:0xf58189,replaced:0xefbf69};
        const minX=Math.floor(c.x/48),maxX=Math.ceil((c.x+app.screen.width/z)/48),minY=Math.floor(c.y/48),maxY=Math.ceil((c.y+app.screen.height/z)/48);
        for(let y=minY;y<maxY;y++)for(let x=minX;x<maxX;x++){const [nx,ny]=state.model.wrap(x,y);if(!state.model.inside(nx,ny))continue;const cell=metrics.delta.cells.get(ny*state.map.width+nx);if(!cell)continue;const color=colors[cell.kind],px=x*48-c.x,py=y*48-c.y;changeInk.lineStyle(1/z,color,.95);changeInk.beginFill(color,.24);changeInk.drawRect(px,py,48,48);changeInk.endFill();}
    }
    async function changeReview(change){
        if(state.pending||state.loading||state.stroke||state.tool==='paste'||!state.model)return;
        const center={x:state.camera.x+app.screen.width/(2*state.camera.zoom),y:state.camera.y+app.screen.height/(2*state.camera.zoom)};change();if(state.review.view!=='draft')setTool('select');controls();resize();
        state.camera.x=center.x-app.screen.width/(2*state.camera.zoom);state.camera.y=center.y-app.screen.height/(2*state.camera.zoom);await rebuild();camera();remember();
    }
    $('review-toggle').onclick=()=>changeReview(()=>{state.review.open=!state.review.open;if(!state.review.open)state.review.view='draft';});
    for(const b of document.querySelectorAll('[data-review-view]'))b.onclick=()=>changeReview(()=>{state.review.view=b.dataset.reviewView;});
    $('review-baseline').onchange=()=>{state.review.baseline=$('review-baseline').value;reviewCache=null;controls();drawChanges();remember();};
    $('review-highlight').onchange=()=>{state.review.highlight=$('review-highlight').checked;drawChanges();remember();};
    $('review-next').onclick=()=>{const list=reviewMetrics()?.ordered||[];if(!list.length)return;const cell=list[state.review.cursor++%list.length],z=state.camera.zoom;state.camera.x=(cell.x+.5)*48-app.screen.width/(2*z);state.camera.y=(cell.y+.5)*48-app.screen.height/(2*z);camera();remember();};
    $('restore-original').onclick=()=>{if($('restore-original').disabled||!areaReady())return;state.review.view='draft';state.pending=true;controls();post({type:'restoreOriginal',mapId:state.mapId,revision:state.revision,area:{...state.area},layers:areaLayers(),requestId:++serial});};
    function bitmap(name){if(!bitmapCache.has(name))bitmapCache.set(name,ImageManager.loadTileset(name));return bitmapCache.get(name);}
    async function wait(bitmap,name){const t=performance.now();while(!bitmap.isReady()){if(bitmap.isError()||performance.now()-t>15000)throw Error('Immagine non disponibile: '+name);await new Promise(r=>setTimeout(r,20));}}
    async function rebuild(force=false){
        if(!state.model)return;reviewCache=null;const generation=++visualGeneration,plan=displayModel().render(state.visible);
        if(force||!tilemap||planKey!==plan.key){
            if(tilemap){world.removeChild(tilemap);tilemap.destroy();}eventSprites=[];
            tilemap=FHD.FusionMaps.createTilemap(plan);planKey=plan.key;world.addChildAt(tilemap,0);
            tilemap.setData(state.map.width,state.map.height,plan.data);tilemap.tileWidth=48;tilemap.tileHeight=48;
            tilemap.horizontalWrap=state.map.scrollType===2||state.map.scrollType===3;tilemap.verticalWrap=state.map.scrollType===1||state.map.scrollType===3;
            const images=FHD.FusionMaps.configureTilemap(tilemap,plan,bitmap);
            for(const event of $gameMap.events())if(event.page()){
                const sprite=new Sprite_Character(event);tilemap.addChild(sprite);eventSprites.push(sprite);
            }
            await Promise.all(images.map((b,i)=>wait(b,'tilesheet '+i)));if(generation!==visualGeneration)return;
        }else{tilemap.flags=plan.flags;tilemap.setData(state.map.width,state.map.height,plan.data);tilemap.refresh();}
        $('source-count').textContent=`${plan.sources.length} in mappa`;chips(plan.sources.map(s=>s.id));camera();
    }
    function resize(){if(!app)return;const v=$('viewport');app.renderer.resize(Math.max(1,v.clientWidth),Math.max(1,v.clientHeight));if(state.map)camera();}
    function camera(){
        if(!tilemap)return;const c=state.camera,z=c.zoom;world.scale.set(z);tilemap.width=app.screen.width/z;tilemap.height=app.screen.height/z;tilemap.origin.set(c.x,c.y);
        $('status-zoom').textContent=Math.round(z*100)+'%';drawGrid();drawChanges();drawHover();drawArea();
    }
    function fit(){if(!state.map)return;const z=Math.min(2,(app.screen.width-48)/(state.map.width*48),(app.screen.height-56)/(state.map.height*48));state.camera={zoom:Math.max(.04,z),x:-(app.screen.width/z-state.map.width*48)/2,y:-(app.screen.height/z-state.map.height*48)/2};camera();remember();}
    function zoom(value,screen=null){
        if(!app||!state.map)return;screen??={x:app.screen.width/2,y:app.screen.height/2};
        const c=state.camera,next=Math.max(.04,Math.min(24,value)),wx=c.x+screen.x/c.zoom,wy=c.y+screen.y/c.zoom;c.zoom=next;c.x=wx-screen.x/next;c.y=wy-screen.y/next;camera();remember();
    }
    function drawGrid(){
        if(prefabInk&&prefabs)prefabs.draw(prefabInk);
        grid.clear();markers.clear();if(!state.map)return;const c=state.camera,z=c.zoom,w=state.map.width*48,h=state.map.height*48;
        grid.lineStyle(1/z,0x8297a9,.65);grid.drawRect(-c.x,-c.y,w,h);
        if($('grid').checked&&z>=.25){grid.lineStyle(1/z,0x101b25,.32);for(let x=Math.max(0,Math.floor(c.x/48));x<=Math.min(state.map.width,(c.x+app.screen.width/z)/48);x++){grid.moveTo(x*48-c.x,-c.y);grid.lineTo(x*48-c.x,h-c.y);}for(let y=Math.max(0,Math.floor(c.y/48));y<=Math.min(state.map.height,(c.y+app.screen.height/z)/48);y++){grid.moveTo(-c.x,y*48-c.y);grid.lineTo(w-c.x,y*48-c.y);}}
        if($('events').checked)for(const e of state.map.events.filter(Boolean)){markers.lineStyle(1/z,0x7bc7f4,.9);markers.beginFill(0x4aa9eb,.1);markers.drawRect(e.x*48-c.x+2,e.y*48-c.y+2,44,44);markers.endFill();}
    }
    function drawHover(){
        ink.clear();if(prefabs.active||state.review.view!=='draft'||['select','paste'].includes(state.tool)||!state.hover||!state.map)return;const {x,y}=state.hover;if(!state.model.inside(x,y))return;
        const c=state.camera,z=c.zoom,b=brush();ink.lineStyle(2/z,state.tool==='erase'?0xffa0a0:0xffe6a3,.95);ink.beginFill(state.tool==='erase'?0xee5050:0xf6d58a,.12);ink.drawRect(x*48-c.x,y*48-c.y,b[0].length*48,b.length*48);ink.endFill();
    }
    function exportViewState(){
        cancelStroke();if(state.map)state.cameras[state.mapId]={...state.camera};
        return{navigation:mapNavigation.exportState(),review:{...state.review},regions:regionPalette.exportState(),sharedContext:sharedContext.exportContext(),mapId:state.mapId,layer:state.layer,visible:[...state.visible],cameras:structuredClone(state.cameras),
            tilesetId:state.tilesetId,sheet:state.sheet,tool:state.tool,size:state.size,brush:state.brush&&structuredClone(state.brush),fixedBrush:state.fixedBrush,
            paletteSelection:paletteSelection&&{...paletteSelection},paletteScroll:$('palette-scroll').scrollTop,recent:[...state.recent],
            grid:$('grid').checked,events:$('events').checked,animations:$('animations').checked,
            area:state.area&&{...state.area},copyLayers:[...state.copyLayers],ignoreEmpty:state.ignoreEmpty,pasteAnchor:state.tool==='paste'&&state.pasteAnchor?{...state.pasteAnchor}:null,library:library.viewState(),
            mapSearch:$('map-search').value,tilesetSearch:$('tileset-search').value,sidebarWidth:document.querySelector('.sidebar').getBoundingClientRect().width};
    }
    function remember(){if(state.map)post({type:'viewState',state:exportViewState()});}
    function fillTilesets(){
        const query=$('tileset-search').value.toLowerCase(),select=$('tilesets');select.replaceChildren();
        for(const ts of state.workspace.tilesets.filter(Boolean))if(`${ts.id} ${ts.name}`.toLowerCase().includes(query)){const option=new Option(`${String(ts.id).padStart(2,'0')} · ${ts.name}`,String(ts.id));select.add(option);}
        if([...select.options].some(o=>+o.value===state.tilesetId))select.value=String(state.tilesetId);else if(select.options.length&&state.map){select.value=select.options[0].value;state.tilesetId=+select.value;}
    }
    function chips(ids){
        const container=$('source-chips');container.replaceChildren();for(const id of [...new Set([...ids,...state.recent])]){
            const ts=state.workspace.tilesets[id];if(!ts)continue;const b=document.createElement('button');b.textContent=ts.name;b.title=ids.includes(id)?'Tileset presente nella mappa':'Tileset usato di recente';b.classList.toggle('active',id===state.tilesetId);b.onclick=()=>chooseTileset(id);container.appendChild(b);
        }
    }
    function revealTileset(id){
        state.tilesetId=id;const ts=state.workspace.tilesets[id],query=$('tileset-search').value.toLowerCase();
        if(ts&&!`${ts.id} ${ts.name}`.toLowerCase().includes(query))$('tileset-search').value='';
        fillTilesets();state.recent=[id,...state.recent.filter(x=>x!==id)].slice(0,6);
    }
    function setSheet(sheet){state.sheet=['A','B','C','D','E'].includes(sheet)?sheet:'A';document.querySelectorAll('[data-sheet]').forEach(b=>{b.classList.toggle('active',b.dataset.sheet===state.sheet);b.setAttribute('aria-selected',String(b.dataset.sheet===state.sheet));});}
    async function chooseTileset(id){materialIntent++;revealTileset(id);await palette();if(state.model)chips(state.model.render(state.visible).sources.map(s=>s.id));}
    function showMaps(){
        const list=$('map-tree'),q=$('map-search').value.toLowerCase(),maps=state.workspace.maps,byId=new Map(maps.map(m=>[m.id,m]));list.replaceChildren();
        const depth=m=>{let n=0,p=m.parentId,seen=new Set([m.id]);while(p&&byId.has(p)&&!seen.has(p)){seen.add(p);n++;p=byId.get(p).parentId;}return n;};
        const sorted=[],seen=new Set();function add(parent){for(const m of maps.filter(m=>m.parentId===parent).sort((a,b)=>a.order-b.order||a.id-b.id)){if(seen.has(m.id))continue;seen.add(m.id);sorted.push(m);add(m.id);}}add(0);for(const m of maps)if(!seen.has(m.id))sorted.push(m);
        for(const m of sorted)if(`${String(m.id).padStart(3,'0')} ${m.name}`.toLowerCase().includes(q)){
            const b=document.createElement('button');b.setAttribute('role','treeitem');b.setAttribute('aria-level',String(depth(m)+1));b.classList.toggle('selected',m.id===state.mapId);b.style.paddingLeft=(8+Math.min(8,depth(m))*13)+'px';b.title=m.name;b.disabled=!m.exists;
            const id=document.createElement('span');id.className='map-id';id.textContent=String(m.id).padStart(3,'0');const label=document.createElement('span');label.className='map-label';label.textContent=m.name;b.append(id,label);b.onclick=()=>loadMap(m.id);list.appendChild(b);
        }$('map-count').textContent=maps.length+' mappe';
    }
    const thumb=32;
    async function palette(){
        if(!state.tilesetId)return;const token=++paletteGeneration,ts=state.workspace.tilesets[state.tilesetId];if(!ts)return;
        state.paletteLoading=true;controls();
        const slots=state.sheet==='A'?[0,1,2,3,4]:[5+'BCDE'.indexOf(state.sheet)];
        try{await Promise.all(slots.filter(i=>ts.tilesetNames[i]).map(i=>wait(bitmap(ts.tilesetNames[i]),ts.tilesetNames[i])));if(token!==paletteGeneration)return;
            paletteRecords=[];let y=0;
            const sections=[];for(const slot of slots){if(!ts.tilesetNames[slot])continue;const count=[16,32,32,48,128,256,256,256,256][slot],start=[2048,2816,4352,5888,1536,0,256,512,768][slot];sections.push({slot,y,label:slot<5?['A1 · Acqua e animazioni','A2 · Terreno','A3 · Edifici','A4 · Pareti','A5 · Tile normali'][slot]:'BCDE'[slot-5]+' · Oggetti',count,start});y+=22+Math.ceil(count/8)*thumb;}
            const canvas=$('palette');canvas.width=thumb*8;canvas.height=Math.max(100,y);const ctx=canvas.getContext('2d');ctx.clearRect(0,0,canvas.width,canvas.height);ctx.imageSmoothingEnabled=false;
            for(const s of sections){ctx.fillStyle='#1b222a';ctx.fillRect(0,s.y,canvas.width,22);ctx.fillStyle='#b7c8d6';ctx.font='11px Segoe UI';ctx.fillText(s.label,7,s.y+15);for(let i=0;i<s.count;i++){const record={tileId:s.start+(s.slot<4?i*48:i),x:i%8*thumb,y:s.y+22+Math.floor(i/8)*thumb,slot:s.slot,col:i%8,row:Math.floor(i/8),section:s};paletteRecords.push(record);drawTile(ctx,ts.id,record.tileId,record.x,record.y,thumb);}}
            paletteSelection=null;const first=paletteRecords.find(r=>r.tileId>=2816&&r.tileId<4352)||paletteRecords.find(r=>r.tileId>0);if(first)selectPalette(first,first);
        }catch(e){notice(e.message);}finally{if(token===paletteGeneration){state.paletteLoading=false;controls();}}
    }
    function drawTile(ctx,tilesetId,id,x,y,size){
        if(!id)return;const ts=state.workspace.tilesets[tilesetId],native=Tilemap.prototype,draw={tileWidth:48,tileHeight:48,animationFrame:0,flags:ts.flags,
            _isTableTile:native._isTableTile,_addNormalTile:native._addNormalTile,_addAutotile:native._addAutotile};
        const emitter={addRect(slot,sx,sy,dx,dy,w,h){const name=ts.tilesetNames[slot],b=name&&bitmap(name);if(b?.isReady())ctx.drawImage(b.image||b.canvas,sx,sy,w,h,x+dx*size/48,y+dy*size/48,w*size/48,h*size/48);}};
        native._addTile.call(draw,emitter,id,0,0);
    }
    function selectPalette(a,b){
        if(a.section!==b.section)return;const x0=Math.min(a.col,b.col),x1=Math.max(a.col,b.col),y0=Math.min(a.row,b.row),y1=Math.max(a.row,b.row);
        const brush=[];for(let y=y0;y<=y1;y++){const row=[];for(let x=x0;x<=x1;x++){const r=paletteRecords.find(r=>r.section===a.section&&r.row===y&&r.col===x);row.push([state.tilesetId,r?.tileId||0]);}brush.push(row);}state.brush=brush;state.fixedBrush=false;
        paletteSelection={x:x0*thumb,y:a.section.y+22+y0*thumb,w:(x1-x0+1)*thumb,h:(y1-y0+1)*thumb};paletteBox();brushCard();
    }
    function paletteBox(){const box=$('palette-selection');box.hidden=!paletteSelection;if(!paletteSelection)return;const p=paletteSelection;box.style.left=($('palette').offsetLeft+p.x)+'px';box.style.top=p.y+'px';box.style.width=p.w+'px';box.style.height=p.h+'px';}
    function brush(){if(!state.brush)return[[[state.tilesetId,0]]];if(state.brush.length>1||state.brush[0].length>1)return state.brush;return Array.from({length:state.size},()=>Array.from({length:state.size},()=>state.brush[0][0]));}
    function brushCard(){
        const ts=state.workspace.tilesets[state.brush?.[0]?.[0]?.[0]],b=brush();$('brush-name').textContent=(ts?.name||'Materiale')+` · ${b[0].length} × ${b.length}`;
        $('status-material').textContent=ts?.name||'—';$('brush-hint').textContent=state.fixedBrush?'Copia esatta · raccordo conservato':'Maiusc: conserva il raccordo esatto';
        const ctx=$('brush-preview').getContext('2d');ctx.clearRect(0,0,48,48);ctx.imageSmoothingEnabled=false;const size=48/Math.max(b.length,b[0].length);for(let y=0;y<b.length;y++)for(let x=0;x<b[y].length;x++)drawTile(ctx,b[y][x][0],b[y][x][1],x*size,y*size,size);
    }
    function setTool(tool){if(state.review.view!=='draft'&&!['select','pan'].includes(tool))return;const leavingPaste=state.tool==='paste'&&tool!=='paste';cancelStroke();state.tool=tool;if(leavingPaste){state.pasteAnchor=null;pastePreview=null;rebuild();}document.querySelectorAll('[data-tool]').forEach(b=>{b.classList.toggle('active',b.dataset.tool===tool);b.setAttribute('aria-pressed',String(b.dataset.tool===tool));});$('status-tool').textContent=names[tool];controls();drawHover();drawArea();}
    function setLayer(layer){state.layer=layer;document.querySelectorAll('[data-layer]').forEach(b=>{b.classList.toggle('active',b.dataset.layer===layer);b.setAttribute('aria-pressed',String(b.dataset.layer===layer));});$('status-layer').textContent=layer==='auto'?'Livello automatico':'Livello '+(+layer+1);remember();}
    function position(event){const r=$('stage').getBoundingClientRect(),sx=event.clientX-r.left,sy=event.clientY-r.top;return{x:Math.floor((sx/state.camera.zoom+state.camera.x)/48),y:Math.floor((sy/state.camera.zoom+state.camera.y)/48),sx,sy};}
    function canDraw(){return state.review.view==='draft'&&!state.safety.blocked&&state.model&&!state.pending&&!state.loading&&!state.paletteLoading&&!state.error&&(state.layer==='auto'||state.visible[+state.layer]);}
    function preview(stroke,point){
        const b=brush(),fixed=stroke.fixed;
        point={...point,x:Math.max(-b[0].length+1,Math.min(state.map.width-1,point.x)),y:Math.max(-b.length+1,Math.min(state.map.height-1,point.y))};
        if(stroke.tool==='rectangle'||stroke.tool==='ellipse'){state.model=stroke.before.fork();state.model.paintRegion(stroke.start,point,b,state.layer,{fixed,ellipse:stroke.tool==='ellipse'});}
        else{state.model.paint(author.line(stroke.last,point),b,state.layer,{erase:stroke.tool==='erase',fixed});}
        stroke.last=point;rebuild();
    }
    function commit(before,stamp){const cells=state.model.changesFrom(before);if(!cells.length&&!stamp)return;state.pending=true;controls();post({type:'edit',mapId:state.mapId,revision:state.revision,cells,stamp,requestId:++serial});}
    // Da dove viene un'area copiata: lo Studio ne ricava le quote del Traversal.
    const copied=(area,layers)=>({...displayModel().copyArea(area,layers),origin:{mapId:state.mapId,x:area.x,y:area.y,width:area.width,height:area.height}});
    function cancelStroke(){if(state.stroke?.select)state.area=state.stroke.beforeArea;else if(state.stroke&&!state.stroke.pan){state.model=state.stroke.before;rebuild();}state.stroke=null;$('viewport').classList.remove('dragging');drawArea();}
    function areaLayers(){return state.copyLayers.map((on,z)=>on&&state.visible[z]?z:-1).filter(z=>z>=0);}
    function areaReady(){return !!state.model&&!state.pending&&!state.loading&&!state.safety.blocked&&!state.error&&!state.stroke;}
    function drawArea(){if(!areaInk)return;areaInk.clear();if(!state.map||state.safety.blocked)return;
        const clip=state.clipboard,p=state.pasteAnchor,box=state.tool==='paste'&&clip&&p?author.area(p,{x:p.x+clip.width-1,y:p.y+clip.height-1},state.map.width,state.map.height):state.area;if(!box)return;
        const c=state.camera,z=c.zoom,color=state.tool==='paste'?0xffd68a:0x91d9ff,x=box.x*48-c.x,y=box.y*48-c.y,w=box.width*48,h=box.height*48;
        areaInk.lineStyle(4/z,0x101419,.95);areaInk.drawRect(x,y,w,h);areaInk.lineStyle(2/z,color,1);areaInk.drawRect(x,y,w,h);
        if(state.tool!=='paste'){areaInk.beginFill(color,.08);areaInk.drawRect(x,y,w,h);areaInk.endFill();}
        for(const [px,py] of [[x,y],[x+w,y],[x,y+h],[x+w,y+h]]){areaInk.beginFill(color);areaInk.drawRect(px-3/z,py-3/z,6/z,6/z);areaInk.endFill();}
    }
    function displayModel(){
        if(state.review.view==='original'&&state.original)return state.original;
        if(state.review.view==='applied'&&state.applied)return state.applied;
        if(state.tool!=='paste'||!state.pasteAnchor||!state.clipboard||state.safety.blocked||state.error)return state.model;
        const p=state.pasteAnchor,key=[p.x,p.y,state.ignoreEmpty,...areaLayers()].join(':');
        if(pastePreview?.model===state.model&&pastePreview.key===key&&pastePreview.clipboard===state.clipboard)return pastePreview.result;
        const result=state.model.fork().pasteArea(state.clipboard,p.x,p.y,{layers:areaLayers(),ignoreEmpty:state.ignoreEmpty});
        pastePreview={model:state.model,key,clipboard:state.clipboard,result};return result;
    }
    async function refreshAreaPreview(){try{await rebuild();}catch(error){if(state.tool==='paste')setTool('select');notice(error.message);}}
    function copyArea(){if(!areaReady()||!state.area||!areaLayers().length||state.tool==='paste')return;
        state.clipboard=copied(state.area,areaLayers());post({type:'clipboard',clipboard:state.clipboard});
        notice(`Area copiata: ${state.clipboard.width} × ${state.clipboard.height} tile · livelli ${state.clipboard.layers.map(l=>l.z+1).join(', ')}.`);controls();remember();
    }
    function libraryStamp(){
        if(state.tool!=='paste'&&state.area&&areaLayers().length)return copied(state.area,areaLayers());
        return state.clipboard&&structuredClone(state.clipboard);
    }
    async function useLibrary(entry){
        if(!areaReady())return;
        if(entry.kind==='stamp'){
            if(!entry.payload.layers.some(l=>state.visible[l.z]))throw Error('Mostra almeno un livello dello stampo prima di posizionarlo.');
            state.clipboard=structuredClone(entry.payload);post({type:'clipboard',clipboard:state.clipboard});
            state.copyLayers=[0,1,2,3].map(z=>entry.payload.layers.some(l=>l.z===z));document.querySelectorAll('[data-copy-layer]').forEach(c=>c.checked=state.copyLayers[+c.dataset.copyLayer]);
            await startPaste();return;
        }
        const intent=++materialIntent,brush=entry.payload.brush,first=brush.flat().find(ref=>ref[1])||brush[0][0];
        revealTileset(first[0]);const slot=FHD.FusionMaps.tileSlot(first[1]);setSheet(slot>=0&&slot<5?'A':'BCDE'[slot-5]||'B');await palette();
        if(intent!==materialIntent||state.safety.blocked)return;
        state.brush=structuredClone(brush);state.fixedBrush=!!entry.payload.fixed;state.size=1;$('size').value='1';state.area=null;paletteSelection=null;paletteBox();brushCard();setTool('pencil');remember();
    }
    async function libraryThumbnail(canvas,entry){
        const payload=entry.payload,width=entry.kind==='stamp'?payload.width:payload.brush[0].length,height=entry.kind==='stamp'?payload.height:payload.brush.length;
        const layers=entry.kind==='stamp'?payload.layers:[{z:0,cells:payload.brush.flat()}],images=new Set();
        for(const layer of layers)for(const [id,tile] of layer.cells)if(tile){const name=state.workspace.tilesets[id]?.tilesetNames[FHD.FusionMaps.tileSlot(tile)];if(!name)throw Error('Foglio sorgente non disponibile.');images.add(name);}
        await Promise.all([...images].map(name=>wait(bitmap(name),name)));
        const context=canvas.getContext('2d'),size=Math.min(48,canvas.width/width,canvas.height/height),left=(canvas.width-width*size)/2,top=(canvas.height-height*size)/2;
        context.clearRect(0,0,canvas.width,canvas.height);context.imageSmoothingEnabled=false;
        for(const star of [false,true])for(const layer of [...layers].sort((a,b)=>a.z-b.z))for(let i=0;i<layer.cells.length;i++){
            const [id,tile]=layer.cells[i];if(tile&&!!(state.workspace.tilesets[id]?.flags[tile]&16)===star)drawTile(context,id,tile,left+(i%width)*size,top+Math.floor(i/width)*size,size);
        }
    }
    function startPaste(){if(state.review.view!=='draft')return;if(!areaReady()||!state.clipboard||!state.clipboard.layers.some(l=>areaLayers().includes(l.z)))return;
        const p=state.hover&&state.model.inside(state.hover.x,state.hover.y)?state.hover:{x:Math.max(0,Math.min(state.map.width-1,Math.floor((state.camera.x+app.screen.width/state.camera.zoom/2)/48))),y:Math.max(0,Math.min(state.map.height-1,Math.floor((state.camera.y+app.screen.height/state.camera.zoom/2)/48)))};
        state.pasteAnchor={x:p.x,y:p.y};setTool('paste');notice('Anteprima di incolla: clicca per applicare, Esc per annullare.');const rendering=refreshAreaPreview();remember();return rendering;
    }
    function pasteArea(point){if(!areaReady()||!state.clipboard||!state.clipboard.layers.some(l=>areaLayers().includes(l.z)))return;const clip=state.clipboard,box=author.area(point,{x:point.x+clip.width-1,y:point.y+clip.height-1},state.map.width,state.map.height);if(!box)return;
        try{const before=state.model,next=before.fork().pasteArea(clip,point.x,point.y,{layers:areaLayers(),ignoreEmpty:state.ignoreEmpty});
            state.model=next;state.area=box;setTool('select');notice();rebuild();commit(before,clip.quotes||clip.origin?{x:point.x,y:point.y,quotes:clip.quotes,origin:clip.origin}:undefined);remember();
        }catch(error){notice(error.message);}
    }
    function clearArea(){if(state.pending||state.loading)return;const wasPaste=state.tool==='paste';cancelStroke();if(wasPaste){setTool('select');notice();}else state.area=null;controls();drawArea();remember();}
    async function pick(p,fixed){
        const intent=++materialIntent;
        let z=state.layer==='auto'?3:+state.layer;if(state.layer==='auto')while(z>0&&(!state.visible[z]||!state.model.get(p.x,p.y,z)[1]))z--;
        const ref=state.model.get(p.x,p.y,z);state.size=1;$('size').value='1';revealTileset(ref[0]);
        const slot=FHD.FusionMaps.tileSlot(ref[1]),sheet=slot>=0&&slot<5?'A':'BCDE'[slot-5]||'B';setSheet(sheet);
        await palette();if(intent!==materialIntent||state.safety.blocked)return;
        const picked=paletteRecords.find(r=>ref[1]>=2048?r.tileId>=2048&&Math.floor((r.tileId-2048)/48)===Math.floor((ref[1]-2048)/48):r.tileId===ref[1]);
        if(picked){selectPalette(picked,picked);const scroll=$('palette-scroll');if(picked.y<scroll.scrollTop||picked.y+thumb>scroll.scrollTop+scroll.clientHeight)scroll.scrollTop=Math.max(0,picked.y-scroll.clientHeight/2);}
        state.brush=[[[...ref]]];state.fixedBrush=fixed;brushCard();chips(state.model.render(state.visible).sources.map(s=>s.id));setTool('pencil');remember();
    }
    $('stage').addEventListener('pointerdown',e=>{
        if(!state.model||state.loading||state.safety.blocked)return;const p=position(e);$('viewport').focus();
        if(e.button===1||state.space||state.tool==='pan'){e.preventDefault();state.stroke={pan:true,sx:e.clientX,sy:e.clientY,camera:{...state.camera}};$('stage').setPointerCapture(e.pointerId);$('viewport').classList.add('dragging');return;}
        if(prefabs.active){if(e.button===0){prefabs.pointerDown(p);$('stage').setPointerCapture(e.pointerId);}return;}
        if(e.button===0&&state.tool==='paste'){pasteArea(p);return;}
        if(e.button===0&&state.tool==='select'){
            if(areaReady()&&state.model.inside(p.x,p.y)){state.stroke={select:true,start:p,last:p,beforeArea:state.area};state.area=author.area(p,p,state.map.width,state.map.height);$('stage').setPointerCapture(e.pointerId);drawArea();controls();}return;
        }
        if(!state.model.inside(p.x,p.y))return;if(state.review.view!=='draft'){notice('Vista di confronto in sola lettura. Torna a Bozza per disegnare.');return;}if(e.button===2||state.tool==='pick'){pick(p,e.shiftKey);return;}if(e.button!==0||!canDraw())return;
        if(state.layer==='auto'&&!state.visible[state.model.layer(p.x,p.y,brush()[0][0],'auto',state.tool==='erase')]){notice('Il livello previsto è nascosto. Riattivalo o scegli un altro livello.');return;}
        const before=state.model.fork();if(state.tool==='fill'){state.model.fill(p.x,p.y,brush()[0][0],state.layer,e.shiftKey||state.fixedBrush);rebuild();commit(before);return;}
        state.stroke={before,start:p,last:p,tool:state.tool,fixed:e.shiftKey||state.fixedBrush&&state.tool!=='erase'};$('stage').setPointerCapture(e.pointerId);preview(state.stroke,p);
    });
    $('stage').addEventListener('pointermove',e=>{
        if(!state.model||state.safety.blocked)return;const p=position(e);state.hover=p;
        const events=state.map.events.filter(ev=>ev&&ev.x===p.x&&ev.y===p.y);$('status-cell').textContent=`(${p.x}, ${p.y})${events.length?' · '+events.map(e=>'EV'+e.id+' '+e.name).join(', '):''}`;
        const stroke=state.stroke;if(prefabs.active&&!stroke?.pan){prefabs.pointerMove(p);return;}if(stroke?.pan){state.camera.x=stroke.camera.x-(e.clientX-stroke.sx)/state.camera.zoom;state.camera.y=stroke.camera.y-(e.clientY-stroke.sy)/state.camera.zoom;camera();}
        else if(stroke?.select){state.area=author.area(stroke.start,p,state.map.width,state.map.height);stroke.last=p;drawArea();controls();}
        else if(state.tool==='paste'&&!state.pending&&!state.loading){if(state.pasteAnchor?.x!==p.x||state.pasteAnchor?.y!==p.y){state.pasteAnchor={x:p.x,y:p.y};refreshAreaPreview();controls();}}
        else if(stroke&&(p.x!==stroke.last.x||p.y!==stroke.last.y))preview(stroke,p);else drawHover();
    });
    $('stage').addEventListener('pointerup',()=>{if(prefabs.active&&!state.stroke?.pan){prefabs.pointerUp();return;}const stroke=state.stroke;state.stroke=null;$('viewport').classList.remove('dragging');if(stroke?.pan||stroke?.select){controls();remember();}else if(stroke)commit(stroke.before);});
    $('stage').addEventListener('pointercancel',cancelStroke);$('stage').addEventListener('contextmenu',e=>e.preventDefault());
    $('stage').addEventListener('pointerleave',()=>{if(!state.stroke){state.hover=null;ink.clear();}});
    $('viewport').addEventListener('wheel',e=>{e.preventDefault();if(!state.map||state.safety.blocked)return;const p=position(e);if(e.shiftKey||e.altKey){state.camera[e.shiftKey?'x':'y']+=e.deltaY/state.camera.zoom;camera();remember();}else zoom(state.camera.zoom*Math.exp(-e.deltaY*.0015),{x:p.sx,y:p.sy});},{passive:false});
    let paletteStart=null;
    function paletteAt(e){const r=$('palette').getBoundingClientRect(),x=e.clientX-r.left,y=e.clientY-r.top;return paletteRecords.find(p=>x>=p.x&&x<p.x+thumb&&y>=p.y&&y<p.y+thumb);}
    $('palette').addEventListener('pointerdown',e=>{const p=paletteAt(e);if(!p)return;if(['select','paste'].includes(state.tool))setTool('pencil');materialIntent++;paletteStart=p;$('palette').setPointerCapture(e.pointerId);selectPalette(p,p);});
    $('palette').addEventListener('pointermove',e=>{const p=paletteAt(e);if(paletteStart&&p)selectPalette(paletteStart,p);});$('palette').addEventListener('pointerup',()=>paletteStart=null);
    document.querySelectorAll('[data-tool]').forEach(b=>b.onclick=()=>setTool(b.dataset.tool));document.querySelectorAll('[data-layer]').forEach(b=>b.onclick=()=>setLayer(b.dataset.layer));
    document.querySelectorAll('[data-visible]').forEach(c=>c.onchange=()=>{state.visible[+c.dataset.visible]=c.checked;rebuild();controls();remember();});
    document.querySelectorAll('[data-copy-layer]').forEach(c=>c.onchange=()=>{state.copyLayers[+c.dataset.copyLayer]=c.checked;refreshAreaPreview();controls();remember();});
    $('paste-ignore-empty').onchange=()=>{state.ignoreEmpty=$('paste-ignore-empty').checked;refreshAreaPreview();controls();remember();};
    $('copy-area').onclick=copyArea;$('paste-area').onclick=startPaste;$('clear-area').onclick=clearArea;
    document.querySelectorAll('[data-sheet]').forEach(b=>b.onclick=()=>{materialIntent++;setSheet(b.dataset.sheet);palette();});
    $('tilesets').onchange=()=>chooseTileset(+$('tilesets').value);$('tileset-search').oninput=()=>{fillTilesets();palette();};$('map-search').oninput=showMaps;
    $('size').onchange=()=>{state.size=+$('size').value;brushCard();};$('grid').onchange=drawGrid;$('events').onchange=()=>{drawGrid();for(const s of eventSprites)s.visible=$('events').checked;};
    $('fit').onclick=fit;$('zoom-in').onclick=()=>zoom(state.camera.zoom*1.25);$('zoom-out').onclick=()=>zoom(state.camera.zoom/1.25);$('one').onclick=()=>zoom(1);
    function command(type){if(state.review.view!=='draft'&&type!=='save')return;if(state.pending||state.loading||(type==='save'?!state.safety.canSave:state.safety.blocked)||state.error&&type!=='save')return;if(type==='undo'&&!state.canUndo||type==='redo'&&!state.canRedo)return;if(state.tool==='paste'){setTool('select');notice();}cancelStroke();state.pending=true;state.historyPending=type==='undo'||type==='redo';controls();post({type});}
    const realign=keep=>{state.pending=true;controls();post({type:'realign',mapId:state.mapId,keep,requestId:++state.request});};
    $('stale-keep').onclick=()=>realign(true);
    // Discarding asks twice: the page has no confirmation dialogs.
    $('stale-discard').onclick=()=>{const button=$('stale-discard');if(button.textContent!=='Confermi lo scarto?'){button.textContent='Confermi lo scarto?';return;}realign(false);};
    $('revalidate').onclick=()=>{if(state.pending||state.safety.makerRunning||state.safety.checkFailed)return;state.pending=true;controls();post({type:'revalidate'});};
    for(const id of ['undo','redo','save','publish'])$(id).onclick=()=>command(id);
    $('detach').onclick=()=>{if($('detach').disabled)return;const view=exportViewState();state.pending=true;controls();post({type:'toggleDetach',viewState:view});};
    window.addEventListener('keydown',e=>{
        if(library.dialogOpen)return;
        if(e.target.closest('input,select,textarea'))return;const key=e.key.toLowerCase();
        if((e.ctrlKey||e.metaKey)&&['z','y','s'].includes(key)){e.preventDefault();command(key==='s'?'save':key==='y'||e.shiftKey?'redo':'undo');return;}
        if(state.safety.blocked)return;
        if(prefabs.active&&(e.key==='Escape'&&prefabs.cancel()||e.key==='Delete'&&(prefabs.remove(),true))){e.preventDefault();return;}
        if((e.ctrlKey||e.metaKey)&&['c','v'].includes(key)){
            if(key==='c'&&!window.getSelection()?.isCollapsed)return;e.preventDefault();if(key==='c')copyArea();else startPaste();return;
        }
        if(key==='escape'){if(state.stroke){cancelStroke();controls();}else clearArea();return;}if(key===' '){e.preventDefault();state.space=true;controls();return;}
        if(e.ctrlKey||e.altKey||e.metaKey)return;const tools={p:'pencil',e:'erase',r:'rectangle',o:'ellipse',f:'fill',i:'pick',h:'pan',m:'select'};if(tools[key])setTool(tools[key]);if(['1','2','3','4'].includes(key))setLayer(String(+key-1));if(key==='0')fit();
    });window.addEventListener('keyup',e=>{if(e.key===' '){state.space=false;controls();}});window.addEventListener('blur',()=>{state.space=false;cancelStroke();controls();});
    let sidebarDrag=false;$('sidebar-splitter').onpointerdown=e=>{sidebarDrag=true;$('sidebar-splitter').setPointerCapture(e.pointerId);};$('sidebar-splitter').onpointermove=e=>{if(sidebarDrag){document.documentElement.style.setProperty('--sidebar',Math.min(440,Math.max(224,e.clientX))+'px');paletteBox();}};$('sidebar-splitter').onpointerup=()=>sidebarDrag=false;
    window.ZiapMapDrawingEditor={state,get prefabs(){return prefabs;},mapNavigation,regionPalette,sharedContext,receive,loadMap,setTool,setLayer,get tilemap(){return tilemap;},commit,rebuild,exportViewState};
    window.chrome?.webview?.addEventListener('message',e=>receive(e.data));post({type:'ready'});
})();
