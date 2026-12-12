// Invoked by Fusion's isolated tools/qa_fhd_combat_stress_runtime.js launcher.
// Captures production objects. Changes below affect only the temporary process.
module.exports = async function collisionAuditFixture() {
    const results = [];
    const player = $gamePlayer;
    const geometry = collider => collider ? {
        type: collider.type, flag: collider.flag, normalizedConfig: { ...collider.config },
        dxTiles: collider.dx, dyTiles: collider.dy,
        position: { x: collider.x(), y: collider.y() }
    } : null;
    const describe = character => ({
        position: { x: character.x, y: character.y, realX: character._realX, realY: character._realY },
        through: character.isThrough(), normalPriority: character.isNormalPriority(),
        movement: geometry(AACharCollider.getFor(character)),
        hurtboxes: AAHitBox.getFor(character).map(geometry),
        interaction: character instanceof Game_Event ? geometry(AACharInteractionArea.getFor(character)) : null,
    });
    const actor = $gameParty.leader();
    const sprite = SceneManager._scene._spriteset._characterSprites.find(s => s._character === player);
    results.push({ name: 'Yato current runtime', actorId: actor.actorId(), note: actor.actor().note,
        animXId: player.animXId?.(), tileWidth: $gameMap.tileWidth(), tileHeight: $gameMap.tileHeight(),
        shiftY: player.shiftY(), spriteFrame: sprite ? { width: sprite.patternWidth(), height: sprite.patternHeight(),
            anchorX: sprite.anchor.x, anchorY: sprite.anchor.y } : null, ...describe(player) });
    const load = async id => {
        DataManager.loadMapData(id);
        while (!DataManager.isMapLoaded()) await new Promise(resolve => setTimeout(resolve, 10));
        $gameMap.setup(id);
        $gameMap.refresh();
        $gameMap._interpreter.clear();
    };
    // Both layers have no conditions in the inspected repository.
    await load(1);
    const enhancer = EMCollisionsManager.GetStoredCollisionsDataForMap(1).map(entry => {
        const { x, y } = entry.position;
        const obstaclePoint = { x, y: y - 0.5 };
        return { ...entry, visible: EMLayersManager.IsLayerConditionTrue(entry.layerIndex, 1, true),
            nativeBits: [1, 2, 4, 8].map(bit => $gameMap.checkPassage(x, y, bit)),
            nativeDirections: [2, 4, 6, 8].map(direction => $gameMap.isPassable(x, y, direction)),
            gfmTileObstacleAtCellCenter: AAMapCollisionsManager.getTilemapColliders()
                .some(collider => collider.isPointInsideCollider(obstaclePoint)) };
    });
    results.push({ name: 'MapEnhancer versus Grid Free terrain', mapId: 1, cells: enhancer });
    await load(59);
    const downOnly = [];
    for (let y = 0; y < $gameMap.height(); y++) for (let x = 0; x < $gameMap.width(); x++) {
        const bits = [1, 2, 4, 8].map(bit => $gameMap.checkPassage(x, y, bit));
        if (!bits[0] && [2, 4, 6, 8].every(bit => $gameMap.checkPassage(x, y, bit))) {
            downOnly.push({ x, y, nativeBits: bits, gfmTileObstacleAtCellCenter:
                AAMapCollisionsManager.getTilemapColliders().some(c => c.isPointInsideCollider({ x, y: y - 0.5 })) });
        }
    }
    results.push({ name: 'Down-only passage discrepancy', mapId: 59, cells: downOnly });
    await load(30);
    const yep = $gameMap.event(4);
    const beforeReset = describe(yep);
    // The existing ZIAP quick-play bootstrap calls this directly, after setupPage.
    AACharCollider.setupForEventFromCurrentPage(yep);
    AACharInteractionArea.setupForEventFromCurrentPage(yep);
    const afterReset = describe(yep);
    ZDP.YEPHitboxGridFreeCompat.refreshEvent(yep);
    results.push({ name: 'YEP collider recreation order', mapId: 30, eventId: 4,
        note: yep.event().note, beforeReset, afterReset, afterBridgeRefresh: describe(yep) });
    await load(21);
    const prefabs = [2, 3, 4, 12, 19, 20, 21, 22].map(id => {
        const event = $gameMap.event(id);
        return event ? { eventId: id, name: event.event().name, isABS: event.isABS(), pageIndex: event._pageIndex,
            ...describe(event) } : { eventId: id, missing: true };
    });
    results.push({ name: 'Fusion enemy source prefabs', mapId: 21, prefabs });
    await load(22);
    const terrainSummary = () => {
        const grid = AAGridMapManager.getMapGrid();
        let blockedGridCells = 0;
        for (let y = 0; y < grid.height; y++) for (let x = 0; x < grid.width; x++)
            if (!grid.isWalkableAt(x, y)) blockedGridCells++;
        return { authoredTilesetId: $dataMap.tilesetId, activeTilesetId: $gameMap.tilesetId(),
            terrainColliders: AAMapCollisionsManager.getTilemapColliders().length,
            gridWidth: grid.width, gridHeight: grid.height, blockedGridCells };
    };
    const originalTilesetId = $gameMap.tilesetId();
    const tilesetStates = [terrainSummary()];
    $gameMap.changeTileset(4);
    tilesetStates.push(terrainSummary());
    $gameMap.changeTileset(originalTilesetId);
    tilesetStates.push(terrainSummary());
    results.push({ name: 'Active tileset and terrain-grid invalidation', mapId: 22, states: tilesetStates });
    const clearance = [];
    const tw = $gameMap.tileWidth(), th = $gameMap.tileHeight();
    for (const radius of [10, 12]) for (const gapPixels of [18, 20, 22, 24, 26, 28]) {
        const body = new AACollider({ type: 'c', radius });
        const left = new AACollider({ type: 'b', width: 48, height: 96 });
        const right = new AACollider({ type: 'b', width: 48, height: 96 });
        body.setPositionXY(0, 0, true);
        left.setPositionXY((-48 - gapPixels / 2) / tw, -48 / th, true);
        right.setPositionXY((gapPixels / 2) / tw, -48 / th, true);
        clearance.push({ radiusPixels: radius, gapPixels,
            centeredBodyClear: !body.isCollideWith(left) && !body.isCollideWith(right) });
    }
    results.push({ name: 'Synthetic straight corridor clearance with production SAT',
        scope: 'Centered body only: excludes path grid, input, endpoints, sprites and camera.', samples: clearance });
    const projectilePolicies = { world: {
        mapId: $gameMap.mapId(), movementTerrainColliders: AAMapCollisionsManager.getTilemapColliders().length,
        projectileTerrainColliders: AAMapProjectilesCollisionsManager.getTilemapCollidersForProjectiles().length,
    }, eventRules: [], obstacleQueryGate: [], blockingEventPierce: [] };
    for (const [mode, blockList, passList] of [
        ['default', null, []], ['passAll', [], []], ['blockOnly101', [101], []], ['passOnly101', null, [101]],
    ]) for (const skillId of [101, 102]) {
        const event = { _erased: false, isThrough: () => false,
            _aaProjectileBlockList: blockList, _aaProjectilePassList: passList };
        const skill = { databaseId: () => skillId, isOnSameLevelWith: () => true };
        projectilePolicies.eventRules.push({ mode, skillId,
            blocks: AAEventsProjectilesInteractions.isEventBlockProjectile(event, skill) });
    }
    const manager = AAMapProjectilesCollisionsManager;
    const originalObstacleQuery = manager.isCollideWithProjectileObstacles;
    try {
        for (const hasForbiddenData of [false, true]) {
            let managerCalls = 0, impacts = 0;
            manager.isCollideWithProjectileObstacles = () => { managerCalls++; return true; };
            const projectile = { _isHaveForbiddenRegions: hasForbiddenData, _isHaveForbiddenTerrainTags: false,
                _piercedTargetsLeft: 100,
                getCollider: () => null, _executeNoContactHit: () => { impacts++; },
                _updateHitWithForbiddenRegions() {}, _updateHitWithForbiddenTerrainTags() {} };
            AAProjectile.prototype._updateHitWithMapObstacles.call(projectile);
            projectilePolicies.obstacleQueryGate.push({ hasForbiddenData, pierceBudget: 100, managerCalls, impacts });
        }
    } finally { manager.isCollideWithProjectileObstacles = originalObstacleQuery; }
    for (const pierceBudget of [0, 1, 2]) {
        const event = Object.create(Game_Event.prototype);
        event._eventId = 9001;
        const projectile = Object.create(AAProjectile.prototype);
        let disposed = false, executions = 0;
        Object.assign(projectile, { _piercedTargetsLeft: pierceBudget, _hittedEventIds: [], _hittedActorsIds: [],
            _isCanHitSameTarget: false, stopFollowTarget() {}, setStickToNearestTarget() {},
            _tryExecuteProjectileAction() {}, _executeSkill() { executions++; }, _dispose() { disposed = true; } });
        projectile._executeHit(event);
        projectilePolicies.blockingEventPierce.push({ pierceBudget, remainingBudget: projectile._piercedTargetsLeft,
            disposed, executions });
    }
    results.push({ name: 'Projectile terrain, per-skill event filtering and native obstacle-query gate',
        scope: 'Production managers/methods; synthetic event policies and instrumented query gate, without launching or damaging a projectile target.',
        ...projectilePolicies });
    // Prevent the final screenshot in the launcher from updating the old scene
    // against a different map. This is a data probe, without a visual reference.
    SceneManager.goto(Scene_Base);
    SceneManager.changeScene();
    return { scope: 'Native NW.js; account services and disk saves suppressed by the existing QA launcher; no map interpreters pumped by this fixture.', results };
};
