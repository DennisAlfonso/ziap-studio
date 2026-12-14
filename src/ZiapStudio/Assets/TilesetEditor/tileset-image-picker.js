(() => {
    'use strict';

    window.ZiapTilesetImagePicker = {
        create({ loadImage, openFolder }) {
            const dialog = document.getElementById('image-picker');
            const tree = document.getElementById('image-picker-tree');
            const canvas = document.getElementById('image-picker-canvas');
            const preview = document.getElementById('image-picker-preview');
            const status = document.getElementById('image-picker-status');
            const ok = document.getElementById('image-picker-ok');
            const folderButton = document.getElementById('image-picker-open-folder');
            const folderMessage = document.getElementById('image-picker-folder-message');
            let options, selected = '', focused = '', expanded = new Set(), folders, imageToken = 0, enabled = true, opener;

            function element(tag, text, className) {
                const result = document.createElement(tag);
                if (text !== undefined) result.textContent = text;
                if (className) result.className = className;
                return result;
            }

            function buildFolders(names) {
                const root = { folders: new Map(), images: [] };
                for (const name of names) {
                    const parts = name.split('/');
                    let folder = root, path = '';
                    for (const part of parts.slice(0, -1)) {
                        path += (path ? '/' : '') + part;
                        if (!folder.folders.has(part)) folder.folders.set(part, { name: part, path, folders: new Map(), images: [] });
                        folder = folder.folders.get(part);
                    }
                    folder.images.push({ name, label: parts.at(-1) });
                }
                return root;
            }

            function renderTree() {
                const scroll = tree.scrollTop;
                tree.replaceChildren();
                const compare = (a, b) => a.localeCompare(b, 'it', { numeric: true, sensitivity: 'base' });
                function row(label, key, level, parent) {
                    const button = element('button', undefined, 'image-tree-row');
                    button.type = 'button';
                    button.setAttribute('role', 'treeitem');
                    button.setAttribute('aria-level', level);
                    button.dataset.key = key;
                    button.dataset.parent = parent;
                    button.style.setProperty('--tree-depth', level - 1);
                    button.tabIndex = key === focused ? 0 : -1;
                    button.append(element('span', label, 'image-tree-label'));
                    return button;
                }
                function imageRow(image, parent, level) {
                    const button = row(image.label, 'image:' + image.name, level, parent);
                    button.dataset.imageName = image.name;
                    button.setAttribute('aria-selected', String(image.name === selected));
                    button.classList.toggle('selected', image.name === selected);
                    button.title = image.name || '(Nessuno)';
                    button.onclick = () => select(image.name);
                    button.ondblclick = confirm;
                    return button;
                }
                function appendFolder(folder, container, level) {
                    for (const child of [...folder.folders.values()].sort((a, b) => compare(a.name, b.name))) {
                        const button = row(child.name, 'folder:' + child.path, level, folder.path || '');
                        const open = expanded.has(child.path);
                        button.dataset.folder = child.path;
                        button.setAttribute('aria-expanded', String(open));
                        button.prepend(element('span', open ? '−' : '+', 'image-tree-toggle'));
                        button.onclick = () => toggle(child.path);
                        container.append(button);
                        if (open) {
                            const group = element('div');
                            group.id = 'image-picker-group-' + encodeURIComponent(child.path);
                            group.setAttribute('role', 'group');
                            button.setAttribute('aria-owns', group.id);
                            appendFolder(child, group, level + 1);
                            container.append(group);
                        }
                    }
                    for (const image of folder.images.sort((a, b) => compare(a.label, b.label))) container.append(imageRow(image, folder.path || '', level));
                }
                tree.append(imageRow({ name: '', label: '(Nessuno)' }, '', 1));
                appendFolder(folders, tree, 1);
                tree.scrollTop = scroll;
                tree.querySelector('[tabindex="0"]')?.focus({ preventScroll: true });
            }

            function focusRow(button) {
                if (!button) return;
                if (button.dataset.imageName !== undefined) select(button.dataset.imageName);
                else {
                    focused = button.dataset.key;
                    for (const item of tree.querySelectorAll('[role="treeitem"]')) item.tabIndex = item === button ? 0 : -1;
                    button.focus();
                }
                tree.querySelector('[tabindex="0"]')?.scrollIntoView({ block: 'nearest' });
            }

            function toggle(path) {
                if (expanded.has(path)) expanded.delete(path);
                else expanded.add(path);
                focused = 'folder:' + path;
                renderTree();
            }

            function fitPreview() {
                if (!dialog.open || canvas.hidden) return;
                const scale = Math.min(1, preview.clientWidth / canvas.width, preview.clientHeight / canvas.height);
                canvas.style.width = Math.max(1, Math.floor(canvas.width * scale)) + 'px';
                canvas.style.height = Math.max(1, Math.floor(canvas.height * scale)) + 'px';
            }

            async function select(name) {
                const token = ++imageToken;
                selected = name;
                focused = 'image:' + name;
                dialog.dataset.selected = name;
                document.getElementById('image-picker-selection').textContent = name || '(Nessuno)';
                for (const row of tree.querySelectorAll('[role="treeitem"]')) {
                    const chosen = row.dataset.imageName === name;
                    row.tabIndex = chosen ? 0 : -1;
                    if (row.dataset.imageName !== undefined) {
                        row.setAttribute('aria-selected', String(chosen));
                        row.classList.toggle('selected', chosen);
                    }
                    if (chosen) row.focus({ preventScroll: true });
                }
                canvas.hidden = true;
                status.hidden = false;
                status.classList.remove('image-preview-warning');
                status.textContent = name ? 'Caricamento…' : 'Nessuna immagine selezionata.';
                if (!name) return;
                try {
                    const bitmap = await loadImage(name);
                    if (token !== imageToken || !dialog.open) return;
                    canvas.width = bitmap.width;
                    canvas.height = bitmap.height;
                    canvas.getContext('2d').drawImage(bitmap.image || bitmap.canvas, 0, 0);
                    canvas.setAttribute('aria-label', name + '.png');
                    canvas.title = `${name}.png · ${bitmap.width} × ${bitmap.height}`;
                    status.hidden = true;
                    canvas.hidden = false;
                    fitPreview();
                } catch (error) {
                    if (token !== imageToken || !dialog.open) return;
                    status.textContent = error.message || String(error);
                    status.classList.add('image-preview-warning');
                }
            }

            function close() {
                imageToken++;
                dialog.close();
                canvas.width = canvas.height = 1;
                canvas.hidden = true;
                options = null;
                if (opener?.isConnected) opener.focus({ preventScroll: true });
            }

            function confirm() {
                if (!enabled || !dialog.open) return;
                const callback = options.onConfirm, value = selected;
                close();
                callback(value);
            }

            tree.addEventListener('keydown', event => {
                const button = event.target.closest('[role="treeitem"]');
                if (!button) return;
                const rows = [...tree.querySelectorAll('[role="treeitem"]')], index = rows.indexOf(button), folder = button.dataset.folder;
                if (['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(event.key)) {
                    event.preventDefault();
                    const next = event.key === 'Home' ? 0 : event.key === 'End' ? rows.length - 1 : Math.max(0, Math.min(rows.length - 1, index + (event.key === 'ArrowDown' ? 1 : -1)));
                    focusRow(rows[next]);
                } else if (event.key === 'ArrowRight' && folder !== undefined) {
                    event.preventDefault();
                    if (!expanded.has(folder)) toggle(folder);
                    else if (rows[index + 1]?.dataset.parent === folder) focusRow(rows[index + 1]);
                } else if (event.key === 'ArrowLeft') {
                    event.preventDefault();
                    if (folder !== undefined && expanded.has(folder)) toggle(folder);
                    else if (button.dataset.parent) focusRow(rows.find(r => r.dataset.folder === button.dataset.parent));
                } else if (event.key === 'Enter' || event.key === ' ') {
                    event.preventDefault();
                    if (folder !== undefined) toggle(folder);
                    else if (event.key === 'Enter') confirm();
                    else select(button.dataset.imageName);
                }
            });
            dialog.addEventListener('cancel', event => { event.preventDefault(); close(); });
            document.getElementById('image-picker-cancel').onclick = close;
            document.getElementById('image-picker-close').onclick = close;
            folderButton.onclick = () => {
                folderButton.disabled = true;
                folderMessage.hidden = true;
                openFolder();
            };
            ok.onclick = confirm;
            new ResizeObserver(fitPreview).observe(preview);

            return {
                get isOpen() { return dialog.open; },
                setEnabled(value) { enabled = value; ok.disabled = !value; },
                folderOpened(result) {
                    folderButton.disabled = false;
                    if (!dialog.open) return;
                    folderMessage.textContent = result.ok ? '' : result.message;
                    folderMessage.hidden = !!result.ok;
                },
                open(value) {
                    if (dialog.open) return;
                    options = value;
                    folderMessage.hidden = true;
                    opener = document.activeElement;
                    expanded = new Set();
                    const parts = value.current.split('/');
                    for (let i = 1; i < parts.length; i++) expanded.add(parts.slice(0, i).join('/'));
                    folders = buildFolders([...new Set([...value.names, ...(value.current ? [value.current] : [])])]);
                    document.getElementById('image-picker-slot').textContent = value.slotLabel;
                    dialog.showModal();
                    selected = value.current || '';
                    focused = 'image:' + selected;
                    renderTree();
                    select(value.current || '');
                    tree.querySelector('[aria-selected="true"]')?.scrollIntoView({ block: 'nearest' });
                }
            };
        }
    };
})();
