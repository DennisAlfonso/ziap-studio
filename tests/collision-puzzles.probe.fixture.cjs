module.exports = async function collisionPuzzleProbe() {
    const fs=require('fs'),crypto=require('crypto'),bridge=FHD.FusionCollisions,original=$dataFusionCollisions,results=[];
    const load=async id=>{DataManager.loadMapData(id);while(!DataManager.isMapLoaded())await new Promise(r=>setTimeout(r,10));$dataFusionCollisions={schema:bridge.SCHEMA,maps:{}};bridge.invalidate();$gameMap.setup(id);$gameMap._interpreter.clear();AACharCollider.setupForCharacter($gamePlayer);};
    const probe=(x,y)=>{
        $gamePlayer.locate(x,y-1/6);const collider=AACharCollider.getFor($gamePlayer),point=AAGridMapManager.convertMapPointToGridPoint(AAGridMapManager.alignMapPointWithGrid({x,y:y-1/6}));
        const blocked=AAMapCollisionsManager.isCollideWithMovementObstacles(collider);$gamePlayer.locate(2,2);
        const grid=AAGridMapManager.getMapGrid($gamePlayer);
        return {x,y,bits:[1,2,4,8].map(b=>$gameMap.checkPassage(x,y,b)),blocked,grid:grid.isWalkableAt(point.x,point.y)};
    };
    await load(29);
    const b=[70,71,72,73,74];for(const id of b)$gameSelfSwitches.setValue([29,id,'A'],false);for(let s=136;s<=140;s++)$gameSwitches.setValue(s,false);$gameMap.refresh();
    const capture=name=>results.push({name,mapId:$gameMap.mapId(),bridge:b.map(id=>({id,page:$gameMap.event(id)._pageIndex,through:$gameMap.event(id).isThrough(),tile:$gameMap.event(id).tileId()})),cells:b.map(id=>{const e=$gameMap.event(id);return probe(e.x,e.y);})});
    capture('Bridge hidden baseline');
    const map={width:$dataMap.width,height:$dataMap.height,tileWidth:48,tileHeight:48,sourceMapHash:crypto.createHash('sha256').update(fs.readFileSync('data/Map029.json')).digest('hex'),variants:{4:{shapes:[],groundOverrides:b.map(id=>{const e=$gameMap.event(id);return{x:e.x,y:e.y,channels:['movement']};})}}};
    $dataFusionCollisions=bridge.validate({schema:bridge.SCHEMA,maps:{29:map}});bridge.invalidate();capture('Bridge hidden local replacement');
    for(const id of b)$gameSelfSwitches.setValue([29,id,'A'],true);$gameMap.refresh();capture('Bridge visible local replacement');
    $dataFusionCollisions={schema:bridge.SCHEMA,maps:{}};bridge.invalidate();capture('Bridge visible baseline');
    for(const s of [136,137,138,139,140]){
        const ids=s===136?[12,13,14,15,16,17]:s===137?[19,20,21,22,23,24]:s===138?[25,26]:s===139?[51,52,53,54,55,56,57]:[63,64,65,66,67,68];
        for(const open of [false,true]){$gameSwitches.setValue(s,open);$gameMap.refresh();results.push({name:'Door baseline',switch:s,open,events:ids.filter(id=>$gameMap.event(id)).map(id=>{const e=$gameMap.event(id);return {id,page:e._pageIndex,tile:e.tileId(),priority:e._priorityType,body:!!AACharCollider.getFor(e),...probe(e.x,e.y)};})});}
    }
    await load(24);for(const on of [false,true]){$gameSwitches.setValue(127,on);$gameMap.refresh();for(const id of [6,10,12]){const e=$gameMap.event(id);for(const used of [false,true]){$gameSelfSwitches.setValue([24,id,'A'],used);$gameMap.refresh();results.push({name:'Weight extension baseline',on,used,id,page:e._pageIndex,tile:e.tileId(),priority:e._priorityType,through:e.isThrough(),body:!!AACharCollider.getFor(e),...probe(e.x,e.y)});}}}
    $dataFusionCollisions=original;bridge.invalidate();SceneManager.goto(Scene_Base);SceneManager.changeScene();return {results};
};
