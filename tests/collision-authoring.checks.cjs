const assert = require('node:assert/strict');
const a = require('../src/ZiapStudio/Assets/CollisionPreview/collision-authoring.js');
const dims = { width: 4, height: 4, tw: 48, th: 48 };
let n = 0; const id = () => String(++n);
const forward = a.geometry({ x: 2, y: 3 }, { x: 10, y: 18 }, 'rect', 1, 192, 192);
assert.deepEqual(forward, { type: 'rect', x: 2, y: 3, width: 9, height: 16 });
assert.deepEqual(a.geometry({ x: 10, y: 18 }, { x: 2, y: 3 }, 'rect', 1, 192, 192), forward);
assert.deepEqual(a.geometry({ x: 47, y: 47 }, { x: 50, y: 50 }, 'rect', 48, 192, 192), { type: 'rect', x: 0, y: 0, width: 96, height: 96 });
assert.deepEqual(a.geometry({ x: 190, y: 190 }, { x: 250, y: 250 }, 'rect', 1, 192, 192), { type: 'rect', x: 190, y: 190, width: 2, height: 2 });
const circle = a.geometry({ x: 20, y: 20 }, { x: 39, y: 49 }, 'circle', 1, 192, 192);
assert.deepEqual(circle, { type: 'circle', x: 30, y: 30, radius: 10 });
const initial = a.empty(), settings = { channels: ['movement'], operation: 'add', label: 'Fossa' };
let v = a.apply(initial, [forward], settings, dims, id);
assert.deepEqual(initial, a.empty()); assert.deepEqual(v.shapes[0].channels, ['movement']); assert.equal(v.groundOverrides.length, 0);
v = a.apply(v, [circle], { ...settings, operation: 'replace' }, dims, id);
assert.equal(v.shapes.length, 2); assert.equal(v.groundOverrides.length, 1);
v = a.apply(v, [circle], { ...settings, operation: 'restore' }, dims, id);
assert.equal(v.shapes.length, 2); assert.equal(v.groundOverrides.length, 0);
assert.throws(() => a.apply(v, [circle], { channels: [], operation: 'add' }, dims, id));
assert.throws(() => a.apply(v, [circle], { channels: ['vision'], operation: 'replace' }, dims, id));
const stroke = a.brush([{ x: 1, y: 2 }, { x: 15, y: 2 }], 1, 192, 192);
assert.deepEqual(stroke, [{ type: 'rect', x: 1, y: 2, width: 15, height: 1 }]);
assert.deepEqual(a.brush([{ x: 0, y: 0 }, { x: 0, y: 3 }], 4, 192, 192), [{ type: 'rect', x: 0, y: 0, width: 2, height: 5 }]);
const diagonal = a.brush([{ x: 0, y: 0 }, { x: 9, y: 9 }], 1, 192, 192);
assert.equal(diagonal.reduce((area, s) => area + s.width * s.height, 0), 10);
const records = a.records(v, 22, 13); assert.equal(records.length, 2); assert.equal(records[0].certainty, 'draft');
const protectedCells=a.protectedCells({events:[null,
    {x:1,y:2,note:'',pages:[{image:{tileId:149},conditions:{selfSwitchValid:true}}]},
    {x:3,y:4,note:'<FusionPuzzle:weights>',pages:[{image:{tileId:0}}]},
    {x:5,y:6,note:'',pages:[{image:{tileId:0},list:[{code:108,parameters:['<FusionPuzzle:switches>']}]}]},
    {x:7,y:8,note:'',pages:[{image:{tileId:0},list:[]}]}
]});assert.deepEqual([...protectedCells],['1,2','3,4','5,6']);
assert(records[0].source.pointer.startsWith('/maps/22/variants/13/')); assert.equal(a.variant({ variants: { 13: v } }, 4).shapes.length, 0);
console.log('Collision authoring: pixel geometry, brush continuity, inheritance, channels and tileset variants passed.');
