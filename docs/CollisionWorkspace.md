# Workspace Collisioni — ispezione ed editing in bozza

## Stato verificato al 12 dicembre 2026

I blocchi dell'audit iniziale sono risolti in Studio 0.4.0/build 8 e nel bridge
Fusion 1.1.0. Sul ponte di Map029 il richiedente ABS senza corpo ora trova gli
stessi 24 nodi della ricerca nativa. Il salvataggio conserva le bozze anche
con sorgenti cambiate; pubblicazione ed editing delle mappe obsolete richiedono
il confronto guidato. Sono disponibili archiviazione, importazione e copie di
recupero. La prova WinUI verifica l'intero flusso fino alla pubblicazione.

Yato ha un profilo fisico esplicito pubblicato tramite il bridge: cerchio con
raggio 10 px, dx 0, dy 12, identico alla geometria precedente. La nuova pagina
permette di assegnare cerchi/rettangoli agli attori e tornare al profilo
ereditato. Hurtbox di combattimento e grafica AnimaX restano indipendenti.

La 1.1.0 corregge le maschere MZ, integra il terreno MapEnhancer dei layer
visibili e supporta percorsi e movimento attraverso le giunzioni cicliche.
Map056 ha il bordo superiore nativamente solido: resta bloccato; il test del
ciclo apre un corridoio solo in memoria. Sono verificate anche categorie di
movimento e attivazione delle forme mediante switch. Nessuna mappa del gioco
è stata riscritta e nessun ostacolo dei test è pubblicato.
Evidenze: [CollisionFixesAudit.json](CollisionFixesAudit.json).

## Organizzazione del lavoro — revisione UX del 12 dicembre 2026

La revisione dell'editor esistente segue la disposizione di **Disegno**:
strumenti in alto, scelta del comportamento e mappe a sinistra, area centrale,
proprietà contestuali a destra e barra di stato. Non introduce l'editor delle
collisioni tileset, previsto come passaggio successivo, né cambia il bridge di gioco.

- **Vista Movimento / Proiettili / Visione** mostra i comportamenti pertinenti,
  includendo insieme geometrie ereditate e forme locali. Le opzioni Interazioni,
  Bersagli e Giocatore aggiungono riferimenti. Cambiare vista modifica solo
  l'anteprima, senza alterare dati o comportamento delle nuove forme.
- **Nuova collisione** contiene i profili Solido, Movimento, Proiettili e Visione,
  il nome, i tre canali indipendenti e l'intervento sul terreno. Scegliere un
  profilo prepara il disegno; non modifica le forme già presenti. Le categorie
  del movimento e l'attivazione tramite switch rimangono in una sezione espandibile.
- **Proprietà** si apre selezionando una forma sulla mappa, una forma locale o
  una sorgente. Le forme locali sono elencate una volta ciascuna, anche quando
  condivise da più canali. Nome, geometria e canali della selezione sono distinti
  dalle impostazioni della nuova forma. File, flag e dati originali sono nei dettagli.
- **Scenario** raccoglie giocatore di prova, tileset, switch, variabili e pagine.
  Il profilo globale del corpo dell'attore si modifica qui o dal collegamento
  contestuale del corpo del giocatore.
- **Diagnostica** raccoglie visibilità per sorgente, origini ricercabili, catture
  runtime, recupero della bozza, plugin e limiti. I sistemi MZ, Grid Free, YEP e
  MapEnhancer non sono più livelli da gestire nella palette ordinaria. La
  visibilità manuale produce una vista personalizzata, ripristinabile a Movimento.
- **Bozza locale / Da salvare / Pubblicata / Da verificare** distinguono lo stato
  del lavoro. Una sorgente obsoleta mostra un avviso persistente con accesso
  diretto al confronto e recupero; non viene aggirato alcun blocco di pubblicazione.

I pannelli laterali sono ridimensionabili con trascinamento o frecce sulla
barra di separazione, richiudibili e adattivi. La sessione conserva larghezze,
vista, camera e impostazioni della nuova forma. Le sessioni della vecchia UI
mantengono camera/scenario/selezione e partono dalla vista Movimento, evitando
di riproporre tutti i canali bozza sovrapposti.

Scorciatoie: **H** seleziona/sposta, **R** rettangolo, **O** cerchio,
**P** pennello, **0** adatta. **Spazio + trascinamento** e tasto centrale spostano
la vista anche mentre è attivo uno strumento di disegno. Esc annulla il tratto.
Il salvataggio della camera viene sospeso durante il caricamento, per evitare
che la riapertura sostituisca lo zoom conservato con quello iniziale.

Il servizio comunica a ogni lettura della mappa se esiste il database opzionale
`data/fusion/maps.json`: se assente, il renderer apre direttamente la mappa nativa.
La richiesta del file assente sul virtual host WebView2 produceva `Failed to fetch`.
Gli altri errori di lettura e le identità delle mappe estese rimangono verificati.

## Apertura e sorgenti

L'editor condiviso per i tile è in **Database → Tilesets**, con proprietà native
e Pixel-Free. Il [Workspace Tilesets](TilesetWorkspace.md) descrive il bridge
1.2.0, l'applicazione dei profili e l'ordine rispetto alle eccezioni della mappa.
L'anteprima Collisioni integra i profili pubblicati e ne mostra la provenienza
senza aggiungere un ulteriore livello alla palette ordinaria.

`World → Mappe → Collisioni` apre l'editor di ispezione delle mappe RPG Maker MZ.
Il documento è disponibile anche senza Alpha ABS: in quel caso mostra le
sorgenti native MZ. I sistemi aggiuntivi vengono rilevati dal registry attivo
`js/plugins.js`, conservando ordine, stato e parametri.

## Cosa è disponibile

- Navigatore di tutte le mappe, con ricerca per nome/ID, gerarchia di MapInfos,
  mappe mancanti e file su disco senza voce in MapInfos.
- Tilemap originale MZ, eventi con grafica MZ, zoom sul cursore, pan, Adatta,
  scala 1:1, coordinate in pixel e griglia dei pixel dagli ingrandimenti 800%.
- Sorgenti separate in Diagnostica: flag e bordi MZ, terreno Grid Free, corpi evento, estensioni
  YEP, aree d'interazione, hitbox danni, restrizioni dei proiettili, visione,
  MapEnhancer e corpo del giocatore.
- Elenco delle sorgenti e inspector con file, posizione nella sorgente,
  parametro ereditato o commento, evento/pagina, forma e dati originali.
- Ispezione della casella: stack degli strati e dei tile-event, stella,
  flag, origine della decisione nelle quattro direzioni, Regione e Terrain.
- Scenario con switch, variabili, Self Switch, pagina evento manuale,
  attore/posizione/direzione, tileset attivo e restrizioni della skill scelta.
- Yato con il suo profilo AnimaX spritesheet, frame base isolato e collider
  da attore/parametri. I layer equipaggiamento e le azioni non sono simulati.
- Importazione di geometrie catturate dal runtime completo tramite il bridge
  incluso; ritorno alla configurazione locale senza modificare il progetto.
- Stato del documento e camera mantenuti nel view model quando il renderer
  viene ricreato. Le preferenze di ispezione non vengono scritte nel gioco.

L'editor permette di disegnare e salvare **bozze locali** e di pubblicarle
nel gioco con **Applica nel gioco**. Fusion carica i dati pubblicati tramite
`zenkaiDevPlugins/ZDP_FusionCollisions` 1.1.0, installato dopo gli altri plugin.

## Editing locale

- Rettangolo e cerchio con snap a 1 pixel o al tile; pennello a pixel da 1 a 64 px.
  Il pennello interpola il tratto e unisce i pixel in rettangoli, evitando buchi.
- Canali indipendenti Movimento, Proiettili e Visione. Per una fossa selezionare
  solo Movimento. I colori e le origini delle forme locali restano distinti.
- Categorie del movimento: giocatore/seguaci, nemici, eventi, volanti, veicoli.
  Filtrano le sole forme locali; gli altri vincoli del progetto restano attivi.
  Un evento può dichiarare `<fusionCollisionGroup:flying>` nella propria nota;
  le integrazioni runtime possono assegnare `_fusionCollisionGroup`.
- Attivazione opzionale con uno switch ON/OFF. L'anteprima usa lo scenario;
  il runtime aggiorna le geometrie quando cambia lo switch.
- **Aggiungi ostacolo** conserva il terreno ereditato e aggiunge le forme.
- **Sostituisci terreno** sospende nell'anteprima il terreno Grid Free derivato
  dai tile nelle intere celle intersecate, quindi aggiunge la forma a pixel.
  Richiede il canale Movimento. Le celle di eventi con grafica tile in una
  qualsiasi pagina e dei puzzle Fusion conservano il terreno originale,
  anche quando la pagina è inattiva: dipingere sul letto di un ponte assente
  non può aprirlo prima della sua attivazione. Non rimuove eventi, tile-event bloccanti,
  divieti globali di Regione/Terrain, MapEnhancer o limiti della mappa.
  I flag MZ continuano a mostrare la sorgente originale come riferimento.
- **Ripristina terreno ereditato** rimuove le sostituzioni nelle celle disegnate;
  conserva le forme locali, eliminabili separatamente.
- Selezionare una forma sulla mappa o nell'elenco Forme locali per cambiare nome,
  coordinate, misure, canali, categorie e condizione oppure eliminarla.
  **Scenario → Giocatore di prova → Modifica il corpo dell'attore** assegna un
  profilo globale all'attore scelto, senza modificare Actors.json. Eventi e
  hurtbox restano in ispezione.
- Ogni tratto/proprietà/eliminazione è una singola operazione annullabile.
  Annulla/ripeti riguarda la mappa corrente (anche attraverso cambi tileset),
  con 50 operazioni di cronologia. Ctrl+Z, Ctrl+Y, Ctrl+Shift+Z e Ctrl+S sono
  disponibili fuori dai campi di testo; tasto centrale per spostare la vista.
  Esc annulla il tratto e torna all'ispezione.
- Le forme sono associate alla coppia **mappa + tileset attivo**. Il cambio
  tileset nello scenario mostra la variante corrispondente; non modifica
  `MapNNN.json`. Cambiare mappa o ricreare il renderer conserva la bozza.
- Importare una cattura runtime sospende l'editing. Tornare al progetto per
  riprendere: le forme di una cattura non sono modificabili.

**Salva bozza** e i comandi generali di Studio salvano tutte le mappe modificate
in `.ziap/collisions.draft.json`, schema `ziap.collision-draft/v1`. L'asterisco
del documento e la protezione alla chiusura includono le modifiche collisioni.
Nessun file viene creato dalla sola apertura dell'editor.

Il JSON contiene `maps[mapId]` con dimensioni, misura dei tile e hash della
mappa originale; `variants[tilesetId]` contiene `shapes` e `groundOverrides`.
Ogni forma ha ID, nome, canali e geometria in pixel logici interi; ogni
sostituzione indica la cella e il canale. I campi sconosciuti vengono mantenuti
nelle risorse che restano presenti. Limiti: 16 MiB per file, 10.000 forme e
100.000 celle per variante. L'host C# verifica revisioni, identità, coordinate,
canali e limiti prima di accettare una modifica dal renderer.

Il salvataggio passa da `ProjectWriteCoordinator`: commit atomico e controllo
SHA-256 contro creazioni o modifiche esterne della bozza. Sono inoltre
ricontrollati mappe, System, Tilesets, registry e plugin prima della pubblicazione.
Salvare la bozza conserva il lavoro anche se una sorgente è cambiata; un conflitto
sul file della bozza non viene sovrascritto e lascia le modifiche in memoria.
L'editing di una mappa obsoleta resta sospeso fino al confronto.

In **Modifica → Sorgenti e recupero della bozza**, scegliere **Confronta questa
mappa** oppure **Confronta tutte**, esaminare le differenze e confermare il
riallineamento. La geometria mantiene le coordinate pixel. Prima del commit
viene salvata una copia completa in `.ziap/collisions/backups/`; sorgenti o
revisioni cambiate dopo il confronto annullano il commit. L'opzione di
archiviazione permette di escludere forme fuori dalle nuove dimensioni,
tileset rimossi e mappe eliminate, conservandoli nella copia precedente.
**Crea copia di recupero** funziona anche sulle bozze bloccate; **Importa bozza
JSON** recupera il lavoro e richiede poi il confronto delle sorgenti.

## Applicazione nel gioco

1. Dopo un aggiornamento del bridge confrontare tutte le sorgenti della bozza,
   così acquisisce la nuova identità del registry senza perdere le geometrie.
2. Disegnare nella variante della mappa/tileset desiderata.
3. **Salva bozza** mantiene il lavoro in `.ziap/collisions.draft.json`.
   **Applica nel gioco** salva prima le modifiche pendenti e pubblica tutte le
   varianti in `data/fusion/collisions.json`, schema `fusion.collisions/v1`.
4. Riavviare il playtest. In un playtest NW.js già aperto è disponibile
   `await FHD.FusionCollisions.reload()` per ricaricare il database e invalidare
   terreno e griglia senza modificare mappe o salvataggi.

Bozza e versione pubblicata sono distinte: cambiare o annullare una forma
richiede una nuova applicazione. Pubblicare una bozza vuota ripristina le
collisioni ereditate. Il pulsante è disabilitato senza bridge attivo; mostra
lo stato della versione pubblicata e non dichiara che un processo di gioco
già aperto abbia automaticamente ricaricato i nuovi dati.

Il compilatore verifica anche misura dei tile, esistenza dei tileset e hash
delle sorgenti. Il file runtime ha un proprio snapshot SHA-256: modifiche
esterne sospendono la pubblicazione senza sovrascriverle. Il playtest NW.js
verifica l'hash del file mappa alla sua apertura e al reload; dimensioni e
schema vengono sempre verificati. Una mappa cambiata richiede rivalidazione
e nuova pubblicazione tramite il confronto guidato.

Il bridge aggiunge ostacoli a movimento e broad phase Grid Free, usa il corpo
del personaggio che chiede il percorso, e verifica anche i segmenti fra nodi:
una parete sottile non può essere saltata dalla griglia. Il movimento mantiene
le routine originali, le regole degli eventi, le vie di fuga native da
sovrapposizioni con eventi e velocità/corsa/schivata esistenti. La sostituzione
del terreno modifica solo la passabilità del terreno di mappa; i tile-event
decisivi, i divieti Grid Free di Regione/Terrain e i limiti restano separati.

La versione 1.0.1 corregge anche il raster del percorso sul terreno ereditato:
le geometrie reali di terreno ed eventi vengono aggiunte alla griglia con il
corpo del richiedente, senza rimuovere i divieti di navigazione già presenti.
La maschera statica è riutilizzata per profilo del corpo e invalidata insieme
al terreno quando cambiano pagine, tile-event o tileset. Le verifiche dinamiche
conservano esclusione del proprietario e fuga da eventi sovrapposti.
Quando il nodo più vicino cade in una parete ma la posizione reale è libera,
inizio e destinazione vengono agganciati a un nodo adiacente raggiungibile
fisicamente: questo permette il passaggio sul ponte stretto senza tagliare
l'acqua o teleportare il giocatore. Distanza massima di ricerca e budget A*
restano quelli nativi.

I proiettili verificano le forme del proprio canale ad ogni aggiornamento con
un controllo continuo fino al primo contatto, anche senza regioni vietate.
L'impatto usa la normale esecuzione/disposizione Alpha una sola volta e non
consuma il budget perforante. La cadenza nativa delle collisioni con bersagli
resta quella Alpha: non viene introdotto un nuovo sistema di danno continuo.
Una skill può ignorare i soli ostacoli locali dei proiettili con la nota
`fusionCollisionIgnore: projectiles` oppure `<fusionCollisionIgnore:projectiles>`;
i divieti nativi Alpha e i filtri degli eventi mantengono le proprie regole.

Il canale Visione viene applicato alle ricerche visive di nemici e seguaci,
senza filtrare le normali ricerche dei bersagli delle abilità. Le forme locali
non cambiano automaticamente corpo, interazioni o hurtbox di Yato e degli eventi.
Le mappe cicliche usano ricerca periodica con budget limitato, verifiche fisiche
dei segmenti e normalizzazione delle coordinate. Il percorso della 1.1.0 evita
il blocco numerico alla giunzione; le maschere iniziali del giocatore vengono
preparate durante il caricamento della scena. L'anteprima di Studio
resta una vista delle sorgenti; la verifica fisica avviene nel playtest.

Installazione e pubblicazione da CLI, con le stesse protezioni di scrittura:

```powershell
dotnet run --project tools/CollisionBridge -- install D:/Zenkaiverse/Fusion-Hexella-Dive D:/Zenkaiverse/ziap-studio/src/ZiapStudio/Assets/CollisionPreview/ZDP_FusionCollisions.js
dotnet run --project tools/CollisionBridge -- publish D:/Zenkaiverse/Fusion-Hexella-Dive
```

L'installazione conserva dati runtime esistenti, parametri e campi sconosciuti
del registry. Crea i dati prima del plugin e abilita la voce del registry per
ultima; una ripetizione con gli stessi file è idempotente. Il registry richiede
RPG Maker chiuso secondo le normali protezioni Studio.

## Lettura della mappa

La configurazione locale usa le classi originali MZ per condizioni pagina,
stack dei tile e risorse grafiche. Se attivo, YEP Event Hitbox Resize viene
caricato dal progetto dopo la verifica SHA-256. `collision-bridge.js` descrive
le sorgenti note di Alpha ABS/Grid Free e i relativi bridge.

Un clic su una forma ne mostra la provenienza. Clic ripetuti scorrono le forme
sovrapposte visibili. **Alt + clic** ispeziona sempre la casella e il suo stack.
La selezione da elenco centra la sorgente anche quando il suo livello è nascosto.
«Escluse» rende consultabili collider disabilitati o non assegnati: per esempio
un battler senza corpo fisico automatico, `none` o un evento Through.

MapEnhancer mantiene il proprio livello di provenienza; con il bridge 1.1.0
attivo, i layer visibili contribuiscono anche al terreno Grid Free. Le condizioni
script vengono valutate solo dal runtime originale. Il bridge traduce le
direzioni native 2/4/6/8 nei bit MZ 1/2/4/8 esclusivamente nelle query del
terreno Grid Free; i normali chiamanti MZ non cambiano significato.

Nella scheda Stato le modifiche sono **scenari temporanei**. La scelta di un
altro tileset non modifica `MapXXX.json`; una pagina forzata è indicata come
manuale. La scheda Plugin mostra anche i sistemi disattivati e le sorgenti
mancanti, che non vengono trattate come regole applicate.

## Limiti dichiarati e catture runtime

L'editor non esegue eventi, rotte, script di storia o gli altri plugin del
gioco. Le forme sono quindi una ricostruzione delle sorgenti note, non una
simulazione completa di una partita. Spawn, movimento, effetti di abilità,
condizioni script MapEnhancer e ulteriori override richiedono lo stato reale.
La cattura fotografa le geometrie esposte dai manager Alpha: non ricostruisce
automaticamente la storia dei callback né la disponibilità a subire danni.

Il bridge `Assets/CollisionPreview/collision-bridge.js` può essere caricato in
un playtest NW.js e invocato con `ZiapCollisionBridge.captureRuntime(window)`.
Usa i manager del gioco per corpi, interazioni, hitbox dei bersagli, terreno
movimento e terreno proiettili. Rinfresca le posizioni dei collider senza
avanzare gli interpreti o scrivere mappe/salvataggi. Non viene installato né
registrato automaticamente nel progetto Fusion.

Il risultato JSON ha schema `ziap.collision-snapshot/v1`. La cattura viene
validata rispetto a ID e dimensioni della mappa, unità e forme finite; i dati
non sono valutati come codice. L'importazione allinea tileset e posizione del
giocatore allo stato catturato. L'overlay delle forme runtime è separato dalla
configurazione locale, ancora consultabile tramite «Escluse». Lo stack MZ è
etichettato come riferimento locale anche quando si osserva una cattura.
Quando il runtime può leggere i file, la cattura include gli hash di mappa e
registry: un conflitto con le sorgenti aperte viene rifiutato. Le catture prive
di questi hash rimangono ispezionabili, senza attestazione delle sorgenti.

Per ottenere una cattura con i tool QA di Fusion già presenti, senza modificare
plugin o registry, eseguire dalla radice Fusion:

```powershell
$env:ZIAP_COLLISION_BRIDGE='D:/Zenkaiverse/ziap-studio/src/ZiapStudio/Assets/CollisionPreview/collision-bridge.js'
node tools/qa_fhd_combat_stress_runtime.js 'C:/Program Files (x86)/Steam/steamapps/common/RPG Maker MZ/nwjs-win/nw.exe' collision-capture D:/Zenkaiverse/ziap-studio/tests/collision-native-capture.fixture.cjs
```

Il launcher QA usa un processo nascosto, disattiva salvataggi e servizi account
ed esporta `snapshot` nel proprio `report.json` sotto
`.tmp/combat-stress/collision-capture/`. Salvare quell'oggetto come JSON da
importare. Questo è un percorso di verifica per sviluppatori; il pulsante
di cattura integrato nel playtest sarà parte dell'integrazione runtime successiva.

## Architettura e protezioni

L'inventario e il document provider leggono le sorgenti originali; il servizio
salva esclusivamente la bozza dedicata tramite il coordinatore di scrittura.
La superficie WinUI usa un WebView2 isolato, nessun host object, permessi
negati e richieste limitate a risorse del renderer e dati/immagini del progetto.
Non carica l'intera pila dei plugin. PIXI richiede la generazione dinamica
dei propri shader: la relativa CSP la consente, ma il bridge non valuta i
comandi evento o le condizioni script.

Risposte asincrone di mappe precedenti vengono scartate. Il cambio di modello
ricrea il renderer e il relativo mapping di progetto; la chiusura del controllo
rilascia WebView2. I file e gli ID evento restano invariati. Le protezioni
sono descritte in [ProjectWriteSafety](ProjectWriteSafety.md).

## Verifica ripetibile

I test dei servizi verificano navigazione, mappe orfane/mancanti, ordine e stato
plugin, document routing, dati incompleti, variazioni del registry, contenimento
dei percorsi e assenza di scritture. Per esportare la fixture del servizio
reale utilizzata dal test browser:

```powershell
$env:ZIAP_COLLISION_PROJECT='D:/Zenkaiverse/Fusion-Hexella-Dive'
$env:ZIAP_COLLISION_FIXTURE='D:/Zenkaiverse/ziap-studio/.codex-temp/collision-tests/workspace.fixture.json'
dotnet test tests/ZiapStudio.Services.Tests/ZiapStudio.Services.Tests.csproj --filter FullyQualifiedName~CollisionWorkspaceTests
node tests/collision-preview.smoke.mjs D:/Zenkaiverse/Fusion-Hexella-Dive
node tests/collision-bridge.checks.cjs
node tests/collision-authoring.checks.cjs
node tests/collision-runtime.checks.cjs
dotnet test tests/ZiapStudio.Services.Tests/ZiapStudio.Services.Tests.csproj --filter FullyQualifiedName~CollisionDraftTests
```

Il browser verifica dieci mappe reali, Yato, YEP, le due celle direzionali di
Map059, MapEnhancer, cambi pagina/switch, cambio tileset, zoom, riapertura,
mappe grandi/cicliche, catture native se disponibili e disegno tramite mouse,
proprietà, eredità, annulla/ripeti, salvataggio e varianti. Il suo host di
salvataggio è in memoria; i test C# verificano le scritture reali in progetti
temporanei, le modifiche esterne e la conservazione dei file originali.
Confronta gli hash dei
file del gioco prima e dopo e salva schermata/report sotto `.codex-temp/collision-tests`.
`collision-workflow.checks.mjs`, eseguito dallo smoke, verifica separazione fra
vista e dati, profili per le sole nuove forme, elenco senza duplicazioni dei
canali, proprietà contestuali, pan con Spazio, pannelli ridimensionabili e
recupero delle bozze bloccate. Produce `workflow.json`, `workflow.png` e
`recovery.png`, oltre alle schermate dell'editor ampio e compatto.

Il percorso WinUI/WebView2 può essere verificato senza avviare i normali
servizi di Studio compilando con `-p:ZiapUiSmokeTest=true`, impostando
`ZIAP_COLLISION_PROJECT`, `ZIAP_COLLISION_UI_OUTPUT` e avviando l'eseguibile
con `--collision-smoke`. Il test è compilato solo nel profilo smoke.
Verifica host nativo, caricamento della mappa, geometria YEP, cambio modello
e riapertura del documento, modifiche via messaggi al vero host C#,
stato dirty e cronologia mantenuti dopo la ricreazione del WebView.

Esiti della revisione UX del 12 dicembre:

- 29 test C# Collisioni superati, compresa l'apertura nativa senza il database
  opzionale Disegno e il rilevamento della sua aggiunta alla rilettura.
- Smoke browser su dieci mappe reali, 90 mappe nel navigatore: nessuna eccezione,
  hash dei file di gioco invariati. Passano anche i controlli del nuovo flusso,
  le viste a 1540/900/600 px, tastiera, tooltip e risorse delle icone.
- Test bridge, authoring e runtime JavaScript superati.
- Collaudo WinUI/WebView2 sulla copia isolata
  `.codex-temp/collision-ux-native/project`: riapertura, cronologia, pubblicazione,
  rivalidazione con backup e assegnazione/pubblicazione del corpo attore superati.
  Report e schermata in `.codex-temp/collision-ux-native/results`.

Controlli generali ulteriori: la prima suite congiunta ha superato 918 test e
fallito i 40 test differenziali Git; rieseguiti isolatamente, tutti i 40 passano.
Non è stata individuata la causa dell'interferenza nella suite congiunta.
Lo smoke Illuminazione si ferma sul trascinamento della panoramica anche usando
il file condiviso `editor-icons.js` della revisione HEAD. Lo smoke Disegno sulla
fixture locale esistente si ferma sull'aspettativa dirty del primo tratto;
quell'editor non usa il file condiviso e i suoi sorgenti non sono stati modificati.
Questi controlli non certificano una suite generale interamente verde e non
sono stati alterati per nascondere le anomalie.

Le fixture `tests/collision-runtime-native.fixture.cjs` e
`tests/collision-runtime-boot.fixture.cjs` usano il launcher NW.js di Fusion.
La prima verifica su Map022 layout solo in memoria: movimento a pixel,
percorso seguito dalla routine nativa, separazione dei canali, impatto su
parete da 1 px, ignore della skill, visione, cerchio grande, tileset, eredità,
tile-event e bordi. La seconda verifica il caricamento reale da registry e
database. Impostare `ZIAP_COLLISION_RUNTIME` al sorgente del plugin e passare
la fixture al launcher come per la cattura.

Per la verifica completa con pubblicazione da WinUI creare una copia isolata
con `node tests/collision-e2e.setup.cjs <Fusion> <nuova-directory-.codex-temp> --webview`.
Il test WinUI usa quella radice con `ZIAP_COLLISION_ALLOW_TEMP_PUBLISH=1`:
il flag viene accettato solo sotto `.codex-temp`, dove scrive bozza e dati
runtime reali. `tests/collision-e2e.launch.cjs` riusa il launcher nativo con
`ZIAP_COLLISION_TEST_PROJECT` impostato alla copia e la fixture di boot.
Con `--webview` vengono copiati anche gli script e le immagini delle mappe
del test, perché WebView2 non serve risorse attraverso junction esterne.
Per il successivo boot NW.js creare una seconda copia senza quel flag e
trasferire il solo file compilato `data/fusion/collisions.json` dalla prima:
gli asset della seconda sono junction in lettura. I dati della
partita originale non vengono usati come destinazione di pubblicazione dei test.

I documenti [FusionCollisions](FusionCollisions.md) e
[FusionMapCollisions](FusionMapCollisions.md) conservano analisi e requisiti
successivi: non descrivono tutti funzionalità già implementate.

## Verifica Map024 e Map029 — 12 dicembre 2026

La fixture `tests/collision-puzzles-native.fixture.cjs` usa il runtime completo
su una copia isolata con script fisici (`collision-e2e.setup.cjs --runtime-copy`),
così un candidato del bridge può essere verificato prima dell'installazione.
Eseguire `tools/CollisionBridge install` contro la copia, impostare
`ZIAP_COLLISION_TEST_PROJECT` alla sua radice e usare `collision-e2e.launch.cjs`
con la fixture, come per il test di boot.

Risultati versionati in [FusionCollisionPuzzlesAudit.json](FusionCollisionPuzzlesAudit.json):

- 85 gruppi di stati delle celle, 42 percorsi seguiti dalla traslazione nativa,
  580 waypoint e nessuna eccezione.
- Map029: cinque gruppi di porte (switch 136–140), chiusura/apertura ripetute,
  comando nativo d'ingresso della porta 13 con ripristino di Through;
  timer della porta 140 scaduto dopo 661 aggiornamenti per 660 di attesa
  dichiarata, e cancellazione tramite il passaggio della porta 68.
- Ponte percorribile 70–74: assente, presente, rimosso e riattivato, anche con
  sostituzioni locali sulle stesse celle e ostacoli solo per i proiettili.
  I tile-event 40–50 sono invece ostacoli condizionali: il tile 103 è una
  stella che eredita il terreno e il tile 135 è solido. La prova conserva
  questa semantica, senza trasformarli automaticamente in pavimento.
- Map024: visibilità dello switch 127, corpi dei sette eventi del puzzle e
  consumo delle estensioni 6/10/12. Tutte le consegne est/nord/sud riescono
  sia con terreno ereditato sia con override; il budget è uguale nei due
  casi, il movimento bloccato non consuma passi, l'estensione ricarica e la
  consegna rimuove lo stato di trasporto.
- Un ostacolo di Map029 non si propaga a Map024, pur condividendo il tileset 4.
  Confermate anche le regressioni di Map022 e la fuga dall'altare sovrapposto
  in otto direzioni con Through disattivato.

Le prove hanno riprodotto e corretto due difetti: la possibilità di aprire
un ponte inattivo sostituendo il suo terreno e celle d'acqua dichiarate
libere dal raster nativo pur essendo solide per Yato. Le maschere del corpo
vengono calcolate una volta per geometria/profilo; nelle prove le query della
griglia hanno mediana circa 17 ms e massimo circa 150 ms includendo i calcoli
a freddo. Sono misure del processo QA, non un budget garantito in partita.
Le sequenze complete di storia, dialoghi e regia non fanno parte di questa
fixture; sono eseguiti i comandi e i provider che governano le collisioni.

## Prova da qui

Il comando condiviso [Prova da qui](MapPlaytest.md) avvia il gioco dalla casella
scelta con personaggio, direzione e preset di switch e variabili. Include la bozza
dell’editor aperto senza pubblicarla; gli altri editor usano i dati pubblicati.
