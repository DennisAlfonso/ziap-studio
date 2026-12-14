'use strict';
// Presentation only: the rules and every file operation stay in the .NET host.
const $ = id => document.getElementById(id);
const host = window.chrome.webview;
const send = (type, data = {}) => host.postMessage({ type, ...data });
const USES = [['unassigned', 'Da collegare'], ['weapon', 'Segue le armi'], ['shield', 'Segue lo scudo'],
    ['always', 'Sempre visibile'], ['body', 'Corpo'], ['ignore', 'Ignora']];
const USE_HELP = {
    unassigned: 'Scegli cosa rappresenta questo disegno. Finché resta così non viene esportato.',
    weapon: 'Appare in base alle armi equipaggiate, con le condizioni qui sotto.',
    shield: 'Appare quando è equipaggiato uno scudo.',
    always: 'Sempre addosso a Yato, qualunque cosa abbia equipaggiato.',
    body: 'Il corpo di Yato: l’esportazione aggiorna Move.png.',
    ignore: 'Bozza o riferimento: non viene mai esportato.',
};
const WHEN = { weapon: [['mano', 'In mano'], ['riposta', 'Riposta'], ['estraibile', 'Da estrarre']],
    shield: [['imbracciato', 'Imbracciato'], ['non-usabile', 'Non usabile']] };

let state = null;
let selected = null;
let solo = false;
let playing = true;
let frame = 0;
let zoom = 4;
let fitted = true;
let columns = 4;
let timer = 0;
let weaponFilter = '';
let walking = true;
let tick = 0;
const images = new Map();

function el(tag, attributes = {}, ...children) {
    const node = document.createElement(tag);
    for (const [name, value] of Object.entries(attributes)) {
        if (name === 'text') node.textContent = value;
        else if (name.startsWith('on')) node.addEventListener(name.slice(2), value);
        // ARIA states need the words; plain boolean attributes need only presence.
        else if (name.startsWith('aria-')) node.setAttribute(name, String(value));
        else if (value !== false && value !== null && value !== undefined) node.setAttribute(name, value === true ? '' : value);
    }
    node.append(...children);
    return node;
}

function icon(button, name) {
    let span = button.querySelector('.icon');
    if (!span) {
        span = el('span', { class: 'icon', 'aria-hidden': 'true' });
        button.prepend(span);
    }
    span.style.setProperty('--icon', `url(https://studio.ziap/Icons/Ionicons/${name}.svg)`);
}

// --- sheets and drawing ------------------------------------------------------

function load(sheets) {
    images.clear();
    for (const [key, sheet] of Object.entries(sheets)) {
        const image = new Image();
        image.onload = () => { draw(); renderList(); };
        image.src = sheet.url;
        images.set(key, { image, ...sheet });
    }
}

/** Draws one sheet cell with the feet of the character at (x, y). */
function blit(context, key, column, row, x, y) {
    const sheet = images.get(key);
    if (!sheet || !sheet.image.complete || !sheet.image.naturalWidth) return;
    const width = sheet.image.naturalWidth / 5, height = sheet.image.naturalHeight / 4;
    context.drawImage(sheet.image, column * width, row * height, width, height,
        x - width / 2, y - height + sheet.dy, width, height);
}

const rows = () => state.mode === 'game' ? state.game : state.layers;
const bodyKey = () => state.mode === 'game' ? 'body' : state.body ?? 'body';

/** Layers to draw, split by depth, in the order the host returned them. */
function stack() {
    let keys = state.shown;
    const row = rows().find(item => item.key === selected);
    if (solo && row) keys = row.rule.use === 'body' ? [] : [row.key];
    const below = new Set(rows().filter(item => item.below).map(item => item.key));
    return { below: keys.filter(key => below.has(key)), above: keys.filter(key => !below.has(key)) };
}

function draw() {
    if (!state || state.mode === 'coverage' || state.mode === 'attacks') return;
    const canvas = $('stage'), cell = 96, feet = 78;
    if (fitted) fit();
    const lines = 4 / columns;
    canvas.width = cell * columns;
    canvas.height = cell * lines;
    canvas.style.width = `${canvas.width * zoom}px`;
    canvas.style.height = `${canvas.height * zoom}px`;
    $('directions').style.gridTemplateColumns = `repeat(${columns}, 1fr)`;
    const context = canvas.getContext('2d');
    context.imageSmoothingEnabled = false;
    const { below, above } = stack();
    for (let direction = 0; direction < 4; direction++) {
        const x = (direction % columns) * cell + cell / 2;
        const y = Math.floor(direction / columns) * cell + feet;
        for (const key of [...below, bodyKey(), ...above]) blit(context, key, frame, direction, x, y);
    }
    $('zoom-label').textContent = `${zoom}×`;
}

/** Four directions in a row or in a square, whichever allows the larger whole zoom. */
function fit() {
    const view = $('viewport');
    const best = count => Math.floor(Math.min((view.clientWidth - 40) / (96 * count), (view.clientHeight - 40) / (96 * 4 / count)));
    columns = best(2) > best(4) ? 2 : 4;
    zoom = Math.max(1, Math.min(8, best(columns)));
}

function animate() {
    clearInterval(timer);
    if (playing) timer = setInterval(() => {
        // Attacks run at game speed (60 updates per second); walking layers at their own pace.
        if (state?.mode === 'attacks') { tick += 2; drawAttack(); return; }
        if (++tick % Math.max(1, Math.round((state?.frameMs ?? 250) * 30 / 1000)) === 0) { frame = (frame + 1) % 5; draw(); }
    }, 1000 / 30);
    icon($('play'), playing ? 'pause-outline' : 'play-outline');
    $('play').title = playing ? 'Pausa' : 'Riproduci';
    $('play').setAttribute('aria-label', $('play').title);
}

// --- wording -----------------------------------------------------------------

const weaponName = id => state.weapons.find(w => w.id === id)?.name ?? `#${id}`;
const shieldName = id => state.shields.find(s => s.id === id)?.name ?? `#${id}`;
const list = values => values.length > 3 ? `${values.slice(0, 3).join(', ')} e altre ${values.length - 3}` : values.join(', ');
const labels = (rule) => (WHEN[rule.use] ?? []).filter(([id]) => rule.when.includes(id)).map(([, label]) => label);

function summary(rule) {
    const fixed = { unassigned: 'Da collegare', body: 'Corpo', always: 'Sempre visibile', ignore: 'Ignorato' }[rule.use];
    if (fixed) return fixed;
    const parts = [labels(rule).join(' o ') || 'Mai'];
    if (rule.slots.length === 1) parts.push(rule.slots[0] === 1 ? 'Slot I' : 'Slot II');
    if (rule.items.length) parts.push(list(rule.items.map(rule.use === 'shield' ? shieldName : weaponName)));
    else if (rule.subtypes.length) parts.push(list(rule.subtypes));
    if (rule.use === 'shield') parts.unshift('Scudo');
    return parts.join(' · ');
}

function sentence(rule) {
    if (!rule.when.length) return 'Così non si vede mai: scegli almeno una situazione in «Quando».';
    const states = { mano: 'è in mano', riposta: 'è riposta', estraibile: 'è riposta e sarà la prossima estratta',
        imbracciato: 'è imbracciato', 'non-usabile': 'non è utilizzabile' };
    const when = WHEN[rule.use].filter(([id]) => rule.when.includes(id)).map(([id]) => states[id]).join(' oppure ');
    let what;
    if (rule.use === 'shield') what = rule.items.length ? list(rule.items.map(shieldName)) : 'uno scudo';
    else if (rule.items.length) what = list(rule.items.map(weaponName));
    else what = rule.subtypes.length ? `un’arma di tipo ${list(rule.subtypes)}` : 'un’arma';
    const slot = rule.slots.length === 1 ? ` nello slot ${rule.slots[0] === 1 ? 'I' : 'II'}` : '';
    const group = rule.group
        ? ` Nel gruppo «${rule.group}» lascia il posto a un livello più preciso.`
        : ' Si somma agli altri livelli.';
    return `Si vede quando ${what}${slot} ${when}.${group}`;
}

/** Sets the test equipment to a situation where the rule applies. */
function tryRule(rule) {
    const next = { ...state.selection };
    if (rule.use === 'shield') {
        next.shield = rule.items[0] ?? state.shields[0]?.id ?? null;
        next.holstered = rule.when[0] === 'non-usabile';
    } else {
        const match = state.weapons.find(w => rule.items.length ? rule.items.includes(w.id)
            : !rule.subtypes.length || rule.subtypes.includes(w.subtype));
        if (!match) return;
        const slot = rule.slots.length === 1 ? rule.slots[0] : 1;
        const key = slot === 1 ? 'first' : 'second';
        next[key] = match.id;
        if (rule.when.includes('riposta')) { next.holstered = true; next.secondSelected = slot === 1; }
        else if (rule.when.includes('estraibile')) { next.holstered = true; next.secondSelected = slot === 2; }
        else { next.holstered = false; next.secondSelected = slot === 2; }
    }
    send('selection', next);
}

// --- panels ------------------------------------------------------------------

/** The direction where a sheet has the most pixels: the one that shows what the layer is. */
function bestDirection(key) {
    const sheet = images.get(key);
    if (!sheet?.image.naturalWidth) return 0;
    if (sheet.best !== undefined) return sheet.best;
    const width = sheet.image.naturalWidth / 5, height = sheet.image.naturalHeight / 4;
    const probe = el('canvas', { width, height }).getContext('2d', { willReadFrequently: true });
    let most = 0;
    sheet.best = 0;
    for (let row = 0; row < 4; row++) {
        probe.clearRect(0, 0, width, height);
        probe.drawImage(sheet.image, 0, row * height, width, height, 0, 0, width, height);
        const pixels = probe.getImageData(0, 0, width, height).data;
        let count = 0;
        for (let i = 3; i < pixels.length; i += 4) if (pixels[i]) count++;
        if (count > most) { most = count; sheet.best = row; }
    }
    return sheet.best;
}

function thumbnail(key) {
    const canvas = el('canvas', { width: 48, height: 56, 'aria-hidden': 'true' });
    const context = canvas.getContext('2d');
    context.imageSmoothingEnabled = false;
    const isBody = key === bodyKey();
    const direction = isBody ? 0 : bestDirection(key);
    // The body is dimmed, so the layer stands out and keeps its position on the character.
    context.globalAlpha = isBody ? 1 : 0.35;
    blit(context, bodyKey(), 0, direction, 24, 54);
    context.globalAlpha = 1;
    if (!isBody) blit(context, key, 0, direction, 24, 54);
    return canvas;
}

function renderList() {
    if (!state) return;
    if (state.mode === 'attacks') { renderMoves(); return; }
    const items = [...rows()].reverse();
    const pending = state.mode === 'game' ? 0 : state.layers.filter(l => l.rule.use === 'unassigned').length;
    $('list-title').textContent = state.mode === 'game' ? 'Layer esportati' : 'Livelli';
    $('pending').hidden = !pending;
    $('pending').textContent = `${pending} da collegare`;
    const shown = new Set([...state.shown, bodyKey()]);
    const scroll = $('layers').scrollTop;
    $('layers').replaceChildren(...items.map(row => el('button', {
        class: `layer${row.key === selected ? ' selected' : ''}${shown.has(row.key) ? ' shown' : ''}`,
        role: 'option', 'aria-selected': row.key === selected, onclick: () => select(row.key),
    }, thumbnail(row.key), el('span', { class: 'text' },
        el('span', { class: 'name', text: row.path }),
        el('span', { class: `summary${row.rule.use === 'unassigned' || row.missing ? ' warn' : ''}`,
            text: row.missing ? 'Manca il PNG: esporta di nuovo' : summary(row.rule) })),
    el('span', { class: 'dot', title: shown.has(row.key) ? 'Visibile nella prova' : 'Non visibile nella prova' }))));
    if (!items.length) {
        $('layers').replaceChildren(el('div', { class: 'empty', text: state.mode === 'game'
            ? 'Nel gioco non c’è ancora nessun layer: collegali in «Livelli» e premi «Esporta nel gioco».'
            : 'Aggiungi un file Aseprite con il pulsante + qui sotto. Ogni livello comparirà in questo elenco.' }));
    }
    $('layers').scrollTop = scroll;
}

function renderFiles() {
    const attacks = state.mode === 'attacks';
    const sources = attacks ? state.attackSources : state.sources;
    $('files').replaceChildren(...sources.map(source => el('div', { class: `file${source.error ? ' bad' : ''}` },
        el('span', { text: source.name, title: [source.path, source.error, ...source.warnings].filter(Boolean).join('\n') }),
        button('close-outline', 'Togli il file (il file resta sul disco)', () => send(attacks ? 'removeAttackFile' : 'removeFile', { source: source.path })))));
    if (!sources.length) $('files').replaceChildren(el('div', { class: 'empty', text: 'Nessun file.' }));
}

function button(name, label, action) {
    const node = el('button', { title: label, 'aria-label': label, onclick: action });
    icon(node, name);
    return node;
}

function chips(title, options, values, change, hint) {
    const box = el('div', { class: 'chips', role: 'group', 'aria-label': title }, ...options.map(([id, label]) =>
        el('button', { 'aria-pressed': values.includes(id), text: label, onclick: () => change(
            options.map(o => o[0]).filter(o => o === id ? !values.includes(id) : values.includes(o))) })));
    return el('div', {}, el('h3', { text: title }), box, hint ? el('p', { class: 'hint', text: hint }) : '');
}

function picker(title, options, values, change, emptyText) {
    const toggle = (id, on) => change(options.map(o => o.id).filter(o => o === id ? on : values.includes(o)));
    const choices = el('div', { class: 'options' });
    const fill = () => choices.replaceChildren(...options
        .filter(o => o.name.toLowerCase().includes(weaponFilter.toLowerCase()))
        .map(o => el('label', {}, el('input', { type: 'checkbox', checked: values.includes(o.id),
            onchange: event => toggle(o.id, event.target.checked) }), `${o.name} · #${o.id}`)));
    fill();
    return el('div', { class: 'picker' }, el('h3', { text: title }),
        el('div', { class: 'picked' }, ...values.map(id => el('button', { title: 'Togli',
            text: `${options.find(o => o.id === id)?.name ?? id} ×`, onclick: () => toggle(id, false) }))),
        values.length ? '' : el('p', { class: 'hint', text: emptyText }),
        el('input', { type: 'search', placeholder: 'Cerca per nome…', value: weaponFilter, 'aria-label': `Cerca in ${title}`,
            oninput: event => { weaponFilter = event.target.value; fill(); } }), choices);
}

function renderInspector() {
    const panel = $('inspector');
    if (state.mode === 'attacks') { renderMove(); return; }
    const row = rows().find(item => item.key === selected);
    if (!row) {
        panel.replaceChildren(el('h2', { text: 'Condizioni' }),
            el('p', { class: 'hint', text: 'Scegli un livello a sinistra per decidere quando si vede.' }));
        return;
    }
    const rule = row.rule;
    const readOnly = state.mode === 'game';
    const change = patch => send('rule', { source: row.source, layer: row.path, rule: { ...rule, ...patch } });
    const content = [el('h2', { text: row.path })];
    if (readOnly) {
        content.push(el('p', { class: 'hint', text: 'Questo è ciò che il gioco carica adesso. Per cambiarlo vai in «Livelli» e riesporta.' }));
    } else {
        content.push(el('p', { class: 'hint', text: `${row.file}${row.visible ? '' : ' · nascosto in Aseprite'}` }));
        content.push(el('label', { class: 'field' }, 'Uso', el('select', {
            onchange: event => {
                const use = event.target.value;
                change({ use, when: use === 'weapon' ? ['riposta'] : use === 'shield' ? ['imbracciato'] : [],
                    slots: [], subtypes: [], items: [], group: '', accessory: false, name: rule.name || row.slug });
            },
        }, ...USES.map(([id, label]) => el('option', { value: id, selected: id === rule.use, text: label })))));
        content.push(el('p', { class: 'hint', text: USE_HELP[rule.use] }));
    }
    const conditional = rule.use === 'weapon' || rule.use === 'shield';
    if (conditional) {
        const test = el('button', { text: 'Prova questa situazione', onclick: () => tryRule(rule) });
        content.push(el('div', { class: `sentence${rule.when.length ? '' : ' warn'}` },
            el('div', { text: sentence(rule) }), rule.when.length ? test : ''));
    }
    if (conditional && !readOnly) {
        content.push(chips('Quando', WHEN[rule.use], rule.when, when => change({ when }),
            rule.use === 'weapon' ? '«Da estrarre»: l’arma selezionata mentre è riposta.' : ''));
        if (rule.use === 'weapon') {
            content.push(chips('Slot', [[1, 'Slot I'], [2, 'Slot II']], rule.slots, slots => change({ slots }),
                rule.slots.length ? '' : 'Nessuno scelto: vale per entrambi.'));
            content.push(chips('Tipi di arma', state.subtypes.map(s => [s, s]), rule.subtypes, subtypes => change({ subtypes }),
                rule.subtypes.length ? '' : 'Nessuno scelto: tutti i tipi.'));
            content.push(picker('Solo queste armi', state.weapons, rule.items, items => change({ items }),
                'Nessuna scelta: tutte. Serve per armi uniche o famiglie.'));
        } else {
            content.push(picker('Solo questi scudi', state.shields, rule.items, items => change({ items }), 'Nessuno scelto: tutti.'));
        }
        content.push(el('label', { class: 'field' }, 'Gruppo di sostituzione', el('input', {
            type: 'text', list: 'groups', value: rule.group, placeholder: 'vuoto: si somma',
            onchange: event => change({ group: event.target.value }),
        })), el('datalist', { id: 'groups' }, ...state.groups.map(group => el('option', { value: group }))));
    }
    if (conditional && !readOnly) {
        content.push(el('label', { class: 'check' }, el('input', { type: 'checkbox', checked: rule.accessory,
            onchange: event => change({ accessory: event.target.checked }) }), 'Accessorio (cinturino, fodero)'),
        el('p', { class: 'hint', text: 'Si vede come gli altri, ma nella vista Armi non conta come disegno.' }));
    }
    if (!readOnly && (conditional || rule.use === 'always')) {
        content.push(el('label', { class: 'field' }, 'Nome nel gioco', el('input', {
            type: 'text', value: rule.name, onchange: event => change({ name: event.target.value.trim() }),
        })));
    }
    const scroll = panel.scrollTop;
    panel.replaceChildren(...content);
    panel.scrollTop = scroll;
}

const tableFilter = { kind: 'missing', text: '' };

/** Equips the row's weapon or shield and shows it on the character. */
function tryRow(row) {
    const next = { ...state.selection };
    if (row.shield) next.shield = row.id;
    else {
        next.first = row.id;
        next.secondSelected = false;
        // Show the pose that exists: in hand when drawn, otherwise put away.
        next.holstered = !row.hand.length;
    }
    send('selection', next);
    send('mode', { mode: 'layers' });
}

function renderRows() {
    const shown = state.coverage.rows.filter(row =>
        (tableFilter.kind === 'all' || (tableFilter.kind === 'generic' ? row.generic : row.missing.length)) &&
        `${row.name} ${row.subtype}`.toLowerCase().includes(tableFilter.text.toLowerCase()));
    const body = shown.map(row => el('tr', { class: 'pick', tabindex: 0, title: 'Prova sul personaggio',
        onclick: () => tryRow(row), onkeydown: event => { if (event.key === 'Enter') tryRow(row); } },
    el('td', { text: `${row.name} · #${row.id}` }),
    el('td', { text: row.subtype }),
    el('td', { text: row.missing.join(', ') || 'niente', class: row.missing.length ? 'flag' : 'none' }),
    el('td', { text: [...new Set([...row.hand, ...row.stowed])].join(', ') || '—', class: 'none' }),
    el('td', { text: row.generic ? 'leggendaria senza aspetto proprio' : '', class: 'flag' })));
    $('rows').replaceChildren(el('p', { class: 'hint', text: `${shown.length} voci. Clic su una riga per provarla.` }),
        shown.length ? el('table', {}, el('thead', {}, el('tr', {},
            ...['Arma o scudo', 'Tipo', 'Manca', 'Livelli che la mostrano', ''].map(text => el('th', { text })))),
        el('tbody', {}, ...body)) : el('p', { class: 'hint', text: 'Niente da segnalare con questo filtro.' }));
}

function renderTable() {
    const { types, rows: all } = state.coverage;
    const cell = (missing, total) => el('td', { text: !missing ? '✓' : missing === total ? 'tutte' : `${missing} su ${total}`,
        class: missing ? 'flag' : 'done' });
    const shields = all.filter(row => row.shield);
    const summary = el('table', { class: 'summary-table' }, el('thead', {}, el('tr', {},
        ...['Manca il disegno per', 'Armi', 'In mano', 'Riposta I', 'Riposta II'].map(text => el('th', { text })))),
    el('tbody', {}, ...types.map(t => el('tr', {}, el('td', { text: t.subtype }), el('td', { text: String(t.total) }),
        cell(t.hand, t.total), cell(t.stowed1, t.total), cell(t.stowed2, t.total)))));
    const missingShields = shields.filter(row => row.missing.length).length;
    const filters = el('div', { class: 'chips' }, ...[['missing', 'Da disegnare'], ['generic', 'Leggendarie senza aspetto'], ['all', 'Tutte']]
        .map(([kind, text]) => el('button', { text, 'aria-pressed': tableFilter.kind === kind,
            onclick: () => { tableFilter.kind = kind; renderTable(); } })));
    const search = el('input', { type: 'search', placeholder: 'Cerca per nome o tipo…', value: tableFilter.text,
        'aria-label': 'Cerca armi', oninput: event => { tableFilter.text = event.target.value; renderRows(); } });
    $('table').replaceChildren(summary,
        el('p', { class: 'hint', text: `Scudi senza disegno: ${missingShields} su ${shields.length}. Gli accessori non contano come disegno dell’arma.` }),
        el('div', { class: 'table-tools' }, filters, search), el('div', { id: 'rows' }));
    renderRows();
}

// --- attacks (read only) -----------------------------------------------------

const seconds = updates => `${(updates / 60).toFixed(2)} s`;
const frameAdvice = move => move.heavy && (move.pause ?? 60) >= 24 ? 6 : 4;
const moveKey = (type, move) => `${type.subtype}/${move.id}`;
const allMoves = () => state.attacks.flatMap(type => type.moves.map(move => ({ type, move, key: moveKey(type, move) })));
const current = () => allMoves().find(item => item.key === selected);
const animationOf = key => state.animations.find(a => a.moves.includes(key));
const clipOf = key => state.clips.find(c => c.key === key);
/** The clip of the selected move, or null. */
const playingClip = () => {
    const animation = animationOf(selected);
    return animation ? { animation, clip: clipOf(animation.key) } : null;
};

/** Which frame of a clip is on screen after a number of game updates; the clip loops with a short rest. */
function clipFrame(clip, updates) {
    let time = updates % (clip.updates.reduce((a, b) => a + b, 0) + 20);
    for (let i = 0; i < clip.frames; i++) {
        if (time < clip.updates[i]) return i;
        time -= clip.updates[i];
    }
    return -1;
}

/** The game's composition while attacking: walking legs, then the attack sheets with their own clock. */
function drawAttack() {
    const playing = playingClip();
    const canvas = $('stage');
    if (!playing?.clip) return;
    const { animation, clip } = playing;
    const cellWidth = Math.max(96, clip.width), cellHeight = Math.max(96, clip.height), feet = cellHeight - 18;
    const columns = 2;
    const view = $('viewport');
    if (fitted) zoom = Math.max(1, Math.min(8, Math.floor(Math.min((view.clientWidth - 40) / (cellWidth * columns), (view.clientHeight - 40) / (cellHeight * 2)))));
    canvas.width = cellWidth * columns;
    canvas.height = cellHeight * 2;
    canvas.style.width = `${canvas.width * zoom}px`;
    canvas.style.height = `${canvas.height * zoom}px`;
    $('directions').style.gridTemplateColumns = 'repeat(2, 1fr)';
    const context = canvas.getContext('2d');
    context.imageSmoothingEnabled = false;
    const index = clipFrame(clip, tick);
    const walk = walking ? Math.floor(tick / Math.max(1, Math.round(state.frameMs * 60 / 1000))) % 5 : 0;
    const body = images.get('body');
    for (let direction = 0; direction < 4; direction++) {
        const x = (direction % columns) * cellWidth + cellWidth / 2;
        const y = Math.floor(direction / columns) * cellHeight + feet;
        if (!body?.image.naturalWidth) continue;
        if (index < 0) { blit(context, 'body', walk, direction, x, y); continue; }
        // Only the legs of the walking body stay: its bottom rows.
        context.drawImage(body.image, walk * 50, direction * 60 + 60 - animation.legs, 50, animation.legs,
            x - 25, y - animation.legs, 50, animation.legs);
        for (const prefix of walking ? ['att:'] : ['still:', 'att:']) {
            const sheet = images.get(prefix + clip.key);
            if (!sheet?.image.naturalWidth) continue;
            context.drawImage(sheet.image, index * clip.width, direction * clip.height, clip.width, clip.height,
                x - clip.width / 2, y - clip.height + sheet.dy, clip.width, clip.height);
        }
    }
    $('zoom-label').textContent = `${zoom}×`;
}
/** How long the strike lasts: the pause before the next one, or all its repetitions. */
const length = move => Math.max(move.pause ?? 0, (move.impact ?? 0) + (move.repeats - 1) * move.repeatDelayMs * 60 / 1000, 1);

function renderMoves() {
    $('list-title').textContent = 'Mosse';
    $('pending').hidden = false;
    const without = allMoves().filter(m => !animationOf(m.key)).length;
    $('pending').hidden = !without;
    $('pending').textContent = `${without} senza animazione`;
    const scroll = $('layers').scrollTop;
    $('layers').replaceChildren(...state.attacks.flatMap(type => [
        el('div', { class: 'group' }, el('span', { text: type.subtype }), el('span', { class: 'muted', text: `${type.weaponCount} armi` })),
        ...type.moves.map(move => el('button', {
            class: `move${moveKey(type, move) === selected ? ' selected' : ''}`, role: 'option',
            'aria-selected': moveKey(type, move) === selected, onclick: () => select(moveKey(type, move)),
        }, el('span', { class: 'name', text: move.label }),
        el('span', { class: 'summary', text: `${animationOf(moveKey(type, move)) ? '● ' : ''}${move.skill ?? `Abilità ${move.skillId} mancante`}` }))),
    ]));
    $('layers').scrollTop = scroll;
}

/** The whole combo of the selected type, every strike on the same time scale. */
function renderTimeline() {
    const item = current();
    if (!item) { $('table').replaceChildren(el('p', { class: 'hint', text: 'Nessuna arma con un attacco.' })); return; }
    const { type } = item;
    const scale = Math.max(...type.moves.map(length));
    const percent = value => `${Math.min(100, value / scale * 100)}%`;
    const rows = type.moves.map(move => {
        const track = el('div', { class: 'track' });
        const bar = el('div', { class: `bar${move.heavy ? ' heavy' : ''}` });
        bar.style.width = percent(length(move));
        track.append(bar);
        for (let hit = 0; move.impact !== null && hit < move.repeats; hit++) {
            const mark = el('div', { class: 'impact', title: `Colpo ${hit + 1}` });
            mark.style.left = percent(move.impact + hit * move.repeatDelayMs * 60 / 1000);
            track.append(mark);
        }
        return el('button', { class: `strike${moveKey(type, move) === selected ? ' selected' : ''}`, onclick: () => select(moveKey(type, move)) },
            el('span', { class: 'name', text: move.label }), track,
            el('span', { class: 'muted', text: move.pause === null ? 'formula' : seconds(length(move)) }));
    });
    const playing = playingClip();
    if (playing?.clip) {
        const track = el('div', { class: 'track frames' });
        let at = 0;
        playing.clip.updates.forEach((updates, index) => {
            const cell = el('div', { class: 'frame', text: String(index + 1), title: `${updates} aggiornamenti` });
            cell.style.left = percent(at);
            cell.style.width = percent(updates);
            track.append(cell);
            at += updates;
        });
        rows.push(el('div', { class: 'strike selected' }, el('span', { class: 'name', text: 'Disegno' }), track,
            el('span', { class: 'muted', text: seconds(at) })));
    }
    const warnings = type.different.length
        ? [el('p', { class: 'sentence warn', text: `Usano una sequenza diversa dalle altre ${type.subtype}: ${list(type.different)}.` })] : [];
    $('table').replaceChildren(el('div', { class: 'timeline' }, ...rows),
        el('p', { class: 'hint', text: 'Barra: tempo prima del colpo successivo. Segno chiaro: quando il colpo va a segno.' }),
        ...warnings);
}

function animationFields(type, move) {
    const key = moveKey(type, move);
    const animation = animationOf(key);
    const clip = animation && clipOf(animation.key);
    const assign = (moves, value) => send('assign', { moves, clip: value });
    const name = c => c.tag ? `${c.tag} — ${c.file}` : c.file;
    const fields = [el('h3', { text: 'Animazione' }), el('label', { class: 'field' }, 'Disegno', el('select', {
        onchange: event => assign([key], event.target.value),
    }, el('option', { value: '', text: 'Nessuna' }),
    ...state.clips.map(c => el('option', { value: c.key, selected: animation?.key === c.key, text: name(c) }))))];
    if (!state.clips.length) fields.push(el('p', { class: 'hint', text: 'Aggiungi un file Aseprite d’attacco qui a sinistra, in basso.' }));
    if (!animation) {
        fields.push(el('p', { class: 'sentence warn', text: 'Senza animazione: in gioco si vede il foglio arma generico.' }),
            el('p', { class: 'hint', text: `Proposta: ${frameAdvice(move)} fotogrammi per direzione, con busto, braccia e arma.` }));
        return fields;
    }
    if (!clip) return [...fields, el('p', { class: 'sentence warn', text: 'Il file o il tag non si trova più.' })];
    const total = clip.updates.reduce((a, b) => a + b, 0);
    if (move.pause !== null && total > length(move)) {
        fields.push(el('p', { class: 'sentence warn', text: `Dura ${total} agg., ma il colpo successivo parte dopo ${Math.round(length(move))}: verrà tagliata.` }));
    }
    const others = type.moves.filter(m => !m.heavy && !move.heavy).map(m => moveKey(type, m));
    if (others.length > 1) fields.push(el('button', { class: 'wide', text: 'Usa per tutti i leggeri', onclick: () => assign(others, animation.key) }));
    fields.push(el('label', { class: 'field' }, `Gambe che camminano: ${animation.legs} px`, el('input', {
        type: 'range', min: 0, max: 40, value: animation.legs,
        onchange: event => send('animation', { clip: animation.key, legs: Number(event.target.value) }),
    })));
    fields.push(el('h3', { text: 'Livelli del disegno' }), ...clip.layers.map(layer => el('label', { class: 'field' }, layer, el('select', {
        onchange: event => send('animation', { clip: animation.key, layer, role: event.target.value }),
    }, ...[['sempre', 'Sempre'], ['fermo', 'Solo da fermo'], ['ignora', 'Ignora']].map(([value, text]) =>
        el('option', { value, text, selected: (animation.roles[layer] ?? 'sempre') === value }))))));
    return fields;
}

function renderMove() {
    const panel = $('inspector');
    const item = current();
    if (!item) { panel.replaceChildren(el('h2', { text: 'Mossa' })); return; }
    const { type, move } = item;
    const sharing = state.attacks.filter(other => other !== type && other.moves.some(m => m.skillId === move.skillId))
        .map(other => other.subtype);
    const fact = (label, value) => el('div', { class: 'fact' }, el('span', { text: label }), el('strong', { text: value }));
    panel.replaceChildren(
        el('h2', { text: `${type.subtype} · ${move.label}` }),
        ...animationFields(type, move),
        el('h3', { text: 'Abilità' }),
        fact(move.skill ?? 'Mancante', `#${move.skillId}`),
        sharing.length ? el('p', { class: 'hint', text: `La usa anche: ${sharing.join(', ')}. Cambiarne i tempi li cambia per tutti.` }) : '',
        el('h3', { text: 'Tempi' }),
        fact('Va a segno dopo', move.impact === null ? '—' : `${move.impact} agg. (${seconds(move.impact)})`),
        fact('Prossimo colpo dopo', move.pause === null ? 'formula' : `${move.pause} agg. (${seconds(move.pause)})`),
        move.repeats > 1 ? fact('Colpi ripetuti', `${move.repeats}, ogni ${move.repeatDelayMs} ms`) : '',
        el('h3', { text: 'Armi' }),
        fact('Con questa mossa', `${move.weapons} di ${type.weaponCount}`));
}

function select(key) {
    selected = key;
    weaponFilter = '';
    tick = 0;
    if (state.mode === 'attacks') { render(); return; }
    renderList();
    renderInspector();
    draw();
}

function render() {
    const coverage = state.mode === 'coverage';
    const attacks = state.mode === 'attacks';
    const stage = !coverage && !attacks;
    for (const tab of document.querySelectorAll('[data-mode]')) {
        tab.classList.toggle('active', tab.dataset.mode === state.mode);
        tab.setAttribute('aria-selected', tab.dataset.mode === state.mode);
    }
    if (attacks) {
        if (!current()) selected = (allMoves().find(m => m.type.subtype === 'sword') ?? allMoves()[0])?.key ?? null;
    } else if (!rows().some(row => row.key === selected)) {
        const first = [...rows()].reverse().find(row => row.rule.use === 'unassigned') ?? rows()[rows().length - 1];
        selected = first?.key ?? null;
    }
    const equipment = [['first', state.weapons, 'Nessuna arma'], ['second', state.weapons, 'Nessuna arma'],
        ['shield', state.shields, 'Nessuno']];
    for (const [id, options, none] of equipment) {
        $(id).replaceChildren(el('option', { value: '', text: none }),
            ...options.map(o => el('option', { value: o.id, text: `${o.name} · #${o.id}` })));
        $(id).value = state.selection[id] ?? '';
    }
    for (const slot of document.querySelectorAll('[data-slot]')) {
        const active = Number(slot.dataset.slot) === (state.selection.secondSelected ? 2 : 1);
        slot.setAttribute('aria-pressed', active);
        slot.textContent = `${state.selection.holstered ? 'Seleziona' : 'Impugna'} ${slot.dataset.slot === '1' ? 'I' : 'II'}`;
    }
    $('holster').setAttribute('aria-pressed', state.selection.holstered);
    $('profile').textContent = state.profile;
    $('save').disabled = !state.dirty;
    $('export').disabled = !state.canEdit || !state.layers.some(l => !['unassigned', 'ignore', 'body'].includes(l.rule.use));
    const message = state.message ?? (state.warnings.length ? { ok: false, text: state.warnings.join('\n') } : null);
    $('notice').hidden = !message;
    $('notice').className = message?.ok ? 'ok' : '';
    $('notice').textContent = message?.text ?? '';
    const preview = stage || (attacks && !!playingClip()?.clip);
    $('viewport').hidden = !preview;
    $('table').hidden = stage;
    $('table').classList.toggle('below', attacks && preview);
    $('walking').hidden = !(attacks && preview);
    $('contextbar').hidden = attacks;
    $('stage-title').textContent = attacks ? 'Combo e tempi' : coverage ? 'Cosa manca da disegnare'
        : state.mode === 'game' ? 'Come appare in gioco' : 'Anteprima del disegno';
    $('stage-subtitle').textContent = attacks ? 'Abilità e tempi sono in sola lettura'
        : coverage ? 'Secondo le condizioni attuali dei livelli'
        : `${state.shown.length} ${state.shown.length === 1 ? 'livello' : 'livelli'} sul corpo`;
    $('solo').hidden = !stage;
    for (const id of ['play', 'step', 'zoom-in', 'zoom-out', 'zoom-label']) $(id).hidden = !preview;
    $('notes').hidden = !stage;
    $('notes').replaceChildren(...state.notes.map(text => el('div', { text })));
    $('status').textContent = state.dirty ? 'Modifiche non salvate' : 'Salvato';
    renderList();
    renderFiles();
    renderInspector();
    if (coverage) renderTable();
    else if (attacks) { renderTimeline(); drawAttack(); }
    else draw();
}

// --- events ------------------------------------------------------------------

function equip(patch) { send('selection', { ...state.selection, ...patch }); }
for (const id of ['first', 'second', 'shield']) $(id).addEventListener('change', e => equip({ [id]: Number(e.target.value) || null }));
for (const slot of document.querySelectorAll('[data-slot]')) slot.addEventListener('click', () => equip({ secondSelected: slot.dataset.slot === '2' }));
$('holster').addEventListener('click', () => equip({ holstered: !state.selection.holstered }));
for (const tab of document.querySelectorAll('[data-mode]')) tab.addEventListener('click', () => { selected = null; send('mode', { mode: tab.dataset.mode }); });
for (const [id, type] of [['save', 'save'], ['export', 'export'], ['reload', 'reload'], ['add-file', 'addFile']]) $(id).addEventListener('click', () => send(type, type === 'addFile' ? { attack: state.mode === 'attacks' } : {}));
$('solo').addEventListener('click', () => { solo = !solo; $('solo').setAttribute('aria-pressed', solo); draw(); });
$('play').addEventListener('click', () => { playing = !playing; animate(); });
$('step').addEventListener('click', () => { playing = false; animate(); if (state.mode === 'attacks') { tick += 2; drawAttack(); } else { frame = (frame + 1) % 5; draw(); } });
$('walking').addEventListener('click', () => { walking = !walking; $('walking').setAttribute('aria-pressed', walking); drawAttack(); });
const redraw = () => state?.mode === 'attacks' ? drawAttack() : draw();
const rezoom = delta => { fitted = false; zoom = Math.min(10, Math.max(1, zoom + delta)); redraw(); };
$('zoom-in').addEventListener('click', () => rezoom(1));
$('zoom-out').addEventListener('click', () => rezoom(-1));
new ResizeObserver(() => { if (fitted && state) redraw(); }).observe($('viewport'));
$('zoom-label').addEventListener('click', () => { fitted = true; redraw(); });
$('viewport').addEventListener('wheel', e => { e.preventDefault(); rezoom(e.deltaY < 0 ? 1 : -1); }, { passive: false });
document.addEventListener('keydown', e => {
    if (e.ctrlKey && e.key.toLowerCase() === 's') { e.preventDefault(); send('save'); return; }
    if ((e.key === 'ArrowUp' || e.key === 'ArrowDown') && !e.target.closest('input,select') && state) {
        const items = state.mode === 'attacks' ? allMoves() : [...rows()].reverse();
        const next = items[items.findIndex(i => i.key === selected) + (e.key === 'ArrowUp' ? -1 : 1)];
        if (next) { e.preventDefault(); select(next.key); }
    }
});

for (const node of document.querySelectorAll('[data-icon]')) icon(node, node.dataset.icon);
host.addEventListener('message', event => {
    const data = event.data;
    if (data.sheets) load(data.sheets);
    const restart = !state || state.frameMs !== data.frameMs;
    state = data;
    render();
    if (restart) animate();
});
send('ready');
