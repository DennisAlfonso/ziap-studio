(() => {
    'use strict';
    const $=id=>document.getElementById(id),author=window.ZiapTilesetAuthoring,root=window.ZIAP_PROJECT_ROOT||'https://project.ziap/';
    const state={data:null,usage:{},mode:'native',tilesetId:0,sheet:'A',channel:'movement',nativeTool:'passage',tool:'select',selection:[],zoom:1,pending:false,loading:true,space:false,stroke:null,selectedShape:null,previewFlags:new Map()};
    const bitmaps=new Map(),materialIssues=new Map();let mainLayout,paletteLayout,loadToken=0,paletteStart=null,pan=null,settingsKey='';
    const imagePicker=window.ZiapTilesetImagePicker.create({loadImage:async name=>{const image=bitmap(name);await waitImage(image,name);return image;},openFolder:()=>post({type:'openTilesetsFolder'})});
    const nativeNames={passage:'Passaggio',directions:'Passaggio in 4 direzioni',ladder:'Scala',bush:'Cespuglio',counter:'Contatore',damage:'Danni terreno',terrain:'Etichetta terreno'};
    const toolNames={select:'Seleziona / sposta',rect:'Rettangolo',circle:'Cerchio',brush:'Pennello a pixel'};
    function post(m){if(window.ZIAP_TEST_HOST)window.ZIAP_TEST_HOST(m);else window.chrome?.webview?.postMessage(m);}
    function notice(text){$('notice').textContent=text||'';$('notice').hidden=!text;}
    function node(tag,text,className){const el=document.createElement(tag);if(text!==undefined)el.textContent=text;if(className)el.className=className;return el;}
    function icon(button,name){const el=node('span',undefined,'icon');el.setAttribute('aria-hidden','true');el.style.setProperty('--icon',`url("https://studio.ziap/Icons/Ionicons/${name}.svg")`);button.prepend(el);}
    document.querySelectorAll('[data-icon]').forEach(b=>icon(b,b.dataset.icon));
    async function script(relative){await new Promise((resolve,reject)=>{const s=document.createElement('script');s.src=new URL(relative,root).href;s.onload=resolve;s.onerror=()=>reject(Error('Sorgente non disponibile: '+relative));document.head.append(s);});}
    const ts=()=>state.data?.native?.[state.tilesetId];
    const flag=id=>state.previewFlags.get(state.tilesetId+':'+id)??ts()?.flags[id]??0;
    const ids=()=>[...new Set(state.selection.flat().filter(id=>id>0))];
    const targets=()=>[...new Set(ids().flatMap(id=>$('all-variants').checked?author.variants(id):[id]))];
    const profile=id=>state.data?.pixel?.tilesets?.[state.tilesetId]?.tiles?.[id];
    const canEdit=()=>!!state.data&&!state.pending&&!state.loading&&!state.data.saving&&!state.data.safety?.blocked;
    const sourceChanged=()=>{const p=state.data?.pixel?.tilesets?.[state.tilesetId];return p&&JSON.stringify(p.sourceNames)!==JSON.stringify(ts()?.tilesetNames);};
    function metadataChanges(){if(!ts())return{};const changes={};for(const [id,key] of [['set-name','name'],['set-mode','mode'],['set-note','note']]){const value=key==='mode'?+$('set-mode').value:$(id).value;if(value!==(ts()[key]??(key==='mode'?1:'')))changes[key]=value;}return changes;}
    function controls(){
        const blocked=!canEdit(),formDirty=Object.keys(metadataChanges()).length>0;
        $('add-tileset').disabled=blocked||state.data?.native?.length>9999;
        $('refresh-images').disabled=state.pending||state.loading;
        for(const input of document.querySelectorAll('#tileset-settings input,#tileset-settings select,#tileset-settings textarea'))input.disabled=blocked||!ts();
        for(const button of document.querySelectorAll('[data-image-slot]'))button.disabled=blocked||!ts();
        for(const b of document.querySelectorAll('[data-preview-slot]'))b.disabled=state.pending||state.loading||!ts();
        imagePicker.setEnabled(!blocked);
        $('save').disabled=state.pending||state.loading||!(state.data?.dirty||formDirty)||!state.data?.safety?.canSave||state.data?.saving;
        $('publish').disabled=blocked||!state.data?.bridgeReady||sourceChanged()||state.data?.pixelPublished;$('undo').disabled=blocked||!state.data?.canUndo;$('redo').disabled=blocked||!state.data?.canRedo;
        for(const b of document.querySelectorAll('[data-mode]'))if(b.tagName==='BUTTON'){const selected=b.dataset.mode===state.mode;b.classList.toggle('active',selected);b.setAttribute('aria-selected',String(selected));b.disabled=state.pending||state.loading;}
        for(const b of document.querySelectorAll('[data-native-tool]')){b.classList.toggle('active',b.dataset.nativeTool===state.nativeTool);b.setAttribute('aria-pressed',String(b.dataset.nativeTool===state.nativeTool));b.disabled=blocked;}
        for(const b of document.querySelectorAll('[data-tool]')){b.classList.toggle('active',b.dataset.tool===state.tool);b.setAttribute('aria-pressed',String(b.dataset.tool===state.tool));b.disabled=blocked||sourceChanged();}
        for(const b of document.querySelectorAll('[data-channel]')){b.classList.toggle('active',b.dataset.channel===state.channel);b.setAttribute('aria-pressed',String(b.dataset.channel===state.channel));}
        for(const b of document.querySelectorAll('[data-sheet]')){b.classList.toggle('active',b.dataset.sheet===state.sheet);b.setAttribute('aria-selected',String(b.dataset.sheet===state.sheet));b.disabled=state.pending||state.loading;}
        for(const id of ['collision-mode','full-tile','copy-channel','rebase-profile','install-bridge'])$(id).disabled=blocked||!ids().length||(id!=='rebase-profile'&&sourceChanged());
        $('rebase-profile').disabled=blocked||!sourceChanged();$('install-bridge').disabled=blocked;$('install-bridge').hidden=!!state.data?.bridgeReady;
        $('bridge-message').textContent=state.data?.bridgeReady?'Bridge Pixel-Free disponibile. Applica pubblica i profili condivisi; ricarica il playtest per usarli.':'Per usare Pixel-Free nel gioco occorre aggiornare il bridge. Le forme possono essere preparate e salvate in bozza.';
        $('terrain-choice').hidden=state.nativeTool!=='terrain';
        $('safety').hidden=!state.data?.safety?.blocked;$('safety-message').textContent=state.data?.safety?.message||'';
        $('revalidate').disabled=state.pending||state.data?.safety?.makerRunning||state.data?.safety?.checkFailed;
        $('export-recovery').disabled=state.pending||state.loading||!state.data?.safety?.canSave;
        $('status-tool').textContent=state.mode==='native'?nativeNames[state.nativeTool]:toolNames[state.tool];$('status-zoom').textContent=Math.round(state.zoom*100)+'%';
        $('mode-state').textContent=state.mode==='native'?(state.data?.nativeDirty?'Native · da salvare':'Native · nel database'):sourceChanged()?'Pixel-Free · da riallineare':state.data?.pixelPublished?'Pixel-Free · applicato':state.data?.pixelDirty?'Pixel-Free · da salvare':'Pixel-Free · bozza';
        $('save-state').textContent=state.pending?'Registrazione…':state.data?.saving?'Salvataggio…':`Native: ${state.data?.nativeDirty?'da salvare':'salvate'} · Pixel-Free: ${state.data?.pixelPublished?'applicato nel gioco':state.data?.pixelDirty?'da salvare':state.data?.pixelDraftSaved?'bozza salvata':'nessuna modifica'}`;
        $('workspace-hint').textContent=state.mode==='native'?'Clic: cambia la proprietà · trascina: applica lo stesso valore · destro: ciclo inverso · autotile: famiglia intera':state.tool==='select'?'Clic: seleziona una forma · Spazio o tasto centrale: sposta · la grafica non determina automaticamente l’ingombro':'Trascina per disegnare. Il tratto viene diviso fra i tile del gruppo; Esc lo annulla.';
    }
    function exportViewState(){return{mode:state.mode,tilesetId:state.tilesetId,sheet:state.sheet,channel:state.channel,nativeTool:state.nativeTool,tool:state.tool,selection:state.selection,zoom:state.zoom,search:$('tileset-search').value,allVariants:$('all-variants').checked,sidebarWidth:document.querySelector('.navigator').getBoundingClientRect().width};}
    function remember(){if(!state.loading&&state.data)post({type:'viewState',state:exportViewState()});}
    function command(type,extra={}){if(state.pending||state.loading)return;if(!['save','revalidate','mode','export','refreshImages'].includes(type)&&!canEdit())return;notice();state.pending=true;controls();post({type,revision:state.data.revision,...extra});}
    async function receive(m){
        try{
            if(m.type==='tilesetsFolderOpened'){imagePicker.folderOpened(m);return;}
            if(m.type==='select'){
                if(state.pending||state.loading){state.requestedSelection=m;return;}
                const v=m.viewState;if(state.data.native[v.tilesetId]){state.mode=v.mode;state.tilesetId=v.tilesetId;state.sheet='A';state.selection=[];document.body.dataset.mode=state.mode;await loadMaterials();if(state.mode==='pixel')fit();}return;
            }
            if(m.type==='bootstrap'){
                state.data=m.state;state.usage=m.usage||{};
                await script('js/libs/pixi.js');await script('js/rmmz_core.js');Utils.setEncryptionInfo(!!m.system?.hasEncryptedImages,false,m.system?.encryptionKey||'');
                const v=m.viewState||{};state.mode=['native','pixel'].includes(v.mode)?v.mode:'native';state.sheet=['A','B','C','D','E'].includes(v.sheet)?v.sheet:'A';state.channel=author.channelNames[v.channel]?v.channel:'movement';state.nativeTool=nativeNames[v.nativeTool]?v.nativeTool:'passage';state.tool=toolNames[v.tool]?v.tool:'select';
                state.tilesetId=state.data.native[v.tilesetId]?v.tilesetId:state.data.native.findIndex(Boolean);state.selection=v.selection||[];state.zoom=Number.isFinite(v.zoom)?Math.max(.2,Math.min(8,v.zoom)):1;$('tileset-search').value=v.search||'';$('all-variants').checked=!!v.allVariants;
                if(v.sidebarWidth)setSidebar(v.sidebarWidth);document.body.dataset.mode=state.mode;await loadMaterials(true);post({type:'mode',mode:state.mode});return;
            }
            const previous=JSON.stringify([state.tilesetId,ts()?.tilesetNames]);
            if(m.state){state.data=m.state;state.mode=m.state.mode||state.mode;}
            if(m.type==='tilesetAdded'){state.tilesetId=m.tilesetId;state.sheet='A';state.selection=[];$('tileset-search').value='';}
            if(!ts())state.tilesetId=state.data.native.findIndex((s,i)=>i>0&&s);
            if(state.data?.safety?.blocked&&(state.stroke||pan))cancelStroke();
            if(['ack','result','error','tilesetAdded','tilesetUpdated','imagesRefreshed'].includes(m.type)){state.pending=false;state.previewFlags.clear();state.stroke=null;}
            if(m.type==='error')state.saveAfterMetadata=false;
            if(m.type==='error'||m.type==='result')notice(m.message);
            if(m.type==='imagesRefreshed'){bitmaps.clear();await loadMaterials(true);}
            else if(previous!==JSON.stringify([state.tilesetId,ts()?.tilesetNames]))await loadMaterials(true);
            else render();
            if(state.focusSlot!==undefined&&!state.loading&&!state.pending){const slot=state.focusSlot;delete state.focusSlot;focusSlot(slot);$('image-slot-'+slot)?.focus({preventScroll:true});}
            if(m.type==='tilesetAdded')remember();
            if(m.type==='tilesetUpdated'&&state.saveAfterMetadata){state.saveAfterMetadata=false;command('save');}
            if(state.requestedSelection&&!state.pending&&!state.loading){const requested=state.requestedSelection;state.requestedSelection=null;await receive(requested);}
        }catch(e){state.loading=false;state.pending=false;$('loading').hidden=true;notice(e.message||String(e));controls();}
    }
    function fillTilesets(){const list=$('tilesets'),scroll=list.scrollTop,changed=list.dataset.selected!==String(state.tilesetId),query=$('tileset-search').value.trim().toLocaleLowerCase('it');list.replaceChildren();let count=0;
        for(const set of state.data.native.filter(Boolean)){if(query&&!`${String(set.id).padStart(3,'0')} ${set.name}`.toLocaleLowerCase('it').includes(query))continue;count++;const b=node('button');b.dataset.tilesetId=set.id;b.setAttribute('role','option');b.setAttribute('aria-selected',String(set.id===state.tilesetId));b.classList.toggle('selected',set.id===state.tilesetId);b.disabled=state.pending;
            b.append(node('span',String(set.id).padStart(3,'0'),'set-id'),node('span',set.name||'Senza nome','set-name'),node('span',String(state.usage[set.id]?.length||0),'set-count'));b.onclick=()=>chooseTileset(set.id);list.append(b);}
        $('tileset-count').textContent=count+'/'+state.data.native.filter(Boolean).length;
        list.scrollTop=scroll;if(changed)list.querySelector('[aria-selected="true"]')?.scrollIntoView({block:'nearest'});list.dataset.selected=state.tilesetId;
    }
    const hasImage=name=>!state.data?.images||state.data.images.names.some(image=>image.toLowerCase()===name.toLowerCase());
    const missingImage=name=>`${name}.png non trovato in ${state.data?.images?.directory||'img/tilesets/'}`;
    function bitmap(name){if(!hasImage(name))return null;if(!bitmaps.has(name))bitmaps.set(name,Bitmap.load(new URL('img/tilesets/'+name.split('/').map(encodeURIComponent).join('/')+'.png',root).href));return bitmaps.get(name);}
    async function waitImage(b,name){if(!b)throw Error(missingImage(name));const start=performance.now();while(!b.isReady()){if(b.isError()||performance.now()-start>15000)throw Error(`${name}.png non caricabile in ${state.data?.images?.directory||'img/tilesets/'} (file non leggibile o formato non valido).`);await new Promise(r=>setTimeout(r,25));}}
    async function loadMaterials(keep=false){const token=++loadToken;state.loading=true;$('loading').hidden=false;controls();
        try{const set=ts()||{tilesetNames:Array(9).fill('')},issues=new Map();await Promise.all([...new Set(set.tilesetNames.filter(Boolean))].map(async name=>{try{await waitImage(bitmap(name),name);}catch(e){issues.set(name,e.message);}}));if(token!==loadToken)return;
            materialIssues.clear();for(const [name,message] of issues)materialIssues.set(name,message);
            paletteLayout=author.layout(set,state.sheet,32);mainLayout=author.layout(set,state.sheet,state.data.tileSize);
            const available=new Set(paletteLayout.records.map(r=>r.id));if(!keep||!state.selection.length||state.selection.flat().some(id=>!available.has(id)&&!paletteLayout.records.some(r=>author.variants(r.id).includes(id)))){const first=paletteLayout.records.find(r=>r.id>0);state.selection=first?[[first.id]]:[];}
            state.selectedShape=null;state.loading=false;$('loading').hidden=true;render();if(state.mode==='pixel'&&!keep)fit();remember();
        }catch(e){if(token!==loadToken)return;state.loading=false;$('loading').hidden=true;notice(e.message);controls();}
    }
    async function chooseTileset(id){if(state.pending||state.loading)return;state.tilesetId=id;state.selection=[];state.selectedShape=null;state.zoom=state.mode==='pixel'?4:1;await loadMaterials();}
    function drawTile(ctx,id,x,y,size){if(!id)return;const set=ts(),p=Tilemap.prototype,tile=state.data.tileSize;
        const source=set.tilesetNames[author.slot(id)];if(!source||materialIssues.has(source)){ctx.fillStyle='#59452b55';ctx.fillRect(x,y,size,size);ctx.strokeStyle='#ad834866';ctx.beginPath();ctx.moveTo(x,y);ctx.lineTo(x+size,y+size);ctx.stroke();return;}
        const draw={tileWidth:tile,tileHeight:tile,animationFrame:0,flags:set.flags,_isTableTile:p._isTableTile,_addNormalTile:p._addNormalTile,_addAutotile:p._addAutotile};
        p._addTile.call(draw,{addRect(slot,sx,sy,dx,dy,w,h){const name=set.tilesetNames[slot],b=name&&bitmap(name);if(b?.isReady())ctx.drawImage(b.image||b.canvas,sx,sy,w,h,x+dx*size/tile,y+dy*size/tile,w*size/tile,h*size/tile);}},id,0,0);
    }
    function drawPalette(){const c=$('palette');c.width=paletteLayout.width;c.height=paletteLayout.height;const ctx=c.getContext('2d');ctx.imageSmoothingEnabled=false;
        for(const section of paletteLayout.sections){ctx.fillStyle='#1b222a';ctx.fillRect(0,section.y,c.width,22);ctx.fillStyle='#b7c8d6';ctx.font='11px Segoe UI';ctx.fillText(section.label,7,section.y+15);}
        for(const r of paletteLayout.records){drawTile(ctx,r.id,r.x,r.y,32);if(state.selection.flat().some(id=>author.variants(r.id).includes(id))){ctx.strokeStyle='#c5efff';ctx.lineWidth=2;ctx.strokeRect(r.x+1,r.y+1,30,30);}}
    }
    function shapePath(ctx,s){ctx.beginPath();if(s.type==='circle')ctx.arc(s.x,s.y,s.radius,0,Math.PI*2);else ctx.rect(s.x,s.y,s.width,s.height);}
    function nativeOverlay(ctx,id,x,y,size){const f=flag(id),tool=state.nativeTool;ctx.save();ctx.translate(x,y);ctx.font=`bold ${Math.max(14,size*.48)}px Segoe UI`;ctx.textAlign='center';ctx.textBaseline='middle';ctx.lineWidth=3;ctx.strokeStyle='#10202ddd';
        if(tool==='directions'){for(const [bit,s,px,py] of [[8,'↑',.5,.18],[2,'←',.18,.5],[4,'→',.82,.5],[1,'↓',.5,.82]]){ctx.fillStyle=f&bit?'#ff8b79':'#d9f6ec';ctx.strokeText(s,size*px,size*py);ctx.fillText(s,size*px,size*py);}}
        else{let text;if(tool==='passage')text=f&16?'★':f&15?'×':'○';else if(tool==='terrain')text=String(f>>12);else text=f&({ladder:32,bush:64,counter:128,damage:256})[tool]?'○':'·';ctx.fillStyle=tool==='passage'&&f&15&&!(f&16)?'#ffa795':'#e3f7ff';ctx.strokeText(text,size/2,size/2);ctx.fillText(text,size/2,size/2);}ctx.restore();}
    function draw(){if(!ts()||!mainLayout)return;const tile=state.data.tileSize,pixel=state.mode==='pixel',width=pixel?(state.selection[0]?.length||1)*tile:mainLayout.width,height=pixel?Math.max(1,state.selection.length)*tile:mainLayout.height;
        const z=state.zoom=Math.min(state.zoom,8192/Math.max(width,height)),c=$('stage');c.width=Math.max(1,Math.ceil(width*z));c.height=Math.max(1,Math.ceil(height*z));const ctx=c.getContext('2d');ctx.scale(z,z);ctx.imageSmoothingEnabled=false;
        $('empty').hidden=!!mainLayout.records.length;
        if(!pixel){for(const section of mainLayout.sections){ctx.fillStyle='#202b35';ctx.fillRect(0,section.y,width,22);ctx.fillStyle='#c7d8e6';ctx.font='12px Segoe UI';ctx.fillText(section.label,8,section.y+15);}for(const r of mainLayout.records){drawTile(ctx,r.id,r.x,r.y,tile);nativeOverlay(ctx,r.id,r.x,r.y,tile);ctx.strokeStyle='#8495a333';ctx.lineWidth=1/z;ctx.strokeRect(r.x,r.y,tile,tile);if(state.selection.flat().includes(r.id)){ctx.strokeStyle='#9cddff';ctx.lineWidth=2/z;ctx.strokeRect(r.x+1,r.y+1,tile-2,tile-2);}}}
        else for(let row=0;row<state.selection.length;row++)for(let col=0;col<state.selection[row].length;col++){
            const id=state.selection[row][col],x=col*tile,y=row*tile;drawTile(ctx,id,x,y,tile);const rule=profile(id)?.[state.channel];ctx.save();ctx.translate(x,y);
            if(!rule||rule.mode==='inherit'){if(state.channel==='movement'&&!(flag(id)&16)&&(flag(id)&15)){ctx.fillStyle='#eeaa4a44';ctx.fillRect(0,0,tile,tile);}}
            else if(rule.mode==='shapes'){ctx.fillStyle='#62d6e249';ctx.strokeStyle='#8feaff';ctx.lineWidth=1/z;for(const s of rule.shapes){shapePath(ctx,s);ctx.fill();ctx.stroke();}}
            ctx.restore();ctx.strokeStyle='#c9d6df77';ctx.lineWidth=1/z;ctx.strokeRect(x,y,tile,tile);
        }
        if(pixel&&z>=4){ctx.strokeStyle='#c3d6e722';ctx.lineWidth=.6/z;for(let x=0;x<=width;x++){ctx.beginPath();ctx.moveTo(x,0);ctx.lineTo(x,height);ctx.stroke();}for(let y=0;y<=height;y++){ctx.beginPath();ctx.moveTo(0,y);ctx.lineTo(width,y);ctx.stroke();}}
        if(pixel&&state.stroke?.shapes){ctx.fillStyle='#ffffff44';ctx.strokeStyle='#fff';ctx.lineWidth=1/z;for(const s of state.stroke.shapes){shapePath(ctx,s);ctx.fill();ctx.stroke();}}
        if(pixel&&state.selectedShape){const selected=state.selectedShape,s=profile(selected.id)?.[state.channel]?.shapes?.[selected.index];if(s){ctx.save();ctx.translate(selected.col*tile,selected.row*tile);ctx.strokeStyle='#fff';ctx.lineWidth=2/z;shapePath(ctx,s);ctx.stroke();ctx.restore();}}
    }
    function render(){if(!state.data)return;document.body.dataset.mode=state.mode;fillTilesets();renderSettings();renderWarnings();controls();if(!ts()){$('tileset-name').textContent='Nessun tileset';$('empty').textContent='Nessun tileset. Premi + per aggiungere il primo ID vuoto.';$('empty').hidden=false;$('stage').width=1;$('palette').height=1;return;}
        $('tileset-name').textContent=String(state.tilesetId).padStart(3,'0')+' · '+ts().name;$('selection-name').textContent=state.selection.length?`${state.selection[0].length} × ${state.selection.length} tile · ${state.data.tileSize} px`:'Nessuna selezione';
        const usage=state.usage[state.tilesetId]||[];$('usage-count').textContent=usage.length;$('usage').replaceChildren(...usage.map(m=>{const el=node('div',undefined,'usage-item');el.append(node('span',String(m.id).padStart(3,'0')),document.createTextNode(m.name));return el;}));
        if(mainLayout){drawPalette();draw();renderInspector();}controls();
    }
    function renderWarnings(){const warnings=$('asset-warnings'),set=ts(),messages=[];
        if(state.data.images?.warning)messages.push(state.data.images.warning);
        if(set&&!set.tilesetNames.some(Boolean))messages.push('Tileset vuoto. Assegna le immagini A1–E nelle Proprietà.');
        for(const message of materialIssues.values())messages.push(message);
        warnings.replaceChildren(...messages.map(text=>node('p',text)));warnings.hidden=!messages.length;
        $('empty').textContent='Questo foglio non contiene materiali. Assegna le immagini nelle Proprietà.';
    }
    function renderSettings(){const set=ts();
        for(const [id,value] of [['set-name',set?.name||''],['set-mode',set?.mode??1],['set-note',set?.note||'']])if(document.activeElement!==$(id))$(id).value=value;
        $('images-directory').textContent=state.data.images?.directory||'img/tilesets/';
        const key=JSON.stringify([state.tilesetId,set?.tilesetNames,state.data.images?.names,[...materialIssues]]);if(key===settingsKey)return;settingsKey=key;
        const panel=$('image-slots');panel.replaceChildren();if(!set)return;
        const labels=['Animazioni','Terreno','Edifici','Pareti','Normali','Superiori','Superiori','Superiori','Superiori'];
        for(let slot=0;slot<9;slot++){const name=set.tilesetNames[slot],row=node('div',undefined,'image-slot'),label=node('label',author.slots[slot]),button=node('button',name||'(Nessuno)','image-slot-button'),preview=node('button','↗');
            button.id='image-slot-'+slot;button.dataset.imageSlot=slot;button.setAttribute('aria-label',`${author.slots[slot]} · ${labels[slot]} · ${name||'(Nessuno)'}`);button.setAttribute('aria-haspopup','dialog');button.setAttribute('aria-controls','image-picker');label.htmlFor=button.id;button.title=name||'(Nessuno)';button.onclick=()=>openImagePicker(slot);
            const show=async()=>{state.sheet=slot<5?'A':author.slots[slot];state.selection=[];await loadMaterials();focusSlot(slot);};
            preview.dataset.previewSlot=slot;preview.title=`Mostra ${author.slots[slot]} · ${labels[slot]}`;preview.setAttribute('aria-label',preview.title);preview.onclick=show;row.append(label,button,preview);
            if(name&&materialIssues.has(name)){row.classList.add('missing');row.title=materialIssues.get(name);row.append(node('span',materialIssues.get(name),'slot-warning'));}panel.append(row);
        }
    }
    function openImagePicker(slot){if(!canEdit()||!ts())return;const tilesetId=state.tilesetId,current=ts().tilesetNames[slot];$('image-slot-'+slot).focus({preventScroll:true});
        imagePicker.open({slotLabel:author.slots[slot],current,names:state.data.images?.names||[],onConfirm:name=>{
            if(!canEdit()||state.tilesetId!==tilesetId||ts()?.tilesetNames[slot]!==current){notice('Il tileset è cambiato. Riapri la selezione dell’immagine.');return;}
            if(name===current)return;const names=[...ts().tilesetNames];names[slot]=name;state.sheet=slot<5?'A':author.slots[slot];state.selection=[];state.focusSlot=slot;updateTileset({tilesetNames:names});
        }});
    }
    function focusSlot(slot){const record=paletteLayout?.records.find(r=>r.section.slot===slot&&r.id>0);if(!record)return;state.selection=[[record.id]];render();
        if(state.mode==='pixel')fit();else{const section=mainLayout.sections.find(s=>s.slot===slot);$('viewport').scrollTop=$('stage').offsetTop+section.y*state.zoom-24;}remember();}
    function updateTileset(changes){if(!canEdit()||!ts())return;state.mode='native';command('tileset',{tilesetId:state.tilesetId,changes});remember();}
    function saveFromUi(){if(!canEdit())return;const changes=metadataChanges();if(Object.keys(changes).length){state.saveAfterMetadata=true;updateTileset(changes);}else command('save');}
    function field(parent,label,input){const el=node('label',label,'field');el.append(input);parent.append(el);return input;}
    function renderInspector(){
        const selected=state.selection.flat()[0],native=$('native-properties');native.replaceChildren();$('native-selection').textContent=selected===undefined?'Seleziona un tile.':`Tile ${selected}${selected>=2048?' · '+author.variants(selected).length+' varianti nella famiglia':''}`;
        $('status-tile').textContent=selected===undefined?'—':`Tile ${selected} · ${state.selection.flat().length} selezionati`;
        if(selected!==undefined){const f=flag(selected),pass=node('select');for(const [v,label]of [[0,'○ Percorribile'],[15,'× Bloccato'],[16,'★ Sopra / eredita']])pass.add(new Option(label,v));pass.value=f&16?16:f&15?15:0;field(native,'Passaggio',pass);pass.disabled=!canEdit()||selected===0;pass.onchange=()=>applyNative(author.variants(selected),{mask:31,value:+pass.value});
            const dirs=node('div',undefined,'directions');for(const[bit,label]of [[8,'↑'],[2,'←'],[4,'→'],[1,'↓']]){const b=node('button',label);b.classList.toggle('active',!!(f&bit));b.title=f&bit?'Direzione bloccata':'Direzione consentita';b.setAttribute('aria-label',label+' · '+b.title);b.disabled=!canEdit()||selected===0;b.onclick=()=>applyNative(author.variants(selected),{mask:bit,value:f&bit?0:bit});dirs.append(b);}native.append(dirs);
            for(const [mask,label]of [[32,'Scala'],[64,'Cespuglio'],[128,'Contatore'],[256,'Danni terreno']]){const row=node('label',undefined,'native-property'),check=node('input');check.type='checkbox';check.checked=!!(f&mask);check.disabled=!canEdit();row.append(document.createTextNode(label),check);check.onchange=()=>applyNative(author.variants(selected),{mask,value:check.checked?mask:0});native.append(row);}
            const tag=node('select');for(let i=0;i<8;i++)tag.add(new Option(i,i));if(f>>12>7)tag.add(new Option((f>>12)+' · valore sorgente',f>>12));tag.value=f>>12;tag.disabled=!canEdit();field(native,'Etichetta terreno',tag);tag.onchange=()=>applyNative(author.variants(selected),{mask:0xf000,value:+tag.value<<12});
        }
        const variants=$('variant');variants.replaceChildren();const v=selected>=2048?author.variants(selected):[];$('variant-field').hidden=v.length===0||state.selection.flat().length!==1;for(const id of v)variants.add(new Option('Variante '+(id-v[0]+1)+' · tile '+id,id));variants.value=selected;
        $('pixel-selection').textContent=selected===undefined?'Scegli un materiale dalla palette.':`Tile ${selected}${state.selection.flat().length>1?' e altri '+(state.selection.flat().length-1):''} · ${$('all-variants').checked?'famiglie intere':'varianti selezionate'}`;
        const modes=ids().map(id=>profile(id)?.[state.channel]?.mode||'inherit');$('collision-mode').value=modes.every(m=>m===modes[0])?modes[0]||'inherit':'mixed';
        const list=$('shape-list');list.replaceChildren();let count=0;for(let row=0;row<state.selection.length;row++)for(let col=0;col<state.selection[row].length;col++){
            const id=state.selection[row][col];for(const[sIndex,s]of(profile(id)?.[state.channel]?.shapes||[]).entries()){count++;const item=node('div',undefined,'shape-row'),select=node('button',`Tile ${id} · ${s.type==='circle'?'Cerchio r '+s.radius:'Rettangolo '+s.width+' × '+s.height}`),remove=node('button','×');remove.setAttribute('aria-label','Elimina questa forma');remove.disabled=!canEdit();item.classList.toggle('selected',state.selectedShape?.id===id&&state.selectedShape?.index===sIndex);select.onclick=()=>{state.selectedShape={id,index:sIndex,row,col};renderInspector();draw();};remove.onclick=()=>modifyProfile(id,p=>{p[state.channel].shapes.splice(sIndex,1);if(!p[state.channel].shapes.length)p[state.channel]={mode:'clear',shapes:[]};});item.append(select,remove);list.append(item);}}
        $('shape-count').textContent=count;if(!count)list.append(node('p','Nessuna forma personalizzata in questa vista.','hint'));renderShapeProperties();
        const comparison=$('source-comparison');comparison.replaceChildren();const stored=state.data.pixel?.tilesets?.[state.tilesetId]?.sourceNames;
        for(let i=0;i<9;i++)if(stored&&stored[i]!==ts().tilesetNames[i])comparison.append(node('p',`${author.slots[i]}: ${stored[i]||'(vuoto)'} → ${ts().tilesetNames[i]||'(vuoto)'}`));
        if(!sourceChanged())comparison.append(node('p','I fogli assegnati corrispondono al profilo.','hint'));
    }
    function renderShapeProperties(){const panel=$('shape-properties');panel.replaceChildren();const chosen=state.selectedShape,s=chosen&&profile(chosen.id)?.[state.channel]?.shapes?.[chosen.index];if(!s)return;panel.append(node('h3','Forma selezionata · pixel nel tile'));const grid=node('div',undefined,'geometry'),inputs={};for(const key of ['x','y',...(s.type==='circle'?['radius']:['width','height'])]){const input=node('input');input.type='number';input.step='1';input.min='0';input.value=s[key];inputs[key]=input;field(grid,({x:'X',y:'Y',radius:'Raggio',width:'Larghezza',height:'Altezza'})[key],input);}panel.append(grid);const apply=node('button','Applica proprietà');apply.disabled=!canEdit();apply.onclick=()=>{const next={...s};for(const[key,input]of Object.entries(inputs)){if(input.value===''||!Number.isSafeInteger(+input.value)){notice('Inserisci pixel interi.');return;}next[key]=+input.value;}modifyProfile(chosen.id,p=>p[state.channel].shapes[chosen.index]=next);};panel.append(apply);}
    function applyNative(tileIds,op){if(!canEdit())return;command('flags',{changes:tileIds.map(tileId=>({tilesetId:state.tilesetId,tileId,...op}))});}
    function modifyProfile(id,callback){if(!canEdit()||sourceChanged())return;command('pixel',{tilesetId:state.tilesetId,changes:author.editProfiles(state.data.pixel,state.tilesetId,[id],callback)});}
    function changeMode(mode){if(!canEdit()||sourceChanged()||mode==='mixed')return;if(mode==='shapes'){state.tool='rect';controls();notice('Disegna una forma per sostituire la collisione ereditata.');return;}command('pixel',{tilesetId:state.tilesetId,changes:author.editProfiles(state.data.pixel,state.tilesetId,targets(),p=>{if(mode==='inherit')delete p[state.channel];else p[state.channel]={mode:'clear',shapes:[]};})});}
    function canvasPoint(e){const r=$('stage').getBoundingClientRect();return{x:(e.clientX-r.left)/state.zoom,y:(e.clientY-r.top)/state.zoom};}
    function recordAt(layout,p,size){return layout?.records.find(r=>p.x>=r.x&&p.x<r.x+size&&p.y>=r.y&&p.y<r.y+size);}
    function selectPalette(a,b){if(!a||!b||a.section!==b.section)return;const records=paletteLayout.records,x0=Math.min(a.col,b.col),x1=Math.max(a.col,b.col),y0=Math.min(a.row,b.row),y1=Math.max(a.row,b.row);state.selection=[];for(let y=y0;y<=y1;y++){const row=[];for(let x=x0;x<=x1;x++)row.push(records.find(r=>r.section===a.section&&r.row===y&&r.col===x)?.id||0);state.selection.push(row);}state.selectedShape=null;drawPalette();renderInspector();draw();controls();}
    function addNativeStroke(r){if(!r||!state.stroke)return;for(const edit of author.changesForFlags(state.tilesetId,[r.id],state.stroke.op)){const key=edit.tilesetId+':'+edit.tileId;state.stroke.changes.set(key,edit);state.previewFlags.set(key,(flag(edit.tileId)&~edit.mask)|edit.value);}state.selection=[[r.id]];}
    function pixelPreview(p){const s=state.stroke,tile=state.data.tileSize,w=state.selection[0].length*tile,h=state.selection.length*tile;if(s.tool==='brush'){if(s.points.length>2048)throw Error('Tratto troppo lungo.');s.points.push(p);s.shapes=author.brush(s.points,s.size,w,h);}else{const shape=author.geometry(s.start,p,s.tool,w,h);s.shapes=shape?[shape]:[];}draw();}
    $('stage').addEventListener('contextmenu',e=>e.preventDefault());
    $('stage').addEventListener('pointerdown',e=>{
        if(state.loading||state.pending||!state.data)return;if(![0,1,2].includes(e.button))return;$('viewport').focus();
        if(state.space||e.button===1){pan={x:e.clientX,y:e.clientY,left:$('viewport').scrollLeft,top:$('viewport').scrollTop};$('stage').setPointerCapture(e.pointerId);return;}
        const p=canvasPoint(e);if(state.mode==='native'){if(!canEdit())return;const r=recordAt(mainLayout,p,state.data.tileSize);if(!r)return;state.stroke={native:true,last:p,op:author.nativeOperation(flag(r.id),state.nativeTool,(p.x-r.x)/state.data.tileSize,(p.y-r.y)/state.data.tileSize,$('terrain-tag').value,e.button===2),changes:new Map()};addNativeStroke(r);$('stage').setPointerCapture(e.pointerId);renderInspector();draw();return;}
        if(state.tool==='select'){const tile=state.data.tileSize,col=Math.floor(p.x/tile),row=Math.floor(p.y/tile),id=state.selection[row]?.[col],shapes=profile(id)?.[state.channel]?.shapes||[];for(let i=shapes.length-1;i>=0;i--){const s=shapes[i],x=p.x-col*tile,y=p.y-row*tile;if(s.type==='circle'?(x-s.x)**2+(y-s.y)**2<=s.radius**2:x>=s.x&&y>=s.y&&x<=s.x+s.width&&y<=s.y+s.height){state.selectedShape={id,index:i,row,col};renderInspector();draw();break;}}return;}
        if(e.button!==0||!canEdit()||sourceChanged()||!ids().length)return;const channels=Object.keys(author.channelNames).filter(c=>$('draw-'+c).checked);if(!channels.length){notice('Scegli cosa blocca la nuova forma.');return;}
        state.stroke={tool:state.tool,start:p,points:[p],size:Math.max(1,Math.min(64,Math.round(+$('brush-size').value||1))),channels};$('stage').setPointerCapture(e.pointerId);pixelPreview(p);
    });
    $('stage').addEventListener('pointermove',e=>{if(pan){$('viewport').scrollLeft=pan.left-(e.clientX-pan.x);$('viewport').scrollTop=pan.top-(e.clientY-pan.y);return;}if(!state.stroke)return;try{const p=canvasPoint(e);if(state.stroke.native){const last=state.stroke.last,n=Math.max(1,Math.ceil(Math.max(Math.abs(p.x-last.x),Math.abs(p.y-last.y))/(state.data.tileSize/3)));for(let i=1;i<=n;i++)addNativeStroke(recordAt(mainLayout,{x:last.x+(p.x-last.x)*i/n,y:last.y+(p.y-last.y)*i/n},state.data.tileSize));state.stroke.last=p;draw();}else pixelPreview(p);}catch(error){cancelStroke();notice(error.message);}});
    $('stage').addEventListener('pointerup',e=>{if(pan){pan=null;return;}const stroke=state.stroke;if(!stroke)return;state.stroke=null;if(stroke.native){command('flags',{changes:[...stroke.changes.values()]});return;}try{const changes=author.stamp(state.data.pixel,state.tilesetId,state.selection,stroke.shapes||[],stroke.channels,$('all-variants').checked,state.data.tileSize);if(Object.keys(changes).length)command('pixel',{tilesetId:state.tilesetId,changes});else draw();}catch(error){notice(error.message);draw();}});
    function cancelStroke(){state.stroke=null;state.previewFlags.clear();pan=null;draw();}
    $('stage').addEventListener('pointercancel',cancelStroke);
    $('palette').addEventListener('pointerdown',e=>{if(e.button!==0||state.pending)return;const r=$('palette').getBoundingClientRect();paletteStart=recordAt(paletteLayout,{x:e.clientX-r.left,y:e.clientY-r.top},32);selectPalette(paletteStart,paletteStart);$('palette').setPointerCapture(e.pointerId);});
    $('palette').addEventListener('pointermove',e=>{if(!paletteStart)return;const r=$('palette').getBoundingClientRect();selectPalette(paletteStart,recordAt(paletteLayout,{x:e.clientX-r.left,y:e.clientY-r.top},32));});$('palette').addEventListener('pointerup',()=>{paletteStart=null;fit();remember();});$('palette').addEventListener('pointercancel',()=>paletteStart=null);
    function zoom(value){state.zoom=Math.max(.2,Math.min(state.mode==='native'?4:16,value));draw();controls();remember();}
    function fit(){if(state.mode==='native'){zoom(Math.min(1,($('viewport').clientWidth-50)/mainLayout.width));return;}if(!state.selection.length)return;zoom(Math.min(8,($('viewport').clientWidth-60)/(state.selection[0].length*state.data.tileSize),($('viewport').clientHeight-60)/(state.selection.length*state.data.tileSize)));}
    for(const b of document.querySelectorAll('button[data-mode]'))b.onclick=()=>{if(state.pending||state.loading)return;cancelStroke();state.mode=b.dataset.mode;state.zoom=state.mode==='native'?1:4;state.selectedShape=null;document.body.dataset.mode=state.mode;command('mode',{mode:state.mode});render();if(state.mode==='pixel')fit();remember();};
    for(const b of document.querySelectorAll('[data-native-tool]'))b.onclick=()=>{state.nativeTool=b.dataset.nativeTool;controls();draw();remember();};
    for(const b of document.querySelectorAll('[data-tool]'))b.onclick=()=>{cancelStroke();state.tool=b.dataset.tool;controls();remember();};
    for(const b of document.querySelectorAll('[data-channel]'))b.onclick=()=>{cancelStroke();state.channel=b.dataset.channel;state.selectedShape=null;renderInspector();controls();draw();remember();};
    for(const b of document.querySelectorAll('[data-sheet]'))b.onclick=async()=>{if(state.pending||state.loading)return;state.sheet=b.dataset.sheet;await loadMaterials();};
    $('variant').onchange=()=>{state.selection=[[+$('variant').value]];state.selectedShape=null;render();remember();};$('all-variants').onchange=()=>{renderInspector();remember();};$('tileset-search').oninput=()=>{fillTilesets();remember();};
    $('collision-mode').onchange=()=>changeMode($('collision-mode').value);
    $('full-tile').onclick=()=>command('pixel',{tilesetId:state.tilesetId,changes:author.editProfiles(state.data.pixel,state.tilesetId,targets(),p=>p[state.channel]={mode:'shapes',shapes:[{type:'rect',x:0,y:0,width:state.data.tileSize,height:state.data.tileSize}]})});
    $('copy-channel').onclick=()=>command('pixel',{tilesetId:state.tilesetId,changes:author.editProfiles(state.data.pixel,state.tilesetId,targets(),p=>{const rule=p[state.channel];for(const c of Object.keys(author.channelNames))if(c!==state.channel){if(rule)p[c]=structuredClone(rule);else delete p[c];}})});
    $('rebase-profile').onclick=()=>command('rebase',{tilesetId:state.tilesetId});
    $('add-tileset').onclick=()=>command('addTileset');$('refresh-images').onclick=()=>command('refreshImages');
    $('set-name').onchange=()=>updateTileset({name:$('set-name').value});$('set-mode').onchange=()=>updateTileset({mode:+$('set-mode').value});$('set-note').onchange=()=>updateTileset({note:$('set-note').value});
    for(const id of ['set-name','set-note'])$(id).oninput=controls;
    $('export-recovery').onclick=()=>command('export');
    $('save').onpointerdown=e=>e.preventDefault();$('save').onclick=saveFromUi;
    for(const id of ['publish','undo','redo'])$(id).onclick=()=>command(id);$('install-bridge').onclick=()=>command('install');$('revalidate').onclick=()=>command('revalidate');
    $('zoom-in').onclick=()=>zoom(state.zoom*1.25);$('zoom-out').onclick=()=>zoom(state.zoom/1.25);$('fit').onclick=fit;$('one').onclick=()=>zoom(1);
    $('toggle-inspector').onclick=()=>{if(innerWidth<=900)document.body.classList.toggle('inspector-open');else document.body.classList.toggle('inspector-hidden');$('toggle-inspector').setAttribute('aria-expanded',String(getComputedStyle($('inspector')).display!=='none'));};
    document.addEventListener('keydown',e=>{if(imagePicker.isOpen)return;const key=e.key.toLowerCase();if((e.ctrlKey||e.metaKey)&&key==='s'){e.preventDefault();saveFromUi();return;}if(e.target.closest('input,select,textarea'))return;if((e.ctrlKey||e.metaKey)&&['z','y'].includes(key)){e.preventDefault();command(key==='y'||e.shiftKey?'redo':'undo');return;}if(key==='escape'){cancelStroke();return;}if(e.code==='Space'){e.preventDefault();state.space=true;return;}if(e.ctrlKey||e.metaKey||e.altKey)return;if(key==='0'){e.preventDefault();fit();}if(state.mode==='pixel'){const tool=({h:'select',r:'rect',o:'circle',p:'brush'})[key];if(tool){cancelStroke();state.tool=tool;controls();remember();}}});
    document.addEventListener('keyup',e=>{if(e.code==='Space')state.space=false;});window.addEventListener('blur',()=>{state.space=false;cancelStroke();});
    function setSidebar(width){document.documentElement.style.setProperty('--sidebar',Math.round(Math.max(220,Math.min(440,+width)))+'px');}
    let resizing=null;$('sidebar-splitter').onpointerdown=e=>{if(e.button===0){resizing={x:e.clientX,width:document.querySelector('.navigator').clientWidth};$('sidebar-splitter').setPointerCapture(e.pointerId);}};$('sidebar-splitter').onpointermove=e=>{if(resizing)setSidebar(resizing.width+e.clientX-resizing.x);};$('sidebar-splitter').onpointerup=()=>{resizing=null;remember();};$('sidebar-splitter').onkeydown=e=>{if(['ArrowLeft','ArrowRight','Home'].includes(e.key)){e.preventDefault();setSidebar(e.key==='Home'?274:document.querySelector('.navigator').clientWidth+(e.key==='ArrowRight'?16:-16));remember();}};
    window.chrome?.webview?.addEventListener('message',e=>receive(e.data));window.ZiapTilesetEditor={state,receive,exportViewState,draw,fit,chooseTileset};post({type:'ready'});
})();
