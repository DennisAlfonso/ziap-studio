// Read-only project audit: every position/switch change stays in this QA process.
module.exports = async function collisionReadinessFixture() {
    const bridge=FHD.FusionCollisions,p=$gamePlayer,results=[],benchmarks=[];
    const original=$dataFusionCollisions;
    const place=(character,x,y)=>{character.locate(x,y);AACharMovementUtils.applyLocation(character);};
    async function load(id){
        DataManager.loadMapData(id);while(!DataManager.isMapLoaded())await new Promise(r=>setTimeout(r,10));
        $gameMap.setup(id);$gameMap._interpreter.clear();AACharCollider.setupForCharacter(p);p.setThrough(false);
    }
    function seed(){
        for(let y=2;y<$gameMap.height()-2;y+=3)for(let x=2;x<$gameMap.width()-2;x+=3){place(p,x,y);if(!AAMapCollisionsManager.isCollideWithMovementObstacles(AACharCollider.getFor(p)))return{x,y};}
        throw Error('No free benchmark seed');
    }
    for(const id of [22,24,29,53,56]){
        await load(id);const from=seed();let target,path,cold;
        for(const [dx,dy] of [[4,0],[0,4],[-1,4],[4,2]]){
            target={x:from.x+dx,y:from.y+dy};if(!$gameMap.isValid(target.x,target.y))continue;
            const start=performance.now();path=AAGridMapManager.findPath(p,target,false,p);const ms=performance.now()-start;
            cold ??=ms;if(path.length)break;
        }
        if(!path?.length){benchmarks.push({mapId:id,width:$gameMap.width(),height:$gameMap.height(),scrollType:$dataMap.scrollType,routeFound:false,coldFirstMs:cold});continue;}
        const samples=[];
        for(let i=0;i<20;i++){const started=performance.now(),again=AAGridMapManager.findPath(p,target,false,p);samples.push(performance.now()-started);if(!again.length)throw Error('Repeated path query lost its route');}
        samples.sort((a,b)=>a-b);benchmarks.push({mapId:id,width:$gameMap.width(),height:$gameMap.height(),scrollType:$dataMap.scrollType,routeFound:true,nodes:path.length,coldFirstMs:cold,
            warmMedianMs:samples[10],warmP95Ms:samples[18],warmMaxMs:samples[19],samples:20});
    }
    await load(29);
    for(const id of [70,71,72,73,74])$gameSelfSwitches.setValue([29,id,'A'],true);$gameMap.refresh();place(p,40,40);
    const enemy=$gameMap.events().find(e=>e.page()&&e.isABS()&&!AACharCollider.getFor(e));
    if(!enemy)throw Error('No real bodyless ABS event available for the audit');
    const position={x:enemy._realX,y:enemy._realY};place(enemy,55,26);
    const target={x:61,y:26},owned=AAGridMapManager.findPath(enemy,target,false,enemy),generic=AAGridMapManager.findPath({x:55,y:26},target,false,null);
    const ownedGrid=AAGridMapManager.getMapGrid(enemy),genericGrid=AAGridMapManager.getMapGrid(null);
    results.push({name:'Bodyless ABS actor versus generic path on the same open bridge',eventId:enemy.eventId(),eventName:enemy.event().name,isABS:enemy.isABS(),hasMovementCollider:!!AACharCollider.getFor(enemy),
        ownedPathNodes:owned.length,genericPathNodes:generic.length,node:{x:225,y:106,ownedWalkable:ownedGrid.isWalkableAt(225,106),genericWalkable:genericGrid.isWalkableAt(225,106)},
        regressionConfirmed:owned.length===0&&generic.length>0});
    if(!owned.length||owned.length!==generic.length)throw Error('Bodyless ABS path regression: '+JSON.stringify(results.at(-1)));
    results.at(-1).regressionFixed=true;
    place(enemy,position.x,position.y);$dataFusionCollisions=original;bridge.invalidate();SceneManager.goto(Scene_Base);SceneManager.changeScene();
    return{results,benchmarks,bridgeVersion:bridge.VERSION,productionWrites:false};
};
