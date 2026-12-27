/* The project's unmodified MZ classes and Community Lighting own all lighting calculations. */
(() => {
    "use strict";
    const root = window.ZIAP_PROJECT_ROOT || "https://project.ziap/";
    const state = { workspace: null, app: null, sprites: null, overlay: null, mapId: 0, selected: null,
        playing: true, frame: 0, clock: 1700000000000, seed: 39123, zoom: 1, fit: true, pins: new Map(), diagnostics: [], scenario: {}, comparison: null, hasMapDrawingData: true };
    const NativeDate = Date;
    const canvas = document.getElementById("stage");
    const viewport = document.getElementById("viewport");
    const navigation = window.ZiapLightingNavigation.create({ canvas, viewport, state, ready: () => !!state.sprites, render: () => tick(false) });
    const tiles = window.ZiapLightingTileRuntime.create({state,canvas,viewport,render:()=>tick(false)});
    let onChange = () => {}, onSelect = () => {}, onDrag = () => {};
    const url = path => new URL(path, root).href;
    async function json(path) { const response = await fetch(url(path), { cache: "no-store" }); if (!response.ok) throw new Error(`${path}: ${response.status}`); return response.json(); }
    async function script(path) {
        await new Promise((resolve, reject) => {
            const el = document.createElement("script"); el.src = url(path); el.onload = resolve; el.onerror = () => reject(new Error(`Script non disponibile: ${path}`)); document.head.appendChild(el);
        });
    }
    async function initialize(workspace) {
        if (state.workspace) return;
        state.workspace = workspace;
        await script("js/libs/pixi.js");
        for (const name of ["core", "managers", "objects", "scenes", "sprites", "windows"]) await script(`js/rmmz_${name}.js`);
        FHD.FusionMaps.installQueries();
        FHD.FusionMaps.installPreviewSprites();
        const names = ["Actors", "Classes", "Skills", "Items", "Weapons", "Armors", "Enemies", "Troops", "States", "Animations", "Tilesets", "CommonEvents", "System", "MapInfos"];
        const data = await Promise.all(names.map(name => json(`data/${name}.json`)));
        names.forEach((name, i) => { window[`$data${name}`] = data[i]; DataManager.onLoad(data[i]); });
        PluginManager.setParameters("Community_Lighting_MZ", workspace.parameters);
        const response = await fetch(url(`js/plugins/${workspace.pluginName}.js`), { cache: "no-store" });
        if (!response.ok) throw new Error("Community Lighting non disponibile.");
        const bytes = await response.arrayBuffer();
        const hash = Array.from(new Uint8Array(await crypto.subtle.digest("SHA-256", bytes)), x => x.toString(16).padStart(2, "0")).join("").toUpperCase();
        if (hash !== workspace.pluginHash) throw new Error("Il plugin è cambiato dopo l’apertura. Riapri Illuminazione.");
        const blob = URL.createObjectURL(new Blob([bytes], { type: "text/javascript" }));
        await new Promise((resolve, reject) => { const el = document.createElement("script"); el.src = blob; el.onload = resolve; el.onerror = reject; document.head.appendChild(el); });
        URL.revokeObjectURL(blob);
        tiles.install();
        // Spriteset_Base updates during construction, so install the clock before its first mask update.
        const createLightmask = Spriteset_Map.prototype.createLightmask;
        Spriteset_Map.prototype.createLightmask = function() { createLightmask.call(this); wrapLightmask(this._lightmask); };
        const advanced = $dataSystem.advanced || {};
        const width = advanced.screenWidth || 816, height = advanced.screenHeight || 624;
        state.app = new PIXI.Application({ view: canvas, width, height, antialias: false, resolution: 1, backgroundColor: 0x000000, autoStart: false });
        Graphics._width = width; Graphics._height = height; Graphics.boxWidth = advanced.uiAreaWidth || width; Graphics.boxHeight = advanced.uiAreaHeight || height;
        Graphics._app = state.app; Graphics.frameCount = 0;
        Utils.setEncryptionInfo(!!$dataSystem.hasEncryptedImages, !!$dataSystem.hasEncryptedAudio, $dataSystem.encryptionKey || "");
        const loadBitmap = ImageManager.loadBitmap;
        ImageManager.loadBitmap = function(folder, filename) { return loadBitmap.call(this, url(folder), filename); };
        const findPage = Game_Event.prototype.findProperPageIndex;
        Game_Event.prototype.findProperPageIndex = function() { return state.pins.has(this.eventId()) ? state.pins.get(this.eventId()).page : findPage.call(this); };
        const getTag = Game_Event.prototype.getCLTag;
        Game_Event.prototype.getCLTag = function() { const pin = state.pins.get(this.eventId()); return pin ? pin.tag : getTag.call(this); };
        new ResizeObserver(resize).observe(document.getElementById("viewport"));
        let previous = 0, accumulator = 0;
        function loop(timestamp) {
            accumulator += Math.min(100, previous ? timestamp - previous : 0); previous = timestamp;
            if (state.sprites && state.playing) {
                while (accumulator >= 1000 / 60) { tick(true); accumulator -= 1000 / 60; }
            } else accumulator = 0;
            if (state.app) state.app.renderer.render(state.app.stage);
            requestAnimationFrame(loop);
        }
        requestAnimationFrame(loop); resize();
    }
    // Il formato del progetto e quelli che il gioco assume sugli schermi più larghi o più alti.
    function frameFormats() {
        const advanced = $dataSystem.advanced || {};
        const width = advanced.screenWidth || 816, height = advanced.screenHeight || 624;
        return [{ id: "project", label: "Progetto", width, height },
            { id: "21x9", label: "21:9", width: Math.round(height * 64 / 27), height },
            { id: "24x10", label: "2,4:1", width: Math.round(height * 2.4), height },
            { id: "16x10", label: "16:10", width, height: Math.round(width * 10 / 16) }];
    }
    // La Lightmask prende la misura quando nasce: dopo un cambio la mappa va ricaricata.
    function setFrame(width, height) {
        if (width === Graphics.width && height === Graphics.height) return false;
        Graphics.boxWidth += width - Graphics.width; Graphics.boxHeight += height - Graphics.height;
        Graphics._width = width; Graphics._height = height;
        state.app.renderer.resize(width, height);
        return true;
    }
    function resize() {
        navigation.resize();
        if (state.overlay) drawOverlay();
    }
    function clearSprites() {
        if (!state.app) return;
        for (const child of state.app.stage.removeChildren()) child.destroy({ children: true, texture: false, baseTexture: false });
        state.sprites = null; state.overlay = null; state.comparison = null;
    }
    function applyScenario(scenario) {
        state.scenario = scenario || {};
        for (const [id, value] of Object.entries(scenario.switches || {})) $gameSwitches.setValue(+id, !!value);
        for (const [id, value] of Object.entries(scenario.variables || {})) $gameVariables.setValue(+id, value);
        for (const [key, value] of Object.entries(scenario.selfSwitches || {})) {
            const [event, letter] = key.split(","); $gameSelfSwitches.setValue([state.mapId, +event, letter], !!value);
        }
        window.ZiapMapContext?.applyActor(scenario.actorId);
        ConfigManager.cLighting = scenario.enabled !== false;
        $gamePlayer.locate(scenario.playerX || 0, scenario.playerY || 0); $gamePlayer.setDirection(scenario.direction || 2);
    }
    function setHour(hour) {
        $gameVariables.SetDaynightCycle(Math.floor(hour));
        $gameVariables.SetDaynightTimer(Math.round((hour % 1) * 60 * $gameVariables.GetDaynightSpeed()));
        Community.Lighting.saveTime(Math.floor(hour), Math.floor((hour % 1) * 60));
    }
    async function loadMap(mapId, map, scenario = {}, camera = null, options = {}) {
        if(options.hasMapDrawingData!==undefined)state.hasMapDrawingData=options.hasMapDrawingData;
        clearSprites(); state.mapId = mapId; state.frame = 0; state.clock = Math.max(state.clock, NativeDate.now()); state.renderOnly = true;
        state.diagnostics = []; state.pins.clear();state.managedEvents=[];
        $dataMap = structuredClone(map); DataManager.onLoad($dataMap);
        // The native host checks optional files: WebView2 rejects missing virtual-host files before returning an HTTP 404.
        // Keep this policy for scenario reloads too, while preserving validation errors for an existing database.
        if(state.hasMapDrawingData)await FHD.FusionMaps.loadProject(mapId,$dataMap,$dataTilesets,$dataSystem.tileSize||48,root);
        DataManager.createGameObjects(); $gameParty.setupStartingMembers(); $gamePlayer.refresh();
        applyScenario(scenario);
        $gameMap.setup(mapId);
        tiles.begin();state.tileEvents=$gameMap.events().filter(tiles.managed);
        state.managedEvents=$gameMap.events().filter(isManagedController);
        // Original interpreters resolve supported initialization branches. Unknown flow is reported, never guessed.
        initializeMapEvents();
        applyScenario(scenario); $gameMap.refresh();
        setHour(scenario.hour ?? (Number(state.workspace.parameters["Daynight Initial Hour"]) || 0));
        for (const [id, enabled] of Object.entries(scenario.lights || {})) command("activateById", { id, enabled: String(!!enabled) });
        if (scenario.runtime) importRuntime(scenario.runtime);
        if (!scenario.runtime || options.refreshManaged) updateManagedEvents(false);
        for(const event of state.tileEvents){if(scenario.runtime&&!options.tileChanges?.some(c=>+c.key.split(':')[0]===event.eventId()))tiles.prime(event);else event.updateParallel();}
        tiles.finish(!!scenario.runtime,options.tileChanges||[]);
        $gamePlayer.locate(scenario.runtime?.playerX ?? scenario.playerX ?? 0, scenario.runtime?.playerY ?? scenario.playerY ?? 0);
        if (camera) $gameMap.setDisplayPos(camera.x, camera.y);
        else $gamePlayer.center($gamePlayer.x, $gamePlayer.y);
        state.pan = { x: camera?.pan?.x || 0, y: camera?.pan?.y || 0 };
        state.sprites = new Spriteset_Map();
        SceneManager._scene = Object.assign(Object.create(Scene_Map.prototype), { _spriteset: state.sprites });
        state.app.stage.addChild(state.sprites);
        state.overlay = new PIXI.Graphics(); state.app.stage.addChild(state.overlay);
        if(scenario.runtime)tiles.warm(state.sprites._lightmask,scenario.runtime.tileGlowPhase);
        tick(!scenario.runtime);
        const started = performance.now();
        while (!ImageManager.isReady()) { if (performance.now() - started > 15000) throw new Error("Caricamento degli asset mappa scaduto."); await new Promise(resolve => setTimeout(resolve, 30)); }
        tick(false); resize(); onChange();
    }
    function initializeMapEvents() {
        const supported = new Set([0,108,408,111,112,113,115,117,118,119,121,122,123,125,126,127,128,129,214,223,230,411,412,413,657]);
        const presentation = new Set([211,212,213,216,217,221,222,224,225,231,232,233,234,235,236,241,242,243,244,245,246,249,250,251,261,281,282,283,284,322]);
        for (const event of $gameMap.events()) {
            if(state.managedEvents.includes(event)||state.tileEvents.includes(event))continue;
            const page = event.page();
            if (!page || ![3,4].includes(page.trigger)) continue;
            const interpreter = new Game_Interpreter(); interpreter.setup(page.list, event.eventId());
            let budget = 2000;
            function step(current) {
                if (current._childInterpreter) {
                    if (!step(current._childInterpreter)) return false;
                    if (current._childInterpreter.isRunning()) return true;
                    current._childInterpreter = null;
                }
                const c = current.currentCommand(); if (!c) { current.terminate(); return false; }
                if (presentation.has(c.code)) { current._index++; return true; }
                const plugin = c.code === 357 && c.parameters[0] === "Community_Lighting_MZ";
                const unsafeVariable = c.code === 122 && c.parameters[3] === 4;
                const unsafeCondition = c.code === 111 && c.parameters[0] === 12;
                if ((!supported.has(c.code) && !plugin) || unsafeVariable || unsafeCondition) {
                    state.diagnostics.push(`Evento ${event.eventId()}, pagina ${event._pageIndex + 1}: inizializzazione sospesa al comando ${c.code} (${current._index}). Usa lo stato di playtest per risolverlo.`);
                    current.terminate(); return false;
                }
                current._waitCount = 0; current._waitMode = "";
                current.executeCommand(); return current.isRunning();
            }
            while (interpreter.isRunning() && budget-- > 0 && step(interpreter)) { /* bounded, no story scripts */ }
            if (budget <= 0) state.diagnostics.push(`Evento ${event.eventId()}: inizializzazione ciclica. Usa il playtest.`);
        }
    }
    function isManagedController(event){
        const page=event.page(),list=page?.list;
        if(event.event().pages.length!==1||page?.trigger!==4||list?.[0]?.code!==108||!String(list[0].parameters[0]).startsWith("ZIAP_LIGHT_CONDITIONS_V1 "))return false;
        let metadata;try{metadata=JSON.parse(list[0].parameters[0].slice("ZIAP_LIGHT_CONDITIONS_V1 ".length));}catch{return false;}
        if(!/^ziap_\d+_\d+_[a-f0-9]{32}$/.test(metadata.lightId)||!Array.isArray(metadata.conditions)||metadata.conditions.length<1||metadata.conditions.length>8||list.length>60||event.getLightId()!==metadata.lightId)return false;
        // Only this bounded, read-only script expression is allowed. Other event scripts
        // still stop initialization and require an imported playtest state.
        const selfSwitch=new RegExp('^\\$gameSelfSwitches\\.value\\(\\['+state.mapId+',[1-9][0-9]*,"[A-D]"\\]\\) === (?:true|false)$');
        return list.every((c,index)=>{
            const p=c.parameters;if(!Array.isArray(p))return false;
            if(c.code===108)return index===0;
            if([0,411,412].includes(c.code))return p.length===0;
            if(c.code===230)return p.length===1&&p[0]===1;
            if(c.code===357)return p.length===4&&p[0]==="Community_Lighting_MZ"&&p[1]==="activateById"&&p[3]?.id===metadata.lightId&&["true","false"].includes(p[3]?.enabled);
            if(c.code!==111)return false;
            if(p[0]===0)return p.length===3&&Number.isInteger(p[1])&&p[1]>0&&[0,1].includes(p[2]);
            if(p[0]===1)return p.length===5&&Number.isInteger(p[1])&&p[1]>0&&p[2]===0&&Number.isInteger(p[3])&&[0,1,2,3,4,5].includes(p[4]);
            return p[0]===12&&p.length===2&&selfSwitch.test(p[1]);
        });
    }
    function updateManagedEvents(includeTiles=true){
        $gameMap.refreshIfNeeded();
        for(const event of state.managedEvents)if(!event._erased)event.updateParallel();
        if(includeTiles)for(const event of state.tileEvents||[])if(!event._erased)event.updateParallel();
    }
    function wrapLightmask(mask) {
        if (!mask) throw new Error("La versione del plugin non ha creato la Lightmask attesa.");
        const update = mask.update;
        mask.update = function() {
            const random = Math.random; let seed = (state.seed + state.frame) >>> 0;
            Math.random = () => { seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0; return seed / 4294967296; };
            const clock = state.tileReplayClock ?? (state.renderOnly ? (state.lastLightClock || 0) : state.clock);
            window.Date = class extends NativeDate { constructor(...args) { super(...(args.length ? args : [clock])); } static now() { return clock; } };
            const cycle = Game_Event.prototype.incrementLightCycle;
            if (state.renderOnly) Game_Event.prototype.incrementLightCycle = function() {};
            const speed = $gameVariables.GetRadiusSpeed;
            if (state.renderOnly) $gameVariables.GetRadiusSpeed = () => 0;
            const fill = mask._maskBitmap.FillRect;let filled=false;
            mask._maskBitmap.FillRect = function(x,y,w,h,color){filled=true;state.effectiveAmbient=color;return fill.call(this,x,y,w,h,color);};
            try { const result=update.call(this);tiles.noteFrame(clock,filled);return result; } finally { Math.random = random; window.Date = NativeDate; Game_Event.prototype.incrementLightCycle = cycle;delete $gameVariables.GetRadiusSpeed;if(speed!==Game_Variables.prototype.GetRadiusSpeed)$gameVariables.GetRadiusSpeed=speed;mask._maskBitmap.FillRect=fill;state.lastLightClock=clock; }
        };
    }
    function tick(advance) {
        if (!state.sprites) return;
        if (advance) {
            state.frame++; state.clock += 1000 / 60; Graphics.frameCount++;
            updateManagedEvents();
            $gameMap.updateParallax();
            for (const event of $gameMap.events()) event.updateAnimation();
            $gamePlayer.updateAnimation(); $gameScreen.update();
        }
        state.renderOnly = !advance;
        state.sprites.update();
        drawOverlay();
        if (state.frame % 30 === 0 || !advance) onChange();
    }
    function parse(tag) {
        const event = Object.create(Game_Event.prototype);
        event._pageIndex = 0; event.getCLTag = () => tag;
        event.initLightData(); return event;
    }
    function position(event) {
        let y = event.screenY() - 24;
        if (state.workspace.parameters["Shift lights with events"] !== "true") y += event.shiftY();
        return { x: event.screenX() + event.getLightXOffset() * $gameMap.tileWidth(), y: y + event.getLightYOffset() * $gameMap.tileHeight() };
    }
    function isEnabled(event) {
        if (!event.page() || event._erased || !event.getLightEnabled()) return false;
        const id = event.getLightId();
        if (id) {
            const index = $gameVariables.GetLightArrayId().findIndex(value => value == id);
            if (index < 0 || !$gameVariables.GetLightArrayState()[index]) return false;
        }
        const kill = state.workspace.parameters["Kill Switch"];
        return !(["A","B","C","D"].includes(kill) && $gameSelfSwitches.value([state.mapId, event.eventId(), kill]));
    }
    function drawOverlay() {
        const g = state.overlay; if (!g) return; g.clear();
        const tw = $gameMap.tileWidth(), th = $gameMap.tileHeight();
        const left = $gameMap.isLoopHorizontal() ? 0 : Math.max(0, -$gameMap.displayX() * tw);
        const top = $gameMap.isLoopVertical() ? 0 : Math.max(0, -$gameMap.displayY() * th);
        const right = $gameMap.isLoopHorizontal() ? Graphics.width : Math.min(Graphics.width, ($gameMap.width() - $gameMap.displayX()) * tw);
        const bottom = $gameMap.isLoopVertical() ? Graphics.height : Math.min(Graphics.height, ($gameMap.height() - $gameMap.displayY()) * th);
        if (document.getElementById("map-bounds").checked) {
            g.beginFill(0x04060b, .6);
            g.drawRect(0, 0, Graphics.width, top); g.drawRect(0, bottom, Graphics.width, Graphics.height - bottom);
            g.drawRect(0, top, left, bottom - top); g.drawRect(right, top, Graphics.width - right, bottom - top); g.endFill();
            g.lineStyle(2 / navigation.scale(), 0xe7bf76, .9);
            if (!$gameMap.isLoopHorizontal()) {
                if ($gameMap.displayX() <= 0) { g.moveTo(left, top); g.lineTo(left, bottom); }
                if (($gameMap.width() - $gameMap.displayX()) * tw <= Graphics.width) { g.moveTo(right, top); g.lineTo(right, bottom); }
            }
            if (!$gameMap.isLoopVertical()) {
                if ($gameMap.displayY() <= 0) { g.moveTo(left, top); g.lineTo(right, top); }
                if (($gameMap.height() - $gameMap.displayY()) * th <= Graphics.height) { g.moveTo(left, bottom); g.lineTo(right, bottom); }
            }
        }
        if (document.getElementById("grid").checked) {
            const w = tw, h = th;
            g.lineStyle(1, 0xffffff, 0.15);
            for (let x = -($gameMap.displayX() * w) % w; x < right; x += w) if(x >= left) { g.moveTo(x, top); g.lineTo(x, bottom); }
            for (let y = -($gameMap.displayY() * h) % h; y < bottom; y += h) if(y >= top) { g.moveTo(left, y); g.lineTo(right, y); }
        }
        if (state.renderOnly || state.frame % 15 === 0) navigation.update();
        tiles.draw(g,navigation.scale());
        const markers = document.getElementById("markers").checked;
        for (const event of $gameMap.events()) {
            if (!["light","fire","flashlight"].includes(event.getLightType())) continue;
            if(tiles.managed(event))continue;
            const p = position(event), selected = !state.tileTool&&state.selected?.eventId === event.eventId();
            if (!markers && !selected) continue;
            const color = selected ? 0xffd585 : isEnabled(event) ? 0x89e0c1 : 0x8b93a1;
            g.lineStyle(2, color, 0.9); g.beginFill(0x111822, 0.8); g.drawCircle(p.x,p.y,selected ? 7 : 4); g.endFill();
            if (selected && event.getLightType() !== "flashlight") {
                const radius = event.getLightRadius(); g.lineStyle(1, color, 0.8); g.drawCircle(p.x,p.y,radius);
                g.beginFill(color); g.drawCircle(p.x+radius,p.y,5); g.endFill();
            }
        }
    }
    function command(name, args) { PluginManager.callCommand(new Game_Interpreter(), "Community_Lighting_MZ", name, args); }
    function updateTag(key, tag) {
        const [ei, kind, pi] = key.split(":"); const ev = $dataMap.events[+ei];
        const wrapped = state.workspace.parameters["Note Tag Key"] ? `<${state.workspace.parameters["Note Tag Key"]}: ${tag}>` : tag;
        const regex = new RegExp("<" + state.workspace.parameters["Note Tag Key"].replace(/[.*+?^${}()|[\]\\]/g,"\\$&") + ":[ ]*([^>]+)>","i");
        const replace = text => state.workspace.parameters["Note Tag Key"] ? text.replace(regex, () => wrapped) : tag;
        if (kind === "note") ev.note = replace(ev.note);
        else {
            const list = ev.pages[+pi].list; let count = 1;
            while (list[count]?.code === 408) count++;
            const lines = replace(list.slice(0,count).map(c=>c.parameters[0]).join("\n")).split("\n");
            list.splice(0,count,...lines.map((line,i)=>({code:i?408:108,indent:0,parameters:[line]})));
        }
        const event = $gameMap.event(ev.id);
        if (state.pins.has(ev.id)) state.pins.get(ev.id).tag = tag;
        event.resetLightData();if(event.getLightCycle())event.incrementLightCycle();Community.Lighting.ReloadMapEvents(); tick(false);
    }
    function select(source, pin = false) {
        const previous=new Map($gameMap.events().map(event=>[event.eventId(),event.getCLTag()]));
        state.selected = source; state.pins.clear();
        if (source && pin) {
            const event = $gameMap.event(source.eventId);
            state.pins.set(source.eventId, { page: source.pageIndex ?? event._pageIndex, tag: source.tag });
        }
        $gameMap.refresh(); for (const event of $gameMap.events()) if(previous.get(event.eventId())!==event.getCLTag()){event.resetLightData();if(event.getLightCycle())event.incrementLightCycle();}
        Community.Lighting.ReloadMapEvents(); drawOverlay(); onChange();
    }
    function focus(source) {
        const event = $gameMap.event(source.eventId); if (!event) return;
        const point = position(event);
        navigation.moveTo($gameMap.displayX() * $gameMap.tileWidth() + point.x, $gameMap.displayY() * $gameMap.tileHeight() + point.y);
    }
    function snapshot() {
        const lightVariables = Object.fromEntries(Object.entries($gameVariables).filter(([key])=> key.startsWith("_Community") || key === "_Player_Light_Radius"));
        return { schemaVersion: 1, mapId: state.mapId, variables: structuredClone($gameVariables._data), switches: structuredClone($gameSwitches._data),
            selfSwitches: structuredClone($gameSelfSwitches._data), lightVariables: structuredClone(lightVariables), tone: [...$gameScreen.tone()],
            playerX:$gamePlayer.x, playerY:$gamePlayer.y, direction:$gamePlayer.direction(), displayX:$gameMap.displayX(), displayY:$gameMap.displayY(),
            frame:state.frame, clock:state.clock, seed:state.seed, lightingEnabled:ConfigManager.cLighting, pins:[...state.pins],effectiveAmbient:state.effectiveAmbient,tileGlowPhase:tiles.phase(),
            events:$gameMap.events().map(event=>Object.fromEntries(["_eventId","_pageIndex","_realX","_realY","_x","_y","_pattern","_animationCount","_direction","_erased","_clCycleIndex","_clCycleTimer","_clColor"].map(key=>[key,event[key]]))) };
    }
    function importRuntime(snapshot) {
        if (snapshot.schemaVersion !== 1 || snapshot.mapId !== state.mapId) throw new Error("Lo stato di playtest appartiene a un’altra mappa o versione.");
        $gameVariables._data = structuredClone(snapshot.variables || []); $gameSwitches._data = structuredClone(snapshot.switches || []);
        $gameSelfSwitches._data = structuredClone(snapshot.selfSwitches || {});
        for (const [key,value] of Object.entries(snapshot.lightVariables || {})) if (key.startsWith("_Community") || key === "_Player_Light_Radius") $gameVariables[key] = structuredClone(value);
        $gameVariables.SetOldMapId(0); ConfigManager.cLighting = snapshot.lightingEnabled !== false;
        $gameScreen.startTint(snapshot.tone || [0,0,0,0], 0);
        if(!Community.Lighting.daynightset && snapshot.effectiveAmbient){$gameVariables.SetTint(snapshot.effectiveAmbient);$gameVariables.SetTintTarget(snapshot.effectiveAmbient);}
        $gamePlayer.locate(snapshot.playerX || 0,snapshot.playerY || 0); $gamePlayer.setDirection(snapshot.direction || 2);
        $gameMap.setDisplayPos(snapshot.displayX || 0,snapshot.displayY || 0);
        state.frame = snapshot.frame || 0; state.clock = snapshot.clock || 1700000000000; state.seed = snapshot.seed || 39123;
        state.pins = new Map(snapshot.pins || []); $gameMap.refresh(); Community.Lighting.ReloadMapEvents();
        for (const data of snapshot.events || []) {
            const event=$gameMap.event(data._eventId);
            if(event){
                // Prime the original parser before restoring its cycle cache; a lazy first read would reset it.
                event.initLightData();
                for(const [key,value]of Object.entries(data))if(key!=="_eventId"&&key!=="_pageIndex")event[key]=value;
            }
        }
        Community.Lighting.ReloadMapEvents();
        state.diagnostics=[];
    }
    function capture() {
        state.overlay.visible = false;
        if (state.comparison) state.comparison.visible = false;
        state.app.renderer.render(state.app.stage);
        const image = canvas.toDataURL("image/png");
        state.overlay.visible = true; if(state.comparison) state.comparison.visible = true;
        state.app.renderer.render(state.app.stage); return image;
    }
    async function compare(file) {
        const bitmap = await createImageBitmap(file);
        if (bitmap.width !== Graphics.width || bitmap.height !== Graphics.height) throw new Error(`Il PNG deve misurare ${Graphics.width} × ${Graphics.height}, senza bordi della finestra.`);
        state.playing = false;
        const own = new Image(); own.src = capture(); await own.decode();
        const temp = document.createElement("canvas"); temp.width = bitmap.width; temp.height = bitmap.height; const ctx = temp.getContext("2d");
        ctx.drawImage(own,0,0); const a = ctx.getImageData(0,0,temp.width,temp.height); ctx.clearRect(0,0,temp.width,temp.height); ctx.drawImage(bitmap,0,0);
        const b = ctx.getImageData(0,0,temp.width,temp.height); let changed=0, error=0;
        for(let i=0;i<a.data.length;i+=4){ const delta=Math.max(...[0,1,2].map(k=>Math.abs(a.data[i+k]-b.data[i+k]))); if(delta>2)changed++; error+=delta; b.data[i]=delta?255:0; b.data[i+1]=delta?60:0; b.data[i+2]=delta?100:0; b.data[i+3]=delta>2?180:0; }
        ctx.putImageData(b,0,0); clearComparison(); state.comparison = new PIXI.Sprite(PIXI.Texture.from(temp)); state.app.stage.addChild(state.comparison);
        return { changed, percent:changed/(bitmap.width*bitmap.height)*100, mean:error/(bitmap.width*bitmap.height) };
    }
    function clearComparison(){ if(state.comparison){ state.comparison.destroy({texture:true,baseTexture:true}); state.comparison=null; } }
    let drag = null, spaceHeld = false;
    const pointer = navigation.pointer;
    viewport.addEventListener("pointerdown", event => {
        if(!state.sprites || drag || ![0,1].includes(event.button) || event.target.closest("#map-overview")) return;
        event.preventDefault(); const p=pointer(event), panOnly=event.button===1||spaceHeld; let mode="camera";
        if(state.placing&&!panOnly){
            const x=Math.floor($gameMap.displayX()+p.x/$gameMap.tileWidth()), y=Math.floor($gameMap.displayY()+p.y/$gameMap.tileHeight());
            if(p.x<0||p.y<0||p.x>=Graphics.width||p.y>=Graphics.height||(!$gameMap.isLoopHorizontal()&&(x<0||x>=$gameMap.width()))||(!$gameMap.isLoopVertical()&&(y<0||y>=$gameMap.height())))return;
            state.placing=false;onDrag({placeX:$gameMap.roundX(x),placeY:$gameMap.roundY(y)});return;
        }
        if(!panOnly&&tiles.pointerDown(event))return;
        const selected=state.selected && $gameMap.event(state.selected.eventId), pos=selected && position(selected);
        const scale=navigation.scale();
        if(!panOnly&&selected && pos && Math.hypot(p.x-pos.x,p.y-pos.y)<14/scale)mode="offset";
        else if(!panOnly&&selected && selected.getLightType()!=="flashlight" && Math.abs(Math.hypot(p.x-pos.x,p.y-pos.y)-selected.getLightRadius())<12/scale)mode="radius";
        else if(!panOnly) {
            const event=$gameMap.events().filter(e=>["light","fire","flashlight"].includes(e.getLightType())).find(e=>{const q=position(e);return Math.hypot(q.x-p.x,q.y-p.y)<16/scale;});
            if(event)onSelect(event.eventId());
        }
        drag={mode,start:p,pos,center:navigation.center(),clientX:event.clientX,clientY:event.clientY,scale,pointerId:event.pointerId,x:selected?.getLightXOffset(),y:selected?.getLightYOffset(),gesture:crypto.randomUUID(),moved:false};
        viewport.setPointerCapture(event.pointerId); viewport.classList.add("dragging");
    });
    viewport.addEventListener("pointermove", event=>{
        if(tiles.pointerMove(event))return;
        if(!drag||drag.pointerId!==event.pointerId)return;
        const p=pointer(event),dx=p.x-drag.start.x,dy=p.y-drag.start.y;
        const cssDx=event.clientX-drag.clientX,cssDy=event.clientY-drag.clientY;
        if(Math.hypot(cssDx,cssDy)<2&&!drag.moved)return;drag.moved=true;
        if(drag.mode==="camera")navigation.moveTo(drag.center.x-cssDx/drag.scale,drag.center.y-cssDy/drag.scale);
        else if(drag.mode==="offset")onDrag({x:Math.round((drag.x+dx/$gameMap.tileWidth())*100)/100,y:Math.round((drag.y+dy/$gameMap.tileHeight())*100)/100},drag.gesture);
        else onDrag({radius:Math.max(0,Math.round(Math.hypot(p.x-drag.pos.x,p.y-drag.pos.y)))},drag.gesture);
    });
    function stop(event){if(drag?.pointerId!==event.pointerId)return;drag=null;viewport.classList.remove("dragging");if(viewport.hasPointerCapture(event.pointerId))viewport.releasePointerCapture(event.pointerId);}
    viewport.addEventListener("pointerup",stop);viewport.addEventListener("pointercancel",stop);viewport.addEventListener("lostpointercapture",stop);
    viewport.addEventListener("pointerup",event=>tiles.pointerUp(event));viewport.addEventListener("pointercancel",event=>tiles.pointerUp(event,true));
    viewport.addEventListener("auxclick",event=>{if(event.button===1)event.preventDefault();});
    document.addEventListener("keydown",event=>{if(event.code==="Space"&&!event.target.closest("input,textarea,select,button")){spaceHeld=true;viewport.classList.add("pan-ready");event.preventDefault();}});
    document.addEventListener("keyup",event=>{if(event.code==="Space"){spaceHeld=false;viewport.classList.remove("pan-ready");}});
    window.addEventListener("blur",()=>{spaceHeld=false;viewport.classList.remove("pan-ready");if(drag)stop({pointerId:drag.pointerId});});
    window.ZiapLightingRuntime = { state, initialize, loadMap, parse, updateTag, select, focus, command, tick, snapshot, capture, compare, clearComparison, setHour, resize, frameFormats, setFrame, position, isEnabled,
        captureMask(){return state.sprites._lightmask._maskBitmap.canvas.toDataURL("image/png");},
        setCallbacks(callbacks){onChange=callbacks.change;onSelect=callbacks.select;onDrag=callbacks.drag;}, json,
        zoom:navigation.zoom,navigation,tiles,
        getCommonEvents(){return window.$dataCommonEvents || [];},
        refresh(){Community.Lighting.ReloadMapEvents();tick(false);} };
})();
