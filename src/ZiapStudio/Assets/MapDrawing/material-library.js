(() => {
    'use strict';
    window.ZiapMapMaterialLibrary = { create({ post, getStamp, getMaterial, use, thumbnail, remember , viewChanged}) {
        const $ = id => document.getElementById(id), dialog = $('library-dialog');
        let data = { entries: [], issues: {}, hash: null }, busy = false, blocked = true, canStamp = false, canMaterial = false;
        let view = 'palette', kind = 'all', search = '', category = '', onlyFavorites = false, limit = 60;
        let pendingDialog = false, draft = null, opener, renderToken = 0;
        const node = (tag, text, cls) => { const el = document.createElement(tag); if (text !== undefined) el.textContent = text; if (cls) el.className = cls; return el; };
        function controls() {
            const disabled = busy || blocked || !!data.error;
            $('library-add-stamp').disabled = $('save-stamp').disabled = disabled || !canStamp;
            $('library-add-material').disabled = $('favorite-material').disabled = disabled || !canMaterial;
            $('library-reload').disabled = busy;
            $('library-dialog-save').disabled = disabled;
            for (const button of document.querySelectorAll('[data-library-id]')) button.disabled = disabled || button.classList.contains('library-use') && button.dataset.issue === 'true';
        }
        function setView(next, save = true) {
            view = next === 'library' || next === 'events' ? next : 'palette';
            document.querySelector('.sidebar').dataset.materials = view;
            $('material-library-panel').hidden = view !== 'library';
            viewChanged?.(view);
            for (const button of document.querySelectorAll('[data-material-view]')) {
                const active = button.dataset.materialView === view;
                button.classList.toggle('active', active); button.setAttribute('aria-selected', String(active));
            }
            if (save) remember();
        }
        function render() {
            const token = ++renderToken, list = $('library-items'); list.replaceChildren();
            const categories = [...new Set(data.entries.map(e => e.category).filter(Boolean))].sort((a, b) => a.localeCompare(b, 'it'));
            const select = $('library-category'); select.replaceChildren(new Option('Tutte le categorie', ''));
            for (const name of categories) select.add(new Option(name, name));
            if (category && !categories.includes(category)) category = '';
            select.value = category;
            $('library-categories').replaceChildren(...categories.map(name => { const option = node('option'); option.value = name; return option; }));
            const query = search.trim().toLocaleLowerCase('it');
            const entries = data.entries.filter(e => (kind === 'all' || e.kind === kind) && (!category || e.category === category) && (!onlyFavorites || e.favorite) &&
                (!query || `${e.name} ${e.category}`.toLocaleLowerCase('it').includes(query)))
                .sort((a, b) => Number(b.favorite) - Number(a.favorite) || a.name.localeCompare(b.name, 'it', { numeric: true }));
            $('library-count').textContent = entries.length + '/' + data.entries.length;
            $('library-error').textContent = data.error || ''; $('library-error').hidden = !data.error;
            if (!entries.length) list.append(node('p', data.error ? 'Ricarica la biblioteca dopo aver verificato il file.' : data.entries.length ? 'Nessun elemento corrisponde ai filtri.' : 'Salva una selezione come stampo o aggiungi un materiale preferito dalla palette.', 'library-empty'));
            for (const entry of entries.slice(0, limit)) {
                const card = node('article', undefined, 'library-card'), button = node('button', undefined, 'library-use');
                const canvas = node('canvas'); canvas.width = 128; canvas.height = 96; canvas.setAttribute('aria-hidden', 'true');
                button.dataset.libraryId = entry.id; button.dataset.issue = String(!!data.issues?.[entry.id]);
                button.title = data.issues?.[entry.id] || (entry.kind === 'stamp' ? 'Posiziona lo stampo sulla mappa' : 'Usa questo materiale come pennello');
                button.append(canvas, node('strong', entry.name), node('span', entry.kind === 'stamp' ? `${entry.payload.width} × ${entry.payload.height} · livelli ${entry.payload.layers.map(l => l.z + 1).join(', ')}${entry.payload.quotes ? ' · con quote' : ''}` : `${entry.payload.brush[0].length} × ${entry.payload.brush.length} · materiale`, 'muted'));
                button.onclick = async () => {
                    if (busy || blocked || button.dataset.issue === 'true') return;
                    busy = true; controls();
                    try { await use(entry); } catch (error) { $('library-error').textContent = error.message; $('library-error').hidden = false; }
                    finally { busy = false; controls(); }
                };
                const actions = node('div', undefined, 'library-card-actions'), favorite = node('button', entry.favorite ? '★' : '☆'), edit = node('button', '✎'), remove = node('button', '×');
                for (const b of [favorite, edit, remove]) b.dataset.libraryId = entry.id;
                favorite.setAttribute('aria-label', (entry.favorite ? 'Rimuovi dai preferiti: ' : 'Aggiungi ai preferiti: ') + entry.name);
                favorite.setAttribute('aria-pressed', String(entry.favorite)); favorite.title = 'Preferito'; favorite.onclick = () => request({ operation: 'edit', id: entry.id, favorite: !entry.favorite });
                edit.setAttribute('aria-label', 'Modifica ' + entry.name); edit.title = 'Nome e categoria'; edit.onclick = () => editEntry(entry);
                remove.setAttribute('aria-label', 'Elimina ' + entry.name); remove.title = 'Elimina dalla biblioteca'; remove.onclick = () => editEntry(entry, true);
                actions.append(node('span', entry.category || 'Senza categoria'), favorite, edit, remove); card.append(button, actions);
                if (data.issues?.[entry.id]) card.append(node('p', data.issues[entry.id], 'library-warning'));
                list.append(card);
                if (!data.issues?.[entry.id]) thumbnail(canvas, entry).catch(error => {
                    if (token !== renderToken) return;
                    button.dataset.issue = 'true'; button.title = error.message; card.append(node('p', 'Anteprima non disponibile: ' + error.message, 'library-warning')); controls();
                });
            }
            $('library-more').hidden = entries.length <= limit;
            controls();
        }
        function request(value, fromDialog = false) {
            if (busy || blocked || data.error) return;
            busy = true; pendingDialog = fromDialog; $('library-dialog-error').hidden = true; controls();
            post({ type: 'libraryEdit', hash: data.hash, ...value });
        }
        function closeDialog() { dialog.close(); draft = null; if (opener?.isConnected) opener.focus({ preventScroll: true }); }
        function showDialog(title, values, deleting = false) {
            opener = document.activeElement; $('library-dialog-title').textContent = title;
            $('library-name').value = values.name; $('library-entry-category').value = values.category || ''; $('library-favorite').checked = !!values.favorite;
            $('library-edit-fields').hidden = deleting; $('library-delete-question').hidden = !deleting;
            $('library-delete-question').textContent = `Eliminare «${values.name}» dalla biblioteca?`;
            $('library-dialog-save').textContent = deleting ? 'Elimina' : 'Salva nella biblioteca'; $('library-dialog-error').hidden = true;
            dialog.showModal(); controls(); if (!deleting) { $('library-name').focus(); $('library-name').select(); }
        }
        function add(kind) {
            if (busy || blocked || data.error) return;
            const payload = kind === 'stamp' ? getStamp() : getMaterial(); if (!payload) return;
            const width = kind === 'stamp' ? payload.width : payload.brush[0].length, height = kind === 'stamp' ? payload.height : payload.brush.length;
            draft = { operation: 'add', kind, payload };
            showDialog(kind === 'stamp' ? 'Salva stampo' : 'Aggiungi materiale preferito', { name: `${kind === 'stamp' ? 'Stampo' : 'Materiale'} ${width} × ${height}`, category, favorite: kind === 'material' });
        }
        function editEntry(entry, deleting = false) {
            if (busy || blocked || data.error) return;
            draft = { operation: deleting ? 'remove' : 'edit', id: entry.id };
            showDialog(deleting ? 'Elimina elemento' : 'Modifica elemento', entry, deleting);
        }
        $('library-form').onsubmit = event => {
            event.preventDefault(); if (!draft) return;
            const value = { ...draft };
            if (draft.operation !== 'remove') Object.assign(value, { name: $('library-name').value, category: $('library-entry-category').value, favorite: $('library-favorite').checked });
            request(value, true);
        };
        for (const id of ['library-dialog-cancel', 'library-dialog-close']) $(id).onclick = closeDialog;
        dialog.oncancel = event => { event.preventDefault(); closeDialog(); };
        $('library-add-stamp').onclick = $('save-stamp').onclick = () => add('stamp');
        $('library-add-material').onclick = $('favorite-material').onclick = () => add('material');
        $('library-reload').onclick = () => { if (!busy) { busy = true; controls(); post({ type: 'libraryReload' }); } };
        $('library-search').oninput = () => { search = $('library-search').value; limit = 60; render(); remember(); };
        $('library-kind').onchange = () => { kind = $('library-kind').value; limit = 60; render(); remember(); };
        $('library-category').onchange = () => { category = $('library-category').value; limit = 60; render(); remember(); };
        $('library-only-favorites').onchange = () => { onlyFavorites = $('library-only-favorites').checked; limit = 60; render(); remember(); };
        $('library-more').onclick = () => { limit += 60; render(); };
        for (const button of document.querySelectorAll('[data-material-view]')) button.onclick = () => setView(button.dataset.materialView);
        return {
            get dialogOpen() { return dialog.open; },
            setState(value) { ({ blocked, canStamp, canMaterial } = value); controls(); },
            initialize(value, saved = {}) {
                data = value?.error ? { entries: [], issues: {}, error: value.error } : value || data;
                search = typeof saved.search === 'string' ? saved.search : ''; category = saved.category || ''; kind = ['stamp', 'material'].includes(saved.kind) ? saved.kind : 'all'; onlyFavorites = !!saved.onlyFavorites;
                $('library-search').value = search; $('library-kind').value = kind; $('library-only-favorites').checked = onlyFavorites;
                setView(saved.view, false); render();
            },
            receive(message) {
                busy = false;
                if (message.type === 'libraryError') {
                    const target = dialog.open ? $('library-dialog-error') : $('library-error'); target.textContent = message.message; target.hidden = false;
                } else {
                    data = message.library?.error ? { entries: [], issues: {}, error: message.library.error } : message.library;
                    if (pendingDialog && !data.error) {
                        if (draft?.operation === 'add') {
                            search = category = ''; kind = 'all'; onlyFavorites = false;
                            $('library-search').value = ''; $('library-kind').value = 'all'; $('library-only-favorites').checked = false;
                        }
                        closeDialog(); setView('library');
                    }
                    render();
                }
                pendingDialog = false; controls();
            },
            viewState() { return { view, kind, search, category, onlyFavorites }; }
        };
    } };
})();
