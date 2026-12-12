module.exports = async function fusionMapsNativeFixture() {
    const check=(v,m)=>{if(!v)throw Error(m);},results=[];
    const wait=ms=>new Promise(r=>setTimeout(r,ms));
    async function transfer(id) {
        $gamePlayer.reserveTransfer(id,3,3,2,0);SceneManager.goto(Scene_Map);
        for(let i=0;i<600;i++) {
            SceneManager.updateMain();
            if(SceneManager._scene instanceof Scene_Map&&SceneManager._scene.isActive()&&$gameMap.mapId()===id)return;
            await wait(10);
        }
        throw Error('Transfer timeout '+id);
    }
    await transfer(22);
    const api=FHD.FusionMaps,plan=api.planFor(),scene=SceneManager._scene,sprites=scene._spriteset;
    check(plan?.sources.length===3,'Three source tilesets must load');
    check($gameMap.tileId(5,3,2)>=8192,'Extended tile reference missing');
    check(!$gameMap.checkPassage(5,3,1),'External wall is passable');
    check($gameMap.checkPassage(6,3,1),'Star decoration must inherit floor');
    check($gameMap.terrainTag(10,3)>0,'External terrain tag not propagated');
    check($gameMap.event(1).tileId()===1,'Native event tile was remapped');
    check(sprites._characterSprites.some(s=>s._character.eventId?.()===1&&s._tileId===1),'Native event sprite missing');
    for(let i=0;i<5;i++){SceneManager.updateMain();Graphics.app.render();}
    check(sprites._tilemap._lowerLayer.children.length>0&&sprites._tilemap._upperLayer.children.length>0,'Lower/upper source batches empty');
    check(sprites._lightmask?._maskBitmap,'Community Lighting mask missing');
    results.push({name:'Multi-source rendering, native event and lighting',sources:plan.sources.map(s=>s.id),lower:sprites._tilemap._lowerLayer.children.length,upper:sprites._tilemap._upperLayer.children.length,terrain:$gameMap.terrainTag(10,3)});
    const terrain=AAMapCollisionsManager.getTilemapColliders();check(terrain.length>0,'Alpha terrain missing');
    AACharCollider.setupForCharacter($gamePlayer);$gamePlayer.setThrough(false);
    $gamePlayer.locate(4,3);AACharCollider.getFor($gamePlayer);
    check(!AACharMovementUtils.isCharCanMoveTo($gamePlayer,{x:5,y:3}),'Alpha walked through external wall');
    check(AACharMovementUtils.isCharCanMoveTo($gamePlayer,{x:4,y:4}),'Native floor unexpectedly blocked');
    const route=AAGridMapManager.findPath($gamePlayer,{x:6,y:3},false,$gamePlayer);
    check(route.length>0,'Alpha path around external wall missing');
    results.push({name:'Alpha movement and path',colliders:terrain.length,pathNodes:route.length});
    const tilemap=sprites._tilemap,rt=PIXI.RenderTexture.create({width:960,height:720});
    const frame=()=>{Graphics.app.renderer.render(tilemap,rt);return Graphics.app.renderer.extract.canvas(rt).toDataURL();};
    tilemap.origin.set(8*48,7*48);tilemap.animationCount=0;tilemap.animationFrame=0;tilemap.refresh();
    const first=frame();tilemap.animationFrame=1;tilemap.refresh();
    check(first!==frame(),'External A1 animation frame did not change');rt.destroy(true);
    tilemap.origin.set($gameMap.displayX()*48,$gameMap.displayY()*48);
    results.push({name:'A1 external animation',changed:true});
    // The alternate texture backend must preserve MZ's rectangle composition pixel for pixel.
    const nativeData=JSON.parse(require('fs').readFileSync('data/Map022.json','utf8')).data,area=$gameMap.width()*$gameMap.height();
    nativeData[2*$gameMap.width()+2]=2095;nativeData[4*area+3*$gameMap.width()+3]=15;
    nativeData[2*area+5*$gameMap.width()+5]=48;
    const primary=$dataTilesets[13],table=primary.flags.findIndex((f,id)=>id>=2816&&id<4352&&(f&128)!==0);
    if(table>=0)nativeData[area+2*$gameMap.width()+4]=table;
    const comparisonPlan={sources:[primary],flags:primary.flags},nativeTiles=new Tilemap(),multiTiles=api.createTilemap(comparisonPlan);
    for(const t of [nativeTiles,multiTiles]){t.width=960;t.height=720;t.setData($gameMap.width(),$gameMap.height(),nativeData);t.flags=primary.flags;t.animationFrame=0;}
    nativeTiles.setBitmaps(tilemap._banks[0]);api.configureTilemap(multiTiles,comparisonPlan,n=>ImageManager.loadTileset(n));
    const compareTexture=PIXI.RenderTexture.create({width:960,height:720}),renderer=Graphics.app.renderer;
    renderer.render(nativeTiles,compareTexture);const pixelsA=renderer.extract.pixels(compareTexture);
    require('fs').writeFileSync('comparison-native.png',Buffer.from(renderer.extract.canvas(compareTexture).toDataURL().split(',')[1],'base64'));
    renderer.render(multiTiles,compareTexture);const pixelsB=renderer.extract.pixels(compareTexture);
    require('fs').writeFileSync('comparison-multi.png',Buffer.from(renderer.extract.canvas(compareTexture).toDataURL().split(',')[1],'base64'));
    let differing=0,maxDelta=0;for(let i=0;i<pixelsA.length;i++)if(pixelsA[i]!==pixelsB[i]){differing++;maxDelta=Math.max(maxDelta,Math.abs(pixelsA[i]-pixelsB[i]));}
    const changed=[];for(let i=0;i<pixelsA.length&&changed.length<12;i+=4)if(pixelsA.slice(i,i+4).some((n,j)=>n!==pixelsB[i+j]))changed.push({x:i/4%960,y:Math.floor(i/4/960),a:[...pixelsA.slice(i,i+4)],b:[...pixelsB.slice(i,i+4)]});
    check(maxDelta<=1,'MZ rectangle composition diverged: '+differing+' channels, max delta '+maxDelta+' '+JSON.stringify({changed,children:multiTiles.children.length,upper:{parent:!!multiTiles._upperLayer.parent,visible:multiTiles._upperLayer.visible,renderable:multiTiles._upperLayer.renderable,z:multiTiles._upperLayer.z,sprites:multiTiles._upperLayer.children.map(s=>({visible:s.visible,x:s.x,y:s.y,w:s.width,h:s.height,frame:s.texture.frame,alpha:s.worldAlpha}))}}));
    results.push({name:'Native/Multi GPU composition comparison',differingChannels:differing,maxChannelDelta:maxDelta});
    nativeTiles.destroy();multiTiles.destroy();compareTexture.destroy(true);
    const partial=new Bitmap(64,48);partial.fillAll('#55ffaa');const croppedData=nativeData.slice();croppedData[2*area+4*$gameMap.width()+8]=1;
    const nativePartial=new Tilemap(),multiPartial=api.createTilemap(comparisonPlan),partialBitmaps=[...tilemap._banks[0]];partialBitmaps[5]=partial;
    for(const t of [nativePartial,multiPartial]){t.width=960;t.height=720;t.setData($gameMap.width(),$gameMap.height(),croppedData);t.flags=primary.flags;t.animationFrame=0;}
    nativePartial.setBitmaps(partialBitmaps);api.configureTilemap(multiPartial,comparisonPlan,n=>n===primary.tilesetNames[5]?partial:ImageManager.loadTileset(n));
    const clippedTexture=PIXI.RenderTexture.create({width:960,height:720});renderer.render(nativePartial,clippedTexture);const clippedA=renderer.extract.pixels(clippedTexture);renderer.render(multiPartial,clippedTexture);const clippedB=renderer.extract.pixels(clippedTexture);
    let clippedDifference=0;for(let i=0;i<clippedA.length;i++)if(clippedA[i]!==clippedB[i])clippedDifference++;
    check(clippedDifference===0,'Partial-sheet transparency diverged from native MZ');results.push({name:'Partial sheet and transparent atlas padding',differingChannels:clippedDifference});
    nativePartial.destroy();multiPartial.destroy();clippedTexture.destroy(true);partial.destroy();
    const snapshot=JsonEx.stringify(DataManager.makeSaveContents());
    await transfer(25);check(!api.planFor(),'Extended map leaked into native transfer');
    check(!SceneManager._scene._spriteset._tilemap._banks,'Native map renderer replaced');
    DataManager.extractSaveContents(JsonEx.parse(snapshot));await transfer(22);
    check(api.planFor()?.sources.length===3&&$gameMap.event(1).tileId()===1,'Save/load lost source mapping or event');
    results.push({name:'Native transfer and save-content roundtrip',passed:true,snapshotBytes:snapshot.length});
    for(let i=0;i<80;i++)SceneManager._scene.update();
    const started=performance.now();for(let i=0;i<60;i++)Graphics.app.render();
    results.push({name:'Warm viewport render timing',frames:60,meanCpuMilliseconds:(performance.now()-started)/60});
    Graphics.app.render();const screenshot=Graphics.app.view.toDataURL('image/png').split(',')[1];
    const fs=require('fs'),crypto=require('crypto');
    const mapSourcesSha256=Object.fromEntries(['js/plugins/zenkaiDevPlugins/ZDP_FusionMaps.js','data/fusion/maps.json','data/Map022.json','data/Tilesets.json'].map(p=>[p,crypto.createHash('sha256').update(fs.readFileSync(p)).digest('hex')]));
    return {results,mapSourcesSha256,screenshots:{'fusion-map-lab':screenshot}};
};
