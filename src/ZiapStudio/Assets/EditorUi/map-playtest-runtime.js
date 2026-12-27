/* Loaded only by the explicit, expiring NW.js map-preview session. */
(() => {
    'use strict';
    const session = window.ZiapArenaPlaytest.session, preview = session.mapPreview;
    const fs = require('fs');
    const read = path => JSON.parse(fs.readFileSync(path, 'utf8'));
    // Install the shipped multi-tileset renderer last, after all game plugins, without publishing it.
    const loadDatabase = DataManager.loadDatabase;
    DataManager.loadDatabase = function() {
        if (preview.mapsPath && !PluginManager._scripts.some(n => /(?:^|\/)ZDP_FusionMaps$/i.test(n))) {
            window.eval(fs.readFileSync(preview.mapsRuntimePath, 'utf8'));
            FHD.FusionMaps.installRuntime();
        }
        const loadFile = this.loadDataFile;
        this.loadDataFile = function(name, src) {
            const path = name === '$dataFusionMaps' ? preview.mapsPath : name === '$dataFusionCollisions' ? preview.collisionsPath :
                name === '$dataMap' && src === `Map${String(session.mapId).padStart(3,'0')}.json` ? preview.mapPath : null;
            if (!path) return loadFile.call(this, name, src);
            window[name] = read(path); this.onLoad(window[name]);
        };
        return loadDatabase.call(this);
    };
    const start = Scene_Boot.prototype.start;
    Scene_Boot.prototype.start = function() {
        start.call(this);
        const actor = $gameActors.actor(preview.actorId);
        if (!actor) throw Error(`Personaggio #${preview.actorId} non disponibile.`);
        for (const id of $gameParty._actors.slice()) $gameParty.removeActor(id);
        $gameParty.addActor(preview.actorId);
        // Games that start transparent (System.optTransparent) would hide the character being tested.
        $gamePlayer.setTransparent(false); $gamePlayer.refresh();
        for (const [id,value] of Object.entries(preview.switches)) $gameSwitches.setValue(+id,value);
        for (const [id,value] of Object.entries(preview.variables)) $gameVariables.setValue(+id,value);
        // A map test must not overwrite save slots, autosaves, or global save metadata.
        DataManager.saveGame = () => Promise.resolve(false);
        StorageManager.saveObject = () => Promise.resolve();
        if (preview.psychic) preparePsychic(preview.psychic);
    };
    // Risonanza Psichica (contratto v1): bozza e gadget esistono solo in questo processo.
    function preparePsychic(test) {
        const resonance = window.FHD && FHD.PsychicResonance, terminals = window.FHD && FHD.PsychicTerminals;
        if (!resonance || !terminals) throw Error('Il progetto non ha il runtime di Risonanza Psichica.');
        terminals.testSession = true;
        const puzzle = test.puzzle;
        if (puzzle) {
            const database = resonance.database();
            database.puzzles = database.puzzles.filter(entry => entry.id !== puzzle.id && entry.order !== puzzle.order).concat(puzzle);
            resonance.titleOverrides[puzzle.titleKey] = test.title;
        }
        let pending = !!(test.grant || test.open);
        const update = Scene_Map.prototype.update;
        Scene_Map.prototype.update = function() {
            update.call(this);
            if (!pending || !this.isActive() || SceneManager.isSceneChanging()) return;
            pending = false;
            if (test.grant) terminals.grant();
            if (test.open && puzzle) resonance.open(puzzle.id);
        };
    }
})();
