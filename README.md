# ZIAP Studio

ZIAP Studio è un editor desktop Windows per i progetti Zenkaiverse. La tranche
`0.3A — Story Reader` ha aggiunto `Story & Events`; `0.3B — Story Authoring`
ha aggiunto l'editing controllato dei soli leaf string già esistenti nel locale
master. `0.3C — Story Composer` aggiunge soltanto Dialogue/Narration append-only,
con una patch mirata e verificata dei command RPG Maker. `0.3C.1 — Story
Navigator UX` rende navigabili le sorgenti Story senza introdurre nuove mutazioni.
`0.3D — Semantic Event Reader` estende la lettura semantica, senza trasformare
Studio in un editor tecnico di eventi RPG Maker.

## Funzionalità attuali

- `Database → Sintocasse e premi` e `Oggetti → Tabella Sintocassa`: editor a tabella del master `data/FHD_DropTables.json`, premi con icone, quantità variabili, tabelle collegate, pesi e probabilità effettive senza estrazioni vuote; salvataggio protetto, cronologia e Pre-Flight (vedi [Sintocasse e premi](docs/DropTables.md)).

- `Database → Convertitore Prismatico`: editor condiviso con il gioco per `data/FHD_PrismaticConverter.json`, con ricette, categorie, gruppi materiali, condizioni di sblocco, quantità, risultati e testi IT/EN; cronologia, salvataggio protetto e diagnostica Pre-Flight (vedi [Convertitore Prismatico](docs/PrismaticConverter.md)).

- folder picker nativo Windows;
- risoluzione metadata con precedenza `.ziap → engine → package → cartella`;
- lettura di `data/System.json` e rilevamento automatico di RPG Maker MZ/MV;
- stati distinti `DETECTED` e `ZIAP PROJECT`;
- dialog di inizializzazione precompilato con generazione automatica dell'ID;
- creazione atomica di `.ziap/project.json`, senza sovrascrivere identità esistenti;
- provider RPG Maker MZ con Database, World, System, Assets e mappe nominate;
- registry delle Project Integrations separato dal provider RPG Maker;
- rilevamento di `ZDP_FusionAudio` attivo esclusivamente tramite `js/plugins.js`;
- documento Fusion Audio con ricerca, inspector, sorgenti file/System Sound,
  varianti, volume, pitch, pan, cooldown e anti-ripetizione;
- preview diretta degli asset audio supportati da Windows e apertura della cartella SE;
- capability `Fusion Boss Battle` rilevata dai plugin Combat, Encounter e Arena attivi;
- integrazione read-only `World & Navigation` per dipendenze tra `Tilesets.json`, `MapInfos.json`, `MapXXX.json` e `img/tilesets`;
- `Story & Events` sotto `World`, con navigazione Map → Event → Page e Common Events;
- Story Navigator 0.3C.1: tree reale di `MapInfos.json` (parentId/order/expanded),
  navigator Event/Page separato dalla mappa, modalità Common Events, ricerca globale
  in-memory con filtri e jump esatto al command range del blocco;
- stato di selezione Story semantico e ripristinabile dopo reload (mappa, evento,
  page, block, map/event expansion), senza scrivere metadata UI in `MapInfos.json`;
- timeline semantica read-only per dialoghi, scelte, commenti, script, plugin command, movement route, audio, animazioni/balloon, wait, logica, transfer e control-flow;
- resolver read-only per nomi di mappe, switch, variabili, database e animazioni,
  caricato una volta per workspace; indent RPG Maker visibile nella timeline e
  fallback raw conservativo per forme ignote o malformate;
- Story Authoring 0.3B per le reference Fusion già risolte nel master `it`: working
  snapshot locale, ChangeSet, dirty state, undo/redo, discard e save esplicito verso
  lo staging ZIAP;
- lock collaborativo acquisito solo entrando in editing, heartbeat ogni minuto,
  optimistic concurrency su versione/current, staging checksum e valore originario;
- mirror locale scritto soltanto dopo l'esito remoto, con replace atomico, controllo
  di modifiche esterne, invalidazione della cache Localization e retry esplicito per
  `LOCAL OUT OF SYNC`;
- Story Composer 0.3C: `+ Dialogue after` e `+ Narration after` costruiscono un
  `StoryCompositionPlan` validato e mostrano il preview Localization/RPG Maker prima
  di qualsiasi mutazione;
- nuovo MDV esclusivamente append-only su `dialogue/mdv.json`: l'indice è assegnato
  dal server, l'operation idempotente è persistita e i riferimenti esistenti non sono
  mai rinumerati, rimossi, compattati o riutilizzati;
- inserimento atomico e concorrente-safe di `101` + `401` nella page di `MapXXX.json`
  o in `CommonEvents.json`, sempre prima dell'unico terminal code `0`;
- recovery journal fuori dal repository in `%LOCALAPPDATA%\Zenkaiverse\ZIAP Studio`:
  dopo un append remoto già riuscito consente di completare/rebase l'inserimento locale
  o di dismissarlo senza cancellare la entry Localization;
- `Remove from event` rimuove soltanto il command range del dialogo/narrazione: non
  elimina mai Localization e può lasciare una entry intenzionalmente non usata;
- raggruppamento conservativo dei command stream MZ (`101/401`, `108/408`, `355/655`, `357/657`, `205/505`), con range e parametri raw sempre consultabili;
- fallback `Raw command` per i codici non ancora interpretati, senza perdita dei parametri sorgente;
- risoluzione localizzazione nel testo intero, inclusi token embedded accanto agli escape code RPG Maker;
- registry di namespace Fusion estensibile: oltre a `locales/{locale}/{namespace}.json`, `mdv` risolve `locales/{locale}/dialogue/mdv.json`;
- `Database → Tilesets`: editor con proprietà native MZ (passaggio, quattro direzioni, scala, cespuglio,
  contatore, danni ed etichetta terreno) e collisioni Pixel-Free condivise, gruppi e varianti autotile,
  cronologie distinte, salvataggio protetto e bridge 1.2.0; accessibile anche dal Tileset Manager
  (vedi [Workspace Tilesets](docs/TilesetWorkspace.md));
- Tileset Manager con slot A1–E, mappe utilizzatrici e stato d'uso effettivo;
- Asset Usage con relazione inversa PNG → tileset → mappe, preview, dimensione e SHA-256;
- Asset Auditor / Pre-Flight per sheet mancanti, orfani, duplicati byte-per-byte e tileset mancanti dalle mappe;
- Region Registry read-only: scansione del layer Region delle `MapXXX.json`, conteggio per mappa/cella e metadata opzionali in `.ziap/world/regions.json`;
- diagnostica Region nel Pre-Flight per registry non valido, ID fuori intervallo, layer dati incompleti e Region usate senza metadata;
- Map Inspector con Tilemap MZ reale, selezione della mappa e overlay di griglia, Region e passabilità RPG Maker;
- `World → Mappe → Disegno`: editor in stile MZ con palette di tutti i tileset, selezione di gruppi, matita/gomma, rettangoli, ellissi, riempimento, contagocce, quattro livelli, zoom/pan, raccordi autotile, annulla/ripeti, bozze e pubblicazione con `ZDP_FusionMaps` (vedi [Disegno delle mappe](docs/MapDrawingWorkspace.md));
- `World → Mappe → Illuminazione`: editor live di Community Lighting con plugin e parametri originali,
  tag e comandi sorgente, ambiente, scenari di stato, annulla/ripeti, salvataggio conservativo e confronto
  con il runtime completo del gioco (vedi [Illuminazione delle mappe](docs/LightingWorkspace.md));
- `World → Mappe → Collisioni`: editor organizzato come Disegno, con strumenti in alto, profili per le nuove
  forme e mappe a sinistra, viste Movimento/Proiettili/Visione e proprietà contestuali a destra;
  tilemap MZ, zoom fino al pixel, sorgenti tecniche raccolte in Diagnostica, scenario delle pagine evento e importazione
  delle forme dal runtime Alpha ABS; disegno a pixel di bozze locali per mappa/tileset con canali,
  annulla/ripeti, salvataggio protetto e applicazione nel gioco tramite ZDP_FusionCollisions,
  con movimento, pathfinding e proiettili verificati su Map022 (vedi [Workspace Collisioni](docs/CollisionWorkspace.md));
- workspace Boss Battle con inventario di `FusionCombat`, `FusionEncounters`, `FusionArenas` e `FusionPuzzles`;
- interfaccia Boss Battle a percorso (`Panoramica`, `Boss`, `Sequenze`, `Arena`, `Controlli`, `Avanzate`)
  con testi in linguaggio semplice, tempi in secondi e i dettagli tecnici raccolti in `Avanzate`
  (vedi «Interfaccia del workspace»);
- browser degli encounter con selezione sincronizzata di fase e sequenza;
- grafo interattivo delle fasi con transizioni e condizioni;
- timeline visuale di azioni, attese, sincronizzazioni, sequenze annidate e loop;
- stima dei frame minimi che distingue i tempi esatti da quelli successivi a condizioni dinamiche;
- Arena Preview con il Tilemap reale di RPG Maker MZ, selezione arena/mappa e asset del progetto;
- navigazione interattiva dell'arena con pan, zoom, griglia, regioni, anchor e ruoli;
- AttackGeometry collegata alla timeline con layer separati per telegraph, hitbox e traiettorie;
- probe interattivo per ispezionare gli attacchi il cui bersaglio viene acquisito soltanto a runtime;
- scheduler a 60 FPS per warning, partenze ripetute, collider mobili e raffiche multi-target;
- import dei trace reali del playtest con confronto temporale e geometrico Previsto/Runtime;
- overlay runtime di movimento boss/player, telegraph, collider, proiettili e impatti;
- Arena Preview separabile in una finestra ridimensionabile sincronizzata con il documento;
- validazione incrociata di boss, enemy, scaling profile, encounter, fasi, arene, puzzle e completion profile;
- verifica delle mappe e delle quantità di `<FusionAnchor:...>` richieste dalle arene;
- diagnostica Boss Battle integrata nel Pre-Flight con navigazione al workspace;
- salvataggio atomico di `data/fusion/audio.json` con protezione dalle modifiche esterne;
- diagnostica Fusion Audio nel Pre-Flight per schema, valori, slot e asset mancanti;
- albero minimale `Assets → Audio` con cartelle BGM/BGS/ME/SE e relativi file;
- provider generico con vista Files limitata e protetta da directory troppo grandi;
- descriptor indipendenti dalla UI per le risorse (`rpgmaker://database/...`);
- identità stabile della risorsa separata dal nome localizzato mostrato nella UI;
- Document Resolver e provider dedicato ai database RPG Maker;
- tab documenti con Project Overview sempre disponibile;
- rail Progetti collassabile automaticamente quando si apre un workspace;
- Project Explorer e coppia database/Inspector ridimensionabili;
- Project Overview responsive, con disposizione a due colonne sulle finestre ampie;
- CommandBar documento separata dalla navigazione delle tab;
- sezioni Inspector espandibili per ridurre lo scroll durante l'editing;
- dialog Localization larga e form di inizializzazione più leggibile;
- ripristino di posizione, dimensione, stato finestra e larghezze dei pannelli;
- documento `Remote Localization` con ricerca, filtro, tabella completa e azioni per file;
- riepilogo Localization compatto nella Overview con contatori e problemi recenti;
- CommandBar contestuale per Overview, Localization e database;
- indicatore accent nel rail per Overview e Remote Localization;
- nomenclatura remota esplicita: Allineato, Differente, Solo locale e Solo remoto;
- filtri per categoria nella surface di confronto JSON;
- definizioni dichiarative di colonne, campi e sezioni degli inspector;
- `Arsenale abilità` read-only sotto `Database`, subito dopo `Abilità`: inventario di Skills.json
  diviso in Yato · Hex, Yato · Classe, Armi fisiche, Nemici e Albero abilità, con classe e slot,
  statistiche RPG Maker MZ, parametri Fusion (FHD_SkillData, FHD_ClassData, SRD_TPUpgrade, Alpha ABS,
  DoT/Spirito FusionCombat), stati collegati con DoT effettivo, controlli di completezza e diagnostica;
- editor dell'Arsenale abilità (tab `Modifica`): campi RPG Maker, danno, classe Fusion, presentazione,
  costo Hex, blocco `<ABS>` e DoT/Spirito, sulla stessa `DocumentEditSession` delle tabelle database
  (salva, annulla/ripeti, protezione con RPG Maker aperto); la nota è patchata riga per riga e i notetag
  vuoti vengono rimossi, lasciando invariato il resto di Skills.json;
- ogni notetag e chiave `<ABS>` resta modificabile: quelli fuori catalogo compaiono in `Altri notetag`,
  i flag senza valore come interruttori, e `Aggiungi notetag` crea nuovi tag o chiavi ABS; il marchio
  Spirito segue `<FHD_SPIRIT_DATA>` e i tag FHD_SPIRIT_* dello stato, con avviso sui tag precedenti;
- editor dichiarativo per Armi; Attori e fallback generico restano read-only;
- `Database → Nemici` è un workspace completo: scheda RPG Maker, voce FusionCombat, prefab e
  ricompense condivise in una sola pagina, con creazione guidata (vedi «Nemici»);
- quick-create `+ Nuova arma` che raccoglie identità, classificazione, riferimenti RPG Maker e progressione, quindi apre il Weapon Editor;
- schema autorevole per spada, stocco, pugnale, doppia lama, ascia e arma da fuoco;
- Weapon Editor a schede (`Panoramica`, `Combattimento`, profilo famiglia, `Progressione`, `Perk`, `Recupero`, `Avanzate`);
- picker semantici e ricercabili per tipo arma, elemento e abilità d'attacco, con ID tecnico secondario;
- origine visibile dei valori ABS: ereditati dalla skill oppure sovrascritti esplicitamente dall'arma;
- editor semantico per `perk`, `itemRare`, `lvReq`, `maxLevel` e `fhd:no_itemicon`;
- picker perk posizionali per colonna I/II/III, alimentati da `ZDP_WeaponPerks.js`;
- collezione modificabile dei parametri `cp[n]`, con `cp[1]` risolto come Maestria Hex;
- picker lore da `locales/it/books.json`, con ID, chiavi canoniche e alias legacy preservati;
- mini-editor del `Disassemble Pool` con risorsa raw, nome localizzato, quantità e probabilità;
- sorgente note sempre disponibile in sola lettura con contatori riconosciuti/non gestiti;
- parser generico dei notetag con AST e span originali, riutilizzabile sugli altri database;
- patch interne alle note che non eliminano testo, blocchi o notetag sconosciuti;
- validazioni pre-save per colonne perk, rarità, livelli, parametri, lore e disassemblaggio;
- `NumberBox` per prezzo, Icon ID e parametri delle armi;
- `ComboBox` semantiche per tipo, slot e animazione, salvando sempre l'ID raw;
- Nome e Descrizione delle armi modificabili direttamente; i valori raw di localizzazione restano preservati finché non vengono intenzionalmente sostituiti;
- risoluzione di riferimenti database (`Classe`, `Animazione`) e System enum;
- modello separato `RawValue / ResolvedValue / DisplayValue`;
- `Kind`, `Target` e stato `Resolved / MissingTarget` per i valori risolti;
- navigazione dai riferimenti database al documento e record di destinazione;
- `LocalizationService` con provider specifico per `locales/{locale}/{namespace}.json`;
- risoluzione dei path Fusion `{db[...]}` e `{main[...]}` in italiano;
- metadati di origine delle localizzazioni: namespace, path, locale e file sorgente;
- indicatore `Gestito da ZIAP Console` e comando `Apri in Console` nell'inspector;
- deep link generici Console con progetto, area, lingua, file e focus;
- apertura nel browser predefinito, senza token o credenziali negli URL;
- login myZenkai nel browser con OAuth Authorization Code, PKCE, MFA e consenso;
- callback loopback contenente soltanto un authorization code monouso;
- scambio del codice in un access token OAuth, poi bridge Firebase Bearer per un custom token monouso;
- primo scambio Firebase soltanto in memoria, per completare `resolveLoginFlowState`, legal state e sessione ZIAP server-side;
- secondo scambio del token della sessione ZIAP tramite Firebase Authentication REST in ID token e refresh token finali;
- refresh automatico degli ID token e refresh token protetto da Credential Manager;
- Account panel con stato connesso, nickname e disconnessione locale;
- `Impostazioni → Aggiornamenti` con controllo manuale o automatico, download opzionale,
  canali, versioni precedenti, release ignorate e cartella dei download personalizzabile;
- Bearer Firebase prioritario per le ZIAP API, senza sessioni anonime;
- manifest Localization remoto ottenuto tramite una ZIAP API read-only;
- confronto locale/remoto per locale, percorso, versione e checksum;
- stati `Allineato`, `Differente`, `Solo locale` e `Solo remoto`;
- compatibilità con i checksum FNV-1a legacy della Console e SHA-256;
- verifica automatica all'apertura del progetto e refresh manuale dalla Overview;
- download autenticato della sola versione `current` richiesta, senza signed URL;
- diff JSON per chiave con stati `Modificato`, `Solo locale` e `Solo remoto`;
- confronto remoto interamente in memoria, senza scritture nel workspace;
- comandi espliciti `Scarica` e `Aggiorna dal pubblicato` con conferma e diff;
- nuova verifica di versione, checksum, JSON e modifiche locali prima della scrittura;
- nessun download o sovrascrittura automatica dei file locali;
- diagnostica non bloccante per riferimenti e localizzazioni mancanti;
- risoluzione dei riferimenti asset in percorsi fisici sicuri dentro il progetto;
- anteprime ritagliate per IconSet, face sheet e character sheet RPG Maker;
- anteprime complete per battler front-view e side-view;
- diagnostica non bloccante per asset mancanti, invalidi o non visualizzabili;
- `DocumentEditSession` con snapshot originale e working state basato su `JsonNode`;
- dirty state, command stack undo/redo e ChangeSet semantico per proprietà;
- snapshot della sorgente con hash, dimensione e data dell'ultima modifica;
- validazione pre-save: gli errori bloccano, gli avvisi restano non bloccanti;
- rilevamento delle modifiche esterne prima di ogni scrittura;
- writer JSON atomico con file `.ziap-tmp`, flush e verifica prima della sostituzione;
- patch testuali conservative: soltanto i token intenzionalmente modificati cambiano;
- infrastruttura Save, Save All e prompt per documenti sporchi in chiusura;
- normalizzazione visuale dei campi testo, mantenendo le note intenzionalmente raw;
- ricerca per ID e nome nei database aperti;
- visualizzazione di nome, package, versione, tipo, publisher e percorso;
- apertura della cartella in Esplora file;
- recent projects persistiti in `%LOCALAPPDATA%\Zenkaiverse\ZIAP Studio`.
- motore Pre-Flight generico con provider e regole separati dalla UI;
- profilo iniziale Weapons per rarità, perk, livelli, parametri custom, lore e disassemblaggio;
- analisi automatica all'apertura del progetto e dopo ogni salvataggio, oltre al comando manuale;
- pagina Pre-Flight con ricerca, filtri per severità, ignorati ed eccezioni obsolete;
- navigazione diretta dal problema al record arma con apertura della sezione `Avanzate`;
- contatori nella Overview, marker nella lista Armi e diagnostica contestuale nell'Inspector;
- suppression identificate da regola, database e record, salvate solo nel metadata `.ziap`;
- ripristino delle eccezioni e pulizia manuale delle sole suppression obsolete.

## Architettura

```text
src/
├── ZiapStudio.Core/       progetti, documenti, editing, ChangeSet e AST notetag
├── ZiapStudio.Services/   resolver, asset, salvataggio e integrazioni
│   ├── Integrations/     registry plugin e provider delle capability di progetto
│   ├── Fusion/Audio/     catalogo, risoluzione asset e salvataggio FusionAudio
│   ├── Fusion/Bosses/    workspace e validazione dei contratti Boss Battle
│   ├── Fusion/Story/     parser, composition plan, command writer e recovery Story
│   ├── Fusion/Weapons/   cataloghi, semantica e patch dei notetag arma
│   ├── Authentication/  OAuth browser, Firebase token e sessione
│   └── Integration/
│       ├── Console/       target, deep-link builder e servizio di apertura
│       └── Remote/        manifest, diff semantico e sync pubblicato atomico
└── ZiapStudio/            WinUI 3 e integrazioni specifiche Windows
    └── Platform/Windows/  picker, shell e Windows Credential Manager
```

La logica di progetto è C# normale e non dipende da WinUI. L'applicazione è
intenzionalmente Windows-first; non contiene implementazioni preventive per altri
sistemi operativi.

Gli altri database continuano a essere consultabili senza possibilità di modifica.
Il metadata `.ziap/project.json` è pensato per essere versionato insieme al
repository; preferenze personali e recenti restano in `%LOCALAPPDATA%`.

### Region Registry

`World & Navigation` legge opzionalmente `.ziap/world/regions.json`. Il file
aggiunge semantica a un normale Region ID RPG Maker, senza modificare le mappe:

```json
{
  "232": {
    "name": "Encounter Spawn",
    "category": "Combat",
    "owner": "FusionEncounter",
    "reserved": true
  },
  "254": {
    "name": "Hard Block",
    "category": "Traversal",
    "owner": "Movement",
    "reserved": true
  }
}
```

Il workspace resta read-only: il registry è opzionale e può essere mantenuto nel
repository; le Region in uso ma prive di metadata compaiono come avvisi nel
Pre-Flight.

### Map Inspector

La tab `Maps` di `World & Navigation` riusa il renderer Tilemap isolato già usato
dall'Arena Preview. Selezionando una `MapXXX.json`, Studio legge i layer, il tileset,
i relativi flag e le immagini dal progetto, quindi mostra la stessa composizione MZ
senza eseguire plugin o modificare file.

La toolbar della preview permette di attivare griglia, Region e passabilità. Le
Region corrispondono al layer `z = 5`; la passabilità evidenzia in rosso i lati
bloccati calcolati come `Game_Map.checkPassage` sui layer tile `z = 3…0` e sui flag
del tileset. Non include intenzionalmente eventi, plugin, collisioni Alpha/PKD o
altre regole runtime: questi saranno overlay separati.

### Story & Events — 0.3A

`Story & Events` è disponibile nell'area `World` di un progetto RPG Maker con
`MapInfos.json` o `CommonEvents.json`. Legge soltanto `MapInfos.json`, le
`MapXXX.json` elencate e `CommonEvents.json`; non salva né riserializza i file del
gioco. La colonna delle sorgenti porta da Map a Event e Page, mentre il centro mostra
una timeline compatta e l'inspector conserva comandi, parametri e chiavi raw.

Per esempio `{mdv[0].DestinyOfBirth[0].newPrologoStory[0].text}` viene mostrato come
testo narrativo e mantiene la chiave e l'origine `dialogue/mdv.json` come dettaglio
tecnico. Lo stesso vale per testi compositi, ad esempio
`\i[1668] {mdv[...].choices[0]}`: l'escape code resta letterale e il token viene
risolto. Chiavi mancanti restano visibili in forma raw e non impediscono il caricamento.

La ricerca in memoria trova nomi di mappe/eventi, speaker, testo risolto e chiavi raw.
I command code che 0.3A non interpreta diventano `Raw command` con `code`, `indent` e
parametri invariati. Editing, drag & drop, nuove entry MDV, modifiche degli eventi e
reference graph globale restano esplicitamente fuori dallo scope della tranche.

### Story Authoring — 0.3B

Per una reference esistente come
`{mdv[0].DestinyOfBirth[0].newPrologoStory[8].text}`, l'inspector permette di
scegliere **Edit master text**. Studio richiede un Firebase ID token myZenkai e un
soft lock server-side; quindi lavora su una copia locale del JSON remoto. `Undo`,
`Redo` e `Discard` agiscono soltanto su tale copia. **Save to ZIAP Staging** invia
patch semantiche a path tipizzati (property/index), non un upload JSON arbitrario.

Il backend verifica autorizzazione, master locale, lock, `currentVersionId`, checksum
dello staging, valore atteso, path esistente e target stringa. Al successo restituisce
il JSON staging canonico: Studio lo scrive atomically in
`locales/it/dialogue/mdv.json`, invalida il cache e aggiorna la timeline. Se il remoto
è stato salvato ma il mirror non può essere sostituito, lo stato resta chiaramente
`LOCAL OUT OF SYNC` e **Retry sync** non ripete la patch remota.

I valori embedded, ad esempio `\i[1668] {mdv[...].choices[0]}`, hanno un campo per il
solo leaf localizzato: l'escape code e il raw command restano invariati. Un testo
letterale nell'evento e ogni operation su `MapXXX.json`/`CommonEvents.json`, array,
chiavi o struttura restano read-only fino alle tranche successive. `CONFLICT` non
applica alcun last-write-wins: conserva la bozza locale e richiede di ricaricare o
riconciliare la base.

### Story Composer — 0.3C

Se un `DialogueBlock` localizzato espone un path strutturato master, **+ Dialogue
after** e **+ Narration after** non modificano direttamente JSON: costruiscono un
`StoryCompositionPlan` immutabile con source snapshot, command range/indent,
destination branch, presentation e `operationId`. Il preview distingue l'indice
previsto dall'indice autorevole: quest'ultimo arriva soltanto dall'append server-side.

L'append è limitato a `dialogue/mdv.json` e alle sole shape `{ name, text }` oppure
`{ text }`. Il backend verifica Firebase auth, membership al progetto, master locale,
allowlist file, lock, versione/checksum, lunghezza attesa dell'array, path tipizzato e
shape esatta. L'entry viene aggiunta solo con `push` alla fine dell'array. La receipt
persistente, indicizzata da `operationId`, restituisce sempre lo stesso path a un retry
e rifiuta lo stesso ID con payload diverso.

Dopo receipt remota, Studio aggiorna il mirror locale atomico e invalida la cache;
solo dopo genera `101` e `401` (`.name` + `.text` per un dialogo; soltanto `.text` per
una narrazione) e inserisce il pair dopo l'intero range anchor. Il writer rilegge hash,
target, anchor, terminal code `0` e indent prima di scrivere. Un file modificato da RPG
Maker produce `SOURCE CONFLICT`, non una posizione indovinata.

Il recovery journal conserva il path remoto, l'intento command e gli snapshot locali.
Se una risposta va persa, il retry ripete l'append con lo stesso `operationId`; se la
Map cambia, l'utente seleziona un nuovo anchor e riusa la stessa entry remota. **Dismiss
recovery** lascia l'entry come orphan recuperabile in futuro. **Remove from event**
rimuove solo `101/401`: non esiste alcuna azione di delete/compact/reorder MDV in 0.3C.

### Story Navigator UX — 0.3C.1

Il pannello `Sorgenti narrative` non appiattisce più Map, Event e Page in una sola
lista. Lo Studio conserva `parentId`, `order` e `expanded` di `MapInfos.json`, crea
un albero mappe sicuro (parent mancanti, self-parent e cicli diventano root con una
diagnostica non bloccante) e mostra gli eventi soltanto dopo la selezione della
mappa. Le Page restano figlie dell'evento e aprono la timeline senza una label
`Timeline` ripetuta.

`Maps` e `Common Events` sono modalità distinte. I Common Events espongono ID,
nome, trigger, switch e blocchi; gli eventi mappa mostrano ID, coordinate e page
count; le page mostrano condizioni e blocchi. L'espansione iniziale rispetta il
metadata RPG Maker, poi resta solo stato della sessione Studio.

La ricerca usa un indice in-memory creato al caricamento del workspace, con debounce
e massimo 200 risultati visualizzati. Cerca mappe/eventi/page, speaker, testo
risolto, chiavi Localization, plugin e script; i parametri raw tecnici sono opt-in.
I filtri supportano source, tipo contenuto, stato Localization e condizioni pagina,
anche senza testo. Un risultato contiene una `StoryLocation` semantica: selezionarlo
riapre esattamente mappa, evento, page e command range corrispondente, con fallback
al blocco più vicino se quel block è stato rimosso al reload.

0.3C.1 non aggiunge API, staging, writer o capacità di authoring: authoring 0.3B,
composer/unlink/recovery 0.3C continuano a usare la stessa selection e gli stessi
guard per sessioni Localization dirty.
L'editing strutturale delle Choices, l'editor del control flow, drag & drop, stable
ID e reference graph restano fuori scope; 0.3E sarà dedicata al Reference Graph /
Story Pre-Flight.

### Semantic Event Reader — 0.3D

`Story & Events` resta un **reader semantico**, non un RPG Maker Event Editor.
Durante il caricamento costruisce cache read-only da `System.json`, `MapInfos.json`
e dai database RPG Maker necessari: gli ID diventano, quando disponibili, nomi
leggibili di mappe, switch, variabili, attori, oggetti e animazioni. Nessun file
del gioco è riserializzato dal reader.

La timeline interpreta Show Text/Choices, wait in frame con conversione indicativa
a 60 FPS, switch/variabili/self switch, transfer, BGM/BGS/ME/SE, animation/balloon,
route di movimento, conditional/else/loop e i command strutturali più comuni.
Route, script, commenti e plugin mantengono comunque range, indent, parametri e
source commands raw nell'Inspector. Un codice sconosciuto — oppure una forma
malformata di un codice noto — resta `Raw`, senza perdere nessun comando sorgente.

L'indent RPG Maker è mostrato in modo compatto nella timeline e la ricerca in-memory
indicizza i summary semantici: ad esempio può trovare il nome di uno switch, una
mappa destinazione o un BGM. Parametri raw rimangono una ricerca advanced opt-in.

Il confine di authoring è intenzionalmente stretto: **Edit master text** è disponibile
solo per Dialogue/Narration e testo localizzato delle Choices. Non aggiunge, rimuove
o riordina opzioni e non modifica branch/cancel/default. Reference che compaiono per
caso in commenti, plugin command o script possono essere risolte per la lettura, ma
non rendono quei command editabili. Wait, switch, transfer, audio, animation, route,
control flow, plugin e script restano read-only.

## Schema di creazione armi

`+ Nuova arma` crea un record completo nel primo slot vuoto predisposto da RPG Maker.
La finestra iniziale resta deliberatamente breve: identità, famiglia/sottotipo,
impugnatura, tipo arma, elemento, abilità d'attacco, rarità e livello richiesto.
Subito dopo la creazione ZIAP seleziona il record e apre il Weapon Editor contestuale.
Lo schema genera inoltre categorie Fusion, progressione, perk, pool di
disassemblaggio e valori iniziali specifici della famiglia.

Il `Weapon Editor` permette di rifinire gli stessi valori dopo la creazione.
Il profilo comune comprende `attackDamageRate`, `attackFlatDamage`,
`attackDefenseRate`, `attackInterval`, `attackRange`, `attackRadius`,
`projectileSpeed` e `projectileColliderRadius`; questi valori non vengono duplicati
automaticamente: l'editor mostra la skill d'origine e li salva sull'arma soltanto
quando viene attivato `Sovrascrivi cadenza e balistica`. Le firearm aggiungono
`magazineSize`, `reloadDuration`, `firearmAccuracy`, `firearmStability`,
`firearmHandling` e gli override di mira. Il Pre-Flight usa lo stesso parser dello
schema e impedisce il salvataggio di combinazioni incomplete o fuori intervallo.

ZIAP non inserisce o rinumera record nell'array: se non esistono slot liberi, chiede
di aumentare prima il massimo nel database RPG Maker. Le patch restano conservative
anche per l'array `traits`, quindi campi e notetag sconosciuti non vengono riserializzati.

## Requisiti

- Windows 10 2004 (build 19041) o successivo;
- .NET SDK 8;
- Windows SDK 10.0.26100;
- Visual Studio 2022 con i tool di build per applicazioni Windows, oppure `dotnet`.

## Build e test

```powershell
dotnet restore .\ZiapStudio.sln
dotnet test .\ZiapStudio.sln -p:Platform=x64
dotnet build .\src\ZiapStudio\ZiapStudio.csproj -p:Platform=x64
```

Per avviare il profilo packaged:

```powershell
dotnet run --project .\src\ZiapStudio\ZiapStudio.csproj -p:Platform=x64
```

Per raccogliere errori e crash sul PC interessato, vedere
[Diagnostica e report di crash](docs/CrashReports.md). La build diagnostica registra
eccezioni e passaggi locali senza inviare automaticamente i log.

## Integrazione con ZIAP Console

Il contratto v1 per distribuire e aggiornare l'applicazione è descritto in
[Manifest delle build di ZIAP Studio](docs/StudioUpdates.md), con la pagina
Aggiornamenti, il catalogo delle release e il generatore dei file per Storage.

La base URL predefinita è sempre `https://ziap.zenkaiverse.net`, anche nelle build Debug.
Per lavorare contro una Console locale è necessario abilitarla esplicitamente:

```powershell
$env:ZIAP_CONSOLE_BASE_URL = "http://localhost:4200"
dotnet run --project .\src\ZiapStudio\ZiapStudio.csproj -p:Platform=x64
```

Per tornare al valore di produzione nella stessa sessione PowerShell:

```powershell
Remove-Item Env:ZIAP_CONSOLE_BASE_URL
```

Studio invia soltanto coordinate di navigazione (`source`, `language`, `file`, `focus`).
Autenticazione, permessi, modifica, staging e publish restano responsabilità della Console.

## Remote Workspace Awareness

Studio interroga per impostazione predefinita le Cloud Functions europee
`getLocalizationPublishedManifest` e `getLocalizationPublishedFile`. La prima espone
soltanto metadata; la seconda restituisce esclusivamente il JSON `current` richiesto
dopo aver verificato progetto, locale, percorso e `versionId`. Nessun percorso Storage,
bucket, collection o signed URL viene esposto al client.

Normalmente il client usa il Firebase ID token della sessione myZenkai. Il token di
sviluppo resta disponibile soltanto nelle build Debug come fallback esplicito:

```powershell
$env:ZIAP_REMOTE_API_TOKEN = "<token configurato nel backend>"
dotnet run --project .\src\ZiapStudio\ZiapStudio.csproj -p:Platform=x64
```

Il token non viene salvato nel progetto né inserito negli URL. In Release non viene
letto. Per un emulatore o un endpoint alternativo:

```powershell
$env:ZIAP_REMOTE_LOCALIZATION_MANIFEST_URL = "http://127.0.0.1:5001/myzenkai-c58ee/europe-west1/getLocalizationPublishedManifest"
$env:ZIAP_REMOTE_LOCALIZATION_FILE_URL = "http://127.0.0.1:5001/myzenkai-c58ee/europe-west1/getLocalizationPublishedFile"
$env:ZIAP_LOCALIZATION_AUTHORING_GET_URL = "http://127.0.0.1:5001/myzenkai-c58ee/europe-west1/getLocalizationAuthoringFile"
$env:ZIAP_LOCALIZATION_AUTHORING_CLAIM_URL = "http://127.0.0.1:5001/myzenkai-c58ee/europe-west1/claimLocalizationLock"
$env:ZIAP_LOCALIZATION_AUTHORING_RENEW_URL = "http://127.0.0.1:5001/myzenkai-c58ee/europe-west1/renewLocalizationLock"
$env:ZIAP_LOCALIZATION_AUTHORING_RELEASE_URL = "http://127.0.0.1:5001/myzenkai-c58ee/europe-west1/releaseLocalizationLock"
$env:ZIAP_LOCALIZATION_AUTHORING_PATCH_URL = "http://127.0.0.1:5001/myzenkai-c58ee/europe-west1/patchLocalizationStaging"
$env:ZIAP_LOCALIZATION_AUTHORING_APPEND_URL = "http://127.0.0.1:5001/myzenkai-c58ee/europe-west1/appendLocalizationStagingEntry"
$env:ZIAP_OAUTH_FIREBASE_CUSTOM_TOKEN_URL = "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/oauthFirebaseCustomToken"
$env:ZIAP_LOGIN_FLOW_RESOLVE_URL = "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/resolveLoginFlowState"
$env:ZIAP_LOGIN_FLOW_CONFIRM_LEGAL_URL = "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/confirmLoginLegalState"
$env:ZIAP_LOGIN_FLOW_FINALIZE_URL = "https://europe-west1-myzenkai-c58ee.cloudfunctions.net/finalizeLoginSession"
```

Il bridge OAuth/Firebase usa sempre HTTPS: per un ambiente locale usare un endpoint
HTTPS di test o un proxy TLS verso l'emulatore. La sequenza e `authorization code`
→ `access token` OAuth → bridge Firebase Bearer → custom token Firebase temporaneo
→ sessione ZIAP server-side → custom token della sessione applicativa → sessione
Firebase finale. L'access token OAuth, entrambi i custom token e il refresh token
temporaneo non vengono salvati nel Credential Manager.

Configurazione e deploy del backend da `D:\Zenkaiverse\Firebase`:

```powershell
firebase functions:secrets:set ZIAP_STUDIO_READ_TOKEN
firebase deploy --only functions:oauthAuthorize,functions:oauthToken,functions:oauthFirebaseCustomToken,functions:resolveExternalAuthRequest,functions:getExternalConsentRequest,functions:approveExternalAuthRequest,functions:resolveLoginFlowState,functions:confirmLoginLegalState,functions:finalizeLoginSession,functions:getLocalizationPublishedManifest,functions:getLocalizationPublishedFile,functions:getLocalizationAuthoringFile,functions:claimLocalizationLock,functions:renewLocalizationLock,functions:releaseLocalizationLock,functions:patchLocalizationStaging,functions:appendLocalizationStagingEntry
```

Il backend registra `ziap_studio_desktop_v1` come client first-party con callback
loopback e PKCE obbligatorio. Nell'URL torna soltanto il codice monouso; l'access
token OAuth resta nel body della prima risposta e nel solo header Bearer del bridge.
Studio completa quindi la sessione reale `users/{uid}/sessions/{sessionId}` con le
callable del login flow e scambia il relativo `appSessionToken` per il token Firebase
finale. OAuth access token, custom token temporaneo, appSessionToken e ID token non
vengono persistiti: il Credential Manager conserva solo il refresh token finale e i
metadata dell'account. Non vengono create sessioni anonime e non è incorporato alcun
service account in Studio.

## Metadata ZIAP

Un progetto può dichiarare `.ziap/project.json`:

```json
{
  "schemaVersion": 1,
  "id": "fusion-hexella-dive",
  "name": "Fusion: Hexella Dive",
  "version": "0.8.0",
  "type": "rpgmaker-mz",
  "publisher": "Zenkaiverse"
}
```

I valori ZIAP hanno precedenza sui metadata dell'engine. `package.json` conserva
la propria identità separata: il suo campo `name` non sostituisce il nome del
progetto. I campi ancora mancanti ricevono un fallback sicuro dal filesystem.

## Project Integrations e Fusion Audio

Studio non analizza il sorgente di `ZDP_FusionAudio.js`. Legge soltanto il
registry dichiarativo `js/plugins.js`; quando trova il plugin attivo,
`FusionAudioIntegrationProvider` pubblica il documento
`fusionaudio://catalog/` nel nodo `System → Plugin`.

Il contenuto modificabile vive in `data/fusion/audio.json`. Le sorgenti
`systemSound` risolvono gli slot tramite `data/System.json`, mentre le sorgenti
`files` puntano a nomi relativi sotto `audio/se` senza estensione obbligatoria.
Il selector delle varianti indicizza ricorsivamente `audio/se/**`, riunisce le
copie `.ogg`/`.m4a` dello stesso asset e permette di cercare per nome o cartella.
Nel popup si usano `↑`/`↓` per scorrere, `Invio` per assegnare e `Spazio` per
ascoltare l'elemento evidenziato; ogni risultato espone anche il pulsante play.
Questi pulsanti riproducono l'asset grezzo. Il comando `Riproduci evento` della
toolbar usa invece il catalogo modificato in memoria e simula il runtime:
selezione varianti, anti-ripetizione, volume master/categoria/evento, pitch,
pan, cooldown e risoluzione degli slot `System.json`.
Il runtime FHD conserva un catalogo interno di fallback e applica il JSON come
override, lasciando alle chiamate `FusionAudio.register()` la precedenza finale.

## Fusion Boss Battle

Quando almeno uno dei plugin core `ZDP_FusionCombat`, `ZDP_FusionEncounter` o
`ZDP_FusionArena` è attivo, Studio pubblica `Fusion Boss Battle` sotto
`System → Plugin`. Il workspace legge i quattro database Fusion senza eseguire o
analizzare il sorgente JavaScript dei plugin e controlla i riferimenti fra i relativi
record. Per ogni arena verifica inoltre l'esistenza delle mappe dichiarate e confronta
gli anchor richiesti con i notetag presenti negli eventi della mappa.

Il workspace permette di modificare i dati del boss e i testi dello scontro, e proietta
gli encounter in un grafo interattivo delle fasi e in una timeline per sequenza. Le attese deterministiche
contribuiscono al tempo minimo; dopo `waitUntil`, chiamate a sequenze annidate o loop,
gli step successivi sono marcati con `≥` perché il frame assoluto dipende dal runtime.
Questa distinzione evita che l'editor presenti come esatto un timing che non può
conoscere staticamente.

### Interfaccia del workspace

Il workspace è organizzato come un percorso di lavoro per chi disegna lo scontro, non
come un elenco di strumenti tecnici. La testata raccoglie ciò che serve sempre: il nome
dello scontro (un clic apre l'elenco degli altri), lo stato di salute (`Tutto a posto`,
`N avvisi`, `N errori`, che porta ai Controlli), `Modifica`, `Salva` quando ci sono
modifiche e `Prova in gioco`, con le opzioni di avvio accanto. Sotto, sei sezioni
(`Ctrl+1…6`, nello stesso ordine):

- `Panoramica`: il grafo delle fasi come racconto dello scontro e, per la fase scelta,
  riassunto, obiettivo del giocatore, sequenze che il boss esegue e come finisce la fase,
  scritto a frasi («Quando il boss viene sconfitto → Vittoria»).
- `Boss`: statistiche con nomi del gioco e sigle RPG Maker, barre di vita (1–99) e
  colori, scudo, Esperienza, Rod e oggetti con probabilità. Permette di scegliere
  anche lo scudo e i nemici evocati dello scontro. In `Dettagli avanzati` si trovano
  nomi interni, note del database, tag, sfere bonus, livello e musica.
- `Sequenze`: l'elenco delle sequenze della fase, la linea del tempo in secondi e le
  azioni in ordine, con un pannello che spiega l'azione scelta. Gli *automatismi* (flow
  interni senza nome né descrizione che ripetono o sorvegliano altre sequenze) restano
  nascosti finché non si chiede di vederli.
- `Arena`: l'anteprima a tutto schermo con soli tre selettori (arena, mappa, prova
  registrata); fase e sequenza arrivano dalla barra comune, scelte una volta sola.
- `Controlli`: lo stato dello scontro, i problemi con il pulsante `Mostra` che porta
  all'elemento e l'esito dell'ultima prova in gioco in parole semplici.
- `Avanzate`: grafo di esecuzione, JSON grezzo dell'azione, confronto frame per frame con
  il runtime, file Fusion e plugin, documentazione del motore. Ogni dettaglio tecnico
  (ID, frame, parametri) sta qui o dietro un'espansione `Dettagli tecnici`.

I tempi sono mostrati in secondi di gioco (60 frame = 1 s); i frame restano nei dettagli
tecnici. Le fasi e le sequenze senza `displayName` ricevono un nome leggibile derivato
dall'ID (`darkRayFlow` → «Dark ray flow»; `victory` → «Vittoria»).

Con `Modifica` attiva, nome, riassunto, obiettivo e note di design si modificano dove si
leggono. Le modifiche entrano nella sessione mentre si scrive (si salvano con `Salva` o
`Ctrl+S`; `Annulla` e `Ripristina` funzionano come altrove). Un campo mai compilato e
lasciato vuoto non viene scritto come `""` nel file, e le modifiche pendenti vengono sempre
riscritte nella fase da cui sono state caricate, anche se nel frattempo cambia la
selezione. Dopo il salvataggio sezione, scontro, fase, sequenza e azione scelti vengono
ripristinati.

I campi della sezione `Boss` sono modificabili direttamente. Le modifiche a
`FusionEncounters.json`, `FusionCombat.json` ed `Enemies.json` condividono la
cronologia di annulla/ripeti e il comando Salva; il pallino accanto a un campo indica
una differenza rispetto al valore salvato e permette di ripristinare quel valore.
Prima della scrittura vengono controllati validazione, modifiche esterne e RPG Maker
aperto. `Enemies.json` viene aggiornato con patch dei soli valori cambiati, conservando
il formato originale. Esperienza e Rod vengono aggiornati anche in RPG Maker quando
i valori delle due sorgenti coincidono; una differenza preesistente viene segnalata.
Raggio di vista e aggressività sono informativi: contano le impostazioni del prefab.
Profilo di livello e musica restano modificabili, con un avviso che i plugin attuali
non li applicano.

Le barre sono numerate per livello: `Barra 1` è l'ultima a svuotarsi, e i livelli più
alti si consumano prima. Aumentare o ridurre il numero di barre conserva i colori
dei livelli inferiori. Il formato del gioco resta in ordine di consumo, quindi i
dati esistenti non vengono riscritti solo aprendo il documento.

`Configura le barre universali` apre il catalogo condiviso fra tutti i progetti di
Studio, salvato in `%LOCALAPPDATA%\Zenkaiverse\ZIAP Studio\boss-bars.json`. Il menu
permette di creare, rinominare, documentare e rimuovere configurazioni. Parte con
`Barra 1` (rosso `#8f1327 → #f04b55`), `Barra 2` (arancione
`#a84b0f → #ff9f35`), `Barra 3` (blu `#123e96 → #3f87f5`) e `Barra scudo`
(`#5f6972 → #c6d0d6`). Ogni livello e lo scudo hanno un selettore dal catalogo;
i campi colore e il color picker permettono sempre una configurazione manuale.
Scegliere un preset applica entrambi i colori con un solo passo di annulla. Le
modifiche al catalogo non riscrivono i boss già salvati: occorre applicare di nuovo
la configurazione desiderata. Per nuovi livelli oltre il terzo si parte dal preset
blu, poi si può scegliere qualsiasi configurazione o impostare i colori a mano.

I tipi di rilievo (`FusionBossLanguage`, `FusionBossConditionDescriber`) non dipendono dalla
UI: traducono condizioni (`any`, `all`, `not`, `bossHpBelow`, `signal`, `sequenceFailed`…)
e durate in frasi italiane e sono coperti da test. I colori e i corpi del testo vengono da
`Styles/ZiapDesign.xaml` e dai pennelli di tema WinUI, quindi tema chiaro, scuro e contrasto
elevato funzionano senza varianti; il testo più piccolo è 12 px.

In Esplora progetto gli strumenti Fusion (`Fusion Boss Battle`, `Fusion Audio`,
`Fusion Puzzle`, `World & Navigation`) compaiono in cima a `System → Plugin`, prima
dell'elenco dei file di plugin.

Una semantic layer evita che il designer debba conoscere a memoria gli ID del runtime.
Fasi e sequenze possono dichiarare facoltativamente `displayName`, `summary`,
`playerGoal` e `designerIntent`; se questi metadati mancano, Studio continua comunque
a spiegare automaticamente ogni step. Il catalogo opzionale
`data/FusionActionCatalog.json` associa agli action ID un nome leggibile, una categoria,
un'icona e un template descrittivo, mantenendo sempre visibili ID e argomenti tecnici
come informazione secondaria. La timeline evidenzia anche le dipendenze essenziali fra
step, ad esempio una posizione prodotta da `combat.captureTarget` e consumata dai cast
successivi.

L'overview compatta della timeline rappresenta le attese come segmenti, le finestre
di attacco come barre e gli step salienti con marker iconici. L'hover espone dettagli,
target, warning e ripetizioni; il click seleziona e porta in vista lo step, mentre
click-and-drag, frecce, Page Up/Down, Home ed End spostano il cursore temporale. Lo
stesso frame viene condiviso con lo scheduler di Arena Preview, anche quando la preview
si trova nella finestra separata.

La scheda `Arena Preview` ricostruisce la scena dai dati originali `MapXXX.json`,
`MapInfos.json` e `Tilesets.json`. Il rendering usa le copie di `pixi.js` e del
`Tilemap` presenti nel progetto RPG Maker, quindi autotile, livelli e flag del
tileset seguono lo stesso codice dell'engine. Il renderer gira in una WebView2
isolata e read-only: non esegue i plugin del gioco, non espone oggetti host, blocca
rete, finestre e permessi, e può leggere soltanto il runtime MZ e le immagini di
tileset/parallasse necessarie. Gli overlay dell'editor restano separati dal tilemap,
così griglia, regioni, passabilità, `<FusionAnchor>` e `<FusionRole>` possono essere
attivati e ispezionati senza alterare la scena.

La preview può essere spostata in una finestra secondaria, dove il canvas occupa
l'intera area client disponibile. Arena e mappa restano sincronizzate con il documento;
la tab mostra chiaramente che la preview è esterna e permette di richiamarla o riportarla
nel workspace. Chiudere la finestra, il documento, il progetto o Studio aggiorna e libera
la superficie collegata senza lasciare renderer WebView2 orfani.

Selezionando un'azione di attacco nella timeline, `AttackGeometry` sovrappone tre
layer indipendenti: telegraph previsto, collisione primaria del runtime e
traiettoria. Le geometrie sono ricavate dai notetag ABS delle skill e dai parametri
di `FHD_EnemyAttackTelegraph.js`; le hitbox aggiuntive sono visualizzate
separatamente. Per target acquisiti a runtime, come `captured:impact`, Studio usa un
probe spostabile con doppio clic sulla mappa e lo dichiara come tale, invece di
presentare una coordinata statica come reale.

La modalità `Simula` aggiunge uno scheduler a 60 FPS basato sul tempo minimo della
sequenza. Distingue durata visiva del telegraph, ritardo effettivo di esecuzione,
`repeat`, `repeatOnUse` e `repeatDelay`; per i proiettili mostra i collider circolari
in movimento lungo la traiettoria invece di trattare l'intero corridoio come una
hitbox. Le skill direzionali usano le stesse otto direzioni discrete dell'adapter
Alpha ABS, mentre `combat.castVolley` espande tutti i target e rispetta l'indice
degli anchor omonimi. Dopo `roleMovementComplete`, l'origine del cast viene inoltre
proiettata sulla destinazione raggiunta dal ruolo.

La barra inferiore di Arena Preview rappresenta anche la struttura della sequenza:
le attese sono segmenti neutri, le finestre di telegraph/esecuzione sono rosse e
cue, catture, cast, loop e sincronizzazioni hanno marker dedicati. Gli eventi sullo
stesso frame vengono raggruppati con un contatore; passando il puntatore si vedono
dettagli, target e frame d'impatto, mentre il clic seleziona lo step corrispondente
anche nella timeline di Studio. Lo slider, la riproduzione e i marker condividono
sempre lo stesso cursore con la finestra principale e con la preview separata.

### Runtime Trace & Fidelity

Con `ZDP_FusionRuntimeTrace` attivo, i playtest delle Fusion Arena producono file
versionati in `.ziap/runtime-traces`. Studio li filtra per encounter e sincronizza
automaticamente arena e mappa con la registrazione scelta; il pulsante di refresh importa
subito un trace appena concluso senza riaprire il documento. Per le sequenze ripetute
viene mostrata l'esecuzione più recente del file selezionato. Il selettore indica anche
il profilo di cattura `Full`, `Balanced`, `Compact` o `Custom`: i profili ridotti
mantengono integri gli eventi di combattimento e riducono soltanto campioni continui di
posizione e formattazione del JSON.

La barra inferiore separa `PREVISTO` e `RUNTIME`. La seconda corsia mostra step reali,
telegraph, esecuzioni, attivazioni dei collider e impatti; hover e click espongono e
raggiungono il frame effettivo. Le raffiche confrontano ogni cast usando il proprio
`castIndex`, quindi `repeatOnUse` e `repeatDelay` non generano falsi scostamenti. Gli
stati `Aligned`, `Drift`, `Divergent` e `Missing` sintetizzano delta di frame, centro e
raggio.

La scheda `Runtime` presenta questi stati come una review orientata ai problemi: per
impostazione predefinita elenca soltanto drift, divergenze e cast mancanti, lasciando gli
attacchi allineati dietro un filtro opzionale. Il dettaglio espone frame previsti e reali,
telegraph, collider, geometria e identificativi di cast/run. Selezionare un confronto
sincronizza lo step e il cursore temporale; i comandi contestuali aprono direttamente lo
stesso punto nella timeline o nell'Arena Preview.

In modalità temporale il layer `Runtime` sovrappone all'arena le posizioni interpolate
di boss e giocatore, le relative scie, i telegraph realmente mostrati, collider,
proiettili e target colpiti. Si tratta di dati osservati dal runtime, non di una seconda
simulazione; possono quindi essere confrontati visivamente con Telegraph, Hitbox e
Traiettoria previsti usando lo stesso scrubber.

Per l'abilità 95 (`Impatto stordente`) telegraph e collider primario coincidono:
raggio 1 tile, centro verticale a `-0.5` tile e warning di 60 frame. L'anteprima
evidenzia però anche il punto grezzo acquisito e il relativo offset, utile per
distinguere lo scarto visivo dello sprite dalla geometria effettiva. La collisione
finale può comunque dipendere dalla hurtbox del giocatore e dallo stato dinamico
del runtime. Le sequenze che attraversano condizioni dinamiche mantengono quindi
il prefisso `≥`: lo scheduler rappresenta il tempo minimo, non spaccia una stima
statica per un frame assoluto.

## Nemici

`Database → Nemici` non apre più la tabella in sola lettura: apre il workspace Nemici, che unisce
i tre pezzi di cui è fatto un nemico nel gioco.

- **Scheda di RPG Maker** (`data/Enemies.json`): nome, statistiche, tasso di colpo ed evasione,
  elemento d'attacco, abilità con priorità, parametri Alpha ABS del blocco `<ABS>` della nota.
- **Voce Fusion** (`data/FusionCombat.json`, `enemies.*`): tag, ricompense personali, profilo di
  livello, tag per missioni e statistiche, enciclopedia.
- **Prefab**: l'evento con il commento `<ABS:n>` sulla mappa di evocazione (quella dichiarata più
  spesso in `spawn.sourceMapId`, di norma Map021).

L'elenco segue i titoli che il progetto usa già in RPG Maker («--> Umbrexella (RA)») e mostra
per ogni nemico lo stato: `Solo RPG Maker`, `Fusion · non evocabile`, `Fusion · evocabile`. Si
cerca per nome, chiave, tag o numero e si filtra per stato, boss, problemi e slot liberi. Sotto
gli 820 px di larghezza elenco e scheda si alternano a tutto schermo.

La scheda dice anche ciò che i file da soli non dicono: dove il nemico è usato (eventi nelle
mappe, ondate, arene, boss), quali parametri sono sovrascritti sull'evento prefab, quali
ricompense eredita dalle regole condivise e quali dati il gioco oggi non legge (tag `<Level>` con
il plugin dei livelli disattivato, profilo di livello non ancora applicato, vecchio
`bonusOnDeadIds`). Un nemico solo RPG Maker si collega a Fusion con `Collega a Fusion`.

`Nuovo nemico` parte sempre da un nemico esistente e crea, in un solo passo di annulla, la scheda
nel primo slot libero, la voce Fusion e il prefab (copia di quello del modello, con il nuovo
`<ABS:n>` e una casella libera della mappa). Uno slot è libero solo se ha nome vuoto e nulla lo
usa: né voci Fusion, né prefab, né eventi nelle mappe.

`Ricompense condivise` modifica `rewardRules.global` e `rewardRules.tags.*`; ogni regola elenca
prima i nemici a cui si applica, perché una modifica lì cambia i drop di tutti.

### Sicurezza dei dati

- Tutto resta nella sessione multi-file finché non si salva; `Annulla` e `Ripeti` attraversano i
  tre file. Le modifiche ritrovano il loro posto dal percorso, quindi annullare e ripetere la
  creazione di un nemico non perde le modifiche fatte al suo interno.
- Al salvataggio i file vengono prima preparati e controllati tutti (validazione delle regole del
  gioco, hash invariato sul disco); se uno è cambiato fuori da Studio non si scrive nulla.
- Ordine di scrittura: mappa dei prefab, `Enemies.json`, `FusionCombat.json`. Un'interruzione
  lascia al più un prefab inutilizzato, mai una voce Fusion che punta a un prefab inesistente.
- `Enemies.json` e la mappa non vengono riscritti: cambiano solo i valori toccati e il prefab è
  una riga aggiunta in coda. Studio non modifica né elimina eventi esistenti e, prima di scrivere,
  rilegge il testo prodotto per verificare che corrisponda alle modifiche.
- Con RPG Maker aperto il salvataggio è bloccato come per gli altri file `data/*.json`.

Limiti attuali: non si eliminano nemici, non si rinomina la chiave Fusion (è usata da ondate e
arene) e il prefab esistente si modifica ancora in RPG Maker. Il workspace Boss Battle modifica
gli stessi file con una sessione propria: se entrambe le schede hanno modifiche, la seconda a
salvare riceve l'avviso di modifica esterna e va riaperta.

## Project Pre-Flight

La `0.1.8` analizza `data/Weapons.json` senza modificarlo. Il profilo considera
soltanto i record non null con `wtypeId != 0` e riusa lo stesso provider semantico
dell'editor avanzato, così parsing, cataloghi e diagnostica non possono divergere.
L'analisi parte all'apertura del progetto, dopo un salvataggio e tramite `Analizza ora`.

Il comando `Ignora` registra una suppression strutturale in `.ziap/project.json`:

```json
{
  "preflight": {
    "suppressions": [
      {
        "ruleId": "weapon.rarity.missing",
        "scope": "Weapons",
        "recordId": 12,
        "ignoredAt": "2026-08-15T14:30:00+02:00",
        "reason": "Eccezione intenzionale per il prototipo"
      }
    ]
  }
}
```

L'identità è `ruleId + scope + recordId`: rinominare un'arma non perde quindi
l'eccezione. Le suppression che non corrispondono più a un problema restano visibili
come obsolete e vengono rimosse soltanto con un comando manuale.
