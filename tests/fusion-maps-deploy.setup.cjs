// Constructs standalone browser packages from the generated keep-list; no source-project links.
'use strict';
const fs=require('node:fs'),path=require('node:path');
const lab=path.resolve(process.argv[2]||'.codex-temp/fusion-maps-lab'),project=path.join(lab,'project');
if(!lab.startsWith(path.resolve(__dirname,'../.codex-temp')+path.sep))throw Error('Isolated lab required');
const keep=fs.readFileSync(path.join(project,'js/plugins/zenkaiDevPlugins/ZDP_FusionMapAssets.js'),'utf8');
const assets=[...keep.matchAll(/@requiredAssets (img\/tilesets\/[^\r\n]+)/g)].map(m=>m[1]+'.png');
if(!assets.length||assets.some(p=>p.includes('..')))throw Error('Invalid asset keep-list');
const key='0123456789abcdef0123456789abcdef';
for(const encrypted of [false,true]){
    const target=path.join(lab,encrypted?'deploy-encrypted':'deploy-plain');fs.mkdirSync(target,{recursive:true});
    const copy=relative=>{const to=path.join(target,relative);fs.mkdirSync(path.dirname(to),{recursive:true});fs.copyFileSync(path.join(project,relative),to);};
    for(const n of ['core','managers','objects','scenes','sprites','windows'])copy('js/rmmz_'+n+'.js');
    copy('js/libs/pixi.js');copy('js/plugins/zenkaiDevPlugins/ZDP_FusionMaps.js');copy('data/fusion/maps.json');copy('data/Map022.json');
    for(const n of ['Actors','Classes','Skills','Items','Weapons','Armors','Enemies','Troops','States','Animations','Tilesets','CommonEvents','System','MapInfos'])copy('data/'+n+'.json');
    for(const relative of [...new Set([...assets,'img/system/Shadow1.png','img/system/Balloon.png'])]){
        const to=path.join(target,relative+(encrypted?'_':''));fs.mkdirSync(path.dirname(to),{recursive:true});const bytes=fs.readFileSync(path.join(project,relative));
        if(encrypted){const body=Buffer.from(bytes);for(let i=0;i<16;i++)body[i]^=parseInt(key.slice(i*2,i*2+2),16);fs.writeFileSync(to,Buffer.concat([Buffer.from('5250474d560000000003010000000000','hex'),body]));}
        else fs.writeFileSync(to,bytes);
    }
    const systemPath=path.join(target,'data/System.json'),system=JSON.parse(fs.readFileSync(systemPath));system.hasEncryptedImages=encrypted;system.encryptionKey=key;fs.writeFileSync(systemPath,JSON.stringify(system));
    fs.writeFileSync(path.join(target,'index.html'),`<!doctype html><meta charset="utf-8"><style>body{margin:0;background:#101218}canvas{image-rendering:pixelated}</style>
        <script src="js/libs/pixi.js"></script>${['core','managers','objects','scenes','sprites','windows'].map(n=>'<script src="js/rmmz_'+n+'.js"></script>').join('')}
        <body><script>
        (async()=>{
            window.__deploymentStage='plugin';
            const wait=()=>new Promise(r=>setTimeout(r,10));
            PluginManager.setup([{name:'zenkaiDevPlugins/ZDP_FusionMaps',status:true,parameters:{}}]);
            while(!window.FHD?.FusionMaps)await wait();
            window.__deploymentStage='database';
            DataManager.loadDatabase();while(!DataManager.isDatabaseLoaded())await wait();
            Utils.setEncryptionInfo($dataSystem.hasEncryptedImages,false,$dataSystem.encryptionKey);
            window.__deploymentStage='map';DataManager.loadMapData(22);while(!DataManager.isMapLoaded())await wait();
            DataManager.createGameObjects();$gameMap.setup(22);$gamePlayer.locate(3,3);
            const app=new PIXI.Application({width:1200,height:1200,backgroundColor:0x101218,autoStart:false});document.body.appendChild(app.view);
            Graphics._app=app;Graphics._width=1200;Graphics._height=1200;
            const sprites=new Spriteset_Map();app.stage.addChild(sprites);
            window.__deploymentStage='images';while(!ImageManager.isReady())await wait();
            sprites.update();app.renderer.render(app.stage);
            window.__deployment={passed:!$gameMap.checkPassage(5,3,1),sources:FHD.FusionMaps.planFor().sources.map(s=>s.id),encrypted:$dataSystem.hasEncryptedImages};
        })().catch(e=>{document.body.innerText=e.stack||JSON.stringify(e);throw e;});
        </script>`);
    console.log(JSON.stringify({target,encrypted,retainedTilesheets:new Set(assets).size}));
}
