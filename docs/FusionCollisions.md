# Collisioni Fusion: analisi del gioco e proposta di workspace

Analisi dell'11 dicembre 2026. **Questa attività raccoglie lo stato effettivo e
definisce il percorso di implementazione; non modifica le collisioni del gioco.**

Sorgenti locali: `D:/Zenkaiverse/Fusion-Hexella-Dive` e questo repository.
HEAD di riferimento: Fusion `3f26dfc`, Studio `0fff323`. Entrambi i working tree
avevano modifiche preesistenti: i risultati si riferiscono ai file presenti sul
disco, inclusi quelli modificati, non al solo contenuto dei commit.
Hash delle sorgenti rilevanti e misure native sono in
[FusionCollisionsAudit.json](FusionCollisionsAudit.json).

L'approfondimento [Collisioni locali alla mappa e attraversamento](FusionMapCollisions.md)
sviluppa il flusso richiesto per il Map Design: collegamento automatico al
tileset attivo, regole tile locali, geometrie disegnate sulla mappa, apertura
di passaggi e coordinamento fra corpo di Yato, movimento e percorso.

L'implementazione dell'editor è descritta in
[Workspace Collisioni](CollisionWorkspace.md): navigazione delle mappe,
livelli per origine, scenari delle pagine, importazione delle forme runtime e
disegno/salvataggio di bozze locali per mappa e tileset e pubblicazione nel
gioco con ZDP_FusionCollisions. Movimento a pixel, percorso e proiettili
separati sono verificati nel runtime su Map022; il workspace documenta
comandi, prove e limiti della prima integrazione.
L'estensione del 12 dicembre su Map024/Map029 è verificata con bridge 1.0.1:
protegge anche le celle di pagine inattive e rende il percorso coerente con
le geometrie reali di terreno ed eventi. Evidenze e regressioni sono in
[FusionCollisionPuzzlesAudit.json](FusionCollisionPuzzlesAudit.json).

## Decisione architetturale

La struttura di **Illuminazione** è adatta anche a un workspace **Collisioni**:
documento Studio, sessione di modifica autorevole in C#, mappa MZ in WebView2,
overlay e manipolatori JavaScript, cronologia condivisa e finestra separabile.
La valutazione delle collisioni deve passare dai plugin reali mediante un
bridge Fusion. Il confronto con NW.js deve verificare geometrie e risultati
dei movimenti, oltre al fotogramma.

Non esiste oggi un unico sistema di collisioni da modificare. Sono distinti:

| Ambito | Sistema effettivo | Conseguenza per l'editor |
|---|---|---|
| Passabilità delle caselle | Flag MZ, eventi con grafica tile, override `isPassable` | Mostrare direzioni, origine e pagina attiva |
| Corpo che incontra ostacoli | Grid Free, `AACharCollider`, SAT | Geometria indipendente dalla grafica |
| Percorso verso una destinazione | `AAGridMapManager`, PF A*, bridge MovePos/YEP | Mostrare la griglia realmente interrogata |
| Interazione con eventi | `AACharInteractionArea`, trigger e direzione | Area e attivazione separate dal corpo solido |
| Ricezione degli attacchi | `AAHitBox`, filtri e regole ABS/Fusion | Modifiche con impatto sul combattimento |
| Arresto dei proiettili | `AAMapProjectilesCollisionsManager`, regioni/terrain e singola skill | Non derivarlo automaticamente dalla solidità |
| Visione dei nemici | Regioni/terrain e impostazioni IA ABS | Distinguere vista, tiro e cammino |
| Presentazione | AnimaX, layer equipaggiamento, camera | Posizione dello sprite e corpo fisico restano due dati |

La prima versione deve leggere questi ambiti e spiegare le differenze. Correggere
le discrepanze o cambiare i corpi avviene attraverso operazioni esplicite del
bridge, con una baseline di confronto.

## Censimento verificato

La scansione comprende tutte le mappe su disco e tutte le pagine, comprese
quelle non attive e la mappa dei prefab. I conteggi non rappresentano eventi
simultaneamente presenti in partita.

| Elemento | Quantità |
|---|---:|
| Plugin nel registry / attivi | 336 / 270 |
| Sorgenti mancanti di plugin attivi | 0 |
| Mappe / eventi / pagine | 90 / 1.920 / 2.907 |
| Pagine con condizioni | 1.119 |
| Pagine con grafica tile | 310 |
| Pagine Through / a priorità normale | 395 / 1.253 |
| Eventi con Hitbox YEP / pagine interessate | 37 / 59 |
| Pagine con commenti ABS / CGMZDT / XA | 277 / 57 / 7 |
| Pagine con `aCollider`, `aInteractionArea`, `aHitbox` espliciti | 0 / 0 / 0 |

I tile sono **48×48 px**; la risoluzione logica è 1920×1080 e la camera GALV
ha zoom configurato **1,5**. Map056 usa scorrimento ciclico verticale.
Le unità di authoring vanno mantenute in pixel logici, indipendenti da camera,
DPI e zoom del workspace.

Sono presenti 21 ID Regione non vuoti: 1, 10–13, 200, 230–232, 240–243,
248–255. Regioni 200 e 254 sono configurate come ostacoli alla visione ABS;
non sono configurate come divieti globali al movimento o ai proiettili.
CGMZ usa inoltre regioni per i propri strumenti, per esempio 255 per il
passaggio dell'arco. Un pennello collisioni non può appropriarsi di queste
Regioni senza conoscere gli altri consumatori. È preferibile una geometria
locale nel database del bridge.

### Ordine di caricamento rilevante

Indici a base zero nel registry corrente:

```text
  0 FOSSIL
 31 PKD_AnimaX_MZ
 32 ZDP_AnimaX_PageChangeCompat
 33 ZDP_AnimaX_SpritesheetCompat
 39 YEP_EventHitboxResize
 40 GALV_DiagonalMovementMZ
 47 PKD_MapEnhancer
 48 ZDP_MapEnhancerCompat
 49 CGMZ_DungeonTools
 95 Alpha_ABSZ
 96 Alpha_ABSZ_Ext_GridFreeMovement
 97 ZDP_YEPHitbox_GridFreeCompat
 98 ZDP_MovePos_GridFreeCompat
 99 ZDP_CGMZHookshot_GridFreeCompat
100 ZDP_CGMZInteract_GridFreeCompat
103–118 FusionCombat / Puzzle / Encounter / Arena / Trace / ZiapArenaPlaytest
192 FHD_Jetboard
322 FHD_DodgeStat
323 FHD_MovementSpeed
```

I nomi `ZDP_...` e `FHD_...` sono sotto `js/plugins/zenkaiDevPlugins/`.
OcRam Core/Movement sono presenti nel registry ma **disattivati**.
LGD_PixelEngine e TDDP_PixelPerfect sono file presenti su disco e non risultano
registrati. Non sono il motore di movimento della partita corrente.
FOSSIL gestisce anche namespace che possono restare locali al suo caricamento:
il bridge non deve assumere che ogni simbolo dichiarato dal vendor sia su `window`.

## RPG Maker MZ e Grid Free: cosa viene realmente verificato

### Percorso nativo MZ

In `js/rmmz_objects.js`, `Game_Map.checkPassage(x,y,bit)` legge prima i tile
degli eventi validi, poi gli strati mappa dall'alto al basso. La flag stella
`0x10` non decide il passaggio; la prima flag determinante prevale.
`isPassable(x,y,d)` converte la direzione 2/4/6/8 nei bit **1/2/4/8**.
`Game_CharacterBase.canPass` controlla confini, Through/debug Through,
passabilità dell'origine e dell'ingresso dalla direzione opposta, eventi e
veicoli. La diagonale nativa verifica due possibili percorsi ortogonali;
GALV interviene sul relativo metodo.

YEP estende anche `pos()` e limita il movimento degli eventi con hitbox
allargate quando non sono Through. Occorre conservare sia la sua occupazione
logica sia l'eventuale conversione in collider SAT.

### Movimento attivo

`Alpha_ABSZ_Ext_GridFreeMovement.js` è v1.3 con correzioni Fusion già integrate.
La sua funzione `AAGridFreeMovement.isActive()` restituisce sempre `true`.
Il giocatore usa vettori, traslazioni e percorsi con coordinate frazionarie.
Il parametro **12 px** definisce la griglia di ricerca del percorso, non uno
scatto obbligatorio di 12 px per ciascun aggiornamento del personaggio.

Il passo normale è governato da `FHD_MovementSpeed`: base engine 3, 100%
= 1,875 caselle/s a 60 aggiornamenti/s; corsa ×1,75. La schivata usa il proprio
passo 4 e una distanza base di 2 caselle. Ferite, Peso di Hexella, Carico e arma
riposta entrano nella politica già esistente. Riferimento:
`Fusion/docs/FHD_MovementSpeed.md` e `Fusion/AGENTS.md`.

Il flusso vettoriale consulta `AACharMovementUtils.isCharCanMoveTo`, che muove
temporaneamente il collider nella posizione proposta e interroga
`AAMapCollisionsManager`. In diagonale prova prima lo spostamento completo,
poi lo scorrimento X, poi Y. **La sonda modifica la posizione interna del
collider**: un'API di ispezione deve ripristinarla prima di restituire lo stato.
Se il personaggio non ha un collider, questa specifica verifica restituisce
libero; altri percorsi nativi possono applicare controlli differenti.

La geometria statica Grid Free viene costruita da `checkPassage` e dagli
elenchi di Regioni/Terrain vietati. Nel progetto entrambi gli elenchi sono
vuoti. Si creano box pieni 48×48 per le celle considerate bloccate. Il plugin
non ricostruisce le quattro pareti direzionali di MZ. Il suo hook per collider
di mappa personalizzati è ancora un TODO.

### Discrepanze riprodotte

**1. Direzioni MZ e bit passati a `checkPassage`.**
`AAMapCollisionsManager.isMapCellPassable` passa direttamente **2,4,6,8** a una
funzione che si aspetta una maschera di bit. Il blocco del bit 1, verso il
basso, può scomparire; i blocchi di altri lati possono trasformare una casella
direzionale in un ostacolo pieno.

La scansione dei soli strati mappa, senza eventi tile, rileva **27.941 celle
con passabilità direzionale**. Non sono tutte errori di gioco: è la superficie
da verificare prima di cambiare questa politica. Due celle di Map059,
**(8,15) e (32,15)**, bloccano solo verso il basso. Nel runtime nativo la
maschera è `[false,true,true,true]` per i bit 1/2/4/8 e manca l'ostacolo statico
Grid Free al loro centro. Coordinate a base zero.

Correggere il solo ciclo in `[1,2,4,8]` farebbe diventare solide anche queste
celle: non recupererebbe la semantica direzionale. Occorre decidere e testare
una politica di bordi, oppure mantenere esplicitamente le celle piene legacy.

**2. Collisioni MapEnhancer fuori dal percorso Grid Free.**
`PKD_MapEnhancer` modifica `Game_Map.isPassable`; la costruzione del terreno
Grid Free consulta direttamente `checkPassage`. Il database
`data/PKD_MapEnhancer/CollisionsDatabase.json` contiene due celle di Map001:
**(13,9), layer 0; (13,10), layer 1**. I layer non hanno condizioni.
Nel runtime, le quattro direzioni `isPassable` sono false, i quattro bit
`checkPassage` sono true e manca un ostacolo statico Grid Free al centro delle
due celle. Il bridge di MapEnhancer esistente corregge finestre e input,
non questa integrazione della geometria.

**3. Ricreazione dei collider YEP nel playtest.**
`ZDP_ZiapArenaPlaytest.refreshInteractionRuntime` richiama direttamente i
setup Alpha di collider e interazioni, dopo che `setupPage` ha già applicato
il bridge YEP. Il richiamo può sostituire la geometria YEP con i default.
La sonda nativa su **Map030 Event004**, `<Hitbox Right: 15>`, mostra l'area
d'interazione **768×48 px**, poi un cerchio **r30** dopo quegli stessi setup,
poi di nuovo 768×48 dopo `ZDP.YEPHitboxGridFreeCompat.refreshEvent`.
In questo stato la pagina è sotto i personaggi: il caso verificato riguarda
l'interazione, non un muro fisico. Il prossimo bootstrap deve riapplicare
l'intera catena di risoluzione, nello stesso ordine del gioco.

Queste tre discrepanze sono documentate e **non corrette da questa analisi**.

## Eventi, interazioni e ostacoli dinamici

### Geometrie attuali e priorità

| Sorgente | Regola attuale |
|---|---|
| Attore: `meta.aCollider` | Assegnazione fisica esplicita, oppure default globale; `none` la elimina |
| Evento: commento `aCollider` della pagina | Prevale sull'automatismo; `none` disattiva |
| Evento ordinario a priorità normale | Collider automatico circolare r14, dx0, dy4 |
| Evento ABS | Default fisico disattivato da `enemiesShouldHaveDefaultCollider=false` |
| Evento interagibile ordinario | Default r30, dx0, dy8; trigger 0/1/2 e pagina con comandi eseguibili |
| Commento `aInteractionArea` | Area esplicita, oppure `none` |
| YEP espanso | Il bridge genera box fisico/interazione dove applicabile, preservando i commenti Alpha espliciti |
| Evento Through, erased o senza pagina | I filtri degli ostacoli ne tengono conto; non basta mostrare la presenza di `_aaCollider` |

YEP legge le Note evento, poi i commenti della pagina che possono sovrascrivere
le singole estensioni. Il bridge esclude i battler ABS. La trasformazione è:

```text
width  = (left + right + 1) × tileWidth
height = (up + down + 1) × tileHeight
dx     = (right - left) × tileWidth / 2
dy     = down × tileHeight
```

Ci sono estensioni YEP fino a `Right:26`: il solo centro dell'evento non è
un bound sufficiente. Il bridge esistente aggiunge verifiche mirate per i
box lunghi anche fuori schermo e li rasterizza nel percorso. Un nuovo
indice spaziale deve considerare l'intera estensione della geometria.

Le interazioni Alpha verificano sovrapposizione con il corpo del giocatore,
direzione dello sguardo e trigger; i touch trigger non richiedono lo sguardo.
Il risultato dipende anche dalla selezione degli eventi interagibili e dai
relativi aggiornamenti. L'editor deve distinguere «area presente», «in contatto»
e «evento attivabile». Gli strumenti CGMZ aggiungono un proprio bersaglio tile:
il bridge Interact arrotonda le coordinate frazionarie verso il bersaglio
davanti al personaggio e conserva gli switch e le animazioni CGMZ.

### Contratti già corretti da preservare

- **Pagina che cambia:** collider fisico e interazione vengono ricreati, con
  invalidazione immediata della cache degli eventi.
- **Evento che appare sul giocatore:** il giocatore può uscire da una
  penetrazione già esistente; dopo la separazione rientrare è bloccato. Non
  viene attivato Through globale; terreno e altri ostacoli restano validi.
- **Tile-event e ponti:** `refreshTileEvents` conserva un'impronta di mappa,
  tileset, posizione e tile degli eventi non Through. Un cambio invalida
  terreno e griglia. Caso concreto: ponte retraibile di Map029; i puzzle
  di Map024 hanno ulteriori transizioni grafica tile/priorità.
- **Pathfinding:** esclusione del collider del richiedente, ostacoli dinamici
  aggiornati, diagonali senza taglio degli angoli e budget condiviso. Default
  8.192 nodi, distanza configurata 12 tile; MovePos estende temporaneamente
  la distanza a 128 e ripristina il valore precedente. Tolleranza di arrivo
  configurata 0,5 tile e ritentativo dopo 15 aggiornamenti.
- **Schivata:** la traslazione consulta le collisioni anche se la manovra
  attiva Through per altri aspetti. L'animazione AnimaX può finire prima;
  traslazione e invulnerabilità devono terminare insieme. Recupero dalla fine.
- **Rampino:** ha controlli e arrotondamenti propri per volo/aggancio/recupero;
  interrompe i mover Alpha e ripristina movimento, velocità e Through.
- **Puzzle:** `increaseSteps` è la fonte dei segnali; `distanceTiles` misura
  il movimento fra segnali senza consumare un'intera casella per ogni
  microspostamento. I lock della corsa hanno un proprietario.
- **Movimenti di scena e boss:** non tutti usano lo stesso solver. Per esempio
  Encounter `moveTo` può usare `jump_to`/`jump`; inseguimento e ritirata usano
  MovePos. La ritirata sceglie i candidati con `checkPassage(...,0x0f)`.

Nel censimento delle route compaiono 16 comandi salto, 64 Through ON, 36
Through OFF e 197 comandi script. Sono occorrenze statiche: non dimostrano
uno sbilanciamento di Through nella partita. Devono restare consultabili e
collegabili alle sorgenti. I plugin Eli Jump ritirati non vanno reintrodotti.

## Yato con AnimaX

### Stato effettivo, verificato nel renderer del gioco

L'attore è **Actors.json #1**, nota:

```text
<pSkillPointsVarId:40>
<xAnima:Yato>
<cp[6]:100>
```

La grafica standard dichiarata è `$YatoBase`, ma il profilo attivo è `Yato`
di AnimaX. Asset ufficiale: `img/charactersAA/Yato/Move.png`, **250×240**,
griglia **5×4**, celle **50×60**, direzioni D/L/R/U, velocità 15, offset
di animazione dx0/dy0. Lo sprite ha anchor **(0,5; 1)** e shiftY MZ **6 px**.
Non ci sono `aCollider` o `aHitbox` nell'attore.

| Canale | Valore ereditato attualmente |
|---|---|
| Corpo fisico | Cerchio r10 px, dx0, dy12 nel formato Alpha |
| Ricezione danni | Box 36×42 px, dx0, dy−4 nel formato Alpha |
| Area d'interazione propria | Nessuna; il giocatore incontra le aree degli eventi |

Questo significa che Yato **ha già collisioni**, ma dipendono dai default di
tutti gli attori. Manca una sua assegnazione esplicita e ispezionabile.

I layer equipaggiamento hanno celle 96×96 e offset Y+18; aumentano l'ingombro
visivo, non il corpo fisico. `ZDP_AnimaX_SpritesheetCompat` isola le celle
del corpo per evitare contaminazioni di texture. Il bridge collisioni deve
conservare questo percorso e non derivare la geometria dall'intero composito
di corpo, spada e scudo.

L'ispezione del PNG e delle venti celle conferma che il corpo arriva al fondo
delle celle. L'inviluppo alfa nelle ultime 12 righe varia con posa e direzione
(14–27 px di larghezza); non è una misura automatica del contatto col
terreno. Una collisione ricavata dall'alfa completo cambierebbe con i frame,
i capelli e l'equipaggiamento. Serve un'impronta stabile vicina ai piedi.

### Coordinate da non confondere

Per il formato Alpha, il box è ancorato al centro X e al fondo Y;
il centro di un cerchio usa invece **Y − 0,5 tile + dy/tileHeight**.
Per Yato, con tile 48 e shiftY6:

```text
F = piede logico MZ prima dello shift dello sprite
piede visuale = F − 6 px
centro fisico attuale = F − 12 px = piede visuale − 6 px
estensione fisica verticale = F − 22 … F − 2 px
box danni verticale = F − 46 … F − 4 px
```

I dx/dy del profilo AnimaX, i dx/dy del collider, `shiftY`, l'altezza del
salto e lo zoom camera sono trasformazioni differenti. Copiare dy12 in un
cerchio disegnato rispetto al fondo del PNG lo collocherebbe nel posto sbagliato.
Il bridge deve esportare la geometria risolta in coordinate mondo.

### Assegnazione proposta

Prima assegnazione: profilo stabile **`yato.exploration`**, legato ad
**actorId 1**, con adattamento esplicito allo stato del personaggio.
Il primo profilo conserva il cerchio r10/dx0/dy12 attuale e il box danni
36×42/dx0/dy−4, così rende esplicita la responsabilità senza alterare subito
cammino e combattimento. Il formato nativo equivalente nell'attore sarebbe
`<aCollider:c,0,12,10>` e `<aHitbox:b,0,-4,36,42>`; con il bridge proposto
l'assegnazione vive nel suo database invece di richiedere nuovi tag all'attore.

Il cerchio da 20 px di diametro è una base sensata e già operativa vicino ai
piedi, più piccola della sagoma alta 60 px. Si può confrontare con r11/r12
nelle prove di passaggi stretti e contatto con porte/NPC. Questi raggi sono
**candidati da calibrare**, non misure già approvate o applicate.
La hitbox danni resta una scelta distinta: ridurla ai piedi cambierebbe la
possibilità di colpire Yato e richiederebbe una verifica del combattimento.

Vanno risolti separatamente i contesti `Yato_ferito`, `_alzando`, `_steso`,
Jetboard, cutscene, morte, veicoli e rampino. Lo sprite ferito non implica
da solo un corpo più piccolo o Through. La schivata conserva il profilo fisico
e usa la politica di invulnerabilità già esistente. Equipaggiamento e cambio
arma non devono allargare automaticamente il corpo solido.

## Nemici, hitbox danni e proiettili

Alpha usa **Map021** come mappa dei prefab. Le otto definizioni di nemico in
`FusionCombat.json` rimandano agli eventi 2,3,4,12,19,20,21,22. Nel runtime
della sonda tutti e otto sono battler ABS e non hanno collider fisico.
Sette hanno il box danni di default **36×42**; il prefab Scudo della Covata,
a priorità non normale, non ha neppure la hitbox automatica in quello stato.
La sonda osserva le pagine sorgenti dei prefab: non certifica ogni stato
successivo di uno spawn o dell'encounter.

La Regina e Khari usano AnimaX, ma il profilo grafico non assegna una geometria
proporzionata automaticamente. Occorre distinguere profilo del prefab,
override di istanza e parte di boss; il loro collegamento va mostrato nel
workspace Nemici e nel nuovo workspace Collisioni. Rendere solidi tutti i
nemici cambierebbe attraversamento, inseguimento e sovrapposizione degli spawn.

Le hitbox `AAHitBox` sono usate dagli attacchi Alpha; `FHD_MeleeComboBridge`
può restringere ulteriormente i candidati con un rettangolo orientato per
gli affondi. Dimensioni del proiettile, traiettoria e raggio dell'effetto
sono altri dati ancora. Non equivalgono alla collisione del corpo.

Il terreno per i proiettili viene costruito da Regioni/Terrain vietati;
la funzione non eredita automaticamente le flag di passabilità dei muri MZ.
Gli elenchi globali correnti sono vuoti. Le skill hanno inoltre restrizioni
proprie e il contatto con i bersagli usa le loro hitbox. Un muro fisico nuovo
deve dichiarare se ferma anche proiettili e vista; quella scelta non va dedotta
dall'overlay rosso del movimento.

Il capitolo [Fosse, proiettili e abilità che ignorano ostacoli](FusionMapCollisions.md#fosse-proiettili-e-abilità-che-ignorano-ostacoli)
specifica canali dell'ostacolo, eccezioni dell'abilità e fasi del lancio.
Comprende i vincoli verificati del filtro eventi, del budget `pierce` e del
flag nativo che abilita la consultazione degli ostacoli dei proiettili.

## Cosa riusare da Illuminazione

| Componente Studio | Riutilizzo |
|---|---|
| `LightingIntegrationProvider` / `LightingDocumentProvider` | Rilevamento capability e descriptor dedicato |
| `LightingWorkspaceService` | Registry effettivo, percorsi validati, snapshot/hash delle dipendenze |
| `LightingMapSession` | Working state, operazioni semantiche, raggruppamento del trascinamento e undo/redo |
| `LightingJsonPatcher` | Patch conservative per le sorgenti native quando previste |
| `LightingDocumentViewModel` | Sessioni per mappa, dirty state e salvataggio comune |
| `LightingEditorView` | C# proprietario delle modifiche, browser proprietario dell'interazione visiva |
| `LightingWindowCoordinator` | Finestra staccabile con una sola sessione autorevole |
| `lighting-navigation.js` | Pan, zoom, navigatore e trasformazioni camera, da estrarre senza dipendenze CL |
| `LightingPlaytestService` | Sessione temporanea, mappa non salvata e lancio del runtime completo |

La logica specifica delle luci non va copiata. L'attuale overlay passabilità
di `Assets/ArenaPreview/arena-preview.js` legge solo flag e quattro strati
mappa: non risolve tile-event, MapEnhancer, YEP, collider e pagine attive.
Resta utile come strato «flag native», non come risultato finale di Fusion.

Illuminazione può caricare le classi originali MZ e un solo plugin isolato.
Per Collisioni, Alpha dipende da una pila più ampia e FOSSIL ne modifica
l'ambiente. Caricare meccanicamente tutti i 270 plugin nel WebView2 non
fornisce l'ambiente NW.js. Il piano pratico è:

1. riusare il rendering della mappa e i controlli dell'editor;
2. far risolvere stato e geometrie al bridge nel runtime nativo;
3. usare quelle geometrie serializzate nell'editor;
4. introdurre un runtime locale ridotto solo dopo averne verificato la parità
   delle query contro il gioco, usando gli stessi adattatori e la stessa SAT.

L'anteprima deve dichiarare se rappresenta configurazione statica, scenario
risolto o stato catturato dal gioco. Le condizioni arbitrarie di MapEnhancer
possono essere script: non vanno eseguite nel browser dell'editor. Per questi
stati si importa una cattura dal runtime completo.

## Bridge proposto: contratto e responsabilità

Nomi e schema in questa sezione sono **proposte**, non API già esistenti.

Un nucleo `ZDP_FusionCollisions` gestisce profili, assegnazioni, priorità e
invalidazione. Un adattatore `ZDP_FusionCollisions_AlphaABS` si collega ai
manager reali, integrando MZ, YEP e MapEnhancer. AnimaX fornisce trasformazioni
e identità visiva, senza diventare proprietario della fisica. Un piccolo
`ZDP_ZiapCollisionPlaytest` gestisce solo catture e prove opt-in, con il
lifecycle temporaneo già usato da Studio. L'ordine finale va validato dopo
gli attuali bridge e dopo gli alias tardivi installati al boot.

Database proposto sotto **`data/fusion/collisions/`**, con indice/profili
condivisi e file per mappa. È una risorsa del gioco, distribuibile con esso.
`.ziap` conserva solo preferenze di lavoro, selezione, camera e diagnostica.
La prima versione può usare un singolo file finché il writer garantisce un
salvataggio coerente; la divisione non deve introdurre riferimenti parzialmente
salvati. Va verificata anche l'inclusione del nuovo database nel deploy.

```text
describeCapabilities()
resolveActor(actorId, context)
resolveEvent(mapId, eventId, activePage)
snapshotMap(state) -> forme risolte, origini, pagine, revisioni e unità
probeMove(owner, from, to, mode) -> ammesso, geometrie incontrate, motivo
probePath(owner, from, to) -> griglia, percorso e motivo d'insuccesso
probeInteraction(player, event, input) -> contatto e trigger effettivo
invalidate(reason, affectedIds)
```

Il risultato di una sonda deve distinguere almeno terreno, bordo direzionale,
evento, parte di boss, Through, assenza di corpo, salto/trasferimento e budget
esaurito. Un percorso vuoto non prova da solo che la destinazione sia chiusa.

Ogni forma deve avere identità stabile, proprietario, canale, sorgente e
geometria in **pixel logici**, con anchor dichiarato. Per esempio il cerchio
attuale di Yato, rispetto al piede logico MZ, ha centro `(0,-12)` e raggio 10;
l'adattatore Alpha converte quel centro nel suo dy12. Forma dichiarata,
forma normalizzata dal vendor e forma risolta in mondo sono tre oggetti distinti.

`AACollider` converte width/height/radius in tile nel costruttore, ma mantiene
altri campi originali nella config. Non è un DTO da salvare o ricostruire
direttamente. Le letture ripetute non devono dividere nuovamente per 48,
modificare il personaggio o creare collider ad ogni fotogramma.

### Risoluzione e scritture

Priorità proposta: assegnazione esplicita dell'istanza/pagina nel database
bridge, profilo esplicito del proprietario, sorgente nativa esplicita, bridge
YEP, default del motore. Un override bridge deve essere intenzionale e
visibile; non deve occultare silenziosamente un tag nativo. Il legacy attuale
rimane la baseline per gli oggetti senza assegnazione.

Le forme iniziali sono cerchio e rettangolo, già supportate da Alpha.
Poligoni, capsule, ellissi e muri unidirezionali richiedono supporto reale in
solver e pathfinding prima che l'editor ne permetta il salvataggio.

Per i tag nativi il parser attuale usa stringhe CSV (`c,dx,dy,r` oppure
`b,dx,dy,w,h`), non gli oggetti JSON suggeriti da alcuni testi di help.
Nei commenti evento la presenza di parentesi `<...>` può lasciare `>` nel
campo numerico: il bridge deve produrre la forma realmente accettata,
validare numeri finiti e non affidarsi alle descrizioni del plugin.

Il salvataggio Studio passa da `ProjectWriteCoordinator`, hash ottimistici,
patch conservative e validazione. Scrivere `Actors.json`, `MapXXX.json`,
`Tilesets.json` o `js/plugins.js` è un'operazione RPG Maker con relativo
blocco di coesistenza. I nuovi file sotto `data/fusion/**` sono condivisi,
sempre protetti da concorrenza. La scelta di modificare una flag tileset
deve mostrare tutte le mappe interessate; un override locale non la modifica.

L'attuale writer Illuminazione precontrolla le mappe e le salva una alla
volta: non è una transazione atomica fra molti file. I profili condivisi e le
assegnazioni collisioni richiedono un ordine di commit/recovery esplicito,
oppure un'unica risorsa atomica per l'operazione iniziale.

Il runtime invalida in modo mirato terreno, griglia, ostacoli dinamici,
interazioni e proiettili quando cambiano pagina, Through, erase/spawn,
posizione, tileset, tile-event, layer MapEnhancer, profilo attore o contesto.
Le forme grandi si indicizzano per tutti i bounds interessati. Per le mappe
cicliche occorre provare anche i bordi ripetuti. Le query di movimento non
devono dipendere dalla visibilità della camera nel nuovo contratto.

La sessione playtest esistente arrotonda `playerX/playerY` a interi in
`ZDP_ZiapArenaPlaytest.readSession`. Il nuovo protocollo deve preservare
coordinate frazionarie, senza rompere le vecchie sessioni. Per una riproduzione
servono posizione reale e logica, mover attivo, tick, direzione, condizioni,
pagina, contesto e revisioni dei dati, non soltanto uno screenshot.

## Workspace proposto e ordine di lavoro

**World → Mappe → Collisioni**: mappa centrale, albero mappe/eventi/prefab,
inspector con sorgente ed ereditarietà. Strati separati per flag MZ, terreno
Fusion, corpi, interazioni, hitbox danni, proiettili/vista e percorso. I colori
devono avere una legenda. Un clic su un muro spiega da quale sistema proviene;
un clic su Yato apre profilo e assegnazione.

Per Yato servono frame/direzione di AnimaX, riferimento dei piedi, profilo
selezionato, forma effettiva e prova dei raggi candidati. I manipolatori
modificano pixel logici; griglia e snap sono preferenze dell'editor. Il
posizionamento e la geometria del personaggio vanno modificati separatamente.
I comandi della toolbar sono preferibili alla dipendenza dai tasti debug
C/P/J, da coordinare con FusionInput e con C usato per riporre l'arma.

Ordine consigliato:

1. **Baseline e bridge di lettura.** Capability, canali, provenienza, snapshot
   e sonde nel runtime; caricamento mappe/pagine e profili in sola lettura.
2. **Yato assegnato esplicitamente.** Profilo con i valori attuali, preview
   AnimaX e prove geometriche. Valutazione separata di r11/r12.
3. **Terreno locale per il Map Design.** Mappa collegata al tileset attivo,
   aggiunta/sostituzione/ripristino della base, profili tile locali e percorso
   coerente con Yato. Dettaglio e tranche in `FusionMapCollisions.md`.
4. **Eventi e integrazioni.** Override pagina/istanza, ereditarietà YEP,
   adattatore MapEnhancer e decisione sulla passabilità direzionale;
   confronto contro la baseline delle mappe coinvolte.
5. **Prefab e combattimento.** Profili nemici/parti boss, hitbox danni e canali
   proiettili/vista, con collegamento ai workspace Nemici e Boss.

## Requisiti ulteriori del sistema e decisioni aperte

L'audit fornisce una base sufficiente per progettare il bridge. Geometrie,
override della mappa e canali vanno però accompagnati da un contratto di
movimento, contatto e ciclo di vita. La tabella seguente indica cosa va
specificato e verificato nel bridge; non afferma che tutti questi comportamenti
siano assenti dai plugin già installati.

| Area | Contratto richiesto per Fusion | Esempio di accettazione |
|---|---|---|
| Matrice delle collisioni | Chi incontra chi, distinguendo terreno, personaggi, parti boss, colpi e sensori | Un alleato può essere attraversabile senza diventare bersaglio del colpo |
| Movimento e risposta | Contatto, scorrimento, angoli, margini numerici e arresto del movimento residuo | Yato costeggia una parete senza tremolio e senza guadagnare velocità |
| Oggetti veloci | Verifica dello spazio percorso, non solo della posizione finale | Un proiettile o una schivata non salta una parete sottile fra aggiornamenti |
| Sensori | Aree non solide, ingresso/permanenza/uscita e regole di riattivazione | Una zona puzzle rileva Yato, senza bloccarlo o lanciare lo stesso evento a ogni tick |
| Sovrapposizioni | Politiche per spawn, caricamento, cambio forma e ostacoli che compaiono | Una porta che si chiude sul giocatore applica una regola definita invece di intrappolarlo |
| Ostacoli dinamici | Aggiornamento di geometria, percorsi e contatti dopo cambi di pagina/stato | Un ponte chiuso non resta percorribile nella vecchia cache |
| Combattimento | Attivazione temporale delle hitbox, identità del colpo, ripetizioni e cooldown | Un attacco colpisce una volta o più volte soltanto secondo le sue regole |
| Navigazione | Stessa geometria e stesso ingombro del corpo nel percorso; ritentativi limitati | Il clic non sceglie un varco che Yato non può attraversare |
| Tempo e ordine | Tick del motore autorevole, pausa, ordine degli impatti e modifiche differite | Un cambio pagina durante un impatto non produce due callback o un bersaglio già eliminato |
| Salvataggi e trasferimenti | Stato di gioco persistente separato dalle cache ricostruibili | Caricare ricostruisce le forme correnti e non recupera collider di una pagina precedente |
| Prestazioni | Ricerca locale degli ostacoli, invalidazione mirata, assenza di dipendenze dalla camera | Un muro fuori schermo conta nel percorso senza scandire ogni forma a ogni passo |
| Strumenti e diagnostica | Sorgente, motivo del blocco, percorso, snapshot e controlli sul level design | Il designer individua una porta irraggiungibile e sa quale regola la chiude |

### Sensore, corpo e superficie hanno ruoli diversi

Un sensore rileva una sovrapposizione senza rispondere come un muro. Può
rappresentare zona puzzle, checkpoint, trappola, attivazione di una scena o
area d'interazione. Il modello deve prevedere identità stabile della coppia,
ingresso, permanenza e uscita, con azione una tantum o ripetuta esplicita.
Distruzione, erase, trasferimento e cambio pagina devono liberare i contatti
precedenti. Per una zona pericolosa il cooldown del danno è una regola di
gioco distinta dalla frequenza con cui viene controllata la sovrapposizione.
Questa distinzione fra aree di rilevamento e corpi solidi è documentata anche
da [Godot](https://docs.godotengine.org/en/stable/tutorials/physics/physics_introduction.html).

Una superficie come acqua bassa, fango o ghiaccio può invece modificare
movimento, suono o effetti senza essere solida. Per Fusion gli effetti di
velocità devono comporsi con `FHD_MovementSpeed`, stati e lock con proprietario;
non vanno aggiunti nuovi moltiplicatori ad ogni tick né cambiati i valori
di mobilità già approvati. Lo sviluppo di queste superfici dipende dal loro
uso effettivo nel gioco.

### Ordine di simulazione e ciclo di vita

Il bridge usa il tick autorevole del motore e le sue regole di pausa; il
ridisegno dell'editor non deve far avanzare la partita. È necessario fissare
l'ordine fra movimento, rilevamento contatti, risoluzione impatti, segnali
di gioco e modifiche a eventi/forme. Quando un callback elimina un evento
o cambia una pagina, il resto dell'iterazione deve poter riconoscere una
forma invalidata. Una soluzione è accodare le mutazioni alla fase prevista
e convalidare gli ID prima di emettere i successivi effetti.

Le collisioni del combattimento devono collegarsi all'identità e alla fase
dell'attacco. AnimaX può rappresentare la fase visiva, ma il contorno della
spada nel PNG non definisce da solo durata e numero degli impatti. Le regole
attuali di ripetizione, schivata e fine della traslazione restano la baseline.
Le letture di debug devono essere prive di effetti sullo stato.

Un controllo del segmento o della forma lungo lo spostamento previene il
salto degli ostacoli fra due posizioni. Il risultato deve considerare il
primo contatto utile e il movimento residuo. Si tratta di un problema
distinto dal numero di fotogrammi renderizzati; la documentazione
[Box2D su simulazione e collisioni continue](https://box2d.org/documentation/md_simulation.html)
descrive questa distinzione. Per Fusion la scelta dell'algoritmo deve essere
validata contro i mover già presenti, senza adottare automaticamente i
parametri o le unità di un altro motore.

### Decisioni di gameplay ancora da fissare

| Decisione | Baseline o proposta iniziale | Cosa richiederebbe una scelta diversa |
|---|---|---|
| Giocatore contro nemici e nemici fra loro | Conservare gli otto prefab sorgenti senza corpo fisico finché non assegnati esplicitamente | Blocchi nelle strettoie, affollamento, boss, spawn e inseguimento vanno riprovati |
| Fosse | Bordo che impedisce il cammino, tiro consentito, secondo il requisito espresso | Caduta, danno e recupero richiedono una meccanica dedicata |
| Porta che si chiude su Yato | Proposta: rinviare la chiusura finché il volume è occupato; per un collider apparso conservare l'uscita dalla sovrapposizione già supportata | Una porta che spinge o schiaccia richiede regole e presentazione dedicate |
| Knockback contro un muro | Proposta: arresto al primo ostacolo senza aggiungere danno da urto | Danno da impatto, rimbalzo o caduta richiedono una specifica di combattimento |
| Cambio forma, spawn e caricamento dentro un ostacolo | Verifica della destinazione e recupero limitato al contesto; niente Through permanente | Ricollocazione, annullamento o ritorno all'ultima posizione sicura vanno scelti per quel caso |
| Ponti con passaggio simultaneo sopra e sotto | Richiede un piano logico esplicito, se la meccanica viene richiesta | Il solo ordine di disegno non risolve occupazione, percorso e targeting |

Le proposte non sono decisioni già approvate e non cambiano la partita.
L'invulnerabilità di una manovra, il suo contatto col terreno e il contatto
con altri personaggi devono restare scelte separabili. Per esempio la
schivata attuale non deve diventare implicitamente capace di attraversare
una parete solo perché protegge dai danni.

### Strumenti minimi per progettare e verificare

La prima versione dovrebbe offrire selezione di un profilo e una query
«perché non posso passare?», con geometria incontrata, sorgente e regola
applicata. Sono utili la traccia del movimento richiesto/effettivo, i
contatti, la griglia, il percorso e la traiettoria del colpo selezionato.
Le capture già previste vanno associate a versione del bridge, dati,
condizioni e tick. La riproduzione serve a confrontare lo stesso scenario,
senza promettere identità numerica fra ogni piattaforma o versione del runtime.

Il Pre-Flight può rilevare forme fuori mappa, riferimenti mancanti, regole
tile obsolete, doppie fonti che bloccano la stessa apertura, destinazioni
di transfer occupate e interazioni irraggiungibili per il profilo scelto.
La raggiungibilità va dichiarata rispetto a uno scenario: una porta
condizionata non è un errore soltanto perché è chiusa nello stato iniziale.

Map022 può ospitare le prove base in memoria; Map024/Map029 coprono i casi
dinamici reali. Completano la verifica vecchi salvataggi, cambio scena,
perdita/ripresa del focus, menu e pausa, tastiera, analogico e clic, mappe
cicliche, basse frequenze di rendering e scene dense. Le prestazioni vanno
misurate su query e aggiornamenti, con particolare attenzione al caso
peggiore e alla creazione di oggetti temporanei.

### Confine della prima implementazione

Il nucleo utile per Fusion comprende forme semplici e composte, canali,
profili, movimento con risposta stabile, sonde di percorso/tiro, sensori,
aggiornamenti dinamici, persistenza e diagnostica. Le collisioni composte
possono essere realizzate con più cerchi/rettangoli associati allo stesso
proprietario; l'editor non deve promettere poligoni non ancora supportati.

Oggetti spingibili con massa, rimbalzi fisici, piattaforme che trasportano
il personaggio, più piani simultanei, ricochet e terreno distruttibile sono
estensioni da implementare quando una meccanica concreta le richiede.
Il controllo del personaggio ha requisiti propri di risposta: anche la
documentazione [Box2D sui character mover](https://box2d.org/documentation/md_character.html)
tratta il movimento come un sistema da adattare al gioco.

L'ordine proposto resta: bridge di lettura e profilo Yato; terreno locale
e risoluzione dei movimenti; sensori e transizioni dinamiche; politiche
complete di abilità/combattimento; perfezionamento del Map Design. Lo schema
iniziale deve già distinguere questi ruoli per poterli introdurre senza
riconvertire le collisioni salvate.

## Verifiche svolte e verifiche ancora necessarie

Eseguite senza modificare database, mappe, registry o plugin del gioco:

- censimento JSON di tutte le mappe e del registry;
- ispezione del PNG ufficiale e delle venti celle di Yato;
- sonda NW.js con motore e plugin reali, account/telemetria/Discord esclusi e
  salvataggi su disco soppressi dal launcher QA già esistente;
- misure native di Yato, MapEnhancer, due celle di Map059, ricreazione YEP
  e otto prefab sorgenti; **zero eccezioni runtime**;
- suite esistenti `test_gridfree_pathfinding`, `test_gridfree_spawn_escape`,
  `test_hexella_weight_collisions`, `test_cgmz_hookshot_gridfree`,
  `test_cgmz_interact_gridfree` e `test_fhd_movement_speed`: tutte superate.

La sonda non fa avanzare gli interpreti delle mappe caricate per l'analisi;
non costituisce una partita completa né una verifica visiva di ogni passaggio.
I conteggi della passabilità statica non includono i tile-event; le sonde
native citate includono gli eventi delle pagine risolte in quel contesto.
Non è ancora stato collaudato un profilo alternativo di Yato nel movimento
completo della partita; le prove di strettoia con raggi candidati sono
sonde geometriche sintetiche, documentate nell'approfondimento Map Design.

Prima del rilascio del bridge servono: parità delle query editor/NW.js;
passaggi stretti, contatto, diagonali e alte velocità; ostacoli sottili e
attraversamento fra aggiornamenti; cambio pagina durante il contatto;
spawn sovrapposto; ponte Map029; puzzle Map024; YEP lungo e fuori schermo;
Map056 ciclica; schivata contro un muro; rampino e Jetboard; cambio profilo
AnimaX; vecchi salvataggi e trasferimenti; proiettile contro muro e bersaglio;
budget dei percorsi e prestazioni con molti eventi. Le dimensioni del corpo
del richiedente devono essere considerate anche nel percorso: una cella di
ricerca libera non garantisce il passaggio di ogni profilo.

### Riproduzione

Da questo repository, audit statico senza eseguire codice del gioco:

```powershell
node scripts/audit-fusion-collisions.mjs D:/Zenkaiverse/Fusion-Hexella-Dive .codex-temp/fusion-collisions/audit.json
```

Lo script rifiuta output dentro il repository del gioco. Il JSON completo
comprende mappe, sorgenti dei tag e riferimenti ai comandi di movimento.

Dal repository Fusion, sonda nativa con il launcher QA esistente:

```powershell
node tools/qa_fhd_combat_stress_runtime.js 'C:/Program Files (x86)/Steam/steamapps/common/RPG Maker MZ/nwjs-win/nw.exe' collision-audit D:/Zenkaiverse/ziap-studio/scripts/fusion-collisions-runtime.fixture.cjs
```

Il launcher scrive solo i propri artefatti sotto
`Fusion/.tmp/combat-stress/collision-audit/`, con runtime nascosto e profilo
dedicato. Il report nativo è `report.json`; screenshot e profilo CPU finali
sono artefatti del launcher, non riferimenti visivi delle mappe sondate.
La copia sintetica versionabile dei risultati è il JSON allegato a questo
documento. Non eseguire i tool storici di migrazione per riprodurre l'audit.

### Sorgenti principali da consultare nell'implementazione

- Studio: `docs/LightingWorkspace.md`, `docs/ProjectWriteSafety.md`,
  `src/ZiapStudio.Core/Lighting/`, `src/ZiapStudio.Services/Lighting/`,
  `src/ZiapStudio/Views/LightingEditorView.cs`,
  `src/ZiapStudio/Assets/LightingPreview/` e `Assets/ArenaPreview/arena-preview.js`.
- Fusion: `js/rmmz_objects.js` (`checkPassage`, `canPass`, pagine e coordinate);
  `Alpha_ABSZ.js` (`AACollider`, `AAHitBox`, proiettili, trasformazioni);
  `Alpha_ABSZ_Ext_GridFreeMovement.js` (corpi, interazioni, percorso e mover).
- Fusion: bridge YEP/MovePos/CGMZ, `PKD_MapEnhancer.js`, `ZDP_MapEnhancerCompat`,
  `ZDP_FusionPuzzle_Movement`, `ZDP_FusionEncounter_Movement`,
  `FHD_MovementSpeed`, `FHD_DodgeStat`, `FHD_MeleeComboBridge`,
  `ZDP_ZiapArenaPlaytest`, `ZDP_FusionRuntimeTrace`.
- Fusion: `docs/FHD_Yato_AnimaX.md`, `docs/FHD_MovementSpeed.md`,
  `data/Actors.json`, `data/FusionCombat.json`, `data/Map021.json`,
  `data/PKD_MapEnhancer/` e parametri effettivi in `js/plugins.js`.
