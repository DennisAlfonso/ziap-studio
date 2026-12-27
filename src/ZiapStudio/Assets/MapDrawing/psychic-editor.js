// Catalogo ed editor visuale di Risonanza Psichica. La pagina compone la bozza; validità, soluzione,
// generazione e scrittura le decide sempre il servizio di Studio.
(() => {
    'use strict';
    const SYMBOLS = {triangle: ['▲', 'Triangolo'], square: ['■', 'Quadrato'], circle: ['●', 'Cerchio'], diamond: ['◆', 'Rombo'], cross: ['✚', 'Croce'], star: ['★', 'Stella']};
    const DIFFICULTY = {easy1: 'Facile I', easy2: 'Facile II', medium: 'Media', hard: 'Difficile', veryHard1: 'Molto difficile I', veryHard2: 'Molto difficile II'};
    const LINKS = [[0, 'Nessuno'], [1, 'Stesso verso ×1'], [2, 'Stesso verso ×2'], [-1, 'Verso opposto ×1'], [-2, 'Verso opposto ×2']];
    const RING_IDS = 'abcdef';
    const wrap = value => ((value % 8) + 8) % 8;
    const node = (tag, text, className) => { const e = document.createElement(tag); if (text !== undefined) e.textContent = text; if (className) e.className = className; return e; };
    const button = (text, onclick, className) => { const b = node('button', text, className); b.type = 'button'; b.onclick = onclick; return b; };
    const select = (options, value, onchange, label) => {
        const s = node('select'); for (const [v, t] of options) s.add(new Option(t, v));
        s.value = value; s.onchange = () => onchange(s.value); if (label) s.setAttribute('aria-label', label); return s;
    };
    const field = (label, control) => { const l = node('label'); l.append(node('span', label), control); return l; };

    window.ZiapPsychicEditor = {create({post, mapId, assign, closed}) {
        const dialog = node('dialog'); dialog.id = 'psychic-dialog'; document.body.appendChild(dialog);
        let catalog = null, view = 'catalog', draft = null, title = '', saved = '', context = {}, result = null, preview = null, proposal = null;
        let message = '', confirm = null, busy = false, search = '', level = '', seq = 0, checkTimer = 0, generated = 0;

        const send = (action, extra = {}) => post({type: 'psychic', action, seq: ++seq, mapId: mapId(), ...extra});
        const entry = id => catalog?.puzzles.find(p => p.id === id);
        const snapshot = () => JSON.stringify([draft, title]);
        const dirty = () => view === 'editor' && snapshot() !== saved;
        // Le bozze nuove non hanno ancora identità: per verificarle basta un segnaposto.
        const testable = () => ({...draft, id: draft.id || 'rp-draft', titleKey: draft.titleKey || 'rpDraftTitle', order: draft.order || 9999});

        function blank() {
            const symbols = Object.keys(SYMBOLS);
            return {id: '', titleKey: '', difficulty: 'easy1', order: 0, tutorialKeys: [], editorial: {note: ''},
                rings: [0, 1, 2].map(i => ({id: RING_IDS[i], symbol: symbols[i], phase: i === 0 ? 1 : 0, target: 0, links: []}))};
        }
        function edit(definition, name) {
            draft = structuredClone(definition); draft.editorial ||= {note: ''}; for (const ring of draft.rings) ring.links ||= [];
            title = name; saved = snapshot(); view = 'editor'; result = null; preview = null; proposal = null; message = ''; confirm = null;
            render(); check();
        }
        function duplicate(item) {
            const copy = structuredClone(item.definition); copy.id = ''; copy.titleKey = ''; copy.order = 0; copy.tutorialKeys = [];
            edit(copy, `${item.title} (copia)`.slice(0, 60)); saved = ''; render();
        }
        function open(request = {}) {
            context = request; view = 'catalog'; draft = null; message = ''; confirm = null; search = ''; catalog = null;
            render(); if (!dialog.open) dialog.showModal(); send('catalog');
        }
        function close() {
            if (dirty()) { confirm = {text: 'La bozza ha modifiche non salvate. Le scarti?', actions: [['Scarta le modifiche', () => { saved = snapshot(); confirm = null; close(); }, 'danger']]}; render(); return; }
            clearTimeout(checkTimer); draft = null; view = 'catalog'; dialog.close(); closed?.();
        }
        function toCatalog() {
            if (dirty()) { confirm = {text: 'La bozza ha modifiche non salvate. Le scarti?', actions: [['Scarta le modifiche', () => { saved = snapshot(); confirm = null; toCatalog(); }, 'danger']]}; render(); return; }
            view = 'catalog'; draft = null; confirm = null; message = ''; render();
        }
        function changed() { result = null; preview = null; proposal = null; message = ''; confirm = null; render(); check(); }
        function check() { clearTimeout(checkTimer); checkTimer = setTimeout(() => { if (view === 'editor') send('check', {puzzle: testable(), title}); }, 250); }

        function save(asCopy) {
            const puzzle = structuredClone(draft);
            if (asCopy) { puzzle.id = ''; puzzle.titleKey = ''; puzzle.order = 0; }
            let name = title.trim();
            if (asCopy && name === entry(draft.id)?.title) name = `${name} (copia)`.slice(0, 60);
            busy = true; confirm = null; render(); send('save', {puzzle, title: name, hash: catalog.hash});
        }
        function trySave() {
            const item = entry(draft.id);
            if (!item || !item.uses.length) { save(false); return; }
            const where = item.uses.map(u => `mappa ${u.mapId}, evento ${u.eventId} «${u.name}»`).join('; ');
            const actions = [];
            if (context.terminal) actions.push(['Duplica e assegna a questo terminale', () => save(true), 'primary']);
            else actions.push(['Salva come copia', () => save(true), 'primary']);
            actions.push([`Modifica per tutti (${item.uses.length})`, () => save(false), 'danger']);
            confirm = {text: `Questo rompicapo è usato da ${item.uses.length} terminale/i: ${where}.`, actions};
            render();
        }
        function ringCount(count) {
            const lost = draft.rings.slice(count).flatMap(r => r.links).length + draft.rings.slice(0, count).flatMap(r => r.links).filter(l => RING_IDS.indexOf(l.to) >= count).length;
            const apply = () => {
                const symbols = Object.keys(SYMBOLS);
                const rings = draft.rings.slice(0, count);
                while (rings.length < count) {
                    const id = [...RING_IDS].find(c => !rings.some(r => r.id === c)), symbol = symbols.find(s => !rings.some(r => r.symbol === s));
                    rings.push({id, symbol, phase: 0, target: 0, links: []});
                }
                for (const ring of rings) ring.links = ring.links.filter(l => rings.some(r => r.id === l.to));
                draft.rings = rings; changed();
            };
            if (!lost) { apply(); return; }
            confirm = {text: `Riducendo gli anelli si perdono ${lost} legame/i. Continuo?`, actions: [['Rimuovi anelli e legami', apply, 'danger']]}; render();
        }
        function topology(kind) {
            const rings = draft.rings;
            rings.forEach((ring, i) => ring.links = kind === 'chain' ? (i + 1 < rings.length ? [{to: rings[i + 1].id, k: 1}] : [])
                : kind === 'loop' ? [{to: rings[(i + 1) % rings.length].id, k: i % 2 ? -1 : 1}] : []);
            changed();
        }
        function generate() { generated = generated ? generated + 1 : 1 + Math.floor(Math.random() * 1e6); proposal = {pending: true}; message = ''; render(); send('generate', {puzzle: testable(), seed: generated}); }
        function rotate(index, direction) {
            const phases = preview || draft.rings.map(r => r.phase), ring = draft.rings[index], delta = draft.rings.map(() => 0);
            delta[index] = 1; for (const link of ring.links) delta[draft.rings.findIndex(r => r.id === link.to)] += link.k;
            preview = phases.map((phase, i) => wrap(phase + direction * delta[i])); render();
        }

        // Sigillo: otto settori, l'anello A è il più esterno. Pieno = posizione, cerchietto = bersaglio.
        function seal() {
            const ns = 'http://www.w3.org/2000/svg', svg = document.createElementNS(ns, 'svg');
            svg.setAttribute('viewBox', '-150 -150 300 300'); svg.setAttribute('role', 'img'); svg.setAttribute('aria-label', 'Anteprima del sigillo');
            const shape = (tag, attributes, text) => { const e = document.createElementNS(ns, tag); for (const [k, v] of Object.entries(attributes)) e.setAttribute(k, v); if (text !== undefined) e.textContent = text; svg.appendChild(e); return e; };
            const at = (radius, phase) => [radius * Math.sin(phase * Math.PI / 4), -radius * Math.cos(phase * Math.PI / 4)];
            for (let s = 0; s < 8; s++) { const [x, y] = at(148, s + .5), [tx, ty] = at(140, s); shape('line', {x1: 0, y1: 0, x2: x, y2: y, class: 'spoke'}); shape('text', {x: tx, y: ty, class: 'sector'}, s + 1); }
            const phases = proposal?.phases || preview || draft.rings.map(r => r.phase);
            draft.rings.forEach((ring, i) => {
                const radius = 122 - i * 19;
                shape('circle', {cx: 0, cy: 0, r: radius, class: 'orbit'});
                const [tx, ty] = at(radius, ring.target); shape('circle', {cx: tx, cy: ty, r: 9.5, class: 'target'});
                const [x, y] = at(radius, phases[i]); shape('text', {x, y, class: 'glyph' + (phases[i] === ring.target ? ' aligned' : '')}, SYMBOLS[ring.symbol]?.[0] || '?');
            });
            return svg;
        }

        function catalogView(body) {
            if (!catalog) { body.append(node('p', 'Carico il catalogo…', 'muted')); return; }
            if (!catalog.supported) { body.append(node('p', catalog.reason, 'library-warning')); return; }
            const filters = node('div', undefined, 'psy-filters'), input = node('input');
            input.type = 'search'; input.placeholder = 'Cerca nome o identificatore…'; input.value = search; input.setAttribute('aria-label', 'Cerca rompicapi');
            const list = node('div', undefined, 'psy-list');
            const fill = () => {
                list.replaceChildren();
                const q = search.trim().toLowerCase();
                const rows = catalog.puzzles.filter(p => (!q || `${p.title} ${p.id}`.toLowerCase().includes(q)) && (!level || (level === 'unused' ? !p.uses.length : p.definition.difficulty === level)));
                for (const p of rows) {
                    const row = node('article', undefined, 'psy-row'), info = node('div'), actions = node('div', undefined, 'psy-actions');
                    info.append(node('strong', p.title), node('span', `${p.id} · ${DIFFICULTY[p.definition.difficulty] || p.definition.difficulty} · ${p.definition.rings.length} anelli · ${p.valid ? 'valido' : 'NON valido'}${p.baseline ? ' · livello di playtest' : ''}`, 'muted'),
                        node('span', p.uses.length ? 'Usato in: ' + p.uses.map(u => `mappa ${u.mapId}, evento ${u.eventId} «${u.name}»`).join(', ') : 'Non usato', 'muted'));
                    if (!p.valid) info.append(node('span', p.errors.join(' '), 'library-warning'));
                    if (context.pick && p.valid) actions.append(button('Usa', () => { const pick = context.pick; close(); pick(p.id); }, 'primary'));
                    if (!p.baseline) actions.append(button('Modifica', () => edit(p.definition, p.title)));
                    actions.append(button('Duplica', () => duplicate(p)));
                    if (!p.baseline && !p.uses.length && catalog.usageComplete) actions.append(button('Elimina', () => {
                        confirm = {text: `Elimino «${p.title}» dal catalogo?`, actions: [['Elimina definizione', () => { busy = true; confirm = null; render(); send('delete', {id: p.id, hash: catalog.hash}); }, 'danger']]}; render();
                    }));
                    row.append(info, actions); list.appendChild(row);
                }
                if (!rows.length) list.append(node('p', 'Nessun rompicapo corrisponde.', 'muted'));
            };
            input.oninput = () => { search = input.value; fill(); };
            filters.append(input, select([['', 'Tutte le difficoltà'], ['unused', 'Non usati'], ...Object.entries(DIFFICULTY)], level, v => { level = v; fill(); }, 'Filtro'), button('＋ Nuovo rompicapo', () => { edit(blank(), ''); saved = ''; }, 'primary'));
            if (!catalog.usageComplete) body.append(node('p', 'Alcune mappe non si leggono: l’eliminazione è sospesa.', 'library-warning'));
            fill(); body.append(filters, list);
        }

        function editorView(body) {
            const columns = node('div', undefined, 'psy-columns'), left = node('div', undefined, 'psy-left'), right = node('div', undefined, 'psy-right');
            const name = node('input'); name.type = 'text'; name.maxLength = 60; name.value = title; name.id = 'psy-name';
            name.oninput = () => { title = name.value; check(); };
            const note = node('textarea'); note.rows = 2; note.maxLength = 500; note.value = draft.editorial.note || ''; note.oninput = () => { draft.editorial.note = note.value; };
            const head = node('div', undefined, 'psy-head');
            head.append(field('Nome (italiano)', name), field('Difficoltà', select(Object.entries(DIFFICULTY), draft.difficulty, v => { draft.difficulty = v; changed(); })),
                field('Anelli', select([2, 3, 4, 5, 6].map(n => [String(n), String(n)]), String(draft.rings.length), v => ringCount(+v))));
            left.append(head);
            const phases = [1, 2, 3, 4, 5, 6, 7, 8].map(n => [String(n - 1), String(n)]);
            draft.rings.forEach((ring, i) => {
                const box = node('fieldset', undefined, 'psy-ring');
                box.append(node('legend', `Anello ${i + 1}${i === 0 ? ' (esterno)' : i === draft.rings.length - 1 ? ' (interno)' : ''}`));
                const top = node('div', undefined, 'psy-grid');
                top.append(field('Simbolo', select(Object.entries(SYMBOLS).filter(([key]) => key === ring.symbol || !draft.rings.some(r => r.symbol === key)).map(([k, v]) => [k, `${v[0]} ${v[1]}`]), ring.symbol, v => { ring.symbol = v; changed(); })),
                    field('Fase iniziale', select(phases, String(ring.phase), v => { ring.phase = +v; changed(); })),
                    field('Bersaglio', select(phases, String(ring.target), v => { ring.target = +v; changed(); })));
                const links = node('div', undefined, 'psy-grid');
                for (const other of draft.rings) {
                    if (other === ring) continue;
                    const link = ring.links.find(l => l.to === other.id);
                    links.append(field(`Trascina ${SYMBOLS[other.symbol][0]} ${SYMBOLS[other.symbol][1]}`, select(LINKS.map(([k, t]) => [String(k), t]), String(link?.k || 0), v => {
                        ring.links = ring.links.filter(l => l.to !== other.id); if (+v) ring.links.push({to: other.id, k: +v}); changed();
                    })));
                }
                box.append(top, links); left.append(box);
            });
            left.append(field('Nota editoriale (non compare in gioco)', note));

            right.append(seal());
            const turns = node('div', undefined, 'psy-turns');
            draft.rings.forEach((ring, i) => {
                const row = node('div'), glyph = SYMBOLS[ring.symbol][0];
                const back = button('↺', () => rotate(i, -1)), forward = button('↻', () => rotate(i, 1));
                back.setAttribute('aria-label', `Ruota ${SYMBOLS[ring.symbol][1]} in senso antiorario`); forward.setAttribute('aria-label', `Ruota ${SYMBOLS[ring.symbol][1]} in senso orario`);
                row.append(back, node('span', glyph), forward); turns.append(row);
            });
            right.append(turns);
            if (preview) right.append(button('Torna alle fasi iniziali', () => { preview = null; render(); }));
            const verdict = node('div', undefined, 'psy-verdict'); verdict.id = 'psy-verdict';
            if (!result) verdict.append(node('span', 'Verifico…', 'muted'));
            else {
                const ok = !result.errors.length;
                verdict.append(node('strong', ok ? 'PASS · si può risolvere' : 'FAIL', ok ? 'pass' : 'fail'));
                if (ok) verdict.append(node('span', `Mosse minime: ${result.moves} · legami: ${draft.rings.reduce((n, r) => n + r.links.length, 0)} · difficoltà indicativa: ${DIFFICULTY[result.category]}`));
                else for (const error of result.errors) verdict.append(node('span', error));
            }
            right.append(verdict);
            const make = node('div', undefined, 'psy-generate');
            make.append(node('strong', 'Generazione assistita'), select([['', 'Legami: lascia quelli impostati'], ['chain', 'Legami: a catena'], ['loop', 'Legami: ad anello'], ['none', 'Legami: nessuno']], '', v => { if (v) topology(v); }, 'Schema dei legami'),
                button('Genera combinazione', generate));
            if (proposal?.pending) make.append(node('span', 'Cerco…', 'muted'), button('Annulla generazione', () => { proposal = null; seq++; render(); }));
            else if (proposal) {
                make.append(node('span', proposal.success ? `Proposta in anteprima: ${proposal.moves} mosse minime.` : proposal.message, proposal.success ? '' : 'library-warning'));
                if (proposal.success) make.append(button('Accetta la proposta', () => { draft.rings.forEach((r, i) => r.phase = proposal.phases[i]); changed(); }, 'primary'), button('Rigenera', generate), button('Scarta', () => { proposal = null; render(); }));
            }
            right.append(make);
            columns.append(left, right); body.append(columns);
        }

        function render() {
            if (!dialog.open && !catalog && view === 'catalog') dialog.replaceChildren();
            const scrolled = dialog.querySelector('.psy-body')?.scrollTop || 0, focused = dialog.contains(document.activeElement) ? document.activeElement.id : '';
            const header = node('div', undefined, 'library-dialog-heading');
            header.append(node('h2', view === 'catalog' ? 'Rompicapi · Risonanza Psichica' : draft.id ? 'Modifica rompicapo' : 'Nuovo rompicapo'), button('×', close));
            const body = node('div', undefined, 'psy-body');
            if (view === 'catalog') catalogView(body); else editorView(body);
            const footer = node('div', undefined, 'psy-footer');
            if (message) footer.append(node('p', message, 'library-warning'));
            if (confirm) {
                const box = node('div', undefined, 'psy-confirm'); box.setAttribute('role', 'alert'); box.append(node('span', confirm.text));
                for (const [text, action, className] of confirm.actions) box.append(button(text, action, className));
                box.append(button('Annulla', () => { confirm = null; render(); })); footer.append(box);
            } else if (view === 'editor') {
                const ok = result && !result.errors.length && !busy;
                const trial = button('▶ Prova rompicapo', () => { message = 'Avvio la prova con la bozza, senza salvare…'; render(); post({type: 'psychicTry', mapId: mapId(), puzzle: testable(), title: title.trim()}); });
                const store = button(context.terminal ? 'Salva e assegna' : 'Salva', trySave, 'primary'); store.id = 'psy-save';
                trial.disabled = !ok; store.disabled = !ok;
                footer.append(button('Catalogo', toCatalog), node('span', undefined, 'spacer'), trial, button('Annulla', close), store);
            } else footer.append(node('span', undefined, 'spacer'), button('Chiudi', close));
            dialog.replaceChildren(header, body, footer);
            body.scrollTop = scrolled; if (focused) { const again = dialog.querySelector('#' + focused); if (again) { again.focus(); again.setSelectionRange?.(again.value.length, again.value.length); } }
        }

        // Il nome si scrive senza ridisegnare: la verifica aggiorna soltanto l'esito e i pulsanti.
        window.addEventListener('keydown', e => { if (dialog.open) { e.stopImmediatePropagation(); if (e.key === 'Escape') { e.preventDefault(); close(); } } }, true);
        dialog.addEventListener('cancel', e => { e.preventDefault(); close(); });

        return {
            open, get dialogOpen() { return dialog.open; },
            receive(data) {
                if (data.type !== 'psychic') return false;
                if (!dialog.open) return true;
                busy = false;
                if (data.action === 'try') message = data.error || 'Prova avviata in una sessione temporanea: la bozza non è salvata.';
                else if ((data.action === 'check' || data.action === 'generate') && data.seq !== seq) return true;
                else if (data.error) { message = data.error; if (data.action === 'generate') proposal = null; if (data.action === 'save' || data.action === 'delete') send('catalog'); }
                else if (data.action === 'check') result = data.cancelled ? null : data;
                else if (data.action === 'generate') proposal = data.cancelled ? null : data;
                else if (data.catalog) {
                    catalog = data.catalog;
                    if (data.action === 'save') {
                        const id = data.id, terminal = context.terminal, start = context.start;
                        saved = snapshot(); view = 'catalog'; draft = null;
                        if (terminal) { dialog.close(); assign(terminal, id); return true; }
                        if (context.pick && start) { const pick = context.pick; dialog.close(); pick(id); return true; }
                        message = 'Rompicapo salvato.';
                    } else if (data.action === 'delete') message = 'Definizione eliminata.';
                    else if (context.action) {
                        const item = entry(context.id), action = context.action; context.action = null;
                        if (action === 'new') { edit(blank(), ''); saved = ''; return true; }
                        if (item) { if (action === 'edit' && !item.baseline) edit(item.definition, item.title); else duplicate(item); return true; }
                    }
                }
                render(); return true;
            }
        };
    }};
})();
