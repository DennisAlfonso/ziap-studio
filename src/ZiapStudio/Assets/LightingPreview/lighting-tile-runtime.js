/* Tile discovery and interaction use native MZ queries and Community Lighting's own registry. */
(() => {
    "use strict";
    window.ZiapLightingTileRuntime = { create({ state, canvas, viewport, render }) {
        const clone = value => structuredClone(value);
        let base = [], journal = [], edits = new Map(), forced = null, recording = false, selected = null, cache = new Map(), stroke = null;
        let onPick = () => {}, onPaint = () => {};
        let animationTicks=0,animationClock=0;
        const identity = args => `${({light:3,fire:5,glow:7}[args.lightType]||3)+(args.tileType==="region"?1:0)};${+args.id}`;
        const registryKey = row => row.split(";").slice(0,2).join(";");
        function source(key) { const [ei,pi,ci]=key.split(':').map(Number);return $dataMap.events[ei]?.pages[pi]?.list[ci]?.parameters?.[3]; }
        function install() {
            const original=PluginManager.callCommand;
            PluginManager.callCommand=function(interpreter,name,command,args){
                if(recording&&name==="Community_Lighting_MZ"&&command==="tileLight"){
                    const ei=interpreter?._eventId,ev=$dataMap.events[ei],pi=ev?.pages.findIndex(p=>p.list===interpreter._list);
                    journal.push({key:pi>=0?`${ei}:${pi}:${interpreter._index}`:null,args:clone(args)});
                }
                return original.call(this,interpreter,name,command,args);
            };
        }
        function managed(event) {
            const page=event.page(),list=page?.list;
            return event.event().pages.length===1&&page?.trigger===4&&list?.length===6&&list[0].code===108&&list[0].parameters[0]==="ZIAP_TILE_LIGHT_V1"&&
                JSON.stringify(list.map(c=>c.code))==="[108,357,112,230,413,0]"&&list[1].parameters[0]==="Community_Lighting_MZ"&&list[1].parameters[1]==="tileLight"&&
                list.every((c,i)=>c.indent===(i===3?1:0))&&JSON.stringify(list[2].parameters)==="[]"&&JSON.stringify(list[3].parameters)==="[60]"&&JSON.stringify(list[4].parameters)==="[]"&&JSON.stringify(list[5].parameters)==="[]";
        }
        function begin(){base=[];journal=[];edits.clear();forced=null;cache.clear();stroke=null;recording=true;}
        function finish(snapshot, changes=[]){
            recording=false;base=clone($gameVariables.GetTileArray());
            for(const change of changes){
                if(change.before)edits.set(change.key,{before:clone(change.before),after:change.after?clone(change.after):null});
                else if(change.after)edits.set(change.key,{before:clone(change.after),after:clone(change.after)});
            }
            if(changes.length)rebuild();
        }
        function prime(event){
            if(!event._interpreter||event._erased)return;
            event._interpreter.setup(event.page().list,event.eventId());event._interpreter._index=2;
        }
        function execute(args){PluginManager.callCommand(new Game_Interpreter(),"Community_Lighting_MZ","tileLight",args);}
        function rebuild(){
            const keys=new Set();
            for(const [key,edit]of edits){
                if(journal.some(j=>j.key===key)||edit.after===null||$dataMap.events[+key.split(':')[0]]?.pages[0]?.list[0]?.parameters[0]==="ZIAP_TILE_LIGHT_V1")keys.add(identity(edit.before));
                if(edit.after)keys.add(identity(edit.after));
            }
            if(forced&&source(forced))keys.add(identity(source(forced)));
            $gameVariables.SetTileArray(clone(base).filter(row=>!keys.has(registryKey(row))));
            for(const item of journal){const args=item.key?source(item.key):item.args;if(args&&keys.has(identity(args)))execute(args);}
            for(const [key,edit]of edits)if(edit.after&&!journal.some(j=>j.key===key)&&$dataMap.events[+key.split(':')[0]]?.pages[0]?.list[0]?.parameters[0]==="ZIAP_TILE_LIGHT_V1")execute(edit.after);
            if(forced&&source(forced))execute(source(forced));
            Community.Lighting.ReloadTagArea();
        }
        function edit(key,args,preview=true){
            const current=source(key);if(!current)return;
            const original=edits.get(key)?.before||clone(current);edits.set(key,{before:original,after:clone(args)});
            const [ei,pi,ci]=key.split(':').map(Number);$dataMap.events[ei].pages[pi].list[ci].parameters[3]=clone(args);
            if(preview&&(forced!==null||!journal.some(j=>j.key===key)))forced=key;rebuild();render();
        }
        function preview(key){forced=key;rebuild();render();}
        function cells(args){
            const key=JSON.stringify([args.tileType,+args.id,$dataMap.width,$dataMap.height]);
            if(cache.has(key))return cache.get(key);
            const result=[];
            for(let y=0;y<$gameMap.height();y++)for(let x=0;x<$gameMap.width();x++)if((args.tileType==="region"?$gameMap.regionId(x,y):$gameMap.terrainTag(x,y))===+args.id)result.push({x,y});
            cache.set(key,result);return result;
        }
        function inspect(x,y){
            return{x,y,terrain:$gameMap.terrainTag(x,y),region:$gameMap.regionId(x,y),tiles:$gameMap.layeredTiles(x,y),
                lights:$gameVariables.GetLightTags().filter(row=>{const p=row.split(';');return+p[0]===x&&+p[1]===y;})};
        }
        function active(args){const row=$gameVariables.GetTileArray().find(r=>registryKey(r)===identity(args));return row?row.split(';'):null;}
        function brightness(args){
            const type=+identity(args).split(';')[0];
            const row=$gameVariables.GetLightTags().find(value=>{const p=value.split(';');return+p[2]===type&&(args.tileType==='region'?$gameMap.regionId(+p[0],+p[1]):$gameMap.terrainTag(+p[0],+p[1]))===+args.id;});
            return row?+row.split(';')[5]:null;
        }
        function point(event){const r=canvas.getBoundingClientRect();return{x:$gameMap.roundX(Math.floor($gameMap.displayX()+(event.clientX-r.left)/r.width*Graphics.width/$gameMap.tileWidth())),y:$gameMap.roundY(Math.floor($gameMap.displayY()+(event.clientY-r.top)/r.height*Graphics.height/$gameMap.tileHeight()))};}
        function valid(p){return $gameMap.isValid(p.x,p.y);}
        function paintPoint(p){if(valid(p))stroke.cells.set(`${p.x},${p.y}`,p);}
        function pointerDown(event){
            if(!state.tileTool||event.button!==0||event.target.closest('#map-overview'))return false;
            const rect=canvas.getBoundingClientRect();if(event.clientX<rect.left||event.clientX>=rect.right||event.clientY<rect.top||event.clientY>=rect.bottom)return true;
            const p=point(event);if(!valid(p))return true;
            event.preventDefault();
            if(state.tileTool.mode==='inspect'){onPick(inspect(p.x,p.y));return true;}
            stroke={id:event.pointerId,last:p,cells:new Map()};paintPoint(p);viewport.setPointerCapture(event.pointerId);render();return true;
        }
        function pointerMove(event){
            if(stroke?.id!==event.pointerId)return false;
            const p=point(event),from=stroke.last;
            if(valid(p)){
                let dx=p.x-from.x,dy=p.y-from.y;
                if($gameMap.isLoopHorizontal()&&Math.abs(dx)>$gameMap.width()/2)dx-=Math.sign(dx)*$gameMap.width();
                if($gameMap.isLoopVertical()&&Math.abs(dy)>$gameMap.height()/2)dy-=Math.sign(dy)*$gameMap.height();
                const steps=Math.max(Math.abs(dx),Math.abs(dy));
                for(let i=0;i<=steps;i++)paintPoint({x:$gameMap.roundX(Math.round(from.x+dx*(steps?i/steps:0))),y:$gameMap.roundY(Math.round(from.y+dy*(steps?i/steps:0)))});stroke.last=p;
            }
            render();return true;
        }
        function pointerUp(event,cancel=false){
            if(stroke?.id!==event.pointerId)return false;const points=[...stroke.cells.values()];stroke=null;
            if(viewport.hasPointerCapture(event.pointerId))viewport.releasePointerCapture(event.pointerId);
            if(!cancel&&points.length)onPaint(points,state.tileTool);render();return true;
        }
        function draw(g,scale){
            if(!state.tileTool)return;
            const tw=$gameMap.tileWidth(),th=$gameMap.tileHeight(),points=stroke?[...stroke.cells.values()]:selected?cells(selected):[];
            g.lineStyle(1/scale,0x70d9f0,.9);g.beginFill(0x40bdde,.18);
            for(const p of points){const x=$gameMap.adjustX(p.x)*tw,y=$gameMap.adjustY(p.y)*th;if(x+tw>=0&&y+th>=0&&x<=Graphics.width&&y<=Graphics.height)g.drawRect(x,y,tw,th);}g.endFill();
            if(state.tilePicked){const p=state.tilePicked;g.lineStyle(2/scale,0xffd585,1);g.drawRect($gameMap.adjustX(p.x)*tw,$gameMap.adjustY(p.y)*th,tw,th);}
        }
        function noteFrame(clock,filled){const bucket=Math.floor(clock/100);if(filled&&bucket>animationClock){animationClock=bucket;animationTicks++;}}
        function warm(mask,phase){
            if(!Number.isInteger(phase))return;
            // Replay the original v4.6 renderer through its 242-tick glow cycle.
            const count=((phase-animationTicks)%242+242)%242;if(!count)return;
            const variables=clone(Object.fromEntries(Object.entries($gameVariables))),self=clone($gameSelfSwitches._data),ambient=state.effectiveAmbient;
            const end=Math.max(state.clock,(animationClock+count+1)*100);state.renderOnly=true;
            for(let i=1;i<=count;i++){state.tileReplayClock=end-(count-i)*100;mask.update();}
            delete state.tileReplayClock;state.clock=end;state.lastLightClock=end;
            for(const key of Object.keys($gameVariables))if(!Object.hasOwn(variables,key))delete $gameVariables[key];
            Object.assign($gameVariables,variables);$gameSelfSwitches._data=self;state.effectiveAmbient=ambient;
        }
        return{install,begin,finish,managed,prime,edit,preview,cells,inspect,active,brightness,identity,source,pointerDown,pointerMove,pointerUp,draw,
            noteFrame,warm,phase(){return animationTicks%242;},
            select(args){selected=args?clone(args):null;render();},
            set onPick(value){onPick=value;},set onPaint(value){onPaint=value;},
            adoptForced(key){forced=key;},
            tool(value){state.tileTool=value;if(!value||value.mode==='inspect'){const old=stroke;stroke=null;if(old&&viewport.hasPointerCapture(old.id))viewport.releasePointerCapture(old.id);}render();},
            isForced(){return forced!==null;},
            forcedKey(){return forced;},
            executed(key){return journal.some(j=>j.key===key);},
            count(){return $gameVariables.GetLightTags().length;},
            imported(){return clone(base);}};
    }};
})();
