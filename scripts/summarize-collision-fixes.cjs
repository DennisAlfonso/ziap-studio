const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto'),vm=require('node:vm');
const root=path.resolve(__dirname,'..'),game=path.resolve(root,'../Fusion-Hexella-Dive');
const read=f=>JSON.parse(fs.readFileSync(f,'utf8')),hash=f=>crypto.createHash('sha256').update(fs.readFileSync(f)).digest('hex');
const reports=Object.fromEntries(['runtime','puzzles','readiness','compat','load','movement'].map(name=>[name,read(path.join(game,`.tmp/combat-stress/collision-110-final-${name}/report.json`))]));
const runtime=read(path.join(game,'data/fusion/collisions.json')),draft=read(path.join(game,'.ziap/collisions.draft.json')),
    manifest=read(path.join(root,'distribution/ziap-studio-builds/manifest.json')),
    before=read(path.join(root,'.codex-temp/collision-fixes-before/sources.json'));
const plugins=f=>{const env={};vm.runInNewContext(fs.readFileSync(f,'utf8'),env);return env.$plugins;},name='zenkaiDevPlugins/ZDP_FusionCollisions';
const registry=plugins(path.join(game,'js/plugins.js')),previousRegistry=plugins(path.join(root,'.codex-temp/collision-fixes-before/plugins.js'));
const currentHashes={installed:hash(path.join(game,'js/plugins/zenkaiDevPlugins/ZDP_FusionCollisions.js')),
    canonical:hash(path.join(root,'src/ZiapStudio/Assets/CollisionPreview/ZDP_FusionCollisions.js')),
    packaged:hash(path.join(root,'artifacts/ZIAP-Studio-0.4.0-win-x64/Assets/CollisionPreview/ZDP_FusionCollisions.js'))};
const preserved=Object.fromEntries(Object.entries(before).map(([file,sha])=>[file,hash(path.join(game,file))===sha]));
const audit={reviewDate:'2026-12-12',generatedAt:new Date().toISOString(),studio:{version:manifest.version,build:manifest.build,
    localPackage:`artifacts/${manifest.packages[0].fileName}`,packageSha256:manifest.packages[0].sha256,cloudPublishedByThisTask:false},
    bridge:{version:runtime.bridgeVersion,active:registry.find(p=>p.name===name)?.status,order:registry.findIndex(p=>p.name===name)+1,totalPlugins:registry.length,
        sha256:currentHashes,copiesMatch:new Set(Object.values(currentHashes)).size===1,
        publishedMapCount:Object.keys(runtime.maps).length,publishedActorProfiles:runtime.actors,
        savedDraftMatchesPublished:hash(path.join(game,'.ziap/collisions.draft.json')).toUpperCase()===runtime.draftHash,
        draftActorsMatch:JSON.stringify(draft.actors)===JSON.stringify(runtime.actors)},
    resolvedFindings:[{id:'AI-01',status:'resolved',proof:reports.readiness.results[0]},
        {id:'FLOW-01',status:'resolved',proof:'Draft save independent of source freshness; per-map/all-source review, revision/source CAS, complete backup before commit, archival and JSON recovery. Native UI published after a real source edit.'},
        {id:'DIST-01',status:'resolved-locally',proof:'Complete 0.4.0/build 8 archive with six CollisionPreview assets; no cloud publication performed.'}],
    addedCompatibility:['MZ terrain query masks 1/2/4/8 with scoped translation','Visible MapEnhancer layers and refresh after conditions change',
        'Actor body assignments without editing Actors.json','Movement categories for local shapes','Switch activation of local shapes','Periodic path search and native following across loop seams','First player navigation preparation during Scene_Map loading'],
    verification:{servicesTests:68,javascriptChecks:['authoring','source bridge','runtime'],
        package:read(path.join(root,'.codex-temp/collision-fixes-package.json')),manifestChecks:34,
        nativeUi:read(path.join(root,'.codex-temp/collision-fixes-ui2-output/report.json')),
        browser:read(path.join(root,'.codex-temp/collision-tests/report.json')),
        nativeCases:Object.fromEntries(Object.entries(reports).map(([name,r])=>[name,{bridgeVersion:r.bridgeVersion||runtime.bridgeVersion,generatedAt:r.generatedAt,
            assertions:r.assertions,results:r.results,exceptions:r.exceptions||[]}]))},
    preservedSources:preserved,unrelatedRegistryEntriesPreserved:JSON.stringify(registry.filter(p=>p.name!==name))===JSON.stringify(previousRegistry.filter(p=>p.name!==name)),
    scope:['Map056 inherited solid top edge remains blocked; seam following uses an explicitly temporary in-memory corridor.',
        'Stress timing covers path/collision queries with 10,000 shapes and 40 character bodies, not an FPS guarantee for complete combat.',
        'Vision integrates the actual enemy/follower callers; other plugin integrations can call the exported isLocalVisionFree API.',
        'Existing target hit cadence, damage/hurtboxes, Speed, sprint and dodge formulas remain native.',
        'Authoring uses map/active-tileset variants and circles/rectangles/raster brush. Shared tile-ID libraries, polygons, height/material simulation and story execution in Studio are separate feature work.']};
if(!audit.bridge.copiesMatch||!audit.bridge.active||!audit.bridge.savedDraftMatchesPublished||!audit.unrelatedRegistryEntriesPreserved||Object.values(preserved).some(x=>!x)||Object.values(reports).some(r=>r.exceptions?.length))throw Error('Final collision integrity check failed');
fs.writeFileSync(path.join(root,'docs/CollisionFixesAudit.json'),JSON.stringify(audit,null,2)+'\n');
const readinessPath=path.join(root,'docs/CollisionReadinessAudit.json'),old=read(readinessPath);
old.originalVerdict??=old.verdict;
old.verdict='Blocchi dell’audit 1.0.1 risolti nel bridge 1.1.0 e in Studio 0.4.0/build 8; evidenze attuali in CollisionFixesAudit.json.';
old.resolution={status:'resolved',bridgeVersion:runtime.bridgeVersion,studioVersion:manifest.version,report:'CollisionFixesAudit.json',date:'2026-12-12'};
fs.writeFileSync(readinessPath,JSON.stringify(old,null,2)+'\n');
console.log(JSON.stringify({version:runtime.bridgeVersion,studio:manifest.version,integrity:true,actorProfiles:runtime.actors,nativeReports:Object.keys(reports)}));
