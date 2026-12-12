(function (root, factory) {
    const api = factory(); if (typeof module === 'object' && module.exports) module.exports = api;
    else root.ZiapCollisionAuthoring = api;
})(globalThis, () => {
    'use strict';
    const empty = () => ({ shapes: [], groundOverrides: [] });
    const variant = (map, tilesetId) => map?.variants?.[tilesetId] || empty();
    const keys = { movement: 'draftMovement', projectiles: 'draftProjectile', vision: 'draftVision' };
    function protectedCells(map) {
        return new Set((map.events||[]).filter(e=>e&&(/<FusionPuzzle\s*:/i.test(e.note||'')||(e.pages||[]).some(p=>p.image?.tileId>0||(p.list||[]).some(c=>[108,408].includes(c.code)&&/<FusionPuzzle\s*:/i.test(c.parameters?.[0]||''))))).map(e=>`${e.x},${e.y}`));
    }
    function bounds(s) { return s.type === 'circle' ? { x: s.x - s.radius, y: s.y - s.radius, width: s.radius * 2, height: s.radius * 2 } : s; }
    function geometry(start, end, tool, snap, width, height) {
        const x = Math.min(width - 1, Math.max(0, Math.floor(Math.min(start.x, end.x) / snap) * snap));
        const y = Math.min(height - 1, Math.max(0, Math.floor(Math.min(start.y, end.y) / snap) * snap));
        const right = Math.min(width, Math.ceil((Math.floor(Math.max(start.x, end.x)) + 1) / snap) * snap);
        const bottom = Math.min(height, Math.ceil((Math.floor(Math.max(start.y, end.y)) + 1) / snap) * snap);
        const box = { type: 'rect', x, y, width: Math.max(1, right - x), height: Math.max(1, bottom - y) };
        if (tool !== 'circle') return box;
        const radius = Math.floor(Math.min(box.width, box.height) / 2);
        return radius >= 1 ? { type: 'circle', x: box.x + radius, y: box.y + radius, radius } : null;
    }
    function cellsFor(shapes, tw, th, width, height) {
        const cells = new Map();
        for (const shape of shapes) {
            const b = bounds(shape);
            for (let y = Math.max(0, Math.floor(b.y / th)); y < Math.min(height, Math.ceil((b.y + b.height) / th)); y++)
                for (let x = Math.max(0, Math.floor(b.x / tw)); x < Math.min(width, Math.ceil((b.x + b.width) / tw)); x++) {
                    if (shape.type === 'circle') {
                        const dx = shape.x - Math.max(x * tw, Math.min((x + 1) * tw, shape.x));
                        const dy = shape.y - Math.max(y * th, Math.min((y + 1) * th, shape.y));
                        if (dx * dx + dy * dy >= shape.radius * shape.radius) continue;
                    }
                    cells.set(`${x},${y}`, { x, y }); if (cells.size > 100000) throw Error('Area troppo grande: massimo 100.000 celle per operazione.');
                }
        }
        return [...cells.values()];
    }
    function apply(current, shapes, settings, dimensions, idFactory) {
        const next = structuredClone(current), cells = cellsFor(shapes, dimensions.tw, dimensions.th, dimensions.width, dimensions.height);
        const channels = [...settings.channels];
        if (settings.operation === 'restore') {
            const restored = new Set(cells.map(c => `${c.x},${c.y}`));
            next.groundOverrides = next.groundOverrides.filter(c => !restored.has(`${c.x},${c.y}`));
        } else {
            if (!channels.length) throw Error('Seleziona almeno un canale.');
            if (settings.operation === 'replace') {
                if (!channels.includes('movement')) throw Error('Sostituisci terreno richiede il canale Movimento.');
                const byCell = new Map(next.groundOverrides.map(c => [`${c.x},${c.y}`, c]));
                for (const c of cells) if (!byCell.has(`${c.x},${c.y}`)) byCell.set(`${c.x},${c.y}`, { ...c, channels: ['movement'] });
                next.groundOverrides = [...byCell.values()];
            }
            for (const shape of shapes) next.shapes.push({ id: idFactory(), label: settings.label || 'Collisione locale', channels, shape: structuredClone(shape),
                ...(settings.movementGroups?{movementGroups:[...settings.movementGroups]}:{}),...(settings.condition?{condition:structuredClone(settings.condition)}:{}) });
        }
        if (next.shapes.length > 10000 || next.groundOverrides.length > 100000) throw Error('Limite della bozza raggiunto: 10.000 forme / 100.000 celle.');
        return next;
    }
    // Raster brush: interpolate every pixel to avoid gaps; merge runs and equal adjacent rows.
    function brush(points, size, width, height) {
        const pixels = new Map(); let count = 0;
        function dab(px, py) {
            const left = Math.floor(px) - Math.floor(size / 2), top = Math.floor(py) - Math.floor(size / 2);
            for (let y = Math.max(0, top); y < Math.min(height, top + size); y++) {
                if (!pixels.has(y)) pixels.set(y, new Set()); const row = pixels.get(y);
                for (let x = Math.max(0, left); x < Math.min(width, left + size); x++) if (!row.has(x)) {
                    row.add(x); if (++count > 200000) throw Error('Tratto troppo grande: dividi il disegno in più tratti.');
                }
            }
        }
        for (let i = 0; i < points.length; i++) {
            const a = points[Math.max(0, i - 1)], b = points[i], steps = Math.max(1, Math.ceil(Math.max(Math.abs(b.x - a.x), Math.abs(b.y - a.y))));
            for (let n = 0; n <= steps; n++) dab(a.x + (b.x - a.x) * n / steps, a.y + (b.y - a.y) * n / steps);
        }
        const shapes = [], previous = new Map();
        for (const y of [...pixels.keys()].sort((a, b) => a - b)) {
            const xs = [...pixels.get(y)].sort((a, b) => a - b);
            for (let i = 0; i < xs.length;) {
                const x = xs[i]; let end = x; while (++i < xs.length && xs[i] === end + 1) end++;
                const key = `${x},${end}`, old = previous.get(key);
                if (old && old.y + old.height === y) old.height++;
                else { const s = { type: 'rect', x, y, width: end - x + 1, height: 1 }; shapes.push(s); previous.set(key, s); }
            }
        }
        return shapes;
    }
    function records(value, mapId, tilesetId, switches={}) {
        const file = '.ziap/collisions.draft.json', pointer = `/maps/${mapId}/variants/${tilesetId}`;
        const records = value.shapes.flatMap((s, i) => s.channels.map(c => ({ id: `draft:${c}:${s.id}`, draftId: s.id, channel: keys[c],
            title: s.label, shape: s.shape, active: !s.condition||!!switches[s.condition.switchId]===s.condition.value, certainty: 'draft',
            source: { file, pointer: `${pointer}/shapes/${i}`, kind: 'draft', raw: s }, reason: 'Bozza locale alla mappa e al tileset. Non applicata nel gioco.' })));
        if (value.groundOverrides.length) records.push({ id: 'draft:ground', channel: 'draftGround', title: 'Sostituzioni del terreno ereditato', cells: value.groundOverrides,
            active: true, certainty: 'draft', source: { file, pointer: `${pointer}/groundOverrides`, kind: 'draft', raw: value.groundOverrides },
            reason: 'Sostituisce solo il terreno di mappa. Celle dei tile-event (anche con pagina inattiva), puzzle, regioni, terrain tag e limiti conservano le proprie regole.' });
        return records;
    }
    return { empty, variant, geometry, cellsFor, apply, brush, records, bounds, protectedCells };
});
