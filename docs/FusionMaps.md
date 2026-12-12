# Mappe con più tileset

Stato al 12 dicembre 2026: implementate la catena dati → runtime → anteprime e la
pagina **World → Mappe → Disegno**, con palette, pennelli, livelli, raccordi e
annulla/ripeti. Il manuale della pagina e le verifiche della seconda tranche
sono in [MapDrawingWorkspace.md](MapDrawingWorkspace.md). Le sezioni seguenti
documentano il contratto runtime e il laboratorio della prima tranche.

## Ambito e sorgenti

- `Assets/MapRuntime/ZDP_FusionMaps.js` è il medesimo modulo usato da Studio e
  dal gioco. La copia nel repository Fusion è in
  `js/plugins/zenkaiDevPlugins/ZDP_FusionMaps.js`.
  La pubblicazione da Studio aggiorna la copia installata; il fix delle proprietà
  sparse richiede il bridge **0.1.2**.
- `FusionMapRuntimeService` compila e pubblica con `ProjectWriteCoordinator`.
- Arena/Map Inspector, Illuminazione e Collisioni caricano il modulo locale
  di Studio e i dati dal progetto. Verificano che il bridge sia attivo nel registry.
- La mappa laboratorio vive soltanto in `.codex-temp/fusion-maps-lab/project`.
  Nel progetto originale è stata aggiunta la sorgente del plugin, senza abilitarlo
  nel registry e senza modificare mappe, eventi o database.

## Contratto dei dati

`data/fusion/maps.json` ha schema `fusion.maps/v1`. `maps[mapId]` contiene:

- `width`, `height`, `tileSize` (48 in questa tranche), `baseTilesetId`;
- `geometryHash`: SHA-256 della serializzazione JSON compatta di
  `[width,height,scrollType,tilesetId,tileSize,dataDeiPrimiQuattroLivelli]`;
- `sourceHashes`: per ogni tileset usato, SHA-256 di `[id,tilesetNames,flags]`;
- `cells`: sostituzioni `[x,y,livello,tilesetIdSorgente,tileIdLocale]`.

Un tile locale zero cancella la cella. Nessuna cella può essere duplicata, né
scrivere sui livelli 4 e 5. Dimensioni massime 256×256, quattro livelli grafici,
64 tileset per mappa e 1000 mappe nel database runtime. Sono limiti della tranche
tecnica, non una promessa di prestazioni a quei massimi.

Le tabelle `flags` possono essere corte o contenere valori null: MZ tratta i
valori mancanti come zero nelle operazioni bitwise. Compiler, preview e bridge
0.1.2 applicano la stessa regola senza modificare `Tilesets.json` o normalizzare
i dati usati per `sourceHashes`. Proprietà esplicite non numeriche o fuori
intervallo vengono rifiutate; fogli non assegnati hanno un messaggio distinto
che identifica tileset, tile e slot.

Eventi, note, ombre e Regioni rimangono nativi. Modificare un evento luce o una
Regione non invalida il disegno esteso. Cambiare i tile nativi, le dimensioni,
la modalità ciclica, il tileset principale o le proprietà/associazioni delle
sorgenti richiede invece una nuova pubblicazione. Le immagini non sono incorporate
nel JSON e una normale correzione dei loro pixel non richiede ricompilazione.

Le sostituzioni sono applicate solo alla copia in memoria di `$dataMap.data`.
I riferimenti runtime usano `banca × 8192 + ID locale`; non vengono scritti nei
file MapNNN. Banca zero conserva gli ID nativi dei tile-event. Le API di flag,
passabilità e Terrain Tag usano lo stack esteso; `autotileType` decodifica l'ID
locale. Per ispezioni esplicite esiste `FHD.FusionMaps.reference(id)`.

## Renderer e integrazioni

Il renderer conserva culling, camera, ordinamento inferiore/superiore e routine MZ
per tile normali, autotile, animazioni A1, tavoli e ombre. Le routine emettono
rettangoli in batch di sprite PIXI riutilizzati, con texture ritagliate in cache.
Questo supera il limite dei tre atlanti del renderer nativo senza appiattire
l'intera mappa in una grande immagine. Le texture sorgenti appartengono a
ImageManager; distruggere una viewport elimina soltanto i ritagli locali.

L'aggiunta separata dei piani inferiore e superiore è necessaria: Alpha ABS
sovrascrive `Tilemap.addChild` accettando un solo argomento. Il confronto GPU ha
rilevato e permesso di correggere questa incompatibilità.

Community Lighting vede lo stesso terreno ed esegue il proprio compositing.
Collisioni mostra la provenienza effettiva dei flag, con ID del tileset sorgente
e ID locale. Alpha ABS costruisce i collider e il percorso dal terreno esteso.
Le mappe non presenti nel database conservano il renderer nativo.

## Pubblicazione e distribuzione

Il servizio preserva header, footer, parametri e campi sconosciuti del registry.
Scrive dipendenze e database prima di attivare il bridge, con controlli SHA-256
e sostituzioni atomiche per file. Disegno e pubblicazione richiedono ora RPG Maker
MZ chiuso anche quando il registry è già allineato: la politica della funzione
è più restrittiva di SharedProject. Se MZ viene rilevato, la sessione deve essere
rivalidata esplicitamente dopo la sua chiusura. I dettagli sono nel manuale
Disegno. Non è una transazione atomica fra tutti i file: un errore può lasciare
una pubblicazione parziale; journal e rollback restano da implementare.

`ZDP_FusionMapAssets.js` elenca gli `@requiredAssets` delle sorgenti caricate.
Le dichiarazioni precedenti vengono conservate anche quando una mappa smette
di usarle: una pubblicazione interrotta non può eliminare materiali ancora
richiesti dai dati precedenti. La compattazione di questa lista verrà gestita
separatamente.

Sono stati costruiti e aperti nel browser due pacchetti autonomi, privi di link
al progetto originale, con 19 tilesheet mantenuti dalla lista generata: PNG
normali e PNG cifrati nel formato MZ. Questo verifica caricamento e cifratura;
non è un'esecuzione automatizzata del comando Deployment dell'editor desktop.

## Riproduzione delle verifiche

Dalla radice di Studio, con il repository Fusion come cartella sorella:

```powershell
dotnet test tests/ZiapStudio.Services.Tests/ZiapStudio.Services.Tests.csproj --filter FullyQualifiedName~FusionMapRuntimeTests
dotnet build tools/ZiapStudio.MapLab/ZiapStudio.MapLab.csproj
node tests/fusion-maps.checks.cjs
node tests/fusion-maps-lab.setup.cjs ../Fusion-Hexella-Dive .codex-temp/fusion-maps-lab/project

$env:ZIAP_COLLISION_PROJECT = "$PWD/.codex-temp/fusion-maps-lab/project"
$env:ZIAP_COLLISION_FIXTURE = "$PWD/.codex-temp/fusion-maps-lab/workspace.json"
dotnet test tests/ZiapStudio.Services.Tests/ZiapStudio.Services.Tests.csproj --filter FullyQualifiedName~RealProjectExportsTheProductionServicePayloadWhenRequested

node tests/fusion-maps-deploy.setup.cjs
node tests/fusion-maps-preview.smoke.mjs

$env:ZIAP_COLLISION_TEST_PROJECT = "$PWD/.codex-temp/fusion-maps-lab/project"
node tests/collision-e2e.launch.cjs 'C:/Program Files (x86)/Steam/steamapps/common/RPG Maker MZ/nwjs-win/nw.exe' fusion_maps tests/fusion-maps-native.fixture.cjs
```

La creazione del laboratorio richiede una destinazione nuova e copia gli script
e i dati; immagini/audio rimangono collegamenti di sola lettura per queste prove.
I pacchetti browser successivi copiano fisicamente gli asset necessari.
Il launcher NW.js esclude le connessioni account/telemetria e impedisce i
salvataggi su disco. La prova save/load usa i contenuti serializzati del motore
in memoria e ricrea la scena, senza toccare i salvataggi del giocatore.

## Risultati

- Test C#: compilazione, separazione eventi/geometria, coordinate, sorgenti,
  forme autotile, registry, idempotenza e protezione con MZ aperto.
- Verifica C#/JavaScript degli stessi fingerprint e delle API native, incluso
  rifiuto di geometrie/tileset cambiati e di bridge disattivato.
- Tre anteprime reali: Arena/Map Inspector, Illuminazione e Collisioni.
- Gioco NW.js con la catena plugin del progetto, tre tileset (13, 2, 4),
  passabilità, Terrain Tag 3, tile-event nativo, luci e animazione A1.
- Movimento Alpha bloccato dall'ostacolo esterno e percorso alternativo di 11 nodi.
- Trasferimento verso mappa nativa e ritorno dopo serializzazione/caricamento.
- Confronto GPU fra renderer MZ e backend multiplo su composizione equivalente:
  **zero canali differenti**.
- Misura indicativa sulla macchina di prova: circa 2,6 ms CPU per render di una
  viewport già preparata (60 campioni); non è un benchmark del gioco completo.
- Build WinUI x64: zero errori e zero avvisi.

Report e schermate sono sotto `.codex-temp/fusion-maps-lab`, incluso
`project/.tmp/combat-stress/fusion_maps/report.json`, con hash dei sorgenti usati.

## Lavoro successivo

Palette, pennelli, livelli, raccordi, annulla/ripeti, bozze e pubblicazione dalla
UI sono disponibili nella seconda tranche. Restano la diagnostica Pre-Flight
dedicata e la rivalidazione guidata delle bozze dopo cambi esterni alla geometria.

Il cambio tileset tramite comando evento viene rifiutato per le mappe estese:
richiederà varianti esplicite. La pagina è stata verificata anche su Map091
(31.800 caselle); restano da misurare i budget con molte sorgenti simultanee, tutte le
combinazioni di plugin, effetti GALV/MapEnhancer in mappe che li usano realmente,
e script di terze parti che interpretano direttamente gli ID senza risolverne
la sorgente. Nessuna mappa di produzione è stata convertita automaticamente.
