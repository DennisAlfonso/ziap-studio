(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;root.ZiapMapNavigationGeometry=api;})(globalThis,()=>{
    'use strict';
    const clamp=(n,min,max)=>Math.min(max,Math.max(min,n));
    function frame(map,point,screen){
        const width=screen.width/map.tw,height=screen.height/map.th;
        const axis=(p,span,size,loop)=>loop?p+.5-span/2:size<span?(size-span)/2:clamp(p+.5-span/2,0,size-span);
        return{x:axis(point.x,width,map.width,map.loopX),y:axis(point.y,height,map.height,map.loopY),width,height};
    }
    function measure(a,b,tw=48,th=tw,map=null,shortest=false){
        let dx=b.x-a.x,dy=b.y-a.y;
        if(shortest&&map){if(map.loopX&&Math.abs(dx)>map.width/2)dx-=Math.sign(dx)*map.width;if(map.loopY&&Math.abs(dy)>map.height/2)dy-=Math.sign(dy)*map.height;}
        return{dx,dy,width:Math.abs(dx)+1,height:Math.abs(dy)+1,steps:Math.abs(dx)+Math.abs(dy),diagonalSteps:Math.max(Math.abs(dx),Math.abs(dy)),distance:Math.hypot(dx,dy),pixels:Math.hypot(dx*tw,dy*th),end:{x:a.x+dx,y:a.y+dy}};
    }
    function copies(rect,map,bounds){
        const shifts=(start,size,period,loop,min,max)=>{if(!loop)return[0];let first=Math.floor((min-start-size)/period),last=Math.ceil((max-start)/period);if(last-first>6){const middle=Math.round(((min+max-size)/2-start)/period);first=middle-3;last=middle+3;}return Array.from({length:Math.max(0,last-first+1)},(_,i)=>(first+i)*period);};
        const result=[];for(const dx of shifts(rect.x,rect.width,map.width,map.loopX,bounds.x,bounds.x+bounds.width))for(const dy of shifts(rect.y,rect.height,map.height,map.loopY,bounds.y,bounds.y+bounds.height)){
            const r={...rect,x:rect.x+dx,y:rect.y+dy};if(r.x+r.width>=bounds.x&&r.y+r.height>=bounds.y&&r.x<=bounds.x+bounds.width&&r.y<=bounds.y+bounds.height)result.push(r);
        }return result;
    }
    return{frame,measure,copies,clamp};
});
