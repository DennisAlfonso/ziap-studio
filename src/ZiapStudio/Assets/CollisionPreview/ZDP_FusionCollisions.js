/*:
 * @target MZ
 * @plugindesc [ZIAP 1.2.1] Collisioni locali e tileset Pixel-Free, invalidazione geometrica mirata.
 * @author ZIAP Studio
 * @orderAfter Alpha_ABSZ_Ext_GridFreeMovement
 * @help
 * Installare dopo Grid Free e ZDP_YEPHitbox_GridFreeCompat.
 * Dati: data/fusion/collisions.json, pubblicati dal workspace Collisioni.
 * Profili condivisi: data/fusion/tileset-collisions.json, dal workspace Tilesets.
 * fusionCollisionIgnore: projectiles (nota skill) ignora solo le forme locali
 * dei proiettili. Non modifica divieti Alpha, bersagli, danni o potere perforante.
 * FHD.FusionCollisions.reload() rilegge i dati durante un playtest NW.js.
 */
(function (root, factory) {
    'use strict';
    const api = factory(root);
    if (typeof module === 'object' && module.exports) module.exports = api;
    root.FHD = root.FHD || {}; root.FHD.FusionCollisions = api;
    if (root.Game_Map && root.DataManager && root.AAMapCollisionsManager) api.install();
})(globalThis, root => {
    'use strict';
    const SCHEMA = 'fusion.collisions/v1', TILE_SCHEMA = 'fusion.tileset-collisions/v1', VERSION = '1.2.1', EPS = 1e-8;
    let installed = false, current = null, generation = 0, cacheBuilds = 0, buildingGrid = false, terrainQuery = 0, enhancerCache = null, tileCache = null;
    const hits = new WeakSet(), gridEdges = new WeakMap(), owners = new WeakMap();
    const EMPTY_VARIANT = {shapes:[],groundOverrides:[]};
    const EMPTY_TILE_GEOMETRY = {records:[],masks:new Map()};
    const bounds = s => s.type === 'circle' ? { x: s.x - s.radius, y: s.y - s.radius, width: 2 * s.radius, height: 2 * s.radius } : s;
    function segmentRect(a, b, r) {
        let lo = 0, hi = 1;
        for (const [p, d, min, max] of [[a.x, b.x-a.x, r.x, r.x+r.width], [a.y, b.y-a.y, r.y, r.y+r.height]]) {
            if (Math.abs(d) < EPS) { if (p < min || p > max) return null; }
            else { const t1 = (min-p)/d, t2 = (max-p)/d; lo = Math.max(lo, Math.min(t1,t2)); hi = Math.min(hi, Math.max(t1,t2)); if (lo > hi) return null; }
        }
        return lo;
    }
    function segmentCircle(a, b, c) {
        const x = a.x-c.x, y = a.y-c.y, dx = b.x-a.x, dy = b.y-a.y, C = x*x+y*y-c.radius*c.radius;
        if (C <= 0) return 0;
        const A = dx*dx+dy*dy; if (A < EPS) return null;
        const B = 2*(x*dx+y*dy), D = B*B-4*A*C; if (D < 0) return null;
        const t = (-B-Math.sqrt(D))/(2*A); return t >= 0 && t <= 1 ? t : null;
    }
    function sweepCircleRect(a, b, radius, r) {
        const times = [segmentRect(a,b,{ x:r.x-radius,y:r.y,width:r.width+2*radius,height:r.height }),
            segmentRect(a,b,{ x:r.x,y:r.y-radius,width:r.width,height:r.height+2*radius })];
        for (const x of [r.x,r.x+r.width]) for (const y of [r.y,r.y+r.height]) times.push(segmentCircle(a,b,{x,y,radius}));
        const values = times.filter(t => t !== null); return values.length ? Math.min(...values) : null;
    }
    function sweep(a, b, obstacle) {
        if (a.type === 'circle') return obstacle.type === 'circle'
            ? segmentCircle(a,b,{...obstacle,radius:obstacle.radius+a.radius}) : sweepCircleRect(a,b,a.radius,obstacle);
        if (obstacle.type !== 'circle') return segmentRect(a,b,{x:obstacle.x-a.width,y:obstacle.y-a.height,width:obstacle.width+a.width,height:obstacle.height+a.height});
        return sweepCircleRect({x:obstacle.x-a.x,y:obstacle.y-a.y},{x:obstacle.x-b.x,y:obstacle.y-b.y},obstacle.radius,{x:0,y:0,width:a.width,height:a.height});
    }
    function overlap(a,b) {
        if(a.type==='circle'&&b.type==='circle')return (a.x-b.x)**2+(a.y-b.y)**2<=(a.radius+b.radius)**2;
        if(a.type!=='circle'&&b.type==='circle')return overlap(b,a);
        if(a.type==='circle'){const dx=a.x-Math.max(b.x,Math.min(b.x+b.width,a.x)),dy=a.y-Math.max(b.y,Math.min(b.y+b.height,a.y));return dx*dx+dy*dy<=a.radius*a.radius;}
        return a.x<=b.x+b.width&&a.x+a.width>=b.x&&a.y<=b.y+b.height&&a.y+a.height>=b.y;
    }
    function validate(data) {
        if (!data || data.schema !== SCHEMA || !data.maps || Array.isArray(data.maps)) throw Error('Fusion Collisioni: schema runtime non supportato.');
        if(data.actors!==undefined){
            if(!data.actors||typeof data.actors!=='object'||Array.isArray(data.actors)||Object.keys(data.actors).length>10000)throw Error('Fusion Collisioni: profili attore non validi.');
            for(const [id,p] of Object.entries(data.actors)){
                const b=p?.body,integer=(n,min,max)=>Number.isInteger(n)&&n>=min&&n<=max;
                if(!/^[1-9]\d*$/.test(id)||!b||!integer(b.dx,-1024,1024)||!integer(b.dy,-1024,1024)||
                    !(b.type==='c'?integer(b.radius,1,512):b.type==='b'&&integer(b.width,1,1024)&&integer(b.height,1,1024)))throw Error('Fusion Collisioni: corpo attore non valido.');
            }
        }
        for (const [id,m] of Object.entries(data.maps)) {
            if (!/^\d+$/.test(id) || +id <= 0 || !m || !Number.isInteger(m.width) || !Number.isInteger(m.height) || m.width < 1 || m.height < 1 || m.width*m.height > 4000000 ||
                !Number.isInteger(m.tileWidth) || !Number.isInteger(m.tileHeight) || m.tileWidth < 1 || m.tileHeight < 1 || !m.variants || !/^[a-f0-9]{64}$/i.test(m.sourceMapHash||'')) throw Error('Fusion Collisioni: identità mappa non valida.');
            for (const [ts,v] of Object.entries(m.variants)) {
                if (!/^\d+$/.test(ts) || +ts <= 0 || !Array.isArray(v.shapes) || v.shapes.length > 10000 || !Array.isArray(v.groundOverrides) || v.groundOverrides.length > 100000) throw Error('Fusion Collisioni: variante non valida.');
                const ids = new Set(), cells = new Set();
                const channels = c => Array.isArray(c) && c.length > 0 && c.length <= 3 && new Set(c).size === c.length && c.every(x => ['movement','projectiles','vision'].includes(x));
                for (const s of v.shapes) {
                    const g = s.shape, w = m.width*m.tileWidth, h = m.height*m.tileHeight;
                    if (!s.id || ids.has(s.id) || !channels(s.channels) || !g || !['rect','circle'].includes(g.type) ||
                        ![g.x,g.y,...(g.type==='circle'?[g.radius]:[g.width,g.height])].every(Number.isSafeInteger) ||
                        (g.type==='circle' ? g.radius <= 0 : g.width <= 0 || g.height <= 0)) throw Error('Fusion Collisioni: forma non valida.');
                    const b = bounds(g); if (b.x < 0 || b.y < 0 || b.x+b.width > w || b.y+b.height > h) throw Error('Fusion Collisioni: forma fuori dalla mappa.'); ids.add(s.id);
                    if(s.movementGroups!==undefined&&(!Array.isArray(s.movementGroups)||!s.movementGroups.length||s.movementGroups.length>5||new Set(s.movementGroups).size!==s.movementGroups.length||s.movementGroups.some(g=>!['player','enemies','events','flying','vehicles'].includes(g))))throw Error('Fusion Collisioni: categorie non valide.');
                    if(s.condition&&(!Number.isInteger(s.condition.switchId)||s.condition.switchId<1||s.condition.switchId>999999||typeof s.condition.value!=='boolean'))throw Error('Fusion Collisioni: condizione non valida.');
                }
                for (const c of v.groundOverrides) {
                    const key = `${c.x},${c.y}`;
                    if (!Number.isInteger(c.x) || !Number.isInteger(c.y) || c.x < 0 || c.y < 0 || c.x >= m.width || c.y >= m.height || cells.has(key) || !channels(c.channels) || c.channels.length!==1 || c.channels[0]!=='movement') throw Error('Fusion Collisioni: sostituzione terreno non valida.'); cells.add(key);
                }
            }
        }
        return data;
    }
    function validateTilesets(data) {
        const integer=(n,min,max)=>Number.isInteger(n)&&n>=min&&n<=max;
        if(!data||data.schema!==TILE_SCHEMA||!integer(data.tileSize,8,256)||!data.tilesets||typeof data.tilesets!=='object'||Array.isArray(data.tilesets)||Object.keys(data.tilesets).length>10000)throw Error('Fusion Pixel-Free: database non valido.');
        for(const [key,set]of Object.entries(data.tilesets)){
            if(!/^[1-9]\d*$/.test(key)||!set||!Array.isArray(set.sourceNames)||set.sourceNames.length!==9||set.sourceNames.some(n=>typeof n!=='string')||!set.tiles||typeof set.tiles!=='object'||Array.isArray(set.tiles)||Object.keys(set.tiles).length>8192)throw Error('Fusion Pixel-Free: tileset non valido.');
            for(const [id,p]of Object.entries(set.tiles)){
                const n=+id,kind=Math.floor((n-2048)/48),count=n<2816&&kind>=4&&kind%2===1?4:n>=4352&&n<5888||n>=5888&&Math.floor(kind/8)%2===1?16:48;
                if(!/^[1-9]\d*$/.test(id)||!(n<1024||n>=1536&&n<1664||n>=2048&&n<8192&&(n-2048)%48<count)||!p||!['movement','projectiles','vision'].some(c=>p[c]))throw Error('Fusion Pixel-Free: tile non valido.');
                for(const channel of ['movement','projectiles','vision'])if(p[channel]){
                    const r=p[channel];if(!['inherit','clear','shapes'].includes(r.mode)||!Array.isArray(r.shapes)||r.shapes.length>512||(r.mode==='shapes'?r.shapes.length===0:r.shapes.length!==0))throw Error('Fusion Pixel-Free: comportamento non valido.');
                    for(const s of r.shapes){if(!s||!integer(s.x,0,data.tileSize)||!integer(s.y,0,data.tileSize)||!(s.type==='rect'?integer(s.width,1,data.tileSize)&&integer(s.height,1,data.tileSize)&&s.x+s.width<=data.tileSize&&s.y+s.height<=data.tileSize:s.type==='circle'&&integer(s.radius,1,data.tileSize)&&s.x-s.radius>=0&&s.y-s.radius>=0&&s.x+s.radius<=data.tileSize&&s.y+s.radius<=data.tileSize))throw Error('Fusion Pixel-Free: forma fuori dal tile.');}
                }
            }
        }return data;
    }
    // Shared by the game and Studio. Explicit tile geometry replaces that
    // layer's native flag, while the other layers/events keep their contribution.
    function resolveTileCell(data,stack,flags,protectedMovement=false) {
        const profile=item=>item.source==='eventTile'?null:data?.tilesets?.[item.tilesetId]?.tiles?.[item.localTileId??item.tileId];
        const decisions=[1,2,4,8].map(bit=>{
            let custom=false;for(const item of stack){const r=!protectedMovement&&profile(item)?.movement;if(r&&r.mode!=='inherit'){custom=true;continue;}const f=flags[item.tileId]||0;if(f&16)continue;return{custom,pass:(f&bit)===0};}return{custom,pass:custom};
        });
        const shapes=[];
        for(const channel of ['movement','projectiles','vision'])for(const item of stack){
            const r=profile(item)?.[channel];
            if(channel==='movement'){
                if(protectedMovement)break;
                if(!r||r.mode==='inherit'){if((flags[item.tileId]||0)&16)continue;break;}
            }
            if(r?.mode==='shapes')for(const [i,s]of r.shapes.entries())shapes.push({channel,shape:{...s},tileId:item.localTileId??item.tileId,tilesetId:item.tilesetId,layer:item.layer,index:i});
        }
        return{customMovement:decisions.some(d=>d.custom),movementMask:decisions.reduce((mask,d,i)=>mask|(d.pass?0:1<<i),0),shapes};
    }
    function tileGeometry(a) {
        const gm=root.$gameMap,data=root.$dataFusionTilesetCollisions;if(!data||!Object.keys(data.tilesets).length)return EMPTY_TILE_GEOMETRY;
        const plan=root.FHD?.FusionMaps?.planFor?.(),used=plan?plan.sources.map(s=>s.id):[gm.tilesetId()];if(!used.some(id=>data.tilesets[id]))return EMPTY_TILE_GEOMETRY;
        if(data.tileSize!==gm.tileWidth()||data.tileSize!==gm.tileHeight())throw Error('Fusion Pixel-Free: misura tile cambiata. Ripubblicare i profili.');
        for(const id of used)if(data.tilesets[id]&&JSON.stringify(data.tilesets[id].sourceNames)!==JSON.stringify(root.$dataTilesets[id]?.tilesetNames))throw Error('Fusion Pixel-Free: fogli del tileset '+id+' cambiati. Riallineare e ripubblicare.');
        const important=(gm.events?.()||[]).filter(e=>e.tileId?.()>0||a.protectedEventIds.includes(e.eventId?.()));
        const signature=JSON.stringify(important.map(e=>[e.eventId(),e.tileId(),e.x,e.y,e._pageIndex]));
        if(tileCache?.map===root.$dataMap&&tileCache.data===data&&tileCache.variant===a.variant&&tileCache.tileset===gm.tilesetId()&&tileCache.signature===signature)return tileCache.value;
        const records=[],masks=new Map(),flags=gm.tilesetFlags(),tw=gm.tileWidth(),th=gm.tileHeight();
        const reference=id=>root.FHD?.FusionMaps?.reference?.(id)||{tileId:id,localTileId:id,tilesetId:gm.tilesetId()};
        const protectedCells=new Set(a.protectedCells);for(const id of a.protectedEventIds){const e=gm.event(id);if(e)protectedCells.add(`${Math.floor(e.x)},${Math.floor(e.y)}`);}
        for(let y=0;y<gm.height();y++)for(let x=0;x<gm.width();x++){
            const key=`${x},${y}`,events=gm.tileEventsXy(x,y),protectedMovement=protectedCells.has(key);
            const stack=events.map(e=>({...reference(e.tileId()),source:'eventTile'})).concat(gm.layeredTiles(x,y).map((id,i)=>({...reference(id),source:'mapLayer',layer:3-i})));
            const resolved=resolveTileCell(data,stack,flags,protectedMovement);
            const replaced=a.ground.has(key)&&!protectedMovement&&!events.some(e=>(flags[e.tileId()]&16)===0);
            if(resolved.customMovement&&!replaced)masks.set(key,resolved.movementMask);
            for(const r of resolved.shapes){if(r.channel==='movement'&&replaced)continue;records.push({id:`@tile:${x}:${y}:${r.layer}:${r.channel}:${r.index}`,channels:[r.channel],shape:{...r.shape,x:r.shape.x+x*tw,y:r.shape.y+y*th},tileSource:{tilesetId:r.tilesetId,tileId:r.tileId}});}
        }
        const value={records,masks};tileCache={map:root.$dataMap,data,variant:a.variant,tileset:gm.tilesetId(),signature,value};return value;
    }
    class Index {
        constructor(shapes, cellSize=96) {
            this.buckets = new Map(); this.large = []; this.cellSize = cellSize; this.count=shapes.length;
            for (const s of shapes) {
                const b = bounds(s.shape), minX = Math.floor(b.x/cellSize), minY = Math.floor(b.y/cellSize), maxX = Math.floor((b.x+b.width)/cellSize), maxY = Math.floor((b.y+b.height)/cellSize);
                if ((maxX-minX+1)*(maxY-minY+1)>4096) { this.large.push(s); continue; }
                for (let y=minY;y<=maxY;y++) for (let x=minX;x<=maxX;x++) { const key = `${x},${y}`; if (!this.buckets.has(key)) this.buckets.set(key,[]); this.buckets.get(key).push(s); }
            }
        }
        query(a,b=a) {
            const p=bounds(a),q=bounds(b),set=new Set(this.large),sz=this.cellSize;
            for(let y=Math.floor(Math.min(p.y,q.y)/sz);y<=Math.floor(Math.max(p.y+p.height,q.y+q.height)/sz);y++)
                for(let x=Math.floor(Math.min(p.x,q.x)/sz);x<=Math.floor(Math.max(p.x+p.width,q.x+q.width)/sz);x++) for(const s of this.buckets.get(`${x},${y}`)||[]) set.add(s);
            return set;
        }
        first(a,b=a) { if(!this.count)return null;let found=null; for(const s of this.query(a,b)) { const t=a===b?(overlap(a,s.shape)?0:null):sweep(a,b,s.shape); if(t!==null&&(!found||t<found.t)) found={t,record:s}; } return found; }
    }
    function active() {
        const gm = root.$gameMap, data = root.$dataFusionCollisions;
        if (!gm || !data) return null;
        const key = [generation,gm.mapId(),gm.tilesetId(),gm.width(),gm.height(),gm.tileWidth(),gm.tileHeight()].join(':');
        if (current?.key === key) return current;
        const m = data.maps[gm.mapId()];
        if (m && (m.width !== gm.width() || m.height !== gm.height() || m.tileWidth !== gm.tileWidth() || m.tileHeight !== gm.tileHeight()))
            throw Error(`Fusion Collisioni: Map${gm.mapId()} ha dimensioni diverse dai dati pubblicati. Ripubblicare da Studio.`);
        const v = m?.variants[gm.tilesetId()] || EMPTY_VARIANT;
        cacheBuilds++;
        const protectedEvents=(root.$dataMap?.events||[]).filter(e=>e&&(/<FusionPuzzle\s*:/i.test(e.note||'')||e.pages.some(p=>p.image?.tileId>0||p.list?.some(c=>[108,408].includes(c.code)&&/<FusionPuzzle\s*:/i.test(c.parameters?.[0]||'')))));
        current = {key,variant:v,conditionValues:new Map(v.shapes.filter(s=>s.condition).map(s=>[s.condition.switchId,root.$gameSwitches?.value(s.condition.switchId)])),ground:new Set(v.groundOverrides.filter(c=>c.channels.includes('movement')).map(c=>`${c.x},${c.y}`)),
            protectedCells:new Set(protectedEvents.map(e=>`${e.x},${e.y}`)),protectedEventIds:protectedEvents.map(e=>e.id),
            colliders:[],projectileColliders:[],navMasks:new Map(),navIndexes:new Map(),groupIndexes:new Map(),byId:new Map()};
        const tiles=tileGeometry(current);current.tileGeometry=tiles;current.tileMasks=tiles.masks;current.tilesetShapeCount=tiles.records.length;
        const enabled=[...tiles.records,...v.shapes.filter(s=>!s.condition||root.$gameSwitches?.value(s.condition.switchId)===s.condition.value)];
        for(const channel of ['movement','projectiles','vision']) current[channel]=new Index(enabled.filter(s=>s.channels.includes(channel)));
        for(const s of enabled.filter(s=>s.channels.includes('movement')||s.channels.includes('projectiles'))) {
            const g=s.shape,c=new root.AACollider(g.type==='circle'?{type:'c',radius:g.radius,dx:0,dy:0,flag:'ziap-local'}:{type:'b',width:g.width,height:g.height,dx:0,dy:0,flag:'ziap-local'});
            c.setPositionXY(g.x/gm.tileWidth()-.5,g.y/gm.tileHeight()-1,true); c._ziapCollisionId=s.id;
            current.byId.set(s.id,s);
            if(s.channels.includes('movement'))current.colliders.push(c);if(s.channels.includes('projectiles'))current.projectileColliders.push(c);
        }
        return current;
    }
    function movementGroup(owner){
        if(!owner)return 'all';
        const declared=owner._fusionCollisionGroup||owner.event?.()?.note?.match(/<fusionCollisionGroup\s*:\s*(player|enemies|events|flying|vehicles)\s*>/i)?.[1]?.toLowerCase();
        if(declared)return declared;
        if(owner.isInVehicle?.())return 'vehicles';
        if(owner instanceof root.Game_Event)return owner.isABS?.()?'enemies':'events';
        return 'player';
    }
    const matchesGroup=(record,group)=>group==='all'||!record?.movementGroups||record.movementGroups.includes(group);
    function movementIndex(owner){
        const a=active(),group=movementGroup(owner);if(!a)return null;
        if(!a.groupIndexes.has(group))a.groupIndexes.set(group,new Index([...a.byId.values()].filter(s=>s.channels.includes('movement')&&matchesGroup(s,group))));
        return a.groupIndexes.get(group);
    }
    function world(c) {
        const tw=root.$gameMap.tileWidth(),th=root.$gameMap.tileHeight();
        return c.isCircle()?{type:'circle',x:(c.x()+.5)*tw,y:(c.y()+1)*th,radius:c.config.radius*tw}:
            {type:'rect',x:(c.x()+.5)*tw,y:(c.y()+1)*th,width:c.config.width*tw,height:c.config.height*th};
    }
    function cloneRaw(c) {
        const tw=root.$gameMap.tileWidth(),th=root.$gameMap.tileHeight();
        return new root.AACollider({type:c.type,width:c.config.width*tw,height:c.config.height*th,radius:c.config.radius*tw,dx:c.dx*tw,dy:c.dy*th,flag:'ziap-probe'});
    }
    function outside(s) {
        const gm=root.$gameMap,b=bounds(s);
        return (!gm.isLoopHorizontal()&&(b.x<0||b.x+b.width>gm.width()*gm.tileWidth()))||
            (!gm.isLoopVertical()&&(b.y<0||b.y+b.height>gm.height()*gm.tileHeight()));
    }
    function periodicFirst(index,a,b=a){
        const gm=root.$gameMap,w=gm.width()*gm.tileWidth(),h=gm.height()*gm.tileHeight(),end={...b};
        if(gm.isLoopHorizontal())end.x+=Math.round((a.x-end.x)/w)*w;
        if(gm.isLoopVertical())end.y+=Math.round((a.y-end.y)/h)*h;
        const p=bounds(a),q=bounds(end),xs=[0],ys=[0];
        if(gm.isLoopHorizontal()){if(Math.min(p.x,q.x)<0)xs.push(w);if(Math.max(p.x+p.width,q.x+q.width)>w)xs.push(-w);}
        if(gm.isLoopVertical()){if(Math.min(p.y,q.y)<0)ys.push(h);if(Math.max(p.y+p.height,q.y+q.height)>h)ys.push(-h);}
        let hit=null;for(const dx of xs)for(const dy of ys){const found=index.first({...a,x:a.x+dx,y:a.y+dy},{...end,x:end.x+dx,y:end.y+dy});if(found&&(!hit||found.t<hit.t))hit=found;}return hit;
    }
    function loopBorder(c){
        if(c.config?.flag!=='tilemap')return false;
        const gm=root.$gameMap,b=bounds(world(c));
        return (gm.isLoopHorizontal()&&b.x>=gm.width()*gm.tileWidth()-EPS)||(gm.isLoopVertical()&&b.y>=gm.height()*gm.tileHeight()-EPS);
    }
    function loopPath(start,end,alternatives,owner){
        const gm=root.$gameMap,mgr=root.AAGridMapManager;
        const delta=(a,b,size,loop)=>loop?Math.min(Math.abs(a-b)%size,size-Math.abs(a-b)%size):Math.abs(a-b);
        if(delta(start.x,end.x,gm.width(),gm.isLoopHorizontal())+delta(start.y,end.y,gm.height(),gm.isLoopVertical())>mgr.getMaxPathSearchDistance())return [];
        const grid=mgr.getMapGrid(owner),ctx=navigationContext(owner),gw=mgr.mapGridWidth(),gh=mgr.mapGridHeight(),mod=(n,size)=>(n%size+size)%size;
        const cell=p=>{const q=mgr.convertMapPointToGridPoint(mgr.alignMapPointWithGrid(p));return{x:gm.isLoopHorizontal()?mod(q.x,gw):q.x,y:gm.isLoopVertical()?mod(q.y,gh):q.y};};
        const hit=(a,b)=>periodicFirst(ctx.static,a,b)||periodicFirst(ctx.dynamic,a,b);
        const free=(x,y)=>x>=0&&y>=0&&x<gw&&y<gh&&grid.isWalkableAt(x,y)&&!hit(ctx.at(x,y),ctx.at(x,y));
        function anchor(p){
            const center=cell(p),choices=[];for(let dy=-1;dy<=1;dy++)for(let dx=-1;dx<=1;dx++){
                const x=gm.isLoopHorizontal()?mod(center.x+dx,gw):center.x+dx,y=gm.isLoopVertical()?mod(center.y+dy,gh):center.y+dy;
                if(!free(x,y))continue;
                const logical=mgr.alignGridPointWithMap(mgr.convertGridPointToMapPoint({x,y}));
                if(owner&&root.AACharCollider.getFor(owner)&&hit(ctx.atLogical(p),ctx.at(x,y)))continue;
                choices.push({x,y,d:delta(logical.x,p.x,gm.width(),gm.isLoopHorizontal())+delta(logical.y,p.y,gm.height(),gm.isLoopVertical())});
            }choices.sort((a,b)=>a.d-b.d);return choices[0];
        }
        const source=anchor(start);if(!source)return [];
        const destinations=[end];if(alternatives)for(const [x,y] of [[0,-1],[1,0],[0,1],[-1,0],[1,-1],[1,1],[-1,1],[-1,-1]])destinations.push({x:end.x+x,y:end.y+y});
        let budget=8192;
        for(const target of destinations){
            const goal=anchor(target);if(!goal)continue;
            const heap=[],closed=new Set(),cost=new Map(),parent=new Map(),key=(x,y)=>y*gw+x;
            function push(n){heap.push(n);let i=heap.length-1;while(i){const p=(i-1)>>1;if(heap[p].f<=n.f)break;heap[i]=heap[p];i=p;}heap[i]=n;}
            function pop(){const top=heap[0],last=heap.pop();if(heap.length){let i=0;while(i*2+1<heap.length){let c=i*2+1;if(c+1<heap.length&&heap[c+1].f<heap[c].f)c++;if(heap[c].f>=last.f)break;heap[i]=heap[c];i=c;}heap[i]=last;}return top;}
            const heuristic=(x,y)=>Math.hypot(delta(x,goal.x,gw,gm.isLoopHorizontal()),delta(y,goal.y,gh,gm.isLoopVertical()));
            const startKey=key(source.x,source.y),goalKey=key(goal.x,goal.y);cost.set(startKey,0);push({...source,k:startKey,f:heuristic(source.x,source.y)});
            while(heap.length&&budget-->0){
                const n=pop();if(closed.has(n.k))continue;closed.add(n.k);
                if(n.k===goalKey){const nodes=[];let k=n.k;while(k!==startKey){nodes.push(mgr.convertGridPointToMapPoint({x:k%gw,y:Math.floor(k/gw)}));k=parent.get(k);}return nodes.reverse();}
                for(let dy=-1;dy<=1;dy++)for(let dx=-1;dx<=1;dx++){
                    if(!dx&&!dy)continue;
                    const x=gm.isLoopHorizontal()?mod(n.x+dx,gw):n.x+dx,y=gm.isLoopVertical()?mod(n.y+dy,gh):n.y+dy;
                    if(!free(x,y))continue;
                    const adjacent=(px,py)=>free(gm.isLoopHorizontal()?mod(px,gw):px,gm.isLoopVertical()?mod(py,gh):py);
                    if(dx&&dy&&(!adjacent(n.x+dx,n.y)||!adjacent(n.x,n.y+dy)))continue;
                    if(hit(ctx.at(n.x,n.y),ctx.at(x,y)))continue;
                    const k=key(x,y),g=cost.get(n.k)+Math.hypot(dx,dy);if(closed.has(k)||g>=(cost.get(k)??Infinity))continue;
                    cost.set(k,g);parent.set(k,n.k);push({x,y,k,f:g+heuristic(x,y)});
                }
            }
        }return [];
    }
    function invalidate() {
        generation++; current=null;enhancerCache=null;tileCache=null;
        root.AAMapCollisionsManager?.invalidateTilemapColliders(); root.AAGridMapManager?.invalidateMapGrid();
    }
    function terrainCall(fn,self,args=[]){terrainQuery++;try{return fn.apply(self,args);}finally{terrainQuery--;}}
    function enhancerBlocked(x,y){
        const gm=root.$gameMap,manager=root.EMCollisionsManager;if(!manager?.GetCollisionsDataForMapOnlyWithVisibleLayers)return false;
        if(!enhancerCache||enhancerCache.mapId!==gm.mapId())enhancerCache={mapId:gm.mapId(),cells:new Set(manager.GetCollisionsDataForMapOnlyWithVisibleLayers(gm.mapId()).map(c=>`${c.position.x},${c.position.y}`))};
        return enhancerCache.cells.has(`${x},${y}`);
    }
    function rawProbe(owner) {
        const collider=owner&&root.AACharCollider.getFor(owner); if(collider) return cloneRaw(collider);
        const size=root.AAGridMapManager.gridSize(),gm=root.$gameMap;
        return new root.AACollider({type:'b',width:size-4,height:size-4,dx:-(gm.tileWidth()/2-2),dy:-(gm.tileHeight()-2)});
    }
    function navigationContext(owner){
        const a=active(),mgr=root.AAGridMapManager,probe=rawProbe(owner);
        const group=movementGroup(owner);
        if(!a.navIndexes.has(group)){
            const records=root.AAMapCollisionsManager.getTilemapColliders().filter(c=>!c._ziapCollisionId||matchesGroup(a.byId.get(c._ziapCollisionId),group)).map((c,i)=>({id:'terrain:'+i,shape:world(c)}));
            a.navIndexes.set(group,{index:new Index(records),records});
        }
        const terrain=a.navIndexes.get(group);
        const own=owner&&root.AACharCollider.getFor(owner),escape=root.AAMapCollisionsManager.getPlayerEscapeColliders(owner),
            records=root.AAMapCollisionsManager.getDynamicObstacles(false).filter(c=>c&&c!==own&&!escape?.has(c)).map((c,i)=>({id:'event:'+i,shape:world(c)})),dynamic=new Index(records);
        probe.setPositionXY(0,0,false);const logicalZero=world(probe),gm=root.$gameMap,step=mgr.gridSize();
        // An ABS owner can deliberately have no physical body. Its fallback is
        // the native grid-cell probe and uses strict grid coordinates, exactly
        // like a query without an owner; actor alignment would shift the mask.
        const gridOrigin=own?mgr.alignGridPointWithMap({x:0,y:0}):{x:0,y:0};probe.setPositionXY(gridOrigin.x,gridOrigin.y,!own);const gridZero=world(probe);
        const atLogical=p=>({...logicalZero,x:logicalZero.x+p.x*gm.tileWidth(),y:logicalZero.y+p.y*gm.tileHeight()});
        return {static:terrain.index,dynamic,records,terrainRecords:terrain.records,group,atLogical,at:(x,y)=>({...gridZero,x:gridZero.x+x*step,y:gridZero.y+y*step})};
    }
    function patchGrid(grid,owner) {
        const a=active(); if(!a)return grid;
        const mgr=root.AAGridMapManager,step=mgr.gridSize(),context=navigationContext(owner),shapeAt=context.at;
        // Native raster bounds miss part of a tile's real AA geometry. Cache the
        // additional static mask for this body; retain every existing grid rule.
        const zero=shapeAt(0,0),zb=bounds(zero),gw=mgr.mapGridWidth(),gh=mgr.mapGridHeight();
        const signature=[context.group,step,zero.type,zb.x,zb.y,zb.width,zb.height,zero.radius||0].join(':');
        const raster=records=>{
            const cells=new Set();
            for(const s of records){const b=bounds(s.shape),minX=Math.max(0,Math.floor((b.x-zb.x-zb.width)/step)),maxX=Math.min(gw-1,Math.ceil((b.x+b.width-zb.x)/step)),
                minY=Math.max(0,Math.floor((b.y-zb.y-zb.height)/step)),maxY=Math.min(gh-1,Math.ceil((b.y+b.height-zb.y)/step));
                for(let y=minY;y<=maxY;y++)for(let x=minX;x<=maxX;x++)if(overlap(shapeAt(x,y),s.shape))cells.add(y*gw+x);
            }return cells;
        };
        let mask=a.navMasks.get(signature);
        if(!mask){
            mask=raster(context.terrainRecords);
            const padX=Math.min(gw,Math.ceil((Math.abs(zb.x)+zb.width)/step)+1),padY=Math.min(gh,Math.ceil((Math.abs(zb.y)+zb.height)/step)+1);
            const boundary=(x,y)=>{if(outside(shapeAt(x,y)))mask.add(y*gw+x);};
            for(let y=0;y<gh;y++)for(let n=0;n<padX;n++){boundary(n,y);boundary(gw-1-n,y);}
            for(let x=padX;x<gw-padX;x++)for(let n=0;n<padY;n++){boundary(x,n);boundary(x,gh-1-n);}
            if(a.navMasks.size>=8)a.navMasks.clear();a.navMasks.set(signature,mask);
        }
        for(const i of mask)grid.setWalkableAt(i%gw,Math.floor(i/gw),false);
        for(const i of raster(context.records))grid.setWalkableAt(i%gw,Math.floor(i/gw),false);
        // The borrowed search grid survives queries. Replace its context, never stack wrappers.
        let edge=gridEdges.get(grid);
        if(!edge) {
            edge={base:grid.getNeighbors}; gridEdges.set(grid,edge);
            grid.getNeighbors=function(node,diagonal) {const ctx=gridEdges.get(this),found=ctx.base.call(this,node,diagonal);return found.filter(n=>!ctx.static.first(ctx.at(node.x,node.y),ctx.at(n.x,n.y))&&!ctx.dynamic.first(ctx.at(node.x,node.y),ctx.at(n.x,n.y)));};
        }
        edge.static=context.static;edge.dynamic=context.dynamic;edge.at=shapeAt;return grid;
    }
    function ignoresLocalProjectile(p) {
        const note=p.skillData()?.note || root.$dataSkills?.[p._skillId]?.note || '';
        return /(?:^|\n)\s*fusionCollisionIgnore\s*:\s*(?:projectiles|all)\s*(?:$|\n)/i.test(note) || /<fusionCollisionIgnore\s*:\s*(?:projectiles|all)\s*>/i.test(note);
    }
    function impact(p,hit,start,end) {
        const t=hit.t;
        p._currentPosition={x:start.x+(end.x-start.x)*t,y:start.y+(end.y-start.y)*t};
        p.getCollider().setPositionXY(p._currentPosition.x,p._currentPosition.y,true);
        hits.add(p); p._executeNoContactHit();
    }
    function isLocalVisionFree(visor,end) {
        const index=active()?.vision;if(!index?.count)return true;
        const gm=root.$gameMap,a={type:'circle',x:(visor.x+.5)*gm.tileWidth(),y:(visor.y+.5)*gm.tileHeight(),radius:0};
        return !index.first(a,{...a,x:(end.x+.5)*gm.tileWidth(),y:(end.y+.5)*gm.tileHeight()});
    }
    function assertMapSource(mapId,data=root.$dataFusionCollisions) {
        const m=data?.maps[mapId];if(!m||!root.Utils?.isNwjs())return;
        const req=root.require||(typeof require==='function'?require:null);
        if(!req)throw Error('Fusion Collisioni: impossibile verificare il file della mappa nel playtest.');
        const fs=req('fs'),path=req('path'),crypto=req('crypto'),proc=req('process');
        const relative='data/Map'+String(mapId).padStart(3,'0')+'.json';
        const base=[root.nw?.App?.startPath,proc.cwd()].filter(Boolean).find(p=>fs.existsSync(path.join(p,relative)));
        if(!base||crypto.createHash('sha256').update(fs.readFileSync(path.join(base,relative))).digest('hex').toUpperCase()!==m.sourceMapHash.toUpperCase())
            throw Error(`Fusion Collisioni: Map${String(mapId).padStart(3,'0')} è cambiata dopo la pubblicazione. Rivalidare la bozza e ripubblicare da Studio.`);
    }
    function install() {
        if(installed) return; installed=true;
        if(!root.AAGridMapManager||!root.AACharMovementUtils||!root.AAProjectile) throw Error('Fusion Collisioni richiede Alpha ABS e Grid Free; caricarlo dopo i bridge di compatibilità.');
        root.$dataFusionCollisions=null;root.$dataFusionTilesetCollisions=null;
        root.DataManager._databaseFiles.push({name:'$dataFusionCollisions',src:'fusion/collisions.json'});
        root.DataManager._databaseFiles.push({name:'$dataFusionTilesetCollisions',src:'fusion/tileset-collisions.json'});
        const onLoad=root.DataManager.onLoad;
        root.DataManager.onLoad=function(object) { if(object===root.$dataFusionCollisions) {validate(object);invalidate();} if(object===root.$dataFusionTilesetCollisions){validateTilesets(object);tileCache=null;invalidate();} return onLoad.call(this,object); };
        const setup=root.Game_Map.prototype.setup;
        root.Game_Map.prototype.setup=function(mapId){assertMapSource(mapId);return setup.call(this,mapId);};
        function stateChanged(){
            // Time, rewards and combat variables request map refreshes too.
            // Only switches actually used by collision shapes change this mask;
            // tile-page geometry is checked after the ordinary map refresh.
            if(current)for(const [id,value] of current.conditionValues)if(root.$gameSwitches?.value(id)!==value){current=null;break;}
            if(root.$gameMap&&root.EMCollisionsManager?.IsMapHaveAnyCollision(root.$gameMap.mapId()))invalidate();
        }
        for(const proto of [root.Game_Switches?.prototype,root.Game_Variables?.prototype]){
            const change=proto?.onChange;if(change)proto.onChange=function(){stateChanged();return change.call(this);};
        }
        const refresh=root.Game_Map.prototype.refresh;
        root.Game_Map.prototype.refresh=function(...args){const result=refresh.apply(this,args);
            if(root.EMCollisionsManager?.IsMapHaveAnyCollision(this.mapId())||current&&tileGeometry(current)!==current.tileGeometry)invalidate();
            return result;};
        const passage=root.Game_Map.prototype.checkPassage;
        root.Game_Map.prototype.checkPassage=function(x,y,bit) {
            // GFM passes direction numbers as masks. Translate only inside its
            // terrain builder; callers using MZ's normal 1/2/4/8 stay untouched.
            if(terrainQuery){bit=({2:1,4:2,6:4,8:8})[bit]??bit;if(enhancerBlocked(x,y))return false;}
            const a=active();
            if(a?.ground.has(`${x},${y}`)&&this.isValid(x,y)&&bit>0&&bit<=15) {
                const protectedCell=a.protectedCells.has(`${x},${y}`)||a.protectedEventIds.some(id=>{const e=this.event(id);return e&&e._mapId===this.mapId()&&Math.floor(e.x)===x&&Math.floor(e.y)===y;});
                const flags=this.tilesetFlags();
                // Tile-events remain decisive. Ground replacement never removes doors or global region rules.
                if(!protectedCell&&!this.tileEventsXy(x,y).some(e=>(flags[e.tileId()]&16)===0)) return true;
            }
            if(terrainQuery&&a?.tileMasks.has(`${x},${y}`))return (a.tileMasks.get(`${x},${y}`)&bit)===0;
            return passage.call(this,x,y,bit);
        };
        // Page, bridge and tileset transitions invalidate the extra static mask too.
        for(const method of ['invalidateTilemapColliders','onNewMapIsLoaded']){
            const fn=root.AAMapCollisionsManager[method];root.AAMapCollisionsManager[method]=function(...args){current=null;enhancerCache=null;return terrainCall(fn,this,args);};
        }
        const terrain=root.AAMapCollisionsManager.getTilemapColliders;
        root.AAMapCollisionsManager.getTilemapColliders=function() {const original=terrainCall(terrain,this).filter(c=>!loopBorder(c)); return buildingGrid?original:original.concat(active()?.colliders||[]);};
        const getBody=root.AACharCollider.getFor,setupBody=root.AACharCollider.setupForCharacter,profiles=new WeakMap();
        function applyProfile(character){
            if(!character)return;
            const id=character.AABattler?.()?.actorId?.(),profile=root.$dataFusionCollisions?.actors?.[id]?.body,previous=profiles.get(character);
            if(profile){
                if(previous?.source!==profile||previous.collider!==character._aaCollider){
                    const collider=new root.AACollider({...profile,flag:'char'});character._aaCollider=collider;profiles.set(character,{source:profile,collider});
                }
            }else if(previous){profiles.delete(character);setupBody.call(root.AACharCollider,character);}
        }
        root.AACharCollider.setupForCharacter=function(character){const result=setupBody.call(this,character);applyProfile(character);return result;};
        root.AACharCollider.getFor=function(character){applyProfile(character);const c=getBody.call(this,character);if(c)owners.set(c,character);return c;};
        const collide=root.AAMapCollisionsManager.isCollideWithMovementObstacles;
        root.AAMapCollisionsManager.isCollideWithMovementObstacles=function(c,escape) {
            if(c&&(root.$gameMap.isLoopHorizontal()||root.$gameMap.isLoopVertical())){
                const owner=owners.get(c),context=navigationContext(owner),body=world(c);
                return outside(body)||!!periodicFirst(context.static,body)||!!periodicFirst(context.dynamic,body);
            }
            if(terrainCall(collide,this,[c,escape])) return true;
            const a=active();if(!c||!a||(!a.colliders.length&&!a.ground.size))return false;
            const end=world(c),owner=owners.get(c);
            if(outside(end))return true;
            const index=movementIndex(owner);if(!index?.count)return false;
            if(!owner)return !!index.first(end);
            const probe=cloneRaw(c);probe.setPositionXY(owner._realX,owner._realY,false);
            return !!index.first(world(probe),end);
        };
        for(const method of ['onNewMapIsLoaded','getMapGrid']) {
            const fn=root.AAGridMapManager[method];
            root.AAGridMapManager[method]=function(...args) {let result;buildingGrid=true;try{result=fn.apply(this,args);}finally{buildingGrid=false;}return method==='getMapGrid'?patchGrid(result,args[0]):result;};
        }
        const findPath=root.AAGridMapManager.findPath;
        root.AAGridMapManager.findPath=function(start,end,alternatives=false,character=null){
            const owner=character||(start instanceof root.Game_CharacterBase?start:null),mgr=root.AAGridMapManager;
            if(start&&end&&[start.x,start.y,end.x,end.y].every(Number.isFinite)&&(root.$gameMap.isLoopHorizontal()||root.$gameMap.isLoopVertical()))return loopPath(start,end,alternatives,owner);
            if(!owner||!start||!end||![start.x,start.y,end.x,end.y].every(Number.isFinite)||!root.AACharCollider.getFor(owner)||Math.abs(end.x-start.x)+Math.abs(end.y-start.y)>mgr.getMaxPathSearchDistance())return findPath.call(this,start,end,alternatives,character);
            const context=navigationContext(owner),hit=(a,b)=>context.static.first(a,b)||context.dynamic.first(a,b);
            const anchor=point=>{
                const body=context.atLogical(point);if(outside(body)||hit(body,body))return point;
                const gridPoint=mgr.convertMapPointToGridPoint(mgr.alignMapPointWithGrid(point)),candidates=[];
                for(let dy=-1;dy<=1;dy++)for(let dx=-1;dx<=1;dx++){
                    const x=gridPoint.x+dx,y=gridPoint.y+dy;if(x<0||y<0||x>=mgr.mapGridWidth()||y>=mgr.mapGridHeight())continue;
                    const p=mgr.alignGridPointWithMap(mgr.convertGridPointToMapPoint({x,y})),shape=context.at(x,y);
                    if(!outside(shape)&&!hit(body,shape))candidates.push({p,d:Math.hypot(p.x-point.x,p.y-point.y)});
                }
                candidates.sort((a,b)=>a.d-b.d);return candidates[0]?.p||point;
            };
            const actual=start===owner?{x:owner._realX,y:owner._realY}:start;
            return findPath.call(this,anchor(actual),anchor(end),alternatives,owner);
        };
        const canMove=root.AACharMovementUtils.isCharCanMoveTo;
        root.AACharMovementUtils.isCharCanMoveTo=function(character,point) {
            const c=root.AACharCollider.getFor(character),a=active();
            if(c&&(root.$gameMap.isLoopHorizontal()||root.$gameMap.isLoopVertical())){
                const ctx=navigationContext(character),probe=cloneRaw(c);probe.setPositionXY(point.x,point.y,false);const end=world(probe),start=world(c);
                return !outside(end)&&!periodicFirst(ctx.static,start,end)&&!periodicFirst(ctx.dynamic,start,end);
            }
            if(c&&a?.colliders.length) { const start=world(c),probe=cloneRaw(c); probe.setPositionXY(point.x,point.y,false); if(movementIndex(character).first(start,world(probe))) return false; }
            return canMove.call(this,character,point);
        };
        const applyLocation=root.AACharMovementUtils.applyLocation,translate=root.AACharMovementUtils.translateCharacterToPoint;
        root.AACharMovementUtils.applyLocation=function(character){
            const gm=root.$gameMap;if(gm?.isLoopHorizontal()&&(character._realX<0||character._realX>=gm.width()))character._realX=gm.roundX(character._realX);if(gm?.isLoopVertical()&&(character._realY<0||character._realY>=gm.height()))character._realY=gm.roundY(character._realY);return applyLocation.call(this,character);
        };
        if(translate)root.AACharMovementUtils.translateCharacterToPoint=function(character,point,...args){
            const gm=root.$gameMap,p={...point};if(gm.isLoopHorizontal())p.x=character._realX+gm.deltaX(gm.roundX(p.x),character._realX);if(gm.isLoopVertical())p.y=character._realY+gm.deltaY(gm.roundY(p.y),character._realY);
            if((gm.isLoopHorizontal()||gm.isLoopVertical())&&Math.hypot(p.x-character._realX,p.y-character._realY)<EPS){root.AACharMovementUtils.applyLocation(character);if(typeof args[2]==='function')args[2]();return;}
            return translate.call(this,character,p,...args);
        };
        // Native route movement keeps its normal passability/events/vehicles checks, then tests local bodies.
        const canPass=root.Game_CharacterBase.prototype.canPass;
        root.Game_CharacterBase.prototype.canPass=function(x,y,d) {
            if(!canPass.call(this,x,y,d)) return false;
            if(this.isThrough()||this.isDebugThrough?.()||this.isInVehicle?.()) return true;
            const a=active();if(!a||(!a.movement.count&&!a.ground.size))return true;
            const c=root.AACharCollider.getFor(this); if(!c) return true;
            const probe=cloneRaw(c),gm=root.$gameMap; probe.setPositionXY(x,y,false); const start=world(probe);
            probe.setPositionXY(gm.roundXWithDirection(x,d),gm.roundYWithDirection(y,d),false);
            const end=world(probe);return !outside(end)&&!movementIndex(this).first(start,end);
        };
        const position=root.AAProjectile.prototype._updatePosition;
        root.AAProjectile.prototype._updatePosition=function() {
            const index=active()?.projectiles;
            if(!index?.count || ignoresLocalProjectile(this)) return position.call(this);
            const start={...this._currentPosition},c=this.getCollider(),probe=cloneRaw(c); probe.setPositionXY(start.x,start.y,true); const a=world(probe);
            const result=position.call(this); if(this.isDisposed()) return result;
            const hit=index.first(a,world(this.getCollider())); if(hit) impact(this,hit,start,this._currentPosition); return result;
        };
        for(const method of ['_updateProjectileCollision','_updateFollowMode']) {
            const fn=root.AAProjectile.prototype[method]; root.AAProjectile.prototype[method]=function(...args){if(!hits.has(this)) return fn.apply(this,args);};
        }
        const mapHit=root.AAProjectile.prototype._updateHitWithMapObstacles;
        root.AAProjectile.prototype._updateHitWithMapObstacles=function() {
            if(hits.has(this)||this.isDisposed()) return;
            const hit=!ignoresLocalProjectile(this)&&active()?.projectiles.first(world(this.getCollider()));
            if(hit) return impact(this,hit,this._currentPosition,this._currentPosition);
            return mapHit.call(this);
        };
        const projectileColliders=root.AAMapProjectilesCollisionsManager.getTilemapCollidersForProjectiles;
        root.AAMapProjectilesCollisionsManager.getTilemapCollidersForProjectiles=function(){return projectileColliders.call(this).concat(active()?.projectileColliders||[]);};
        // AAVisionManager is private to Alpha's closure. Scope filtering to its two
        // exported vision callers; combat targeting, AOE and damage keep their native candidates.
        if(root.AATargetsManager) {
            let visionQuery=0;
            const targets=root.AATargetsManager.getAvailableTargetsInRadius;
            root.AATargetsManager.getAvailableTargetsInRadius=function(visor,...args){const found=targets.call(this,visor,...args);return visionQuery?found.filter(t=>isLocalVisionFree(visor,t)):found;};
            for(const [proto,method] of [[root.EnemyAI_FreeFlow?.prototype,'_updateVisionLine'],[root.Game_Follower?.prototype,'_aaAICondition_seeEnemy']]) {
                if(!proto?.[method])continue;const fn=proto[method];proto[method]=function(...args){visionQuery++;try{return fn.apply(this,args);}finally{visionQuery--;}};
            }
        }
        // Build the first navigation masks while Scene_Map is still loading,
        // so the first input frame does not pay the static grid allocation.
        const mapLoaded=root.Scene_Map?.prototype.onMapLoaded;
        if(mapLoaded)root.Scene_Map.prototype.onMapLoaded=function(...args){const result=mapLoaded.apply(this,args);prepareNavigation(root.$gamePlayer);return result;};
    }
    function prepareNavigation(owner=root.$gamePlayer){
        if(!owner||!active())return;
        return root.AAGridMapManager.findPath({x:owner._realX,y:owner._realY},{x:owner._realX,y:owner._realY},false,owner);
    }
    async function reload() {
        if(!root.Utils?.isNwjs()) throw Error('Ricaricamento collisioni disponibile nel playtest NW.js.');
        const response=await fetch('data/fusion/collisions.json?ziap='+Date.now(),{cache:'no-store'}); if(!response.ok) throw Error('Database collisioni non disponibile.');
        const data=validate(await response.json());
        const tilesResponse=await fetch('data/fusion/tileset-collisions.json?ziap='+Date.now(),{cache:'no-store'});if(!tilesResponse.ok)throw Error('Database Pixel-Free non disponibile.');
        const tiles=validateTilesets(await tilesResponse.json());assertMapSource(root.$gameMap.mapId(),data);root.$dataFusionCollisions=data;root.$dataFusionTilesetCollisions=tiles;tileCache=null;invalidate();return status();
    }
    function status() {const a=active();return {version:VERSION,schema:SCHEMA,mapId:root.$gameMap?.mapId(),tilesetId:root.$gameMap?.tilesetId(),shapes:a?.variant.shapes.length||0,tilesetShapes:a?.tilesetShapeCount||0,groundOverrides:a?.ground.size||0,cacheBuilds,draftHash:root.$dataFusionCollisions?.draftHash||null};}
    return {VERSION,SCHEMA,TILE_SCHEMA,validate,validateTilesets,resolveTileCell,Index,sweep,overlap,bounds,world,isLocalVisionFree,movementGroup,prepareNavigation,assertMapSource,install,invalidate,reload,status};
});
