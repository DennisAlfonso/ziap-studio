'use strict';
// La pagina riceve l'istantanea già risolta e la disegna. Tutto il testo del progetto passa da textContent.
const TABS = [['general', 'Generale'], ['progression', 'Progressione'], ['hex', 'Hex'], ['skills', 'Abilità di classe'],
    ['states', 'Stati associati'], ['balance', 'Bilanciamento']];
const PROVENANCE = { data: 'Dati', param: 'Parametro plugin', derived: 'Derivato', code: 'Codice', descriptive: 'Descrittivo',
    obsolete: 'Obsoleto', unverified: 'Non certo' };
const NEXT = { editable: 'Modificabile', protected: 'Baseline bloccata', readOnly: 'Sola lettura' };
const MODEL = { M0: 'M0', B2: 'B2', Plugin: 'Plugin', Formula: 'Formula', None: 'Nessun colpo' };

const host = window.chrome?.webview;
const ui = { workspace: null, classId: 0, tab: 'general', ability: {}, draft: new Map(), plan: null, editor: { dirty: false, files: [], canUndo: false, canRedo: false }, mode: 'offense', timer: 0 };
const $ = id => document.getElementById(id);

function el(tag, attributes, ...children) {
    const node = document.createElement(tag);
    for (const [key, value] of Object.entries(attributes || {})) {
        if (value === null || value === undefined || value === false) continue;
        if (key === 'class') node.className = value;
        else if (key === 'text') node.textContent = value;
        else if (key === 'onclick') node.addEventListener('click', value);
        else node.setAttribute(key, value === true ? '' : value);
    }
    node.append(...children.flat(Infinity).filter(child => child !== null && child !== undefined && child !== false));
    return node;
}
const chip = (kind, text) => el('span', { class: 'chip ' + kind, text });
// Stato di una baseline: ciò che il servizio applica davvero, non una promessa.
function baselineChips(name) {
    const status = ui.workspace.baselines.find(entry => entry.name === name);
    if (!status) return [chip('protected', `Baseline ${name}`)];
    return [
        chip(status.locked ? 'protected' : 'unverified', `Baseline ${name} · ${status.locked ? 'bloccata' : 'SBLOCCATA'}`),
        chip(status.enforced ? 'data' : 'unverified', status.enforced ? 'Protezione applicata dal servizio' : 'Protezione solo informativa'),
        status.misaligned ? chip('unverified', 'Disco diverso dalla baseline approvata') : status.fingerprintsKnown ? chip('data', 'Disco = baseline approvata') : chip('descriptive', 'Allineamento non verificabile'),
        status.unsavedChanges ? chip('unverified', 'Modifica non salvata') : null,
    ];
}
const cls = () => ui.workspace.classes.find(entry => entry.id === ui.classId) || ui.workspace.classes[0];

// ---- Modifica -------------------------------------------------------------------------------------
const same = (a, b) => a === b || (a !== '' && b !== '' && !Number.isNaN(Number(a)) && Number(a) === Number(b));
function control(f) {
    const e = f.edit;
    const editable = f.nextPhase === 'editable';
    const current = ui.draft.has(e.key) ? ui.draft.get(e.key) : e.value;
    let input;
    if (e.control === 'select' || e.control === 'boolean') {
        const options = e.control === 'boolean' ? [['true', 'Sì'], ['false', 'No']] : e.options.map(option => [option.value, option.label]);
        input = el('select', { 'aria-label': f.label }, options.map(([value, label]) => el('option', { value, text: label, selected: String(value).toLowerCase() === String(current).toLowerCase() })));
    } else if (e.control === 'stateIds' || e.control === 'numbers') {
        input = el('input', { type: 'text', value: current, 'aria-label': f.label, title: e.control === 'stateIds' ? 'Numeri di stato separati da virgola' : 'Valori separati da virgola' });
    } else {
        input = el('input', { type: 'number', value: current, step: e.step, min: e.min, max: e.max, 'aria-label': f.label });
    }
    input.disabled = !editable;
    input.addEventListener(input.tagName === 'SELECT' ? 'change' : 'input', event => setDraft(e.key, event.target.value, e.value));
    const changed = ui.draft.has(e.key);
    return el('div', { class: 'edit' + (changed ? ' changed' : '') }, input, e.unit ? el('span', { class: 'unit', text: e.unit }) : null,
        changed ? chip('modified', 'Bozza (non applicata)') : null,
        e.modified ? chip('modified', 'Applicato in memoria, non salvato') : null,
        e.modified ? el('span', { class: 'unit', text: `su disco: ${e.original}${e.unit ? ' ' + e.unit : ''}` }) : null,
        el('span', { class: 'error', 'data-err': e.key, hidden: true }));
}
function setDraft(key, value, original) {
    ui.message = '';
    if (same(value, original)) ui.draft.delete(key); else ui.draft.set(key, value);
    clearTimeout(ui.timer);
    ui.timer = setTimeout(requestPlan, 250);
    renderDraft();
}
function requestPlan() {
    if (ui.draft.size === 0) { ui.plan = null; renderDraft(); return; }
    host?.postMessage({ type: 'plan', changes: [...ui.draft].map(([key, value]) => ({ key, value })) });
}
function showErrors() {
    document.querySelectorAll('[data-err]').forEach(node => { node.hidden = true; node.textContent = ''; });
    for (const item of ui.plan?.items || []) {
        if (item.valid) continue;
        const node = document.querySelector(`[data-err="${CSS.escape(item.key)}"]`);
        if (node) { node.hidden = false; node.textContent = item.error; }
    }
}
// Anteprima semantica prima/dopo: nulla è scritto finché non si applica, e nulla è salvato finché non si salva.
function renderDraft() {
    const panel = $('draft');
    panel.hidden = ui.draft.size === 0;
    if (ui.draft.size === 0) { panel.replaceChildren(); return; }
    const plan = ui.plan;
    panel.replaceChildren(...[
        el('h2', {}, `Bozza: ${ui.draft.size} ${ui.draft.size === 1 ? 'modifica' : 'modifiche'}`, chip('unverified', 'bozza: non ancora applicata, non salvata')),
        plan ? [el('div', { class: 'table-scroll' }, el('table', {},
            el('thead', {}, el('tr', {}, ['Campo', 'Record', 'Prima', 'Dopo', 'Note'].map(text => el('th', { text })))),
            el('tbody', {}, plan.items.map(item => el('tr', { class: item.valid ? null : 'row-error' },
                el('td', { text: item.label }), el('td', { text: item.record }), el('td', { text: item.before }), el('td', { text: item.after }),
                el('td', {}, item.valid ? null : item.error,
                    item.baselines.length ? ` Baseline: ${item.baselines.join(', ')}.` : null,
                    item.sharedWith.length ? el('span', { class: 'shared', text: `Stato condiviso: vale anche per ${item.sharedWith.join('; ')}.` }) : null)))))),
            el('p', { class: 'muted', text: `File coinvolti: ${plan.files.join(', ') || '—'} · Record: ${plan.records.join('; ') || '—'}` +
                (plan.baselines.length ? ` · Baseline coinvolte: ${plan.baselines.join(', ')}` : '') + ` · ${plan.message}` })]
            : el('p', { class: 'muted', text: 'Verifica in corso…' }),
        el('div', { class: 'actions' },
            el('button', { class: 'primary', text: 'Applica (un solo Annulla)', disabled: !plan?.canApply, onclick: applyDraft }),
            el('button', { text: 'Scarta la bozza', onclick: () => { ui.draft.clear(); ui.plan = null; render(); } }))].flat(Infinity).filter(Boolean));
    const apply = panel.querySelector('button.primary');
    if (apply) apply.disabled = !plan?.canApply;
    showErrors();
}
function applyDraft() {
    const label = ui.draft.size === 1 ? 'Modifica di ' + (ui.plan?.items[0]?.label || 'un campo') : `Modifica di ${ui.draft.size} campi`;
    host?.postMessage({ type: 'apply', changes: [...ui.draft].map(([key, value]) => ({ key, value })), label });
}
function editorBar() {
    const e = ui.editor;
    $('undo').disabled = !e.canUndo;
    $('redo').disabled = !e.canRedo;
    $('undo').title = e.undoLabel ? 'Annulla: ' + e.undoLabel : 'Niente da annullare';
    $('redo').title = e.redoLabel ? 'Ripeti: ' + e.redoLabel : 'Niente da ripetere';
    $('save').disabled = !e.dirty;
    $('mode').textContent = e.dirty ? 'MODIFICHE NON SALVATE: ' + e.files.join(', ') : 'MODIFICABILE';
}

function field(f) {
    const value = el('div', { class: 'value' }, f.edit ? control(f) : (f.value === '' ? '—' : f.value));
    if (f.edit) value.append(el('span', { class: 'note', text: `Valore attuale: ${f.value}` }));
    if (f.source) value.append(el('span', { class: 'source', text: f.source }));
    if (f.note) value.append(el('span', { class: 'note', text: f.note }));
    if (f.precedence.length > 1) {
        value.append(el('details', {}, el('summary', { text: 'Ordine di precedenza' }), el('ol', {}, f.precedence.map(step =>
            el('li', { class: step.wins ? 'wins' : null, text: `${step.source}: ${step.value ?? 'assente'}${step.wins ? ' ← vince' : ''}` })))));
    }
    return el('div', { class: 'field' + (f.unused && !f.edit ? ' unused' : '') },
        el('div', { class: 'label', text: f.label }), value,
        el('div', { class: 'chips' }, chip(f.provenance, PROVENANCE[f.provenance] || f.provenance), f.unused ? chip('unverified', 'Ignorato dal gioco') : null, !f.unused && f.precedence.length > 1 ? chip('editable', 'Valore attivo') : null,
            chip(f.nextPhase, NEXT[f.nextPhase])));
}
const rules = list => list.map(rule => el('p', { class: 'rule' }, el('strong', { text: rule.title + '. ' }), rule.text,
    el('small', { text: rule.consumer })));
const uses = list => list.length === 0 ? el('p', { class: 'muted', text: 'Nessun riferimento trovato nei dati.' })
    : el('ul', { class: 'uses' }, list.map(use => el('li', { text: `${use.kind} #${use.id} «${use.name}» ${use.relation} · ${use.how}` })));

function heading(current, title) {
    return el('div', { class: 'lead' }, el('h1', { text: title }), el('span', { class: 'muted', text: 'Classe #' + current.id }));
}

function general(current) {
    return [heading(current, current.name), current.general.map(field)];
}

function progression(current) {
    const p = current.progression;
    return [heading(current, 'Progressione di ' + current.name), el('p', { class: 'muted', text: p.note }),
        el('div', { class: 'table-scroll' }, el('table', {},
            el('thead', {}, el('tr', {}, el('th', { text: 'Parametro' }), p.levels.map(level => el('th', { class: 'number', text: 'Lv ' + level })))),
            el('tbody', {}, p.curves.map(curve => el('tr', {}, el('td', { text: curve.label }),
                curve.values.map(value => el('td', { class: 'number', text: value }))))))),
        p.fields.map(field)];
}

// I testi arrivano già tradotti; i valori delle macro li calcola il gioco (FHD_DescriptionSync), non Studio.
function description(text) {
    const parts = text.split(/(\{\{fhd:[^}]+\}\})/);
    return [el('p', { class: 'description' }, parts.map(part => part.startsWith('{{fhd:')
        ? el('span', { class: 'macro', title: 'Valore calcolato dal gioco: ' + part, text: part.slice(6, -2) }) : part)),
        parts.length > 1 ? el('p', { class: 'muted', text: 'Le etichette tratteggiate sono macro {{fhd:…}}: il gioco le sostituisce con i valori, Studio non esegue il plugin.' }) : null];
}

// Sblocco intenzionale: elenca i record e le altre baseline che li condividono, poi chiede conferma nella pagina.
function unlockPanel(name) {
    const status = ui.workspace.baselines.find(entry => entry.name === name);
    if (!status) return null;
    if (!status.locked) {
        return el('div', { class: 'card' }, el('header', {}, el('strong', { text: `Baseline ${name} sbloccata` }),
            el('button', { text: 'Ribloccala', onclick: () => host?.postMessage({ type: 'relock', baselines: [name] }) })),
            el('p', { class: 'muted', text: 'Lo sblocco vale fino al riblocco o alla chiusura del progetto. Per modificare un record condiviso vanno sbloccate tutte le baseline che lo proteggono.' }));
    }
    const shared = status.members.map(key => ({ key, others: ui.workspace.baselines.filter(other => other.name !== name && other.members.includes(key)).map(other => other.name) }));
    return el('details', { class: 'card' }, el('summary', { text: 'Sblocca la baseline…' }),
        el('p', { class: 'rule', text: `Sbloccare ${name} consente di modificare questi record: ${status.members.map(key => key.replace(':', ' ')).join(', ')}.` }),
        shared.some(entry => entry.others.length) ? el('p', { class: 'rule', text: 'Alcuni sono protetti anche da altre baseline, che restano bloccate: ' +
            shared.filter(entry => entry.others.length).map(entry => `${entry.key.replace(':', ' ')} (${entry.others.join(', ')})`).join('; ') + '.' }) : null,
        el('p', { class: 'rule', text: 'Il valore approvato non cambia da solo: dopo la modifica la baseline risulterà disallineata finché non viene approvata di nuovo.' }),
        el('button', { class: 'primary', text: `Confermo: sblocca ${name}`, onclick: () => host?.postMessage({ type: 'unlock', baselines: [name], confirmed: true }) }));
}

function ability(current, a) {
    const summary = [['Modello', MODEL[a.damageModel] || a.damageModel], ['Danno diretto', a.damageSummary], ['Costo', a.costSummary],
        ['Ricarica', a.cooldownSummary], ['Periodico', a.dotSummary]];
    return [
        el('div', { class: 'lead' }, el('h1', { text: a.name }),
            el('span', { class: 'muted', text: `#${a.id} · ${a.isHex ? 'Hex' : 'Classe'} · slot ${a.slot}` }),
            a.baseline ? baselineChips(a.baseline) : null),
        a.baseline ? unlockPanel(a.baseline) : null,
        a.description ? description(a.description) : null,
        el('div', { class: 'summary' }, summary.concat([['Impatti configurati', a.impactSummary]]).map(([label, value]) => el('div', {}, el('span', { text: label }), el('strong', { text: value })))),
        a.sections.map(section => [el('h3', { text: section.title }), section.fields.map(field)]),
        el('h3', { text: 'Effetti e stati' }),
        a.effects.length === 0 ? el('p', { class: 'muted', text: 'Nessuno stato collegato nei dati o nel contratto.' }) : a.effects.map(effectCard),
        a.rules.length ? [el('h3', { text: 'Regole scritte nel codice' }), rules(a.rules)] : null,
        a.unresolved.length ? [el('h3', { text: 'Dipendenze non risolte' }), a.unresolved.map(text => el('p', { class: 'rule', text }))] : null,
        el('h3', { text: 'Usata da' }), uses(a.usedBy),
        el('h3', { text: 'Nota originale' }), el('pre', { text: a.rawNote })
    ];
}

function effectCard(effect) {
    return el('div', { class: 'card' },
        el('header', {}, el('strong', { text: `${effect.stateName} (${effect.stateId})` }), chip('derived', effect.relation),
            effect.target !== '—' ? chip('data', effect.target) : null,
            el('button', { onclick: () => showState(effect.stateId), text: 'Apri lo stato' })),
        el('p', { class: 'muted', text: effect.how }),
        effect.fields.map(field));
}

function showState(id) {
    ui.tab = 'states';
    render();
    $('state-' + id)?.scrollIntoView();
}

function states(current) {
    const linked = ui.workspace.states.filter(state => current.stateIds.includes(state.id));
    return [heading(current, 'Stati associati a ' + current.name),
        linked.length === 0 ? el('p', { class: 'empty', text: 'Nessuna abilità di questa classe è collegata a uno stato.' }) : null,
        linked.map(state => el('div', { class: 'card', id: 'state-' + state.id },
            el('header', {}, el('strong', { text: `${state.name} (${state.id})` }),
                state.baselines.length ? chip('protected', 'Baseline: ' + state.baselines.join(', ')) : null,
                state.baselines.length && ui.workspace.baselines.some(b => state.baselines.includes(b.name) && !b.locked) ? chip('unverified', 'almeno una sbloccata') : null),
            state.fields.map(field),
            state.rules.length ? [el('h3', { text: 'Regole nel codice' }), rules(state.rules)] : null,
            el('h3', { text: 'Usato da' }), uses(state.usedBy),
            el('details', {}, el('summary', { text: 'Nota originale' }), el('pre', { text: state.rawNote }))))];
}

function balance(current) {
    if (current.abilities.length === 0) return [heading(current, 'Bilanciamento di ' + current.name), placeholders(current)];
    return [heading(current, 'Bilanciamento di ' + current.name),
        el('div', { class: 'mode', role: 'group', 'aria-label': 'Modalità' },
            [['offense', 'Offensiva'], ['sustain', 'Sostenibilità']].map(([id, label]) => el('button', {
                'aria-pressed': String(ui.mode === id), text: label, onclick: () => { ui.mode = id; render(); } }))),
        el('p', { class: 'muted', text: ui.workspace.referenceMessage + ' · Studio mostra coefficienti e precedenze, non calcola danni.' }),
        ui.mode === 'sustain' ? sustain(current) : offense(current)];
}

function offense(current) {
    return [el('div', { class: 'table-scroll' }, el('table', {},
        el('thead', {}, el('tr', {}, ['Abilità', 'Modello', 'Danno diretto', 'Periodico', 'Impatti configurati', 'Costo', 'Ricarica', 'Baseline'].map(text => el('th', { text })))),
        el('tbody', {}, current.abilities.map(a => el('tr', {},
            el('td', {}, el('button', { onclick: () => open(a), text: a.name })),
            el('td', { text: MODEL[a.damageModel] || a.damageModel }), el('td', { text: a.damageSummary }), el('td', { text: a.dotSummary }),
            el('td', { text: a.impactSummary }), el('td', { text: a.costSummary }),
            el('td', { text: a.cooldownSummary }), el('td', { text: baselineLabel(a.baseline) })))))),
        el('p', { class: 'muted', text: 'Gli impatti sono quelli configurati nei dati: quanti ne riceva un bersaglio dipende da bersagli, distribuzione, evasione e immunità.' })];
}

// Recuperi, sacrifici, conversioni, immunità e potenziamenti, ciascuno con il suo momento. Sono valori configurati: non si sommano.
function sustain(current) {
    const rows = current.abilities.flatMap(a => (a.sustain || []).map(item => ({ a, item })));
    return [el('p', { class: 'muted', text: 'Ogni voce dice quando agisce: al lancio, per impatto riuscito, al secondo o in reazione. Sono valori configurati, non risultati garantiti: Studio non li somma.' }),
        rows.length === 0 ? el('p', { class: 'empty', text: 'Nessuna abilità di questa classe ha recuperi, sacrifici, conversioni, immunità o potenziamenti configurati.' })
            : el('div', { class: 'table-scroll' }, el('table', {},
                el('thead', {}, el('tr', {}, ['Abilità', 'Categoria', 'Quando', 'Voce', 'Valore', 'Origine'].map(text => el('th', { text })))),
                el('tbody', {}, rows.map(({ a, item }) => el('tr', {},
                    el('td', {}, el('button', { onclick: () => open(a), text: a.name }), a.noOffensiveHit ? el('div', { class: 'timing', text: 'Nessun colpo offensivo' }) : null),
                    el('td', { text: item.category }), el('td', { text: item.timing }), el('td', { text: item.field.label }),
                    el('td', { text: item.field.value }), el('td', { class: 'timing', text: item.field.source })))))),
        el('p', { class: 'muted', text: 'Per modificare un valore apri l\'abilità dalla riga: le modifiche passano dalla stessa anteprima e dallo stesso Annulla.' })];
}

function baselineLabel(name) {
    const status = ui.workspace.baselines.find(entry => entry.name === name);
    if (!name) return '—';
    if (!status) return name;
    return [name, status.locked ? 'bloccata' : 'SBLOCCATA', status.misaligned ? 'disallineata' : null, status.unsavedChanges ? 'modifica non salvata' : null].filter(Boolean).join(' · ');
}

function baselineStateWord(name) {
    const status = ui.workspace.baselines.find(entry => entry.name === name);
    return status && !status.locked ? 'sbloccata' : 'bloccata';
}

function open(a) {
    ui.tab = a.isHex ? 'hex' : 'skills';
    ui.ability[ui.tab + ui.classId] = a.id;
    render();
}

function placeholders(current) {
    return el('div', { class: 'empty' },
        el('p', { text: `${current.name} non ha abilità assegnate nei dati: nessuna riga di Skills.json ha <fhd_class:${current.id}>.` }),
        current.placeholders.length ? [el('p', { text: 'Record segnaposto presenti nel database, non assegnati:' }),
            el('ul', { class: 'uses' }, current.placeholders.map(text => el('li', { text })))] : null);
}

function renderAbilities(current) {
    const list = $('abilities');
    const master = ui.tab === 'hex' || ui.tab === 'skills';
    const entries = current.abilities.filter(a => a.isHex === (ui.tab === 'hex'));
    list.hidden = !master || entries.length === 0;
    if (!master) return null;
    if (entries.length === 0) return [heading(current, current.name), current.abilities.length === 0 ? placeholders(current)
        : el('p', { class: 'empty', text: 'Nessuna abilità di questo tipo.' })];
    const key = ui.tab + current.id;
    const selected = entries.find(a => a.id === ui.ability[key]) || entries[0];
    ui.ability[key] = selected.id;
    list.replaceChildren(...entries.map(a => el('button', {
        class: 'ability', role: 'option', 'aria-selected': String(a === selected), onclick: () => { ui.ability[key] = a.id; render(); $('content').scrollTop = 0; }
    }, el('strong', { text: `${a.slot} · ${a.name}` }),
        el('span', { class: 'meta' }, chip('derived', MODEL[a.damageModel] || a.damageModel), a.costSummary, ' · ', a.cooldownSummary,
            a.baseline ? chip('protected', baselineStateWord(a.baseline)) : null))));
    return ability(current, selected);
}

function render() {
    if (!ui.workspace) return;
    const current = cls();
    if (!current) {
        $('content').replaceChildren(el('p', { class: 'empty', text: 'Nessuna classe Fusion trovata nel progetto.' }));
        return;
    }
    ui.classId = current.id;
    document.documentElement.style.setProperty('--class', current.accent || '#78c6f4');
    $('contract').textContent = ui.workspace.contractMessage;
    $('reference').textContent = ui.workspace.referenceMessage;
    $('tabs').replaceChildren(...TABS.map(([id, label]) => el('button', {
        role: 'tab', 'aria-selected': String(ui.tab === id), onclick: () => { ui.tab = id; render(); $('content').scrollTop = 0; }, text: label
    })));
    $('classes').replaceChildren(...ui.workspace.classes.map(entry => {
        const button = el('button', { class: 'class-item', role: 'option', 'aria-selected': String(entry === current),
            onclick: () => { ui.classId = entry.id; render(); $('content').scrollTop = 0; } },
            el('span', { class: 'dot' }), el('span', {}, entry.name,
                el('small', { text: entry.abilities.length ? `${entry.abilities.length} abilità` : 'Segnaposto' })));
        button.style.setProperty('--item', entry.accent || '#78c6f4');
        return button;
    }));
    const master = renderAbilities(current);
    const body = master || ({ general, progression, states, balance })[ui.tab](current);
    $('content').replaceChildren(...[body].flat(Infinity).filter(Boolean));
    const list = ui.workspace.diagnostics;
    $('diagnostics-toggle').textContent = `Diagnostica (${list.length})`;
    $('diagnostics').replaceChildren(el('h2', { text: 'Diagnostica' }), ...(list.length === 0 ? [el('p', { class: 'muted', text: 'Nessuna segnalazione.' })]
        : list.map(d => el('div', { class: 'diagnostic ' + d.severity, text: d.message + (d.skillId ? ` (abilità ${d.skillId})` : d.stateId ? ` (stato ${d.stateId})` : '') }))));
    const notice = $('notice');
    notice.hidden = ui.workspace.contractStatus === 'Loaded' && !ui.message;
    notice.textContent = ui.message || ui.workspace.contractMessage;
    editorBar();
    renderDraft();
}

$('diagnostics-toggle').addEventListener('click', event => {
    const panel = $('diagnostics');
    panel.hidden = !panel.hidden;
    event.currentTarget.setAttribute('aria-pressed', String(!panel.hidden));
});
$('reload').addEventListener('click', () => host?.postMessage({ type: 'reload' }));
$('undo').addEventListener('click', () => host?.postMessage({ type: 'undo' }));
$('redo').addEventListener('click', () => host?.postMessage({ type: 'redo' }));
$('save').addEventListener('click', () => { ui.message = 'Salvataggio in corso…'; render(); host?.postMessage({ type: 'save' }); });
document.addEventListener('keydown', event => {
    if (!event.ctrlKey || event.target.matches('input,select')) return;
    const key = event.key.toLowerCase();
    if (key === 'z') { host?.postMessage({ type: 'undo' }); event.preventDefault(); }
    else if (key === 'y') { host?.postMessage({ type: 'redo' }); event.preventDefault(); }
    else if (key === 's') { host?.postMessage({ type: 'save' }); event.preventDefault(); }
});
function receive(message) {
    if (message.type === 'error') {
        ui.message = message.message;
        render();
        return;
    }
    if (message.type === 'plan') {
        ui.plan = message.payload;
        renderDraft();
        return;
    }
    if (message.type === 'applied') {
        ui.plan = message.payload;
        const ok = message.payload.canApply;
        if (ok) { ui.draft.clear(); ui.plan = null; ui.message = 'Modifiche applicate in memoria: non sono ancora salvate. Usa Salva per scriverle sui file.'; ui.messageKind = 'applied'; }
        else ui.message = message.payload.message;
        render();
        return;
    }
    if (message.type === 'saved') {
        const result = message.payload;
        ui.message = result.message + (result.report ? ' Resoconto: ' + result.report : ''); ui.messageKind = 'saved';
        render();
        return;
    }
    ui.workspace = message.workspace;
    if (message.editor) ui.editor = message.editor;
    // Dopo un Annulla completo non resta nulla da salvare: il messaggio «applicate in memoria» non vale più.
    if (!ui.editor.dirty && ui.messageKind === 'applied') { ui.message = ''; ui.messageKind = ''; }
    render();
}
host?.addEventListener('message', event => receive(event.data));
host?.postMessage({ type: 'ready' });
