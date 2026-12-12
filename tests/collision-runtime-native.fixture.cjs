module.exports = async function collisionRuntimeNativeFixture() {
    const fs = require('fs'), crypto = require('crypto');
    const source = fs.readFileSync(process.env.ZIAP_COLLISION_RUNTIME, 'utf8');
    const check = (v, message) => { if (!v) throw Error(message); };
    const results = [];
    if (!window.FHD?.FusionCollisions) (0,eval)(source);
    const bridge = FHD.FusionCollisions;
    DataManager.loadMapData(22);
    while (!DataManager.isMapLoaded()) await new Promise(resolve=>setTimeout(resolve,10));
    // Keep the published resource untouched: every test layout lives in memory.
    const originalData = $dataFusionCollisions;
    $dataFusionCollisions = bridge.validate({schema:bridge.SCHEMA,maps:{}}); bridge.invalidate();
    $gameMap.setup(22);$gameMap._interpreter.clear();$gameTemp.clearDestination();
    AACharCollider.setupForCharacter($gamePlayer);$gamePlayer.setThrough(false);
    const tileSize = $gameMap.tileWidth();
    const baseline = {terrain:AAMapCollisionsManager.getTilemapColliders().length,grid:AAGridMapManager.getMapGrid($gamePlayer).nodes.map(row=>row.map(n=>n.walkable)),speed:$gamePlayer.realMoveSpeed()};
    const shape = (id,channels,geometry)=>({id,label:id,channels,shape:geometry});
    const variant = {shapes:[
        shape('fossa',['movement'],{type:'rect',x:480,y:480,width:1,height:144}),
        shape('solo-proiettili',['projectiles'],{type:'rect',x:620,y:480,width:1,height:144}),
        shape('solo-visione',['vision'],{type:'rect',x:700,y:480,width:1,height:144}),
        shape('cerchio-largo',['movement'],{type:'circle',x:930,y:900,radius:120})
    ],groundOverrides:[]};
    const mapHash=crypto.createHash('sha256').update(fs.readFileSync('data/Map022.json')).digest('hex');
    const data = {schema:bridge.SCHEMA,maps:{22:{width:25,height:25,tileWidth:48,tileHeight:48,sourceMapHash:mapHash,variants:{13:variant}}}};
    $dataFusionCollisions=bridge.validate(data);bridge.invalidate();
    bridge.assertMapSource(22);
    let staleRejected=false;try{bridge.assertMapSource(22,{maps:{22:{sourceMapHash:'0'.repeat(64)}}});}catch{staleRejected=true;}check(staleRejected,'Stale published map identity accepted');
    function place(x,y) {$gamePlayer.locate((x-24)/48,(y-36)/48);AACharCollider.getFor($gamePlayer);}
    function target(x,y) {return {x:(x-24)/48,y:(y-36)/48};}
    place(400,540);
    check(!AACharMovementUtils.isCharCanMoveTo($gamePlayer,target(550,540)),'Fast body probe tunneled through a 1px wall');
    let collisions=0;
    for(let i=0;i<200;i++) AACharMovementUtils.translateCharacterToPoint($gamePlayer,target(550,540),true,1,null,true,()=>collisions++);
    const stopped=bridge.world(AACharCollider.getFor($gamePlayer));
    check(stopped.x>400&&stopped.x+stopped.radius<480&&collisions>0,'Native pixel translation did not stop at the fossa');
    check(!Number.isInteger($gamePlayer._realX),'Movement is no longer fractional');
    results.push({name:'Native pixel movement',stoppedCenter:stopped.x,radius:stopped.radius,collisions,speedUnchanged:$gamePlayer.realMoveSpeed()===baseline.speed});
    place(600,540);
    for(let i=0;i<100;i++) AACharMovementUtils.translateCharacterToPoint($gamePlayer,target(650,540),true,1,null,true,()=>{throw Error('Projectile-only wall blocked the player');});
    check(Math.abs(bridge.world(AACharCollider.getFor($gamePlayer)).x-650)<.01,'Player did not traverse projectile-only wall');
    results.push({name:'Movement/projectile channels separate',passed:true});
    place(400,540);
    const path=AAGridMapManager.findPath($gamePlayer,target(550,540),false,$gamePlayer);
    check(path.length>0,'No path around local fossa');
    let previous={type:'circle',x:400,y:540,radius:10};
    for(const p of path){const q=AAGridMapManager.alignGridPointWithMap(p),next={type:'circle',x:(q.x+.5)*48,y:(q.y+.5)*48+12,radius:10};check(bridge.sweep(previous,next,variant.shapes[0].shape)===null,'Path edge intersects local fossa');previous=next;}
    // Drive the original translation routine along every computed waypoint.
    for(const p of path){const q=AAGridMapManager.alignGridPointWithMap(p);for(let i=0;i<250&&Math.hypot($gamePlayer._realX-q.x,$gamePlayer._realY-q.y)>.0001;i++)AACharMovementUtils.translateCharacterToPoint($gamePlayer,q,true,1,null,true,()=>{throw Error('Computed path not physically traversable');});}
    const reached=bridge.world(AACharCollider.getFor($gamePlayer));check(reached.x>490,'Path follower failed to get around wall');
    results.push({name:'Native path and pixel traversal agree',nodes:path.length,reachedCenter:reached});
    // Projectile tests use real AAProjectile update/disposal, replacing only damage execution with a counter.
    const originalSkill=$dataSkills.find(s=>s?.AASkill&&s.AASkill.gSpeed()>0)?.AASkill;
    check(originalSkill,'No native projectile skill available');
    function projectile(x,y,speed,note='') {
        const skill=Object.create(originalSkill);skill.note=note;skill.noPassRegions=[];skill.noPassTerrains=[];
        skill.gSpeed=()=>speed;skill.gRange=()=>1000;skill.isInCertainPoint=()=>false;skill.getPiercePower=()=>99;
        const p=new AAProjectile(skill,$gamePlayer);p.skillData=()=>skill;
        p._collider=new AACollider({type:'c',radius:2,flag:'projectile'});
        p._currentPosition={x:(x-24)/48,y:(y-48)/48};p._startPosition={...p._currentPosition};p._targetPosition={x:p._currentPosition.x+1000,y:p._currentPosition.y};p._currentDirection={x:1,y:0};p._flySpeed=speed/48;
        p._collider.setPositionXY(p._currentPosition.x,p._currentPosition.y,true);p._isHaveForbiddenRegions=false;p._isHaveForbiddenTerrainTags=false;
        p._nextCheckFrame=3;p._outOfScreenCheckTimer=0;p.impactCount=0;p.targetChecks=0;p._executeSkill=()=>p.impactCount++;
        p._updateHitWithEntitiesAndEvents=()=>p.targetChecks++;
        return p;
    }
    const shot=projectile(400,540,150);shot.update();check(!shot.isDisposed()&&shot.impactCount===0,'Fossa stopped a projectile');
    const fast=projectile(400,540,300);fast.update();const hit=fast.currentPositionOnMap();
    check(fast.isDisposed()&&fast.impactCount===1&&fast.targetChecks===0,'Fast projectile did not stop exactly once before target checks');
    check(Math.abs((hit.x+.5)*48-618)<.001,'Projectile impact did not use nearest swept contact');fast.update();check(fast.impactCount===1,'Disposed projectile hit twice');
    const ignore=projectile(600,540,50,'fusionCollisionIgnore: projectiles');ignore.update();check(!ignore.isDisposed(),'Skill ignore tag failed');
    const visionShot=projectile(650,540,100);visionShot.update();check(!visionShot.isDisposed(),'Vision-only wall stopped projectile');
    results.push({name:'Native projectiles, no forbidden regions, 1px swept wall',fossaPasses:true,impactCenterX:(hit.x+.5)*48,impactCount:fast.impactCount,pierceBudgetUnchanged:fast._piercedTargetsLeft===99,explicitIgnore:true,visionPasses:true});
    const visor={x:(400-24)/48,y:(540-24)/48,isMyEnemy:()=>true,AAModel:()=>({noPassVisionRegions:[],noPassVisionTerrains:[]})};
    check(bridge.isLocalVisionFree(visor,{x:(550-24)/48,y:visor.y}),'Fossa blocked vision');
    check(!bridge.isLocalVisionFree(visor,{x:(800-24)/48,y:visor.y}),'Vision-only wall did not block sight');
    let seen=0;const flow=Object.create(EnemyAI_FreeFlow.prototype);flow.char=()=>visor;flow.model=()=>({gViewRadius:()=>100});flow._onSeeTarget=()=>seen++;
    const collect=AATargetsManager.collectAllABSEntitiesOnMap;
    let candidates=[{x:(550-24)/48,y:visor.y,aaIsHaveExtendedHitBoxes:()=>false}];
    AATargetsManager.collectAllABSEntitiesOnMap=()=>candidates;
    try {
        flow._isTargetInViewRadius=true;flow._checkTargetInRangeTimer=1;flow._updateVisionLine();check(seen===1,'Native enemy vision caller lost free target');
        candidates=[{x:(800-24)/48,y:visor.y,aaIsHaveExtendedHitBoxes:()=>false}];flow._checkTargetInRangeTimer=1;flow._updateVisionLine();check(seen===1,'Native enemy vision caller ignored vision wall');
        check(AATargetsManager.getAvailableTargetsInRadius(visor,100).length===1,'Vision filtering leaked into combat targeting');
    } finally {AATargetsManager.collectAllABSEntitiesOnMap=collect;}
    results.push({name:'Vision channel separate and native enemy vision caller',passed:true});
    place(1050,900);check(AAMapCollisionsManager.isCollideWithMovementObstacles(AACharCollider.getFor($gamePlayer)),'Large circle missed away from anchor');
    $gameMap.changeTileset(4);check(bridge.status().shapes===0,'Wrong active tileset used');$gameMap.changeTileset(13);check(bridge.status().shapes===4,'Tileset cache did not restore');
    results.push({name:'Large circle and active tileset',passed:true});
    // Open one inherited interior wall tile; preserve an event tile and an outside-map boundary.
    const cell=AAMapCollisionsManager.getTilemapColliders().find(c=>!c._ziapCollisionId&&Math.round(c.x()+.5)>1&&Math.round(c.y()+1)>1&&Math.round(c.x()+.5)<23&&Math.round(c.y()+1)<23);
    check(cell,'No interior inherited tile found');const cx=Math.round(cell.x()+.5),cy=Math.round(cell.y()+1);
    const before=[1,2,4,8].map(bit=>$gameMap.checkPassage(cx,cy,bit));check(before.includes(false),'Test cell is not inherited blocking ground');
    variant.groundOverrides=[{x:cx,y:cy,channels:['movement']},{x:0,y:0,channels:['movement']}];bridge.invalidate();
    check([1,2,4,8].every(bit=>$gameMap.checkPassage(cx,cy,bit)),'Ground replacement did not open tile flags');
    check(!AAMapCollisionsManager.getTilemapColliders().some(c=>!c._ziapCollisionId&&Math.abs(c.x()+.5-cx)<.001&&Math.abs(c.y()+1-cy)<.001),'Ground collider remained after invalidation');
    check(!AAGridMapManager.getMapGrid($gamePlayer).isWalkableAt(0,0),'Path grid erased outer body boundary');
    const originalTileEvents=$gameMap.tileEventsXy;const flags=$gameMap.tilesetFlags();const blockedTile=flags.findIndex(f=>(f&16)===0&&(f&15)===15);
    $gameMap.tileEventsXy=function(x,y){return x===cx&&y===cy?[{tileId:()=>blockedTile}]:originalTileEvents.call(this,x,y);};
    check(!$gameMap.checkPassage(cx,cy,1),'Ground override erased a tile-event');$gameMap.tileEventsXy=originalTileEvents;
    place(20,20);check(!AACharMovementUtils.isCharCanMoveTo($gamePlayer,target(-5,20)),'Ground override erased outer boundary');
    variant.groundOverrides=[];bridge.invalidate();check(JSON.stringify([1,2,4,8].map(bit=>$gameMap.checkPassage(cx,cy,bit)))===JSON.stringify(before),'Inheritance restore failed');
    results.push({name:'Ground replacement, event protection, bounds and restore',cell:{x:cx,y:cy},passed:true});
    // No authored variant on another map: native geometry must stay untouched.
    $dataFusionCollisions={schema:bridge.SCHEMA,maps:{}};bridge.invalidate();
    check(AAMapCollisionsManager.getTilemapColliders().length===baseline.terrain,'Removing local data did not restore native terrain');
    const restoredGrid=AAGridMapManager.getMapGrid($gamePlayer).nodes.map(row=>row.map(n=>n.walkable));
    check(JSON.stringify(restoredGrid)===JSON.stringify(baseline.grid),'Removing local data did not restore native path grid');
    check($gamePlayer.realMoveSpeed()===baseline.speed,'Player movement speed changed');
    $dataFusionCollisions=originalData;bridge.invalidate();
    SceneManager.goto(Scene_Base);SceneManager.changeScene();
    return {results,baseline:{terrain:baseline.terrain,gridSize:AAGridMapManager.gridSize(),speed:baseline.speed},bridgeVersion:bridge.VERSION,
        runtimeSha256:crypto.createHash('sha256').update(source).digest('hex'),temporaryLayouts:true};
};
