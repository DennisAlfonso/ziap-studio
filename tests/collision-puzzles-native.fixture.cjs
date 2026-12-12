module.exports = async function collisionPuzzlesNativeFixture() {
    const fs=require('fs'),crypto=require('crypto'),bridge=FHD.FusionCollisions,p=$gamePlayer,original=$dataFusionCollisions;
    const results=[],evidence=[],sources={},timings=[],routeEvidence=[];let assertions=0,followedNodes=0;
    const check=(v,m)=>{assertions++;if(!v)throw Error(m);};
    const empty=()=>({schema:bridge.SCHEMA,maps:{}});
    const setData=data=>{$dataFusionCollisions=bridge.validate(data);bridge.invalidate();};
    function stop(){AAPathMover.stopMoveByPath(p);AAVectorMover.clearMovementVector(p);AATranslationMover.stopTranslationMovement(p);}
    function place(x,y){stop();p.locate(x,y);AACharMovementUtils.applyLocation(p);p._dashing=false;AACharCollider.getFor(p);}
    async function load(id,keep=false){
        FusionPuzzle.abortAll('collisionQA');if(!keep)setData(empty());
        DataManager.loadMapData(id);while(!DataManager.isMapLoaded())await new Promise(r=>setTimeout(r,10));
        $gameMap.setup(id);$gameMap._interpreter.clear();$gameMessage.clear();AACharCollider.setupForCharacter(p);p.setThrough(false);
        sources[id]={width:$dataMap.width,height:$dataMap.height,tileWidth:48,tileHeight:48,
            sourceMapHash:crypto.createHash('sha256').update(fs.readFileSync(`data/Map${String(id).padStart(3,'0')}.json`)).digest('hex')};
    }
    const mapRecord=(id,variant)=>({...sources[id],variants:{4:variant}});
    function local(id,cells,shapes=[]){setData({schema:bridge.SCHEMA,maps:{[id]:mapRecord(id,{shapes,groundOverrides:cells.map(c=>({x:c.x,y:c.y,channels:['movement']}))})}});}
    function probeAt(q){const c=AACharCollider.getFor(p),test=new AACollider({type:c.type,radius:c.config.radius*48,width:c.config.width*48,height:c.config.height*48,dx:c.dx*48,dy:c.dy*48});test.setPositionXY(q.x,q.y,false);return test;}
    const blocked=q=>AAMapCollisionsManager.isCollideWithMovementObstacles(probeAt(q));
    function nearFree(x,y){for(let radius=2;radius<=5;radius++)for(const [dx,dy] of [[0,radius],[radius,0],[0,-radius],[-radius,0],[radius,radius],[-radius,radius]]){const q={x:x+dx,y:y+dy};if($gameMap.isValid(q.x,q.y)&&!blocked(q))return q;}throw Error(`No free origin near ${x},${y}`);}
    function coherentCells(label,events){
        const origin=nearFree(events[0].x,events[0].y);place(origin.x,origin.y);
        const started=performance.now(),grid=AAGridMapManager.getMapGrid(p);timings.push({label,ms:performance.now()-started});
        const rows=events.map(e=>{
            const node=AAGridMapManager.convertMapPointToGridPoint(AAGridMapManager.alignMapPointWithGrid({x:e.x,y:e.y-1/6})),
                q=AAGridMapManager.alignGridPointWithMap(AAGridMapManager.convertGridPointToMapPoint(node)),solid=blocked(q),walkable=grid.isWalkableAt(node.x,node.y);
            check(walkable===!solid,`${label}: body/grid disagree at event ${e.eventId()} (${q.x},${q.y})`);
            return {id:e.eventId(),page:e._pageIndex,tile:e.tileId(),through:e.isThrough(),priority:e._priorityType,body:!!(e.page()&&!e.isThrough()&&AACharCollider.getFor(e)),blocked:solid,walkable,
                bits:[1,2,4,8].map(bit=>$gameMap.checkPassage(e.x,e.y,bit))};
        });evidence.push({label,rows});return rows;
    }
    function follow(path,label){
        check(path.length>0,`${label}: no path`);
        for(const node of path){const q=AAGridMapManager.alignGridPointWithMap(node);let ticks=0;
            while(Math.hypot(p._realX-q.x,p._realY-q.y)>.00001&&ticks++<400){
                check(AACharMovementUtils.isCharCanMoveTo(p,q),`${label}: path segment is not traversable`);
                AACharMovementUtils.translateCharacterToPoint(p,q,true,1,null,true,()=>{throw Error(`${label}: native translation collision`);});Graphics.frameCount++;
            }check(ticks<400,`${label}: waypoint timed out`);followedNodes++;
        }routeEvidence.push({label,nodes:path.length,end:{x:p._realX,y:p._realY}});
    }
    function nativeSelf(id,letter,value){PluginManager.callCommand(new Game_Interpreter(),'CGMZ_PluginCommands','controlSelfSwitch',{mapId:'29',eventId:String(id),switchName:letter,value:String(value)});}
    function eventStateCommands(eventId,page){
        const interpreter=new Game_Interpreter();interpreter._mapId=29;interpreter._eventId=eventId;
        for(const command of $dataMap.events[eventId].pages[page].list){
            if(command.code===121)interpreter.command121(command.parameters);
            if(command.code===123)interpreter.command123(command.parameters);
            if(command.code===357&&command.parameters[0]==='CGMZ_PluginCommands')interpreter.command357(command.parameters);
        }$gameMap.refresh();
    }
    await load(29);
    const bridgeGroups=[Array.from({length:11},(_,i)=>40+i),[70,71,72,73,74]],allBridge=bridgeGroups.flat(),
        gates=[{sw:136,ids:[12,13,14,15,16,17],center:13},{sw:137,ids:[19,20,21,22,23,24],center:20},{sw:138,ids:[25,26],center:25},{sw:139,ids:[51,52,53,54,55,56,57],center:52},{sw:140,ids:[63,64,65,66,67,68],center:64}];
    const cells=[...allBridge,...gates.flatMap(g=>g.ids)].map(id=>$gameMap.event(id));
    const bridgeReference=new Map();
    const bankShape={id:'bank-edge',label:'Bordo locale',channels:['movement'],shape:{type:'rect',x:55*48+4,y:26*48+2,width:1,height:4}},
        shotShape={id:'bridge-projectiles',label:'Solo proiettili',channels:['projectiles'],shape:{type:'rect',x:58*48+24,y:26*48,width:1,height:48}};
    for(const mode of ['inherited','local']){
        if(mode==='local')local(29,cells,[bankShape,shotShape]);else setData(empty());
        // All five actual switch-driven gate assemblies, including repeated close/open.
        for(const gate of gates)for(const open of [false,true,false,true]){
            $gameSwitches.setValue(gate.sw,open);$gameMap.refresh();
            const rows=coherentCells(`Map029 ${mode} S${gate.sw} ${open?'open':'closed'}`,gate.ids.map(id=>$gameMap.event(id)));
            const center=rows.find(r=>r.id===gate.center);check(center.blocked===!open,`Gate ${gate.sw}: wrong open state`);
            const e=$gameMap.event(gate.center),node=AAGridMapManager.convertMapPointToGridPoint(AAGridMapManager.alignMapPointWithGrid({x:e.x,y:e.y-1/6})),q=AAGridMapManager.alignGridPointWithMap(AAGridMapManager.convertGridPointToMapPoint(node));
            const origin=nearFree(e.x,e.y);place(origin.x,origin.y);const path=AAGridMapManager.findPath(p,q,false,p);
            if(open)follow(path,`Map029 ${mode} gate ${gate.sw}`);else check(path.length===0,`Closed gate ${gate.sw} admitted a destination inside its body`);
        }
        for(const on of [false,true,false,true]){
            for(const id of allBridge)nativeSelf(id,'A',on);$gameMap.refresh();
            const rows=coherentCells(`Map029 ${mode} bridges ${on?'visible':'hidden'}`,allBridge.map(id=>$gameMap.event(id)));
            // 40..50 are conditional obstacles: tile 103 is a star (inherits ground),
            // tile 135 is solid. Only 70..74 form the passable walking bridge.
            check(rows.filter(r=>r.id>=70).every(r=>r.blocked===!on),`Walking bridge state overridden by ${mode}`);
            // MZ leaves the last priority value on an inactive page. Through/no
            // page excludes it; compare effective collision state in that case.
            const semantic=rows.map(r=>({...r,priority:r.page<0?null:r.priority})),signature=JSON.stringify(semantic);
            if(mode==='inherited'&&!bridgeReference.has(on))bridgeReference.set(on,signature);
            else check(bridgeReference.get(on)===signature,`Local overrides or stale cache changed authored tile-event state ${mode}/${on}: ${JSON.stringify(semantic.map((r,i)=>({current:r,previous:JSON.parse(bridgeReference.get(on))[i]})).filter(r=>JSON.stringify(r.current)!==JSON.stringify(r.previous)))}`);
            // This contiguous five-tile bridge is a real walking crossing. The other group consists of separated stepping stones.
            place(55,26);const path=AAGridMapManager.findPath(p,{x:61,y:26},false,p);
            if(on)follow(path,`Map029 ${mode} contiguous bridge`);
            else if(path.length)follow(path,`Map029 ${mode} hidden bridge detour`);
        }
    }
    // Execute collision-related commands from the real lever pages, not synthetic page pinning.
    for(const id of allBridge)nativeSelf(id,'A',false);$gameMap.refresh();
    eventStateCommands(39,1);check(bridgeGroups[0].every(id=>$gameSelfSwitches.value([29,id,'A'])),'Lever 39 failed to reveal its stepping stones');
    eventStateCommands(39,2);check(bridgeGroups[0].every(id=>!$gameSelfSwitches.value([29,id,'A'])),'Lever 39 failed to retract stepping stones');
    eventStateCommands(69,0);check(bridgeGroups[1].every(id=>$gameSelfSwitches.value([29,id,'A'])),'Lever 69 failed to reveal its walking bridge');
    coherentCells('Map029 real lever commands',allBridge.map(id=>$gameMap.event(id)));
    // The entrance gate intentionally uses a native Through route through the upper door graphics.
    const doorRoutes=[];
    for(const mode of ['inherited','local']){
        if(mode==='local')local(29,cells,[bankShape,shotShape]);else setData(empty());
        $gameSwitches.setValue(136,true);$gameMap.refresh();place(29,52);
        const route=structuredClone($dataMap.events[13].pages[1].list.find(c=>c.code===205).parameters[1]);
        p.forceMoveRoute(route);let frames=0,sawThrough=false;
        while(p.isMoveRouteForcing()&&frames++<1000){p.update(false);Graphics.frameCount++;sawThrough ||=p.isThrough();}
        check(frames<1000&&sawThrough&&!p.isThrough(),`${mode}: entrance native route did not finish and restore Through`);
        doorRoutes.push({mode,x:p._realX,y:p._realY,through:p.isThrough(),frames});
    }
    check(Math.hypot(doorRoutes[0].x-doorRoutes[1].x,doorRoutes[0].y-doorRoutes[1].y)<.001,'Local collision changed entrance route destination');
    const timerCases=[];
    for(const mode of ['inherited','local']){
        if(mode==='local')local(29,cells,[bankShape,shotShape]);else setData(empty());
        const timer=$gameMap.event(62),waits=$dataMap.events[62].pages[1].list.filter(c=>c.code===230).reduce((n,c)=>n+c.parameters[0],0);
        for(const letter of ['A','B'])nativeSelf(62,letter,false);nativeSelf(68,'A',false);$gameSwitches.setValue(140,false);$gameMap.refresh();
        eventStateCommands(62,0);check($gameSwitches.value(140)&&timer._pageIndex===1&&!!timer._interpreter,'Timer did not activate its native parallel page');
        coherentCells(`Map029 ${mode} timed gate open`,[$gameMap.event(64)]);
        let frames=0;while($gameSwitches.value(140)&&frames++<waits+100){timer.updateParallel();$gameMap.refreshIfNeeded();Graphics.frameCount++;}
        check(!$gameSwitches.value(140)&&frames>=waits&&frames<waits+100,'Native gate timeout failed');
        coherentCells(`Map029 ${mode} timed gate expired`,[$gameMap.event(64)]);
        eventStateCommands(62,0);timer.updateParallel();eventStateCommands(68,1);
        check(timer._pageIndex===2&&!timer._interpreter,'Crossing the gate did not cancel its native timer');
        for(let i=0;i<waits+10;i++){timer.updateParallel();$gameMap.refreshIfNeeded();Graphics.frameCount++;}
        check($gameSwitches.value(140),'Cancelled gate timer fired later from stale state');timerCases.push({mode,expiryFrames:frames,authoredWaitFrames:waits,cancellation:true});
    }
    results.push({name:'Map029 gates, bridges and native event commands',gateSwitches:gates.map(g=>g.sw),bridgeEvents:allBridge,doorRoutes,timerCases,states:48});
    await load(24);$gameSwitches.setValue(127,false);$gameMap.refresh();
    const puzzleIds=[4,6,7,8,9,10,12],puzzleEvents=puzzleIds.map(id=>$gameMap.event(id));
    for(const mode of ['inherited','local']){
        if(mode==='local')local(24,puzzleEvents,[{id:'altar-corner',label:'Bordo altare',channels:['movement'],shape:{type:'circle',x:33*48+5,y:39*48+5,radius:2}}]);else setData(empty());
        for(const on of [false,true,false,true]){
            $gameSwitches.setValue(127,on);for(const id of puzzleIds)$gameSelfSwitches.setValue([24,id,'A'],false);$gameMap.refresh();
            const rows=coherentCells(`Map024 ${mode} S127 ${on}`,puzzleEvents);check(rows.every(r=>r.blocked===on),'Puzzle activation changed by ground replacement');
            for(const id of [6,10,12]){
                $gameSelfSwitches.setValue([24,id,'A'],true);$gameMap.refresh();
                const row=coherentCells(`Map024 ${mode} extension ${id} consumed`,[$gameMap.event(id)])[0];
                check(!row.blocked&&row.through&&!row.body,'Consumed extension remained solid');
                $gameSelfSwitches.setValue([24,id,'A'],false);$gameMap.refresh();
            }
        }
    }
    results.push({name:'Map024 visibility, physical bodies, consumed extensions and cache refresh',switch:127,eventIds:puzzleIds,extensionIds:[6,10,12]});
    // Full native carry provider and physical routes, in both configurations.
    const deliveries=[];
    function approach(event){
        const candidates=[];
        for(const [dx,dy] of [[.75,0],[-.75,0],[0,.75],[0,-.75],[.5,.5],[.5,-.5],[-.5,.5],[-.5,-.5]]){
            const q={x:event.x+dx,y:event.y-1/6+dy};if(blocked(q))continue;
            const path=AAGridMapManager.findPath(p,q,false,p);if(!path.length)continue;
            let cost=0,last={x:p._realX,y:p._realY};for(const n of path){const next=AAGridMapManager.alignGridPointWithMap(n);cost+=Math.max(Math.abs(next.x-last.x),Math.abs(next.y-last.y));last=next;}
            if(probeAt(last).isCollideWith(AACharInteractionArea.getFor(event)))candidates.push({path,cost});
        }candidates.sort((a,b)=>a.cost-b.cost);check(candidates.length>0,`No physical interaction approach to event ${event.eventId()}`);return candidates[0];
    }
    for(const mode of ['inherited','local'])for(const [sourceId,extensionId] of [[4,6],[7,10],[8,12]]){
        FusionPuzzle.abortAll('qaReset');$gameParty.leader().removeState(60);$gameSwitches.setValue(127,true);
        for(const id of puzzleIds)$gameSelfSwitches.setValue([24,id,'A'],false);$gameMap.refresh();
        if(mode==='local')local(24,puzzleEvents);else setData(empty());
        const context=FusionPuzzle.prepareMap('broodQueenWeightsStory'),source=$gameMap.event(sourceId),extension=$gameMap.event(extensionId),goal=$gameMap.event(9);
        check(!!context,'Native carry context not prepared');const origin=nearFree(source.x,source.y);place(origin.x,origin.y);
        follow(approach(source).path,`Map024 ${mode} source ${sourceId} approach`);
        const pickup=FusionPuzzle.interactEvent(source);check(pickup.handled&&pickup.ok&&$gameParty.leader().isStateAffected(60),'Carry pickup failed');
        const max=context.provider.attempt.maxBudget;
        // Pushing into the source must stop physically, without consuming further carry budget.
        let stopped=0;const sourceCenter={x:source.x,y:source.y-1/6};
        for(let i=0;i<120;i++)AACharMovementUtils.translateCharacterToPoint(p,sourceCenter,true,1,null,true,()=>stopped++);
        check(stopped>0,'Source body did not stop carried movement');
        const held=()=>JSON.stringify({x:p._realX,y:p._realY,budget:context.provider.attempt.remainingBudget,steps:context.provider.attempt.steps,progress:context.provider.attempt.stepProgress});
        const holdBefore=held();for(let i=0;i<60;i++)AACharMovementUtils.translateCharacterToPoint(p,sourceCenter,true,1,null,true,()=>stopped++);
        check(held()===holdBefore,'Blocked movement consumed carry budget or moved the player');
        const extPath=approach(extension);follow(extPath.path,`Map024 ${mode} source ${sourceId} to extension`);
        check(context.provider.attempt.state==='carrying','Carry budget exhausted before extension');
        const before=context.provider.attempt.snapshot(),extended=FusionPuzzle.interactEvent(extension);$gameMap.refresh();
        check(extended.ok&&context.provider.attempt.remainingBudget===max,'Extension did not refill budget');check(!AACharCollider.getFor(extension)&&extension.isThrough(),'Extension consumption did not remove body');
        const goalPath=approach(goal);follow(goalPath.path,`Map024 ${mode} source ${sourceId} to goal`);
        check(context.provider.attempt.state==='carrying','Carry budget exhausted before goal');
        const delivered=FusionPuzzle.interactEvent(goal);
        check(delivered.ok&&delivered.carry.state==='delivered'&&!$gameParty.leader().isStateAffected(60),'Native delivery failed to clear carry state');
        deliveries.push({mode,sourceId,extensionId,maxBudget:max,budgetBeforeExtension:before.remainingBudget,toExtensionCost:extPath.cost,toGoalCost:goalPath.cost,blockedBudgetStable:true,delivered:true});
    }
    results.push({name:'Map024 all three native carry routes and deliveries',deliveries});
    // Same tileset: a Map029 local obstacle must never affect Map024.
    FusionPuzzle.abortAll('qaEnd');await load(29);const q={x:33,y:39-1/6};place(30,39);const before29=blocked(q);
    const shape={id:'map-only',label:'Isolamento mappa',channels:['movement'],shape:{type:'rect',x:33*48,y:39*48,width:48,height:48}};
    local(29,[],[shape]);check(blocked(q),'Local Map029 obstacle missing');await load(24,true);$gameSwitches.setValue(127,false);$gameMap.refresh();place(30,39);
    check(!blocked(q),'Map029 obstacle leaked into Map024 sharing tileset 4');
    results.push({name:'Map isolation on shared tileset 4',before29,passed:true});
    setData(original);SceneManager.goto(Scene_Base);SceneManager.changeScene();
    return {results,evidence,routeEvidence,timings,assertions,followedNodes,bridgeVersion:bridge.VERSION,temporaryLayouts:true,
        sourceHashes:Object.fromEntries(['data/Map024.json','data/Map029.json','data/FusionPuzzles.json','data/Tilesets.json','js/plugins/Alpha_ABSZ.js','js/plugins/Alpha_ABSZ_Ext_GridFreeMovement.js',
            'js/plugins/zenkaiDevPlugins/ZDP_YEPHitbox_GridFreeCompat.js','js/plugins/zenkaiDevPlugins/ZDP_FusionPuzzle.js','js/plugins/zenkaiDevPlugins/ZDP_FusionPuzzle_Movement.js','js/plugins/zenkaiDevPlugins/ZDP_FusionPuzzle_HexellaWeight.js'].map(file=>[file,crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex')])),
        pluginSha256:crypto.createHash('sha256').update(fs.readFileSync('js/plugins/zenkaiDevPlugins/ZDP_FusionCollisions.js')).digest('hex')};
};
