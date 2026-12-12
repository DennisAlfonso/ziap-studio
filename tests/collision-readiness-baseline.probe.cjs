// Audit probe, not a passing feature test: records the known 1.0.1 regression.
const fs = require('node:fs'), path = require('node:path');
const helper = require(path.resolve(__dirname, '../../Fusion-Hexella-Dive/tools/helpers/rmmz_gridfree_env.js'));
const {run,section,movement,alpha,warnings} = helper({mapId:29});
for (const name of ['AAMath','AAUtils','AACollisionsUtils'])
    run(section(alpha,`var ${name};`,`window['${name}'] = ${name};`));
run(section(movement,'var AACharMovementUtils;',"window['AACharMovementUtils'] = AACharMovementUtils;"));
run(`var player=actor(40,40);player.refresh=()=>{};$gamePlayer=player;$gameMap._commonEvents=[];
    var bodyless=actor(55,26);bodyless._aaCollider=null;
    $gameMap._tileEvents=[56,57,58,59,60].map(x=>({posNt:(px,py)=>px===x&&py===26,tileId:()=>149}));
    AAGridMapManager.onNewMapIsLoaded();`);
const nativeBeforeBridgeOwnerPathNodes=run('AAGridMapManager.findPath(bodyless,{x:61,y:26},false,bodyless).length');
run(`var Graphics={width:1920,height:1080},DataManager={_databaseFiles:[],onLoad(){}};
    function AAProjectile(){};
    for(const m of ['_updatePosition','_updateProjectileCollision','_updateFollowMode','_updateHitWithMapObstacles']) AAProjectile.prototype[m]=function(){};
    var AAMapProjectilesCollisionsManager={getTilemapCollidersForProjectiles:()=>[]};`);
run(fs.readFileSync(path.resolve(__dirname,'../src/ZiapStudio/Assets/CollisionPreview/ZDP_FusionCollisions.js'),'utf8'));
run("$dataFusionCollisions={schema:'fusion.collisions/v1',maps:{}};FHD.FusionCollisions.invalidate();");
const ownedPathNodes=run('AAGridMapManager.findPath(bodyless,{x:61,y:26},false,bodyless).length');
const genericPathNodes=run('AAGridMapManager.findPath({x:55,y:26},{x:61,y:26},false,null).length');
const result={source:'Actual MZ/Alpha/GridFree sections in native VM helper',mapId:29,
    nativeBeforeBridgeOwnerPathNodes,ownedPathNodes,genericPathNodes,
    regressionConfirmed:nativeBeforeBridgeOwnerPathNodes>0&&ownedPathNodes===0&&genericPathNodes>0,warnings};
if(process.argv[2])fs.writeFileSync(path.resolve(process.argv[2]),JSON.stringify(result,null,2)+'\n');
console.log(JSON.stringify(result));
