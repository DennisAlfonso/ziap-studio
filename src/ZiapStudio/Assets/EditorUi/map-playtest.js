(() => {
    'use strict';
    window.ZiapMapPlaytest = { create({post, context, point, viewport, notice}) {
        const dialog = document.createElement('dialog'); dialog.id = 'map-playtest-dialog';
        dialog.setAttribute('aria-labelledby','map-playtest-title');
        dialog.innerHTML = `<form id="map-playtest-form"><div class="mpt-heading"><div><small>PLAYTEST · RPG MAKER MZ</small><h2 id="map-playtest-title">Prova da qui</h2></div><button type="button" data-action="close" aria-label="Chiudi">×</button></div>
            <p class="mpt-description">Avvia il gioco completo sulla mappa corrente. Include la bozza dell’editor aperto; per gli altri editor usa i dati pubblicati.</p>
            <p id="mpt-map" class="mpt-map"></p><fieldset><legend>Punto di partenza</legend><div class="mpt-position"><label>X<input id="mpt-x" type="number" min="0" step="1" required></label><label>Y<input id="mpt-y" type="number" min="0" step="1" required></label><label>Direzione<select id="mpt-direction"><option value="2">↓ Giù</option><option value="4">← Sinistra</option><option value="6">→ Destra</option><option value="8">↑ Su</option></select></label><button type="button" data-action="pick">Scegli sulla mappa</button></div><label>Personaggio<select id="mpt-actor" required></select></label><p class="mpt-hint">Coordinate delle caselle da 0. Il personaggio usa livello, abilità ed equipaggiamento iniziali del database.</p></fieldset>
            <fieldset><legend>Switch e variabili</legend><div class="mpt-preset"><select id="mpt-preset" aria-label="Preset"><option value="">Personalizzato</option></select><button type="button" data-action="new">Nuovo / azzera</button></div><div class="mpt-preset"><input id="mpt-name" maxlength="100" placeholder="Nome del preset" aria-label="Nome del preset"><button type="button" data-action="save">Salva preset</button><button type="button" data-action="delete">Elimina</button></div>
            <div class="mpt-columns"><section><h3>Switch</h3><div id="mpt-switches"></div><button type="button" data-action="switch">＋ Switch</button></section><section><h3>Variabili</h3><div id="mpt-variables"></div><button type="button" data-action="variable">＋ Variabile</button></section></div><p class="mpt-hint">Solo i valori elencati vengono applicati prima degli eventi. Gli eventi del gioco possono poi modificarli. I preset sono condivisi fra i tre editor.</p></fieldset>
            <p id="mpt-error" role="alert" hidden></p><p id="mpt-status" role="status"></p><div class="mpt-actions"><button type="button" data-action="reload">Ricarica preset</button><span></span><button type="button" data-action="close">Annulla</button><button id="mpt-launch" type="submit" class="primary">▶ Avvia prova</button></div></form>`;
        document.body.appendChild(dialog);
        const $ = id => dialog.querySelector('#mpt-' + id), form = dialog.querySelector('form');
        const tuner = document.createElement('label'); tuner.className = 'mpt-tuner';
        tuner.innerHTML = '<input id="mpt-tuner" type="checkbox"> Concedi l’Accordatore Psichico solo per questa prova';
        tuner.title = 'Senza, i terminali Risonanza Psichica restano chiusi come per un giocatore che non lo ha';
        dialog.querySelector('#mpt-error').before(tuner);
        const button = document.createElement('button'); button.id = 'map-playtest'; button.type = 'button'; button.textContent = '▶ Prova da qui';
        button.title = 'Scegli posizione, personaggio e stato iniziale per provare la mappa nel gioco';
        (document.querySelector('header .document-actions') || document.querySelector('header')).appendChild(button);
        let catalog = null, scene = null, values = {switches:{},variables:{}}, busy = false, picking = false, chosen = null, carried = false;
        const error = text => { $('error').hidden = !text; $('error').textContent = text || ''; };
        function lock(value) { busy = value; for (const control of form.elements) control.disabled = value; if (!value) dialog.querySelector('[data-action="delete"]').disabled = !$('preset').value; }
        function send(action, extra = {}) { if (busy) return; error(''); lock(true); post({type:'mapPlaytest',action,...extra}); }
        function option(select, value, text) { const opt = document.createElement('option'); opt.value = value; opt.textContent = text; select.appendChild(opt); }
        function rows(kind) {
            const box = $(kind); box.replaceChildren();
            const names = catalog[kind === 'switches' ? 'switchNames' : 'variableNames'];
            for (const [id,value] of Object.entries(values[kind])) {
                const row = document.createElement('div'); row.className = 'mpt-row';
                const label = document.createElement('span'); label.textContent = `${String(id).padStart(4,'0')} · ${names[id] || '(senza nome)'}`; label.title = label.textContent;
                const input = document.createElement(kind === 'switches' ? 'select' : 'input'); input.setAttribute('aria-label',`${kind === 'switches' ? 'Switch' : 'Variabile'} ${id}`);
                if (kind === 'switches') { option(input,'true','ON'); option(input,'false','OFF'); input.value = String(value); }
                else { input.type = 'number'; input.step = '1'; input.required = true; input.value = value; }
                input.oninput = () => { values[kind][id] = kind === 'switches' ? input.value === 'true' : input.value === '' ? null : +input.value; };
                const remove = document.createElement('button'); remove.type = 'button'; remove.textContent = '×'; remove.setAttribute('aria-label',`Rimuovi ${id}`); remove.onclick = () => { delete values[kind][id]; rows(kind); };
                row.append(label,input,remove); box.appendChild(row);
            }
            const add = document.createElement('select'); add.className = 'mpt-add'; add.setAttribute('aria-label',kind === 'switches' ? 'Aggiungi switch' : 'Aggiungi variabile');
            option(add,'','Scegli ID…'); names.forEach((name,id) => { if (id > 0 && !Object.hasOwn(values[kind],id)) option(add,String(id),`${String(id).padStart(4,'0')} · ${name || '(senza nome)'}`); });
            add.onchange = () => { if (!add.value) return; values[kind][add.value] = kind === 'switches' ? true : 0; rows(kind); };
            box.appendChild(add);
        }
        function fillCatalog(selected = $('preset').value) {
            $('actor').replaceChildren(); for (const actor of catalog.actors) option($('actor'),String(actor.id),`${String(actor.id).padStart(3,'0')} · ${actor.name}`);
            const actor = chosen?.actorId || scene.actorId || catalog.defaultActorId; $('actor').value = String(actor);
            $('preset').replaceChildren(); option($('preset'),'','Personalizzato');
            for (const preset of catalog.presets) option($('preset'),preset.id,preset.name);
            $('preset').value = selected;
            rows('switches'); rows('variables'); lock(false);
        }
        function open() {
            const current = context(); if (!current || current.busy) { notice('Attendi il completamento delle modifiche e carica una mappa.'); return; }
            scene = {...current}; chosen = null; carried = false; catalog = null; values = {switches:structuredClone(scene.switches || {}),variables:structuredClone(scene.variables || {})};
            $('map').textContent = `Mappa #${scene.mapId} · ${scene.width} × ${scene.height}`;
            for (const key of ['x','y']) { $(key).max = String(scene[key === 'x' ? 'width' : 'height'] - 1); $(key).value = String(Math.max(0,Math.min(+$(key).max,Math.floor(scene[key] ?? scene[key === 'x' ? 'width' : 'height']/2)))); }
            $('direction').value = String(scene.direction || 2); $('name').value = ''; $('status').textContent = ''; $('switches').replaceChildren(); $('variables').replaceChildren();
            error(''); dialog.showModal(); send('load');
        }
        function request() { return {psychic:dialog.querySelector("#mpt-tuner")?.checked?{grant:true}:undefined,mapId:scene.mapId,x:+$('x').value,y:+$('y').value,direction:+$('direction').value,actorId:+$('actor').value,switches:values.switches,variables:values.variables,snapshot:scene.snapshot?.()}; }
        function pick() { if (busy) return; picking = true; chosen = request(); dialog.close(); button.classList.add('mpt-picking'); viewport.style.cursor = 'crosshair'; notice('Prova da qui: clicca una casella di partenza. Esc annulla la scelta.'); }
        function finishPick() { picking = false; button.classList.remove('mpt-picking'); viewport.style.cursor = ''; notice(''); dialog.showModal(); $('x').focus(); }
        viewport.addEventListener('pointerdown', e => {
            if (!picking || e.button !== 0) return;
            e.preventDefault(); e.stopImmediatePropagation(); const p = point(e);
            if (!p || p.x < 0 || p.y < 0 || p.x >= scene.width || p.y >= scene.height) return;
            $('x').value = String(Math.floor(p.x)); $('y').value = String(Math.floor(p.y)); finishPick();
        },true);
        window.addEventListener('keydown', e => {
            if (picking && e.key === 'Escape') { e.preventDefault(); e.stopImmediatePropagation(); finishPick(); }
            else if (dialog.open) e.stopImmediatePropagation();
        },true);
        button.onclick = () => { if (picking) finishPick(); else open(); };
        dialog.addEventListener('cancel',e => { if (busy) e.preventDefault(); });
        form.onsubmit = e => {
            e.preventDefault(); if (!catalog || busy || !form.reportValidity()) return;
            const current = context(); if (!current || current.busy || current.mapId !== scene.mapId) { error('La mappa è cambiata o è occupata. Riapri Prova da qui.'); return; }
            send('launch',request());
        };
        $('preset').onchange = () => {
            const p = catalog.presets.find(p => p.id === $('preset').value); if (!p) { $('name').value=''; lock(false); error(''); return; }
            values = {switches:structuredClone(p.switches),variables:structuredClone(p.variables)}; $('name').value = p.name;
            rows('switches'); rows('variables'); lock(false); error('');
        };
        dialog.addEventListener('click',e => {
            const action = e.target.closest('[data-action]')?.dataset.action; if (!action || busy) return;
            if (action === 'close') dialog.close();
            if (action === 'reload') { chosen = catalog ? request() : null; carried = true; send('load'); }
            if (action === 'pick') pick();
            if (action === 'new') { $('preset').value = ''; $('name').value = ''; values = {switches:{},variables:{}}; rows('switches'); rows('variables'); lock(false); error(''); }
            if (action === 'save') { if (!$('name').value.trim()) { error('Assegna un nome al preset.'); $('name').focus(); return; } chosen = request(); send('save',{hash:catalog.hash,id:$('preset').value || null,name:$('name').value,...values}); }
            if (action === 'delete') { const id = $('preset').value; if (!id) return; if (dialog.dataset.confirmDelete !== id) { dialog.dataset.confirmDelete = id; error('Premi nuovamente Elimina per confermare la rimozione del preset selezionato.'); return; } chosen = request(); send('delete',{hash:catalog.hash,id}); }
            if (action === 'switch' || action === 'variable') $(action === 'switch' ? 'switches' : 'variables').querySelector('.mpt-add')?.focus();
        });
        return { get dialogOpen() { return dialog.open || picking; }, receive(message) {
            if (message.type !== 'mapPlaytest') return false;
            lock(false);
            if (message.error) { error(message.error); if (!catalog) { lock(true); busy=false; dialog.querySelectorAll('[data-action="close"],[data-action="reload"]').forEach(b=>b.disabled=false); } return true; }
            if (message.catalog) {
                catalog = message.catalog;
                if (!carried && message.action === 'load' && catalog.last) {
                    chosen = catalog.last; values = {switches:structuredClone(chosen.switches || {}),variables:structuredClone(chosen.variables || {})};
                    if (chosen.mapId === scene.mapId) { $('x').value = String(Math.min(scene.width-1,chosen.x)); $('y').value = String(Math.min(scene.height-1,chosen.y)); $('direction').value = String(chosen.direction); }
                }
                const selected = message.action === 'save' ? catalog.presets.find(p => p.name === $('name').value.trim())?.id : $('preset').value;
                fillCatalog(selected || ''); $('status').textContent = message.action === 'save' ? 'Preset salvato nel progetto.' : message.action === 'delete' ? 'Preset eliminato.' : '';
                delete dialog.dataset.confirmDelete;
            }
            if (message.folder) { dialog.close(); notice('Prova avviata. Sessione temporanea: ' + message.folder); }
            return true;
        }};
    }};
})();
