# Collisioni locali alla mappa e attraversamento del giocatore

Estensione dell'[analisi Collisioni Fusion](FusionCollisions.md), 11 dicembre
2026. Le funzioni e il formato descritti sono una proposta di implementazione;
le verifiche sul gioco corrente sono indicate separatamente.

Stato del 12 dicembre: il bridge 1.0.1 e l'editor sono implementati; la
verifica nativa su Map024/Map029 copre porte, ponte e tutte le consegne del
Peso di Hexella. Consultare [Workspace Collisioni](CollisionWorkspace.md)
e [audit delle prove](FusionCollisionPuzzlesAudit.json) per lo stato attuale;
le sezioni propositive seguenti conservano il disegno originario del sistema.

## Proposta per il Map Design

**La mappa deve essere il documento di lavoro delle collisioni.** Il tileset
attivo fornisce la base e i riferimenti grafici; la mappa conserva le proprie
eccezioni. Aprendo Map029, per esempio, il workspace carica automaticamente
tileset, flag, strati, eventi e regole locali di Map029. Si può restringere
il corpo di un tavolo, aprire un passaggio o disegnare una parete senza creare
un duplicato del tileset o cambiare le altre mappe.

Servono tre ambiti di assegnazione, visibili nel comando di applicazione:

| Ambito | Esempio | Effetto |
|---|---|---|
| **Questa posizione della mappa** | Un tavolo particolare lascia spazio a sinistra | Cambia solo l'occorrenza selezionata |
| **Questo tile in questa mappa** | Tutti i tavoli di Map029 hanno la stessa impronta | Cambia le occorrenze corrispondenti di Map029 |
| **Profilo condiviso del tileset** | Un tronco ha normalmente una base circolare | Si applica alle mappe che ereditano quel profilo |

L'ambito predefinito per il pennello e le maniglie è **questa posizione**.
Una regola sulle occorrenze mostra quante celle coinvolge; la promozione a
profilo condiviso mostra tutte le mappe coinvolte. La grafica del tile
selezionato è un riferimento per disegnare la geometria, non il suo contenitore.

### Evidenze nel progetto attuale

Le 90 mappe su disco usano **28 tileset distinti**, di cui **16 condivisi da
più mappe**. Esempi:

| Tileset | Mappe che lo dichiarano |
|---|---:|
| #4 Dungeon | 19 |
| #1 Overworld | 17 |
| #13 TestArea | 7 |
| #6 Dungeon Modificato | 5 |
| #51 (NEW) Laboratorio del Mausoleo | 4 |

I conteggi includono bozze e mappe tecniche. Il problema della modifica
globale è comunque concreto: #4 è condiviso, fra le altre, da Map024, Map029,
Map030 e Map051. Una modifica alle sue flag non descrive un'eccezione di una
sola di queste mappe.

Studio risolve già `MapXXX.json.tilesetId` in nome, immagini A1–E e flag
attraverso `FusionWorldWorkspaceService`. Il collegamento grafico mappa →
tileset esiste: va esteso al database e al runtime collisioni.

## Possibilità e scelta consigliata

| Soluzione | Vantaggio | Limite | Ruolo proposto |
|---|---|---|---|
| Copia del tileset con nuove flag | Funziona con la passabilità MZ | Duplica configurazioni; resta a celle/lati interi | Possibilità legacy, non flusso principale |
| Regole tile limitate alla mappa | Riutilizza la grafica senza cambiare altre mappe | Lo stesso tile può avere ruoli diversi anche nella stessa mappa | Secondo livello di riuso |
| Pennello e forme locali sulla mappa | Controllo dell'ingombro reale e delle eccezioni | Richiede il bridge nel solver e nel percorso | **Flusso principale** |
| Regioni/Terrain | Semplici marcatori nativi | In Fusion hanno già altri consumatori; sono una sola etichetta per cella | Selettori opzionali, senza appropriazione automatica |
| Eventi invisibili con collider | Utili per ostacoli dinamici già legati a eventi | Moltiplicano eventi, pagine e dipendenze per il terreno statico | Riservati a oggetti di gioco dinamici |
| Maschera immagine delle collisioni | Adatta a mappe disegnate/parallax | Nuovo asset, compilazione, risoluzione e aggiornamento da gestire | Import futuro, dopo le forme locali |
| Mappa con solo geometria manuale | Massima libertà da flag e decorazioni | L'intero terreno diventa responsabilità del designer | Modalità avanzata esplicita, non predefinita |

La scelta consigliata è **eredità dal tileset + override locali alla mappa**,
con geometrie fisiche in pixel logici e profili tile riutilizzabili.
L'assenza di un override conserva il comportamento legacy.

## Collegamento al tileset attivo

Occorre distinguere:

- **Tileset dichiarato dalla mappa:** `MapXXX.json.tilesetId`, usato quando
  si apre il documento senza uno stato di gioco importato.
- **Tileset attivo in partita:** `$gameMap.tilesetId()`. Può cambiare con
  il comando MZ 282 o con script, pur restando sulla stessa mappa.

La scansione corrente non trova comandi MZ 282 in mappe/Common Events.
Questo non esclude modifiche da plugin o script costruiti dinamicamente.
Il motore supporta già il cambio: `changeTileset` aggiorna l'ID e chiama
`refresh`. Il refresh Grid Free include l'ID tileset nella propria impronta
e invalida terreno e griglia.

La sonda nativa su **Map022**, senza scrivere la mappa, ha misurato:

| Stato temporaneo | ID nel JSON | ID attivo | Collider terreno | Celle griglia bloccate |
|---|---:|---:|---:|---:|
| Ingresso | 13 | 13 | 237 | 1.488 |
| `changeTileset(4)` | 13 | 4 | 231 | 1.440 |
| Ripristino 13 | 13 | 13 | 237 | 1.488 |

La griglia è 100×100 in tutti e tre gli stati. I conteggi comprendono la
geometria generata dal plugin, inclusi i suoi bordi: non sono conteggi di
tile solidi del solo JSON. Confermano il collegamento al tileset effettivo
e il ripristino delle cache nel percorso corrente; non misurano il bridge
proposto, che ancora non esiste.

### Politica delle regole al cambio tileset

Le forme disegnate nello spazio della mappa restano nelle stesse coordinate.
Le regole che selezionano una grafica sono invece legate a `tilesetId` e
tile: una regola per il tile 512 del tileset 13 non deve applicarsi al tile
512 del tileset 4. La stessa cifra può rappresentare un oggetto diverso.

Il workspace mostra «Dichiarato #13 / Attivo #4» quando importa questo stato.
Se si vuole usare lo stesso profilo con due tileset, si crea un'associazione
esplicita. In assenza di un'associazione si eredita la base del tileset attivo;
le eccezioni incompatibili sono segnalate senza rendere l'intera mappa libera.

Per gli autotile vanno distinti **tipo** e **forma**: MZ codifica 48 forme
per ciascun tipo (`getAutotileKind` / `getAutotileShape`). Una regola normale
può seguire tutte le forme dello stesso tipo; una regola per un bordo preciso
deve selezionare la forma. Non basta confrontare il rettangolo nel PNG.

## Operazioni che servono davvero

Il pennello propone tre operazioni diverse:

1. **Aggiungi ostacolo:** rettangolo/cerchio statico locale, eventualmente
   composto da più forme, con canali espliciti movimento/proiettili/vista.
2. **Sostituisci collisione del terreno:** rimpiazza la base della zona
   selezionata con zero o più forme. Consente sia di liberare una cella sia
   di ridurre un ingombro pieno alla sola base di un mobile.
3. **Ripristina eredità:** elimina l'eccezione locale e ricalcola il risultato
   da tileset, regole condivise e stato corrente.

Sono necessari anche selezione, spostamento, ridimensionamento, copia di forme
e pennello di celle, con un trascinamento corrispondente a una sola operazione
undo. Snap a tile, sottocella o pixel è una preferenza del designer: non cambia
automaticamente la risoluzione del pathfinding.

### Aprire un passaggio richiede sostituire la base

Aggiungere solo nuovi collider non basta. Se il tile originario produce già
un box 48×48, disegnare due piccoli montanti ai lati lascia comunque quel
box al centro. Il bridge deve poter **escludere il contributo statico
selezionato e generarne il sostituto**.

Per una porta, l'operazione può sostituire il terreno della cella con due
rettangoli laterali e lasciare il varco centrale. Questo evita di richiedere
subito sottrazioni arbitrarie fra poligoni. La prima versione può consentire
sostituzioni di celle intere con insiemi di box/cerchi; ritagli arbitrari e
maschere immagine richiedono un compilatore geometrico successivo.

L'apertura riguarda il terreno selezionato. Non restituisce semplicemente
`canPass=true`: una porta evento chiusa, un NPC, un altro ostacolo, il bordo
mappa e le regole del contesto continuano a essere verificati. Il collider
di Yato va provato interamente, anche se il suo centro è dentro la zona libera.

### Strati e sorgenti

La base MZ non è l'unione di un ostacolo per ogni immagine: stelle, strati
superiori ed eventi con grafica tile decidono il passaggio in un ordine
preciso. L'editor mostra lo stack della cella, lo strato selezionato e la
sorgente che determina il risultato.

Una sostituzione del solo terreno della mappa non deve cancellare il
contributo di un tile-event. Il ponte retraibile di Map029 deve continuare
a cambiare stato con le proprie pagine. Se l'override desidera sostituire
anche una sorgente evento, deve riferirla esplicitamente e mostrare quella
responsabilità. Occorre evitare che il medesimo ostacolo venga aggiunto sia
come collider statico sia come evento.

Per le regole sulle occorrenze servono selettori espliciti: ID tileset,
tile esatto o tipo autotile, eventuale forma, strato o fonte effettiva.
Un elemento decorativo su uno strato superiore non deve introdurre
automaticamente una collisione nel pavimento sottostante.

## Fosse, proiettili e abilità che ignorano ostacoli

**Una fossa deve poter bloccare il movimento a terra lasciando passare un
proiettile.** Questo appartiene al profilo dell'ostacolo: per sparare sopra
una fossa non occorre rendere l'abilità capace di attraversare tutti i muri.
Le eccezioni specifiche delle abilità sono un secondo livello di regole.

### Canali dell'ostacolo

Configurazioni proposte, non già applicate al gioco:

| Profilo | Movimento a terra | Volo del proiettile ordinario | Linea di vista |
|---|---|---|---|
| Fossa | Blocca | Lascia passare | Lascia passare |
| Parete piena | Blocca | Blocca | Blocca |
| Recinzione aperta al tiro | Blocca | Lascia passare | Lascia passare |
| Pavimento | Lascia passare | Lascia passare | Lascia passare |
| Barriera selettiva | Secondo profilo | Filtra tipo/abilità | Secondo profilo |

La stessa forma può quindi appartenere al canale movimento senza appartenere
al canale proiettili. Per un oggetto alto e uno basso possono anche servire
forme diverse nei due canali. Non si deve copiare automaticamente il contorno
che blocca i piedi nel contorno che arresta un colpo.

L'editor può offrire preset «Fossa», «Parete», «Recinzione», oltre ai singoli
controlli «Blocca movimento», «Blocca proiettili», «Blocca vista». Tipo di
ostacolo e canali restano dati espliciti; un tile apparentemente scuro non
diventa automaticamente una fossa.

### Politica della singola abilità

Un'abilità può poi dichiarare un profilo di attraversamento. Esempi:

- proiettile ordinario: incontra solo gli ostacoli che bloccano quel tipo di tiro;
- attacco spettrale: ignora gli ostacoli del mondo selezionati dal suo profilo,
  conservando i contatti con i bersagli validi;
- proiettile perforante: colpisce più bersagli secondo il proprio budget;
  l'attraversamento delle pareti rimane una scelta distinta;
- colpo che viaggia sul terreno: può fermarsi sui bordi delle fosse anche
  quando una freccia le attraversa;
- abilità di spostamento: può superare una fossa se previsto, ma verifica
  separatamente la posizione d'arrivo e gli ostacoli che non può ignorare.

Meglio usare proprietà semantiche degli ostacoli e profili riutilizzabili,
con eventuali eccezioni per ID abilità, invece di duplicare liste di skill
su ogni muro. L'assegnazione vive nel database bridge e può essere collegata
all'Arsenale abilità. Non si introducono nuovi notetag nel gioco in questa fase.

La regola risolta dipende da **fase dell'abilità, canale, profilo del lancio e
ostacolo**. Ignorare ostacoli del mondo non elimina automaticamente portata,
durata, bersagli amici/nemici, hitbox danni, eventi attivabili o limiti dell'arena.
Il profilo va acquisito al lancio: cambiare arma mentre il proiettile è in
volo non deve cambiarne retroattivamente le regole.

### Fasi da distinguere

| Fase | Domanda |
|---|---|
| Selezione bersaglio/punto | È selezionabile oltre la fossa o dietro una parete? |
| Traiettoria del colpo | Quali ostacoli incontra lungo il percorso? |
| Impatto | Si arresta, attraversa, esplode o attiva un evento? |
| Area d'effetto | L'esplosione si propaga attraverso una parete? |
| Spostamento dell'utilizzatore | Il corpo può percorrere la traiettoria e occupare l'arrivo? |

Un effetto istantaneo o un'area piazzata a distanza non hanno necessariamente
un proiettile in volo: richiedono la propria politica di selezione e di
propagazione. Un colpo che supera una fossa può comunque produrre un'esplosione
fermata da una parete. Un salto o un teletrasporto non si risolvono attivando
Through su tutto. La quota grafica del proiettile non costituisce di per sé
una simulazione di altezza o di arco balistico.

### Cosa esiste già in Alpha ABS e cosa manca al bridge

Il gioco corrente separa `AAMapCollisionsManager` da
`AAMapProjectilesCollisionsManager`. Il secondo genera ostacoli dalle liste
globali `noProjectilesPassRegionIds` / `noProjectilesPassTerrainTags`, senza
ereditare automaticamente le flag MZ. Le skill dispongono inoltre di
`noPassRegions` e `noPassTerrains`. Le liste globali correnti sono vuote;
la sonda su Map022 misura 237 collider del terreno movimento e zero del
terreno proiettili. Questa separazione consente il caso fossa, ma oggi non
identifica automaticamente le fosse rispetto alle pareti.

Gli eventi supportano anche commenti nativi `blockProjectiles:no`,
`blockProjectiles:ID,...` e `blockProjectilesExcept:ID,...`. Il filtro considera
Through, erased e livello del bersaglio. La sonda dei metodi reali conferma
il filtro per ID. Occorre comunque che l'evento entri fra i candidati del
contatto: il solo collider fisico `aCollider` non gli assegna una hitbox
proiettili. Nel censimento corrente non sono stati trovati questi commenti
nelle pagine delle mappe/Common Events scandite.

**Il budget `pierce` non è una politica generale di attraversamento del
terreno.** Gli ostacoli statici portano a `_executeNoContactHit`, indipendentemente
da quel budget. Gli eventi bloccanti passano invece da `_executeHit`: nel
metodo corrente consumano il budget e possono lasciare proseguire il colpo.
La sonda strumentata di quel metodo, con evento sintetico, conferma che un
budget iniziale 2 resta a 1 senza disporre il proiettile; con 0 o 1 il
proiettile viene disposto. Non è una prova di sparo attraverso un muro reale.
Il bridge dovrà esplicitare la differenza fra bersaglio perforabile,
ostacolo distruttibile e parete che arresta il colpo.

C'è inoltre un vincolo concreto di integrazione: il metodo nativo
`AAProjectile._updateHitWithMapObstacles` consulta il manager geometrico solo
se `_isHaveForbiddenRegions` o `_isHaveForbiddenTerrainTags` è attivo.
La sonda strumentata misura zero chiamate con entrambi falsi e una chiamata
con il flag Regioni vero. **Aggiungere forme al solo manager non basta**:
il bridge deve collegare anche il percorso di aggiornamento del proiettile,
senza inventare Regioni vietate per attivarlo. Le restrizioni native esistenti
vanno risolte insieme alle nuove regole e con provenienza visibile.

Servono quindi query aggiuntive rispetto al solo `probeMove`:

```text
resolveSkillCollisionProfile(skillId, castSnapshot)
probeProjectile(castSnapshot, from, to) -> primo impatto valido e regola applicata
probeTargeting(castSnapshot, target) -> selezionabilità e ostacoli rilevanti
probeAreaEffect(castSnapshot, impactPoint, targets) -> propagazione consentita
```

Si verifica il segmento e l'ingombro del colpo, evitando di attraversare una
parete sottile fra due aggiornamenti. L'ordine dei contatti è geometrico:
un bersaglio dietro un muro non viene colpito prima di risolvere il muro.
Raggio del proiettile, raggio dell'effetto e hitbox del bersaglio restano
tre misure distinte. Le azioni e i callback d'impatto scattano una sola volta.

Nel workspace, selezionare un'abilità dovrebbe mostrare quali forme la
fermano e perché. Casi di accettazione: Yato si ferma alla fossa mentre il
colpo raggiunge un nemico oltre; il muro successivo arresta il colpo ordinario;
la sola abilità autorizzata supera quel muro; un colpo perforante rispetta
separatamente budget bersagli e ostacoli; gli effetti istantanei, ad area e
di spostamento applicano le proprie regole. Questa è parte del contratto
iniziale del bridge anche se l'authoring completo delle abilità arriva dopo.

## Migliorare l'attraversamento di Yato

L'effetto percepito dipende da quattro elementi coordinati:

| Elemento | Intervento |
|---|---|
| Ingombro del mondo | Impronte locali più aderenti a tronchi, tavoli, rocce, porte |
| Impronta di Yato | Profilo stabile vicino ai piedi, con misura e anchor espliciti |
| Risposta al contatto | Scorrimento, trattamento della tangenza e degli angoli |
| Ricerca del percorso | Percorso valido per quel corpo e controllato lungo i segmenti |

### Misura del varco e tangenza

La SAT del gioco è stata interrogata con un corpo centrato fra due muri
rettangolari paralleli, senza griglia, input o grafica. Risultati:

| Varco | Yato r10, diametro 20 | Candidato r12, diametro 24 |
|---|---|---|
| 18 px | Bloccato | Bloccato |
| 20 px | Bloccato | Bloccato |
| 22 px | Libero | Bloccato |
| 24 px | Libero | Bloccato |
| 26 px | Libero | Libero |
| 28 px | Libero | Libero |

La tangenza conta come collisione in questa sonda: un varco esattamente pari
al diametro non è sufficiente con la politica corrente. Questi sono controlli
di posizione centrata, non attraversamenti completi. Un margine di progetto
deve essere scelto dopo prove di input e percorso, senza trasformare 22 o 26
px in soglie universali. Aumentare il raggio può rendere meno agevoli i passaggi.

L'editor dovrebbe mostrare **«passaggio verificato con Yato»** solo dopo
aver sondato posizione, entrata e uscita con il profilo selezionato. La
hitbox di ricezione danni 36×42 rimane un canale separato.

### Scorrimento e correzione degli angoli

Grid Free oggi tenta lo scorrimento solo dopo un fallimento diagonale,
provando prima X e poi Y. Un input puramente orizzontale o verticale non
riceve quella ricerca laterale. Questo spiega il limite del solver, ma non
dimostra che ogni impuntamento attuale derivi da esso.

Possibili miglioramenti, da provare nel bridge:

- proiezione del movimento lungo la superficie di contatto, con collisioni
  nuovamente verificate dopo la proiezione;
- piccola correzione laterale per superare uno spigolo quando c'è un varco
  reale nella direzione voluta; limite configurabile, senza teletrasporto;
- politica di contatto con tolleranza numerica dichiarata, che non produca
  tremolio o permetta di attraversare pareti;
- suddivisione del movimento o controllo del segmento per non saltare un
  ostacolo sottile con velocità elevate, schivata o trasporti.

Sono opzioni del movimento, non correzioni da applicare alla PNG di Yato.
Vanno verificate con tastiera, analogico e clic, senza creare bias fisso
verso X o spostamenti non richiesti in un corridoio vicino.

### Percorso coerente con il corpo

La griglia attuale ha passo 12 px e usa un box di campionamento **8×8 px**
(`gridSize-4`), non il cerchio r10 di Yato. L'esclusione del collider del
richiedente evita l'autoblocco, ma non rende automaticamente ogni nodo
compatibile con la sua impronta. Un percorso geometricamente libero per il
campione può risultare stretto per il personaggio.

Il bridge deve validare lo spazio del centro del personaggio tenendo conto
del suo corpo, con margini di contatto, e verificare ogni collegamento fra
nodi. Due approcci da confrontare sono griglie/cache per profilo di ingombro
oppure validazione puntuale del corpo durante l'espansione. Entrambi devono
usare la stessa geometria locale del solver di movimento.

Un varco può inoltre non essere campionato dalla griglia per la sua posizione,
anche se fisicamente attraversabile. Prima di ridurre globalmente la griglia
si possono provare raffinamento locale e collegamenti continui controllati
vicino ai passaggi. La mappa più grande attuale, Map091, ha 31.800 celle:
passo 12 produce 508.800 celle di ricerca; passo 6 ne produrrebbe 2.035.200.
Sono dimensionamenti aritmetici, non misure dei tempi. Il budget e le cache
vanno verificati su mappe reali.

## Dati, cambi del Map Design e runtime

Formato concettuale, non schema già implementato:

```text
data/fusion/collisions/maps/Map029.json
  schemaVersion
  mapId
  coordinateSpace = mapPixels
  authoringReference = dimensioni, tileSize, tileset e revisioni all'editing
  tilesetBindings[] = profili e regole locali selezionati per ID tileset
  terrainReplacements[] = celle/sorgenti sostituite + geometrie nuove
  mapShapes[] = ostacoli aggiuntivi nello spazio della mappa
  eventAssignments[] = profili esplicitamente assegnati agli eventi
```

Le regole devono indicare canale, target e fonte. Una precedenza comprensibile
per il terreno è: eccezione di posizione, regola tile della mappa, profilo
condiviso, base nativa. Le forme aggiuntive si combinano dopo quella scelta;
gli eventi dinamici conservano i propri controlli e non sono una precedenza
da ignorare con una semplice apertura del terreno.

L'ID tileset nella reference documenta lo stato di authoring; non sostituisce
l'associazione nativa della mappa e non blocca un cambio tileset legittimo.
Le revisioni aiutano a segnalare regole obsolete, senza dipendere dall'hash
integrale della mappa a ogni avvio della partita.

| Modifica successiva | Comportamento proposto |
|---|---|
| Cambio zoom/DPI/camera | Nessun cambiamento ai pixel logici delle forme |
| Sostituzione di un tile in una cella | Regola tile si aggiorna; eccezione con riferimento alla vecchia grafica viene segnalata |
| Cambio tileset attivo | Ricalcolo delle associazioni del nuovo tileset e delle cache |
| Sostituzione di una PNG nello stesso slot | Verifica visiva/diagnostica; non cancellazione automatica delle collisioni |
| Aggiunta/rimozione di righe o colonne | Segnalazione e anteprima di riallineamento; niente spostamento silenzioso delle forme |
| Copia della mappa | Copia esplicita del file collisioni con nuovo mapId e verifica dei riferimenti evento |
| Cambio pagina o switch | Rivalutazione dei soli oggetti e delle condizioni interessate |

Le prime condizioni locali possono usare switch/variabili/pagine già risolti
dal runtime, con operatori dichiarativi. Non servono script arbitrari
nell'editor per aprire o chiudere una barriera.

L'adattatore deve integrare il risultato nel terreno Grid Free, nella griglia
dei percorsi e nelle query native che i mover ancora utilizzano. Modificare
solo `isPassable` riprodurrebbe il problema già misurato con MapEnhancer.
Per i canali proiettili e vista si mantiene una scelta distinta e si
aggiungono gli adattatori relativi. I dati vanno caricati prima del setup
della mappa o con una barriera di disponibilità esplicita: nessun fotogramma
iniziale con collisioni ancora assenti.

La cache deve includere mappa, tileset attivo, revisione geometria, condizioni
e, dove serve, profilo del richiedente. Le modifiche locali possono invalidare
solo i blocchi di spazio interessati. I file per mappa passano dalle protezioni
di scrittura e concorrenza Studio già descritte nell'analisi principale.

## Prima tranche utile

Stato implementato in Studio: ispezione delle origini e authoring in bozza
con rettangoli, cerchi, pennello pixel, canali indipendenti, aggiunta/sostituzione/
ripristino del terreno, varianti per mappa/tileset, cronologia e salvataggio
atomico dedicato. ZDP_FusionCollisions collega ora i dati pubblicati a
movimento, percorso, proiettili e visione; le verifiche native usano Map022.
Dettagli e limiti in [Workspace Collisioni](CollisionWorkspace.md).

Per rispondere direttamente al bisogno di Map Design, il terreno locale va
anticipato rispetto all'authoring completo di tutti i nemici:

1. Bridge di lettura e risoluzione delle sorgenti, profilo esplicito di Yato.
2. Documento per mappa, tileset attivo collegato automaticamente, pennello
   **aggiungi / sostituisci / ripristina** e forme rettangolari/circolari.
3. Percorso e movimento sullo stesso risultato, con prova guidata del varco
   usando Yato e confronto NW.js delle modifiche ancora in memoria.
4. Regole «questo tile in questa mappa» e successiva promozione a profilo
   condiviso; gestione degli autotile e dei cambi tileset.
5. Miglioramenti di scorrimento/angoli scelti in base alle prove, poi forme
   avanzate e importazione di maschere se utili al flusso reale.

**Map022 «DevArea Collision»** è un buon laboratorio iniziale: 25×25, tileset
13, nessun evento nelle sorgenti correnti. Una copia temporanea in memoria
può contenere tavolo con base ridotta, tronco, porta, strettoia, spigolo e
parete sottile. Map024 e Map029 verificano poi che le nuove aperture non
rompano puzzle e ponti reali; Map056 verifica la ripetizione verticale.

Accettazione: una collisione modificata su Map029 non cambia Map024 pur
condividendo il tileset; un'apertura locale non elimina una porta evento
chiusa; il clic e il movimento manuale attraversano lo stesso varco con lo
stesso profilo; riaprendo la mappa o cambiando tileset il risultato resta
deterministico. Le prove native nuove sono nella fixture dell'audit e nel
[JSON delle evidenze](FusionCollisionsAudit.json).
