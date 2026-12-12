module.exports = async function collisionLoadNativeFixture(){
    const fs=require('fs'),crypto=require('crypto'),api=FHD.FusionCollisions,p=$gamePlayer,original=$dataFusionCollisions;
    DataManager.loadMapData(53);while(!DataManager.isMapLoaded())await new Promise(r=>setTimeout(r,10));$gameMap.setup(53);$gameMap._interpreter.clear();AACharCollider.setupForCharacter(p);p.setThrough(false);
    const place=(x,y)=>{p.locate(x,y);AACharMovementUtils.applyLocation(p);};
    let from=null,target=null;for(let y=2;y<$gameMap.height()-2&&!from;y+=3)for(let x=2;x<$gameMap.width()-2;x+=3){place(x,y);if(AAMapCollisionsManager.isCollideWithMovementObstacles(AACharCollider.getFor(p)))continue;
        for(const [dx,dy] of [[4,0],[0,4],[-1,4],[4,2]]){const q={x:x+dx,y:y+dy};if(AAGridMapManager.findPath(p,q,false,p).length){from={x,y};target=q;break;}}if(from)break;}
    if(!from)throw Error('No load-test origin');
    const baseline=AAGridMapManager.findPath(p,target,false,p);if(!baseline.length)throw Error('Load-test corridor is not valid');
    // Real MZ character bodies in the collision manager. This measures crowd
    // collision queries, not a complete combat/AI frame or a story simulation.
    const added=[];for(let i=0;i<40;i++){
        const c=new Game_Character();c._priorityType=1;c._realX=from.x+3+i%10;c._realY=from.y+5+Math.floor(i/10);c._x=c._realX;c._y=c._realY;
        c._aaCollider=new AACollider({type:'c',radius:10+(i%3)*2,dx:0,dy:4});c.page=()=>({});c.isABS=()=>false;c.eventId=()=>10000+i;
        $gameMap._events.push(c);added.push(c);
    }
    AAMapCollisionsManager.invalidateEventColliders();
    const shapes=[];for(let y=0;y<100;y++)for(let x=0;x<100;x++)shapes.push({id:`load-${x}-${y}`,label:'QA',channels:['movement','projectiles','vision'],shape:{type:'rect',x:1000+x*10,y:1000+y*10,width:2,height:2}});
    const id=p.AABattler().actorId(),profiles=[10,12,14,16].map(radius=>({body:{type:'c',radius,dx:0,dy:12}}));
    const record={width:$gameMap.width(),height:$gameMap.height(),tileWidth:48,tileHeight:48,sourceMapHash:crypto.createHash('sha256').update(fs.readFileSync('data/Map053.json')).digest('hex'),variants:{[$gameMap.tilesetId()]:{shapes,groundOverrides:[]}}};
    $dataFusionCollisions=api.validate({schema:api.SCHEMA,actors:{[id]:profiles[0]},maps:{53:record}});api.invalidate();
    const cold=[];for(const profile of profiles){$dataFusionCollisions.actors[id]=profile;const t=performance.now();api.prepareNavigation(p);cold.push(performance.now()-t);}
    const timings=[];let routes=0;for(let i=0;i<48;i++){
        $dataFusionCollisions.actors[id]=profiles[i%profiles.length];place(from.x,from.y);
        const t=performance.now(),route=AAGridMapManager.findPath(p,target,false,p);timings.push(performance.now()-t);if(route.length)routes++;
    }
    if(routes!==48)throw Error('Load-test lost a previously reachable route: '+routes);
    timings.sort((a,b)=>a-b);
    const result={mapId:53,shapes:10000,channels:3,additionalCharacterBodies:40,bodyProfiles:4,queries:48,routes,preparationMs:cold,
        warmMedianMs:timings[24],warmP95Ms:timings[45],warmMaxMs:timings[47],scope:'Collision/path queries, not full combat FPS'};
    $gameMap._events=$gameMap._events.filter(e=>!added.includes(e));$dataFusionCollisions=original;api.invalidate();SceneManager.goto(Scene_Base);SceneManager.changeScene();
    return{bridgeVersion:api.VERSION,results:[result],productionWrites:false};
};
