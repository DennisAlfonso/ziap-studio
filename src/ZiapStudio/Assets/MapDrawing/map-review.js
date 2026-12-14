(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;root.ZiapMapReview=api;})(globalThis,()=>{
    'use strict';
    function analyze(model,baseline,visible=[true,true,true,true]){
        const cells=new Map(),layers=[0,0,0,0],tiles=[];
        for(const [x,y,z,source,id]of model.changesFrom(baseline)){
            if(!visible[z])continue;
            const old=baseline.get(x,y,z),kind=!old[1]?'added':!id?'removed':'replaced',key=y*model.width+x;
            const previous=cells.get(key);cells.set(key,{x,y,kind:previous&&previous.kind!==kind?'replaced':kind,layers:(previous?.layers||0)|(1<<z)});
            layers[z]++;tiles.push({x,y,z,from:old,to:[source,id],kind});
        }
        return{cells,tiles,layers};
    }
    function inArea(tiles,area,layers){return area?tiles.filter(c=>layers.includes(c.z)&&c.x>=area.x&&c.y>=area.y&&c.x<area.x+area.width&&c.y<area.y+area.height):[];}
    return{analyze,inArea};
});
