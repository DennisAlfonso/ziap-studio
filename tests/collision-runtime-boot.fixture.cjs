module.exports = async function collisionRuntimeBootFixture() {
    const fs=require('fs'),crypto=require('crypto');
    if(!FHD.FusionCollisions||!$dataFusionCollisions||!DataManager._databaseFiles.some(f=>f.name==='$dataFusionCollisions'))throw Error('Bridge did not boot from the actual plugin registry');
    const source=fs.readFileSync('js/plugins/zenkaiDevPlugins/ZDP_FusionCollisions.js');
    if(!source.equals(fs.readFileSync(process.env.ZIAP_COLLISION_RUNTIME)))throw Error('Installed plugin differs from the verified source');
    DataManager.loadMapData(22);while(!DataManager.isMapLoaded())await new Promise(r=>setTimeout(r,10));
    $gameMap.setup(22);$gameMap._interpreter.clear();AACharCollider.setupForCharacter($gamePlayer);
    const status=FHD.FusionCollisions.status();
    if(status.shapes) {
        if(!status.draftHash)throw Error('Published resource lacks draft identity');
        $gamePlayer.locate((400-24)/48,(540-36)/48);$gamePlayer.setThrough(false);
        if(AACharMovementUtils.isCharCanMoveTo($gamePlayer,{x:(550-24)/48,y:$gamePlayer.y}))throw Error('The published fossa did not block the player');
        $gamePlayer.locate((600-24)/48,(540-36)/48);
        if(!AACharMovementUtils.isCharCanMoveTo($gamePlayer,{x:(650-24)/48,y:$gamePlayer.y}))throw Error('Published projectile wall blocked the player');
        $gamePlayer.locate((400-24)/48,(540-36)/48);
        const path=AAGridMapManager.findPath($gamePlayer,{x:(550-24)/48,y:$gamePlayer.y},false,$gamePlayer);
        if(!path.length)throw Error('No path around the published fossa');
        const original=$dataSkills.find(s=>s?.AASkill&&s.AASkill.gSpeed()>0).AASkill,skill=Object.create(original);
        skill.noPassRegions=[];skill.noPassTerrains=[];skill.gRange=()=>1000;skill.isInCertainPoint=()=>false;
        const p=new AAProjectile(skill,$gamePlayer);p.skillData=()=>skill;p._collider=new AACollider({type:'c',radius:2});
        p._currentPosition={x:(400-24)/48,y:(540-48)/48};p._startPosition={...p._currentPosition};p._targetPosition={x:1000,y:p._currentPosition.y};p._currentDirection={x:1,y:0};p._flySpeed=300/48;
        p._isHaveForbiddenRegions=false;p._isHaveForbiddenTerrainTags=false;p._collider.setPositionXY(p._currentPosition.x,p._currentPosition.y,true);
        let impacts=0;p._executeSkill=()=>impacts++;p.update();
        if(!p.isDisposed()||impacts!==1||Math.abs((p._currentPosition.x+.5)*48-618)>.001)throw Error('Published projectile wall was not applied');
        status.endToEnd={nativePublish:true,movementBlocked:true,projectileOnlyPassable:true,pathNodes:path.length,impactX:(p._currentPosition.x+.5)*48,impacts};
    }
    SceneManager.goto(Scene_Base);SceneManager.changeScene();
    return {results:[{name:'Installed bridge and database boot from real registry',...status}],runtimeSha256:crypto.createHash('sha256').update(source).digest('hex')};
};
