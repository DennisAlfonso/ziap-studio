(() => {
    "use strict";
    window.ZiapLightingTiles = { create({state,runtime,post,notice,tab,remember,cancelPlacement}) {
        const $=id=>document.getElementById(id),clone=value=>structuredClone(value),engine=runtime.tiles;
        let rules=[],selectedKey=null,picked=null,tool='inspect',active=false,request=0,previewKey=null,lastMap=0,newCell=null;
        const gestures=new Map();
        const selected=()=>rules.find(r=>r.key===selectedKey)||inherited().find(r=>r.key===selectedKey)||null;
        const title=args=>`${args.tileType==='terrain'?'Terrain '+args.id:'Regione '+(state.regionLabel?.(args.id)||args.id)} · ${{light:'Luce fissa',fire:'Fuoco',glow:'Pulsazione'}[args.lightType]||args.lightType}`;
        const settings=args=>({tileType:args.tileType,lightType:args.lightType,id:+args.id,enabled:args.enabled==='true',color:args.color,radius:+args.radius});
        function inherited(){
            if(!runtime.state.sprites)return[];
            const known=new Set(rules.filter(r=>!r.legacy).map(r=>engine.identity(r.arguments)));
            return $gameVariables.GetTileArray().flatMap(row=>{const p=row.split(';'),type=+p[0];if(type<3||type>8||known.has(p.slice(0,2).join(';')))return[];
                return[{key:'runtime:'+p.slice(0,2).join(';'),inherited:true,arguments:{tileType:type%2===0?'region':'terrain',lightType:type<5?'light':type<7?'fire':'glow',id:p[1],enabled:p[2]==='1'?'true':'false',color:p[3],radius:p[4],brightness:p[5]||'0'}}];});
        }
        function ids(select,type,current){
            const counts=new Map();for(let y=0;y<$gameMap.height();y++)for(let x=0;x<$gameMap.width();x++){const n=type==='region'?$gameMap.regionId(x,y):$gameMap.terrainTag(x,y);if(n)counts.set(n,(counts.get(n)||0)+1);}
            select.replaceChildren();for(let id=1;id<=(type==='terrain'?7:255);id++)select.add(new Option(`${type==='region'?(state.regionLabel?.(id)||id):id}${counts.has(id)?` · ${counts.get(id)} caselle`:''}`,String(id)));select.value=String(current||1);
        }
        function status(rule){
            if(rule.legacy)return'Comando MV inattivo';
            const entry=engine.active(rule.arguments);
            if(!entry||entry[2]!=='1')return'Non attiva nello stato corrente';
            if(rule.arguments.enabled!=='true'||entry[3].toLowerCase()!==(rule.arguments.color||'').toLowerCase()||+entry[4]!==+rule.arguments.radius)return'Attiva · valori dello stato diversi dal comando';
            return previewKey===rule.key?'Forzata in anteprima':rule.inherited?'Ereditata dallo stato':engine.executed(rule.key)?'Attiva':'Attiva nello stato · esecuzione non ricostruita';
        }
        function list(){
            const root=$('tile-rule-list');root.replaceChildren();if(!runtime.state.sprites)return;
            for(const rule of [...rules,...inherited()]){
                const b=document.createElement('button');b.className='tile-rule'+(rule.key===selectedKey?' selected':'');
                const strong=document.createElement('strong');strong.textContent=title(rule.arguments);
                const small=document.createElement('small');small.textContent=`${engine.cells(rule.arguments).length} caselle · ${status(rule)}`;
                b.append(strong,small);b.onclick=()=>select(rule.key);root.append(b);
            }
            if(!root.children.length){const p=document.createElement('p');p.className='muted small';p.textContent='Nessuna regola. Crea una luce tile e dipingi una Regione oppure usa un Terrain Tag già presente.';root.append(p);}
            $('tile-total').textContent=`${rules.length} regole locali · ${engine.count()} sorgenti tile nello stato corrente`;
        }
        function fill(){
            const rule=selected(),args=rule?.arguments;
            $('tile-properties').hidden=!rule;$('tile-fields').disabled=!rule||!!rule.inherited||!!rule.legacy||state.loading;
            $('tile-preview').disabled=!rule||!!rule.legacy||!!rule.inherited||state.loading;$('tile-preview-clear').hidden=!previewKey;
            $('tile-remove').disabled=!rule?.managed||state.loading;$('tile-migrate').hidden=!rule?.legacy;
            $('tile-local-copy').hidden=!rule?.inherited;
            if(!rule)return;
            $('tile-origin').textContent=rule.inherited?'Da stato di partita: crea una regola locale per salvarne una configurazione nella mappa.':`Evento ${rule.eventId} · ${rule.eventName} · pagina ${rule.pageIndex+1} · comando ${rule.commandIndex+1}${rule.managed?' · gestito da ZIAP':''}`;
            $('tile-status').textContent=status(rule);
            $('tile-enabled').checked=args.enabled==='true';$('tile-type').value=args.tileType;$('tile-light-type').value=args.lightType;
            ids($('tile-id'),args.tileType,+args.id);
            $('tile-color-hex').value=args.color;const hex=args.color||'#ffffff';$('tile-color').value=/^#[a-f0-9]{6}$/i.test(hex)?hex:/^#[a-f0-9]{3}$/i.test(hex)?'#'+[...hex.slice(1)].map(c=>c+c).join(''):'#ffffff';
            $('tile-radius').value=+args.radius||0;$('tile-radius-range').max=String(Math.max(600,+args.radius||0));$('tile-radius-range').value=+args.radius||0;
            const brightness=args.brightness||'0',effective=engine.brightness(args);
            $('tile-brightness').textContent=+brightness&&effective===0?`Nucleo configurato: ${brightness}. Il plugin installato non applica questo parametro numerico alle luci tile; le sorgenti generate usano B0.`:effective!==null?`Nucleo delle sorgenti generate: B${Math.round(effective*100)} · configurato: ${brightness}`:`Nucleo configurato: ${brightness}. Il parametro numerico non è applicato dal plugin 4.6; nessuna sorgente corrispondente nello stato corrente.`;
            const region=args.tileType==='region'&&!rule.legacy&&!rule.inherited;
            $('tile-brush').disabled=!region||state.loading;$('tile-erase').disabled=!region||state.loading;
            $('tile-brush-note').textContent=region?'Il pennello modifica le Regioni della mappa. Le Regioni già assegnate restano protette salvo tua scelta.':'I Terrain Tag provengono dal tileset e agiscono automaticamente su tutte le caselle corrispondenti.';
        }
        function select(key){selectedKey=key;const rule=selected();engine.select($('tile-highlight').checked?rule?.arguments:null);list();fill();updateTool();remember();}
        function updateTool(){
            if(!runtime.state.sprites)return;
            const rule=selected(),region=rule?.arguments.tileType==='region'&&!rule.legacy&&!rule.inherited;if(tool!=='inspect'&&!region)tool='inspect';
            engine.tool(active?{mode:tool,regionId:+rule?.arguments.id||1,replace:$('tile-replace').checked}:null);
            $('tile-inspect').classList.toggle('active',tool==='inspect');$('tile-brush').classList.toggle('active',tool==='paint');$('tile-erase').classList.toggle('active',tool==='erase');
        }
        function block(){state.loading=true;$('tile-fields').disabled=true;$('light-fields').disabled=true;}
        function create(args,cell=null){block();post({type:'addTileRule',settings:settings(args),cell});}
        function edit(field){
            const rule=selected();if(!rule||rule.inherited||rule.legacy||state.loading)return;
            let id=+$('tile-id').value;if(field==='tile-type'){id=1;ids($('tile-id'),$('tile-type').value,id);}
            const args={...rule.arguments,tileType:$('tile-type').value,lightType:$('tile-light-type').value,id:String(id),enabled:$('tile-enabled').checked?'true':'false',color:$('tile-color-hex').value,radius:$('tile-radius').value};
            if(!/^#(?:[a-f0-9]{3}){1,2}$/i.test(args.color)||!Number.isInteger(+args.radius)||+args.radius<0||+args.radius>999999)return;
            engine.edit(rule.key,args,true);previewKey=engine.forcedKey();rule.arguments=clone(args);
            const [ei,pi,ci]=rule.key.split(':').map(Number);state.map.events[ei].pages[pi].list[ci].parameters[3]=clone(args);
            const command=state.commands.find(c=>c.key===rule.key);if(command)command.arguments=clone(args);
            if(!gestures.has(field))gestures.set(field,crypto.randomUUID());
            post({type:'setTileRule',key:rule.key,settings:settings(args),gesture:gestures.get(field),requestId:++request});
            engine.select($('tile-highlight').checked?args:null);list();$('tile-status').textContent=status(rule);updateTool();remember();
        }
        for(const id of ['tile-enabled','tile-type','tile-id','tile-light-type','tile-radius','tile-color-hex']){
            $(id).onchange=()=>{edit(id);gestures.delete(id);};
            if(id==='tile-radius')$(id).oninput=()=>{$('tile-radius-range').max=String(Math.max(600,+$(id).value||0));$('tile-radius-range').value=$(id).value;edit(id);};
        }
        $('tile-color').oninput=()=>{$('tile-color-hex').value=$('tile-color').value;edit('tile-color');};$('tile-color').onchange=()=>gestures.delete('tile-color');
        $('tile-radius-range').oninput=()=>{$('tile-radius').value=$('tile-radius-range').value;edit('tile-radius');};$('tile-radius-range').onchange=()=>gestures.delete('tile-radius');
        $('tile-preview').onclick=()=>{const rule=selected();if(rule){previewKey=rule.key;engine.preview(rule.key);list();fill();}};
        $('tile-preview-clear').onclick=()=>{previewKey=null;engine.preview(null);list();fill();};
        $('tile-highlight').onchange=()=>engine.select($('tile-highlight').checked?selected()?.arguments:null);
        $('tile-inspect').onclick=()=>{tool='inspect';updateTool();};$('tile-brush').onclick=()=>{tool='paint';updateTool();};$('tile-erase').onclick=()=>{tool='erase';updateTool();};$('tile-replace').onchange=updateTool;
        $('tile-remove').onclick=()=>{const rule=selected();if(rule?.managed){block();post({type:'removeTileRule',key:rule.key});}};
        $('tile-migrate').onclick=()=>{const rule=selected();if(rule?.legacy){block();post({type:'migrateTileRule',key:rule.key});}};
        $('tile-local-copy').onclick=()=>{const rule=selected();if(rule)create(rule.arguments);};
        function openNew(type='region',id=null,applyCell=false){
            if(!state.map||state.loading)return;
            newCell=applyCell&&picked?.region===0&&type==='region'?{x:picked.x,y:picked.y}:null;
            $('tile-new-hint').textContent=newCell?`La casella ${newCell.x}, ${newCell.y} riceverà automaticamente la nuova Regione.`:'Dopo la creazione puoi usare il pennello sulla mappa. I Terrain Tag già presenti si applicano automaticamente.';
            $('tile-new-type').value=type;ids($('tile-new-id'),type,id||picked?.[type==='region'?'region':'terrain']||1);
            if(type==='region'&&!id&&!picked?.region){const used=new Set();for(let y=0;y<$gameMap.height();y++)for(let x=0;x<$gameMap.width();x++)used.add($gameMap.regionId(x,y));for(const r of rules)if(r.arguments.tileType==='region')used.add(+r.arguments.id);const available=Array.from({length:255},(_,i)=>i+1).find(n=>!used.has(n)&&(state.regionAvailable?.(n)??true));$('tile-new-id').value=String(available||1);if(!available)$('tile-new-hint').textContent='Non ci sono ID senza usi rilevati. Verifica la palette Regioni e scegli esplicitamente un ID prima di creare la luce.';}
            $('tile-new-dialog').showModal();
        }
        $('tile-new').onclick=()=>openNew();$('tile-new-type').onchange=()=>{if($('tile-new-type').value!=='region')newCell=null;ids($('tile-new-id'),$('tile-new-type').value,1);$('tile-new-hint').textContent=newCell?`La casella ${newCell.x}, ${newCell.y} riceverà automaticamente la nuova Regione.`:'I Terrain Tag si applicano alle caselle già contrassegnate nel tileset; le Regioni si possono dipingere sulla mappa.';};
        $('tile-new-cancel').onclick=()=>$('tile-new-dialog').close();$('tile-new-confirm').onclick=()=>{
            const args={tileType:$('tile-new-type').value,lightType:$('tile-new-light').value,id:$('tile-new-id').value,enabled:'true',color:$('tile-new-color').value,radius:$('tile-new-radius').value};
            if(!Number.isInteger(+args.radius)||+args.radius<0||+args.radius>999999)return;
            const cell=args.tileType==='region'?newCell:null;$('tile-new-dialog').close();create(args,cell);
        };
        $('tile-from-region').onclick=()=>openNew('region',picked?.region||null,true);$('tile-from-terrain').onclick=()=>{if(picked?.terrain)openNew('terrain',picked.terrain);};
        function showPick(value){picked=value;state.tilePicked=value;
            $('tile-cell').textContent=value?`Casella ${value.x}, ${value.y} · Regione ${state.regionLabel?.(value.region)||value.region} · Terrain ${value.terrain}\n${value.lights.length} sorgenti tile attive · Tile nei layer: ${value.tiles.join(', ')}`:'Clicca una casella della mappa per leggere Regione, Terrain Tag e luci applicate.';
            $('tile-from-terrain').disabled=!value?.terrain;
            $('tile-from-terrain').title=value?.terrain?'Crea una regola per tutte le caselle con questo Terrain Tag':'Questo tile non ha un Terrain Tag. Usa una Regione per illuminarlo in questa mappa.';
            if(value){const match=rules.find(r=>!r.legacy&&+r.arguments.id===value[r.arguments.tileType==='region'?'region':'terrain']);if(match)select(match.key);}
            runtime.tick(false);remember();
        }
        function refreshPick(){
            if(picked&&$gameMap.isValid(picked.x,picked.y))picked=engine.inspect(picked.x,picked.y);else picked=null;
            state.tilePicked=picked;
            $('tile-cell').textContent=picked?`Casella ${picked.x}, ${picked.y} · Regione ${state.regionLabel?.(picked.region)||picked.region} · Terrain ${picked.terrain}\n${picked.lights.length} sorgenti tile attive · Tile nei layer: ${picked.tiles.join(', ')}`:'Clicca una casella della mappa per leggere Regione, Terrain Tag e luci applicate.';
            $('tile-from-terrain').disabled=!picked?.terrain;
        }
        engine.onPick=showPick;
        engine.onPaint=(cells,mode)=>{if(state.loading)return;block();post({type:'paintRegions',regionId:mode.mode==='erase'?0:mode.regionId,cells,replace:mode.replace,eraseOnly:mode.mode==='erase'?mode.regionId:null});};
        return{
            useRegion(id){if(state.loading||!runtime.state.sprites){notice('Attendi il caricamento della mappa.');return;}const rule=rules.find(r=>!r.legacy&&r.arguments.tileType==='region'&&+r.arguments.id===id);if(rule)select(rule.key);else openNew('region',id);},
            refreshRegionLabels(){if(!runtime.state.sprites)return;list();const rule=selected();if(rule)ids($('tile-id'),rule.arguments.tileType,+rule.arguments.id);refreshPick();},
            active(value){active=value;if(value)cancelPlacement(false);updateTool();},
            changes(next){const result=[];for(const old of rules){const n=next.find(r=>r.key===old.key);if(!old.legacy&&(!n||JSON.stringify(old.arguments)!==JSON.stringify(n.arguments)))result.push({key:old.key,before:old.arguments,after:n?.arguments||null});else if(old.legacy&&n&&!n.legacy)result.push({key:n.key,before:null,after:n.arguments});}for(const n of next)if(!n.legacy&&!rules.some(r=>r.key===n.key))result.push({key:n.key,before:null,after:n.arguments});return result;},
            onMap(next){if(lastMap!==state.mapId){picked=null;state.tilePicked=null;selectedKey=null;previewKey=null;tool='inspect';}lastMap=state.mapId;rules=clone(next);if(!rules.some(r=>r.key===selectedKey)&&!inherited().some(r=>r.key===selectedKey))selectedKey=rules[0]?.key||inherited()[0]?.key||null;if(previewKey&&rules.some(r=>r.key===previewKey&&!r.legacy))engine.preview(previewKey);refreshPick();list();fill();if(selected())engine.select($('tile-highlight').checked?selected().arguments:null);updateTool();},
            receive(message){if(message.type==='tileSelected'){selectedKey=message.key;previewKey=null;tab('tile');select(selectedKey);return true;}if(message.type==='tileAck'){if(message.requestId===request)rules=clone(message.tileRules);return true;}return false;},
            refresh(){if(active&&!state.loading&&runtime.state.sprites){$('tile-total').textContent=`${rules.length} regole locali · ${engine.count()} sorgenti tile nello stato corrente`;if(selected())$('tile-status').textContent=status(selected());}},
            export(){return{selectedKey,picked,tool,previewKey,highlight:$('tile-highlight').checked,replace:$('tile-replace').checked};},
            restore(view){if(!view)return;selectedKey=view.selectedKey;picked=view.picked;state.tilePicked=picked;tool=view.tool||'inspect';previewKey=view.previewKey||null;engine.adoptForced(previewKey);$('tile-highlight').checked=view.highlight!==false;$('tile-replace').checked=!!view.replace;list();fill();updateTool();if(selected())engine.select($('tile-highlight').checked?selected().arguments:null);if(picked)$('tile-cell').textContent=`Casella ${picked.x}, ${picked.y} · Regione ${state.regionLabel?.(picked.region)||picked.region} · Terrain ${picked.terrain}`;},
            select,
            cancelTool(){tool='inspect';updateTool();},
            deleteSelected(){const rule=selected();if(rule?.managed&&!state.loading){block();post({type:'removeTileRule',key:rule.key});}},
            sceneChanged(){previewKey=null;engine.adoptForced(null);refreshPick();if(!selected())selectedKey=rules[0]?.key||inherited()[0]?.key||null;list();fill();if(selected())engine.select($('tile-highlight').checked?selected().arguments:null);updateTool();},
        };
    }};
})();
