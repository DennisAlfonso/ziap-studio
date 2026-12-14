(() => {
    'use strict';
    const $ = id => document.getElementById(id), bridge = window.ZiapCollisionBridge, authoring = window.ZiapCollisionAuthoring;
    const root = window.ZIAP_PROJECT_ROOT || 'https://project.ziap/';
    const channels = {
        native: { name: 'Passabilità MZ', note: 'Flag e bordi direzionali', color: 0xf1777d, visible: false },
        grid: { name: 'Terreno Grid Free', note: 'Collisioni generate dai tile', color: 0xf4a35a, visible: true },
        body: { name: 'Corpi degli eventi', note: 'Commenti e default Alpha', color: 0x60b5ef, visible: true },
        yep: { name: 'Estensioni YEP', note: 'Corpi e interazioni convertiti', color: 0x60b5ef, visible: true },
        interaction: { name: 'Interazioni', note: 'Aree che attivano gli eventi', color: 0x62d3ba, visible: false },
        hurtbox: { name: 'Ricezione danni', note: 'Hitbox dei bersagli ABS', color: 0xed728e, visible: false },
        projectile: { name: 'Proiettili', note: 'Regioni, terrain e abilità', color: 0xf5d46e, visible: false },
        vision: { name: 'Visione', note: 'Ostacoli globali dell’IA', color: 0xb29cf5, visible: false },
        enhancer: { name: 'MapEnhancer', note: 'Terreno e condizioni dei layer', color: 0xf4a35a, visible: true },
        player: { name: 'Corpo del giocatore', note: 'Attore e profilo ereditato', color: 0xf5f9ff, visible: true },
        draftMovement: { name: 'Locale · movimento', note: 'Forme disegnate nella mappa', color: 0x4fe6dc, visible: true },
        draftProjectile: { name: 'Locale · proiettili', note: 'Forme disegnate nella mappa', color: 0xffdf74, visible: false },
        draftVision: { name: 'Locale · visione', note: 'Forme disegnate nella mappa', color: 0xcdadff, visible: false },
        draftGround: { name: 'Locale · terreno sostituito', note: 'Celle che usano il terreno locale', color: 0x59d9df, visible: true },
    };
    const state = { workspace: null, map: null, mapId: 0, scene: null, requestId: 0, loading: false, scenario: {}, pins: {},
        camera: { x: 0, y: 0, zoom: 1 }, cameras: {}, selectedId: null, selectedCell: null, runtime: null, eventSprites: [],
        selectedTab: 'editing', collisionView: 'movement', space: false, placing: false, enhancer: { collisions: [], layers: [] }, rendererErrors: [],
        editing: null, editPending: false, stroke: null };
    let app, tilemap, overlay, ink, selectionInk, actorSprite, nativeFindPage, resizeObserver, memoryTimer, renderTick = 0;
    const actorFrames = new WeakMap();
    const url = file => new URL(file.split('/').map(encodeURIComponent).join('/'), root).href;
    const mapPlaytest=window.ZiapMapPlaytest.create({post,notice,viewport:$('viewport'),point:e=>{const p=worldPoint(e);return {x:Math.floor(p.x/state.scene.tw),y:Math.floor(p.y/state.scene.th)};},context:()=>state.map?{...state.scenario,mapId:state.mapId,width:state.map.width,height:state.map.height,x:state.scenario.playerX,y:state.scenario.playerY,busy:state.loading||state.editPending||!!state.stroke||!!state.editing?.saving||!!state.editing?.error}:null});
    const sharedContext=window.ZiapMapContext.create({tool:'collisions',post,notice,viewport:$('viewport'),adapter:{
        ready:()=>!!state.scene&&!state.loading&&!state.editPending&&!state.stroke&&!state.editing?.saving,
        exportState:exportViewState,
        mapId:()=>state.mapId,canLoad:id=>!!state.workspace?.maps.some(m=>m.id===id&&m.exists),load:loadMap,
        capture(base){
            const rec=state.scene.records.find(r=>r.id===state.selectedId),selection=base?.mapId===state.mapId?structuredClone(base.selection||{}):{};
            let focusX=base?.mapId===state.mapId?base.focusX:state.camera.x/state.scene.tw,focusY=base?.mapId===state.mapId?base.focusY:state.camera.y/state.scene.th;
            if(rec?.owner?.eventId&&rec.owner.eventId!==selection.eventId){const evt=state.map.events.find(e=>e?.id===rec.owner.eventId);selection.eventId=rec.owner.eventId;selection.page=(rec.owner.pageIndex??0)+1;delete selection.area;focusX=(Number.isFinite(rec.owner.x)?rec.owner.x:evt?.x??focusX-.5)+.5;focusY=(Number.isFinite(rec.owner.y)?rec.owner.y:evt?.y??focusY-.5)+.5;}
            else if(rec?.shape&&!rec.owner?.eventId){const s=rec.shape,circle=s.type==='circle',left=circle?s.x-s.radius:s.x,top=circle?s.y-s.radius:s.y,w=circle?s.radius*2:s.width,h=circle?s.radius*2:s.height;
                focusX=(left+w/2)/state.scene.tw;focusY=(top+h/2)/state.scene.th;const x=Math.max(0,Math.min(state.map.width-1,Math.floor(left/state.scene.tw))),y=Math.max(0,Math.min(state.map.height-1,Math.floor(top/state.scene.th)));
                selection.area={x,y,width:Math.max(1,Math.min(state.map.width-x,Math.ceil((left+w)/state.scene.tw)-x)),height:Math.max(1,Math.min(state.map.height-y,Math.ceil((top+h)/state.scene.th)-y))};delete selection.eventId;delete selection.page;
            }
            else if(state.selectedCell&&!rec){focusX=state.selectedCell.x+.5;focusY=state.selectedCell.y+.5;selection.area={x:state.selectedCell.x,y:state.selectedCell.y,width:1,height:1};delete selection.eventId;delete selection.page;}
            return{mapId:state.mapId,centerX:state.camera.x/state.scene.tw,centerY:state.camera.y/state.scene.th,zoom:state.camera.zoom,focusX,focusY,selection,
                scenario:{...(base?.mapId===state.mapId?base.scenario:{}),...state.scenario,switches:state.scenario.switches||{},variables:state.scenario.variables||{},selfSwitches:state.scenario.selfSwitches||{}}};
        },
        async apply(ctx){
            state.scenario=ZiapMapContext.scenarioFor('collisions',ctx.scenario||{});state.scenario.actorId||=$dataSystem.partyMembers?.[0]||1;state.scenario.tilesetId??=state.map.tilesetId;
            state.scenario.playerX??=0;state.scenario.playerY??=0;state.scenario.direction||=2;
            await rebuild(true);state.camera={x:ctx.centerX*state.scene.tw,y:ctx.centerY*state.scene.th,zoom:ctx.zoom};
            const eventId=ctx.selection?.eventId,record=eventId&&state.scene.records.find(r=>r.owner?.eventId===eventId);state.selectedCell=null;
            if(record)selectRecord(record.id,false);else{state.selectedId=null;selectionSummary();syncDraftProperties();}
            showSources();draw();remember();
        },
        restore(ctx){state.camera={x:ctx.centerX*state.scene.tw,y:ctx.centerY*state.scene.th,zoom:ctx.zoom};draw();},
        project(ctx){const f=frame(),a=ctx.selection?.area||{x:ctx.focusX-.5,y:ctx.focusY-.5,width:1,height:1};return{x:(a.x*state.scene.tw-f.left)*state.camera.zoom,y:(a.y*state.scene.th-f.top)*state.camera.zoom,width:a.width*state.scene.tw*state.camera.zoom,height:a.height*state.scene.th*state.camera.zoom};}
    }});
    const regionPalette=ZiapRegionPalette.create({post,onState:()=>remember(),mount:document.querySelector('header .document-actions')||document.querySelector('header'),viewport:$('viewport'),adapter:{
        map:()=>state.map&&!state.loading?{id:state.mapId,source:state.map.data,width:state.map.width,height:state.map.height,region:(x,y)=>state.map.data?.[(5*state.map.height+y)*state.map.width+x]||0}:null,
        project:(x,y)=>{if(!state.scene)return null;const f=frame();return{x:(x*state.scene.tw-f.left)*state.camera.zoom,y:(y*state.scene.th-f.top)*state.camera.zoom};}
    }});
    const mapNavigation=ZiapMapNavigation.create({post,mount:document.querySelector('.viewbar'),viewport:$('viewport'),context:sharedContext,onState:()=>remember(),adapter:{
        map:()=>state.map&&!state.loading&&state.scene?{id:state.mapId,width:state.map.width,height:state.map.height,tw:state.scene.tw,th:state.scene.th,loopX:[2,3].includes(state.map.scrollType),loopY:[1,3].includes(state.map.scrollType),wrapDisplay:false}:null,
        project:(x,y)=>{if(!state.scene)return null;const f=frame();return{x:(x*state.scene.tw-f.left)*state.camera.zoom,y:(y*state.scene.th-f.top)*state.camera.zoom};},
        screen:()=>({width:window.$dataSystem?.advanced?.screenWidth||816,height:window.$dataSystem?.advanced?.screenHeight||624})
    }});
    function post(message) {
        if (window.ZIAP_TEST_HOST) window.ZIAP_TEST_HOST(message);
        else window.chrome?.webview?.postMessage(message);
    }
    function notice(message) { $('notice').textContent = message || ''; $('notice').hidden = !message; }
    function setLoading(value, message = 'Caricamento della mappa…') {
        state.loading = value; $('loading').textContent = message; $('loading').hidden = !value;
        for (const id of ['reload', 'tileset', 'actor', 'skill', 'place-player']) $(id).disabled = value || state.editPending;
        syncEditing();
    }
    function element(tag, text, className) { const el = document.createElement(tag); if (text !== undefined) el.textContent = text; if (className) el.className = className; return el; }
    const color = channel => '#' + channels[channel].color.toString(16).padStart(6, '0');
    function option(select, value, text) { const o = element('option', text); o.value = value; select.append(o); return o; }
    async function json(file) { const r = await fetch(url(file), { cache: 'no-store' }); if (!r.ok) throw Error(`${file}: ${r.status}`); return r.json(); }
    async function script(file) { await new Promise((resolve, reject) => { const s = document.createElement('script'); s.src = url(file); s.onload = resolve; s.onerror = () => reject(Error('Sorgente non disponibile: ' + file)); document.head.append(s); }); }
    async function initialize(workspace, viewState, runtimeSnapshot) {
        state.workspace = workspace;
        $('identity').textContent = `${workspace.maps.filter(m => m.exists).length} mappe · sorgenti del progetto`;
        await script('js/libs/pixi.js');
        for (const name of ['core', 'managers', 'objects', 'scenes', 'sprites', 'windows']) await script(`js/rmmz_${name}.js`);
        FHD.FusionMaps.installQueries();
        const names = ['System', 'Actors', 'Classes', 'Skills', 'Items', 'Weapons', 'Armors', 'Enemies', 'Troops', 'States', 'Animations', 'Tilesets', 'CommonEvents', 'MapInfos'];
        const data = await Promise.all(names.map(name => json('data/' + name + '.json')));
        names.forEach((name, i) => { window['$data' + name] = data[i]; DataManager.onLoad(data[i]); });
        Utils.setEncryptionInfo(!!$dataSystem.hasEncryptedImages, !!$dataSystem.hasEncryptedAudio, $dataSystem.encryptionKey || '');
        const loadBitmap = ImageManager.loadBitmap;
        ImageManager.loadBitmap = function (folder, filename) { return loadBitmap.call(this, new URL(folder, root).href, filename); };
        const yep = bridge.registration(workspace.plugins, 'YEP_EventHitboxResize');
        if (yep) {
            if (!yep.exists) throw Error('Sorgente YEP mancante. Riapri Collisioni dopo aver ripristinato il plugin.');
            const r = await fetch(url(yep.sourcePath), { cache: 'no-store' }), bytes = await r.arrayBuffer();
            const hash = [...new Uint8Array(await crypto.subtle.digest('SHA-256', bytes))].map(x => x.toString(16).padStart(2, '0')).join('').toUpperCase();
            if (hash !== yep.hash) throw Error('Il plugin YEP è cambiato: riapri Collisioni.');
            const blob = URL.createObjectURL(new Blob([bytes], { type: 'text/javascript' }));
            try { await new Promise((resolve, reject) => { const s = document.createElement('script'); s.src = blob; s.onload = resolve; s.onerror = reject; document.head.append(s); }); }
            finally { URL.revokeObjectURL(blob); }
        }
        if (bridge.registration(workspace.plugins, 'PKD_MapEnhancer')) {
            for (const [key, file] of [['collisions', 'CollisionsDatabase'], ['layers', 'LayersDatabase']]) {
                try { const values = await json('data/PKD_MapEnhancer/' + file + '.json'); if (!Array.isArray(values)) throw Error('Atteso un array'); state.enhancer[key] = values; }
                catch (e) { state.rendererErrors.push(`MapEnhancer: ${file} non disponibile (${e.message}).`); }
            }
        }
        nativeFindPage = Game_Event.prototype.findProperPageIndex;
        Game_Event.prototype.findProperPageIndex = function () {
            const pin = state.pins[this.eventId()]; return Number.isInteger(pin) && this.event().pages[pin] ? pin : nativeFindPage.call(this);
        };
        restore(viewState);
        if (!viewState && (!bridge.registration(workspace.plugins, 'Alpha_ABSZ_Ext_GridFreeMovement') || !bridge.registration(workspace.plugins, 'Alpha_ABSZ'))) {
            channels.native.visible = true; channels.grid.visible = false;
        }
        state.runtime = runtimeSnapshot || null;
        createRenderer(); populateState(); ruleOptions($('draft-options')); buildLayers();
        if (viewState?.viewVersion !== 2) setCollisionView('movement', false); else syncViewControls();
        syncDrawingControls(); showMaps(); showPlugins();
        const initial = workspace.maps.find(m => m.id === sharedContext.pending?.mapId && m.exists) || workspace.maps.find(m => m.id === viewState?.mapId && m.exists) || workspace.maps.find(m => m.id === 22 && m.exists) || workspace.maps.find(m => m.exists);
        if (initial) loadMap(initial.id); else { setLoading(false); $('empty').hidden = false; }
    }
    function restore(view) {
        if (!view) return;
        state.cameras = view.cameras || {}; state.scenario = view.scenario || {}; state.pins = view.pins || {};
        state.restoredMapId = view.mapId;
        state.selectedId = view.selectedId || null; state.selectedTab = view.tab || 'editing';
        $('map-search').value = view.mapSearch || ''; $('source-search').value = view.sourceSearch || '';
        $('inactive').checked = !!view.inactive; $('grid').checked = view.grid !== false;
        // Old sessions displayed every draft channel at once. Start those sessions
        // in Movement, while retaining their camera, selection and scenario.
        if (view.viewVersion === 2) {
            state.collisionView = view.collisionView || 'movement';
            for (const [key, value] of Object.entries(view.layers || {})) if (channels[key]) channels[key].visible = !!value;
            const draft = view.newShape || {};
            for (const [id, value] of Object.entries(draft)) if ($(id)) {
                if ($(id).type === 'checkbox') $(id).checked = !!value; else $(id).value = value;
            }
        }
        if (view.panelWidths) for (const [name, width] of Object.entries(view.panelWidths)) setPanelWidth(name, width);
        tab(state.selectedTab);
    }
    function exportViewState() {
        if (state.mapId && !state.loading) state.cameras[state.mapId] = { ...state.camera };
        return { navigation:mapNavigation.exportState(),regions:regionPalette.exportState(),sharedContext:sharedContext.exportContext(),viewVersion: 2, collisionView: state.collisionView, panelWidths: state.panelWidths,
            newShape: Object.fromEntries(['draft-tool','draft-snap','draft-brush','draft-operation','draft-label','draft-movement','draft-projectiles','draft-vision'].map(id => [id, $(id).type === 'checkbox' ? $(id).checked : $(id).value])),
            mapId: state.mapId, cameras: state.cameras, scenario: state.scenario, pins: state.pins, selectedId: state.selectedId,
            layers: Object.fromEntries(Object.entries(channels).map(([k, v]) => [k, v.visible])), tab: state.selectedTab,
            mapSearch: $('map-search').value, sourceSearch: $('source-search').value, inactive: $('inactive').checked, grid: $('grid').checked };
    }
    function remember() { clearTimeout(memoryTimer); memoryTimer = setTimeout(() => { if (!state.loading && state.scene) post({ type: 'viewState', state: exportViewState() }); }, 120); }
    function showMaps() {
        const query = $('map-search').value.trim().toLocaleLowerCase('it'); $('maps').replaceChildren();
        const all = state.workspace.maps, included = all.filter(m => !query || (String(m.id).padStart(3, '0') + ' ' + m.name).toLocaleLowerCase('it').includes(query));
        const byId = new Map(all.map(m => [m.id, m]));
        function depth(m) { let d = 0, seen = new Set([m.id]); while (byId.has(m.parentId) && !seen.has(m.parentId) && d < 6) { seen.add(m.parentId); m = byId.get(m.parentId); d++; } return d; }
        const sorted = [], visited = new Set();
        function visit(parent) { for (const m of all.filter(m => m.parentId === parent)) if (!visited.has(m.id)) { visited.add(m.id); sorted.push(m); visit(m.id); } }
        visit(0); for (const m of all) if (!visited.has(m.id)) { visited.add(m.id); sorted.push(m); visit(m.id); }
        for (const m of sorted.filter(m => included.includes(m))) { const o = option($('maps'), m.id, `${'　'.repeat(query ? 0 : depth(m))}${String(m.id).padStart(3, '0')} · ${m.name}${m.exists ? '' : ' · mancante'}`); o.disabled = !m.exists; o.title = m.name; }
        $('maps').value = state.mapId || ''; $('map-count').textContent = `${included.length}/${all.length}`;
    }
    function populateState() {
        for (const ts of $dataTilesets.filter(Boolean)) option($('tileset'), ts.id, `#${ts.id} · ${ts.name}`);
        for (const actor of $dataActors.filter(Boolean)) option($('actor'), actor.id, `#${actor.id} · ${actor.name}`);
        option($('skill'), '', 'Nessuna abilità selezionata');
        for (const s of $dataSkills.filter(s => s && /<ABS>/i.test(s.note))) option($('skill'), s.id, `#${s.id} · ${s.name}`);
        for (const [i, name] of $dataSystem.switches.entries()) if (i > 0) option($('switch-id'), i, `#${i} · ${name || 'Senza nome'}`);
        for (const [i, name] of $dataSystem.variables.entries()) if (i > 0) option($('variable-id'), i, `#${i} · ${name || 'Senza nome'}`);
    }
    function loadMap(id) {
        if (state.editPending || state.editing?.saving) return;
        state.stroke = null;
        if (state.mapId) state.cameras[state.mapId] = { ...state.camera };
        state.placing = false; $('place-player').textContent = 'Posiziona sulla mappa';
        setLoading(true, `Lettura di Map${String(id).padStart(3, '0')}.json…`); notice('');
        post({ type: 'loadMap', mapId: +id, requestId: ++state.requestId });
    }
    async function receive(message) {
        if(mapNavigation.receive(message))return;
        if(regionPalette.receive(message))return;
        if(sharedContext.receive(message))return;
        if(mapPlaytest.receive(message))return;
        try {
            if (message.type === 'sourceReview') {
                state.editPending = false; state.reviewToken = message.review.token; syncEditing();
                $('source-review').replaceChildren(...message.review.changes.map(s => element('p', s)), element('p', `${message.review.archivedItems} elementi da archiviare; nessuna modifica alle mappe RPG Maker.`));
                $('commit-review').hidden = false; return;
            }
            if (message.type === 'revalidated') { notice('Bozza riallineata. Copia precedente: ' + message.backup); location.reload(); return; }
            if (message.type === 'recoverySaved') { notice('Copia di recupero creata: ' + message.path); return; }
            if (message.type === 'draftRecovered') {
                state.editPending = false; state.editing = message.state; refreshDraft(); notice('Bozza importata. Confronta le sorgenti. Copia precedente: ' + message.path); return;
            }
            if (message.type === 'bootstrap') { mapNavigation.restore(message.viewState?.navigation);mapNavigation.load(); regionPalette.restore(message.viewState?.regions);regionPalette.load(); sharedContext.configure(message); await initialize(message.workspace, message.viewState, message.runtimeSnapshot); return; }
            if (message.type === 'editing' || message.type === 'saved' || message.type === 'published') {
                if (message.state?.mapId === state.mapId) {
                    const changed = JSON.stringify(state.editing?.actors) !== JSON.stringify(message.state.actors);
                    state.editing = message.state; state.editPending = false;
                    if (state.nextSelection) {
                        const records = draftRecords().filter(r => r.draftId === state.nextSelection);
                        state.selectedId = (records.find(r => channels[r.channel].visible) || records[0])?.id || null;
                        state.selectedCell = null; state.nextSelection = null;
                    }
                    if (changed && state.scene) await rebuild(false); refreshDraft();
                }
                if (message.type === 'saved') notice(message.success ? 'Bozza salvata. Non ancora applicata nel gioco.' : message.message || 'Salvataggio non completato. La bozza resta in memoria.');
                if (message.type === 'published') notice(message.success ? 'Collisioni applicate. Riavvia il playtest o usa FHD.FusionCollisions.reload() nel gioco.' : message.message || 'Applicazione non completata. La bozza resta conservata.');
                return;
            }
            if (message.type === 'hostError') {
                if (message.requestId != null && message.requestId !== state.requestId) return;
                state.editPending = false; state.stroke = null; state.nextSelection = null;
                if (message.editing?.mapId === state.mapId) state.editing = message.editing;
                setLoading(false); notice(message.message); return;
            }
            if (message.type !== 'map' || message.requestId !== state.requestId) return;
            const previousMap = state.mapId, generation = message.requestId;
            state.mapId = message.data.mapId; state.map = message.data.map; state.sourceHash = message.data.sourceHash;
            state.hasMapDrawingData = message.data.hasMapDrawingData !== false;
            state.tilesetCollisions = message.data.tilesetCollisions || null;
            state.editing = message.editing || null; state.editPending = false; state.stroke = null;
            const mapEntry = state.workspace.maps.find(m => m.id === state.mapId), query = $('map-search').value.trim().toLowerCase();
            if (query && !(`${String(state.mapId).padStart(3, '0')} ${mapEntry?.name || ''}`.toLowerCase().includes(query))) $('map-search').value = '';
            if (previousMap !== state.mapId && state.restoredMapId !== state.mapId) { state.selectedId = null; state.selectedCell = null; state.pins = {}; state.scenario = {}; }
            state.restoredMapId = null;
            if (state.runtime && state.runtime.mapId !== state.mapId) { state.runtime = null; post({ type: 'runtimeState', state: null }); }
            if (state.runtime) {
                try { bridge.validateSnapshot(state.runtime, state.mapId, state.map,
                    { [`data/Map${String(state.mapId).padStart(3, '0')}.json`]: state.sourceHash, 'js/plugins.js': state.workspace.registryHash }); }
                catch (e) { state.runtime = null; post({ type: 'runtimeState', state: null }); notice('Cattura rimossa: ' + e.message); }
            }
            const scenario = state.scenario;
            scenario.actorId ||= $dataSystem.partyMembers?.[0] || 1;
            scenario.playerX ??= Math.floor(state.map.width / 2); scenario.playerY ??= Math.floor(state.map.height / 2);
            scenario.direction ||= 2; scenario.tilesetId ??= state.map.tilesetId;
            await rebuild(true, generation);
            if (generation !== state.requestId) return;
            state.camera = state.cameras[state.mapId] ? { ...state.cameras[state.mapId] } : fitCamera();
            showMaps(); draw(); setLoading(false); await sharedContext.tick(); remember();
        } catch (e) { if (message.type === 'map' && message.requestId !== state.requestId) return; setLoading(false); notice(e.message || String(e)); state.rendererErrors.push(String(e)); }
    }
    function createRenderer() {
        app = new PIXI.Application({ view: $('stage'), width: 800, height: 600, backgroundAlpha: 0, antialias: false, resolution: 1, autoDensity: false });
        Graphics._app = app;
        overlay = new PIXI.Container(); ink = new PIXI.Graphics(); selectionInk = new PIXI.Graphics();
        overlay.addChild(ink); overlay.addChild(selectionInk); app.stage.addChild(overlay);
        app.ticker.add(() => {
            renderTick++;
            if (tilemap) {
                tilemap.update();
                for (const s of state.eventSprites) { s.x = (s._character.x + .5) * state.scene.tw - tilemap.origin.x; s.y = (s._character.y + 1) * state.scene.th - s._character.shiftY() - tilemap.origin.y; }
            }
        });
        resizeObserver = new ResizeObserver(() => { app.renderer.resize($('viewport').clientWidth, $('viewport').clientHeight); if (state.scene) draw(); });
        resizeObserver.observe($('viewport'));
    }
    async function waitForBitmap(bitmap, name) {
        const start = performance.now();
        while (!bitmap.isReady()) { if (bitmap.isError() || performance.now() - start > 15000) throw Error('Immagine non disponibile: ' + name); await new Promise(resolve => setTimeout(resolve, 30)); }
    }
    async function rebuild(recreateTiles = false, generation = state.requestId) {
        if (!state.map) return;
        const currentMap = state.map;
        $dataMap = structuredClone(currentMap); DataManager.onLoad($dataMap);
        const fusionPlan = state.hasMapDrawingData ? await FHD.FusionMaps.loadProject(state.mapId,$dataMap,$dataTilesets,$dataSystem.tileSize||48,root) : null;
        if (generation !== state.requestId || currentMap !== state.map) return;
        DataManager.createGameObjects(); $gameParty.setupStartingMembers();
        for (const [id, value] of Object.entries(state.scenario.switches || {})) $gameSwitches.setValue(+id, !!value);
        for (const [id, value] of Object.entries(state.scenario.variables || {})) $gameVariables.setValue(+id, value);
        for (const [key, value] of Object.entries(state.scenario.selfSwitches || {})) { const [eventId, letter] = key.split(':'); $gameSelfSwitches.setValue([state.mapId, +eventId, letter], !!value); }
        window.ZiapMapContext?.applyActor(state.scenario.actorId);
        $gameMap.setup(state.mapId);
        if ($dataTilesets[state.scenario.tilesetId]) $gameMap.changeTileset(+state.scenario.tilesetId);
        $gameMap._interpreter.clear();
        $gamePlayer.locate(state.scenario.playerX, state.scenario.playerY); $gamePlayer.setDirection(state.scenario.direction);
        state.scene = bridge.build({ mapId: state.mapId, map: $dataMap, gameMap: $gameMap, plugins: state.workspace.plugins,
            actorProfiles: state.editing?.actors, tilesetCollisions: state.tilesetCollisions,
            actor: $dataActors[state.scenario.actorId], actorPosition: { x: +state.scenario.playerX, y: +state.scenario.playerY },
            skill: $dataSkills[state.scenario.skillId], enhancer: state.enhancer });
        if (tilemap) { app.stage.removeChild(tilemap); tilemap.destroy({ children: true, texture: false, baseTexture: false }); }
        state.eventSprites = [];
        tilemap = FHD.FusionMaps.createTilemap(fusionPlan); tilemap.tileWidth = state.scene.tw; tilemap.tileHeight = state.scene.th;
        tilemap.setData(currentMap.width, currentMap.height, $dataMap.data); tilemap.flags = $gameMap.tilesetFlags();
        const images = $gameMap.tileset()?.tilesetNames;
        if (!images || images.length < 9) throw Error('Tileset mancante o incompleto.');
        const bitmaps = fusionPlan ? FHD.FusionMaps.configureTilemap(tilemap,fusionPlan,name=>ImageManager.loadTileset(name)) : images.map(name => name ? ImageManager.loadTileset(name) : new Bitmap());
        if (!fusionPlan) tilemap.setBitmaps(bitmaps);
        for (const event of $gameMap.events()) if (event.page()) { const sprite = new Sprite_Character(event); tilemap.addChild(sprite); state.eventSprites.push(sprite); }
        app.stage.addChildAt(tilemap, 0);
        await Promise.all(bitmaps.map((bitmap, i) => waitForBitmap(bitmap, images[i] || 'slot vuoto')));
        if (generation !== state.requestId || currentMap !== state.map) return;
        await showActor();
        populateEventSelector(); syncStateFields(); syncActorProfile(); showSources(); showDiagnostics(); updateHeader();
        if (!recreateTiles) draw();
    }
    async function showActor() {
        if (actorSprite) { overlay.removeChild(actorSprite); actorSprite.destroy({ texture: false, baseTexture: false }); actorSprite = null; }
        const actor = $dataActors[state.scenario.actorId]; if (!actor) return;
        const anim = bridge.registration(state.workspace.plugins, 'PKD_AnimaX_MZ');
        const profileId = actor.note.match(/<xAnima:([^>]+)>/)?.[1];
        const profiles = bridge.decode(anim?.parameters?.['xAnimations:structA'] || '[]');
        const profile = Array.isArray(profiles) ? profiles.find(p => p.id === profileId) : null;
        const move = profile?.['base:s']?.['move:s'];
        let bitmap, fw, fh, sx, sy, dx = 0, dy = 0;
        if (move?.['isSpritesheet:bool']) {
            bitmap = ImageManager.loadBitmap('img/charactersAA/' + profileId + '/', 'Move');
            await waitForBitmap(bitmap, profileId + '/Move');
            fw = bitmap.width / +move['frames:i']; fh = bitmap.height / (move['isOneDirection:b'] ? 1 : move['is8Way:b'] ? 8 : 4);
            sx = 0; sy = move['isOneDirection:b'] ? 0 : ({ 2: 0, 4: 1, 6: 2, 8: 3 }[state.scenario.direction] || 0) * fh;
            dx = +move['dx:int'] || 0; dy = +move['dy:int'] || 0;
        } else {
            if (!actor.characterName) return;
            bitmap = ImageManager.loadCharacter(actor.characterName); await waitForBitmap(bitmap, actor.characterName);
            const big = ImageManager.isBigCharacter(actor.characterName), index = actor.characterIndex || 0;
            fw = bitmap.width / (big ? 3 : 12); fh = bitmap.height / (big ? 4 : 8);
            sx = ((big ? 0 : index % 4 * 3) + 1) * fw; sy = ((big ? 0 : Math.floor(index / 4) * 4) + (state.scenario.direction - 2) / 2) * fh;
        }
        let frames = actorFrames.get(bitmap); if (!frames) { frames = new Map(); actorFrames.set(bitmap, frames); }
        const key = [sx, sy, fw, fh].join(',');
        if (!frames.has(key) || frames.get(key)._destroyed) { const frame = new Bitmap(fw, fh); frame.blt(bitmap, sx, sy, fw, fh, 0, 0); frames.set(key, frame); }
        const sprite = new Sprite(frames.get(key)); sprite.setFrame(0, 0, fw, fh); sprite.anchor.set(.5, 1);
        sprite.x = (+state.scenario.playerX + .5) * state.scene.tw + dx;
        sprite.y = (+state.scenario.playerY + 1) * state.scene.th - (ImageManager.isObjectCharacter(actor.characterName) ? 0 : 6) + dy;
        actorSprite = sprite; overlay.addChildAt(sprite, 0);
    }
    function currentVariant() { return authoring.variant(state.editing?.map, state.scene?.tilesetId); }
    function draftRecords() {
        if(state.editing?.error)return [];
        const records=authoring.records(currentVariant(),state.mapId,state.scene?.tilesetId,state.scenario.switches);
        return state.editing?.published?records.map(r=>({...r,certainty:'published',reason:'Configurazione pubblicata in data/fusion/collisions.json. Riavvia o ricarica il playtest per usarla.'})):records;
    }
    function displayedRecords() { return state.runtime ? state.runtime.records : [...(state.scene?.records || []), ...draftRecords()]; }
    function sourceRecords() { return state.runtime ? [...state.runtime.records, ...state.scene.records.map(r => ({ ...r, id: 'config:' + r.id, active: false, reason: 'Configurazione locale di riferimento' }))] : displayedRecords(); }
    function buildLayers() {
        $('layers').replaceChildren();
        for (const [title, keys] of [
            ['Terreno e corpi', ['native','grid','body','yep','enhancer']],
            ['Entités et interactions', ['player','interaction','hurtbox']],
            ['Proiettili e visione', ['projectile','vision']],
            ['Modifiche locali', ['draftMovement','draftProjectile','draftVision','draftGround']],
        ]) {
            const group = element('fieldset', undefined, 'layer-group'); group.append(element('legend', title));
            for (const key of keys) {
            const c = channels[key];
            const label = element('label', undefined, 'layer');
            const input = document.createElement('input'); input.type = 'checkbox'; input.checked = c.visible; input.id = 'layer-' + key;
            input.onchange = () => { c.visible = input.checked; state.collisionView = 'custom'; syncViewControls(); draw(); showSources(); remember(); };
            const swatch = element('span', undefined, 'swatch'); swatch.style.backgroundColor = color(key);
            const title = element('span', c.name); title.append(element('small', c.note));
            const count = element('span', '0', 'count'); count.id = 'count-' + key;
            label.append(input, swatch, title, count); group.append(label);
            }
            $('layers').append(group);
        }
    }
    function setCollisionView(name, persist = true) {
        if (!['movement','projectiles','vision'].includes(name)) name = 'movement';
        state.stroke = null;
        state.collisionView = name;
        const gridFree = !!bridge.registration(state.workspace?.plugins || [], 'Alpha_ABSZ_Ext_GridFreeMovement') && !!bridge.registration(state.workspace?.plugins || [], 'Alpha_ABSZ');
        for (const key of ['native','grid','body','yep','enhancer','projectile','vision','draftMovement','draftProjectile','draftVision','draftGround']) {
            channels[key].visible = name === 'movement' ? ['body','yep','enhancer','draftMovement','draftGround',gridFree ? 'grid' : 'native'].includes(key)
                : name === 'projectiles' ? ['projectile','draftProjectile'].includes(key) : ['vision','draftVision'].includes(key);
        }
        syncViewControls();
        if (state.scene) { showSources(); draw(); }
        if (persist) remember();
    }
    function syncViewControls() {
        for (const b of document.querySelectorAll('[data-view]')) { const active = b.dataset.view === state.collisionView; b.classList.toggle('active', active); b.setAttribute('aria-pressed', String(active)); }
        $('view-description').textContent = ({movement:'Terreno, corpi e forme locali',projectiles:'Ostacoli per i colpi e forme locali',vision:'Ostacoli alla vista dei nemici',custom:'Vista personalizzata · sorgenti in Diagnostica'})[state.collisionView] || '';
        for (const [id, key] of [['show-interactions','interaction'],['show-hurtboxes','hurtbox'],['show-player','player']]) $(id).checked = channels[key].visible;
        for (const [key, c] of Object.entries(channels)) if ($('layer-' + key)) $('layer-' + key).checked = c.visible;
    }
    function openInspector(name) {
        if (getComputedStyle(document.querySelector('.inspector')).display === 'none') {
            document.body.dataset.uiInspector = 'open';
            if (innerWidth < 960) document.body.dataset.uiNav = 'closed';
            document.body.dataset.uiLastPanel = 'inspector'; window.ZiapEditorUi?.syncPanels();
        }
        tab(name);
    }
    const toolNames = {inspect:'Seleziona / sposta',rect:'Rettangolo',circle:'Cerchio',brush:'Pennello a pixel'};
    function syncDrawingControls() {
        const tool = $('draft-tool').value, selected = ['movement','projectiles','vision'].filter(c => $('draft-' + c).checked);
        $('brush-setting').hidden = tool !== 'brush';
        const restoring = $('draft-operation').value === 'restore';
        for (const b of document.querySelectorAll('[data-preset]')) {
            const active = b.dataset.preset === 'solid' ? selected.length === 3 : selected.length === 1 && selected[0] === b.dataset.preset;
            b.classList.toggle('active', active); b.setAttribute('aria-pressed', String(active)); b.disabled = !editingAllowed();
        }
        $('status-tool').textContent = toolNames[tool]; $('tool-name').textContent = toolNames[tool];
        $('tool-hint').textContent = state.runtime ? 'Cattura del gioco · torna al progetto per modificare.' : tool === 'inspect' ? 'Clic: proprietà · trascina o Spazio: sposta la vista' : restoring ? 'Trascina per ripristinare il terreno ereditato.'
            : selected.length ? 'Nuova forma · blocca ' + selected.map(c => ({movement:'movimento',projectiles:'proiettili',vision:'visione'})[c]).join(', ') : 'Scegli almeno un comportamento nel pannello a sinistra.';
        $('draft-operation').querySelector('[value="replace"]').disabled = !selected.includes('movement');
        for (const id of ['draft-label','draft-movement','draft-projectiles','draft-vision']) $(id).disabled = !editingAllowed() || restoring;
        window.ZiapEditorUi?.syncTools();
    }
    function showLocalShapes() {
        const list = $('local-shapes'), items = currentVariant().shapes; list.replaceChildren();
        const records = draftRecords(), byId = new Map(), selectedDraft = records.find(r => r.id === state.selectedId)?.draftId;
        for (const r of records) if (!byId.has(r.draftId) || channels[r.channel].visible) byId.set(r.draftId, r);
        $('local-count').textContent = state.runtime ? '' : items.length;
        $('local-status').textContent = state.runtime ? 'Le forme della cattura sono consultabili in Diagnostica.' : state.editing?.published ? 'Versione pubblicata · ricarica il playtest per usarla.' : 'Bozza della mappa e del tileset attivo · da applicare nel gioco.';
        if (state.runtime || !items.length) { list.append(element('p', state.runtime ? 'Torna al progetto per modificare le forme locali.' : 'Nessuna forma locale. Scegli un comportamento e disegna sulla mappa.', 'hint')); return; }
        for (const item of items) {
            const r = byId.get(item.id);
            if (!r) continue;
            const b = element('button', undefined, 'local-shape' + (r.draftId === selectedDraft ? ' selected' : ''));
            b.dataset.localId = item.id; b.style.setProperty('--color', color(r.channel));
            b.append(element('strong', item.label || 'Collisione locale'), element('small', item.channels.map(c => ({movement:'Movimento',projectiles:'Proiettili',vision:'Visione'})[c]).join(' · ') + (item.condition ? ' · Condizionale' : '')));
            b.onclick = () => { openInspector('editing'); selectRecord(r.id); focusRecord(r); };
            list.append(b);
        }
    }
    function visibleRecord(r) { return channels[r.channel]?.visible && (r.active !== false || $('inactive').checked) && !(r.channel==='grid'&&r.groundCell&&groundCleared().has(`${r.groundCell.x},${r.groundCell.y}`)); }
    function showSources() {
        const q = $('source-search').value.trim().toLocaleLowerCase('it'); const all = sourceRecords();
        const filtered = all.filter(r => (r.active !== false || $('inactive').checked) && (!q || `${r.title} ${channels[r.channel]?.name} ${r.source?.file} ${r.owner?.eventId || ''}`.toLocaleLowerCase('it').includes(q)));
        $('source-count').textContent = `${filtered.length}/${all.length}`; $('source-list').replaceChildren();
        for (const r of filtered) {
            const b = element('button', undefined, 'source' + (r.id === state.selectedId ? ' selected' : '') + (r.active === false ? ' inactive' : ''));
            b.style.setProperty('--color', color(r.channel)); b.dataset.sourceId = r.id;
            b.append(element('span', r.title + (r.cells?.length ? ` · ${r.cells.length} celle` : ''), 'title'),
                element('span', channels[r.channel].name + ' · ' + (r.source?.kind === 'parameter' ? 'parametro ereditato' : r.source?.file || 'Sorgente'), 'origin'));
            b.onclick = () => { openInspector('editing'); selectRecord(r.id); focusRecord(r); }; $('source-list').append(b);
        }
        if (!filtered.length) $('source-list').append(element('p', 'Nessuna sorgente corrisponde ai filtri.', 'hint source-empty'));
        for (const key of Object.keys(channels)) {
            const count = all.filter(r => r.channel === key && r.active !== false).reduce((n, r) => n + (r.cells?.length || 1), 0);
            $('count-' + key).textContent = count; $('count-' + key).closest('.layer').classList.toggle('empty', !count);
        }
        showLocalShapes();
        if (state.selectedId) selectRecord(state.selectedId, false);
        else if (!state.selectedCell) { selectionSummary(); syncDraftProperties(); }
    }
    function property(parent, key, value) { const p = element('div', undefined, 'property'); p.append(element('span', key, 'key'), element('span', String(value), 'value')); parent.append(p); }
    function raw(parent, value) { const d = element('details'); d.append(element('summary', 'Dati sorgente'), element('pre', typeof value === 'string' ? value : JSON.stringify(value, null, 2))); parent.append(d); }
    function selectionSummary(record) {
        const p = $('selection-summary'); p.replaceChildren();
        p.append(element('h2', record?.title || 'Seleziona una collisione'));
        if (!record) { p.append(element('p', 'Clicca una forma sulla mappa o scegli una forma locale qui sotto. Per crearne una, usa il pannello a sinistra.', 'hint')); $('selection').replaceChildren(element('p', 'Seleziona una forma o una casella per consultarne l’origine.', 'hint')); return; }
        const local = record.draftId && currentVariant().shapes.find(s => s.id === record.draftId);
        p.append(element('p', local ? 'Blocca ' + local.channels.map(c => ({movement:'movimento',projectiles:'proiettili',vision:'visione'})[c]).join(', ') : channels[record.channel].name, 'selection-kind'));
        p.append(element('p', record.certainty === 'published' ? 'Pubblicata · ricarica il playtest per usarla.' : record.certainty === 'draft' ? 'Forma locale · modifica le proprietà qui sotto.' : record.certainty === 'runtime' ? 'Cattura del gioco · sola lettura.' : 'Ereditata dal progetto · consulta l’origine nei dettagli.', 'hint'));
        if (!channels[record.channel].visible) p.append(element('p', 'Questa forma è nascosta nella vista corrente.', 'hint'));
        if (record.channel === 'player' && !state.runtime) {
            const button = element('button', 'Modifica il corpo dell’attore');
            button.onclick = () => { openInspector('state'); $('actor-profile-panel').open = true; $('actor-profile-panel').scrollIntoView({block:'nearest'}); };
            p.append(button);
        }
    }
    function selectRecord(id, rememberSelection = true) {
        const r = sourceRecords().find(r => r.id === id); if (!r) { state.selectedId = null; selectionSummary(); syncDraftProperties(); $('selection').replaceChildren(element('p', 'Seleziona una forma o una casella.', 'hint')); return; }
        state.selectedId = id; state.selectedCell = null; const p = element('div', undefined, 'detail'); p.append(element('h3', r.title));
        selectionSummary(r);
        property(p, 'Canale', channels[r.channel].name); property(p, 'Origine', r.source?.file || 'Runtime');
        if (r.source?.pointer) property(p, 'Posizione nella sorgente', r.source.pointer);
        if (r.source?.plugin) property(p, 'Plugin', r.source.plugin);
        property(p, 'Stato', r.certainty === 'published' ? 'Configurazione pubblicata · ricaricare il playtest' : r.certainty === 'draft' ? 'Bozza locale · non attiva nel gioco' : r.certainty === 'runtime' ? 'Cattura del runtime completo' : r.active === null ? 'Condizione non risolta' : r.active === false ? 'Esclusa / non assegnata' : 'Configurazione ricostruita');
        if (r.reason) property(p, 'Regola', r.reason);
        if (r.owner?.eventId) {
            property(p, 'Evento / pagina', `#${r.owner.eventId} · pagina ${r.owner.pageIndex + 1}`);
            if (state.pins[r.owner.eventId] !== undefined) property(p, 'Scenario', 'Pagina scelta manualmente');
            const button = element('button', 'Ispeziona pagina evento'); button.onclick = () => { openInspector('state'); $('event').value = r.owner.eventId; $('event').closest('details').open = true; populatePages(); }; p.append(button);
        }
        if (r.shape) property(p, 'Geometria · pixel logici', r.shape.type === 'circle' ? `Cerchio · r ${r.shape.radius} · centro (${r.shape.x.toFixed(2)}, ${r.shape.y.toFixed(2)})` : `Rettangolo ${r.shape.width} × ${r.shape.height} · (${r.shape.x.toFixed(2)}, ${r.shape.y.toFixed(2)})`);
        if (r.cells) property(p, 'Occorrenze', `${r.cells.length} celle in questa mappa`);
        raw(p, r.source?.raw ?? r.config ?? r.source); $('selection').replaceChildren(p);
        if (r.draftId) { const edit = element('button', 'Modifica questa forma'); edit.onclick = () => { openInspector('editing'); syncDraftProperties(); }; p.prepend(edit); }
        syncDraftProperties();
        for (const b of $('source-list').children) b.classList.toggle('selected', b.dataset.sourceId === id);
        for (const b of $('local-shapes').children) b.classList.toggle('selected', b.dataset.localId === r.draftId);
        drawSelection(); if (rememberSelection) remember();
    }
    function inspectCell(x, y) {
        const info = state.scene.inspectCell(x, y); if (!info) return;
        state.selectedId = null; state.selectedCell = { x, y }; openInspector('editing'); syncDraftProperties();
        $('selection-summary').replaceChildren(element('h2', `Casella (${x}, ${y})`), element('p', `${info.gridBlocked ? 'Terreno ereditato bloccante' : 'Terreno ereditato percorribile'} · ${info.projectile ? 'divieto proiettili' : 'nessun divieto proiettili'} · ${info.vision ? 'divieto visione' : 'nessun divieto globale di visione'}`, 'selection-kind'), element('p', 'Consulta provenienza e dati originali per le regole dei tile e degli eventi. Le forme locali possono modificare il risultato.', 'hint'));
        const p = element('div', undefined, 'detail'); p.append(element('h3', `Casella (${x}, ${y})`));
        property(p, 'Pixel logici', `${x * state.scene.tw} … ${(x + 1) * state.scene.tw} / ${y * state.scene.th} … ${(y + 1) * state.scene.th}`);
        property(p, 'Regione / Terrain', `${regionPalette.label(info.region)} / Terrain ${info.terrain}`);regionPalette.inspect(info.region);
        property(p, 'Passabilità MZ · ↓ ← → ↑', info.decisions.map(d => d.pass ? 'Libero' : 'Bloccato').join(' · '));
        property(p, 'Terreno Grid Free', bridge.registration(state.workspace.plugins, 'Alpha_ABSZ_Ext_GridFreeMovement') ? info.gridBlocked ? 'Cella piena' : 'Libero' : 'Plugin non attivo');
        if (currentVariant().groundOverrides.some(c => c.x === x && c.y === y)) property(p, 'Bozza del terreno', groundCleared().has(`${x},${y}`) ? 'Terreno ereditato sospeso nell’anteprima; si applicano le forme locali' : 'Terreno ereditato conservato: cella riservata a evento/puzzle o divieto di regione/terrain');
        property(p, 'Proiettili / vista', `${info.projectile ? 'Blocco configurato' : 'Nessun divieto configurato'} / ${info.vision ? 'Blocco configurato' : 'Nessun divieto globale'}`);
        p.append(element('h3', 'Stack dei tile · dall’alto'));
        for (const layer of info.stack) {
            const d = element('div', undefined, 'tile-stack' + (layer.flag & 16 ? ' muted' : ''));
            d.textContent = `${layer.source === 'eventTile' ? 'Evento #' + layer.eventId + ', pagina ' + (layer.pageIndex + 1) : 'Strato ' + layer.layer} · tile ${layer.tileId}\nFlag ${layer.flag} (0x${layer.flag.toString(16)})${layer.flag & 16 ? ' · ★ non determina il passaggio' : ''}`;
            d.append(element('div', `data/Tilesets.json / ${layer.tilesetId ?? state.scene.tilesetId}/flags/${layer.localTileId ?? layer.tileId}`)); p.append(d);
        }
        for (const d of info.decisions) property(p, `Origine ${ { 1: '↓', 2: '←', 4: '→', 8: '↑' }[d.bit] }`, d.tileId === null ? d.source : `Tile ${d.tileId} · ${d.source === 'eventTile' ? 'evento #' + d.eventId : 'strato ' + d.layer}`);
        if (state.runtime) p.append(element('p', 'I dati dello stack appartengono alla configurazione locale. Le forme sovrapposte provengono dalla cattura.', 'hint'));
        const related = sourceRecords().filter(r => r.cells?.some(c => c.x === x && c.y === y) || bridge.contains(r.shape, (x + .5) * state.scene.tw, (y + .5) * state.scene.th));
        for (const r of related) { const b = element('button', r.title); b.style.margin = '3px'; b.onclick = () => selectRecord(r.id); p.append(b); }
        $('selection').replaceChildren(p); drawSelection(); remember();
    }
    function focusRecord(r) {
        const s = r.shape, c = r.cells?.[0];
        if (s) { state.camera.x = s.type === 'circle' ? s.x : s.x + s.width / 2; state.camera.y = s.type === 'circle' ? s.y : s.y + s.height / 2; }
        else if (c) { state.camera.x = (c.x + .5) * state.scene.tw; state.camera.y = (c.y + .5) * state.scene.th; }
        else if (r.owner) { state.camera.x = (r.owner.x + .5) * state.scene.tw; state.camera.y = (r.owner.y + .5) * state.scene.th; }
        draw(); remember();
    }
    function fitCamera() { return { x: state.scene.width * state.scene.tw / 2, y: state.scene.height * state.scene.th / 2,
        zoom: Math.min(4, Math.max(.04, Math.min(($('viewport').clientWidth - 36) / (state.scene.width * state.scene.tw), ($('viewport').clientHeight - 36) / (state.scene.height * state.scene.th)))) }; }
    function frame() { const z = state.camera.zoom; return { left: state.camera.x - app.screen.width / (2 * z), top: state.camera.y - app.screen.height / (2 * z), width: app.screen.width / z, height: app.screen.height / z }; }
    function drawShape(g, s) { if (s.type === 'circle') g.drawCircle(s.x, s.y, s.radius); else g.drawRect(s.x, s.y, s.width, s.height); }
    function draw() {
        window.ZiapEditorUi?.syncTools();
        if (!state.scene || !tilemap || !app) return;
        const scene = state.scene, z = state.camera.zoom, f = frame();
        tilemap.scale.set(z); tilemap.width = Math.ceil(f.width); tilemap.height = Math.ceil(f.height); tilemap.origin.x = f.left; tilemap.origin.y = f.top;
        overlay.scale.set(z); overlay.position.set(-f.left * z, -f.top * z); ink.clear();
        const minX = Math.max(0, Math.floor(f.left / scene.tw)), maxX = Math.min(scene.width - 1, Math.ceil((f.left + f.width) / scene.tw));
        const minY = Math.max(0, Math.floor(f.top / scene.th)), maxY = Math.min(scene.height - 1, Math.ceil((f.top + f.height) / scene.th));
        if (!state.runtime) {
            for (const key of ['grid', 'projectile', 'vision']) if (channels[key].visible) {
                ink.lineStyle(0); ink.beginFill(channels[key].color, key === 'grid' ? .26 : .3);
                const cleared = groundCleared();
                for (let y = minY; y <= maxY; y++) for (let x = minX; x <= maxX; x++) { const c = scene.cells[y * scene.width + x]; if (key === 'grid' ? c.gridBlocked && !cleared.has(`${x},${y}`) : c[key]) ink.drawRect(x * scene.tw, y * scene.th, scene.tw, scene.th); }
                ink.endFill();
            }
        }
        if (channels.native.visible) {
            ink.lineStyle(1.7 / z, channels.native.color, .9);
            for (let y = minY; y <= maxY; y++) for (let x = minX; x <= maxX; x++) {
                const c = scene.cells[y * scene.width + x], px = x * scene.tw, py = y * scene.th;
                for (const [bit, a, b, d, e] of [[1, 0, 1, 1, 1], [2, 0, 0, 0, 1], [4, 1, 0, 1, 1], [8, 0, 0, 1, 0]]) if (c.nativeMask & bit) { ink.moveTo(px + a * scene.tw, py + b * scene.th); ink.lineTo(px + d * scene.tw, py + e * scene.th); }
            }
        }
        for (const r of displayedRecords()) if (r.shape && visibleRecord(r)) {
            const s = r.shape, radius = s.radius || 0;
            if (s.x + (s.width || radius) < f.left || s.y + (s.height || radius) < f.top || s.x - radius > f.left + f.width || s.y - radius > f.top + f.height) continue;
            ink.lineStyle(1.5 / z, channels[r.channel].color, r.active === false ? .35 : 1); ink.beginFill(channels[r.channel].color, r.active === false ? .03 : r.channel === 'grid' ? .2 : .1); drawShape(ink, s); ink.endFill();
        }
        if ($('grid').checked) {
            ink.lineStyle(.7 / z, 0x96a6b8, .2);
            for (let x = minX; x <= maxX + 1; x++) { ink.moveTo(x * scene.tw, minY * scene.th); ink.lineTo(x * scene.tw, (maxY + 1) * scene.th); }
            for (let y = minY; y <= maxY + 1; y++) { ink.moveTo(minX * scene.tw, y * scene.th); ink.lineTo((maxX + 1) * scene.tw, y * scene.th); }
            if (z >= 8) { ink.lineStyle(.5 / z, 0x96a6b8, .13); for (let x = Math.max(0, Math.floor(f.left)); x < Math.min(scene.width * scene.tw, f.left + f.width); x++) { ink.moveTo(x, Math.max(0, f.top)); ink.lineTo(x, Math.min(scene.height * scene.th, f.top + f.height)); }
                for (let y = Math.max(0, Math.floor(f.top)); y < Math.min(scene.height * scene.th, f.top + f.height); y++) { ink.moveTo(Math.max(0, f.left), y); ink.lineTo(Math.min(scene.width * scene.tw, f.left + f.width), y); } }
        }
        ink.lineStyle(1 / z, 0xffffff, .65); ink.drawRect(0, 0, scene.width * scene.tw, scene.height * scene.th);
        if (!state.runtime && !state.editing?.error && channels.draftGround.visible) {
            ink.lineStyle(1 / z, channels.draftGround.color, .8);
            for (const c of currentVariant().groundOverrides) if (c.x >= minX && c.x <= maxX && c.y >= minY && c.y <= maxY) {
                const x = c.x * scene.tw, y = c.y * scene.th; ink.drawRect(x, y, scene.tw, scene.th); ink.moveTo(x, y + scene.th); ink.lineTo(x + scene.tw, y);
            }
        }
        if (state.stroke?.shapes) { ink.lineStyle(1.5 / z, 0xffffff); ink.beginFill(0x4fe6dc, .3); for (const s of state.stroke.shapes) drawShape(ink, s); ink.endFill(); }
        $('zoom').textContent = `${Math.round(z * 100)}%${z >= 8 ? ' · griglia pixel' : ''}`;
        drawSelection();
    }
    function drawSelection() {
        if (!selectionInk || !state.scene) return;
        selectionInk.clear(); selectionInk.lineStyle(2 / state.camera.zoom, 0xffffff, 1); selectionInk.beginFill(0xffffff, .07);
        const r = sourceRecords().find(r => r.id === state.selectedId);
        if (r?.shape) drawShape(selectionInk, r.shape);
        else if (r?.cells) for (const c of r.cells) selectionInk.drawRect(c.x * state.scene.tw, c.y * state.scene.th, state.scene.tw, state.scene.th);
        else if (state.selectedCell) selectionInk.drawRect(state.selectedCell.x * state.scene.tw, state.selectedCell.y * state.scene.th, state.scene.tw, state.scene.th);
        selectionInk.endFill();
    }
    function updateHeader() {
        const m = state.workspace.maps.find(m => m.id === state.mapId), scene = state.scene;
        $('map-title').textContent = `${String(state.mapId).padStart(3, '0')} · ${m?.name || 'Mappa'}`;
        $('map-meta').textContent = `${scene.width} × ${scene.height} tile · ${scene.tw} px · tileset #${scene.tilesetId} ${$dataTilesets[scene.tilesetId]?.name || ''}${state.map.scrollType ? ' · ciclica (un periodo)' : ''}`;
        $('mode').textContent = state.runtime ? 'Cattura dal gioco · sola lettura' : 'Anteprima del progetto';
        const verified = state.runtime?.sourceHashes?.[`data/Map${String(state.mapId).padStart(3, '0')}.json`] && state.runtime?.sourceHashes?.['js/plugins.js'];
        $('coverage').textContent = state.runtime ? `${state.runtime.capturedAt || 'Fotogramma'} · ${verified ? 'sorgenti verificate' : 'identità sorgenti non verificata'} · flag MZ locali di riferimento` : 'Pagine MZ risolte · eventi e script non eseguiti';
        $('clear-runtime').hidden = !state.runtime;
        syncEditing();
    }
    function showPlugins() {
        $('plugin-list').replaceChildren();
        for (const p of state.workspace.plugins) {
            const d = element('details', undefined, 'plugin' + (p.active ? '' : ' off'));
            d.append(element('summary', `${p.active ? p.exists ? '●' : '!' : '○'} ${p.order} · ${p.name}`));
            property(d, 'Stato', p.active ? p.exists ? 'Attivo' : 'Attivo · sorgente mancante' : 'Disattivato'); property(d, 'File', p.sourcePath);
            if (p.hash) property(d, 'SHA-256', p.hash); d.append(element('pre', JSON.stringify(p.parameters, null, 2))); $('plugin-list').append(d);
        }
    }
    function showDiagnostics() {
        $('diagnostics').replaceChildren();
        for (const text of [...state.workspace.diagnostics, ...state.rendererErrors, ...(state.scene?.diagnostics || []), 'Le forme AnimaX di attacco e i layer equipaggiamento non modificano automaticamente i collider. Il corpo grafico del giocatore mostra il frame base.']) $('diagnostics').append(element('div', text, 'diagnostic'));
    }
    function syncStateFields() {
        for (const [id, key] of [['actor', 'actorId'], ['tileset', 'tilesetId'], ['player-x', 'playerX'], ['player-y', 'playerY'], ['direction', 'direction'], ['skill', 'skillId']]) $(id).value = state.scenario[key] ?? '';
        $('tileset-origin').textContent = `La mappa dichiara il tileset #${state.map.tilesetId}. La scelta qui cambia solo lo scenario.`;
        $('scenario-summary').textContent = JSON.stringify({ switch: state.scenario.switches || {}, variabili: state.scenario.variables || {}, selfSwitch: state.scenario.selfSwitches || {}, pagineForzate: state.pins }, null, 2);
    }
    function populateEventSelector() {
        const previous = $('event').value; $('event').replaceChildren();
        for (const e of state.scene.events) option($('event'), e.id, `#${e.id} · ${e.name}${e.pageIndex >= 0 ? ' · pagina ' + (e.pageIndex + 1) : ' · nessuna pagina'}`);
        if (state.scene.events.some(e => e.id === +previous)) $('event').value = previous;
        populatePages();
    }
    function populatePages() {
        const e = state.scene?.events.find(e => e.id === +$('event').value); $('event-page').replaceChildren(); option($('event-page'), 'auto', 'Automatica · condizioni MZ');
        for (const p of e?.pages || []) option($('event-page'), p.index, `Pagina ${p.index + 1} · ${p.through ? 'Through' : 'Solida se applicabile'} · trigger ${p.trigger}`);
        $('event-page').value = state.pins[e?.id] ?? 'auto';
    }
    function tab(name) {
        if (name === 'plugins') name = 'sources';
        if (!['sources', 'editing', 'state'].includes(name)) name = 'editing';
        state.selectedTab = name;
        for (const n of ['sources', 'editing', 'state']) { $('tab-' + n).hidden = n !== name; document.querySelector(`[data-tab="${n}"]`).classList.toggle('selected', n === name); }
        remember();
    }
    let clearedCache;
    function groundCleared() {
        if (state.runtime || state.editing?.error || !state.scene) return new Set();
        const scene = state.scene, value = currentVariant();
        if (clearedCache?.scene === scene && clearedCache.value === value) return clearedCache.cells;
        const protectedCells = new Set(scene.records.filter(r => r.channel === 'grid' && r.id !== 'grid:passage').flatMap(r => (r.cells || []).map(c => `${c.x},${c.y}`)));
        for(const cell of authoring.protectedCells(state.map))protectedCells.add(cell);
        const cells = new Set(value.groundOverrides.filter(c => !protectedCells.has(`${c.x},${c.y}`) &&
            !scene.inspectCell(c.x, c.y)?.decisions.some(d => !d.pass && d.source === 'eventTile')).map(c => `${c.x},${c.y}`));
        clearedCache = { scene, value, cells }; return cells;
    }
    function editingAllowed() { return !!state.editing && !state.editing.error && !state.editing.saving && !state.editPending && !state.loading && !state.runtime; }
    function syncEditing() {
        const e = state.editing, enabled = editingAllowed();
        for(const button of $('actor-profile').querySelectorAll('button'))button.disabled=!enabled;
        for (const id of ['draft-tool', 'draft-operation', 'draft-snap', 'draft-brush']) $(id).disabled = !enabled;
        $('maps').disabled = !!state.editPending || !!e?.saving;
        for (const id of ['reload', 'tileset', 'actor', 'skill', 'place-player', 'import-runtime']) $(id).disabled = state.loading || state.editPending || !!e?.saving;
        $('draft-save').disabled = !e?.dirty || !!e.saving || state.editPending || state.loading;
        $('draft-publish').disabled = !enabled || !e?.runtimeInstalled || !!e.published;
        $('draft-publish').title = e?.runtimeInstalled ? 'Salva e applica tutte le varianti nel database del bridge' : 'Installa ZDP_FusionCollisions e riapri Collisioni';
        $('draft-undo').disabled = !enabled || !e?.canUndo; $('draft-redo').disabled = !enabled || !e?.canRedo;
        $('draft-status').textContent = e?.error || (state.runtime ? 'Cattura: editing sospeso' : e?.saving ? 'Salvataggio…' : state.editPending ? 'Registrazione…' : e?.published ? 'Versione pubblicata nel gioco · ricarica il playtest' : `${e?.dirty ? 'Modifiche da salvare' : 'Bozza locale'} · non ancora applicata`);
        $('draft-status').title = $('draft-status').textContent;
        $('draft-badge').textContent = e?.error ? 'Da verificare' : state.runtime ? 'Cattura' : e?.published ? 'Pubblicata' : e?.dirty ? 'Da salvare' : 'Bozza locale';
        $('draft-badge').dataset.state = e?.error ? 'blocked' : e?.published ? 'published' : e?.dirty ? 'dirty' : 'draft';
        $('editing-alert').hidden = !e?.error; $('editing-alert-text').textContent = e?.error || '';
        for (const field of $('draft-options').querySelectorAll('input,select')) field.disabled = !enabled;
        syncDrawingControls();
        $('draft-rule').textContent = $('draft-operation').value === 'replace' ? 'Sostituisce nell’anteprima il terreno Grid Free nelle intere celle toccate, poi aggiunge la forma disegnata a pixel. Restano eventi, regioni, terrain tag e bordi.' : $('draft-operation').value === 'restore' ? 'Ripristina l’eredità del terreno nelle celle toccate. Le forme locali restano: eliminale separatamente.' : 'Aggiunge forme alle collisioni ereditate.';
    }
    function refreshDraft() { clearedCache = null; syncEditing(); if (state.scene) { showSources(); syncDraftProperties(); syncActorProfile(); draw(); } }
    function syncActorProfile() {
        const panel=$('actor-profile'),id=state.scenario.actorId,actor=$dataActors[id];panel.replaceChildren();if(!actor)return;
        const stored=state.editing?.actors?.[id]?.body;
        const config=stored||bridge.actorBodyConfig(actor,state.workspace.plugins);
        panel.append(element('p',`#${id} · ${actor.name} · ${stored?'Profilo esplicito nella bozza':'Profilo ereditato'}`));
        const shape=element('select'),shapeLabel=element('label','Forma del corpo','field');option(shape,'c','Cerchio');option(shape,'b','Rettangolo');shape.value=config.type||'c';shapeLabel.append(shape);panel.append(shapeLabel);
        const inputs={};
        for(const [key,title,value] of [['dx','Offset X',config.dx??0],['dy','Offset Y',config.dy??12],['radius','Raggio',config.radius??10],['width','Larghezza',config.width??20],['height','Altezza',config.height??20]]){
            const label=element('label',title+' · px','field'),input=element('input');input.type='number';input.step='1';input.value=value;inputs[key]=input;label.append(input);panel.append(label);
        }
        const syncShape=()=>{inputs.radius.parentElement.hidden=shape.value!=='c';inputs.width.parentElement.hidden=inputs.height.parentElement.hidden=shape.value!=='b';};shape.onchange=syncShape;syncShape();
        shape.disabled=!editingAllowed();for(const input of Object.values(inputs))input.disabled=!editingAllowed();
        const apply=element('button','Assegna corpo'),reset=element('button','Usa profilo ereditato');apply.disabled=reset.disabled=!editingAllowed();
        apply.onclick=()=>{
            const body={type:shape.value};for(const key of ['dx','dy',...(body.type==='c'?['radius']:['width','height'])]){
                const n=Number(inputs[key].value);if(inputs[key].value===''||!Number.isSafeInteger(n)){notice('Inserisci pixel interi.');return;}body[key]=n;
            }
            state.editPending=true;syncEditing();post({type:'actorProfile',actorId:+id,profile:{body},revision:state.editing.revision});
        };
        reset.onclick=()=>{state.editPending=true;syncEditing();post({type:'actorProfile',actorId:+id,profile:null,revision:state.editing.revision});};
        panel.append(apply,document.createTextNode(' '),reset);
    }
    function submitVariant(value) {
        if (!editingAllowed()) return;
        if (JSON.stringify(value) === JSON.stringify(currentVariant())) return;
        const previousIds = new Set(currentVariant().shapes.map(s => s.id));
        state.nextSelection = value.shapes.find(s => !previousIds.has(s.id))?.id;
        state.editPending = true; notice(''); syncEditing();
        post({ type: 'edit', mapId: state.mapId, tilesetId: state.scene.tilesetId, tw: state.scene.tw, th: state.scene.th,
            revision: state.editing.revision, variant: value });
    }
    function draftSettings() { return { operation: $('draft-operation').value, label: $('draft-label').value.trim(),
        channels: ['movement', 'projectiles', 'vision'].filter(c => $('draft-' + c).checked), ...readRuleOptions($('draft-options')) }; }
    const groupNames={player:'Giocatore e seguaci',enemies:'Nemici',events:'Altri eventi',flying:'Volanti',vehicles:'Veicoli'};
    function ruleOptions(panel,item={}){
        panel.replaceChildren(element('p','Categorie del movimento · le altre regole native restano attive','hint'));
        for(const [key,title] of Object.entries(groupNames)){
            const label=element('label',undefined,'draft-channel'),input=element('input');input.type='checkbox';input.dataset.group=key;input.checked=!item.movementGroups||item.movementGroups.includes(key);label.append(input,document.createTextNode(title));panel.append(label);
        }
        const select=element('select');select.dataset.conditionSwitch='';option(select,'','Sempre attiva');
        for(const [id,title] of $dataSystem.switches.entries())if(id)option(select,id,`Switch #${id} · ${title||'Senza nome'}`);
        select.value=item.condition?.switchId||'';
        const value=element('select');value.dataset.conditionValue='';option(value,'true','Quando ON');option(value,'false','Quando OFF');value.value=String(item.condition?.value??true);
        panel.append(element('p','Attivazione','hint'),select,value);
    }
    function readRuleOptions(panel){
        const movementGroups=[...panel.querySelectorAll('[data-group]')].filter(e=>e.checked).map(e=>e.dataset.group);
        if(!movementGroups.length)throw Error('Seleziona almeno una categoria del movimento.');
        const id=+panel.querySelector('[data-condition-switch]').value;
        return {...(movementGroups.length===5?{}:{movementGroups}),...(id?{condition:{switchId:id,value:panel.querySelector('[data-condition-value]').value==='true'}}:{})};
    }
    function syncDraftProperties() {
        const record = draftRecords().find(r => r.id === state.selectedId), item = currentVariant().shapes.find(s => s.id === record?.draftId), panel = $('draft-properties');
        panel.hidden = !item;
        if (!item) { panel.replaceChildren(); return; }
        panel.replaceChildren();
        const geometry = element('div', undefined, 'geometry-fields');
        function field(name, value, type = 'number') { const label = element('label', name, 'field'), input = document.createElement('input'); input.type = type; input.value = value; if (type === 'number') { input.step = '1'; input.min = '0'; } else input.maxLength = 120; label.append(input); (type === 'number' ? geometry : panel).append(label); return input; }
        const name = field('Nome', item.label, 'text'), inputs = {};
        for (const key of ['x', 'y', ...(item.shape.type === 'circle' ? ['radius'] : ['width', 'height'])]) inputs[key] = field(({x:'X · pixel',y:'Y · pixel',radius:'Raggio · pixel',width:'Larghezza · pixel',height:'Altezza · pixel'})[key], item.shape[key]);
        panel.append(geometry, element('h3', 'Blocca'));
        const boxes = {};
        for (const [key, title] of [['movement', 'Movimento'], ['projectiles', 'Proiettili'], ['vision', 'Visione']]) {
            const label = element('label', undefined, 'draft-channel'), input = document.createElement('input'); input.type = 'checkbox'; input.checked = item.channels.includes(key); boxes[key] = input; label.append(input, document.createTextNode(title)); panel.append(label);
        }
        const advanced = element('details'); advanced.append(element('summary', 'Categorie e attivazione'));
        const rules=element('div');ruleOptions(rules,item);advanced.append(rules);panel.append(advanced);
        const apply = element('button', 'Applica proprietà'), remove = element('button', 'Elimina forma'); apply.disabled = remove.disabled = !editingAllowed();
        apply.onclick = () => {
            if (!editingAllowed()) return;
            const next = structuredClone(currentVariant()), edited = next.shapes.find(s => s.id === item.id);
            edited.label = name.value.trim() || 'Collisione locale'; edited.channels = Object.keys(boxes).filter(k => boxes[k].checked);
            try { delete edited.movementGroups; delete edited.condition;Object.assign(edited,readRuleOptions(rules)); }catch(e){notice(e.message);return;}
            if (!edited.channels.length) { notice('Seleziona almeno un canale.'); return; }
            for (const [key, input] of Object.entries(inputs)) { const n = Number(input.value); if (input.value === '' || !Number.isSafeInteger(n) || n < 0) { notice('La geometria richiede pixel interi positivi.'); return; } edited.shape[key] = n; }
            submitVariant(next);
        };
        remove.onclick = () => { const next = structuredClone(currentVariant()); next.shapes = next.shapes.filter(s => s.id !== item.id); submitVariant(next); };
        panel.append(apply, document.createTextNode(' '), remove);
    }
    function strokeShapes(stroke, point) {
        if (stroke.tool === 'brush') {
            if (stroke.points.length > 2048) throw Error('Tratto troppo lungo: disegna un nuovo tratto.');
            const last = stroke.points.at(-1); if (Math.hypot(last.x - point.x, last.y - point.y) >= .5) stroke.points.push(point);
            return authoring.brush(stroke.points, stroke.size, state.scene.width * state.scene.tw, state.scene.height * state.scene.th);
        }
        const g = authoring.geometry(stroke.start, point, stroke.tool, stroke.snap, state.scene.width * state.scene.tw, state.scene.height * state.scene.th);
        return g ? [g] : [];
    }
    function inside(p) { return p.x >= 0 && p.y >= 0 && p.x < state.scene.width * state.scene.tw && p.y < state.scene.height * state.scene.th; }
    $('draft-panel').onclick = () => openInspector('editing');
    $('open-recovery').onclick = () => { openInspector('sources'); $('recovery-panel').open = true; $('recovery-panel').scrollIntoView({block:'nearest'}); };
    function reviewSources(allMaps) {
        if (state.editPending || state.editing?.saving) return;
        state.editPending = true; state.reviewToken = null; $('commit-review').hidden = true; syncEditing();
        post({ type: 'reviewSources', allMaps, archiveInvalid: $('archive-invalid').checked });
    }
    $('review-map').onclick = () => reviewSources(false);
    $('review-all').onclick = () => reviewSources(true);
    $('commit-review').onclick = () => {
        if (!state.reviewToken || state.editPending || state.editing?.saving) return;
        state.editPending = true; syncEditing(); post({ type: 'viewState', state: exportViewState() });
        post({ type: 'revalidateSources', token: state.reviewToken });
    };
    $('export-draft').onclick = () => post({ type: 'exportDraft' });
    $('restore-draft').onclick = () => $('recovery-file').click();
    $('recovery-file').onchange = async () => {
        const file = $('recovery-file').files[0]; $('recovery-file').value = '';
        if (!file || state.editPending || state.editing?.saving) return;
        try {
            if (file.size > 16 * 1024 * 1024) throw Error('Bozza troppo grande.');
            const draft = JSON.parse(await file.text()); state.editPending = true; syncEditing(); post({ type: 'restoreDraft', draft });
        } catch (e) { notice(e.message); }
    };
    $('draft-tool').onchange = () => { state.stroke = null; state.placing = false; $('place-player').textContent = 'Posiziona sulla mappa'; syncDrawingControls(); draw(); remember(); };
    $('draft-operation').onchange = () => { state.stroke = null; syncEditing(); draw(); remember(); };
    for (const id of ['draft-movement','draft-projectiles','draft-vision','draft-snap','draft-brush','draft-label']) $(id).addEventListener('change', () => {
        state.stroke = null;
        if ($('draft-operation').value === 'replace' && !$('draft-movement').checked) $('draft-operation').value = 'add';
        syncEditing(); draw(); remember();
    });
    for (const b of document.querySelectorAll('[data-preset]')) b.onclick = () => {
        if (!editingAllowed()) return;
        for (const c of ['movement','projectiles','vision']) $('draft-' + c).checked = b.dataset.preset === 'solid' || b.dataset.preset === c;
        if ($('draft-operation').value === 'restore') $('draft-operation').value = 'add';
        if (b.dataset.preset !== 'solid' && b.dataset.preset !== 'movement' && $('draft-operation').value === 'replace') $('draft-operation').value = 'add';
        if ($('draft-tool').value === 'inspect') $('draft-tool').value = 'rect';
        state.stroke = null; state.placing = false;
        setCollisionView(b.dataset.preset === 'solid' ? 'movement' : b.dataset.preset, false);
        syncEditing(); draw(); remember();
    };
    $('draft-undo').onclick = () => { if (editingAllowed()) { state.editPending = true; syncEditing(); post({ type: 'undo' }); } };
    $('draft-redo').onclick = () => { if (editingAllowed()) { state.editPending = true; syncEditing(); post({ type: 'redo' }); } };
    $('draft-save').onclick = () => { if (!state.editPending && !state.editing?.saving) post({ type: 'save' }); };
    $('draft-publish').onclick = () => { if (editingAllowed()) { state.editPending = true; syncEditing(); post({ type: 'publish' }); } };
    document.addEventListener('keydown', e => {
        if (['INPUT', 'SELECT', 'TEXTAREA'].includes(e.target.tagName)) return;
        if ((e.ctrlKey || e.metaKey) && ['z', 'y', 's'].includes(e.key.toLowerCase())) {
            e.preventDefault(); const key = e.key.toLowerCase(); $(key === 's' ? 'draft-save' : key === 'y' || e.shiftKey ? 'draft-redo' : 'draft-undo').click();
        }
        if (e.key === 'Escape') { state.stroke = null; drag = null; $('draft-tool').value = 'inspect'; state.placing = false; syncDrawingControls(); draw(); remember(); }
        if (e.code === 'Space' && !e.ctrlKey && !e.metaKey && !e.altKey) { e.preventDefault(); state.space = true; $('viewport').classList.add('panning'); }
        if (e.ctrlKey || e.metaKey || e.altKey || state.stroke || e.repeat) return;
        const tool = ({h:'inspect',r:'rect',o:'circle',p:'brush'})[e.key.toLowerCase()];
        if (tool && editingAllowed()) { e.preventDefault(); $('draft-tool').value = tool; $('draft-tool').dispatchEvent(new Event('change')); }
        if (e.key === '0') { e.preventDefault(); $('fit').click(); }
    });
    document.addEventListener('keyup', e => { if (e.code === 'Space') { state.space = false; $('viewport').classList.remove('panning'); } });
    window.addEventListener('blur', () => { state.space = false; drag = null; state.stroke = null; $('viewport').classList.remove('panning'); draw(); });
    async function changeScenario(change) {
        if (state.loading || !state.scene || state.editPending || state.editing?.saving) return;
        if (state.runtime) { state.runtime = null; post({ type: 'runtimeState', state: null }); }
        const generation = state.requestId;
        setLoading(true, 'Risoluzione dello scenario…');
        try { change(); await rebuild(); if (generation !== state.requestId) return; setLoading(false); remember(); }
        catch (e) { if (generation !== state.requestId) return; setLoading(false); notice(e.message); }
    }
    function worldPoint(event) { const r = $('viewport').getBoundingClientRect(), f = frame(); return { x: f.left + (event.clientX - r.left) / state.camera.zoom, y: f.top + (event.clientY - r.top) / state.camera.zoom }; }
    function zoom(factor, point) {
        if (!state.scene) return;
        const before = point && worldPoint(point); state.camera.zoom = Math.max(.04, Math.min(24, state.camera.zoom * factor));
        if (before) { const after = worldPoint(point); state.camera.x += before.x - after.x; state.camera.y += before.y - after.y; } draw(); remember();
    }
    let drag = null;
    $('viewport').addEventListener('pointerdown', e => {
        if (!state.scene || state.loading || state.editPending || state.editing?.saving) return;
        if (e.button !== 0 && e.button !== 1) return;
        $('viewport').focus();
        if (e.button === 0 && !state.space && $('draft-tool').value !== 'inspect' && !state.placing && !state.runtime) {
            if (!editingAllowed()) return;
            const p = worldPoint(e); if (!inside(p)) return;
            let settings;try{settings=draftSettings();}catch(error){notice(error.message);return;}
            state.stroke = { tool: $('draft-tool').value, start: p, points: [p], settings,
                snap: $('draft-snap').value === 'tile' ? state.scene.tw : 1, size: Math.max(1, Math.min(64, Math.round(+$('draft-brush').value || 1))) };
            state.stroke.shapes = strokeShapes(state.stroke, p); $('viewport').setPointerCapture(e.pointerId); draw(); return;
        }
        drag = { x: e.clientX, y: e.clientY, cx: state.camera.x, cy: state.camera.y, moved: false, panOnly: state.space || e.button === 1 }; $('viewport').setPointerCapture(e.pointerId);
    });
    $('viewport').addEventListener('pointermove', e => {
        if (!state.scene) return;
        if (state.stroke) {
            try { state.stroke.shapes = strokeShapes(state.stroke, worldPoint(e)); draw(); }
            catch (error) { state.stroke = null; notice(error.message); draw(); }
        }
        if (drag && Math.hypot(e.clientX - drag.x, e.clientY - drag.y) > 4) drag.moved = true;
        if (drag?.moved) { state.camera.x = drag.cx - (e.clientX - drag.x) / state.camera.zoom; state.camera.y = drag.cy - (e.clientY - drag.y) / state.camera.zoom; draw(); }
        const p = worldPoint(e); $('coordinates').textContent = `Pixel (${Math.floor(p.x)}, ${Math.floor(p.y)}) · Casella (${Math.floor(p.x / state.scene.tw)}, ${Math.floor(p.y / state.scene.th)})`;
    });
    $('viewport').addEventListener('pointerup', e => {
        if (state.stroke) {
            const stroke = state.stroke; state.stroke = null;
            try { const shapes = strokeShapes(stroke, worldPoint(e)); if (shapes.length) submitVariant(authoring.apply(currentVariant(), shapes, stroke.settings, state.scene, () => crypto.randomUUID())); }
            catch (error) { notice(error.message); }
            draw(); return;
        }
        const previous = drag; drag = null; if (!previous || state.loading) return;
        if (previous.moved) { remember(); return; } if (e.button !== 0 || previous.panOnly) return;
        const p = worldPoint(e), x = Math.floor(p.x / state.scene.tw), y = Math.floor(p.y / state.scene.th);
        if (x < 0 || y < 0 || x >= state.scene.width || y >= state.scene.height) return;
        if (state.placing) { state.placing = false; $('place-player').textContent = 'Posiziona sulla mappa'; changeScenario(() => { state.scenario.playerX = p.x / state.scene.tw - .5; state.scenario.playerY = p.y / state.scene.th - 1; }); return; }
        const hits = displayedRecords().filter(r => r.shape && visibleRecord(r) && bridge.contains(r.shape, p.x, p.y));
        if (hits.length && !e.altKey) {
            const current = hits.findIndex(r => r.id === state.selectedId); const selected = hits[(current + 1) % hits.length]; openInspector('editing'); selectRecord(selected.id);
        } else inspectCell(x, y);
    });
    $('viewport').addEventListener('pointercancel', () => { drag = null; state.stroke = null; draw(); });
    $('viewport').addEventListener('wheel', e => { e.preventDefault(); if (!state.scene || state.stroke) return; if (e.shiftKey || e.altKey || Math.abs(e.deltaX) > Math.abs(e.deltaY)) { state.camera.x += (e.shiftKey ? e.deltaY : e.deltaX) / state.camera.zoom; if (e.altKey) state.camera.y += e.deltaY / state.camera.zoom; draw(); remember(); } else zoom(Math.exp(-e.deltaY * .0015), e); }, { passive: false });
    $('viewport').addEventListener('keydown', e => { if (!state.scene) return; if (e.key === 'Escape') { state.placing = false; $('place-player').textContent = 'Posiziona sulla mappa'; } if (e.key === 'Home') { state.camera = fitCamera(); draw(); remember(); e.preventDefault(); } });
    $('map-search').oninput = () => { if (state.workspace) showMaps(); remember(); };
    $('maps').onchange = () => loadMap(+$('maps').value); $('reload').onclick = () => state.mapId && loadMap(state.mapId);
    $('source-search').oninput = () => { showSources(); remember(); }; $('inactive').onchange = () => { showSources(); draw(); remember(); };
    $('grid').onchange = () => { draw(); remember(); }; $('fit').onclick = () => { if (state.scene) { state.camera = fitCamera(); draw(); remember(); } };
    $('zoom-in').onclick = () => zoom(1.5); $('zoom-out').onclick = () => zoom(1 / 1.5); $('one').onclick = () => { if (state.scene) { state.camera.zoom = 1; draw(); remember(); } };
    $('reset-layers').onclick = () => setCollisionView('movement');
    for (const b of document.querySelectorAll('[data-view]')) b.onclick = () => setCollisionView(b.dataset.view);
    for (const [id, key] of [['show-interactions','interaction'],['show-hurtboxes','hurtbox'],['show-player','player']]) $(id).onchange = () => { channels[key].visible = $(id).checked; syncViewControls(); showSources(); draw(); remember(); };
    for (const b of document.querySelectorAll('[data-tab]')) b.onclick = () => tab(b.dataset.tab);
    for (const [id, key] of [['actor', 'actorId'], ['tileset', 'tilesetId'], ['player-x', 'playerX'], ['player-y', 'playerY'], ['direction', 'direction'], ['skill', 'skillId']]) $(id).onchange = () => changeScenario(() => { const n = Number($(id).value); if (!Number.isFinite(n)) throw Error('Valore numerico non valido.'); state.scenario[key] = n; });
    $('place-player').onclick = () => { state.placing = !state.placing; $('place-player').textContent = state.placing ? 'Clicca sulla mappa · Esc annulla' : 'Posiziona sulla mappa'; };
    $('set-switch').onclick = () => changeScenario(() => { state.scenario.switches ||= {}; state.scenario.switches[$('switch-id').value] = $('switch-value').value === 'true'; });
    $('set-variable').onclick = () => changeScenario(() => { const n = Number($('variable-value').value); if (!Number.isFinite(n)) throw Error('Variabile non valida.'); state.scenario.variables ||= {}; state.scenario.variables[$('variable-id').value] = n; });
    $('event').onchange = populatePages;
    $('event-page').onchange = () => changeScenario(() => { const id = $('event').value; if ($('event-page').value === 'auto') delete state.pins[id]; else state.pins[id] = +$('event-page').value; });
    $('set-self').onclick = () => { if (!$('event').value) return; changeScenario(() => { state.scenario.selfSwitches ||= {}; state.scenario.selfSwitches[$('event').value + ':' + $('self-id').value] = $('self-value').value === 'true'; }); };
    $('import-runtime').onchange = async () => {
        const file = $('import-runtime').files[0]; if (!file || !state.scene) return;
        try { if (file.size > 16 * 1024 * 1024) throw Error('Cattura troppo grande (massimo 16 MiB).');
            const snapshot = bridge.validateSnapshot(JSON.parse(await file.text()), state.mapId, state.map,
                { [`data/Map${String(state.mapId).padStart(3, '0')}.json`]: state.sourceHash, 'js/plugins.js': state.workspace.registryHash });
            if (snapshot.tw !== state.scene.tw || snapshot.th !== state.scene.th) throw Error('Dimensione tile diversa dalla mappa corrente.');
            if (!$dataTilesets[snapshot.tilesetId]) throw Error('Il tileset della cattura non esiste nel progetto.');
            setLoading(true, 'Allineamento alla cattura…');
            state.scenario.tilesetId = snapshot.tilesetId;
            const player = snapshot.records.find(r => r.channel === 'player')?.owner;
            if (player && Number.isFinite(player.x) && Number.isFinite(player.y)) { state.scenario.playerX = player.x; state.scenario.playerY = player.y; if ($dataActors[player.actorId]) state.scenario.actorId = player.actorId; }
            await rebuild(); setLoading(false);
            state.runtime = snapshot; post({ type: 'runtimeState', state: snapshot }); state.selectedId = null; showSources(); updateHeader(); draw(); notice(''); }
        catch (e) { setLoading(false); notice(e.message); } finally { $('import-runtime').value = ''; }
    };
    $('clear-runtime').onclick = () => { state.runtime = null; state.selectedId = null; post({ type: 'runtimeState', state: null }); showSources(); updateHeader(); draw(); };
    function setPanelWidth(name, value) {
        if (!['nav','inspector'].includes(name) || !Number.isFinite(+value)) return;
        const width = Math.round(Math.max(name === 'nav' ? 220 : 280, Math.min(480, +value)));
        state.panelWidths ||= {}; state.panelWidths[name] = width;
        document.body.style.setProperty('--collision-' + name + '-width', width + 'px');
    }
    for (const [id, name, selector] of [['navigator-splitter','nav','.navigator'],['inspector-splitter','inspector','.inspector']]) {
        const splitter = $(id); let resizing = null;
        splitter.addEventListener('pointerdown', e => { if (e.button !== 0) return; e.preventDefault(); resizing = {x:e.clientX,width:document.querySelector(selector).getBoundingClientRect().width}; splitter.setPointerCapture(e.pointerId); });
        splitter.addEventListener('pointermove', e => { if (resizing) setPanelWidth(name, resizing.width + (e.clientX - resizing.x) * (name === 'nav' ? 1 : -1)); });
        splitter.addEventListener('pointerup', () => { if (resizing) { resizing = null; remember(); } });
        splitter.addEventListener('pointercancel', () => { resizing = null; remember(); });
        splitter.addEventListener('keydown', e => { if (!['ArrowLeft','ArrowRight','Home'].includes(e.key)) return; e.preventDefault(); const width = document.querySelector(selector).getBoundingClientRect().width; setPanelWidth(name, e.key === 'Home' ? name === 'nav' ? 274 : 320 : width + (e.key === 'ArrowRight' ? 16 : -16) * (name === 'nav' ? 1 : -1)); remember(); });
    }
    window.chrome?.webview?.addEventListener('message', e => receive(e.data));
    window.ZiapCollisionEditor = {mapNavigation,regionPalette, sharedContext, receive, state, exportViewState, loadMap, inspectCell, selectRecord, rebuild, channels, frame };
    post({ type: 'ready' });
})();
