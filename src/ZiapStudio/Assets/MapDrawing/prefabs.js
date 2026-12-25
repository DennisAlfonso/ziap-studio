// Scheda «Eventi»: prefabbricati di uso frequente. Il primo è l'Hookshot, il bersaglio del rampino.
(() => {
    'use strict';
    window.ZiapMapPrefabs = {create({post, ready, mapId, mapSize, occupied, toWorld, refresh, remember, requestId, busy}) {
        const $ = id => document.getElementById(id);
        const state = {active: false, items: [], switches: [], range: 8, traversal: false, selected: null, placing: false, drag: null, hover: null, mapId: 0, height: 0};
        const selected = () => state.items.find(i => i.id === state.selected) || null;
        const at = p => state.items.find(i => i.x === p.x && i.y === p.y) || null;
        const inside = p => p.x >= 0 && p.y >= 0 && p.x < mapSize().width && p.y < mapSize().height;
        const send = change => { busy(); post({type: 'prefabEdit', mapId: mapId(), change, requestId: requestId()}); };
        const fields = item => ({id: item.id, name: item.name, x: item.x, y: item.y, z: item.z, switchId: item.switchId});

        let shown = null;
        function render() {
            const item = selected(), usable = ready(); shown = usable;
            $('prefab-hookshot').disabled = !usable; $('prefab-hookshot').classList.toggle('active', state.placing);
            $('prefab-hint').textContent = state.placing ? 'Clicca una casella libera per posarlo. Esc per annullare.' : 'Sulla mappa: clic per scegliere, trascina per spostare.';
            $('prefab-off').hidden = state.traversal || !state.items.length && !state.placing;
            $('prefab-count').textContent = state.items.length || '';
            const list = $('prefab-list'); list.replaceChildren();
            for (const entry of state.items) {
                const button = document.createElement('button'); button.type = 'button'; button.dataset.prefabId = entry.id; button.classList.toggle('active', entry.id === state.selected);
                button.textContent = `${entry.name} · (${entry.x}, ${entry.y})${entry.z ? ' · quota ' + entry.z : ''}${entry.switchId ? ' · int. ' + entry.switchId : ''}`;
                button.onclick = () => { state.placing = false; state.selected = entry.id; render(); refresh(); };
                list.appendChild(button);
            }
            if (!state.items.length) { const empty = document.createElement('p'); empty.className = 'muted'; empty.textContent = 'Nessun Hookshot su questa mappa.'; list.appendChild(empty); }
            $('prefab-form').hidden = !item;
            if (!item) return;
            $('prefab-name').value = item.name; $('prefab-z').value = item.z;
            const select = $('prefab-switch'); select.replaceChildren(new Option('Sempre visibile', ''));
            state.switches.forEach((name, id) => { if (id && (name || id === item.switchId)) select.add(new Option(`Con l’interruttore ${String(id).padStart(4, '0')} ${name}`, id)); });
            select.value = item.switchId || '';
            select.disabled = !item.editable || !usable;
            $('prefab-name').disabled = $('prefab-z').disabled = !usable;
            $('prefab-remove').disabled = !usable || !item.removable;
            $('prefab-note').textContent = !item.editable ? 'Ha più pagine: condizioni ed eliminazione si gestiscono in RPG Maker.' : !item.removable ? 'Ha altri comandi: si elimina da RPG Maker.' : '';
        }

        function change() {
            const item = selected(); if (!item || !ready()) return;
            const name = $('prefab-name').value.trim(), z = Number($('prefab-z').value), switchId = +$('prefab-switch').value || null;
            if (!name || $('prefab-z').value === '' || !Number.isFinite(z) || z < 0) { render(); return; }
            if (name === item.name && z === item.z && switchId === item.switchId) return;
            send({op: 'update', ...fields(item), name, z, switchId});
        }
        function remove() { const item = selected(); if (item?.removable && ready()) send({op: 'remove', id: item.id}); }
        function cancel() { const had = state.placing || state.drag || state.selected; state.placing = false; state.drag = null; if (!had) return false; state.selected = null; render(); refresh(); return true; }

        $('prefab-hookshot').onclick = () => { state.placing = !state.placing; state.selected = null; render(); refresh(); };
        for (const id of ['prefab-name', 'prefab-z', 'prefab-switch']) $(id).onchange = change;
        $('prefab-form').onsubmit = e => { e.preventDefault(); change(); };
        $('prefab-remove').onclick = remove;

        return {
            get active() { return state.active; }, get state() { return state; }, render, cancel, remove,
            // Si ridisegna solo quando cambia la disponibilità, per non riscrivere un campo mentre lo si compila.
            sync() { if (shown !== ready()) render(); },
            setActive(value) {
                if (state.active === value) return;
                state.active = value; state.placing = false; state.drag = null;
                if (value && mapId()) post({type: 'prefabs', mapId: mapId()});
                render(); refresh();
            },
            mapLoaded() { state.items = []; state.selected = null; state.placing = false; state.drag = null; state.mapId = mapId(); if (state.active) post({type: 'prefabs', mapId: mapId()}); render(); },
            receive(data) {
                if (data.mapId !== mapId()) return false;
                state.items = data.items; state.switches = data.switches; state.range = data.range; state.traversal = data.traversal; state.mapId = data.mapId;
                if (data.selected !== null && data.selected !== undefined) { state.selected = data.selected; state.placing = false; }
                if (!selected()) state.selected = null;
                render(); return true;
            },
            pointerDown(p) {
                if (!ready() || !inside(p)) return;
                if (state.placing) {
                    if (occupied(p)) return;
                    send({op: 'add', name: 'Hookshot', x: p.x, y: p.y, z: 0, switchId: null});
                    return;
                }
                const item = at(p); state.selected = item?.id ?? null; state.drag = item ? {id: item.id, x: p.x, y: p.y} : null;
                render(); refresh();
            },
            pointerMove(p) {
                state.hover = p;
                if (state.drag) { state.drag.x = p.x; state.drag.y = p.y; }
                if (state.drag || state.placing) refresh();
            },
            pointerUp() {
                const drag = state.drag; state.drag = null;
                const item = drag && state.items.find(i => i.id === drag.id);
                if (!item) return;
                if ((drag.x !== item.x || drag.y !== item.y) && inside(drag) && !occupied(drag)) send({op: 'update', ...fields(item), x: drag.x, y: drag.y});
                refresh();
            },
            // Segni sulla mappa: i bersagli, la portata di quello scelto o in posa.
            draw(ink) {
                ink.clear();
                if (!state.active || state.mapId !== mapId()) return;
                const {x: cx, y: cy, zoom} = toWorld(), line = 2 / zoom;
                const spot = (x, y) => ({x: (x + .5) * 48 - cx, y: (y + .5) * 48 - cy});
                const mark = (x, y, color) => { const c = spot(x, y); ink.lineStyle(line, color, 1).drawCircle(c.x, c.y, 17).drawCircle(c.x, c.y, 5); };
                const reach = (x, y, color) => { const c = spot(x, y); ink.lineStyle(line, color, .7); ink.beginFill(color, .07); ink.drawCircle(c.x, c.y, state.range * 48); ink.endFill(); };
                for (const item of state.items) mark(item.x, item.y, item.id === state.selected ? 0xffe27a : 0x70f0ff);
                const item = selected();
                if (item) { const where = state.drag?.id === item.id ? state.drag : item; reach(where.x, where.y, 0xffe27a); if (state.drag) mark(where.x, where.y, 0xffe27a); }
                if (state.placing && state.hover && inside(state.hover)) {
                    const free = !occupied(state.hover), color = free ? 0x9dffb0 : 0xff9a9a;
                    mark(state.hover.x, state.hover.y, color); if (free) reach(state.hover.x, state.hover.y, color);
                }
            }
        };
    }};
})();
