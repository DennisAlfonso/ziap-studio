// Read-only census. Never executes game/plugin code and never writes to the game.
// Usage: node scripts/audit-fusion-collisions.mjs <game-root> [output.json]
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';

const root = path.resolve(process.argv[2] || '../Fusion-Hexella-Dive');
const read = relative => fs.readFileSync(path.join(root, relative), 'utf8').replace(/^\uFEFF/, '');
const json = relative => JSON.parse(read(relative));
const hash = relative => crypto.createHash('sha256').update(fs.readFileSync(path.join(root, relative))).digest('hex');
const registryText = read('js/plugins.js');
const plugins = JSON.parse(registryText.slice(registryText.indexOf('['), registryText.lastIndexOf(']') + 1));
const decode = value => {
    if (typeof value === 'string') { try { return decode(JSON.parse(value)); } catch { return value; } }
    if (Array.isArray(value)) return value.map(decode);
    if (value && typeof value === 'object') return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, decode(v)]));
    return value;
};
const relevant = /AnimaX|GridFree|Hitbox|MovePos|Hookshot|Interact_Grid|MapEnhancer|DiagonalMovement|Alpha_ABSZ$|FusionCombat|FusionEncounter|FusionPuzzle|FusionArena|ZiapArena|MovementSpeed|DodgeStat|Jetboard|OcRam|Pixel|DotMove/;
const sourceInventory = plugins.map((p, index) => {
    const file = 'js/plugins/' + p.name + '.js';
    const exists = fs.existsSync(path.join(root, file));
    return { index, name: p.name, active: p.status, exists, file,
        ...(relevant.test(p.name) && exists ? { sha256: hash(file), parameters: decode(p.parameters) } : {}) };
});
const overrides = [];
const methods = ['checkPassage', 'isPassable', 'canPass', 'canPassDiagonally', 'isMapPassable',
    'isCollidedWithEvents', 'screenX', 'screenY', 'shiftY'];
for (const p of sourceInventory.filter(p => p.active && p.exists)) {
    const lines = read(p.file).split(/\r?\n/);
    for (const [i, line] of lines.entries()) for (const method of methods) {
        if (new RegExp('(?:prototype\\.' + method + '\\s*=|_\\.' + method + '\\s*=)').test(line))
            overrides.push({ plugin: p.name, line: i + 1, method });
    }
}
const mapInfos = json('data/MapInfos.json');
const tilesets = json('data/Tilesets.json');
const system = json('data/System.json');
const actor = json('data/Actors.json')[1];
const categories = {
    aCollider: /aCollider\s*:/, interaction: /aInteractionArea\s*:/, aHitbox: /aHitbox\s*:/,
    yepHitbox: /<Hitbox\s+(?:Up|Height|Down|Left|Right)\s*:/i,
    xAnima: /(?:xAnima\s*:|\bXA\s*:|ChangePlayerAnimationSet|ChangeEventAnimationSet)/i,
    abs: /(?:<ABS\b|\bABS\s*:)/i,
    fusion: /<Fusion(?:Enemy|Prefab|Anchor|Role|Puzzle|Arena)/i,
    cgmz: /CGMZDT/i,
};
const totals = { maps: 0, events: 0, pages: 0, conditionalPages: 0, tileImagePages: 0,
    throughPages: 0, normalPriorityPages: 0, triggers: {}, categories: {}, routeCodes: {}, movementReferences: 0 };
const maps = [], references = [], regions = {}, tagSources = [], characterGraphics = {}, tilesetChanges = [];
const increment = (obj, key, amount = 1) => { obj[key] = (obj[key] || 0) + amount; };
const movementRef = /movePos\s*\(|setThrough\s*\(|jump_to\s*\(|\.jump\s*\(|\.locate\s*\(|aCollider|aHitbox|aInteractionArea|Collision|Hookshot|HookShot|xAnima|Jetboard|GridFree/i;
function commands(list, source) {
    for (const [commandIndex, command] of (list || []).entries()) {
        const c = command || {};
        if (c.code === 282) tilesetChanges.push({ ...source, commandIndex, tilesetId: c.parameters?.[0] });
        if (c.code === 205) for (const route of c.parameters?.[1]?.list || []) increment(totals.routeCodes, route.code);
        // code 505 duplicates the movement route stored under code 205.
        if (![355, 655, 356, 357, 205].includes(c.code)) continue;
        const text = JSON.stringify(c.parameters);
        if (movementRef.test(text)) references.push({ ...source, commandIndex, code: c.code, parameters: c.parameters });
    }
}
for (const file of fs.readdirSync(path.join(root, 'data')).filter(f => /^Map\d+\.json$/.test(f)).sort()) {
    const data = json('data/' + file), id = Number(file.match(/\d+/)[0]);
    const stats = { id, name: mapInfos[id]?.name || '', file: 'data/' + file, sha256: hash('data/' + file),
        width: data.width, height: data.height, tilesetId: data.tilesetId, scrollType: data.scrollType,
        events: 0, pages: 0, tileImagePages: 0, categories: {}, regions: {},
        passageWithoutEventTiles: { gfmBlocked: 0, directionalCells: 0, downOnlyMissedByGfm: 0 } };
    const flags = tilesets[data.tilesetId]?.flags || [];
    const count = data.width * data.height;
    const passage = (cell, bit) => {
        for (let z = 3; z >= 0; z--) {
            const flag = flags[data.data[z * count + cell] || 0];
            if ((flag & 0x10) !== 0) continue;
            if ((flag & bit) === 0) return true;
            if ((flag & bit) === bit) return false;
        }
        return false;
    };
    for (let i = 0; i < count; i++) {
        const region = data.data[5 * count + i] || 0;
        if (region) { increment(stats.regions, region); increment(regions, region); }
        const bits = [1, 2, 4, 8].map(bit => passage(i, bit));
        if (bits.some(Boolean) && bits.some(x => !x)) stats.passageWithoutEventTiles.directionalCells++;
        const gfmPass = [2, 4, 6, 8].every(bit => passage(i, bit));
        if (!gfmPass) stats.passageWithoutEventTiles.gfmBlocked++;
        if (gfmPass && !bits[0]) stats.passageWithoutEventTiles.downOnlyMissedByGfm++;
    }
    for (const event of data.events || []) {
        if (!event) continue;
        stats.events++; totals.events++;
        const note = event.note || '';
        for (const [category, pattern] of Object.entries(categories)) if (pattern.test(note))
            tagSources.push({ mapId: id, eventId: event.id, eventName: event.name, source: 'note', category, text: note });
        for (const [pageIndex, page] of (event.pages || []).entries()) {
            stats.pages++; totals.pages++;
            if (page.image?.characterName) increment(characterGraphics, page.image.characterName);
            if (Object.entries(page.conditions || {}).some(([k, v]) => k.endsWith('Valid') && v === true)) totals.conditionalPages++;
            if (page.image?.tileId > 0) { stats.tileImagePages++; totals.tileImagePages++; }
            if (page.through) totals.throughPages++;
            if (page.priorityType === 1) totals.normalPriorityPages++;
            increment(totals.triggers, page.trigger);
            const comments = (page.list || []).filter(c => [108, 408].includes(c?.code)).map(c => String(c.parameters?.[0] || ''));
            for (const [category, pattern] of Object.entries(categories)) {
                const found = comments.filter(c => pattern.test(c));
                if (found.length) tagSources.push({ mapId: id, eventId: event.id, eventName: event.name,
                    source: 'page', pageIndex, category, lines: found });
                if (pattern.test(note) || found.length) { increment(stats.categories, category); increment(totals.categories, category); }
            }
            commands(page.list, { mapId: id, eventId: event.id, pageIndex });
            for (const route of page.moveRoute?.list || []) increment(totals.routeCodes, route.code);
        }
    }
    maps.push(stats); totals.maps++;
}
for (const event of json('data/CommonEvents.json')) if (event) commands(event.list, { commonEventId: event.id, name: event.name });
totals.movementReferences = references.length;
const enhancerFile = 'data/PKD_MapEnhancer/CollisionsDatabase.json';
const usedTilesetIds = [...new Set(maps.map(m => m.tilesetId))];
const mapDesign = {
    usedTilesetCount: usedTilesetIds.length,
    sharedTilesetCount: usedTilesetIds.filter(id => maps.filter(m => m.tilesetId === id).length > 1).length,
    tilesetUsage: usedTilesetIds.map(id => ({ id, name: tilesets[id]?.name || '',
        mapIds: maps.filter(m => m.tilesetId === id).map(m => m.id) })).sort((a, b) => b.mapIds.length - a.mapIds.length || a.id - b.id),
    nativeTilesetChangeCommands: tilesetChanges,
    largestMaps: maps.map(({ id, width, height }) => ({ id, width, height, cells: width * height }))
        .sort((a, b) => b.cells - a.cells || a.id - b.id).slice(0, 5),
    collisionLab: maps.find(m => m.id === 22),
};
const result = {
    schemaVersion: 1, generatedAt: new Date().toISOString(), projectRoot: root,
    scope: 'Static census: all disk maps and all pages, not an active runtime snapshot; prefabs may be stored in those maps.',
    registryHash: hash('js/plugins.js'),
    dependencyHashes: Object.fromEntries([
        'js/rmmz_core.js', 'js/rmmz_objects.js', 'data/System.json', 'data/Tilesets.json',
        'data/Actors.json', 'data/MapInfos.json', 'data/CommonEvents.json', 'data/FusionCombat.json',
        'data/PKD_MapEnhancer/CollisionsDatabase.json', 'data/PKD_MapEnhancer/LayersDatabase.json',
    ].map(file => [file, hash(file)])),
    engine: { tileSize: system.tileSize || 48, startMapId: system.startMapId, startX: system.startX, startY: system.startY,
        advanced: system.advanced },
    pluginTotals: { entries: plugins.length, active: plugins.filter(p => p.status).length,
        missingActiveSources: sourceInventory.filter(p => p.active && !p.exists) },
    relevantPlugins: sourceInventory.filter(p => relevant.test(p.name)), nativeMethodOverrides: overrides,
    actor1: { id: actor.id, name: actor.name, characterName: actor.characterName, note: actor.note,
        hasExplicitMovementCollider: /<aCollider\s*:/.test(actor.note), hasExplicitHitbox: /<aHitbox\s*:/.test(actor.note) },
    enhancer: { collisions: json(enhancerFile), layers: json('data/PKD_MapEnhancer/LayersDatabase.json') },
    totals, regions, maps, tagSources, characterGraphics, mapDesign, movementReferences: references,
};
if (process.argv[3]) {
    const output = path.resolve(process.argv[3]);
    const relative = path.relative(root, output);
    if (relative === '' || (!relative.startsWith('..' + path.sep) && relative !== '..' && !path.isAbsolute(relative)))
        throw new Error('Audit output must be outside the game repository.');
    fs.mkdirSync(path.dirname(output), { recursive: true });
    fs.writeFileSync(output, JSON.stringify(result, null, 2) + '\n');
}
console.log(JSON.stringify({ pluginTotals: result.pluginTotals, engine: result.engine, actor1: result.actor1,
    totals, regions, enhancer: result.enhancer, mapDesign,
    passageWithoutEventTiles: maps.reduce((sum, m) => {
        for (const [k, v] of Object.entries(m.passageWithoutEventTiles)) increment(sum, k, v);
        return sum;
    }, {}),
    mapsWithDownOnlyPassage: maps.filter(m => m.passageWithoutEventTiles.downOnlyMissedByGfm),
    mapsWithTileImagePages: maps.filter(m => m.tileImagePages).map(m => ({ id: m.id, pages: m.tileImagePages })),
    nativeMethodOverrides: overrides,
}, null, 2));
