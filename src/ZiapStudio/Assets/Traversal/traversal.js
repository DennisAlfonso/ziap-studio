(() => {
    'use strict';
    const $ = id => document.getElementById(id);
    const post = message => window.chrome.webview.postMessage(message);
    const canvas = $('canvas'), ctx = canvas.getContext('2d'), viewport = $('viewport');
    const state = {maps: [], mapId: 0, map: null, picture: null, entries: {}, tool: 'select', selected: null, drag: null,
        landing: null, pick: null, parallaxes: [], view: {x: 0, y: 0, scale: 1}, dirty: false, canUndo: false, canRedo: false, saving: false, installed: true, pan: null,
        drawing: null, preview: null, draft: null};
    const MOBILE = '#e07cff', SPEED = 1.25, LIFT = 1.25, WAIT = 1.5;   // piattaforme mobili: colore e valori di partenza
    // Il gioco le muove a passi di mezzo pixel per aggiornamento (0,625 caselle al secondo): con altre velocità lo schermo
    // andava a scatti. Qui si scrivono e si mostrano solo quei valori.
    const fluid = v => Math.max(.625, Math.round(v / .625) * .625);
    const clone = value => value === undefined || value === null ? value : JSON.parse(JSON.stringify(value));
    const entry = () => state.entries[state.mapId] || null;
    const round = v => Math.round(v * 1000) / 1000;
    let noticeTimer = 0;
    function notice(text, error) {
        clearTimeout(noticeTimer); const box = $('notice'); box.hidden = !text; box.textContent = text || ''; box.classList.toggle('error', !!error);
        if (text) noticeTimer = setTimeout(() => { box.hidden = true; }, error ? 8000 : 3000);
    }

    // ---------------------------------------------------------------- modifiche
    function commit(next) {
        if (next === null) delete state.entries[state.mapId]; else state.entries[state.mapId] = next;
        post({type: 'edit', mapId: state.mapId, entry: next});
        refresh();
    }
    function change(mutate) { const next = clone(entry()); if (!next) return; mutate(next); commit(next); }
    const KEYS = {surface: 'surfaces', wall: 'walls', fall: 'falls', platform: 'platforms', hole: 'holes'};
    const list = (data, kind) => data[KEYS[kind]] ||= [];
    const isPole = event => event.pages.some(p => p.list.some(c => c.code === 108 && String(c.parameters[0]).trim() === 'CGMZDT hookshot'));
    const mapName = id => state.maps.find(m => m.id === id)?.name || `Mappa ${id}`;
    function element(data = entry(), selection = state.selected) {
        if (!data || !selection) return null;
        if (selection.kind === 'event') return data.events?.[selection.id] || null;
        if (selection.kind === 'recovery') return data.recovery || null;
        return (data[KEYS[selection.kind]] || [])[selection.index] || null;
    }
    // Superfici e piattaforme mobili dividono i nomi: nel gioco si sta «sopra» un nome.
    const named = (data, kind) => kind === 'surface' || kind === 'platform' ? [...(data.surfaces || []), ...(data.platforms || [])] : data[KEYS[kind]] || [];
    function freeName(data, kind, base) {
        const used = new Set(named(data, kind).map(o => o.id));
        for (let i = 1; ; i++) if (!used.has(base + '-' + i)) return base + '-' + i;
    }
    // La parete "sotto" una piattaforma è quella con la stessa pianta e la cima alla sua altezza: la segue ovunque.
    const under = (data, s) => (s.z || 0) > 0 && !s.ramp ? (data.walls || []).findIndex(w => w.x === s.x && w.y === s.y && w.w === s.w && w.h === s.h && w.maxZ === s.z) : -1;
    const wallUnder = (data, s) => ({id: freeName(data, 'wall', s.id + '-sotto'), x: s.x, y: s.y, w: s.w, h: s.h, minZ: 0, maxZ: s.z});
    function follow(data, s, index) {
        if (index < 0) return;
        if ((s.z || 0) > 0 && !s.ramp) Object.assign(data.walls[index], {x: s.x, y: s.y, w: s.w, h: s.h, maxZ: s.z});
        else data.walls.splice(index, 1);
    }
    // Che cosa vuol dire un'altezza rispetto al terreno a quota 0 (salto 36 px, doppio 60).
    const meaning = z => z < 0 ? 'sotto il terreno' : z === 0 ? 'terreno' : z <= 42 ? 'si sale con un salto' : z <= 64 ? 'serve il doppio salto' : 'serve rampa, parete o rampino';
    // La rampa collega ciò che ha ai due capi: guarda appena oltre ogni bordo.
    function slope(data, r, fallback) {
        const at = (x, y) => Math.max(0, ...data.surfaces.filter(s => !s.ramp && x >= s.x && x <= s.x + s.w && y >= s.y && y <= s.y + s.h).map(s => s.z || 0));
        const cx = r.x + r.w / 2, cy = r.y + r.h / 2;
        const across = {axis: 'x', from: at(r.x - .25, cy), to: at(r.x + r.w + .25, cy)};
        const along = {axis: 'y', from: at(cx, r.y - .25), to: at(cx, r.y + r.h + .25)};
        const dx = Math.abs(across.to - across.from), dy = Math.abs(along.to - along.from);
        if (!dx && !dy) return r.h >= r.w ? {axis: 'y', from: fallback, to: 0} : {axis: 'x', from: 0, to: fallback};
        return dx > dy || dx === dy && r.w > r.h ? across : along;
    }
    // ---------------------------------------------------------------- buche di forma libera
    // Stessa regola del gioco (pari-dispari): vale anche per forme concave.
    function insidePolygon(points, p) {
        let found = false;
        for (let i = 0, j = points.length - 1; i < points.length; j = i++) {
            const [ax, ay] = points[i], [bx, by] = points[j];
            if (ay > p.y !== by > p.y && p.x < ax + (p.y - ay) / (by - ay) * (bx - ax)) found = !found;
        }
        return found;
    }
    const polygonArea = points => Math.abs(points.reduce((sum, [x, y], i) => { const [bx, by] = points[(i + 1) % points.length]; return sum + x * by - bx * y; }, 0)) / 2;
    const rectPoints = r => [[r.x, r.y], [r.x + r.w, r.y], [r.x + r.w, r.y + r.h], [r.x, r.y + r.h]];
    const midpoints = points => points.map(([x, y], i) => { const [bx, by] = points[(i + 1) % points.length]; return [(x + bx) / 2, (y + by) / 2]; });
    // Gli angoli si agganciano sempre a mezze caselle (incroci, centri, metà lato): servono per i tagli in diagonale.
    const HALF = {shiftKey: true};
    const corner2 = p => [Math.max(0, Math.min(state.map.width, snap(p.x, HALF))), Math.max(0, Math.min(state.map.height, snap(p.y, HALF)))];
    const near = (point, p) => Math.hypot(p.x - point[0], p.y - point[1]) < 9 / (48 * state.view.scale);
    function addHole(points) {
        state.draft = null;
        if (points.length < 3 || polygonArea(points) <= 0) { notice('Una buca ha bisogno di almeno tre angoli non allineati.', true); draw(); return; }
        change(d => { list(d, 'hole').push({id: freeName(d, 'hole', 'buca'), points}); });
        state.selected = {kind: 'hole', index: entry().holes.length - 1}; state.tool = 'select'; refresh();
    }
    // Un angolo in più della forma che si sta disegnando: sul primo (o di nuovo sull'ultimo) la forma si chiude.
    function draftClick(p) {
        const points = state.draft.points, point = corner2(p), last = points[points.length - 1];
        if (near(points[0], p) || last[0] === point[0] && last[1] === point[1]) return addHole(points);
        if (points.length < 256) points.push(point);
        draw();
    }

    // ---------------------------------------------------------------- piattaforme mobili
    // Come il gioco: sosta a una tappa, poi dritto alla successiva; piano e quota arrivano insieme (decide il più lento).
    function legs(p) {
        const stops = p.pingpong ? p.path.concat(p.path.slice(1, -1).reverse()) : p.path;
        const speed = fluid(p.speed > 0 ? p.speed : SPEED), lift = fluid(p.lift > 0 ? p.lift : speed);
        return stops.map((a, i) => {
            const b = stops[(i + 1) % stops.length];
            return {a, b, wait: a.wait ?? p.wait ?? WAIT, move: Math.max(Math.hypot(b.x - a.x, b.y - a.y) / speed, Math.abs((b.z || 0) - (a.z || 0)) / 48 / lift)};
        });
    }
    const period = p => legs(p).reduce((n, l) => n + l.wait + l.move, 0);
    function platformAt(p, seconds) {
        let left = period(p) > 0 ? seconds % period(p) : 0;
        for (const {a, b, wait, move} of legs(p)) {
            if (left < wait) return {x: a.x, y: a.y, z: a.z || 0};
            left -= wait;
            if (left < move) { const k = left / move; return {x: a.x + (b.x - a.x) * k, y: a.y + (b.y - a.y) * k, z: (a.z || 0) + ((b.z || 0) - (a.z || 0)) * k}; }
            left -= move;
        }
        return {x: p.path[0].x, y: p.path[0].y, z: p.path[0].z || 0};
    }
    // Il disegno preso dalla mappa: nella posizione di partenza, alzato come i piani alti.
    const platformArt = p => p.art || {x: p.path[0].x, y: p.path[0].y - (p.path[0].z || 0) / 48, w: p.w, h: p.h};
    function hasArt(r) {
        const {width, height, data} = state.map, drawing = state.drawing, over = new Map();
        if (drawing && drawing.width === width && drawing.height === height) for (const [x, y, z, , id] of drawing.cells) over.set((z * height + y) * width + x, id);
        for (let y = Math.max(0, Math.floor(r.y)); y < Math.min(height, Math.ceil(r.y + r.h)); y++)
            for (let x = Math.max(0, Math.floor(r.x)); x < Math.min(width, Math.ceil(r.x + r.w)); x++)
                for (const z of [2, 3]) { const k = (z * height + y) * width + x; if (over.has(k) ? over.get(k) : data[k]) return true; }
        return false;
    }
    // La prima parete attiva che il percorso attraversa: chi sta sopra lì verrebbe fermato.
    function blockingWall(data, p) {
        for (const {a, b} of legs(p)) {
            const dz = (b.z || 0) - (a.z || 0), steps = Math.max(1, Math.ceil(Math.max(Math.hypot(b.x - a.x, b.y - a.y) * 4, Math.abs(dz) / 12)));
            for (let i = 0; i <= steps; i++) {
                const k = i / steps, x = a.x + (b.x - a.x) * k, y = a.y + (b.y - a.y) * k, z = (a.z || 0) + dz * k;
                const hit = (data.walls || []).find(w => z >= (w.minZ || 0) - .01 && z < w.maxZ - .01 &&
                    x < w.x + w.w - .01 && x + p.w > w.x + .01 && y < w.y + w.h - .01 && y + p.h > w.y + .01);
                if (hit) return hit;
            }
        }
        return null;
    }
    // Una tappa nuova due caselle più in là di quella data, dove c'è posto.
    function nextStop(p, from, distance = 2) {
        const {width, height} = state.map;
        const spots = [[distance, 0], [-distance, 0], [0, distance], [0, -distance]].map(([dx, dy]) => ({x: from.x + dx, y: from.y + dy}));
        const spot = spots.find(q => q.x >= 0 && q.y >= 0 && q.x + p.w <= width && q.y + p.h <= height) || {x: from.x, y: from.y};
        return {...spot, z: from.z || 0};
    }
    // Spostando tappe il disegno scelto a mano segue la partenza.
    const shiftArt = (p, dx, dy) => { if (p.art) { p.art.x = round(p.art.x + dx); p.art.y = round(p.art.y + dy); } };
    function removeStop(index, point) {
        state.selected = {kind: 'platform', index, point: Math.max(0, point - 1)};
        change(d => { const p = d.platforms[index], home = {...p.path[0]}; p.path.splice(point, 1); shiftArt(p, p.path[0].x - home.x, p.path[0].y - home.y); });
    }
    function remove() {
        const s = state.selected; if (!s) return;
        if (s.kind === 'platform') {
            if (s.point > 0 && element().path.length > 2) return removeStop(s.index, s.point);
            state.selected = null;
            change(data => { data.platforms.splice(s.index, 1); if (!data.platforms.length) delete data.platforms; });
            return;
        }
        change(data => {
            if (s.kind === 'event') delete data.events[s.id]; else if (s.kind === 'recovery') delete data.recovery;
            else {
                const wall = s.kind === 'surface' ? under(data, data.surfaces[s.index]) : -1;
                list(data, s.kind).splice(s.index, 1); if (wall >= 0) data.walls.splice(wall, 1);
                if (s.kind === 'hole' && !data.holes.length) delete data.holes;
            }
        });
        state.selected = null; refresh();
    }

    // ---------------------------------------------------------------- disegno
    const color = (z, ramp) => ramp ? '#ffb95e' : z < 0 ? '#c99bff' : z === 0 ? '#7fa8c9' : z < 96 ? '#8fd59a' : z < 192 ? '#ffe27a' : '#ff9d8a';
    const artRect = s => s.art || {x: s.x, y: s.y - (s.z || 0) / 48, w: s.w, h: s.h + (s.z || 0) / 48};
    function draw() {
        const ratio = window.devicePixelRatio || 1, w = viewport.clientWidth, h = viewport.clientHeight;
        if (canvas.width !== Math.round(w * ratio) || canvas.height !== Math.round(h * ratio)) { canvas.width = Math.round(w * ratio); canvas.height = Math.round(h * ratio); }
        ctx.setTransform(ratio, 0, 0, ratio, 0, 0); ctx.clearRect(0, 0, w, h);
        if (!state.map) return;
        const {x: ox, y: oy, scale} = state.view, t = 48 * scale;
        ctx.translate(ox, oy); ctx.imageSmoothingEnabled = false;
        if (state.picture) ctx.drawImage(state.picture, 0, 0, state.map.width * t, state.map.height * t);
        if (t >= 14) {
            ctx.strokeStyle = '#ffffff22'; ctx.lineWidth = 1; ctx.beginPath();
            for (let x = 0; x <= state.map.width; x++) { ctx.moveTo(x * t, 0); ctx.lineTo(x * t, state.map.height * t); }
            for (let y = 0; y <= state.map.height; y++) { ctx.moveTo(0, y * t); ctx.lineTo(state.map.width * t, y * t); }
            ctx.stroke();
        }
        const data = entry(), selected = state.selected;
        const box = (r, stroke, fill, dash, width) => {
            ctx.setLineDash(dash || []); ctx.lineWidth = width || 2; ctx.strokeStyle = stroke;
            if (fill) { ctx.fillStyle = fill; ctx.fillRect(r.x * t, r.y * t, r.w * t, r.h * t); }
            ctx.strokeRect(r.x * t + 1, r.y * t + 1, r.w * t - 2, r.h * t - 2); ctx.setLineDash([]);
        };
        const label = (text, x, y, c) => {
            ctx.font = '12px Segoe UI'; const width = ctx.measureText(text).width;
            ctx.fillStyle = '#080d16cc'; ctx.fillRect(x, y, width + 8, 16); ctx.fillStyle = c; ctx.fillText(text, x + 4, y + 12);
        };
        (data?.surfaces || []).forEach((s, i) => {
            const on = selected?.kind === 'surface' && selected.index === i, c = color(s.z || 0, s.ramp);
            box(s, c, c + (on ? '40' : (s.z || 0) === 0 && !s.ramp ? '0c' : '26'), null, on ? 3 : 1.5);
            if ((s.z || 0) > 0 && !s.ramp && ($('show-art').checked || on)) box(artRect(s), c, null, [5, 4], 1);
            if (on || $('show-details').checked || s.ramp || (s.z || 0) !== 0) label(s.ramp ? `rampa ${s.ramp.from}→${s.ramp.to}` : `${s.z || 0}`, s.x * t + 3, s.y * t + 3, c);
        });
        const outline = (points, closed) => { ctx.beginPath(); points.forEach(([x, y], i) => ctx[i ? 'lineTo' : 'moveTo'](x * t, y * t)); if (closed) ctx.closePath(); };
        const knob = ([x, y], size, fill) => { ctx.fillStyle = fill; ctx.fillRect(x * t - size / 2, y * t - size / 2, size, size); };
        (data?.holes || []).forEach((hole, i) => {
            const on = selected?.kind === 'hole' && selected.index === i;
            outline(hole.points, true); ctx.fillStyle = '#000000b0'; ctx.fill('evenodd');
            ctx.lineWidth = on ? 3 : 1.5; ctx.strokeStyle = on ? '#fff' : '#c99bff'; ctx.stroke();
            if (on) { midpoints(hole.points).forEach(point => knob(point, 7, '#c99bff')); hole.points.forEach(point => knob(point, 11, '#fff')); }
            label(`buca${hole.z ? ' · z ' + hole.z : ''}`, Math.min(...hole.points.map(q => q[0])) * t + 3, Math.min(...hole.points.map(q => q[1])) * t + 3, '#e2caff');
        });
        (data?.walls || []).forEach((wall, i) => {
            const on = selected?.kind === 'wall' && selected.index === i;
            box(wall, wall.wallJump ? '#5ee6e6' : '#ff6f7d', on ? '#ff6f7d55' : '#ff6f7d22', [3, 2], on ? 3 : 1.5);
            if ((on || $('show-details').checked) && t >= 20 && wall.w >= 1) label(`${wall.wallJump ? 'wall jump' : 'parete'} ${wall.minZ || 0}–${wall.maxZ}`, wall.x * t + 3, (wall.y + wall.h) * t - 19, wall.wallJump ? '#8ff2f2' : '#ffb0b8');
        });
        (data?.falls || []).forEach((fall, i) => {
            const on = selected?.kind === 'fall' && selected.index === i;
            box(fall, '#5fb4ff', on ? '#5fb4ff55' : '#5fb4ff2c', [8, 4], on ? 3 : 1.5);
            label(`caduta → ${fall.to.mapId}`, fall.x * t + 3, (fall.y + fall.h / 2) * t - 8, '#a9d6ff');
        });
        (data?.platforms || []).forEach((p, i) => drawPlatform(p, selected?.kind === 'platform' && selected.index === i ? selected.point : -1, t, box, label));
        // Dove si arriva su questa mappa, cadendo da un'altra (o da questa).
        for (const [source, other] of Object.entries(state.entries)) for (const fall of other.falls || []) if (fall.to.mapId === state.mapId) {
            box(fall.to, '#5ff0c8', '#5ff0c81c', [2, 3], 2);
            label(`arrivo da ${source}`, fall.to.x * t + 3, fall.to.y * t + 3, '#a8f7df');
        }
        if (data?.recovery) {
            const cx = data.recovery.x * t, cy = data.recovery.y * t, on = selected?.kind === 'recovery';
            ctx.beginPath(); ctx.arc(cx, cy, Math.max(6, t * .3), 0, Math.PI * 2); ctx.lineWidth = on ? 4 : 2; ctx.strokeStyle = on ? '#fff' : '#7dffa0'; ctx.stroke();
            ctx.beginPath(); ctx.moveTo(cx - t * .18, cy); ctx.lineTo(cx + t * .18, cy); ctx.moveTo(cx, cy - t * .18); ctx.lineTo(cx, cy + t * .18); ctx.stroke();
        }
        drawReach(data, t);
        for (const event of state.map.events.filter(Boolean)) {
            const plane = data?.events?.[event.id], on = selected?.kind === 'event' && selected.id === String(event.id);
            const cx = (event.x + .5) * t, cy = (event.y + .5) * t;
            const pole = isPole(event), radius = Math.max(4, t * .22);
            ctx.beginPath();
            if (pole) { ctx.moveTo(cx, cy - radius * 1.4); ctx.lineTo(cx + radius * 1.4, cy); ctx.lineTo(cx, cy + radius * 1.4); ctx.lineTo(cx - radius * 1.4, cy); ctx.closePath(); }
            else ctx.arc(cx, cy, radius, 0, Math.PI * 2);
            ctx.fillStyle = plane ? color(plane.z || 0) : '#79bfff'; ctx.fill(); ctx.lineWidth = on ? 3 : 1; ctx.strokeStyle = on ? '#fff' : '#080d16'; ctx.stroke();
            if ((plane || pole) && t >= 20 && (on || pole || $('show-details').checked)) label(`${pole ? 'palo ' : ''}${plane ? 'z ' + (plane.z || 0) : 'senza quota'}`, cx + t * .25, cy - 8, plane ? color(plane.z || 0) : '#ffb0b8');
        }
        const corner = resizeCorner();
        if (corner) { ctx.fillStyle = '#fff'; ctx.fillRect(corner.x * t - 6, corner.y * t - 6, 12, 12); }
        if (state.draft) {
            const points = state.draft.points;
            outline(state.draft.hover ? [...points, state.draft.hover] : points, false);
            ctx.lineWidth = 2; ctx.strokeStyle = '#fff'; ctx.setLineDash([6, 4]); ctx.stroke(); ctx.setLineDash([]);
            points.forEach((point, i) => knob(point, i ? 7 : 13, i ? '#fff' : '#c99bff'));
        }
        if (state.drag?.mode === 'create' && state.drag.rect) box(state.drag.rect, '#fff', '#ffffff22', [4, 3], 2);
    }
    // Il rettangolo che si ridimensiona dall'angolo in basso a destra (per una piattaforma mobile, la partenza).
    function resizeCorner() {
        const s = state.selected;
        if (!s || !['surface', 'wall', 'fall', 'platform'].includes(s.kind)) return null;
        const o = element(); if (!o) return null;
        const at = s.kind === 'platform' ? o.path[0] : o;
        return {x: at.x + o.w, y: at.y + o.h};
    }
    const conditionText = w => 'se ' + [w.switch && `interr. ${w.switch}`, w.variable && `var. ${w.variable} ≥ ${w.atLeast ?? 1}`].filter(Boolean).join(' e ');
    function drawPlatform(p, active, t, box, label) {
        const centre = q => [(q.x + p.w / 2) * t, (q.y + p.h / 2) * t], on = active >= 0;
        // Il percorso, con la direzione; senza «torna indietro» l'ultima tappa va dritta alla prima.
        ctx.save(); ctx.strokeStyle = MOBILE; ctx.fillStyle = MOBILE; ctx.lineWidth = on ? 3 : 1.5; ctx.setLineDash([]);
        for (let j = 0; j < p.path.length - (p.pingpong ? 1 : 0); j++) {
            const [ax, ay] = centre(p.path[j]), [bx, by] = centre(p.path[(j + 1) % p.path.length]), length = Math.hypot(bx - ax, by - ay);
            if (length < 1) continue;
            ctx.beginPath(); ctx.moveTo(ax, ay); ctx.lineTo(bx, by); ctx.stroke();
            const ux = (bx - ax) / length, uy = (by - ay) / length, mx = (ax + bx) / 2, my = (ay + by) / 2, size = Math.max(6, t * .18);
            ctx.beginPath(); ctx.moveTo(mx + ux * size, my + uy * size); ctx.lineTo(mx - ux * size - uy * size, my - uy * size + ux * size);
            ctx.lineTo(mx - ux * size + uy * size, my - uy * size - ux * size); ctx.closePath(); ctx.fill();
        }
        ctx.restore();
        const stacked = new Map();
        p.path.forEach((q, j) => {
            const here = j === active, key = q.x + ',' + q.y, line = stacked.get(key) || 0; stacked.set(key, line + 1);
            box({x: q.x, y: q.y, w: p.w, h: p.h}, here ? '#ffffff' : MOBILE, j === 0 ? MOBILE + (on ? '55' : '33') : on ? MOBILE + '18' : null, j ? [6, 4] : null, here ? 3 : 1.5);
            if (on || j === 0) label(j === 0 ? `⇆ ${p.id} · z ${q.z || 0}` : `${j + 1} · z ${q.z || 0}`, q.x * t + 3, q.y * t + 3 + line * 17, '#f3c9ff');
            if (j === 0 && p.when) { stacked.set(key, line + 2); label(conditionText(p.when), q.x * t + 3, q.y * t + 3 + (line + 1) * 17, '#f3c9ff'); }
        });
        if (on || (p.path[0].z || 0) > 0 && $('show-art').checked) box(platformArt(p), MOBILE, null, [2, 3], 1);
        if (on && state.preview) {
            const q = platformAt(p, (performance.now() - state.preview.start) / 1000), raised = {x: q.x, y: q.y - q.z / 48, w: p.w, h: p.h};
            // Come nel gioco: a terra l'ombra e, in quota, l'impronta chiara (si vede anche sul vuoto); sotto la
            // piattaforma il fianco.
            if (q.z > 0) box({x: q.x, y: q.y, w: p.w, h: p.h}, '#00000000', '#00000055', null, 1);
            if (q.z >= 8) box({x: q.x, y: q.y, w: p.w, h: p.h}, '#9fe8ff', '#9fe8ff1a', [6, 4], 2);
            ctx.fillStyle = '#6b3380'; ctx.fillRect(raised.x * t, (raised.y + raised.h) * t, raised.w * t, t * 14 / 48);
            box(raised, '#ffffff', MOBILE + '99', null, 2);
        }
    }
    // Anteprima del movimento: gira finché la piattaforma resta scelta.
    function animate() {
        if (!state.preview) return;
        if (state.selected?.kind !== 'platform') { state.preview = null; refresh(); return; }
        draw(); state.preview.frame = requestAnimationFrame(animate);
    }
    function togglePreview() {
        if (state.preview) { cancelAnimationFrame(state.preview.frame); state.preview = null; refresh(); }
        else { state.preview = {start: performance.now()}; refresh(); animate(); }
    }
    function fit() {
        if (!state.map) return;
        const scale = Math.min((viewport.clientWidth - 40) / (state.map.width * 48), (viewport.clientHeight - 40) / (state.map.height * 48));
        state.view = {scale, x: (viewport.clientWidth - state.map.width * 48 * scale) / 2, y: (viewport.clientHeight - state.map.height * 48 * scale) / 2};
        zoomLabel(); draw();
    }
    const zoomLabel = () => { $('zoom').textContent = Math.round(state.view.scale * 100) + '%'; };
    function zoom(factor, cx = viewport.clientWidth / 2, cy = viewport.clientHeight / 2) {
        const v = state.view, scale = Math.max(.08, Math.min(4, v.scale * factor));
        v.x = cx - (cx - v.x) * scale / v.scale; v.y = cy - (cy - v.y) * scale / v.scale; v.scale = scale; zoomLabel(); draw();
    }

    // ---------------------------------------------------------------- pannelli
    const poles = () => state.map.events.filter(e => e && isPole(e)).map(e => ({x: e.x + .5, y: e.y + .5, z: entry()?.events?.[e.id]?.z || 0}));
    const arrivals = () => Object.values(state.entries).flatMap(other => (other.falls || []).filter(f => f.to.mapId === state.mapId).map(f => f.to));
    const reach = data => data && data.surfaces.length ? Reach.analyse(data, poles(), arrivals()) : {unreachable: [], stuck: [], platforms: []};
    // Anelli attorno alla superficie scelta, raggio dei pali e superfici dove non si arriva.
    function drawReach(data, t) {
        if (!data || !$('show-reach').checked) return;
        ctx.save();
        for (const i of reach(data).unreachable) {
            const s = data.surfaces[i];
            ctx.fillStyle = '#ff405055'; ctx.fillRect(s.x * t, s.y * t, s.w * t, s.h * t);
            ctx.strokeStyle = '#ff6070'; ctx.lineWidth = 3; ctx.setLineDash([]); ctx.strokeRect(s.x * t, s.y * t, s.w * t, s.h * t);
        }
        const around = state.selected?.kind === 'surface' && element();
        if (around) for (const [twice, color, dash] of [[false, '#ffffff', []], [true, '#ffe066', [8, 6]]]) {
            const r = Reach.jump(0, Reach.SPEED.run, twice) * t;
            ctx.beginPath(); ctx.roundRect(around.x * t - r, around.y * t - r, around.w * t + 2 * r, around.h * t + 2 * r, r);
            ctx.strokeStyle = color; ctx.lineWidth = 2; ctx.setLineDash(dash); ctx.stroke();
        }
        for (const pole of poles()) {
            ctx.beginPath(); ctx.arc(pole.x * t, pole.y * t, Reach.HOOK * t, 0, Math.PI * 2);
            ctx.strokeStyle = '#c59bff'; ctx.lineWidth = 2; ctx.setLineDash([3, 7]); ctx.stroke();
        }
        ctx.restore();
    }
    function warnings(data) {
        const out = [], info = state.maps.find(m => m.id === state.mapId);
        if (!state.installed) out.push('Il plugin FHD_TraversalMaps non è attivo nel progetto: il gioco non leggerà queste quote.');
        if (data && info && !info.enabled) out.push('La mappa non ha la nota <fusionTraversal:on>: aggiungila in RPG Maker (Proprietà mappa → Nota), altrimenti il Traversal resta spento.');
        if (!data) return out;
        if (![data.surfaces, data.platforms, data.falls].some(list => list?.length)) out.push('Senza superfici tutta la mappa sarebbe vuoto: aggiungi il suolo o togli le quote della mappa.');
        for (const fall of data.falls || []) {
            const target = state.entries[fall.to.mapId], info = state.maps.find(m => m.id === fall.to.mapId);
            const cx = fall.to.x + fall.to.w / 2, cy = fall.to.y + fall.to.h / 2;
            if (!target) out.push(`${fall.id}: la mappa d'arrivo ${fall.to.mapId} non ha quote, quindi lì si cadrebbe nel vuoto.`);
            else if (!target.surfaces.some(s => cx >= s.x && cx <= s.x + s.w && cy >= s.y && cy <= s.y + s.h)) out.push(`${fall.id}: al centro dell'arrivo non c'è una superficie.`);
            if (info && !info.enabled) out.push(`${fall.id}: la mappa d'arrivo non ha la nota <fusionTraversal:on>.`);
        }
        if (data.recovery && !data.surfaces.some(s => data.recovery.x >= s.x && data.recovery.x <= s.x + s.w && data.recovery.y >= s.y && data.recovery.y <= s.y + s.h))
            out.push('Il punto sicuro non sta su una superficie: il gioco lo ignora.');
        if (data.recovery && (data.holes || []).some(h => insidePolygon(h.points, data.recovery))) out.push('Il punto sicuro sta dentro una buca: il gioco lo ignora.');
        for (const hole of data.holes || []) {
            const xs = hole.points.map(q => q[0]), ys = hole.points.map(q => q[1]), z = hole.z || 0;
            if (!data.surfaces.some(s => !s.ramp && (s.z || 0) === z && s.x < Math.max(...xs) && Math.min(...xs) < s.x + s.w && s.y < Math.max(...ys) && Math.min(...ys) < s.y + s.h))
                out.push(`${hole.id}: a quota ${z} lì non c'è pavimento, quindi la buca non toglie niente.`);
        }
        const found = reach(data), names = list => list.map(i => data.surfaces[i].id).join(', ');
        const lost = found.unreachable.map(i => data.surfaces[i].id).concat(found.platforms.map(i => data.platforms[i].id));
        if (lost.length) out.push(`Non ci si arriva (stima): ${lost.join(', ')}.`);
        if (found.stuck.length) out.push(`Si arriva ma non si torna indietro (stima): ${names(found.stuck)}.`);
        for (const event of state.map.events.filter(Boolean)) if (isPole(event) && !data.events?.[event.id]) out.push(`Il palo (evento ${event.id}) non ha una quota: vale 0.`);
        const raised = data.surfaces.filter(s => (s.z || 0) > 0 && !s.ramp);
        const overlap = (a, b) => a.x < b.x + b.w && b.x < a.x + a.w && a.y < b.y + b.h && b.y < a.y + a.h;
        const mobile = data.platforms || [];
        const drawn = raised.map(s => ({id: s.id, rect: artRect(s)})).concat(mobile.map(p => ({id: p.id, rect: platformArt(p)})));
        for (let i = 0; i < drawn.length; i++) for (let j = i + 1; j < drawn.length; j++)
            if (overlap(drawn[i].rect, drawn[j].rect)) out.push(`${drawn[i].id} e ${drawn[j].id}: i disegni si sovrappongono a schermo; per casella si può disegnare un solo piano alto.`);
        if (mobile.length && data.tileCollision !== false) out.push('Con «Vale anche la passabilità dei tile», sulle piattaforme mobili il gioco userebbe i tile che hanno sotto: conviene toglierla.');
        for (const p of mobile) {
            if (!hasArt(platformArt(p))) out.push(`${p.id}: nessun disegno sui livelli 3-4 nella posizione di partenza; il gioco mostra una lastra semplice.`);
            if (new Set(p.path.map(q => `${q.x},${q.y},${q.z || 0}`)).size < 2) out.push(`${p.id}: le tappe coincidono, non si muove.`);
            const wall = blockingWall(data, p);
            if (wall) out.push(`${p.id} passa attraverso la parete ${wall.id}: chi ci sta sopra lì resta indietro.`);
            const {switch: lever, variable} = p.when || {}, system = window.$dataSystem;
            if (lever && system && lever >= system.switches.length) out.push(`${p.id}: l'interruttore ${lever} non esiste nel progetto, quindi resta ferma.`);
            if (variable && system && variable >= system.variables.length) out.push(`${p.id}: la variabile ${variable} non esiste nel progetto, quindi resta ferma.`);
            if ([8, 9].includes(lever) || [11, 37, 38, 227].includes(variable)) out.push(`${p.id}: la condizione usa un interruttore o una variabile del vecchio salto: meglio sceglierne altri.`);
        }
        if (!data.surfaces.some(s => (s.z || 0) === 0)) out.push('Nessuna superficie a quota 0: fuori dalle superfici c\'è il vuoto.');
        return out;
    }
    function field(label, value, apply, options = {}) {
        const row = document.createElement('label'), name = document.createElement('span'); name.textContent = label;
        let input;
        if (options.choices) { input = document.createElement('select'); for (const c of options.choices) input.add(new Option(c, c)); input.value = value; }
        else { input = document.createElement('input'); input.type = options.type || 'number'; if (input.type === 'checkbox') input.checked = !!value; else { input.value = value; input.step = options.step || 'any'; } }
        input.onchange = () => {
            if (input.type === 'number' && (input.value === '' || !Number.isFinite(+input.value))) { refresh(); return; }
            apply(input.type === 'checkbox' ? input.checked : input.type === 'number' ? +input.value : input.value);
        };
        row.append(name, input); return row;
    }
    function heightField(label, value, apply) {
        const box = document.createElement('div'); box.className = 'height';
        const presets = document.createElement('div'); presets.className = 'presets';
        for (const z of [0, 48, 96, 144]) presets.append(action(String(z), () => apply(z)));
        box.append(field(label, value, apply, {step: 12}), presets, Object.assign(document.createElement('small'), {textContent: meaning(value)}));
        return box;
    }
    function action(text, run) { const b = document.createElement('button'); b.type = 'button'; b.textContent = text; b.onclick = run; return b; }
    function inspector(data) {
        const current = element(), s = state.selected, box = $('selection'), fields = $('fields'), actions = $('selection-actions');
        box.hidden = !current; fields.replaceChildren(); actions.replaceChildren();
        if (!current) return;
        const edit = mutate => change(d => {
            const o = element(d, s), wall = s.kind === 'surface' ? under(d, o) : -1;
            mutate(o); if (s.kind === 'surface') follow(d, o, wall);
        });
        if (s.kind === 'recovery') {
            $('selection-title').textContent = 'Punto sicuro';
            for (const key of ['x', 'y']) fields.append(field(key.toUpperCase() + ' (caselle)', current[key], v => edit(o => { o[key] = v; })));
            actions.append(action('Elimina', remove)); return;
        }
        if (s.kind === 'hole') {
            $('selection-title').textContent = 'Buca';
            fields.append(nameField(data, current, s, edit),
                heightField('Quota del pavimento che toglie', current.z || 0, v => edit(o => { if (v) o.z = v; else delete o.z; })),
                Object.assign(document.createElement('p'), {className: 'hint', textContent:
                    `${current.points.length} angoli. Trascina un angolo per spostarlo, un punto in mezzo a un lato per aggiungerne uno, Ctrl+clic su un angolo per toglierlo. ` +
                    'La stima «Portata» non tiene conto delle buche.'}));
            actions.append(action('Elimina', remove)); return;
        }
        if (s.kind === 'platform') return platformInspector(data, current, s, fields, actions, edit);
        if (s.kind === 'fall') {
            $('selection-title').textContent = 'Caduta in un\'altra mappa';
            fields.append(nameField(data, current, s, edit));
            for (const [key, label] of [['x', 'X'], ['y', 'Y'], ['w', 'Larghezza'], ['h', 'Profondità']])
                fields.append(field(label + ' del vuoto', current[key], v => { if ((key === 'w' || key === 'h') && v <= 0) refresh(); else edit(o => { o[key] = v; }); }));
            const row = field('Arrivo nella mappa', current.to.mapId, v => edit(o => { o.to.mapId = +v; }), {choices: []});
            const select = row.querySelector('select');
            for (const m of state.maps) select.add(new Option(`${m.id} · ${m.name}`, m.id));
            select.value = current.to.mapId; fields.append(row);
            const look = (label, key, options) => {
                const line = field(label, '', v => edit(o => { if (v) o[key] = v; else delete o[key]; }), {choices: []});
                const choose = line.querySelector('select');
                for (const [value, text] of options) choose.add(new Option(text, value));
                choose.value = current[key] || ''; fields.append(line);
            };
            look('Sfondo mentre si cade', 'theme', [['', 'Abisso (blu scuro)'], ['cielo', 'Cielo'], ['grotta', 'Grotta'], ['nebbia', 'Nebbia']]);
            look('Immagine al posto del tema', 'image', [['', 'Nessuna'], ...state.parallaxes.map(name => [name, name])]);
            for (const [key, label] of [['x', 'Arrivo X'], ['y', 'Arrivo Y'], ['w', 'Arrivo larghezza'], ['h', 'Arrivo profondità']])
                fields.append(field(label, current.to[key], v => edit(o => { o.to[key] = v; })));
            fields.append(field('Si arriva da (pixel in alto)', current.to.height ?? 420, v => edit(o => { o.to.height = v; }), {step: 24}));
            actions.append(action('Scegli l\'arrivo sulla mappa', () => {
                state.landing = {source: state.mapId, index: s.index}; load(current.to.mapId);
                notice(`Trascina sulla mappa «${mapName(current.to.mapId)}» il rettangolo dove si atterra. Esc annulla.`);
            }), action('Elimina', remove)); return;
        }
        if (s.kind === 'event') {
            const event = state.map.events[+s.id];
            $('selection-title').textContent = `Evento ${s.id} · ${event?.name || ''}`;
            fields.append(heightField('Altezza', current.z || 0, v => edit(o => { o.z = v; })),
                field('Si muove fra i piani', current.mobile, v => edit(o => { if (v) o.mobile = true; else delete o.mobile; }), {type: 'checkbox'}));
            actions.append(action('Togli la quota', remove)); return;
        }
        $('selection-title').textContent = s.kind === 'wall' ? 'Parete' : current.ramp ? 'Rampa' : 'Piattaforma';
        fields.append(nameField(data, current, s, edit));
        for (const [key, label] of [['x', 'X'], ['y', 'Y'], ['w', 'Larghezza'], ['h', 'Profondità']])
            fields.append(field(label + ' (caselle)', current[key], v => { if ((key === 'w' || key === 'h') && v <= 0) refresh(); else edit(o => { o[key] = v; }); }));
        if (s.kind === 'wall') {
            fields.append(heightField('Base', current.minZ || 0, v => edit(o => { o.minZ = v; })),
                heightField('Cima', current.maxZ, v => edit(o => { o.maxZ = v; })),
                field('Si può fare wall jump', current.wallJump, v => edit(o => { if (v) o.wallJump = true; else delete o.wallJump; }), {type: 'checkbox'}));
        } else if (current.ramp) {
            fields.append(field('Sale lungo', current.ramp.axis, v => edit(o => { o.ramp.axis = v; }), {choices: ['x', 'y']}),
                heightField(`Altezza al bordo ${current.ramp.axis === 'x' ? 'sinistro' : 'alto'}`, current.ramp.from, v => edit(o => { o.ramp.from = v; })),
                heightField(`Altezza al bordo ${current.ramp.axis === 'x' ? 'destro' : 'basso'}`, current.ramp.to, v => edit(o => { o.ramp.to = v; })));
        } else {
            fields.append(heightField('Altezza', current.z || 0, v => edit(o => { o.z = v; })));
            if ((current.z || 0) > 0) fields.append(field('Chiusa sotto (non ci si passa)', under(data, current) >= 0, v => change(d => {
                const o = element(d, s), wall = under(d, o);
                if (v && wall < 0) list(d, 'wall').push(wallUnder(d, o)); else if (!v && wall >= 0) d.walls.splice(wall, 1);
            }), {type: 'checkbox'}));
        }
        actions.append(action('Duplica', () => { change(d => { const source = element(d, s), wall = s.kind === 'surface' ? under(d, source) : -1;
            const copy = clone(source); copy.id = freeName(d, s.kind, copy.id);
            copy.x = Math.min(state.map.width - copy.w, copy.x + 1); delete copy.art; list(d, s.kind).push(copy); if (wall >= 0) d.walls.push(wallUnder(d, copy)); }); state.selected = {kind: s.kind, index: list(entry(), s.kind).length - 1}; refresh(); }),
            action('Elimina', remove));
    }
    const nameField = (data, current, s, edit) => field('Nome', current.id, v => {
        if (v && !named(data, s.kind).some(o => o !== current && o.id === v)) edit(o => { o.id = v; });
        else { notice('Il nome deve essere unico.', true); refresh(); }
    }, {type: 'text'});
    // Condizioni come quelle di una pagina evento: se non sono vere, nel gioco la piattaforma resta dov'è.
    function conditionFields(current, fields, edit) {
        const set = (key, value) => edit(o => {
            const when = {...o.when};
            if (value) when[key] = value; else delete when[key];
            if (!when.variable) delete when.atLeast; else when.atLeast ??= 1;
            if (when.switch || when.variable) o.when = when; else delete o.when;
        });
        for (const [key, label, none, names] of [['switch', 'Solo con l\'interruttore', '— nessuno —', window.$dataSystem?.switches],
            ['variable', 'Solo se la variabile', '— nessuna —', window.$dataSystem?.variables]]) {
            const chosen = current.when?.[key], line = field(label, '', v => set(key, +v), {choices: []}), list = line.querySelector('select');
            const name = id => `${String(id).padStart(4, '0')} ${names?.[id] || ''}`.trim();
            list.add(new Option(none, ''));
            for (let id = 1; id < (names?.length || 0); id++) list.add(new Option(name(id), id));
            if (chosen && !(chosen < names?.length)) list.add(new Option(name(chosen), chosen));
            list.value = chosen || ''; fields.append(line);
        }
        if (current.when?.variable) fields.append(field('…è almeno', current.when.atLeast ?? 1, v => edit(o => { o.when.atLeast = v; })));
    }
    function platformInspector(data, current, s, fields, actions, edit) {
        $('selection-title').textContent = 'Piattaforma mobile';
        fields.append(nameField(data, current, s, edit));
        const {width, height} = state.map, home = current.path[0];
        for (const [key, label, max] of [['w', 'Larghezza', width - Math.max(...current.path.map(q => q.x))], ['h', 'Profondità', height - Math.max(...current.path.map(q => q.y))]])
            fields.append(field(label + ' (caselle)', current[key], v => { if (v <= 0) refresh(); else edit(o => { o[key] = Math.min(v, max); }); }));
        for (const [key, label, fallback] of [['speed', 'Velocità (caselle al secondo)', SPEED], ['lift', 'Salita e discesa (caselle al secondo)', current.speed ?? LIFT]])
            fields.append(field(label, fluid(current[key] ?? fallback), v => { if (v <= 0) refresh(); else edit(o => { o[key] = fluid(v); }); }, {step: .625}));
        fields.append(field('Sosta a ogni tappa (secondi)', current.wait ?? WAIT, v => { if (v < 0) refresh(); else edit(o => { o.wait = v; }); }, {step: .5}),
            field('Torna indietro per la stessa strada', current.pingpong, v => edit(o => { if (v) o.pingpong = true; else delete o.pingpong; }), {type: 'checkbox'}));
        conditionFields(current, fields, edit);
        const table = document.createElement('div'); table.className = 'stops';
        for (const text of ['Tappa', 'X', 'Y', 'Quota', 'Sosta', '']) table.append(Object.assign(document.createElement('span'), {textContent: text}));
        const move = (point, axis, value) => edit(o => {
            const limit = axis === 'x' ? width - o.w : height - o.h, next = Math.max(0, Math.min(limit, value)), before = o.path[point][axis];
            o.path[point][axis] = next;
            if (point === 0) shiftArt(o, axis === 'x' ? next - before : 0, axis === 'y' ? next - before : 0);
        });
        current.path.forEach((q, j) => {
            const pick = action(String(j + 1), () => { state.selected = {kind: 'platform', index: s.index, point: j}; refresh(); });
            pick.setAttribute('aria-current', j === s.point); pick.title = j ? `Tappa ${j + 1}` : 'Partenza';
            const cell = (label, value, apply, fallback) => {
                const input = document.createElement('input'); input.type = 'number'; input.step = 'any'; input.value = value ?? '';
                input.setAttribute('aria-label', `Tappa ${j + 1} ${label}`); if (fallback !== undefined) input.placeholder = String(fallback);
                input.onchange = () => {
                    if (input.value === '' && fallback !== undefined) return apply(undefined);
                    if (input.value === '' || !Number.isFinite(+input.value)) return refresh();
                    apply(+input.value);
                };
                return input;
            };
            table.append(pick, cell('X', q.x, v => move(j, 'x', v)), cell('Y', q.y, v => move(j, 'y', v)),
                cell('quota', q.z || 0, v => edit(o => { o.path[j].z = v; })),
                cell('sosta', q.wait, v => edit(o => { if (v === undefined) delete o.path[j].wait; else o.path[j].wait = Math.max(0, v); }), current.wait ?? WAIT),
                current.path.length > 2 ? action('✕', () => removeStop(s.index, j)) : document.createElement('span'));
        });
        const hint = document.createElement('small'); hint.className = 'hint';
        hint.textContent = `Giro completo: ${period(current).toFixed(1).replace('.', ',')} s. Le velocità vanno a passi di 0,625 per restare fluide. Trascina le tappe sulla mappa; con Ctrl si sposta tutto il percorso. ` +
            `Il disegno si prende dai livelli 3-4 alla partenza${(home.z || 0) > 0 ? ', alzato come i piani alti' : ''}.` +
            (current.when ? ' Se la condizione non è vera resta dov\'è; l\'anteprima la considera vera.' : '');
        fields.append(table, hint);
        actions.append(action(state.preview ? '⏸ Ferma anteprima' : '▶ Anteprima', togglePreview), action('＋ Tappa', () => {
            const at = Math.min(s.point ?? current.path.length - 1, current.path.length - 1), stop = nextStop(current, current.path[at]);
            state.selected = {kind: 'platform', index: s.index, point: at + 1};
            edit(o => { o.path.splice(at + 1, 0, stop); });
        }), action('Duplica', () => {
            const index = data.platforms.length;
            state.selected = {kind: 'platform', index, point: 0};
            change(d => {
                const copy = clone(d.platforms[s.index]); copy.id = freeName(d, 'platform', copy.id); delete copy.art;
                const dx = Math.min(1, width - copy.w - Math.max(...copy.path.map(q => q.x)));
                for (const q of copy.path) q.x = round(q.x + dx);
                d.platforms.push(copy);
            });
        }), action('Elimina', () => { state.selected = {kind: 'platform', index: s.index, point: 0}; remove(); }));
    }
    function items(data) {
        const box = $('items'); box.replaceChildren(); $('list').hidden = !data;
        if (!data) return;
        const add = (text, selection, on) => { const b = action(text, () => { state.selected = selection; refresh(); }); b.setAttribute('aria-current', on); box.append(b); };
        const s = state.selected;
        data.surfaces.forEach((o, i) => add(`${o.ramp ? '◢' : '▭'} ${o.id} · ${o.ramp ? o.ramp.from + '→' + o.ramp.to : 'z ' + (o.z || 0)}`, {kind: 'surface', index: i}, s?.kind === 'surface' && s.index === i));
        (data.walls || []).forEach((o, i) => add(`▮ ${o.id} · ${o.minZ || 0}–${o.maxZ}`, {kind: 'wall', index: i}, s?.kind === 'wall' && s.index === i));
        (data.platforms || []).forEach((o, i) => add(`⇆ ${o.id} · ${o.path.length} tappe`, {kind: 'platform', index: i, point: 0}, s?.kind === 'platform' && s.index === i));
        (data.falls || []).forEach((o, i) => add(`▼ ${o.id} · → mappa ${o.to.mapId}`, {kind: 'fall', index: i}, s?.kind === 'fall' && s.index === i));
        (data.holes || []).forEach((o, i) => add(`◌ ${o.id} · ${o.points.length} angoli`, {kind: 'hole', index: i}, s?.kind === 'hole' && s.index === i));
        if (data.recovery) add(`⊕ punto sicuro · ${data.recovery.x}, ${data.recovery.y}`, {kind: 'recovery'}, s?.kind === 'recovery');
        for (const [id, plane] of Object.entries(data.events || {})) add(`● evento ${id} · z ${plane.z || 0}`, {kind: 'event', id}, s?.kind === 'event' && s.id === id);
        $('list-title').textContent = `Elementi (${box.children.length})`;
    }
    function mapList() {
        const box = $('maps'), search = $('map-search').value.trim().toLowerCase(); box.replaceChildren();
        for (const m of state.maps.filter(m => `${m.id} ${m.name}`.toLowerCase().includes(search))) {
            const b = action(`${String(m.id).padStart(3, '0')} · ${m.name}`, () => load(m.id));
            b.title = b.textContent; b.setAttribute('aria-current', m.id === state.mapId); if (state.entries[m.id]) b.classList.add('has-data'); box.append(b);
        }
    }
    function refresh() {
        if (state.selected && !element()) state.selected = null;
        if (state.selected?.kind === 'platform') state.selected.point = Math.max(0, Math.min(state.selected.point ?? 0, element().path.length - 1));
        else if (state.preview) { cancelAnimationFrame(state.preview.frame); state.preview = null; }
        const data = entry();
        $('start').hidden = !state.map || !!data; $('map-settings').hidden = !data;
        // Col motore attuale una mappa senza quote è già giocabile: si aggiunge geometria solo quando serve.
        $('start-text').textContent = state.needsNote ? 'Questa mappa non ha ancora quote.' : 'Terreno piano a quota 0. Movimento e salto già disponibili.';
        if (data) {
            $('tile-collision').checked = data.tileCollision !== false; $('fall-limit').value = data.fallLimitZ ?? -288;
            $('tile-hint').textContent = data.tileCollision !== false
                ? 'I muri disegnati coi tile continuano a fermare Yato.'
                : 'I tile non fermano più nessuno: decidono solo le superfici e le pareti disegnate qui.';
        }
        $('undo').disabled = !state.canUndo; $('redo').disabled = !state.canRedo; $('save').disabled = !state.dirty || state.saving;
        $('identity').textContent = (state.map ? `Mappa ${state.mapId} · ${state.map.width}×${state.map.height}` : '') + (state.dirty ? ' · modifiche non salvate' : '');
        const box = $('warnings'); box.replaceChildren(...(state.map ? warnings(data) : []).map(text => Object.assign(document.createElement('p'), {textContent: text})));
        for (const b of document.querySelectorAll('[data-tool]')) b.setAttribute('aria-pressed', b.dataset.tool === state.tool);
        const info = state.maps.find(m => m.id === state.mapId);
        if (data && info && !info.enabled) box.prepend(action('Accendi il Traversal su questa mappa', () => post({type: 'enableMap', mapId: state.mapId})));
        newHeight(); inspector(data); items(data); mapList(); draw();
    }

    const newHeight = () => { $('new-z').title = `${$('new-z').value || 0}: ${meaning(+$('new-z').value || 0)}`; $('new-hint').textContent = `Nuovi elementi: ${meaning(+$('new-z').value || 0)}`; };

    // ---------------------------------------------------------------- puntatore
    const local = e => { const r = canvas.getBoundingClientRect(); return {px: e.clientX - r.left, py: e.clientY - r.top}; };
    const tile = e => { const {px, py} = local(e), t = 48 * state.view.scale; return {x: (px - state.view.x) / t, y: (py - state.view.y) / t}; };
    const snap = (value, e, floor) => { const step = e.shiftKey ? .5 : 1; return (floor === undefined ? Math.round : floor ? Math.floor : Math.ceil)(value / step) * step; };
    const inside = (r, p) => p.x >= r.x && p.y >= r.y && p.x <= r.x + r.w && p.y <= r.y + r.h;
    function hit(p) {
        const data = entry(); if (!data) return null;
        const event = state.map.events.filter(Boolean).find(v => data.events?.[v.id] && p.x >= v.x && p.y >= v.y && p.x < v.x + 1 && p.y < v.y + 1);
        if (event) return {kind: 'event', id: String(event.id)};
        if (data.recovery && Math.hypot(p.x - data.recovery.x, p.y - data.recovery.y) < .4) return {kind: 'recovery'};
        // il più piccolo sotto il puntatore: il suolo a tutta mappa non copre gli altri
        const found = [];
        (data.platforms || []).forEach((o, index) => o.path.forEach((q, point) => { if (inside({x: q.x, y: q.y, w: o.w, h: o.h}, p)) found.push({kind: 'platform', index, point, area: o.w * o.h - .003}); }));
        data.surfaces.forEach((o, index) => { if (inside(o, p)) found.push({kind: 'surface', index, area: o.w * o.h}); });
        (data.walls || []).forEach((o, index) => { if (inside(o, p)) found.push({kind: 'wall', index, area: o.w * o.h - .001}); });
        (data.falls || []).forEach((o, index) => { if (inside(o, p)) found.push({kind: 'fall', index, area: o.w * o.h - .002}); });
        (data.holes || []).forEach((o, index) => { if (insidePolygon(o.points, p)) found.push({kind: 'hole', index, area: polygonArea(o.points) - .0025}); });
        if (state.selected && found.some(f => f.kind === state.selected.kind && f.index === state.selected.index && f.point === state.selected.point)) return state.selected;
        found.sort((a, b) => a.area - b.area);
        if (!found.length) return null;
        const {kind, index, point} = found[0];
        return point === undefined ? {kind, index} : {kind, index, point};
    }
    canvas.addEventListener('pointerdown', e => {
        if (!state.map) return;
        viewport.focus(); canvas.setPointerCapture(e.pointerId);
        if (e.button === 1 || e.button === 2) { state.pan = {x: e.clientX - state.view.x, y: e.clientY - state.view.y}; e.preventDefault(); return; }
        const p = tile(e), data = entry(); if (e.button !== 0) return;
        const onMap = p.x >= 0 && p.y >= 0 && p.x < state.map.width && p.y < state.map.height;
        if (state.landing) { if (onMap) state.drag = {mode: 'create', from: p, rect: null}; return; }
        if (!data) return;
        if (state.tool === 'recovery') {
            if (!onMap) return;
            change(d => { d.recovery = {x: Math.floor(p.x) + .5, y: Math.floor(p.y) + .5}; });
            state.selected = {kind: 'recovery'}; state.tool = 'select'; refresh(); return;
        }
        if (state.tool === 'event') {
            const event = state.map.events.filter(Boolean).find(v => Math.floor(p.x) === v.x && Math.floor(p.y) === v.y);
            if (!event) { state.selected = null; refresh(); return; }
            state.selected = {kind: 'event', id: String(event.id)};
            if (!data.events?.[event.id]) change(d => { (d.events ||= {})[event.id] = {z: +$('new-z').value || 0}; }); else refresh();
            return;
        }
        if (state.tool === 'hole') {
            if (state.draft) return draftClick(p);
            if (onMap) state.drag = {mode: 'create', from: p, at: corner2(p), rect: null};
            return;
        }
        if (state.tool !== 'select') {
            if (p.x < 0 || p.y < 0 || p.x >= state.map.width || p.y >= state.map.height) return;
            state.drag = {mode: 'create', from: p, rect: null}; return;
        }
        const sized = () => state.selected && ['surface', 'wall', 'fall'].includes(state.selected.kind) && element();
        const corner = resizeCorner(), grab = 9 / (48 * state.view.scale);
        const attached = () => state.selected?.kind === 'surface' ? under(entry(), element()) : -1;
        if (corner && Math.abs(p.x - corner.x) < grab && Math.abs(p.y - corner.y) < grab) { state.drag = {mode: 'resize', original: clone(element()), wall: attached()}; return; }
        // Gli angoli della buca scelta hanno la precedenza, anche se stanno fuori dalla forma.
        if (state.selected?.kind === 'hole') {
            const hole = element(), index = state.selected.index;
            const vertex = hole.points.findIndex(point => near(point, p)), middle = vertex < 0 ? midpoints(hole.points).findIndex(point => near(point, p)) : -1;
            if (vertex >= 0 && e.ctrlKey) { if (hole.points.length > 3) change(d => { d.holes[index].points.splice(vertex, 1); }); return; }
            if (vertex >= 0) { state.drag = {mode: 'vertex', from: p, vertex, original: clone(hole)}; return; }
            if (middle >= 0 && hole.points.length < 256) {
                hole.points.splice(middle + 1, 0, midpoints(hole.points)[middle]);
                state.drag = {mode: 'vertex', from: p, vertex: middle + 1, original: clone(hole), moved: true}; draw(); return;
            }
        }
        state.selected = hit(p);
        if (state.selected?.kind === 'hole') { state.drag = {mode: 'shape', from: p, original: clone(element())}; refresh(); return; }
        if (state.selected?.kind === 'platform') { state.drag = {mode: 'stop', from: p, original: clone(element()), whole: e.ctrlKey}; refresh(); return; }
        const picked = sized();
        state.drag = picked ? {mode: 'move', from: p, original: clone(picked), wall: attached()} : null;
        refresh();
    });
    canvas.addEventListener('pointermove', e => {
        if (state.pan) { state.view.x = e.clientX - state.pan.x; state.view.y = e.clientY - state.pan.y; draw(); return; }
        if (!state.map) return;
        const p = tile(e), over = p.x >= 0 && p.y >= 0 && p.x < state.map.width && p.y < state.map.height;
        $('cursor').textContent = over ? `Casella ${Math.floor(p.x)}, ${Math.floor(p.y)}` : '';
        if (state.draft) { state.draft.hover = corner2(p); draw(); return; }
        const drag = state.drag; if (!drag) return;
        const limit = (v, max) => Math.max(0, Math.min(max, v));
        if (drag.mode === 'create') {
            const grid = state.tool === 'hole' && !state.landing ? HALF : e;
            const ax = snap(Math.min(drag.from.x, p.x), grid, true), ay = snap(Math.min(drag.from.y, p.y), grid, true);
            const bx = snap(Math.max(drag.from.x, p.x), grid, false), by = snap(Math.max(drag.from.y, p.y), grid, false);
            const x = limit(ax, state.map.width), y = limit(ay, state.map.height);
            drag.rect = {x, y, w: limit(bx, state.map.width) - x, h: limit(by, state.map.height) - y};
            drag.moved ||= Math.hypot(p.x - drag.from.x, p.y - drag.from.y) > .4;
        } else if (drag.mode === 'vertex') {
            const o = element(); if (!o) return;
            o.points[drag.vertex] = corner2(p);
            drag.moved ||= o.points[drag.vertex].join() !== drag.original.points[drag.vertex]?.join();
        } else if (drag.mode === 'shape') {
            const o = element(); if (!o) return;
            const xs = drag.original.points.map(q => q[0]), ys = drag.original.points.map(q => q[1]);
            const dx = Math.max(-Math.min(...xs), Math.min(state.map.width - Math.max(...xs), snap(p.x - drag.from.x, HALF)));
            const dy = Math.max(-Math.min(...ys), Math.min(state.map.height - Math.max(...ys), snap(p.y - drag.from.y, HALF)));
            o.points = drag.original.points.map(([x, y]) => [round(x + dx), round(y + dy)]);
            drag.moved = dx !== 0 || dy !== 0;
        } else if (drag.mode === 'stop' || drag.original.path) {
            const o = element(); if (o) drag.moved = movePlatform(drag, o, p, e);
        } else {
            const o = element(); if (!o) return;
            const original = drag.original;
            if (drag.mode === 'move') {
                o.x = round(limit(original.x + snap(p.x - drag.from.x, e), state.map.width - o.w));
                o.y = round(limit(original.y + snap(p.y - drag.from.y, e), state.map.height - o.h));
            } else {
                o.w = round(Math.max(.5, limit(snap(p.x, e), state.map.width) - o.x));
                o.h = round(Math.max(.5, limit(snap(p.y, e), state.map.height) - o.y));
            }
            if (drag.wall >= 0) follow(entry(), o, drag.wall);
            drag.moved = o.x !== original.x || o.y !== original.y || o.w !== original.w || o.h !== original.h;
        }
        draw();
    });
    // Trascinamento di una tappa (o di tutto il percorso con Ctrl) e ridimensionamento, restando dentro la mappa.
    function movePlatform(drag, o, p, e) {
        const original = drag.original, {width, height} = state.map;
        if (drag.mode === 'resize') {
            const home = o.path[0];
            o.w = round(Math.max(.5, Math.min(snap(p.x, e) - home.x, width - Math.max(...o.path.map(q => q.x)))));
            o.h = round(Math.max(.5, Math.min(snap(p.y, e) - home.y, height - Math.max(...o.path.map(q => q.y)))));
            return o.w !== original.w || o.h !== original.h;
        }
        const moved = drag.whole ? original.path.map((_, j) => j) : [state.selected.point];
        const clampTo = (value, key, max) => Math.max(-Math.min(...moved.map(j => original.path[j][key])), Math.min(max - Math.max(...moved.map(j => original.path[j][key])), value));
        const dx = clampTo(snap(p.x - drag.from.x, e), 'x', width - o.w), dy = clampTo(snap(p.y - drag.from.y, e), 'y', height - o.h);
        for (const j of moved) { o.path[j].x = round(original.path[j].x + dx); o.path[j].y = round(original.path[j].y + dy); }
        if (original.art && moved.includes(0)) o.art = {...original.art, x: round(original.art.x + dx), y: round(original.art.y + dy)};
        return dx !== 0 || dy !== 0;
    }
    canvas.addEventListener('pointerup', () => {
        state.pan = null; const drag = state.drag; state.drag = null; if (!drag) return;
        if (drag.mode === 'create' && state.tool === 'hole' && !state.landing) {
            // Trascinando nasce una buca rettangolare; con un clic si comincia una forma libera, angolo per angolo.
            const r = drag.rect, dragged = drag.moved && r && r.w > 0 && r.h > 0;
            if (dragged) return addHole(rectPoints(r));
            state.draft = {points: [drag.at]}; draw(); return;
        }
        if (drag.mode === 'create') {
            const r = drag.rect; if (!r || r.w <= 0 || r.h <= 0) { draw(); return; }
            if (state.landing) { finishLanding(r); return; }
            if (state.tool === 'fall') {
                const other = state.maps.find(m => m.id !== state.mapId && state.entries[m.id]) || state.maps.find(m => m.id !== state.mapId);
                change(d => { list(d, 'fall').push({id: freeName(d, 'fall', 'caduta'), ...r, to: {mapId: other?.id || state.mapId, x: 0, y: 0, w: Math.min(r.w, 6), h: Math.min(r.h, 6), height: 420}}); });
                state.selected = {kind: 'fall', index: list(entry(), 'fall').length - 1}; state.tool = 'select'; refresh(); return;
            }
            if (state.tool === 'platform') {
                // Nasce con due tappe: si muove subito, poi le tappe si spostano dove serve.
                const z = +$('new-z').value || 0;
                state.tool = 'select';
                state.selected = {kind: 'platform', index: (entry().platforms || []).length, point: 1};
                change(d => {
                    const made = {id: freeName(d, 'platform', 'piattaforma'), w: r.w, h: r.h, speed: SPEED, lift: LIFT, wait: WAIT, pingpong: true, path: [{x: r.x, y: r.y, z}]};
                    made.path.push(nextStop(made, made.path[0], Math.max(3, r.w + 1)));
                    list(d, 'platform').push(made);
                });
                return;
            }
            const kind = state.tool === 'wall' ? 'wall' : 'surface', z = +$('new-z').value || 0;
            change(d => {
                const id = freeName(d, kind, state.tool === 'wall' ? 'parete' : state.tool === 'ramp' ? 'rampa' : 'piano');
                const made = state.tool === 'wall' ? {id, ...r, minZ: 0, maxZ: z || 96}
                    : state.tool === 'ramp' ? {id, z: 0, ...r, ramp: slope(d, r, z || 96)}
                    : {id, z, ...r};
                list(d, kind).push(made);
                if (state.tool === 'surface' && z > 0) list(d, 'wall').push(wallUnder(d, made));
            });
            state.selected = {kind, index: list(entry(), kind).length - 1}; state.tool = 'select'; refresh();
        } else if (drag.moved) commit(clone(entry()));
    });
    // L'arrivo si disegna sulla mappa di destinazione, ma appartiene alla caduta della mappa di partenza.
    function finishLanding(rect) {
        const {source, index} = state.landing; state.landing = null;
        const next = clone(state.entries[source]); Object.assign(next.falls[index].to, rect);
        state.entries[source] = next; post({type: 'edit', mapId: source, entry: next});
        state.pick = {kind: 'fall', index}; notice(''); load(source);
    }
    canvas.addEventListener('contextmenu', e => e.preventDefault());
    canvas.addEventListener('wheel', e => { e.preventDefault(); const {px, py} = local(e); zoom(e.deltaY < 0 ? 1.15 : 1 / 1.15, px, py); }, {passive: false});

    // ---------------------------------------------------------------- comandi
    for (const b of document.querySelectorAll('[data-tool]')) b.onclick = () => { state.tool = b.dataset.tool; state.draft = null; refresh(); };
    $('undo').onclick = () => post({type: 'undo'});
    $('redo').onclick = () => post({type: 'redo'});
    $('save').onclick = () => post({type: 'save'});
    // Il suolo nasce con la passabilità dei tile: la stanza resta com'era finché non si aggiunge altro.
    $('enable').onclick = () => commit({tileCollision: true, fallLimitZ: -288,
        surfaces: [{id: 'suolo', z: 0, x: 0, y: 0, w: state.map.width, h: state.map.height}], walls: [], events: {}});
    let armed = 0;
    $('disable').onclick = () => {
        if (Date.now() - armed > 4000) { armed = Date.now(); notice('Premi di nuovo per togliere tutte le quote di questa mappa (si può annullare).'); return; }
        armed = 0; state.selected = null; commit(null);
    };
    $('tile-collision').onchange = () => change(d => { d.tileCollision = $('tile-collision').checked; });
    $('fall-limit').onchange = () => { const v = +$('fall-limit').value; if ($('fall-limit').value !== '' && Number.isFinite(v)) change(d => { d.fallLimitZ = v; }); else refresh(); };
    $('show-art').onchange = draw; $('show-reach').onchange = draw; $('show-details').onchange = draw; $('new-z').oninput = newHeight;
    $('zoom-in').onclick = () => zoom(1.25); $('zoom-out').onclick = () => zoom(.8); $('fit').onclick = fit;
    $('map-search').oninput = mapList;
    window.addEventListener('resize', draw);
    const TOOLS = {v: 'select', s: 'surface', r: 'ramp', p: 'wall', m: 'platform', e: 'event', c: 'fall', o: 'recovery', b: 'hole'};
    window.addEventListener('keydown', e => {
        if (e.target.matches('input,select,textarea') || document.querySelector('dialog[open]')) return;
        const key = e.key.toLowerCase();
        if (e.ctrlKey && key === 'z') { e.preventDefault(); post({type: 'undo'}); }
        else if (e.ctrlKey && key === 'y') { e.preventDefault(); post({type: 'redo'}); }
        else if (e.ctrlKey && key === 's') { e.preventDefault(); post({type: 'save'}); }
        else if (state.draft && key === 'enter') { e.preventDefault(); addHole(state.draft.points); }
        else if (state.draft && key === 'backspace') { e.preventDefault(); state.draft.points.pop(); if (!state.draft.points.length) state.draft = null; draw(); }
        else if (key === 'delete') remove();
        else if (key === 'escape') {
            state.drag = null; state.draft = null; state.selected = null; state.tool = 'select';
            if (state.landing) { const {source, index} = state.landing; state.landing = null; state.pick = {kind: 'fall', index}; notice(''); load(source); }
            refresh();
        }
        else if (TOOLS[key] && !e.ctrlKey) { state.tool = TOOLS[key]; state.draft = null; refresh(); }
    });

    // «Continua in…»: stessa mappa, stesso punto osservato e zoom degli altri strumenti.
    const shared = window.ZiapMapContext.create({tool: 'traversal', post, notice, viewport, adapter: {
        ready: () => !!state.map && !state.drag && !state.landing,
        capture: () => ({mapId: state.mapId, zoom: state.view.scale,
            centerX: (viewport.clientWidth / 2 - state.view.x) / (48 * state.view.scale), centerY: (viewport.clientHeight / 2 - state.view.y) / (48 * state.view.scale)}),
        mapId: () => state.mapId,
        canLoad: id => state.maps.some(m => m.id === id),
        load: id => load(id),
        apply: target => {
            const scale = Math.max(.08, Math.min(4, target.zoom)), t = 48 * scale;
            state.view = {scale, x: viewport.clientWidth / 2 - target.centerX * t, y: viewport.clientHeight / 2 - target.centerY * t};
            zoomLabel(); draw();
        },
        project: c => { const t = 48 * state.view.scale; return {x: state.view.x + (c.focusX - .5) * t, y: state.view.y + (c.focusY - .5) * t, width: t, height: t}; }
    }});

    let playtest = null;
    function ensurePlaytest() {
        playtest ??= window.ZiapMapPlaytest.create({post, notice, viewport, point: e => { const p = tile(e); return {x: Math.floor(p.x), y: Math.floor(p.y)}; },
            context: () => state.map ? {mapId: state.mapId, width: state.map.width, height: state.map.height, x: 0, y: 0, busy: state.saving || state.dirty} : null});
    }
    let requested = 0;
    function load(id) { requested = id; post({type: 'loadMap', mapId: id}); }
    function apply(editing) {
        state.entries = JSON.parse(editing.entries); state.dirty = editing.dirty; state.canUndo = editing.canUndo; state.canRedo = editing.canRedo; state.saving = editing.saving;
    }
    window.chrome.webview.addEventListener('message', async event => {
        const m = event.data;
        if (m.type === 'mapPlaytest') { playtest?.receive(m); return; }
        if (shared.receive(m)) return;
        if (m.type === 'catalog') {
            state.maps = m.maps; state.parallaxes = m.parallaxes || []; state.installed = m.runtimeInstalled; state.needsNote = m.needsNote; apply(m.state); ensurePlaytest(); refresh();
            const first = m.viewState?.mapId || Number(Object.keys(state.entries)[0]) || state.maps[0]?.id; if (first) load(first);
            shared.configure(m);
        } else if (m.type === 'map') {
            if (m.mapId !== requested) return;
            const picture = await window.ZiapTraversalRender(m.map, m.drawing); if (m.mapId !== requested) return;
            state.mapId = m.mapId; state.map = m.map; state.drawing = m.drawing; state.picture = picture.canvas; state.selected = state.pick; state.pick = null; state.drag = null; state.draft = null;
            viewport.dataset.drawn = picture.drawn;
            if (picture.issues.length) notice(picture.issues.join(' · '), true);
            post({type: 'viewState', state: {mapId: m.mapId}}); refresh(); fit();
        } else if (m.type === 'editing') { apply(m.state); if (!state.drag) refresh(); }
        else if (m.type === 'mapEnabled') {
            const info = state.maps.find(x => x.id === m.mapId); if (info) info.enabled = true;
            notice('Traversal acceso sulla mappa. Se RPG Maker è aperto, riapri il progetto prima di salvare da lì.'); refresh();
        }
        else if (m.type === 'saved') { apply(m.state); notice(m.success ? 'Quote salvate.' : m.message || 'Salvataggio non riuscito.', !m.success); refresh(); }
        else if (m.type === 'error') { notice(m.message, true); if (m.state) apply(m.state); refresh(); }
    });
    post({type: 'ready'});
})();
