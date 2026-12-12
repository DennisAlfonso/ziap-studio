(() => {
    'use strict';
    const iconRoot = new URL('../Icons/Ionicons/', document.currentScript.src);
    const mode = document.body.dataset.editor;
    const specs = mode === 'collisions' ? {
        'draft-undo':['arrow-undo-outline','Annulla (Ctrl+Z)'], 'draft-redo':['arrow-redo-outline','Ripeti (Ctrl+Y)'],
        'draft-save':['save-outline','Salva bozza (Ctrl+S)','Salva bozza'], 'draft-publish':['rocket-outline','Applica le collisioni nel gioco','Applica nel gioco'],
        reload:['refresh-outline','Rileggi la mappa'], fit:['scan-outline','Adatta la mappa alla vista (0)'], one:['contract-outline','Scala reale · 1:1','100%'],
        'zoom-in':['add-outline','Ingrandisci'], 'zoom-out':['remove-outline','Riduci'], 'draft-panel':['options-outline','Proprietà delle collisioni'],
        'reset-layers':['layers-outline','Ripristina la vista Movimento'], 'place-player':['locate-outline','Posiziona il giocatore di prova'],
        'clear-runtime':['return-down-back-outline','Torna alla configurazione del progetto'],
    } : {
        undo:['arrow-undo-outline','Annulla (Ctrl+Z)'], redo:['arrow-redo-outline','Ripeti (Ctrl+Y)'], save:['save-outline','Salva (Ctrl+S)','Salva'],
        discard:['arrow-undo-circle-outline','Ripristina la mappa'], detach:['open-outline','Sgancia da ZIAP Studio'],
        fit:['scan-outline','Adatta la mappa alla vista'], 'center-map':['locate-outline','Centra la mappa'], one:['contract-outline','Scala reale · 1:1'],
        'zoom-in':['add-outline','Ingrandisci'], 'zoom-out':['remove-outline','Riduci'], play:['pause-outline','Pausa animazioni'],
        step:['play-skip-forward-outline','Avanza di un fotogramma'], 'add-light':['add-outline','Aggiungi una luce'],
        'copy-light':['copy-outline','Copia la luce (Ctrl+C)'], 'delete-light':['trash-outline','Elimina l’evento fonte luce (Canc)'],
        capture:['download-outline','Esporta l’anteprima PNG'], 'clear-comparison':['close-outline','Chiudi il confronto'],
        reference:['images-outline','Confronta nel runtime del gioco'], playtest:['play-outline','Avvia il playtest'],
    };
    const tabs = {sources:'layers-outline',editing:'create-outline',state:'options-outline',plugins:'extension-puzzle-outline',
        light:'bulb-outline',tile:'grid-outline',environment:'partly-sunny-outline',project:'folder-outline'};
    const dynamic = {'Applica proprietà':'checkmark-outline','Elimina forma':'trash-outline','Assegna corpo':'body-outline',
        'Usa profilo ereditato':'return-down-back-outline','Confronta questa mappa':'git-compare-outline','Confronta tutte':'git-compare-outline',
        'Conferma riallineamento':'checkmark-circle-outline','Crea copia di recupero':'archive-outline','Importa bozza JSON':'push-outline'};
    const clean = text => String(text || '').replace(/^[↶↷▶Ⅱ＋−]\s*/u,'').trim();
    let toolControl=null;
    function glyph(name) {
        const span=document.createElement('span');span.className='ion-icon';span.setAttribute('aria-hidden','true');
        span.style.setProperty('--ion-icon',`url("${new URL(name+'.svg',iconRoot).href}")`);return span;
    }
    function decorate(button,name,label,shortLabel) {
        const priorTitle=button.getAttribute('title');
        button.dataset.uiIcon=name;button.dataset.uiLabel=label;button.dataset.uiCompact=shortLabel?'false':'true';
        if(priorTitle)button.dataset.uiTooltip=priorTitle;
        button.dataset.uiTooltip ||= label;
        button.removeAttribute('title');button.setAttribute('aria-label',label);
        const text=document.createElement('span');text.className=shortLabel?'ui-command-label':'ui-visually-hidden';text.textContent=shortLabel||label;
        button.replaceChildren(glyph(name),text);button.classList.add('ui-command');button.classList.toggle('ui-icon-button',!shortLabel);
        return button;
    }
    function setButtonLabel(button,label,name) {
        label=clean(label);if(button.dataset.uiLabel===label&&(!name||name===button.dataset.uiIcon)&&button.querySelector('.ion-icon'))return;
        const compact=button.dataset.uiCompact!=='false';button.dataset.uiTooltip=label;
        decorate(button,name||button.dataset.uiIcon,label,compact?null:label);
    }
    function scan() {
        syncTools();
        for(const [id,spec] of Object.entries(specs)) {
            const button=document.getElementById(id);if(!button)continue;
            if(!button.dataset.uiIcon)decorate(button,...spec);
            else if(!button.querySelector('.ion-icon'))setButtonLabel(button,button.textContent);
            if(button.title){button.dataset.uiTooltip=button.title;button.removeAttribute('title');}
        }
        for(const button of document.querySelectorAll('button[data-tab]')) {
            if(!button.dataset.uiIcon){const label=clean(button.textContent);decorate(button,tabs[button.dataset.tab]||'options-outline',label,mode==='collisions'?label:null);}
            button.parentElement.setAttribute('role','tablist');button.id ||= 'ui-tab-'+button.dataset.tab;
            const panel=document.getElementById('tab-'+button.dataset.tab)||document.querySelector(`[data-panel="${button.dataset.tab}"]`);
            if(panel){panel.id ||= 'ui-panel-'+button.dataset.tab;panel.setAttribute('role','tabpanel');panel.setAttribute('aria-labelledby',button.id);button.setAttribute('aria-controls',panel.id);}
            button.setAttribute('role','tab');const selected=button.classList.contains('selected')||button.classList.contains('active');
            button.setAttribute('aria-selected',String(selected));button.tabIndex=selected?0:-1;
        }
        for(const button of document.querySelectorAll('#draft-properties button,#actor-profile button,#recovery-panel button')) {
            const label=clean(button.textContent);if(!button.dataset.uiIcon&&dynamic[label])decorate(button,dynamic[label],label,label);
        }
    }
    function setupTools(){
        const select=document.getElementById('draft-tool');if(!select)return;
        const group=document.createElement('div');group.className='ui-tool-group';group.role='toolbar';group.setAttribute('aria-label','Strumenti di disegno');
        const tools=[['inspect','hand-left-outline','Seleziona e sposta (H)'],['rect','square-outline','Rettangolo (R)'],['circle','ellipse-outline','Cerchio (O)'],['brush','brush-outline','Pennello a pixel (P)']];
        const buttons=[];
        for(const [value,name,label] of tools){
            const button=decorate(document.createElement('button'),name,label);button.dataset.tool=value;
            button.onclick=()=>{select.value=value;select.dispatchEvent(new Event('change',{bubbles:true}));syncTools();};group.append(button);buttons.push(button);
        }
        select.hidden=true;select.tabIndex=-1;select.parentElement.append(group);toolControl={select,buttons};
        select.addEventListener('change',syncTools);
        group.addEventListener('keydown',e=>{
            if(!['ArrowLeft','ArrowRight','Home','End'].includes(e.key))return;
            const current=buttons.indexOf(document.activeElement);if(current<0)return;
            const next=e.key==='Home'?0:e.key==='End'?buttons.length-1:(current+(e.key==='ArrowRight'?1:-1)+buttons.length)%buttons.length;
            e.preventDefault();buttons[next].click();buttons[next].focus();
        });syncTools();
    }
    function syncTools(){if(!toolControl)return;for(const button of toolControl.buttons){const selected=button.dataset.tool===toolControl.select.value;if(button.disabled!==toolControl.select.disabled)button.disabled=toolControl.select.disabled;if(button.getAttribute('aria-pressed')!==String(selected))button.setAttribute('aria-pressed',String(selected));if(button.tabIndex!==(selected?0:-1))button.tabIndex=selected?0:-1;}}
    const nav=document.querySelector('aside.navigator'),inspector=document.querySelector('aside.inspector');
    let panelButtons={};
    function setupPanels(){
        const header=document.querySelector('header'),actions=document.createElement('div');actions.className='ui-header-actions';
        for(const button of [...header.querySelectorAll(':scope > button')])actions.append(button);
        for(const [key,pane,name,label] of [['nav',nav,'map-outline',mode==='collisions'?'Nuove collisioni e mappe':'Mappe e livelli'],['inspector',inspector,'options-outline',mode==='collisions'?'Proprietà, scenario e diagnostica':'Proprietà e stato']]) {
            if(!pane)continue;pane.id ||= 'ui-'+key;
            const button=decorate(document.createElement('button'),name,label);button.id='ui-toggle-'+key;button.setAttribute('aria-controls',pane.id);
            button.onclick=()=>{
                const open=getComputedStyle(pane).display==='none';document.body.dataset[key==='nav'?'uiNav':'uiInspector']=open?'open':'closed';
                document.body.dataset.uiLastPanel=key;delete document.body.dataset.uiCompactPane;
                if(open&&innerWidth<960)document.body.dataset[key==='nav'?'uiInspector':'uiNav']='closed';
                try{localStorage.setItem('ziap-editor-panels',JSON.stringify({nav:document.body.dataset.uiNav,inspector:document.body.dataset.uiInspector,last:document.body.dataset.uiLastPanel}));}catch{}
                syncPanels();dispatchEvent(new Event('resize'));
            };
            actions.append(button);panelButtons[key]={button,pane,label};
        }
        header.append(actions);
        try{const saved=JSON.parse(localStorage.getItem('ziap-editor-panels')||'null');if(saved){document.body.dataset.uiNav=saved.nav||'auto';document.body.dataset.uiInspector=saved.inspector||'auto';document.body.dataset.uiLastPanel=saved.last||'inspector';}}catch{}
        addEventListener('resize',syncPanels);syncPanels();
    }
    function syncPanels(){
        delete document.body.dataset.uiCompactPane;
        if(innerWidth<960&&nav&&inspector&&getComputedStyle(nav).display!=='none'&&getComputedStyle(inspector).display!=='none')document.body.dataset.uiCompactPane=document.body.dataset.uiLastPanel==='nav'?'nav':'inspector';
        for(const {button,pane,label} of Object.values(panelButtons)){
        const open=getComputedStyle(pane).display!=='none';button.setAttribute('aria-expanded',String(open));button.classList.toggle('ui-panel-open',open);
        button.dataset.uiTooltip=(open?'Nascondi ':'Mostra ')+label.toLocaleLowerCase('it');
    }}
    function setupTooltip(){
        const tip=document.createElement('div');tip.id='ui-command-tooltip';tip.role='tooltip';tip.hidden=true;document.body.append(tip);let owner=null;
        function show(button){if(!button?.dataset.uiTooltip)return;owner=button;tip.textContent=button.dataset.uiTooltip;tip.hidden=false;
            const r=button.getBoundingClientRect();tip.style.left=Math.max(8,Math.min(innerWidth-tip.offsetWidth-8,r.left+(r.width-tip.offsetWidth)/2))+'px';
            tip.style.top=(r.bottom+tip.offsetHeight+12<innerHeight?r.bottom+8:Math.max(8,r.top-tip.offsetHeight-8))+'px';button.setAttribute('aria-describedby',tip.id);
        }
        function hide(){owner?.removeAttribute('aria-describedby');owner=null;tip.hidden=true;}
        document.addEventListener('pointerover',e=>show(e.target.closest?.('[data-ui-tooltip]')));
        document.addEventListener('pointerout',e=>{if(owner&&e.target.closest?.('[data-ui-tooltip]')===owner&&!owner.contains(e.relatedTarget)&&!owner.matches(':focus-visible'))hide();});
        document.addEventListener('focusin',e=>show(e.target.closest?.('[data-ui-tooltip]')));document.addEventListener('focusout',e=>{if(owner&&!owner.contains(e.relatedTarget))hide();});
        document.addEventListener('keydown',e=>{if(e.key==='Escape')hide();});addEventListener('blur',hide);addEventListener('resize',()=>{if(owner===document.activeElement)show(owner);else hide();});
    }
    document.body.classList.add('ui-editor');setupPanels();setupTools();scan();setupTooltip();
    let queued=false;new MutationObserver(records=>{
        if(!records.some(r=>r.type==='childList'?(r.target.closest?.('button[data-ui-icon]')||[...r.addedNodes].some(n=>n.matches?.('button')||n.querySelector?.('button'))):r.attributeName==='title'||r.target.matches?.('button[data-tab],#draft-tool')))return;
        if(queued)return;queued=true;queueMicrotask(()=>{queued=false;scan();});
    }).observe(document.body,{subtree:true,childList:true,attributes:true,attributeFilter:['title','class','disabled']});
    document.addEventListener('keydown',e=>{
        if(e.key==='Escape')queueMicrotask(syncTools);
        const button=e.target.closest?.('button[data-tab]');if(!button||!['ArrowLeft','ArrowRight','Home','End'].includes(e.key))return;
        const all=[...button.parentElement.querySelectorAll('button[data-tab]')],index=all.indexOf(button);
        const next=e.key==='Home'?0:e.key==='End'?all.length-1:(index+(e.key==='ArrowRight'?1:-1)+all.length)%all.length;
        e.preventDefault();all[next].click();all[next].focus();
    });
    document.addEventListener('click',e=>{
        if(e.target.closest?.('#draft-panel')&&inspector&&getComputedStyle(inspector).display==='none'){
            document.body.dataset.uiInspector='open';if(innerWidth<960)document.body.dataset.uiNav='closed';syncPanels();
        }
    });
    window.ZiapEditorUi={glyph,decorate,setButtonLabel,scan,syncPanels,syncTools};
})();
