(() => {
    'use strict';
    window.ZiapMapLinksPreview = { create({getMap}) {
        const root=window.ZIAP_PROJECT_ROOT||'https://project.ziap/',images=new Map(),scenes=new Map(),tokens=new WeakMap();let engine;
        async function json(relative,optional=false){const r=await fetch(new URL(relative,root),{cache:'no-store'});if(!r.ok){if(optional&&r.status===404)return null;throw Error(relative+' non disponibile.');}return r.json();}
        function script(relative){return new Promise((resolve,reject)=>{const s=document.createElement('script');s.src=new URL(relative,root);s.onload=resolve;s.onerror=()=>reject(Error(relative+' non disponibile.'));document.head.appendChild(s);});}
        function initialize(){return engine??=(async()=>{
            await script('js/libs/pixi.js');await script('js/rmmz_core.js');await script('js/rmmz_managers.js');
            const [system,tilesets,database]=await Promise.all([json('data/System.json'),json('data/Tilesets.json'),json('data/fusion/maps.json',true)]);
            window.$dataSystem=system;Utils.setEncryptionInfo(!!system.hasEncryptedImages,!!system.hasEncryptedAudio,system.encryptionKey||'');
            const load=ImageManager.loadBitmap;ImageManager.loadBitmap=function(folder,file){return load.call(this,new URL(folder,root).href,file);};
            return {system,tilesets,database};
        })();}
        async function image(name){
            if(!images.has(name))images.set(name,(async()=>{if(!name||name.includes('\\')||name.startsWith('/')||name.split('/').some(s=>s==='.'||s==='..')||/[:\x00-\x1f]/.test(name))throw Error('Percorso immagine non valido.');
                const b=ImageManager.loadTileset(name),start=performance.now();while(!b.isReady()){if(b.isError()||performance.now()-start>12000)throw Error(name+'.png non trovato in img/tilesets/');await new Promise(r=>setTimeout(r,25));}return b;
            })());return images.get(name);
        }
        async function scene(id){
            if(!scenes.has(id))scenes.set(id,(async()=>{
                const map=await getMap(id),base=document.createElement('canvas');base.width=640;base.height=320;const ctx=base.getContext('2d');ctx.fillStyle='#10151d';ctx.fillRect(0,0,640,320);
                const w=map.width,h=map.height,size=Math.min(608/w,288/h),left=(640-w*size)/2,top=(320-h*size)/2,issues=[];
                try{
                    const {system,tilesets,database}=await initialize(),tw=system.tileSize||48;
                    let plan=null;if(database?.maps?.[id]){try{plan=await FHD.FusionMaps.prepare(id,map,tilesets,tw,database);}catch(e){issues.push(e.message);}}
                    const sources=plan?.sources||[tilesets[map.tilesetId]],bitmaps=new Map();
                    await Promise.all(sources.flatMap(s=>s?.tilesetNames||[]).filter(Boolean).map(async name=>{try{bitmaps.set(name,await image(name));}catch(e){issues.push(e.message);}}));
                    ctx.imageSmoothingEnabled=false;
                    function draw(tile,x,y,upper){
                        if(!tile)return;const ref=plan?FHD.FusionMaps.reference(tile,plan):{localTileId:tile,tilesetId:map.tilesetId},ts=tilesets[ref.tilesetId];if(!ts||!!(ts.flags[ref.localTileId]&16)!==upper)return;
                        const native=Tilemap.prototype,draw={tileWidth:tw,tileHeight:tw,animationFrame:0,flags:ts.flags,_isTableTile:native._isTableTile,_addNormalTile:native._addNormalTile,_addAutotile:native._addAutotile};
                        native._addTile.call(draw,{addRect(slot,sx,sy,dx,dy,width,height){const b=bitmaps.get(ts.tilesetNames[slot]);if(b)ctx.drawImage(b.image||b.canvas,sx,sy,width,height,left+(x+dx/tw)*size,top+(y+dy/tw)*size,width*size/tw,height*size/tw);}},ref.localTileId,0,0);
                    }
                    const data=plan?.data||map.data;
                    for(const upper of [false,true])for(let y=0;y<h;y++)for(let x=0;x<w;x++)for(let z=0;z<4;z++)draw(data[(z*h+y)*w+x],x,y,upper);
                }catch(e){issues.push('Anteprima tile: '+e.message);ctx.fillStyle='#233346';ctx.fillRect(left,top,w*size,h*size);}
                return {map,base,size,left,top,issues:[...new Set(issues)]};
            })());return scenes.get(id);
        }
        async function paint(canvas,id,point,color='#ffcf79'){
            const token={};tokens.set(canvas,token);const ctx=canvas.getContext('2d');ctx.fillStyle='#111923';ctx.fillRect(0,0,640,320);canvas._mapGeometry=null;
            if(!id){ctx.fillStyle='#a5b6cd';ctx.font='16px Segoe UI';ctx.fillText('Destinazione non determinata',24,160);return '';}
            try{
                const s=await scene(id);if(tokens.get(canvas)!==token)return '';const {map,size,left,top}=s;ctx.drawImage(s.base,0,0);canvas._mapGeometry={size,left,top,width:map.width,height:map.height};
                if(size>=6){ctx.strokeStyle='#9fb7d229';ctx.lineWidth=.5;ctx.beginPath();for(let x=0;x<=map.width;x++){ctx.moveTo(left+x*size,top);ctx.lineTo(left+x*size,top+map.height*size);}for(let y=0;y<=map.height;y++){ctx.moveTo(left,top+y*size);ctx.lineTo(left+map.width*size,top+y*size);}ctx.stroke();}
                ctx.fillStyle='#79bfff';for(const e of map.events.filter(Boolean)){ctx.beginPath();ctx.arc(left+(e.x+.5)*size,top+(e.y+.5)*size,Math.max(1.7,Math.min(3,size/3)),0,Math.PI*2);ctx.fill();}
                if(point&&Number.isFinite(point.x)&&Number.isFinite(point.y)){
                    const outside=point.x<0||point.y<0||point.x>=map.width||point.y>=map.height,px=left+(Math.min(map.width-1,Math.max(0,point.x))+.5)*size,py=top+(Math.min(map.height-1,Math.max(0,point.y))+.5)*size;
                    ctx.strokeStyle=outside?'#ff8b79':color;ctx.lineWidth=2;ctx.strokeRect(px-size/2-2,py-size/2-2,size+4,size+4);ctx.beginPath();ctx.arc(px,py,Math.max(7,size*.75),0,Math.PI*2);ctx.stroke();ctx.fillStyle=outside?'#ffad9e':color;ctx.font='bold 14px Segoe UI';const text=`${outside?'FUORI MAPPA · ':''}(${point.x}, ${point.y})`;const tx=Math.min(620-ctx.measureText(text).width,Math.max(8,px+12)),ty=Math.max(18,py-12);ctx.fillStyle='#080d16dd';ctx.fillRect(tx-4,ty-15,ctx.measureText(text).width+8,21);ctx.fillStyle=outside?'#ffad9e':color;ctx.fillText(text,tx,ty);
                }
                return s.issues.join('\n');
            }catch(e){if(tokens.get(canvas)!==token)return '';ctx.fillStyle='#d5a77e';ctx.font='15px Segoe UI';ctx.fillText('Anteprima non disponibile: aggiorna il navigatore',18,160);return e.message;}
        }
        function point(canvas,event){const g=canvas._mapGeometry;if(!g)return null;const r=canvas.getBoundingClientRect(),x=Math.floor(((event.clientX-r.left)*640/r.width-g.left)/g.size),y=Math.floor(((event.clientY-r.top)*320/r.height-g.top)/g.size);return x>=0&&y>=0&&x<g.width&&y<g.height?{x,y}:null;}
        return {paint,point,scene,clear(){scenes.clear();}};
    }};
})();
