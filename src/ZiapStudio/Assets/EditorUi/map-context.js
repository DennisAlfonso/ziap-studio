(() => {
    'use strict';
    const labels={drawing:'Disegno',lighting:'Illuminazione',collisions:'Collisioni',story:'Story & Events',traversal:'Quote'},clone=v=>structuredClone(v),finite=Number.isFinite;
    function scenarioFrom(tool,scenario={},mapId){
        const result={};for(const key of ['switches','variables','lights','enabled','hour','playerX','playerY','actorId','direction','tilesetId','skillId'])if(scenario[key]!==undefined)result[key]=scenario[key]===''&&['actorId','tilesetId','skillId'].includes(key)?null:clone(scenario[key]);
        if(scenario.selfSwitches){result.selfSwitches={};for(const [raw,value]of Object.entries(scenario.selfSwitches)){let parts=raw.replaceAll(':',',').split(',');if(parts.length===3){if(+parts[0]!==mapId)continue;parts=parts.slice(1);}if(parts.length===2)result.selfSwitches[parts.join(',')]=value;}}
        if(scenario.runtime?.mapId===mapId){const runtime=scenario.runtime;for(const key of ['switches','variables'])if(Array.isArray(runtime[key]))result[key]={...Object.fromEntries(runtime[key].map((v,id)=>[id,v]).filter(([id,v])=>id>0&&v!==null&&v!==undefined)),...result[key]};
            result.selfSwitches={...scenarioFrom(tool,{selfSwitches:runtime.selfSwitches},mapId).selfSwitches,...result.selfSwitches};for(const key of ['playerX','playerY','direction'])if(runtime[key]!==undefined)result[key]=runtime[key];}
        return result;
    }
    function scenarioFor(tool,scenario={}){const result=clone(scenario);if(tool==='collisions'&&result.selfSwitches)result.selfSwitches=Object.fromEntries(Object.entries(result.selfSwitches).map(([k,v])=>[k.replace(',',':'),v]));return result;}
    function applyActor(id){if(!id||!window.$dataActors?.[id]||!window.$gameParty||$gameParty.leader()?.actorId()===+id)return;for(const old of $gameParty._actors.slice())$gameParty.removeActor(old);$gameParty.addActor(+id);window.$gamePlayer?.refresh();}
    window.ZiapMapContext={scenarioFrom,scenarioFor,applyActor,create({tool,post,adapter,viewport,notice}){
        const button=document.createElement('button');button.id='map-context';button.type='button';button.textContent='Continua in…';button.title='Passa a un altro strumento mantenendo mappa, punto osservato, zoom e scenario';
        const toolbar=tool==='drawing'?document.querySelector('.layerbar'):document.querySelector('header .document-actions')||document.querySelector('header');
        toolbar.insertBefore(button,toolbar.querySelector('.view-options'));
        const dialog=document.createElement('dialog');dialog.id='map-context-dialog';dialog.setAttribute('aria-labelledby','map-context-title');
        dialog.innerHTML='<div class="mc-heading"><h2 id="map-context-title">Continua sullo stesso punto</h2><button id="map-context-close" type="button" aria-label="Chiudi">×</button></div><p id="map-context-summary"></p><div id="map-context-tools"></div><p class="mc-hint">Le bozze restano nei rispettivi editor. Sono condivisi mappa, punto, zoom, selezione e scenario di anteprima.</p>';
        document.body.appendChild(dialog);dialog.querySelector('#map-context-close').onclick=()=>dialog.close();
        const marker=document.createElement('div');marker.className='map-context-marker';marker.hidden=true;marker.setAttribute('aria-hidden','true');viewport.appendChild(marker);
        let current=null,pending=null,restoring=false,revision=-1,requested=null,applying=false,available=Object.keys(labels),lastSent='',configured=false,ticking=false,showMarker=false,navigating=false;
        function ready(){try{return configured&&adapter.ready();}catch{return false;}}
        function capture(){
            if(!ready()||pending||applying)return null;
            const value=adapter.capture(current);if(!value||!value.mapId||!['centerX','centerY','zoom'].every(k=>finite(value[k])))return null;
            const same=current?.mapId===value.mapId;
            const result={schema:'ziap.map-context/v1',...value,focusX:finite(value.focusX)?value.focusX:same?current.focusX:value.centerX,focusY:finite(value.focusY)?value.focusY:same?current.focusY:value.centerY};
            if(value.scenario!==undefined)result.scenario=scenarioFrom(tool,value.scenario,value.mapId);
            if(result.selection===undefined&&same)result.selection=clone(current.selection||{});
            current=clone(result);return result;
        }
        function publish(){const value=capture();if(!value)return;const signature=JSON.stringify(value);if(signature!==lastSent){lastSent=signature;post({type:'mapContext',context:value});}}
        function paintMarker(){if(!showMarker||!current||!ready()||pending||applying){marker.hidden=true;return;}const r=adapter.project?.(current);marker.hidden=!r;if(r){marker.style.left=r.x+'px';marker.style.top=r.y+'px';marker.style.width=Math.max(12,r.width||12)+'px';marker.style.height=Math.max(12,r.height||12)+'px';}}
        function accept(envelope,local=false){
            if(!envelope?.context||!Number.isInteger(envelope.revision)||envelope.revision<=revision)return;
            revision=envelope.revision;pending=clone(envelope.context);restoring=local;requested=null;showMarker=true;tick();
        }
        async function tick(){
            if(ticking)return;ticking=true;
            try{
                button.disabled=!ready()||!!pending||applying||navigating;
                if(pending&&ready()&&!applying){
                    if(adapter.mapId()!==pending.mapId){if(requested!==pending.mapId){const target=pending.mapId;if(!adapter.canLoad(target))throw Error('La mappa condivisa non è disponibile in questo strumento.');requested=target;adapter.load(target);}return;}
                    const target=pending,version=revision,local=restoring;applying=true;await (local&&adapter.restore?adapter.restore(target):adapter.apply(target));applying=false;
                    if(version===revision){current=clone(target);pending=null;requested=null;lastSent='';if(!local)post({type:'mapContextApplied',revision:version});}
                }
                publish();paintMarker();
            }catch(e){applying=false;pending=null;requested=null;notice(e.message||String(e));}
            finally{ticking=false;button.disabled=!ready()||!!pending||applying||navigating;}
        }
        function menu(){
            const value=capture();if(!value){notice('Attendi il caricamento o il completamento della modifica corrente.');return;}
            const summary=dialog.querySelector('#map-context-summary'),scenario=value.scenario||{},count=Object.keys(scenario.switches||{}).length+Object.keys(scenario.variables||{}).length;
            summary.textContent=`Mappa #${value.mapId} · punto (${Math.floor(value.focusX)}, ${Math.floor(value.focusY)}) · zoom ${Math.round(value.zoom*100)}%${count?' · '+count+' valori di scenario':''}${value.selection?.area?' · area '+value.selection.area.width+' × '+value.selection.area.height:''}`;
            const tools=dialog.querySelector('#map-context-tools');tools.replaceChildren();for(const [key,label]of Object.entries(labels)){const b=document.createElement('button');b.type='button';b.dataset.contextTool=key;b.textContent=label;b.disabled=key===tool||!available.includes(key);if(!available.includes(key))b.title='Non disponibile nel progetto';b.onclick=()=>{const context=capture();if(!context)return;const viewState=adapter.exportState?.();dialog.close();navigating=true;button.disabled=true;post({type:'mapContextNavigate',target:key,context,viewState});setTimeout(()=>{navigating=false;tick();},600);};tools.appendChild(b);}dialog.showModal();
        }
        button.onclick=menu;window.addEventListener('keydown',e=>{if(dialog.open)e.stopImmediatePropagation();},true);
        for(const name of ['pointerup','wheel','change','blur','pointerleave'])window.addEventListener(name,()=>setTimeout(tick,0),true);
        const timer=setInterval(tick,100);window.addEventListener('pagehide',()=>clearInterval(timer),{once:true});
        return {capture,exportContext:()=>capture()||current&&clone(current),get current(){return current;},get pending(){return pending;},get dialogOpen(){return dialog.open;},
            configure(message){configured=true;available=message.contextTools||Object.keys(labels);if(message.sharedContext)accept(message.sharedContext);else if(message.localContext||message.viewState?.sharedContext)accept({revision:0,context:message.localContext||message.viewState.sharedContext},true);},
            accept,receive(m){if(m.type==='mapContext'){accept(m.payload);return true;}if(m.type==='hostError'&&pending){pending=null;requested=null;applying=false;}return false;},tick};
    }};
})();
