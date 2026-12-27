// Scheda «Eventi»: prefabbricati di uso frequente. Il primo è l'Hookshot, il bersaglio del rampino.
(() => {
    'use strict';
    window.ZiapMapPrefabs = {create({post, ready, mapId, mapSize, occupied, toWorld, refresh, remember, requestId, busy, imageOf, thumbnail, focus, animating}) {
        const $ = id => document.getElementById(id);
        const state = {active: false, items: [], psychic: null, choice: '', linking: false, filter: '', switches: [], range: 8, traversal: false, selected: null, placing: false, drag: null, hover: null, mapId: 0, height: 0};
        const selected = () => state.items.find(i => i.id === state.selected) || null;
        const at = p => state.items.find(i => i.x === p.x && i.y === p.y) || null;
        const inside = p => p.x >= 0 && p.y >= 0 && p.x < mapSize().width && p.y < mapSize().height;
        const send = change => { busy(); post({type: 'prefabEdit', mapId: mapId(), change, requestId: requestId()}); };
        const puzzle = id => state.psychic?.puzzles.find(p => p.id === id);
        const editor = () => window.ZiapMapPrefabs.editor;
        const fields = item => ({id: item.id, kind: item.kind, name: item.name, x: item.x, y: item.y, z: item.z, switchId: item.switchId, animated: item.animated,
            ...(item.kind === 'psychic' ? {puzzleId: item.puzzleId, targetEventId: item.targetEventId, channel: item.channel, graphic: item.graphic, graphicIndex: item.graphicIndex} : {})});
        // Il prefabbricato nuovo nasce animato: la stessa grafica che userà in gioco.
        const PREFAB = {image: {characterName: 'GadgetWeapon/$Tool_Stake', characterIndex: 0, direction: 2, pattern: 1, tileId: 0}, animated: true, speed: 3};
        const node = (tag, text, className) => { const e = document.createElement(tag); if (text !== undefined) e.textContent = text; if (className) e.className = className; return e; };
        // Schede come quelle della Biblioteca; le immagini animate si ridisegnano insieme.
        let pictures = [];
        function card(look, title, line, onclick) {
            const article = node('article', undefined, 'library-card'), button = node('button', undefined, 'library-use'), canvas = node('canvas');
            button.type = 'button'; canvas.width = 128; canvas.height = 96; canvas.setAttribute('aria-hidden', 'true');
            button.append(canvas, node('strong', title), node('span', line, 'muted')); button.onclick = onclick; article.appendChild(button);
            if (look?.image) pictures.push({canvas, look, frame: -1});
            return {article, button};
        }
        let ticks = 0;
        function paint() {
            for (const picture of pictures) {
                const {look} = picture;
                // Come nel gioco: 1, 2, 1, 0; il passo dipende dalla velocità dell'evento.
                const frame = look.animated && animating() ? [1, 2, 1, 0][Math.floor(ticks / ((9 - (look.speed || 3)) * 3)) % 4] : look.image.pattern;
                if (frame !== picture.frame && thumbnail(picture.canvas, look.image, frame)) picture.frame = frame;
            }
        }

        const CRYSTAL = {image: {characterName: '!Crystal', characterIndex: 0, direction: 2, pattern: 1, tileId: 0}, animated: false, speed: 3};
        // Il terminale si posa solo con un rompicapo già scelto e salvato.
        function place(puzzleId, source) { state.choice = puzzleId; state.copy = source || null; state.placing = 'psychic'; state.selected = null; state.linking = false; render(); refresh(); }
        function assignPuzzle(itemId, puzzleId) { const item = state.items.find(i => i.id === itemId); if (item && ready()) send({op: 'update', ...fields(item), puzzleId}); else post({type: 'prefabs', mapId: mapId()}); }
        function linkTo(targetEventId) {
            const item = selected(); state.linking = false;
            const target = state.psychic.targets.find(t => t.id === targetEventId);
            if (!item || !target || !ready()) { render(); refresh(); return; }
            if (!target.channels.length) { state.note = `«${target.name}» non ha una pagina con Self Switch: aggiungila in RPG Maker (per esempio la porta aperta con Self Switch A).`; render(); refresh(); return; }
            state.note = ''; send({op: 'update', ...fields(item), targetEventId, channel: target.channels.includes(item.channel) ? item.channel : target.channels[0]});
        }
        function psychicForm(item, usable) {
            const box = $('prefab-psychic'); box.hidden = item?.kind !== 'psychic'; box.replaceChildren();
            if (box.hidden) return;
            const data = state.psychic, can = usable && item.editable && data.supported;
            const make = (tag, text, className) => node(tag, text, className);
            const button = (text, onclick, id) => { const b = make('button', text); b.type = 'button'; b.onclick = onclick; b.disabled = !can; if (id) b.id = id; return b; };
            const choice = (label, options, value, onchange, id) => {
                const wrapper = make('label', label), s = make('select'); s.id = id; for (const [v, t] of options) s.add(new Option(t, v));
                s.value = value; s.disabled = !can; s.onchange = () => onchange(s.value); wrapper.appendChild(s); return wrapper;
            };
            if (!data.supported) box.append(make('p', data.reason, 'library-warning'));
            const current = puzzle(item.puzzleId);
            const puzzles = data.puzzles.filter(p => p.valid || p.id === item.puzzleId).map(p => [p.id, `${p.title} · ${p.rings} anelli${p.valid ? '' : ' · non valido'}`]);
            if (!current) puzzles.unshift([item.puzzleId, `Mancante: ${item.puzzleId}`]);
            box.append(choice('Rompicapo', puzzles, item.puzzleId, v => assignPuzzle(item.id, v), 'prefab-puzzle'));
            const tools = make('div', undefined, 'prefab-buttons');
            tools.append(button('Nuovo', () => editor().open({terminal: item.id, action: 'new'})),
                button(current?.baseline ? 'Duplica' : 'Modifica', () => editor().open({terminal: item.id, id: item.puzzleId, action: current?.baseline ? 'duplicate' : 'edit'}), 'prefab-puzzle-edit'),
                button('Catalogo', () => editor().open({terminal: item.id, pick: id => assignPuzzle(item.id, id)})));
            box.append(tools);
            const graphics = data.graphics.includes(item.graphic) ? data.graphics : [item.graphic, ...data.graphics];
            box.append(choice('Grafica', graphics.map(g => [g, g]), item.graphic, v => send({op: 'update', ...fields(item), graphic: v}), 'prefab-graphic'),
                choice('Figura nel foglio', [0, 1, 2, 3, 4, 5, 6, 7].map(n => [String(n), String(n + 1)]), String(item.graphicIndex), v => send({op: 'update', ...fields(item), graphicIndex: +v}), 'prefab-graphic-index'));
            const search = make('input'); search.type = 'search'; search.placeholder = 'Cerca evento per ID o nome…'; search.value = state.filter; search.id = 'prefab-target-search'; search.disabled = !can;
            const q = () => state.filter.trim().toLowerCase();
            const options = () => [['', 'Nessun evento (solo rompicapo)'], ...data.targets.filter(t => t.id === item.targetEventId || !q() || `${t.id} ${t.name}`.toLowerCase().includes(q()))
                .map(t => [String(t.id), `${String(t.id).padStart(3, '0')} · ${t.name}${t.channels.length ? '' : ' (senza Self Switch)'}`])];
            const target = choice('Alla soluzione attiva', options(), item.targetEventId ? String(item.targetEventId) : '', v => v ? linkTo(+v) : send({op: 'update', ...fields(item), targetEventId: null, channel: null}), 'prefab-target');
            search.oninput = () => { state.filter = search.value; const s = target.querySelector('select'); s.replaceChildren(...options().map(([v, t]) => new Option(t, v))); s.value = item.targetEventId || ''; };
            box.append(search, target);
            box.append(button(state.linking ? 'Clicca l’evento sulla mappa… (Esc annulla)' : 'Seleziona evento sulla mappa', () => { state.linking = !state.linking; state.note = ''; render(); refresh(); }, 'prefab-pick-target'));
            const found = data.targets.find(t => t.id === item.targetEventId);
            if (found) {
                if (found.channels.length) box.append(choice('Self Switch', found.channels.map(c => [c, c]), item.channel, v => send({op: 'update', ...fields(item), channel: v}), 'prefab-channel'));
                if (found.channels.includes(item.channel)) box.append(make('p', `Risolto il rompicapo, «${found.name}» (${found.x}, ${found.y}) passa alla sua pagina con Self Switch ${item.channel}. Studio non modifica quell’evento.`, 'muted'));
            }
            box.append(button('Duplica terminale', () => place(item.puzzleId, item), 'prefab-duplicate'));
            if (state.note) box.append(make('p', state.note, 'library-warning'));
            for (const problem of item.problems) box.append(make('p', problem, 'library-warning'));
            if (!item.problems.length) box.append(make('p', 'Collegamento valido.', 'muted'));
        }
        let shown = null;
        function render() {
            const item = selected(), usable = ready(); shown = usable; pictures = [];
            const prefab = card(PREFAB, 'Hookshot', 'Bersaglio del rampino', () => { state.placing = state.placing === 'hookshot' ? false : 'hookshot'; state.selected = null; state.linking = false; render(); refresh(); });
            prefab.button.id = 'prefab-hookshot'; prefab.button.disabled = !usable; prefab.button.title = 'Posa un Hookshot sulla mappa';
            prefab.article.classList.toggle('active', state.placing === 'hookshot');
            const data = state.psychic, supported = !!data?.supported;
            const terminal = card(CRYSTAL, 'Risonanza Psichica', 'Terminale con rompicapo', () => { state.choosing = !state.choosing; state.placing = false; state.selected = null; render(); refresh(); });
            terminal.button.id = 'prefab-psychic-card'; terminal.button.disabled = !usable || !supported;
            terminal.button.title = supported ? 'Scegli un rompicapo e posa il terminale' : data?.reason || '';
            terminal.article.classList.toggle('active', state.placing === 'psychic' || !!state.choosing);
            if (data && !supported) terminal.article.appendChild(node('span', data.reason, 'library-warning'));
            $('prefab-cards').replaceChildren(prefab.article, terminal.article);
            const chooser = $('prefab-chooser'); chooser.hidden = !state.choosing || !supported; chooser.replaceChildren();
            if (!chooser.hidden) {
                const s = node('select'); s.id = 'prefab-choose-puzzle'; s.setAttribute('aria-label', 'Rompicapo da posare');
                s.add(new Option('Scegli un rompicapo salvato…', ''));
                for (const p of data.puzzles) if (p.valid) s.add(new Option(`${p.title} · ${p.rings} anelli`, p.id));
                s.onchange = () => { if (s.value) { state.choosing = false; place(s.value); } };
                const create = node('button', 'Nuovo rompicapo'); create.type = 'button'; create.id = 'prefab-new-puzzle';
                create.onclick = () => editor().open({action: 'new', start: true, pick: id => { state.choosing = false; post({type: 'prefabs', mapId: mapId()}); place(id); }});
                const browse = node('button', 'Catalogo'); browse.type = 'button'; browse.id = 'prefab-catalog';
                browse.onclick = () => editor().open({pick: id => { state.choosing = false; place(id); }});
                chooser.append(s, create, browse);
            }
            $('prefab-hint').textContent = state.placing ? 'Clicca una casella libera per posarlo. Esc per annullare.' : 'Sulla mappa: clic per scegliere, trascina per spostare.';
            $('prefab-off').hidden = state.traversal || !state.items.length && !state.placing;
            $('prefab-count').textContent = state.items.length || '';
            const list = $('prefab-list'); list.replaceChildren();
            for (const entry of state.items) {
                const made = card({...imageOf(entry.id), animated: entry.animated}, entry.name,
                    `(${entry.x}, ${entry.y})${entry.z ? ' · quota ' + entry.z : ''}${entry.switchId ? ' · int. ' + entry.switchId : ''}${entry.kind === 'psychic' ? ` · ID ${entry.id} → ${state.psychic.targets.find(t => t.id === entry.targetEventId)?.name || (entry.targetEventId ? 'evento mancante' : 'solo rompicapo')} · ${entry.problems.length ? 'da controllare' : 'valido'}` : ''}`,
                    () => { state.placing = false; state.linking = false; state.choosing = false; state.note = ''; state.filter = ''; state.selected = entry.id; render(); focus(entry); refresh(); });
                made.button.dataset.prefabId = entry.id; made.article.classList.toggle('active', entry.id === state.selected);
                list.appendChild(made.article);
            }
            if (!state.items.length) { const empty = document.createElement('p'); empty.className = 'muted'; empty.textContent = 'Nessun prefabbricato su questa mappa.'; list.appendChild(empty); }
            $('prefab-form').hidden = !item; paint(); psychicForm(item, usable);
            if (!item) return;
            $('prefab-animated').checked = item.animated; $('prefab-animated').disabled = !item.editable || !usable;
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
            const name = $('prefab-name').value.trim(), z = Number($('prefab-z').value), switchId = +$('prefab-switch').value || null, animated = $('prefab-animated').checked;
            if (!name || $('prefab-z').value === '' || !Number.isFinite(z) || z < 0) { render(); return; }
            if (name === item.name && z === item.z && switchId === item.switchId && animated === item.animated) return;
            send({op: 'update', ...fields(item), name, z, switchId, animated});
        }
        function remove() { const item = selected(); if (item?.removable && ready()) send({op: 'remove', id: item.id, kind: item.kind}); }
        function cancel() {
            if (state.linking) { state.linking = false; render(); refresh(); return true; }
            const had = state.placing || state.drag || state.selected || state.choosing; state.placing = false; state.choosing = false; state.drag = null; if (!had) return false; state.selected = null; render(); refresh(); return true; }

        for (const id of ['prefab-name', 'prefab-z', 'prefab-switch', 'prefab-animated']) $(id).onchange = change;
        $('prefab-form').onsubmit = e => { e.preventDefault(); change(); };
        $('prefab-remove').onclick = remove;

        return {
            tick() { if (!state.active) return; ticks++; paint(); },
            get active() { return state.active; }, get state() { return state; }, render, cancel, remove, assignPuzzle,
            // Si ridisegna solo quando cambia la disponibilità, per non riscrivere un campo mentre lo si compila.
            sync() { if (shown !== ready()) render(); },
            setActive(value) {
                if (state.active === value) return;
                state.active = value; state.placing = false; state.choosing = false; state.linking = false; state.drag = null;
                if (value && mapId()) post({type: 'prefabs', mapId: mapId()});
                render(); refresh();
            },
            mapLoaded() { state.items = []; state.psychic = null; state.selected = null; state.placing = false; state.choosing = false; state.linking = false; state.drag = null; state.mapId = mapId(); if (state.active) post({type: 'prefabs', mapId: mapId()}); render(); },
            receive(data) {
                if (data.mapId !== mapId()) return false;
                state.items = data.items; state.psychic = data.psychic; state.switches = data.switches; state.range = data.range; state.traversal = data.traversal; state.mapId = data.mapId;
                if (data.selected !== null && data.selected !== undefined) { state.selected = data.selected; state.placing = false; }
                if (!selected()) state.selected = null;
                render(); return true;
            },
            pointerDown(p) {
                if (!ready() || !inside(p)) return;
                if (state.linking) {
                    const found = state.psychic.targets.find(t => t.x === p.x && t.y === p.y);
                    if (found) linkTo(found.id); else { state.note = 'Lì non c’è un evento collegabile.'; render(); }
                    return;
                }
                if (state.placing) {
                    if (occupied(p)) return;
                    if (state.placing === 'psychic') {
                        const source = state.copy;
                        state.copy = null;
                        send({op: 'add', kind: 'psychic', name: source ? source.name : 'Risonanza Psichica', x: p.x, y: p.y, z: source?.z || 0, switchId: source?.switchId || null, animated: false,
                            puzzleId: state.choice, targetEventId: null, channel: null, graphic: source?.graphic || '!Crystal', graphicIndex: source?.graphicIndex || 0});
                    } else send({op: 'add', kind: 'hookshot', name: 'Hookshot', x: p.x, y: p.y, z: 0, switchId: null});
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
                for (const item of state.items) mark(item.x, item.y, item.id === state.selected ? 0xffe27a : item.kind === 'psychic' ? 0xc59bff : 0x70f0ff);
                const item = selected();
                if (item) {
                    const where = state.drag?.id === item.id ? state.drag : item;
                    if (item.kind === 'hookshot') reach(where.x, where.y, 0xffe27a);
                    else {
                        const target = state.psychic.targets.find(t => t.id === item.targetEventId);
                        if (target) { const a = spot(where.x, where.y), b = spot(target.x, target.y); ink.lineStyle(line, 0xffe27a, .8).moveTo(a.x, a.y).lineTo(b.x, b.y); ink.drawRect(b.x - 22, b.y - 22, 44, 44); }
                    }
                    if (state.drag) mark(where.x, where.y, 0xffe27a);
                }
                if (state.linking) for (const target of state.psychic.targets) { const c = spot(target.x, target.y); ink.lineStyle(line, target.channels.length ? 0x9dffb0 : 0xff9a9a, .9).drawRect(c.x - 20, c.y - 20, 40, 40); }
                if (state.placing && state.hover && inside(state.hover)) {
                    const free = !occupied(state.hover), color = free ? 0x9dffb0 : 0xff9a9a;
                    mark(state.hover.x, state.hover.y, color); if (free && state.placing === 'hookshot') reach(state.hover.x, state.hover.y, color);
                }
            }
        };
    }};
})();
