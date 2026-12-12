const assert = require('node:assert/strict'), fs = require('node:fs'), path = require('node:path');
const source = path.resolve(__dirname, '../src/ZiapStudio/Assets/CollisionPreview/ZDP_FusionCollisions.js');
const api = require(source);
const circle = {type:'circle',x:0,y:0,radius:2}, end = {...circle,x:20};
assert.equal(api.sweep(circle,end,{type:'rect',x:10,y:-5,width:1,height:10}), .4);
assert.equal(api.sweep(circle,end,{type:'circle',x:10,y:0,radius:2}), .3);
assert.equal(api.sweep({...circle,y:8},{...end,y:8},{type:'rect',x:10,y:-5,width:1,height:10}), null);
assert.equal(api.sweep({type:'rect',x:0,y:0,width:4,height:4},{type:'rect',x:20,y:0,width:4,height:4},{type:'circle',x:10,y:2,radius:2}), .2);
assert.equal(api.sweep(circle,{...end,y:20},{type:'rect',x:10,y:0,width:1,height:1}), null, 'Do not use a square expansion at rounded corners');
assert.throws(()=>api.validate({schema:'bad',maps:{}}));
const index = new api.Index([{id:'long',shape:{type:'rect',x:0,y:100,width:900,height:1}}]);
assert.equal(index.first({type:'circle',x:880,y:90,radius:2},{type:'circle',x:880,y:110,radius:2}).record.id, 'long');
const helper = require(path.resolve(process.argv[2] || '../Fusion-Hexella-Dive/tools/helpers/rmmz_gridfree_env.js'));
const {env, run, section, movement, alpha, warnings} = helper({mapId:22});
for (const name of ['AAMath','AAUtils','AACollisionsUtils']) run(section(alpha,`var ${name};`,`window['${name}'] = ${name};`));
run(`var Graphics={width:1920,height:1080};`);
run(section(movement,'var AACharMovementUtils;',"window['AACharMovementUtils'] = AACharMovementUtils;"));
run(`var DataManager={_databaseFiles:[],onLoad(){}};
    function AAProjectile(){}; AAProjectile.prototype._updatePosition=function(){};
    AAProjectile.prototype._updateProjectileCollision=function(){};AAProjectile.prototype._updateFollowMode=function(){};AAProjectile.prototype._updateHitWithMapObstacles=function(){};
    var AAMapProjectilesCollisionsManager={getTilemapCollidersForProjectiles:()=>[]};
`);
run(fs.readFileSync(source,'utf8'));
const make = (id,channels,shape) => ({id,label:id,channels,shape});
env.testData = {schema:api.SCHEMA,maps:{22:{width:25,height:25,tileWidth:48,tileHeight:48,sourceMapHash:'A'.repeat(64),variants:{13:{shapes:[
    make('wall',['movement'],{type:'rect',x:480,y:480,width:1,height:144}),
    make('projectile-only',['projectiles'],{type:'rect',x:620,y:480,width:1,height:144}),
    make('large-circle',['movement'],{type:'circle',x:930,y:900,radius:120})
],groundOverrides:[]}}}}};
run(`$dataFusionCollisions=FHD.FusionCollisions.validate(testData);FHD.FusionCollisions.invalidate();
    var player=actor((400-24)/48,(540-36)/48,{type:'c',radius:10,dx:0,dy:12});$gamePlayer=player;player.refresh=()=>{};$gameMap._commonEvents=[];
    AAGridMapManager.onNewMapIsLoaded();
`);
assert.equal(run(`AACharMovementUtils.isCharCanMoveTo(player,{x:(550-24)/48,y:player.y})`), false, 'Sweep must not tunnel through a one-pixel wall');
assert.equal(run(`AACharMovementUtils.isCharCanMoveTo(player,{x:(410-24)/48,y:player.y})`), true);
assert.equal(run(`(()=>{player.locate((600-24)/48,(540-36)/48);return AACharMovementUtils.isCharCanMoveTo(player,{x:(650-24)/48,y:player.y})})()`), true, 'Projectile-only walls must not block walking');
assert.equal(run(`(()=>{player.locate((1050-24)/48,(900-36)/48);let c=AACharCollider.getFor(player);return AAMapCollisionsManager.isCollideWithMovementObstacles(c)})()`), true, 'Circle far from anchor must remain in broad phase');
run(`player.locate((400-24)/48,(540-36)/48);`);
const result=run(`(()=>{let p=AAGridMapManager.findPath(player,{x:(550-24)/48,y:player.y},false,player);return JSON.stringify(p)})()`);
const route=JSON.parse(result);assert(route.length>0,'Detour must be found');
let last={type:'circle',x:400,y:540,radius:10};
for(const p of route) {
    const logical=run(`AAGridMapManager.alignGridPointWithMap({x:${p.x},y:${p.y}})`);
    const next={type:'circle',x:(logical.x+.5)*48,y:(logical.y+.5)*48+12,radius:10};
    assert.equal(api.sweep(last,next,env.testData.maps[22].variants[13].shapes[0].shape),null,'Path edges must be physically traversable');last=next;
}
// Repeated borrowed grids, alternating owners and full restoration must not leak masks.
assert.equal(JSON.parse(run(`JSON.stringify(AAGridMapManager.findPath(player,{x:(550-24)/48,y:player.y},false,player))`)).length,route.length);
run(`var big=actor(4,18,{type:'c',radius:24,dx:0,dy:12});big.refresh=()=>{};`);
assert.equal(run(`AAGridMapManager.getMapGrid(player).isWalkableAt(38,45)`),true);
assert.equal(run(`AAGridMapManager.getMapGrid(big).isWalkableAt(38,45)`),false,'Path mask must use the querying body');
assert.equal(run(`AAGridMapManager.getMapGrid(player).isWalkableAt(38,45)`),true,'A larger owner must not poison the next query');
run(`$gameMap.changeTileset(4);`);assert.equal(run(`FHD.FusionCollisions.status().shapes`),0);
run(`$gameMap.changeTileset(13);`);assert.equal(run(`FHD.FusionCollisions.status().shapes`),3);
run(`testData.maps[22].variants[13].shapes=[];FHD.FusionCollisions.invalidate();`);
assert.equal(run(`AACharMovementUtils.isCharCanMoveTo(player,{x:(550-24)/48,y:player.y})`),true);
// Inactive tile-event pages and tagged puzzle cells still own their ground.
run(`var inherited=[1,2,4,8].map(bit=>$gameMap.checkPassage(2,2,bit));
    $dataMap.events[100]={id:100,x:2,y:2,note:'',pages:[{image:{tileId:149}}]};
    testData.maps[22].variants[13].groundOverrides=[{x:2,y:2,channels:['movement']}];FHD.FusionCollisions.invalidate();`);
assert(run('inherited.some(v=>!v)'));
assert.equal(run(`JSON.stringify([1,2,4,8].map(bit=>$gameMap.checkPassage(2,2,bit)))`),run('JSON.stringify(inherited)'));
run(`$dataMap.events[100]={id:100,x:2,y:2,note:'<FusionPuzzle:weights>',pages:[{image:{tileId:0}}]};FHD.FusionCollisions.invalidate();`);
assert.equal(run(`JSON.stringify([1,2,4,8].map(bit=>$gameMap.checkPassage(2,2,bit)))`),run('JSON.stringify(inherited)'));
assert.deepEqual(warnings,[]);
const bridgeEnv=helper({mapId:29});
for(const name of ['AAMath','AAUtils','AACollisionsUtils'])bridgeEnv.run(bridgeEnv.section(bridgeEnv.alpha,`var ${name};`,`window['${name}'] = ${name};`));
bridgeEnv.run(bridgeEnv.section(bridgeEnv.movement,'var AACharMovementUtils;',"window['AACharMovementUtils'] = AACharMovementUtils;"));
bridgeEnv.run(`var Graphics={width:1920,height:1080},DataManager={_databaseFiles:[],onLoad(){}};
    function AAProjectile(){};for(const m of ['_updatePosition','_updateProjectileCollision','_updateFollowMode','_updateHitWithMapObstacles'])AAProjectile.prototype[m]=function(){};
    var AAMapProjectilesCollisionsManager={getTilemapCollidersForProjectiles:()=>[]};`);
bridgeEnv.run(fs.readFileSync(source,'utf8'));
bridgeEnv.run(`$dataFusionCollisions={schema:'fusion.collisions/v1',maps:{}};
    var player=actor(55,26,{type:'c',radius:10,dx:0,dy:12});player.refresh=()=>{};$gamePlayer=player;$gameMap._commonEvents=[];
    AAGridMapManager.onNewMapIsLoaded();`);
assert.equal(bridgeEnv.run('AAGridMapManager.getMapGrid(player).isWalkableAt(225,106)'),false,'Native raster must not leave the lower half of water walkable');
bridgeEnv.run(`$gameMap._tileEvents=[56,57,58,59,60].map(x=>({posNt:(px,py)=>px===x&&py===26,tileId:()=>149}));FHD.FusionCollisions.invalidate();
    var route=AAGridMapManager.findPath(player,{x:61,y:26},false,player);`);
assert(bridgeEnv.run('route.length>0'),'Body-safe anchors must allow a real bridge crossing near water edges');
const across=JSON.parse(bridgeEnv.run('JSON.stringify(route)'));
bridgeEnv.run('player.locate(40,40);AACharMovementUtils.applyLocation(player);var bodyless=actor(55,26);bodyless._aaCollider=null;');
const bodylessNodes=bridgeEnv.run('AAGridMapManager.findPath(bodyless,{x:61,y:26},false,bodyless).length');
assert.equal(bodylessNodes,24,'An ABS owner without a physical body must retain native grid-cell alignment');
assert.equal(bridgeEnv.run('AAGridMapManager.findPath({x:55,y:26},{x:61,y:26},false,null).length'),bodylessNodes);
bridgeEnv.run('player.locate(55,26);AACharMovementUtils.applyLocation(player);');
assert(bridgeEnv.run('AAGridMapManager.findPath(player,{x:61,y:26},false,player).length>0'),'Switching from fallback to a real body must not leak its mask');
for(const node of across){bridgeEnv.run(`var q=AAGridMapManager.alignGridPointWithMap({x:${node.x},y:${node.y}});`);assert.equal(bridgeEnv.run('AACharMovementUtils.isCharCanMoveTo(player,q)'),true);bridgeEnv.run('player.locate(q.x,q.y);AACharMovementUtils.applyLocation(player);');}
bridgeEnv.run('$gameMap._tileEvents=[];FHD.FusionCollisions.invalidate();');
assert.equal(bridgeEnv.run('AAGridMapManager.getMapGrid(player).isWalkableAt(225,106)'),false,'Retracting a bridge must invalidate the body mask');
assert.deepEqual(bridgeEnv.warnings,[]);
console.log(`Fusion runtime bridge: native GFM movement, body-aware path (${route.length} nodes), thin walls, large circles, channel isolation and cache invalidation passed.`);
