// Read native QA evidence; emit a small versioned report without profiler files.
const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto');
const root=path.resolve(__dirname,'..'),qa=path.join(root,'.codex-temp/collision-puzzles/project/.tmp/combat-stress');
const read=p=>JSON.parse(fs.readFileSync(p,'utf8')),report=read(process.argv[2]?path.resolve(process.argv[2]):path.join(qa,'collision-puzzles/report.json'));
const old=read(path.resolve(root,'../Fusion-Hexella-Dive/.tmp/combat-stress/collision-puzzle-probe/report.json'));
const native=read(path.join(qa,'collision-map022-regression/report.json')),escape=read(path.join(qa,'collision-spawn-escape/report.json'));
const timings=report.timings.map(t=>t.ms).sort((a,b)=>a-b);
const audit={reviewDate:'2026-12-12',generatedAt:report.generatedAt,bridgeVersion:report.bridgeVersion,pluginSha256:report.pluginSha256,
    fixtureSha256:crypto.createHash('sha256').update(fs.readFileSync(path.join(root,'tests/collision-puzzles-native.fixture.cjs'))).digest('hex'),
    sourceHashes:report.sourceHashes,temporaryLayouts:true,productionMapEdits:false,
    beforeFix:{bridgeVersion:'1.0.0',pluginSha256:crypto.createHash('sha256').update(fs.readFileSync(path.join(root,'.codex-temp/collision-puzzles/install/bridge.before.js'))).digest('hex'),
        nativeRasterMismatch:{mapId:29,gridNode:{x:225,y:106},bodyAt:{x:55.92,y:25.84},nativeGridWalkable:true,actualBodyBlocked:true},
        bridgeHidden:old.results.find(r=>r.name==='Bridge hidden baseline').cells.map(c=>({x:c.x,y:c.y,passage:c.bits,blocked:c.blocked})),
        bridgeHiddenWithGroundOverride:old.results.find(r=>r.name==='Bridge hidden local replacement').cells.map(c=>({x:c.x,y:c.y,passage:c.bits,blocked:c.blocked}))},
    verification:{assertions:report.assertions,cellStateGroups:report.evidence.length,physicalRoutes:report.routeEvidence.length,followedWaypoints:report.followedNodes,
        exceptions:report.exceptions,gridQueryMilliseconds:{min:timings[0],median:timings[Math.floor(timings.length/2)],max:timings.at(-1),includesColdBuilds:true}},
    results:report.results,cellStateEvidence:report.evidence,routes:report.routeEvidence,
    regression:{map022:{bridgeVersion:native.bridgeVersion,exceptions:native.exceptions,results:native.results},spawnEscape:{exceptions:escape.exceptions,results:escape.results}},
    limits:['RPG Maker event commands affecting collision state are exercised; complete story/camera/dialogue sequences are outside this fixture.',
        'Blocked cells from other native navigation rules remain blocked; the bridge does not loosen unrelated grid restrictions.',
        'Conditional tiles 40–50 use star tile 103 and solid tile 135; only events 70–74 form the tested continuous walking bridge.']};
const destination=path.join(root,'docs/FusionCollisionPuzzlesAudit.json');fs.writeFileSync(destination,JSON.stringify(audit,null,2)+'\n');
console.log(JSON.stringify({destination,version:audit.bridgeVersion,...audit.verification}));
