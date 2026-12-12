module.exports = async function collisionNativeCaptureFixture() {
    const bridge = require(process.env.ZIAP_COLLISION_BRIDGE);
    DataManager.loadMapData(22);
    while (!DataManager.isMapLoaded()) await new Promise(resolve => setTimeout(resolve, 10));
    $gameMap.setup(22); $gameMap._interpreter.clear();
    AACharCollider.setupForCharacter($gamePlayer);
    const snapshot = bridge.captureRuntime(window);
    bridge.validateSnapshot(snapshot, 22, $dataMap);
    const second = bridge.captureRuntime(window);
    if (JSON.stringify(snapshot.records.map(r => r.shape)) !== JSON.stringify(second.records.map(r => r.shape))) throw Error('Repeated capture changed native geometry');
    if (!snapshot.records.some(r => r.channel === 'player')) throw Error('Player collider missing');
    if (snapshot.records.filter(r => r.channel === 'grid').length !== AAMapCollisionsManager.getTilemapColliders().length) throw Error('Terrain capture differs from the native manager');
    SceneManager.goto(Scene_Base); SceneManager.changeScene();
    return { snapshot, results: [{ name: 'Native collision bridge capture', mapId: 22, records: snapshot.records.length }] };
};
