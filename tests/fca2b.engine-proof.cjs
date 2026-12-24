'use strict';
// FCA.2b: misura che cosa fanno i plugin VERI di Fusion con i dati di una cartella progetto.
//   node tests/fca2b.engine-proof.cjs <radice del progetto o della copia>
// Stampa JSON. Sola lettura: carica data/*.json e js/plugins/zenkaiDevPlugins/*.js della radice indicata in un contesto
// Node isolato (stesse stub della prova del contratto di Fusion), non scrive nulla e non apre il gioco.
const fs = require('fs'), path = require('path'), vm = require('vm');
const root = path.resolve(process.argv[2] || '.');
const read = file => fs.readFileSync(path.join(root, file), 'utf8');
const json = file => JSON.parse(read(file));
const pluginDir = 'js/plugins/zenkaiDevPlugins/';
const metaOf = note => { const meta = {}; for (const m of String(note || '').matchAll(/<([^<>:]+)(:?)([^>]*)>/g)) meta[m[1]] = m[2] === ':' ? m[3] : true; return meta; };

function createRuntime() {
    const data = { skills: json('data/Skills.json'), states: json('data/States.json'), signals: [] };
    data.skills.concat(data.states).forEach(x => { if (x) x.meta = metaOf(x.note); });
    class Battler {
        constructor(actor) {
            Object.assign(this, { _states: [], _stateTurns: {}, _actor: actor, mhp: 500, hp: 500, mmp: 100, mp: 100, atk: 100, msh: 100, level: 5, def: 0, mat: 0, mdf: 0, agi: 0, luk: 0 });
            this._result = { used: false, missed: false, evaded: false, success: false, hpDamage: 0 };
        }
        paramRate() { return 1; } paramPlus() { return 0; } isActor() { return this._actor; } enemyId() { return this._actor ? 0 : 1; }
        enemy() { return { id: 1 }; } name() { return this._actor ? 'Yato' : 'Bersaglio'; }
        customParam(id) { return Number(id) === 1 ? this.msh : 0; }
        param(id) { return [this.mhp, this.mmp, this.atk, this.def, this.mat, this.mdf, this.agi, this.luk][id] || 0; }
        isStateAffected(id) { return this._states.includes(Number(id)); }
        addState(id) { id = Number(id); if (!this._states.includes(id)) this._states.push(id); this._stateTurns[id] = 1; }
        removeState(id) { this._states = this._states.filter(v => v !== Number(id)); delete this._stateTurns[Number(id)]; }
        clearStates() { this._states = []; this._stateTurns = {}; }
        states() { return this._states.map(id => data.states[id]).filter(Boolean); }
        result() { return this._result; } isAlive() { return this.hp > 0; }
        gainHp(v) { this.hp = Math.max(0, Math.min(this.mhp, this.hp + Number(v || 0))); }
        gainMp(v) { this.mp = Math.max(0, Math.min(this.mmp, this.mp + Number(v || 0))); }
        performDamage() {} startDamagePopup() {}
    }
    class Action {
        constructor(subject) { this._subject = subject; this._item = null; }
        subject() { return this._subject; } item() { return this._item; } setSkill(id) { this._item = data.skills[id]; }
        evalDamageFormula(target) {
            const formula = String(this.item().damage && this.item().damage.formula || '0');
            return Function('a', 'b', 'FHD', '$dataSkills', `return (${formula});`)(this.subject(), target, context.FHD, data.skills);
        }
        makeDamageValue(target) { return Math.round(Number(this.evalDamageFormula(target)) || 0); }
        applyCritical(v) { return v * 3; } testApply(t) { return !!t && t.isAlive(); } itemHit() { return 1; } itemEva() { return 0; } itemCri() { return 0; }
        executeHpDamage(target, amount) { target.hp = Math.max(0, target.hp - Math.max(amount, 0)); }
        executeMpDamage(target, amount) { target.mp = Math.max(0, target.mp - Math.max(amount, 0)); }
        apply(target) {
            const result = target.result(), item = this.item();
            Object.assign(result, { used: true, missed: false, evaded: false, success: false, hpDamage: 0 });
            if (item.damage && item.damage.type === 1) {
                const damage = Math.max(this.makeDamageValue(target), 0);
                this.executeHpDamage(target, damage);
                result.hpDamage = damage; result.success = damage > 0;
            }
            (item.effects || []).forEach(e => { if (e.code === 21) target.addState(e.dataId); });
            return result;
        }
    }
    class BattleAction extends Action {
        constructor(subject, item) { super(subject); this._item = item; }
        isValid() { return true; }
        applyOn(character) { return this.apply(character.AABattler()); }
    }
    const actor = new Battler(true), enemy = new Battler(false);
    const character = { _erased: false, x: 2, y: 2, eventId: () => 1, AABattler: () => enemy };
    const player = { x: 0, y: 0, AABattler: () => actor };
    class SceneMap { start() {} stop() {} terminate() {} update() {} }
    const scene = new SceneMap();
    scene._spriteset = { _tilemap: { addChild() {}, removeChild() {} } };
    const stub = () => { const fn = function() {}; fn.prototype = {};
        return new Proxy(fn, { get(t, k) { if (k in t) return t[k]; if (typeof k === 'symbol') return undefined; return (t[k] = stub()); } }); };
    const fusionCombat = stub();
    fusionCombat.AlphaABS = {};
    fusionCombat.Signals = { emit(name, payload) { data.signals.push({ name, payload }); }, on() { return { connect() {}, disconnect() {} }; } };
    const variables = {};
    const runtime = {
        console: { log() {}, warn() {}, error() {} },
        Object, Math, Number, String, Boolean, Array, JSON, Date, Error, RegExp, Symbol, Map, WeakMap, Set, Promise, Function, parseInt, parseFloat, isNaN, performance, setTimeout() {},
        Imported: {}, FHD: {}, FusionCombat: fusionCombat, PluginManager: { parameters: () => ({}), registerCommand() {} },
        Game_BattlerBase: Battler, Game_Battler: Battler, Game_Action: Action, AABattleAction: BattleAction, Scene_Map: SceneMap,
        Game_CharacterBase: null, Sprite_Character: null, Game_Character: null, Game_Actor: null, AAProjectile: null,
        AABattleActionsManager2: { performBattleAction() {} }, AABattleSkillsExecutionManager: { startSkill() {}, applySkillAction() {} },
        $dataSkills: data.skills, $dataStates: data.states, $dataFHDBalanceReference: json('data/FHD_BalanceReference.json'),
        $gameMap: { mapId: () => 1, events: () => [character], event: () => character, distance: () => 0 },
        $gamePlayer: player, $gameVariables: { value: id => variables[id] || 0, setValue(id, v) { variables[id] = v; } },
        Graphics: { frameCount: 0 }, SceneManager: { _scene: scene },
    };
    const context = new Proxy(runtime, { has: () => true, get(t, k) { if (k in t) return t[k]; if (typeof k === 'symbol') return undefined; return (t[k] = stub()); } });
    runtime.window = context;
    vm.createContext(context);
    for (const name of ['FHD_BalanceScale', 'ZDP_FusionCombat_AlphaABS', 'FHD_RessawCombat'])
        vm.runInContext(read(pluginDir + name + '.js'), context, { filename: name + '.js' });
    return {
        data, actor, enemy, character, player, runtime, context, Action,
        signal: name => data.signals.filter(e => e.name === name).map(e => e.payload).pop(),
        pump: frames => { for (let i = 0; i < frames; i++) { runtime.Graphics.frameCount++; scene.update(); } },
        hit: id => new BattleAction(actor, data.skills[id]).applyOn(character),
        formula: (id, target) => { const a = new Action(actor); a.setSkill(id); return a.evalDamageFormula(target || enemy); },
    };
}

const out = {};
const run = (name, body) => { try { out[name] = body(); } catch (error) { out[name] = { error: String(error && error.message || error) }; } };

run('alterazioneAcquatica', () => {
    const r = createRuntime();
    const damage = r.formula(41);                       // formula M0 valutata come RPG Maker, con PS massimi 500
    r.actor.hp = 100;
    r.context.FHD.RessawCombat.beginCast(r.data.skills[41], r.player);
    const castHeal = r.actor.hp - 100;
    r.actor.hp = 100;
    new r.Action(r.enemy).executeHpDamage(r.actor, 80);  // colpo avversario da 80 PS sul bersaglio con lo stato 113
    return { m0Damage: damage, castHeal, reactiveHealAfter80: r.actor.hp - 20, stateApplied: r.actor.isStateAffected(113) };
});

run('furiaDiUmi', () => {
    const r = createRuntime();
    r.enemy.mhp = r.enemy.hp = 100000;
    r.runtime.AABattleActionsManager2.performBattleAction(r.data.skills[42], r.player, [r.character]);
    const distribution = r.signal('skill:randomDistribution') || {};
    r.hit(42);
    const lifesteal = r.signal('skill:lifesteal') || {};
    return { totalHits: distribution.totalHitCount, waves: distribution.waveCount, firstWaveHits: distribution.hitCount,
        damagePerImpact: lifesteal.actualDamage, lifestealRequested: lifesteal.requested };
});

run('benedizioneDelleMaree', () => {
    const r = createRuntime();
    r.actor.mp = 0;
    r.context.FHD.RessawCombat.beginCast(r.data.skills[44], r.player);
    const turns = { s114: r.actor._stateTurns[114], s117: r.actor._stateTurns[117] };
    r.pump(60 * 5);
    return { durationState114: turns.s114, durationState117: turns.s117, ptAfter5s: r.actor.mp, mmp: r.actor.mmp };
});

run('convergenzaImplosiva', () => {
    const r = createRuntime();
    r.enemy.mhp = r.enemy.hp = 100000;
    const firstHit = r.formula(47);
    r.runtime.AABattleActionsManager2.performBattleAction(r.data.skills[47], r.player, [r.character]);
    r.hit(47);
    r.pump(60 * 6);
    const triggered = r.signal('status:convergenceTriggered') || {};
    return { firstHit, rawBurstDamage: triggered.rawBurstDamage, burstDamage: triggered.burstDamage };
});

run('puntoZero', () => {
    const r = createRuntime();
    r.enemy.def = 5;
    const vs5 = r.formula(48);
    r.enemy.def = 500;
    return { damageVsDef5: vs5, damageVsDef500: r.formula(48) };
});

run('torrenteB2', () => {
    const r = createRuntime();
    return { initialDamage: r.formula(31) };
});

// FCA.2c: i tratti li valuta il nucleo VERO di RPG Maker (js/rmmz_objects.js, Game_BattlerBase) sui dati della radice.
run('traits', () => {
    const states = json('data/States.json');
    const stub = () => { const f = function() {}; f.prototype = {}; return new Proxy(f, { get(t, k) { if (k in t) return t[k]; if (typeof k === 'symbol') return undefined; return (t[k] = stub()); } }); };
    const rt = { Infinity, NaN, console, Object, Math, Number, String, Boolean, Array, JSON, Date, Error, RegExp, Symbol, Map, Set, Promise, Function, parseInt, parseFloat, isNaN, $dataStates: states };
    const ctx = new Proxy(rt, { has: () => true, get(t, k) { if (k in t) return t[k]; if (typeof k === 'symbol') return undefined; return (t[k] = stub()); } });
    rt.window = ctx; vm.createContext(ctx);
    vm.runInContext(read('js/rmmz_objects.js'), ctx);
    // Il consumatore VERO del tratto 24 (Maestria Hex): il plugin JJMENET_CustomParametersPlus di Fusion, senza modificarlo.
    vm.runInContext('(0).constructor.prototype.clamp = function(min, max) { return Math.min(Math.max(this, min), max); };', ctx); // definizione identica a rmmz_core.js
    rt.JJMENET = {}; rt.Utils = { isOptionValid: () => false };
    vm.runInContext(read('js/plugins/JJMENET_CustomParametersPlus.js'), ctx);
    const battler = id => { const b = Object.create(ctx.Game_BattlerBase.prototype); b.traitObjects = () => [states[id]]; return b; };
    return { s114_mhpRate: battler(114).paramRate(0), s116_sparam5: battler(116).sparam(5), s120_xparam2Crit: battler(120).xparam(2),
        s121_xparam1Eva: battler(121).xparam(1), s119_atkRate: battler(119).paramRate(2), s119_defRate: battler(119).paramRate(3),
        s115_atkRate: battler(115).paramRate(2),
        s119_customParam1_base100: (b => { b.customParamBase = () => 100; b._customParamPlus = [0, 0]; return b.customParam(1); })(battler(119)) };
});

console.log(JSON.stringify(out));
