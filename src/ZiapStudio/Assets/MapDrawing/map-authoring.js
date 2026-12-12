(function(root,factory){const api=factory();if(typeof module==='object'&&module.exports)module.exports=api;root.ZiapMapAuthoring=api;})(globalThis,()=>{
    'use strict';
    const equal=(a,b)=>a[1]===b[1]&&(a[1]===0||a[0]===b[0]);
    const kind=id=>Math.floor((id-2048)/48);
    const type=id=>id<2048?'normal':id<2816&&kind(id)>=4&&kind(id)%2?'waterfall':id>=4352&&id<5888||id>=5888&&Math.floor(kind(id)/8)%2?'wall':'floor';
    function shape(mask,table){
        const [u,r,d,l,ul,ur,dr,dl]=mask;
        const quarters=[
            u&&l?(ul?[2,4]:[2,0]):u?[0,4]:l?[2,2]:[0,2],
            u&&r?(ur?[1,4]:[3,0]):u?[3,4]:r?[1,2]:[3,2],
            d&&l?(dl?[2,3]:[2,1]):d?[0,3]:l?[2,5]:[0,5],
            d&&r?(dr?[1,3]:[3,1]):d?[3,3]:r?[1,5]:[3,5]
        ];
        const index=table.findIndex(q=>q.every((p,i)=>p[0]===quarters[i][0]&&p[1]===quarters[i][1]));
        if(index<0)throw Error('Raccordo autotile non rappresentabile.');return index;
    }
    class Model {
        constructor(map,tilesets,cells=[],tables){
            this.map=map;this.tilesets=tilesets;this.width=map.width;this.height=map.height;this.base=map.tilesetId;this.tables=tables;
            this.cells=new Map();for(const c of cells)this.cells.set(this.index(c[0],c[1],c[2]),[c[3],c[4]]);
        }
        index(x,y,z){return(z*this.height+y)*this.width+x;}
        inside(x,y){return x>=0&&y>=0&&x<this.width&&y<this.height;}
        wrap(x,y){
            if(this.map.scrollType===2||this.map.scrollType===3)x=((x%this.width)+this.width)%this.width;
            if(this.map.scrollType===1||this.map.scrollType===3)y=((y%this.height)+this.height)%this.height;
            return[x,y];
        }
        get(x,y,z){[x,y]=this.wrap(x,y);if(!this.inside(x,y))return[this.base,0];return this.cells.get(this.index(x,y,z))||[this.base,this.map.data[this.index(x,y,z)]||0];}
        fork(){const copy=new Model(this.map,this.tilesets,[],this.tables);copy.cells=new Map(this.cells);return copy;}
        set(x,y,z,ref){
            if(!this.inside(x,y))return;const index=this.index(x,y,z),base=[this.base,this.map.data[index]||0];
            if(equal(base,ref))this.cells.delete(index);else this.cells.set(index,ref[1]===0?[this.base,0]:[...ref]);
        }
        same(x,y,z,ref){[x,y]=this.wrap(x,y);if(!this.inside(x,y))return true;const n=this.get(x,y,z);return n[0]===ref[0]&&n[1]>=2048&&kind(n[1])===kind(ref[1]);}
        reshape(x,y,z){
            const ref=this.get(x,y,z);if(ref[1]<2048)return;
            const u=this.same(x,y-1,z,ref),r=this.same(x+1,y,z,ref),d=this.same(x,y+1,z,ref),l=this.same(x-1,y,z,ref),t=type(ref[1]);
            const s=t==='wall'?(!l?1:0)+(!u?2:0)+(!r?4:0)+(!d?8:0):t==='waterfall'?(!l?1:0)+(!r?2:0):shape([u,r,d,l,this.same(x-1,y-1,z,ref),this.same(x+1,y-1,z,ref),this.same(x+1,y+1,z,ref),this.same(x-1,y+1,z,ref)],this.tables.floor);
            this.set(x,y,z,[ref[0],2048+kind(ref[1])*48+s]);
        }
        layer(x,y,ref,selected,erase=false){
            if(selected!=='auto')return+selected;
            if(erase||!ref[1]){for(let z=3;z>=0;z--)if(this.get(x,y,z)[1])return z;return 0;}
            if(ref[1]>=1536)return ref[1]>=2816&&ref[1]<4352&&kind(ref[1])%8>=4?1:0;
            if(equal(this.get(x,y,3),ref))return 3;
            if(!this.get(x,y,2)[1]||equal(this.get(x,y,2),ref))return 2;
            if(!this.get(x,y,3)[1])return 3;
            return 3;
        }
        paint(points,brush,selected,{erase=false,fixed=false}={}){
            const writes=[];for(const p of points)for(let by=0;by<brush.length;by++)for(let bx=0;bx<brush[by].length;bx++)writes.push({x:p.x+bx,y:p.y+by,ref:brush[by][bx]});
            return this.paintCells(writes,selected,{erase,fixed});
        }
        paintRegion(a,b,brush,selected,{ellipse=false,fixed=false}={}){
            const x0=Math.min(a.x,b.x),y0=Math.min(a.y,b.y);
            return this.paintCells(region(a,b,ellipse).map(p=>({...p,ref:brush[(p.y-y0)%brush.length][(p.x-x0)%brush[0].length]})),selected,{fixed});
        }
        paintCells(writes,selected,{erase=false,fixed=false}={}){
            const changed=new Set();
            for(const write of writes){
                const {x,y}=write;if(!this.inside(x,y))continue;
                const ref=erase?[this.base,0]:write.ref,z=this.layer(x,y,ref,selected,erase);
                const affected=[z];
                if(selected==='auto'&&!erase&&ref[1]>0&&ref[1]<1024&&z===3&&this.get(x,y,2)[1]&&this.get(x,y,3)[1]&&!equal(this.get(x,y,3),ref)){this.set(x,y,2,this.get(x,y,3));affected.push(2);}
                this.set(x,y,z,ref);
                if(!fixed)for(const layer of affected)for(let dy=-1;dy<=1;dy++)for(let dx=-1;dx<=1;dx++){const [nx,ny]=this.wrap(x+dx,y+dy);if(this.inside(nx,ny))changed.add(this.index(nx,ny,layer));}
            }
            for(const index of changed){const z=Math.floor(index/(this.width*this.height)),p=index%(this.width*this.height);this.reshape(p%this.width,Math.floor(p/this.width),z);}
            return this;
        }
        fill(x,y,ref,selected,fixed=false){
            if(!this.inside(x,y))return this;const z=selected==='auto'?this.layer(x,y,ref,'auto'): +selected,target=this.get(x,y,z);
            const equivalent=(a,b)=>a[0]===b[0]&&(a[1]>=2048&&b[1]>=2048?kind(a[1])===kind(b[1]):a[1]===b[1]);
            if(equivalent(target,ref))return this;
            const queue=[[x,y]],seen=new Set(),points=[];
            while(queue.length){const [x,y]=queue.pop(),index=y*this.width+x;if(seen.has(index))continue;seen.add(index);if(!equivalent(this.get(x,y,z),target))continue;points.push({x,y});
                for(const [dx,dy]of[[0,-1],[1,0],[0,1],[-1,0]]){const [nx,ny]=this.wrap(x+dx,y+dy);if(this.inside(nx,ny)&&!seen.has(ny*this.width+nx))queue.push([nx,ny]);}
            }
            return this.paint(points,[[ref]],String(z),{fixed});
        }
        changesFrom(before){
            const keys=new Set([...this.cells.keys(),...before.cells.keys()]),changes=[];
            for(const i of keys){const z=Math.floor(i/(this.width*this.height)),p=i%(this.width*this.height),x=p%this.width,y=Math.floor(p/this.width),ref=this.get(x,y,z);if(!equal(ref,before.get(x,y,z)))changes.push([x,y,z,ref[0],ref[1]]);}
            return changes;
        }
        render(visible=[true,true,true,true]){
            const cells=[...this.cells.values()],ids=[this.base,...[...new Set(cells.filter(c=>c[1]).map(c=>c[0]))].filter(id=>id!==this.base).sort((a,b)=>a-b)];
            const data=this.map.data.slice();for(const [i,ref]of this.cells)data[i]=ref[1]?ids.indexOf(ref[0])*8192+ref[1]:0;
            const area=this.width*this.height;for(let z=0;z<4;z++)if(!visible[z])data.fill(0,z*area,(z+1)*area);
            const sources=ids.map(id=>this.tilesets[id]);return{data,sources,key:ids.join(':'),flags:sources.flatMap(s=>Array.from({length:8192},(_,id)=>s.flags[id]??16))};
        }
    }
    function line(a,b){const points=[],dx=b.x-a.x,dy=b.y-a.y,n=Math.max(Math.abs(dx),Math.abs(dy));for(let i=0;i<=n;i++)points.push({x:Math.round(a.x+(n?dx*i/n:0)),y:Math.round(a.y+(n?dy*i/n:0))});return points;}
    function region(a,b,ellipse=false){const points=[],x0=Math.min(a.x,b.x),x1=Math.max(a.x,b.x),y0=Math.min(a.y,b.y),y1=Math.max(a.y,b.y),rx=(x1-x0+1)/2,ry=(y1-y0+1)/2;
        for(let y=y0;y<=y1;y++)for(let x=x0;x<=x1;x++)if(!ellipse||((x+.5-(x0+x1+1)/2)/rx)**2+((y+.5-(y0+y1+1)/2)/ry)**2<=1)points.push({x,y});return points;}
    return{Model,shape,type,equal,line,region};
});
