(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;else root.ZiapTilesetAuthoring=api;})(globalThis,()=>{
    'use strict';
    const channelNames={movement:'Movimento',projectiles:'Proiettili',vision:'Visione'};
    const slots=['A1','A2','A3','A4','A5','B','C','D','E'];
    function slot(id){return id>=0&&id<1024?5+Math.floor(id/256):id>=1536&&id<1664?4:id>=2048&&id<2816?0:id>=2816&&id<4352?1:id>=4352&&id<5888?2:id>=5888&&id<8192?3:-1;}
    function variants(id){if(id<2048)return[id];const base=2048+Math.floor((id-2048)/48)*48,kind=(base-2048)/48;
        const n=base<2816&&kind>=4&&kind%2===1?4:base>=4352&&base<5888||base>=5888&&Math.floor(kind/8)%2===1?16:48;return Array.from({length:n},(_,i)=>base+i);}
    function layout(ts,sheet,size){const records=[],sections=[];let y=0;for(const s of sheet==='A'?[0,1,2,3,4]:[5+'BCDE'.indexOf(sheet)]){
        if(!ts.tilesetNames[s])continue;const count=[16,32,32,48,128,256,256,256,256][s],start=[2048,2816,4352,5888,1536,0,256,512,768][s];
        const section={slot:s,y,label:slots[s],height:22+Math.ceil(count/8)*size};sections.push(section);
        for(let i=0;i<count;i++)records.push({id:start+(s<4?i*48:i),x:i%8*size,y:y+22+Math.floor(i/8)*size,col:i%8,row:Math.floor(i/8),section});y+=section.height;
    }return{records,sections,width:size*8,height:Math.max(1,y)};}
    function nativeOperation(flag,tool,x=.5,y=.5,tag='',reverse=false){
        const masks={ladder:32,bush:64,counter:128,damage:256};
        if(tool==='passage'){const values=[0,15,16],current=flag&16?2:flag&15?1:0;return{mask:31,value:values[(current+(reverse?2:1))%3]};}
        if(tool==='directions'){const dx=x-.5,dy=y-.5,mask=Math.abs(dx)>Math.abs(dy)?dx<0?2:4:dy<0?8:1;return{mask,value:flag&mask?0:mask};}
        if(tool==='terrain')return{mask:0xf000,value:(tag===''?((flag>>12)+(reverse?7:1))%8:+tag)<<12};
        const mask=masks[tool];if(!mask)throw Error('Proprietà sconosciuta.');return{mask,value:flag&mask?0:mask};
    }
    function changesForFlags(ts,ids,op){return[...new Set(ids.flatMap(variants))].map(id=>({tilesetId:ts,tileId:id,...op}));}
    function geometry(a,b,tool,width,height){const x=Math.max(0,Math.floor(Math.min(a.x,b.x))),y=Math.max(0,Math.floor(Math.min(a.y,b.y))),right=Math.min(width,Math.floor(Math.max(a.x,b.x))+1),bottom=Math.min(height,Math.floor(Math.max(a.y,b.y))+1);
        if(right<=x||bottom<=y)return null;if(tool==='circle'){const radius=Math.floor(Math.min(right-x,bottom-y)/2);return radius?{type:'circle',x:x+radius,y:y+radius,radius}:null;}return{type:'rect',x,y,width:right-x,height:bottom-y};}
    function clip(shape,x,y,size){
        if(shape.type==='rect'){const left=Math.max(x,shape.x),top=Math.max(y,shape.y),right=Math.min(x+size,shape.x+shape.width),bottom=Math.min(y+size,shape.y+shape.height);return right>left&&bottom>top?[{type:'rect',x:left-x,y:top-y,width:right-left,height:bottom-top}]:[];}
        if(shape.x-shape.radius>=x&&shape.y-shape.radius>=y&&shape.x+shape.radius<=x+size&&shape.y+shape.radius<=y+size)return[{...shape,x:shape.x-x,y:shape.y-y}];
        const result=[];for(let row=y;row<y+size;row++){const dy=row+.5-shape.y;if(Math.abs(dy)>=shape.radius)continue;const dx=Math.sqrt(shape.radius**2-dy**2),left=Math.max(x,Math.ceil(shape.x-dx-.5)),right=Math.min(x+size,Math.ceil(shape.x+dx-.5));if(right<=left)continue;
            const previous=result.at(-1);if(previous&&previous.x===left-x&&previous.width===right-left&&previous.y+previous.height===row-y)previous.height++;else result.push({type:'rect',x:left-x,y:row-y,width:right-left,height:1});}return result;
    }
    function editProfiles(database,ts,ids,callback){const changes={};for(const id of [...new Set(ids)].filter(id=>id>0)){const current=structuredClone(database?.tilesets?.[ts]?.tiles?.[id]||{});callback(current,id);changes[id]=Object.keys(channelNames).some(c=>current[c])?current:null;}return changes;}
    function stamp(database,ts,selection,shapes,channels,all,size){if(!channels.length)throw Error('Scegli almeno un comportamento per la forma.');const changes={};
        for(let row=0;row<selection.length;row++)for(let col=0;col<selection[row].length;col++){
            const id=selection[row][col];if(!id)continue;const pieces=shapes.flatMap(s=>clip(s,col*size,row*size,size));if(!pieces.length)continue;
            for(const tileId of all?variants(id):[id]){const profile=changes[tileId]||structuredClone(database?.tilesets?.[ts]?.tiles?.[tileId]||{});for(const channel of channels){const previous=profile[channel];const next=[...(previous?.mode==='shapes'?previous.shapes:[]),...pieces.map(p=>({...p}))];if(next.length>512)throw Error('Troppe forme in un tile: semplifica il disegno.');profile[channel]={...(previous||{}),mode:'shapes',shapes:next};}changes[tileId]=profile;}
        }return changes;
    }
    function brush(points,size,width,height){const rows=new Map();let total=0;const dab=(px,py)=>{const x0=Math.floor(px)-Math.floor(size/2),y0=Math.floor(py)-Math.floor(size/2);for(let y=Math.max(0,y0);y<Math.min(height,y0+size);y++){let row=rows.get(y);if(!row)rows.set(y,row=new Set());for(let x=Math.max(0,x0);x<Math.min(width,x0+size);x++)if(!row.has(x)){row.add(x);if(++total>200000)throw Error('Tratto troppo grande.');}}};
        for(let i=0;i<points.length;i++){const a=points[Math.max(0,i-1)],b=points[i],n=Math.max(1,Math.ceil(Math.max(Math.abs(b.x-a.x),Math.abs(b.y-a.y))));for(let j=0;j<=n;j++)dab(a.x+(b.x-a.x)*j/n,a.y+(b.y-a.y)*j/n);}
        const out=[],previous=new Map();for(const y of [...rows.keys()].sort((a,b)=>a-b)){const xs=[...rows.get(y)].sort((a,b)=>a-b);for(let i=0;i<xs.length;){const start=xs[i];let end=start;while(++i<xs.length&&xs[i]===end+1)end++;const key=start+':'+end,old=previous.get(key);if(old&&old.y+old.height===y)old.height++;else{const s={type:'rect',x:start,y,width:end-start+1,height:1};out.push(s);previous.set(key,s);}}}return out;
    }
    return{slot,variants,layout,nativeOperation,changesForFlags,geometry,clip,editProfiles,stamp,brush,channelNames,slots};
});
