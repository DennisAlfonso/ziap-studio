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
    window.ZiapTraversalRender = async map => {
        const {width, height, data} = map, issues = [];
        const canvas = document.createElement('canvas'), unit = width * height > 6000 ? 24 : 48;
        canvas.width = width * unit; canvas.height = height * unit;
        const context = canvas.getContext('2d'); context.imageSmoothingEnabled = false; context.fillStyle = '#10151d'; context.fillRect(0, 0, canvas.width, canvas.height);
        try {
            const {system, tilesets} = await initialize(), tw = system.tileSize || 48, set = tilesets[map.tilesetId], bitmaps = [];
            await Promise.all((set?.tilesetNames || []).map(async (name, slot) => { if (name) try { bitmaps[slot] = await image(name); } catch (e) { issues.push(e.message); } }));
            const native = Tilemap.prototype, painter = {tileWidth: tw, tileHeight: tw, animationFrame: 0, flags: set.flags,
                _isTableTile: native._isTableTile, _addNormalTile: native._addNormalTile, _addAutotile: native._addAutotile};
            for (let y = 0; y < height; y++) for (let x = 0; x < width; x++) for (let z = 0; z < 4; z++) {
                const tile = data[(z * height + y) * width + x]; if (!tile) continue;
                native._addTile.call(painter, {addRect(slot, sx, sy, dx, dy, w, h) {
                    const b = bitmaps[slot]; if (b) context.drawImage(b.image || b.canvas, sx, sy, w, h, (x + dx / tw) * unit, (y + dy / tw) * unit, w * unit / tw, h * unit / tw);
                }}, tile, 0, 0);
            }
        } catch (e) { issues.push('Anteprima tile: ' + e.message); }
        return {canvas, issues: [...new Set(issues)]};
    };
})();
