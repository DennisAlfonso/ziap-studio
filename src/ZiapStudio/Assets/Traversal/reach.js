// Fin dove si arriva. È una stima geometrica sui numeri misurati nel motore (TR.8d): non considera le pareti
// che sbarrano il volo né la velocità in più data dall'equipaggiamento.
(function (root) {
    'use strict';
    const G = 0.32, V0 = 4.8, APEX = V0 * V0 / (2 * G), DOUBLE = APEX * 2 / 3, RISE = V0 / G;
    const SPEED = {walk: 0.03125, run: 0.03125 * 1.75}, STEP = 6, HOOK = 8, WALL = 2.5;

    // Caselle percorse saltando fino a una quota più alta (dz > 0) o più bassa; -1 se non ci si arriva.
    function jump(dz, speed, twice) {
        const apex = twice ? APEX + DOUBLE : APEX;
        if (dz > apex + STEP - 2 * (twice ? 1 : 0)) return -1;
        const before = twice ? RISE + 10 : RISE; // il secondo salto dato in salita, come misurato (44 aggiornamenti)
        return speed * (before + Math.sqrt(2 * Math.max(0, apex - dz) / G));
    }
    const near = (rect, x, y) => ({x: Math.max(rect.x, Math.min(x, rect.x + rect.w)), y: Math.max(rect.y, Math.min(y, rect.y + rect.h))});
    const distance = (rect, x, y) => { const p = near(rect, x, y); return Math.hypot(p.x - x, p.y - y); };
    const gap = (a, b) => Math.hypot(Math.max(0, a.x - b.x - b.w, b.x - a.x - a.w), Math.max(0, a.y - b.y - b.h, b.y - a.y - a.h));
    const inside = (rect, x, y) => x >= rect.x && x <= rect.x + rect.w && y >= rect.y && y <= rect.y + rect.h;
    // Quote possibili di una superficie nella parte vicina a un'altra (una rampa ne ha un intervallo).
    function heights(surface, other) {
        if (!surface.ramp) return [surface.z || 0, surface.z || 0];
        const {axis, from, to} = surface.ramp, start = surface[axis], size = surface[axis === 'x' ? 'w' : 'h'];
        const span = [other[axis], other[axis] + other[axis === 'x' ? 'w' : 'h']]
            .map(v => from + (to - from) * Math.max(0, Math.min(1, (v - start) / size)));
        return [Math.min(...span), Math.max(...span)];
    }
    // Come si va da a a b: 'piedi', 'salto', 'doppio', 'parete' oppure null.
    function link(a, b, data) {
        const d = gap(a, b), za = heights(a, b), zb = heights(b, a);
        if (d <= 0.05 && za[0] <= zb[1] + STEP && zb[0] <= za[1] + STEP) return 'piedi';
        const dz = zb[0] - za[1];
        if (d <= jump(dz, SPEED.run, false)) return 'salto';
        if (d <= jump(dz, SPEED.run, true)) return 'doppio';
        for (const wall of data.walls || [])
            if (wall.wallJump && gap(a, wall) <= WALL && gap(b, wall) <= WALL && zb[0] <= (wall.maxZ ?? 0) + STEP) return 'parete';
        return null;
    }
    // poles: [{x, y, z}] in caselle, al centro dell'evento. Le tappe di una stessa piattaforma mobile sono collegate.
    function graph(data, surfaces, poles) {
        return surfaces.map((a, i) => {
            const out = new Map();
            surfaces.forEach((b, j) => { if (i !== j) { const how = a.platform !== undefined && a.platform === b.platform ? 'piattaforma' : link(a, b, data); if (how) out.set(j, how); } });
            for (const pole of poles) if (distance(a, pole.x, pole.y) <= HOOK)
                surfaces.forEach((b, j) => { if (i !== j && !out.has(j) && inside(b, pole.x, pole.y) && Math.abs(heights(b, {x: pole.x, y: pole.y, w: 0, h: 0})[0] - pole.z) <= STEP) out.set(j, 'rampino'); });
            return out;
        });
    }
    function visit(edges, seeds) {
        const seen = new Set(seeds), queue = [...seeds];
        while (queue.length) for (const next of edges[queue.shift()].keys()) if (!seen.has(next)) { seen.add(next); queue.push(next); }
        return seen;
    }
    // arrivals: rettangoli dove si atterra cadendo da un'altra mappa.
    function analyse(data, poles, arrivals = []) {
        const fixed = data.surfaces || [];
        const stops = (data.platforms || []).flatMap((p, platform) => p.path.map(q => ({x: q.x, y: q.y, w: p.w, h: p.h, z: q.z || 0, platform})));
        const surfaces = fixed.concat(stops), edges = graph(data, surfaces, poles);
        // Si parte e si atterra solo sul terreno fermo.
        const at = (x, y) => fixed.map((s, i) => [s, i]).filter(([s]) => inside(s, x, y)).sort((a, b) => (a[0].z || 0) - (b[0].z || 0))[0]?.[1];
        const seeds = [data.recovery && at(data.recovery.x, data.recovery.y), ...arrivals.map(r => at(r.x + r.w / 2, r.y + r.h / 2))].filter(i => i !== undefined && i !== null && i !== false);
        if (!seeds.length && fixed.length) seeds.push(fixed.map((s, i) => [s, i]).sort((a, b) => (a[0].z || 0) - (b[0].z || 0) || b[0].w * b[0].h - a[0].w * a[0].h)[0][1]);
        const reached = visit(edges, seeds);
        const reverse = surfaces.map((_, j) => new Map(edges.map((out, i) => [i, out.get(j)]).filter(e => e[1])));
        const back = visit(reverse, seeds);
        return {edges, unreachable: fixed.map((_, i) => i).filter(i => !reached.has(i)), stuck: [...reached].filter(i => i < fixed.length && !back.has(i)),
            platforms: (data.platforms || []).map((_, i) => i).filter(i => stops.every((stop, k) => stop.platform !== i || !reached.has(fixed.length + k)))};
    }
    const api = {jump, link, analyse, SPEED, HOOK};
    if (typeof module === 'object' && module.exports) module.exports = api; else root.Reach = api;
})(typeof window === 'object' ? window : globalThis);
