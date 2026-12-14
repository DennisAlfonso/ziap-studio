const fs=require('node:fs'),path=require('node:path');
const original=path.resolve(process.argv[2]||'../Fusion-Hexella-Dive'),target=path.resolve(process.argv[3]||'.codex-temp/collision-runtime/e2e-project');
if(!target.includes(path.sep+'.codex-temp'+path.sep)||fs.existsSync(target))throw Error('Choose a new isolated directory below .codex-temp');
fs.mkdirSync(path.join(target,'data','fusion'),{recursive:true});
for(const entry of fs.readdirSync(path.join(original,'data'),{withFileTypes:true})) {
    const from=path.join(original,'data',entry.name),to=path.join(target,'data',entry.name);
    if(entry.isFile())fs.copyFileSync(from,to);else if(entry.name!=='fusion')fs.symlinkSync(from,to,'junction');
}
for(const entry of fs.readdirSync(path.join(original,'data','fusion'),{withFileTypes:true})) {
    const from=path.join(original,'data','fusion',entry.name),to=path.join(target,'data','fusion',entry.name);
    if(entry.isFile())fs.copyFileSync(from,to);else fs.symlinkSync(from,to,'junction');
}
const webview=process.argv.includes('--webview');
const scripts=webview||process.argv.includes('--runtime-copy');
for(const dir of ['js','img','audio','css','fonts','effects','icon','lib','locales','lang','movies','character','packs'])if(fs.existsSync(path.join(original,dir))&&!(scripts&&dir==='js')&&!(webview&&dir==='img'))fs.symlinkSync(path.join(original,dir),path.join(target,dir),'junction');
if(scripts)fs.cpSync(path.join(original,'js'),path.join(target,'js'),{recursive:true});
if(webview) {
    // WebView2 virtual hosts intentionally reject files escaping through junctions.
    const tilesets=JSON.parse(fs.readFileSync(path.join(original,'data/Tilesets.json'),'utf8')),images=new Set(['img/charactersAA/Yato/Move.png']);
    for(const id of process.argv.includes('--lighting-context')?[42]:[22,30]) {
        const map=JSON.parse(fs.readFileSync(path.join(original,`data/Map${String(id).padStart(3,'0')}.json`),'utf8'));
        for(const name of tilesets[map.tilesetId].tilesetNames)if(name)images.add(`img/tilesets/${name}.png`);
        for(const event of map.events.filter(Boolean))for(const page of event.pages)if(page.image.characterName)images.add(`img/characters/${page.image.characterName}.png`);
        if(map.parallaxName)images.add(`img/parallaxes/${map.parallaxName}.png`);
    }
    if(process.argv.includes('--lighting-context')){
        for(const actor of JSON.parse(fs.readFileSync(path.join(original,'data/Actors.json'),'utf8')).filter(Boolean))if(actor.characterName)images.add(`img/characters/${actor.characterName}.png`);
        const system=JSON.parse(fs.readFileSync(path.join(original,'data/System.json'),'utf8'));
        for(const vehicle of [system.boat,system.ship,system.airship])if(vehicle?.characterName)images.add(`img/characters/${vehicle.characterName}.png`);
        for(const entry of fs.readdirSync(path.join(original,'img/system'),{withFileTypes:true}))if(entry.isFile())images.add('img/system/'+entry.name.replace(/_$/,''));
    }
    for(const relative of images)for(const suffix of ['', '_']) {const from=path.join(original,relative+suffix);if(fs.existsSync(from)){const to=path.join(target,relative+suffix);fs.mkdirSync(path.dirname(to),{recursive:true});fs.copyFileSync(from,to);}}
}
fs.copyFileSync(path.join(original,'index.html'),path.join(target,'index.html'));
console.log(target);
