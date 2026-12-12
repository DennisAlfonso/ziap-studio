module.exports = async function collisionCompatNativeFixture(){
    const fs=require('fs'),crypto=require('crypto'),api=FHD.FusionCollisions,p=$gamePlayer,original=$dataFusionCollisions,results=[];let assertions=0;
    const check=(v,m)=>{assertions++;if(!v)throw Error(m);};
    function place(x,y){AAPathMover.stopMoveByPath(p);p.locate(x,y);AACharMovementUtils.applyLocation(p);p.setThrough(false);}
    async function load(id){$dataFusionCollisions={schema:api.SCHEMA,maps:{}};api.invalidate();DataManager.loadMapData(id);while(!DataManager.isMapLoaded())await new Promise(r=>setTimeout(r,10));$gameMap.setup(id);$gameMap._interpreter.clear();AACharCollider.setupForCharacter(p);}
    function local(shapes,groundOverrides=[]){const id=$gameMap.mapId();$dataFusionCollisions=api.validate({schema:api.SCHEMA,maps:{[id]:{width:$gameMap.width(),height:$gameMap.height(),tileWidth:48,tileHeight:48,
        sourceMapHash:crypto.createHash('sha256').update(fs.readFileSync(`data/Map${String(id).padStart(3,'0')}.json`)).digest('hex'),variants:{[$gameMap.tilesetId()]:{shapes,groundOverrides}}}}});api.invalidate();}
    await load(22);place((400-24)/48,(540-36)/48);
    const target={x:(550-24)/48,y:p._realY};check(AACharMovementUtils.isCharCanMoveTo(p,target),'Fixture corridor must be inherited-free');
    const shape={id:'category',label:'Fossa giocatore',channels:['movement'],movementGroups:['player'],shape:{type:'rect',x:480,y:480,width:1,height:144}};
    local([shape]);check(!AACharMovementUtils.isCharCanMoveTo(p,target),'Player must meet player-only wall');
    p._fusionCollisionGroup='enemies';check(AACharMovementUtils.isCharCanMoveTo(p,target),'Enemy group must ignore player-only wall');
    check(AAGridMapManager.findPath(p,target,false,p).length>0,'Enemy group retains path through player-only wall');
    p._fusionCollisionGroup='flying';check(AACharMovementUtils.isCharCanMoveTo(p,target),'Flying group ignores this local pit');delete p._fusionCollisionGroup;
    const switchId=$dataSystem.switches.length-1;shape.condition={switchId,value:true};$gameSwitches.setValue(switchId,false);local([shape]);
    check(AACharMovementUtils.isCharCanMoveTo(p,target),'OFF condition removes obstacle');$gameSwitches.setValue(switchId,true);
    check(!AACharMovementUtils.isCharCanMoveTo(p,target),'ON condition takes effect without reloading map');
    $gameSwitches.setValue(switchId,false);check(AACharMovementUtils.isCharCanMoveTo(p,target),'Retraction clears cached navigation/local geometry');
    const id=p.AABattler().actorId();$dataFusionCollisions.actors={[id]:{body:{type:'c',radius:12,dx:0,dy:12}}};api.invalidate();
    check(Math.abs(AACharCollider.getFor(p).config.radius*48-12)<1e-8,'Actor profile must apply physically');
    delete $dataFusionCollisions.actors[id];api.invalidate();check(Math.abs(AACharCollider.getFor(p).config.radius*48-10)<1e-8,'Removing profile restores inherited body');
    results.push({name:'Movement categories, switch activation, actor assignment and restoration',passed:true});
    await load(59);let directional=null;
    for(let y=0;y<$gameMap.height()&&!directional;y++)for(let x=0;x<$gameMap.width();x++)if(!$gameMap.checkPassage(x,y,1)&&[2,4,8].every(bit=>$gameMap.checkPassage(x,y,bit))){directional={x,y};break;}
    check(!!directional,'Expected real down-only tile on Map059');
    const probe=new AACollider({type:'c',radius:2,dx:0,dy:0});probe.setPositionXY(directional.x,directional.y,false);
    check(AAMapCollisionsManager.getTilemapColliders().some(c=>api.overlap(api.world(probe),api.world(c))),'Down-only restriction must generate physical terrain');
    check($gameMap.checkPassage(directional.x,directional.y,2),'Normal MZ left-bit query must remain unmodified');
    results.push({name:'Map059 MZ mask translation is scoped to GFM',cell:directional,passed:true});
    await load(1);const enhancer=EMCollisionsManager.GetCollisionsDataForMapOnlyWithVisibleLayers(1);
    check(enhancer.length>0,'Expected native visible MapEnhancer records on Map001');
    for(const entry of enhancer){const b=new AACollider({type:'c',radius:2,dx:0,dy:0});b.setPositionXY(entry.position.x,entry.position.y,false);check(AAMapCollisionsManager.getTilemapColliders().some(c=>api.overlap(api.world(b),api.world(c))),'Visible MapEnhancer cell must exist in physical terrain');}
    const nativeLayerCondition=EMLayersManager.IsLayerConditionTrue;
    EMLayersManager.IsLayerConditionTrue=function(layer,...args){return layer===0?$gameSwitches.value(switchId):nativeLayerCondition.call(this,layer,...args);};
    const layerProbe=new AACollider({type:'c',radius:2,dx:0,dy:0});layerProbe.setPositionXY(13,9,false);
    const hasLayerTerrain=()=>AAMapCollisionsManager.getTilemapColliders().some(c=>api.overlap(api.world(layerProbe),api.world(c)));
    $gameSwitches.setValue(switchId,false);$gameMap.refresh();check(!hasLayerTerrain(),'Hidden MapEnhancer layer must release inherited-free ground');
    $gameSwitches.setValue(switchId,true);$gameMap.refresh();check(hasLayerTerrain(),'Visible MapEnhancer layer must invalidate and restore terrain');
    EMLayersManager.IsLayerConditionTrue=nativeLayerCondition;
    results.push({name:'Map001 native MapEnhancer visible-layer integration',cells:enhancer.map(e=>e.position),visibilityRefresh:true,passed:true});
    await load(56);let seam=null;const seamCandidates=[];
    for(let x=1;x<$gameMap.width()-1;x++){
        const from={x,y:$gameMap.height()-1.5},to={x,y:.5};place(from.x,from.y);
        const fromFree=AACharMovementUtils.isCharCanMoveTo(p,from),toFree=AACharMovementUtils.isCharCanMoveTo(p,to);
        const path=fromFree&&toFree?AAGridMapManager.findPath(p,to,false,p):[];seamCandidates.push({x,fromFree,toFree,nodes:path.length});if(path.length&&path.length<20){seam={from,to,path};break;}
    }
    // The real Map056 has a completely solid top row. Preserve that boundary;
    // exercise wrapping in an explicitly authored, process-local QA corridor.
    check(!seam,'The inherited solid top edge of Map056 must remain blocked');
    const corridor=[];for(const x of [13,14,15])for(const y of [0,1,15,16])corridor.push({x,y,channels:['movement']});local([],corridor);
    const from={x:14,y:15.5},to={x:14,y:.5};place(from.x,from.y);
    const path=AAGridMapManager.findPath(p,to,false,p);seam={from,to,path};
    check(path.length>0&&path.length<20,'Authored QA corridor must produce a short wrapped path: '+path.length);
    place(seam.from.x,seam.from.y);const aligned=seam.path.map(q=>AAGridMapManager.alignGridPointWithMap(q));
    for(const q of aligned){check(AACharMovementUtils.isCharCanMoveTo(p,q),'Every seam waypoint must be physically reachable');p._realX=q.x;p._realY=q.y;AACharMovementUtils.applyLocation(p);}
    place(seam.from.x,seam.from.y);AAPathMover.startMoveByPath(p,aligned);let frames=0,wrapped=false,previous=p._realY;
    while(AAPathMover.isHavePathFor(p)&&frames++<1000){AAPathMover.updateMoveByPathFor(p);if(Math.abs(p._realY-previous)>8)wrapped=true;previous=p._realY;check(p._realY>=0&&p._realY<$gameMap.height(),'Position remains in canonical map period');}
    check(!AAPathMover.isHavePathFor(p)&&wrapped,'Native path mover must finish a real wrapped crossing: '+JSON.stringify({frames,wrapped,x:p._realX,y:p._realY,active:AAPathMover.isHavePathFor(p),aligned}));
    check(Math.abs($gameMap.deltaY(p._realY,seam.to.y))<.5,'Wrapped route reaches its destination');
    results.push({name:'Map056 vertical seam, continuous collision and native path following',inheritedSeamBlocked:true,processLocalQACorridor:true,from:seam.from,to:seam.to,nodes:seam.path.length,frames,wrapped,passed:true});
    $dataFusionCollisions=original;delete p._fusionCollisionGroup;api.invalidate();SceneManager.goto(Scene_Base);SceneManager.changeScene();
    return{bridgeVersion:api.VERSION,results,assertions,productionWrites:false};
};
