const fs=require('node:fs'),path=require('node:path'),crypto=require('node:crypto');
const root=path.resolve(__dirname,'..'),game=path.resolve(root,'../Fusion-Hexella-Dive');
const read=f=>JSON.parse(fs.readFileSync(f,'utf8')),hash=f=>crypto.createHash('sha256').update(fs.readFileSync(f)).digest('hex');
const native=read(path.join(game,'.tmp/combat-stress/collision-readiness/report.json')),
    baseline=read(path.join(root,'.codex-temp/collision-readiness/baseline.json')),
    packageInfo=read(path.join(root,'.codex-temp/collision-readiness/package.json')),
    previous=read(path.join(root,'docs/FusionCollisionPuzzlesAudit.json')),
    runtime=read(path.join(game,'data/fusion/collisions.json'));
const actor=read(path.join(game,'data/Actors.json'))[1];
if(runtime.bridgeVersion!=='1.0.0'&&runtime.bridgeVersion!=='1.0.1')throw Error('Questo generatore riguarda la baseline 1.0.1; usare scripts/summarize-collision-fixes.cjs per lo stato corretto.');
const audit={reviewDate:'2026-12-12',generatedAt:native.generatedAt,bridgeVersion:native.bridgeVersion,
    verdict:'MVP operativo per prove controllate; non ancora pronto per uso esteso prima della correzione IA e della rivalidazione delle bozze.',
    runtimeChangedByThisAudit:false,productionMapsEdited:false,
    installation:{installedSha256:hash(path.join(game,'js/plugins/zenkaiDevPlugins/ZDP_FusionCollisions.js')),
        canonicalSha256:hash(path.join(root,'src/ZiapStudio/Assets/CollisionPreview/ZDP_FusionCollisions.js')),
        publishedMapCount:Object.keys(runtime.maps).length,savedDraftExists:fs.existsSync(path.join(game,'.ziap/collisions.draft.json'))},
    findings:[
        {id:'AI-01',priority:'P1',status:'confirmed',title:'Percorso errato per proprietario ABS senza collider fisico',
            evidence:native.results[0],nativeBeforeBridgeOwnerPathNodes:baseline.nativeBeforeBridgeOwnerPathNodes,baselineProbe:baseline,
            source:'src/ZiapStudio/Assets/CollisionPreview/ZDP_FusionCollisions.js:138',
            cause:'rawProbe usa il collider generico quando manca il corpo, ma navigationContext seleziona coordinate e posizionamento in base alla presenza del proprietario, traslando la griglia di ripiego.',
            action:'Distinguere proprietario da presenza del corpo fisico e aggiungere la regressione nativa per ABS senza collider.'},
        {id:'FLOW-01',priority:'P1',status:'confirmed-by-source-and-tests',title:'Le modifiche successive delle sorgenti bloccano le bozze senza recupero guidato',
            source:'src/ZiapStudio.Services/Collisions/CollisionWorkspaceService.cs:30',
            scope:'Hash completi di mappa, System, Tilesets, registry e plugin; salvataggio/pubblicazione ricontrollano tutte le mappe del documento.',
            consequence:'Anche una modifica grafica o di illuminazione alla mappa richiede rivalidazione. La UI non la implementa e una mappa obsoleta può impedire il salvataggio di modifiche sulle altre.',
            action:'Rivalidazione per mappa con confronto, conservazione geometrie, esportazione/recupero e commit protetto dei nuovi riferimenti.'},
        {id:'DIST-01',priority:'P2',status:'confirmed',title:'Lo ZIP Stabile locale non contiene il workspace Collisioni',evidence:packageInfo,
            action:'Creare un nuovo pacchetto con build distinta dopo la correzione dei blocchi.'}
    ],
    currentCoverage:{playerNativeMaps:[22,24,29],previewMaps:[1,21,22,24,29,30,51,56,59,91],puzzleAudit:previous.verification,
        interpretation:'Le prove precedenti restano valide per Yato e i puzzle; non coprivano il nuovo caso del proprietario ABS senza corpo.'},
    benchmarks:native.benchmarks,benchmarkLimits:['20 ricerche ripetute per percorso semplice trovato; nessuna simulazione di folla.',
        'Per Map024 il seed scelto non ha prodotto un percorso campione: non è una conclusione sulla mappa, già verificata nei test del puzzle.',
        'Map056 verifica una rotta interna al periodo, non attraversamenti della giunzione ciclica.'],
    yato:{actorId:actor.id,name:actor.name,explicitColliderTag:actor.note.match(/<aCollider:[^>]+>/i)?.[0]||null,
        currentProfile:'Default Alpha: cerchio raggio 10 px, dx 0, dy 12. Il profilo fisico e le hurtbox non sono modificabili dalla nuova pagina.'},
    notImplemented:['Rivalidazione/migrazione guidata delle bozze','Editor del profilo fisico di attori/eventi e assegnazione esplicita a Yato',
        'Categorie separate di movimento per giocatore/nemici/volanti/veicoli','Regole condizionali delle forme e promozione a profili tileset condivisi',
        'Simulazione live completa in Studio','Nuovi percorsi attraverso giunzioni cicliche','Poligoni, importazione maschere e materiali fisici'],
    preservedSources: Object.entries(previous.sourceHashes).map(([file,sha])=>({file,unchangedSincePuzzleAudit:hash(path.join(game,file))===sha})),
    exceptions:native.exceptions};
fs.writeFileSync(path.join(root,'docs/CollisionReadinessAudit.json'),JSON.stringify(audit,null,2)+'\n');
console.log(JSON.stringify({version:audit.bridgeVersion,confirmedRegression:audit.findings[0].evidence.regressionConfirmed,packageCollisionAssets:packageInfo.collisionAssets,publishedMaps:audit.installation.publishedMapCount}));
