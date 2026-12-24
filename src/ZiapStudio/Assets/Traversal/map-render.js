// Disegna una mappa MZ (livelli 1-4) su un canvas, con il codice dei tile del motore del progetto.
(() => {
    'use strict';
    const root = window.ZIAP_PROJECT_ROOT || 'https://project.ziap/';
    let engine = null; const images = new Map();
    const json = async relative => { const r = await fetch(new URL(relative, root), {cache: 'no-store'}); if (!r.ok) throw Error(relative + ' non disponibile.'); return r.json(); };
    const script = relative => new Promise((resolve, reject) => { const s = document.createElement('script'); s.src = new URL(relative, root); s.onload = resolve; s.onerror = () => reject(Error(relative + ' non disponibile.')); document.head.appendChild(s); });
    const initialize = () => engine ??= (async () => {
        await script('js/libs/pixi.js'); await script('js/rmmz_core.js'); await script('js/rmmz_managers.js');
        const [system, tilesets] = await Promise.all([json('data/System.json'), json('data/Tilesets.json')]);
        window.$dataSystem = system; Utils.setEncryptionInfo(!!system.hasEncryptedImages, !!system.hasEncryptedAudio, system.encryptionKey || '');
        const load = ImageManager.loadBitmap; ImageManager.loadBitmap = function(folder, file) { return load.call(this, new URL(folder, root).href, file); };
        return {system, tilesets};
    })();
    const image = name => {
        if (!images.has(name)) images.set(name, (async () => {
            if (name.includes('\\') || name.startsWith('/') || name.split('/').some(s => s === '.' || s === '..') || /[:\x00-\x1f]/.test(name)) throw Error('Percorso immagine non valido.');
            const bitmap = ImageManager.loadTileset(name), start = performance.now();
            while (!bitmap.isReady()) { if (bitmap.isError() || performance.now() - start > 12000) throw Error(name + '.png non trovato in img/tilesets/'); await new Promise(r => setTimeout(r, 25)); }
            return bitmap;
        })());
        return images.get(name);
    };
    // drawing: la voce di Disegno per questa mappa; le sue celle sostituiscono quelle di RPG Maker.
    window.ZiapTraversalRender = async (map, drawing) => {
        const {width, height, data} = map, issues = [];
        const canvas = document.createElement('canvas'), unit = width * height > 6000 ? 24 : 48;
        canvas.width = width * unit; canvas.height = height * unit;
        const context = canvas.getContext('2d'); context.imageSmoothingEnabled = false; context.fillStyle = '#10151d'; context.fillRect(0, 0, canvas.width, canvas.height);
        try {
            const {system, tilesets} = await initialize(), tw = system.tileSize || 48;
            const cells = drawing && drawing.width === width && drawing.height === height ? drawing.cells : [];
            if (drawing && !cells.length && drawing.cells.length) issues.push('Il disegno ha misure diverse dalla mappa: riallinealo in Disegno.');
            // Ogni tileset è un banco da 8192 ID; il primo è quello della mappa.
            const ids = [map.tilesetId], tiles = data.slice(0, width * height * 4);
            for (const [x, y, z, tilesetId, id] of cells) {
                if (id && !ids.includes(tilesetId)) ids.push(tilesetId);
                tiles[(z * height + y) * width + x] = id ? ids.indexOf(tilesetId) * 8192 + id : 0;
            }
            const banks = [];
            await Promise.all(ids.map(async (setId, bank) => {
                const set = tilesets[setId], bitmaps = []; banks[bank] = {set, bitmaps};
                if (!set) { issues.push(`Tileset ${setId} mancante.`); return; }
                await Promise.all(set.tilesetNames.map(async (name, slot) => { if (name) try { bitmaps[slot] = await image(name); } catch (e) { issues.push(e.message); } }));
            }));
            const native = Tilemap.prototype;
            for (const bank of banks) bank.painter = {tileWidth: tw, tileHeight: tw, animationFrame: 0, flags: bank.set?.flags || [],
                _isTableTile: native._isTableTile, _addNormalTile: native._addNormalTile, _addAutotile: native._addAutotile};
            for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) for (let z = 0; z < 4; z++) {
                const tile = tiles[(z * height + y) * width + x]; if (!tile) continue;
                const {painter, bitmaps} = banks[Math.floor(tile / 8192)];
                native._addTile.call(painter, {addRect(slot, sx, sy, dx, dy, w, h) {
                    const b = bitmaps[slot]; if (b) context.drawImage(b.image || b.canvas, sx, sy, w, h, (x + dx / tw) * unit, (y + dy / tw) * unit, w * unit / tw, h * unit / tw);
                }}, tile % 8192, 0, 0);
            }
        } catch (e) { issues.push('Anteprima tile: ' + e.message); }
        return {canvas, issues: [...new Set(issues)], drawn: drawing && drawing.width === width && drawing.height === height ? drawing.cells.length : 0};
    };
})();
