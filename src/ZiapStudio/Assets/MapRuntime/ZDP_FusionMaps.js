/*:
 * @target MZ
 * @plugindesc [ZIAP 0.1.2] Mappe con materiali da più tileset.
 * @author ZIAP Studio
 * @orderAfter Community_Lighting_MZ
 * @orderAfter Alpha_ABSZ_Ext_GridFreeMovement
 * @help
 * Dati: data/fusion/maps.json, schema fusion.maps/v1.
 * Installare dopo gli altri plugin mappa. Le mappe non registrate restano native.
 * Gli eventi e i file MapNNN.json non vengono modificati dal runtime.
 * La pubblicazione genera anche ZDP_FusionMapAssets con gli asset da conservare.
 */
(function(root, factory) {
    'use strict';
    const api = factory(root);
    root.FHD = root.FHD || {}; root.FHD.FusionMaps = api;
    if (typeof module === 'object' && module.exports) module.exports = api;
    if (root.PluginManager?._scripts?.some(n => /(?:^|\/)ZDP_FusionMaps$/i.test(n))) api.installRuntime();
})(globalThis, root => {
    'use strict';
    const SCHEMA = 'fusion.maps/v1', VERSION = '0.1.2', STRIDE = 8192;
    const plans = new WeakMap();
    let queriesInstalled = false, spritesInstalled = false, runtimeInstalled = false, FusionTilemap;
    const fail = message => { throw Error('Fusion Mappe: ' + message); };
    const integer = (n, min, max) => Number.isSafeInteger(n) && n >= min && n <= max;
    const localId = id => id % STRIDE;
    const sourceIndex = id => Math.floor(id / STRIDE);
    function tileSlot(id) {
        if (id > 0 && id < 1024) return 5 + Math.floor(id / 256);
        if (id >= 1536 && id < 1664) return 4;
        if (id >= 2048 && id < 2816) return 0;
        if (id >= 2816 && id < 4352) return 1;
        if (id >= 4352 && id < 5888) return 2;
        if (id >= 5888 && id < 8192) return 3;
        return -1;
    }
    function validate(database) {
        if (!database || database.schema !== SCHEMA || !database.maps || Array.isArray(database.maps) || typeof database.maps !== 'object') fail('schema non supportato.');
        if (Object.keys(database.maps).length > 1000) fail('troppe mappe.');
        for (const [id, m] of Object.entries(database.maps)) {
            if (!/^[1-9]\d{0,3}$/.test(id) || !m || !integer(m.width,1,256) || !integer(m.height,1,256) ||
                m.tileSize !== 48 || !integer(m.baseTilesetId,1,9999) || !/^[a-f0-9]{64}$/i.test(m.geometryHash || '') ||
                !Array.isArray(m.cells) || m.cells.length > m.width*m.height*4) fail('identità mappa non valida: ' + id);
            const cells = new Set(), sources = new Set([m.baseTilesetId]);
            for (const c of m.cells) {
                if (!Array.isArray(c) || c.length !== 5 || !integer(c[0],0,m.width-1) || !integer(c[1],0,m.height-1) ||
                    !integer(c[2],0,3) || !integer(c[3],1,9999) || !integer(c[4],0,8191) || (c[4] !== 0 && tileSlot(c[4]) < 0)) fail('cella non valida in Map' + id);
                const key = (c[2]*m.height+c[1])*m.width+c[0];
                if (cells.has(key)) fail('cella duplicata in Map' + id);
                cells.add(key); if(c[4])sources.add(c[3]);
            }
            if (sources.size > 64) fail('massimo 64 tileset per mappa nella tranche tecnica.');
            if(!m.sourceHashes||Array.isArray(m.sourceHashes)||Object.keys(m.sourceHashes).length!==sources.size||
                [...sources].some(id=>!/^[a-f0-9]{64}$/i.test(m.sourceHashes[id]||'')))fail('identità delle sorgenti tileset mancante.');
        }
        return database;
    }
    async function digest(value) {
        const bytes = new TextEncoder().encode(JSON.stringify(value));
        const hash = await root.crypto.subtle.digest('SHA-256',bytes);
        return Array.from(new Uint8Array(hash), b => b.toString(16).padStart(2,'0')).join('');
    }
    async function geometryHash(map, tileSize = 48) {
        // Events, notes, shadows and Regions stay native and can change independently.
        return digest([map.width,map.height,map.scrollType || 0,map.tilesetId,tileSize,map.data.slice(0,map.width*map.height*4)]);
    }
    function planFor(map = root.$dataMap) { return map && plans.get(map); }
    function reference(id, plan = planFor()) {
        return {tileId:id,localTileId:localId(id),tilesetId:plan?.sources[sourceIndex(id)]?.id ?? root.$gameMap?.tilesetId()};
    }
    function sourceDefinition(tilesets, id) {
        const s = tilesets[id];
        if (!s || s.id !== id || !Array.isArray(s.tilesetNames) || s.tilesetNames.length !== 9 || !Array.isArray(s.flags)) fail('tileset mancante o incompleto: ' + id);
        for (const name of s.tilesetNames) if (typeof name !== 'string' || name.includes('\\') || name.startsWith('/') || name.split('/').some(s => s === '.' || s === '..') || /[:\x00-\x1f]/.test(name)) fail('percorso tilesheet non valido.');
        return s;
    }
    async function prepare(mapId, map, tilesets, tileSize, database) {
        validate(database);
        const entry = database.maps[mapId];
        if (!entry) return null;
        const previous = planFor(map);
        if (previous) return previous;
        if (map.width !== entry.width || map.height !== entry.height || map.tilesetId !== entry.baseTilesetId || tileSize !== entry.tileSize ||
            !Array.isArray(map.data) || map.data.length !== map.width*map.height*6 || map.data.some(v => !integer(v,0,8191))) fail('dimensioni o dati nativi incompatibili: Map' + mapId);
        if (await geometryHash(map,tileSize) !== entry.geometryHash.toLowerCase()) fail('geometria cambiata: ripubblicare Map' + mapId);
        const ids = [entry.baseTilesetId,...[...new Set(entry.cells.filter(c => c[4] !== 0).map(c => c[3]))].filter(id => id !== entry.baseTilesetId).sort((a,b)=>a-b)];
        const sources = ids.map(id => sourceDefinition(tilesets,id)), flags = [];
        for (const [bank,s] of sources.entries()) {
            if(await digest([s.id,s.tilesetNames,s.flags])!==entry.sourceHashes[s.id].toLowerCase())fail('tileset cambiato: ripubblicare Map' + mapId);
            for (let id=0;id<STRIDE;id++) flags[bank*STRIDE+id] = integer(s.flags[id],0,65535) ? s.flags[id] : 0;
        }
        const data = map.data.slice();
        for (const [x,y,z,tilesetId,id] of entry.cells) {
            if(id){
                const source=sourceDefinition(tilesets,tilesetId),label='tileset '+tilesetId+' «'+(source.name||'senza nome')+'», tile '+id;
                if(!source.tilesetNames[tileSlot(id)])fail(label+': foglio '+['A1','A2','A3','A4','A5','B','C','D','E'][tileSlot(id)]+' non assegnato.');
                if(source.flags[id]!=null&&!integer(source.flags[id],0,65535))fail(label+': proprietà non valida; atteso un intero da 0 a 65535.');
            }
            // Validate native shape ranges too: wall and waterfall tables have fewer entries.
            if (id >= 2048) {
                const kind = Math.floor((id-2048)/48), shape = (id-2048)%48;
                const wall = id >= 4352 && id < 5888 || id >= 5888 && Math.floor(kind/8)%2 === 1;
                const waterfall = id < 2816 && kind >= 4 && kind%2 === 1;
                if (shape >= (waterfall ? 4 : wall ? 16 : 48)) fail('forma autotile non valida.');
            }
            data[(z*map.height+y)*map.width+x] = id ? ids.indexOf(tilesetId)*STRIDE+id : 0;
        }
        const plan = {mapId,entry,sources,flags,data,geometryHash:entry.geometryHash};
        plans.set(map,plan); map.data = data;
        return plan;
    }
    async function loadProject(mapId, map, tilesets, tileSize, projectRoot, fetcher = root.fetch.bind(root)) {
        const response = await fetcher(new URL('data/fusion/maps.json',projectRoot).href,{cache:'no-store'});
        if (response.status === 404) return null;
        if (!response.ok) fail('database mappe non disponibile: ' + response.status);
        const database=validate(await response.json());
        if (!database.maps[mapId]) return null;
        const registryResponse=await fetcher(new URL('js/plugins.js',projectRoot).href,{cache:'no-store'});
        if(!registryResponse.ok)fail('registry plugin non disponibile.');
        const registry=await registryResponse.text(),start=registry.indexOf('[',registry.indexOf('var $plugins')),end=registry.lastIndexOf(']');
        if(start<0||end<start)fail('registry plugin non valido.');
        const plugins=JSON.parse(registry.slice(start,end+1));
        if(!plugins.some(p=>p.status===true&&/(?:^|\/)ZDP_FusionMaps$/i.test(p.name)))fail('bridge mappe disattivato: la mappa estesa non sarebbe visibile nel gioco.');
        if (!tilesets) {
            const r=await fetcher(new URL('data/Tilesets.json',projectRoot).href,{cache:'no-store'});
            if(!r.ok)fail('Tilesets.json non disponibile.');tilesets=await r.json();
        }
        return prepare(mapId,map,tilesets,tileSize,database);
    }
    function installQueries() {
        if (queriesInstalled || !root.Game_Map) return;
        queriesInstalled = true;
        const gm = root.Game_Map.prototype, flags = gm.tilesetFlags, auto = gm.autotileType, change = gm.changeTileset;
        gm.tilesetFlags = function() { return planFor()?.flags || flags.call(this); };
        gm.autotileType = function(x,y,z) { return planFor() ? (localId(this.tileId(x,y,z)) >= 2048 ? Math.floor((localId(this.tileId(x,y,z))-2048)/48) : -1) : auto.call(this,x,y,z); };
        gm.changeTileset = function(id) {
            if (planFor() && id !== planFor().entry.baseTilesetId) fail('il cambio tileset richiede una variante della mappa estesa.');
            return change.call(this,id);
        };
    }
    function tilemapClass() {
        if (FusionTilemap) return FusionTilemap;
        const Native = root.Tilemap, PIXI = root.PIXI;
        if (!Native || !PIXI) fail('renderer MZ non disponibile.');
        // Viewport-culling and rectangle generation stay in MZ. PIXI's sprite batch supports
        // multiple source textures without the fixed three-atlas native shader.
        function RectLayer(owner) { PIXI.Container.call(this); this.owner=owner; this.used=0; }
        RectLayer.prototype = Object.create(PIXI.Container.prototype);
        RectLayer.prototype.constructor = RectLayer;
        RectLayer.prototype.clear = function() { this.used=0; for(const s of this.children)s.visible=false; };
        RectLayer.prototype.addRect = function(slot,sx,sy,dx,dy,w,h) {
            // MZ pads sheets to an empty atlas slot. Partial PNG sheets therefore
            // have transparent pixels beyond their bounds, rather than invalid tiles.
            if(slot>=0){
                const bitmap=this.owner._banks[this.owner._bank||0]?.[slot];if(!bitmap?.isReady())return;
                const left=Math.max(0,-sx),top=Math.max(0,-sy),right=Math.min(w,bitmap.width-sx),bottom=Math.min(h,bitmap.height-sy);
                if(right<=left||bottom<=top)return;
                sx+=left;sy+=top;dx+=left;dy+=top;w=right-left;h=bottom-top;
            }
            const texture = slot < 0 ? PIXI.Texture.WHITE : this.owner.rectTexture(this.owner._bank || 0,slot,sx,sy,w,h);
            if (!texture) return;
            let sprite=this.children[this.used++];
            if(!sprite) { sprite=new PIXI.Sprite(); this.addChild(sprite); }
            sprite.texture=texture; sprite.position.set(dx,dy); sprite.width=w; sprite.height=h;
            sprite.tint=slot<0?0:0xffffff; sprite.alpha=slot<0?.5:1; sprite.visible=true;
        };
        function Multi() { this._textures=new Map(); this._banks=[]; Native.call(this); }
        Multi.prototype = Object.create(Native.prototype); Multi.prototype.constructor = Multi;
        Multi.prototype._createLayers = function() {
            this._lowerLayer=new RectLayer(this);this._lowerLayer.z=0;
            this._upperLayer=new RectLayer(this);this._upperLayer.z=4;
            // Alpha ABS aliases Tilemap.addChild with a single-argument signature.
            this.addChild(this._lowerLayer);this.addChild(this._upperLayer);
        };
        Multi.prototype._updateBitmaps = function() { if(this.isReady()) {this._needsBitmapsUpdate=false;this._needsRepaint=true;} };
        Multi.prototype.rectTexture = function(bank,slot,x,y,w,h) {
            const bitmap=this._banks[bank]?.[slot]; if(!bitmap?.isReady())return null;
            if(x<0||y<0||x+w>bitmap.width||y+h>bitmap.height)fail('ritaglio fuori dal tilesheet.');
            const key=[bank,slot,x,y,w,h].join(':');
            if(!this._textures.has(key))this._textures.set(key,new PIXI.Texture(bitmap.baseTexture,new PIXI.Rectangle(x,y,w,h)));
            return this._textures.get(key);
        };
        Multi.prototype._isTableTile = function(id) {
            const effective=this._drawing ? this._bank*STRIDE+id : id;
            return Native.isTileA2(localId(id)) && this.flags[effective]&0x80;
        };
        Multi.prototype._addTile = function(layer,id,dx,dy) {
            this._bank=sourceIndex(id);this._drawing=true;
            try { Native.prototype._addTile.call(this,layer,localId(id),dx,dy); }
            finally { this._drawing=false;this._bank=0; }
        };
        Multi.prototype._addTableEdge = function(layer,id,dx,dy) {
            this._bank=sourceIndex(id);
            try { Native.prototype._addTableEdge.call(this,layer,localId(id),dx,dy); }
            finally { this._bank=0; }
        };
        Multi.prototype._addSpot = function(startX,startY,x,y) {
            const mx=startX+x,my=startY+y,dx=x*this.tileWidth,dy=y*this.tileHeight;
            const t0=this._readMapData(mx,my,0),t1=this._readMapData(mx,my,1),t2=this._readMapData(mx,my,2),t3=this._readMapData(mx,my,3);
            const above=this._readMapData(mx,my-1,1);
            this._addSpotTile(t0,dx,dy);this._addSpotTile(t1,dx,dy);
            this._addShadow(this._lowerLayer,this._readMapData(mx,my,4),dx,dy);
            if(this._isTableTile(above)&&!this._isTableTile(t1)&&!Native.isShadowingTile(localId(t0)))this._addTableEdge(this._lowerLayer,above,dx,dy);
            const upper=this._isOverpassPosition(mx,my);
            for(const id of [t2,t3])if(upper)this._addTile(this._upperLayer,id,dx,dy);else this._addSpotTile(id,dx,dy);
        };
        Multi.prototype.destroy = function() {
            // Frame textures belong to this viewport; source bitmaps belong to ImageManager.
            PIXI.Container.prototype.destroy.call(this,{children:true,texture:false,baseTexture:false});
            for(const texture of this._textures.values())texture.destroy(false);
            this._textures.clear();this._banks=[];
        };
        FusionTilemap=Multi; return Multi;
    }
    function createTilemap(plan) { return plan ? new (tilemapClass())() : new root.Tilemap(); }
    function configureTilemap(tilemap,plan,loadBitmap) {
        if(!plan)fail('piano mappa mancante.');
        tilemap.flags=plan.flags;
        tilemap._banks=plan.sources.map(s=>s.tilesetNames.map(name=>name?loadBitmap(name):new root.Bitmap()));
        tilemap.setBitmaps(tilemap._banks.flat());
        return tilemap._bitmaps;
    }
    function installRuntime() {
        if(runtimeInstalled)return;runtimeInstalled=true;installQueries();
        installPreviewSprites();
        const dm=root.DataManager;
        dm._databaseFiles.push({name:'$dataFusionMaps',src:'fusion/maps.json'});
        const onLoad=dm.onLoad;dm.onLoad=function(object){if(object===root.$dataFusionMaps)validate(object);return onLoad.call(this,object);};
        const load=dm.loadMapData,ready=dm.isMapLoaded;
        let generation=0,pending=null,error=null;
        dm.loadMapData=function(id){generation++;pending=null;error=null;this._fusionMapId=id;return load.call(this,id);};
        dm.isMapLoaded=function(){
            if(error)throw error;
            if(!ready.call(this))return false;
            const id=this._fusionMapId,entry=root.$dataFusionMaps?.maps?.[id];
            if(!entry||planFor())return true;
            if(!pending){const token=generation,map=root.$dataMap;pending=prepare(id,map,root.$dataTilesets,root.$dataSystem.tileSize||48,root.$dataFusionMaps).catch(e=>{if(token===generation)error=e;});}
            return false;
        };
    }
    function installPreviewSprites() {
        if(spritesInstalled)return;spritesInstalled=true;
        const sprites=root.Spriteset_Map.prototype,create=sprites.createTilemap,loadTileset=sprites.loadTileset;
        sprites.createTilemap=function(){
            const plan=planFor();if(!plan)return create.call(this);
            const tilemap=createTilemap(plan),gm=root.$gameMap;
            tilemap.tileWidth=gm.tileWidth();tilemap.tileHeight=gm.tileHeight();tilemap.setData(gm.width(),gm.height(),gm.data());
            tilemap.horizontalWrap=gm.isLoopHorizontal();tilemap.verticalWrap=gm.isLoopVertical();
            this._baseSprite.addChild(tilemap);this._effectsContainer=tilemap;this._tilemap=tilemap;this.loadTileset();
        };
        sprites.loadTileset=function(){
            const plan=planFor();if(!plan)return loadTileset.call(this);
            this._tileset=root.$gameMap.tileset();configureTilemap(this._tilemap,plan,name=>root.ImageManager.loadTileset(name));
        };
    }
    return {SCHEMA,VERSION,STRIDE,validate,geometryHash,prepare,planFor,reference,localId,sourceIndex,tileSlot,loadProject,installQueries,installPreviewSprites,installRuntime,createTilemap,configureTilemap};
});
