(() => {
    'use strict';
    const $=id=>document.getElementById(id),state={catalog:null,mapId:-1,linkId:null,busy:false,proposal:null},mapCache=new Map(),pendingMaps=new Map();let noticeTimer;
    function post(m){if(window.chrome?.webview)window.chrome.webview.postMessage(m);else window.ZIAP_TEST_HOST?.(m);}
    function notice(message){clearTimeout(noticeTimer);$('notice').hidden=!message;$('notice').textContent=message||'';if(message)noticeTimer=setTimeout(()=>{$('notice').hidden=true;},14000);}
    function mapInfo(id){return state.catalog?.maps.find(m=>m.id===id);}
    function name(id){return id===0?'Common Event':mapInfo(id)?`${String(id).padStart(3,'0')} · ${mapInfo(id).name}`:`Mappa #${id} assente`;}
    function link(){return state.catalog?.links.find(l=>l.id===state.linkId);}
    function getMap(id){if(!mapCache.has(id))mapCache.set(id,new Promise((resolve,reject)=>{pendingMaps.set(id,{resolve,reject});post({type:'map',mapId:id});}));return mapCache.get(id);}
    const preview=ZiapMapLinksPreview.create({getMap});
    function element(tag,text,className){const e=document.createElement(tag);if(text!==undefined)e.textContent=text;if(className)e.className=className;return e;}
    function remember(){post({type:'viewState',state:{mapId:state.mapId,linkId:state.linkId,mapSearch:$('map-search').value,search:$('link-search').value,scope:$('scope').value,filter:$('filter').value}});}
    function counts(id){const links=state.catalog.links;return {out:links.filter(l=>l.sourceMapId===id).length,in:links.filter(l=>l.targetMapId===id).length};}
    function maps(){
        const box=$('maps'),q=$('map-search').value.toLowerCase();box.replaceChildren();
        function row(id,label,extra){const b=element('button');b.type='button';b.dataset.mapId=id;b.classList.toggle('selected',id===state.mapId);const left=element('span',id>0?String(id).padStart(3,'0'):'◇','map-id'),middle=element('span',undefined,'map-label');middle.append(element('strong',label));if(extra)middle.append(element('small',extra));b.append(left,middle);if(id>=0){const c=counts(id);b.append(element('span',`${c.in}↓ ${c.out}↑`,'map-counts'));}b.onclick=()=>chooseMap(id);box.appendChild(b);}
        row(-1,'Tutte le mappe',state.catalog.links.length+' trasferimenti');
        if(state.catalog.links.some(l=>l.sourceMapId===0))row(0,'Common Event','Senza mappa sorgente determinata');
        for(const m of [...state.catalog.maps].sort((a,b)=>a.order-b.order||a.id-b.id))if(`${m.id} ${String(m.id).padStart(3,'0')} ${m.name}`.toLowerCase().includes(q))row(m.id,m.name,m.exists?`${m.width} × ${m.height}`:'File assente / non leggibile');
        $('map-count').textContent=state.catalog.maps.length;
    }
    function graph(){
        const box=$('graph');box.replaceChildren();const id=state.mapId,all=state.catalog.links;
        const incoming=id>=0?[...new Set(all.filter(l=>l.targetMapId===id).map(l=>l.sourceMapId))]:state.catalog.maps.filter(m=>counts(m.id).out).sort((a,b)=>counts(b.id).out-counts(a.id).out).slice(0,6).map(m=>m.id);
        const outgoing=id>=0?[...new Set(all.filter(l=>l.sourceMapId===id&&l.targetMapId).map(l=>l.targetMapId))]:state.catalog.maps.filter(m=>counts(m.id).in).sort((a,b)=>counts(b.id).in-counts(a.id).in).slice(0,6).map(m=>m.id);
        function column(ids,title){const c=element('div',undefined,'graph-column');c.append(element('small',title));for(const target of ids){const b=element('button',name(target));b.title=name(target);b.onclick=()=>chooseMap(target);c.appendChild(b);}if(!ids.length)c.append(element('small','Nessuno rilevato'));return c;}
        const center=element('div',id<0?'Intero progetto':name(id),'graph-center');
        box.append(column(incoming,id<0?'PIÙ USCITE':'SI ARRIVA DA'),element('span','→','graph-arrow'),center,element('span','→','graph-arrow'),column(outgoing,id<0?'PIÙ INGRESSI':'SI VA VERSO'));
        const c=counts(id);$('map-title').textContent=id<0?'Tutti i collegamenti':name(id);$('map-stats').textContent=id<0?'Trasferimenti nativi e richiami Common Event':`${c.in} ingressi · ${c.out} uscite`;
    }
    function visibleLinks(){
        const q=$('link-search').value.toLowerCase(),scope=$('scope').value,filter=$('filter').value;
        return state.catalog.links.filter(l=>{
            if(state.mapId>=0){const out=l.sourceMapId===state.mapId,inc=l.targetMapId===state.mapId;if(scope==='out'?!out:scope==='in'?!inc:!out&&!inc)return false;}
            if(filter==='issues'&&!l.issues.length||filter==='dynamic'&&!['variable','script'].includes(l.kind)||filter==='unpaired'&&(l.kind!=='direct'||l.issues.length||l.sourceMapId===0||l.returnCandidates.length))return false;
            return `${name(l.sourceMapId)} ${name(l.targetMapId)} ${l.eventId} ${l.eventName} ${l.commonEventId||''} ${l.conditions}`.toLowerCase().includes(q);
        }).sort((a,b)=>(b.issues.length>0)-(a.issues.length>0)||a.sourceMapId-b.sourceMapId||a.eventId-b.eventId||a.page-b.page||a.commandIndex-b.commandIndex);
    }
    function list(){
        const visible=visibleLinks(),box=$('links');box.replaceChildren();$('empty').hidden=visible.length>0;
        for(const l of visible){
            const b=element('button',undefined,'link');b.type='button';b.dataset.linkId=l.id;b.setAttribute('role','listitem');b.classList.toggle('selected',state.linkId===l.id);
            const source=element('span');source.append(element('strong',name(l.sourceMapId)),element('small',`EV ${String(l.eventId).padStart(3,'0')} · ${l.eventName}${l.page?' · P'+l.page:''}${l.commonEventId?' · CE #'+l.commonEventId:''}`));
            const target=element('span');target.append(element('strong',l.kind==='direct'?name(l.targetMapId):l.kind==='variable'?'Da variabili':'Da verificare'),element('small',l.kind==='direct'?`Arrivo (${l.x}, ${l.y})`:(l.variables||[]).length?`Mappa V[${l.variables[0]}] · X V[${l.variables[1]}] · Y V[${l.variables[2]}]`:'Script / parametri non risolti'));
            const badge=element('span');badge.append(element('span',l.issues.length?'Da correggere':l.kind!=='direct'?'Dinamico':l.returnCandidates.length?'Ritorno vicino':'Fisso','badge '+(l.issues.length?'warn':l.kind!=='direct'?'dynamic':l.returnCandidates.length?'':'neutral')));
            b.append(source,target,badge);b.onclick=()=>select(l.id);box.appendChild(b);
        }
        if(!visible.some(l=>l.id===state.linkId))state.linkId=visible[0]?.id||null;
        for(const row of box.children)row.classList.toggle('selected',row.dataset.linkId===state.linkId);
    }
    function chooseMap(id){state.mapId=id;render();remember();}
    function select(id){state.linkId=id;for(const row of $('links').children)row.classList.toggle('selected',row.dataset.linkId===id);inspect();remember();}
    async function paint(canvas,id,point,note){const warning=await preview.paint($(canvas),id,point);if(note&&warning)$(note).textContent+=' · '+warning;}
    function inspect(){
        const l=link();$('selection-empty').hidden=!!l;$('selection').hidden=!l;if(!l)return;
        $('link-title').textContent=`${name(l.sourceMapId)} → ${l.kind==='direct'?name(l.targetMapId):'destinazione dinamica'}`;
        $('link-context').textContent=`EV ${l.eventId} · ${l.eventName}${l.page?' · Pagina '+l.page:''}\n${l.conditions}\n${l.commonEventId?'Common Event #'+l.commonEventId+' · ':''}Comando ${l.commandIndex+1}${l.nested?' · in un blocco / richiamo':''}`;
        $('issues').replaceChildren();for(const issue of l.issues)$('issues').append(element('p',issue,'issue'));
        if(l.kind==='variable')$('issues').append(element('p',`ID mappa da V[${l.variables[0]}], X da V[${l.variables[1]}], Y da V[${l.variables[2]}]. Il valore dipende dallo stato di gioco.`,'hint'));
        $('open-command').hidden=!l.commonEventId;$('open-event').textContent=l.sourceMapId?'↗ Evento in Story & Events':'↗ Common Event in Story & Events';
        $('source-title').textContent='Partenza · '+name(l.sourceMapId);$('source-note').textContent=l.sourceMapId?`Evento (${l.eventX}, ${l.eventY}) · ${['Pulsante azione','Contatto giocatore','Contatto evento','Automatico','Parallelo'][l.trigger]||'Attivazione Common Event'}`:'La mappa in cui viene eseguito non è determinabile staticamente.';
        $('target-title').textContent='Arrivo · '+(l.targetMapId?name(l.targetMapId):'dinamico');$('target-note').textContent=l.kind==='direct'?`(${l.x}, ${l.y}) · direzione ${({0:'invariata',2:'giù',4:'sinistra',6:'destra',8:'su'})[l.direction]||'?'} · dissolvenza ${['nera','bianca','nessuna'][l.fade]||'?'}`:'Controlla il trasferimento nel runtime completo.';
        $('show-source').disabled=!mapInfo(l.sourceMapId)?.exists;$('show-target').disabled=!mapInfo(l.targetMapId)?.exists;
        paint('source-map',mapInfo(l.sourceMapId)?.exists?l.sourceMapId:0,{x:l.eventX,y:l.eventY},'source-note');paint('target-map',mapInfo(l.targetMapId)?.exists?l.targetMapId:0,l.kind==='direct'?{x:l.x,y:l.y}:null,'target-note');
        const returns=$('return-status');returns.replaceChildren();returns.append(element('strong',l.returnCandidates.length?'Possibili ritorni vicini':'Nessun ritorno vicino rilevato'));
        for(const id of l.returnCandidates){const other=state.catalog.links.find(l=>l.id===id);if(!other)continue;const b=element('button',`EV ${other.eventId} · ${other.eventName} · P${other.page}`);b.onclick=()=>{state.mapId=other.sourceMapId;state.linkId=id;$('scope').value='all';$('filter').value='all';$('link-search').value='';render();remember();};returns.appendChild(b);}
        $('prepare-return').disabled=state.busy||l.kind!=='direct'||!!l.issues.length||!l.sourceMapId;
    }
    function render(){maps();graph();list();inspect();$('summary').textContent=`${state.catalog.maps.length} mappe · ${state.catalog.links.length} trasferimenti · ${state.catalog.links.filter(l=>l.issues.length).length} da correggere`;
        $('diagnostics').hidden=!state.catalog.diagnostics.length;$('diagnostics-title').textContent=`Note di scansione (${state.catalog.diagnostics.length})`;$('diagnostics-text').textContent=state.catalog.diagnostics.join('\n');}
    function setBusy(b){state.busy=b;$('refresh').disabled=b;for(const el of $('return-form').elements)el.disabled=b;$('return-create').disabled=b||!state.proposal;}
    function returnError(text){$('return-error').hidden=!text;$('return-error').textContent=text||'';}
    function invalidate(){state.proposal=null;$('proposal').hidden=true;$('return-create').disabled=true;returnError('');$('return-feedback').textContent='';}
    function free(map,x,y){return x>=0&&y>=0&&x<map.width&&y<map.height&&!map.events.some(e=>e&&e.x===x&&e.y===y);}
    async function wizard(){
        const l=link();if(!l||state.busy)return;invalidate();$('return-dialog').showModal();setBusy(true);
        try{
            const [source,target]=await Promise.all([getMap(l.sourceMapId),getMap(l.targetMapId)]);if(!l||link()?.id!==l.id)throw Error('Il collegamento selezionato è cambiato.');
            const spots=[[0,0],[0,1],[0,-1],[1,0],[-1,0]],placement=spots.map(([dx,dy])=>({x:l.x+dx,y:l.y+dy})).find(p=>free(target,p.x,p.y))||{x:l.x,y:l.y};
            const back=spots.slice(1).map(([dx,dy])=>({x:l.eventX+dx,y:l.eventY+dy})).find(p=>free(source,p.x,p.y))||{x:l.eventX,y:l.eventY};
            $('return-route').textContent=`${name(l.targetMapId)} → ${name(l.sourceMapId)}`;$('return-name').value=`Ritorno · ${mapInfo(l.sourceMapId)?.name||l.sourceMapId}`.slice(0,100);$('return-trigger').value='0';$('return-direction').value='0';
            for(const [id,value,max] of [['return-event-x',placement.x,target.width-1],['return-event-y',placement.y,target.height-1],['return-x',back.x,source.width-1],['return-y',back.y,source.height-1]]){$(id).value=value;$(id).max=max;}
            $('place-title').textContent='Evento in '+name(l.targetMapId);$('arrival-title').textContent='Arrivo in '+name(l.sourceMapId);drawWizard();
        }catch(e){returnError(e.message);}finally{setBusy(false);}
    }
    function drawWizard(){const l=link();if(!l)return;preview.paint($('return-event-map'),l.targetMapId,{x:+$('return-event-x').value,y:+$('return-event-y').value});preview.paint($('return-arrival-map'),l.sourceMapId,{x:+$('return-x').value,y:+$('return-y').value});}
    for(const id of ['return-event-x','return-event-y','return-x','return-y','return-trigger','return-name','return-direction'])$(id).addEventListener('input',()=>{invalidate();drawWizard();});
    for(const [canvas,x,y] of [['return-event-map','return-event-x','return-event-y'],['return-arrival-map','return-x','return-y']])$(canvas).onclick=e=>{if(state.busy)return;const p=preview.point($(canvas),e);if(p){$(x).value=p.x;$(y).value=p.y;invalidate();drawWizard();}};
    $('return-form').onsubmit=e=>{e.preventDefault();if(state.busy||!$('return-form').reportValidity())return;invalidate();setBusy(true);post({type:'prepareReturn',linkId:state.linkId,name:$('return-name').value,eventX:+$('return-event-x').value,eventY:+$('return-event-y').value,returnX:+$('return-x').value,returnY:+$('return-y').value,trigger:+$('return-trigger').value,direction:+$('return-direction').value});};
    $('return-create').onclick=()=>{if(!state.proposal||state.busy)return;setBusy(true);post({type:'commitReturn',token:state.proposal.token});};
    $('return-revalidate').onclick=()=>{if(state.busy)return;invalidate();setBusy(true);post({type:'revalidate'});};
    $('return-cancel').onclick=$('return-close').onclick=()=>{if(!state.busy)$('return-dialog').close();};$('return-dialog').addEventListener('cancel',e=>{if(state.busy)e.preventDefault();});
    $('prepare-return').onclick=wizard;$('open-event').onclick=()=>post({type:'openEvent',linkId:state.linkId,root:true});$('open-command').onclick=()=>post({type:'openEvent',linkId:state.linkId});
    $('show-source').onclick=()=>chooseMap(link().sourceMapId);$('show-target').onclick=()=>chooseMap(link().targetMapId);
    $('map-search').oninput=()=>{maps();remember();};$('link-search').oninput=()=>{list();inspect();remember();};$('scope').onchange=$('filter').onchange=()=>{list();inspect();remember();};
    $('refresh').onclick=()=>{if(state.busy)return;setBusy(true);post({type:'refresh'});};
    async function receive(m){
        if(m.type==='map'){const pending=pendingMaps.get(m.mapId);pendingMaps.delete(m.mapId);pending?.resolve(m.map);return;}
        if(m.type==='error'){setBusy(false);for(const p of pendingMaps.values())p.reject(Error(m.message));pendingMaps.clear();mapCache.clear();if($('return-dialog').open)returnError(m.message);else notice(m.message);return;}
        if(m.type==='catalog'||m.type==='created'){
            state.catalog=m.catalog;setBusy(false);mapCache.clear();preview.clear();
            if(m.viewState){const v=m.viewState;state.mapId=v.mapId??-1;state.linkId=v.linkId;$('map-search').value=v.mapSearch||'';$('link-search').value=v.search||'';$('scope').value=v.scope||'all';$('filter').value=v.filter||'all';}
            if(m.type==='created'){$('return-dialog').close();state.proposal=null;state.mapId=m.created.mapId;state.linkId=state.catalog.links.find(l=>l.sourceMapId===m.created.mapId&&l.eventId===m.created.eventId)?.id;$('scope').value='all';$('filter').value='all';$('link-search').value='';notice(`Creato evento #${m.created.eventId} in ${name(m.created.mapId)}. Il collegamento originale resta invariato.`);}
            render();return;
        }
        if(m.type==='proposal'){
            state.proposal=m.proposal;setBusy(false);$('proposal').hidden=false;const evt=m.proposal.nativeEvent,page=evt.pages[0],args=page.list[0].parameters;
            $('proposal-summary').textContent=`${name(m.proposal.mapId)} · Evento #${m.proposal.eventId} · ${evt.name}\nPosizione (${evt.x}, ${evt.y}) · ${page.trigger===0?'Pulsante azione':'Contatto giocatore'} · nessuna condizione\nTrasferisce in ${name(args[1])} alle coordinate (${args[2]}, ${args[3]}).`;
            $('proposal-summary').style.whiteSpace='pre-line';$('proposal-event').textContent=JSON.stringify(evt,null,2);$('return-create').focus();
        }
        if(m.type==='validated'){invalidate();setBusy(false);$('return-feedback').textContent='Sorgenti verificate. Prepara nuovamente l’anteprima prima della creazione.';}
    }
    window.ZiapMapLinks={state,receive,getMap,preview};window.chrome?.webview?.addEventListener('message',e=>receive(e.data));post({type:'ready'});
})();
