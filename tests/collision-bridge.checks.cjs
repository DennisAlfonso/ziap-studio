const assert = require('node:assert/strict');
const bridge = require('../src/ZiapStudio/Assets/CollisionPreview/collision-bridge.js');
const map = { width: 2, height: 1, tilesetId: 1, events: [null] };
const raw = { id: 1, name: 'Door', note: '', pages: [{ priorityType: 1, through: false, trigger: 0, list: [{ code: 0, parameters: [] }] }] };
const event = { event: () => raw, page: () => raw.pages[0], eventId: () => 1, _pageIndex: 0, x: 1, y: 0 };
const gameMap = { tileWidth: () => 48, tileHeight: () => 48, tilesetId: () => 1, tilesetFlags: () => [16, 15, 0],
    tileEventsXy: () => [], tileId: (x, y, z) => z === 0 ? x === 0 ? 1 : 2 : 0,
    regionId: () => 0, terrainTag: () => 0, events: () => [event] };
const actor = { id: 1, name: 'Yato', note: '' };
const input = { mapId: 1, map, gameMap, actor, actorPosition: { x: 0, y: 0 }, plugins: [] };
let scene = bridge.build(input);
assert.equal(scene.inspectCell(0, 0).nativeMask, 15);
assert.equal(scene.inspectCell(1, 0).nativeMask, 0);
assert.equal(scene.records.find(r => r.id === 'event:1:native-body').shape.width, 48);
assert.equal(scene.records.find(r => r.id === 'actor:1:native-body').shape.width, 48);
raw.note = '<Hitbox Right: 3>';
scene = bridge.build({ ...input, plugins: [{ name: 'YEP_EventHitboxResize', active: true, parameters: {} }] });
assert.equal(scene.records.find(r => r.id === 'event:1:native-body').shape.width, 192);
assert.equal(scene.records.find(r => r.id === 'event:1:native-body').channel, 'yep');
const abs = { name: 'Alpha_ABSZ', active: true, parameters: {} };
const grid = { name: 'Alpha_ABSZ_Ext_GridFreeMovement', active: true, parameters: {} };
raw.note = '';
scene = bridge.build({ ...input, plugins: [abs, grid] });
assert.deepEqual(scene.records.find(r => r.id === 'actor:1:aCollider').shape, { type: 'circle', x: 24, y: 36, radius: 10 });
raw.pages[0].through = true;
scene = bridge.build({ ...input, plugins: [abs, grid] });
assert.equal(scene.records.find(r => r.id === 'event:1:body').active, false);
assert.equal(bridge.csv('c,0,12,10').radius, 10);
for (const invalid of ['c,0,12,10>', 'c,0,0,NaN', 'b,0,0,-1,48', '{"type":"c"}', 'c,0,0,Infinity']) assert.equal(bridge.csv(invalid), null);
const snapshot = { schema: 'ziap.collision-snapshot/v1', mapId: 1, width: 2, height: 1, tw: 48, th: 48,
    sourceHashes: { 'js/plugins.js': 'AAA' }, records: [{ id: 'one', channel: 'body', shape: { type: 'circle', x: 2, y: 3, radius: 10 } }] };
bridge.validateSnapshot(snapshot, 1, map, { 'js/plugins.js': 'aaa' });
assert.throws(() => bridge.validateSnapshot(snapshot, 1, map, { 'js/plugins.js': 'bbb' }), /sorgente/);
for (const invalid of [null, '2', Infinity]) {
    const bad = structuredClone(snapshot); bad.records[0].shape.x = invalid;
    assert.throws(() => bridge.validateSnapshot(bad, 1, map), /Geometrie/);
}
const duplicate = structuredClone(snapshot); duplicate.records.push(duplicate.records[0]);
assert.throws(() => bridge.validateSnapshot(duplicate, 1, map));
console.log('Collision bridge: native MZ, native YEP, Alpha defaults, Through, CSV validation and snapshot identities passed.');
