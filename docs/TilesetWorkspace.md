# Tilesets — proprietà native e collisioni Pixel-Free

Implementazione del 12 dicembre 2026. **Database → Tilesets** apre un workspace
dedicato, con due accessi nella stessa scheda: **Proprietà native** e
**Collisioni Pixel-Free**. Il gestore Tilesets di World & Navigation offre gli
stessi due accessi sul tileset selezionato. Nessun dato del gioco viene scritto
dalla sola apertura; le verifiche di pubblicazione usano copie isolate.

## Creazione e assegnazione dei fogli

Aggiornamento del 13 dicembre 2026. Il pulsante **+** nell'elenco aggiunge un
nuovo ID in fondo al database, senza rinumerare quelli esistenti: nome e note
vuoti, modalità Area, nove immagini non assegnate e tile vuoto B0 con passaggio
★. Le impostazioni del tileset si modificano nel pannello Proprietà:
nome, modalità Area/Mondo, note e assegnazioni **A1, A2, A3, A4, A5, B, C, D, E**.
Ogni slot ha un pulsante che apre **Seleziona un’immagine**: cartelle espandibili
a sinistra e anteprima del foglio a destra, comprese le risorse cifrate `.png_`.
Uno slot vuoto apre **(Nessuno)**; uno slot assegnato apre l'immagine corrente,
con le sue cartelle già espanse. La scelta si applica solo con **OK**, Invio o
doppio clic; **Annulla**, Esc e la chiusura conservano l'assegnazione precedente.
Confermare **(Nessuno)** rimuove l'immagine. Le frecce navigano nell'albero e
l'anteprima si adatta alla finestra. Il pulsante accanto all'immagine porta al
relativo materiale. **Apri cartella tilesets** apre in Esplora file la cartella
`img/tilesets` del progetto corrente (per Fusion-Hexella-Dive,
`Fusion-Hexella-Dive\img\tilesets`), lasciando aperta la selezione.
Le schede A–E e l'ordine A1–A5
seguono le [impostazioni di RPG Maker MZ](https://rpgmakerofficial.com/product/MZ_help-en/01_08_10.html).

Un tileset vuoto mostra un avviso e resta configurabile. Un'immagine assente
mostra, per esempio, `Outside.png non trovato in D:\Gioco\img\tilesets`;
un'immagine illeggibile mostra un avviso distinto. Il caricamento prosegue
sugli altri fogli e i tile senza immagine conservano coordinate e proprietà.
**Rileggi le immagini del progetto** aggiorna elenco e anteprime dopo aver
aggiunto o ripristinato file, senza riaprire la scheda. Gli slot non assegnati
sono facoltativi e non producono singoli avvisi.

Creazione e impostazioni usano la cronologia **Proprietà native**, anche se
avviate da Pixel-Free. **Salva modifiche** conserva i dati in `Tilesets.json`
con le protezioni di concorrenza esistenti. Cambiare fogli lascia obsolete le
impronte delle mappe estese interessate, che richiedono rivalidazione e nuova
pubblicazione in Disegno; non le dichiara automaticamente compatibili. I
profili Pixel-Free richiedono il confronto/riallineamento con copia di recupero.

Verifiche di questo aggiornamento: **20 test** dedicati a workspace e authoring
superati; smoke browser con creazione, nove assegnazioni, cronologia,
salvataggio/riapertura, immagini assenti e ripristinate, oltre alle verifiche
Pixel-Free esistenti; compilazione WinUI x64 completata senza errori o avvisi.

## Organizzazione

La disposizione segue Disegno: strumenti in alto, tileset ricercabili a
sinistra, area centrale e proprietà a destra. Il separatore ridimensiona il
pannello sinistro; il pulsante Proprietà richiude quello destro. Alle larghezze
ridotte il pannello proprietà si apre al posto del navigatore, lasciando spazio
all'area centrale. L'elenco delle mappe considera anche i materiali di altri
tileset introdotti dalle mappe estese di Disegno.

Native mostra i fogli A–E al centro, con simboli della proprietà scelta.
Pixel-Free aggiunge una palette a sinistra e ingrandisce il tile o il gruppo
selezionato al centro. La selezione di un gruppo rimane all'interno dello stesso
foglio A1/A2/A3/A4/A5/B/C/D/E. Si conservano modalità, tileset, foglio, selezione,
strumenti e zoom nella sessione del documento.

## Proprietà native

Gli strumenti riprendono i flag MZ:

| Proprietà | Bit / valori |
|---|---|
| Passaggio | `0x1f`: ○ percorribile, × bloccato, ★ sopra/eredita |
| Passaggio 4 direzioni | `0x01` giù, `0x02` sinistra, `0x04` destra, `0x08` su |
| Scala | `0x20` |
| Cespuglio | `0x40` |
| Contatore | `0x80` |
| Danni terreno | `0x100` |
| Etichetta terreno | `0xf000`, valori ordinari 0–7 |

Un clic cambia la proprietà; un trascinamento dipinge lo stesso valore sui
tile attraversati, interpolando i movimenti rapidi. Il tasto destro inverte i
cicli Passaggio ed Etichetta. L'etichetta può anche essere scelta nella barra.
Le frecce e gli altri campi dell'inspector modificano direttamente il tile
selezionato. La stella mantiene la sua semantica MZ; non indica una forma fisica.
Il passaggio del tile vuoto B0 è protetto.

I tileset con una tabella `flags` corta restano modificabili: salvando una
proprietà su un tile successivo, Studio aggiunge gli zeri intermedi necessari.
Il writer supporta anche questi valori creati in memoria, conservando i byte
originali esterni alle proprietà cambiate. Il caso è verificato sul tileset 55
con passaggio ×, salvataggio, riapertura e annullamento seguito da salvataggio.

Gli autotile nativi aggiornano tutte le varianti valide della famiglia
(48 pavimenti, 16 pareti, 4 cascate). Ogni modifica cambia solo la maschera
richiesta e conserva gli altri bit, note, nomi, assegnazioni dei fogli e campi
sconosciuti del database. Un tratto è una sola operazione annullabile.

**Salva modifiche** aggiorna `data/Tilesets.json` con controllo del suo hash e
patch JSON conservativa. Se esistono mappe pubblicate da Disegno, aggiorna i
soli fingerprint dei tileset modificati in `data/fusion/maps.json`, lasciando
intatte geometrie, celle e mappe native. Un fingerprint già obsoleto interrompe
il salvataggio; non viene dichiarato valido un dato già incompatibile.
Se una scrittura successiva fallisce, le precedenti vengono ripristinate con
controllo di concorrenza. Le bozze aperte di Disegno o Collisioni possono
richiedere la rivalidazione dopo cambi ai flag.

L'editor nativo conserva il comportamento a caselle. Il movimento libero non
rende automaticamente precise queste collisioni: per questo esiste Pixel-Free.

## Pixel-Free

Un profilo appartiene alla coppia **ID tileset sorgente + ID locale del tile**.
Lo stesso tile usa la definizione in tutte le mappe, comprese quelle estese
che combinano più tileset. Le tre viste sono Movimento, Proiettili e Visione.
Ogni canale distingue:

- **Eredita**: mantiene le regole del progetto, senza una sostituzione Pixel-Free.
- **Nessuna collisione**: rimuove il contributo di quel tile per quel canale;
  gli altri strati, eventi e divieti conservano il proprio contributo.
- **Forme personalizzate**: rettangoli, cerchi o pennellate precise in pixel
  logici. Le caselle «La nuova forma blocca» possono assegnare lo stesso tratto
  a più canali. «Copia profilo nelle altre viste» copia esplicitamente il profilo.

Le forme sono relative al tile e limitate ai suoi bordi. Un disegno su un gruppo
viene diviso fra i singoli tile. I cerchi interni restano cerchi; quelli che
attraversano bordi vengono suddivisi in rettangoli a precisione di un pixel.
La definizione dei singoli tile vale anche se gli stessi pezzi grafici compaiono
altrove in un'altra composizione; le eccezioni appartengono alla mappa.

Per gli autotile la scelta iniziale riguarda la **variante selezionata**.
Il selettore permette di vedere le altre varianti; «Tutte le varianti autotile»
estende esplicitamente l'operazione alla famiglia. Gli strumenti sono **H**
seleziona/sposta, **R** rettangolo, **O** cerchio e **P** pennello. **Spazio** e
tasto centrale spostano la vista; **0** adatta; Esc annulla il tratto.

La forma selezionata può essere modificata numericamente o eliminata. Pixel-Free
ha una cronologia distinta da Native. Ctrl+Z/Ctrl+Y/Ctrl+Shift+Z e i comandi
generali di Studio operano nella modalità corrente; Ctrl+S conserva tutte le
modifiche della scheda.

## Salvataggio, applicazione e protezioni

- `Salva modifiche`: salva i flag nativi effettivi e la bozza Pixel-Free in
  `.ziap/tileset-collisions.draft.json`, schema `ziap.tileset-collisions/v1`.
  Salvare la bozza non applica le sue forme nel gioco.
- `Installa / aggiorna bridge`: aggiorna il bridge canonico **1.2.0**, conservando
  le collisioni locali esistenti, e prepara il database Pixel-Free vuoto prima
  di abilitare il plugin. Richiede Alpha ABS e Grid Free attivi.
- `Applica Pixel-Free nel gioco`: salva le modifiche pendenti e scrive
  `data/fusion/tileset-collisions.json`, schema `fusion.tileset-collisions/v1`.
  Il file `data/fusion/collisions.json` delle mappe/attori non viene sostituito.
  Occorre riavviare il playtest o usare `await FHD.FusionCollisions.reload()`.
- Lo stato distingue bozza, modifiche da salvare, dati applicati e profili da
  riallineare. Applicare una definizione vuota ripristina l'eredità dei tile.
- Salvataggi e pubblicazioni usano hash contro modifiche esterne. MZ aperto o
  rilevamento dei processi non riuscito bloccano le modifiche; dopo la chiusura
  è richiesta la rivalidazione esplicita, senza perdere il lavoro in memoria.
- `Copia del lavoro` conserva native e Pixel-Free in
  `.ziap/tilesets/backups/`, anche quando le sorgenti sono obsolete. È una copia
  JSON di recupero; non viene importata automaticamente nella partita.
- Se cambiano i fogli assegnati, il confronto mostra vecchi/nuovi nomi. Il
  riallineamento confermato conserva le coordinate e crea prima un backup della
  bozza. Cambiare il contenuto PNG mantenendo il nome non è un cambio di
  assegnazione rilevato: occorre controllare le forme sul disegno aggiornato.

## Ordine effettivo nel bridge

Il database runtime separato viene caricato dal bridge 1.2.0. Senza profili la
logica resta quella della 1.1.0; i tile non configurati ereditano MZ/Grid Free.

Per il movimento lo stack è letto dall'alto: una definizione Pixel-Free
esplicita sostituisce i flag del proprio strato e aggiunge le sue forme; la
lettura continua sugli strati inferiori. Il primo strato ereditato determinante
mantiene la propria decisione MZ. Un muro sottostante non viene aperto da una
decorazione configurata sopra. Se restano soltanto strati ereditanti, la parte
non occupata dalle forme è libera. I tile-event restano separati e determinanti.

Le celle riservate a tile-event anche inattivi e puzzle Fusion conservano il
terreno originale. Una sostituzione locale del terreno nell'editor Collisioni
prevale sulle forme di movimento del tileset nelle celle consentite. Regioni,
Terrain vietati, MapEnhancer, eventi e bordi mantengono le protezioni precedenti.

Movimento e ricerca percorsi usano gli stessi collider con il corpo richiedente;
il percorso verifica anche i segmenti. I canali Proiettili e Visione raccolgono
le forme pertinenti senza ereditare automaticamente la solidità dei corpi.
Le restrizioni Alpha, i bersagli, il danno e il budget perforante non cambiano.
La geometria viene preparata e indicizzata, con cache invalidate al cambio
mappa/tileset, al reload e ai cambi pertinenti delle pagine.

L'anteprima dell'editor Collisioni usa lo stesso resolver del runtime e riporta
la provenienza del profilo condiviso, mantenendo i flag MZ originali nella
diagnostica. Le nuove forme non aggiungono un altro livello ordinario nella UI.

## Verifiche

```powershell
dotnet test tests/ZiapStudio.Services.Tests/ZiapStudio.Services.Tests.csproj --filter FullyQualifiedName~TilesetWorkspaceTests
node tests/tileset-collisions.checks.cjs
dotnet build tools/ZiapStudio.TilesetLab/ZiapStudio.TilesetLab.csproj
node tests/collision-e2e.setup.cjs D:/Zenkaiverse/Fusion-Hexella-Dive D:/Zenkaiverse/ziap-studio/.codex-temp/tilesets-tests/project --runtime-copy
node tests/tileset-editor.smoke.mjs
```

Il setup richiede una directory nuova. Lo smoke browser reimposta solo i file
della propria copia di test. Verifica input mouse, flag e campi non interessati,
cronologia, autotile, gruppi, eredità/clear, salvataggi reali, installazione,
pubblicazione, riapertura e blocco MZ. Controlla gli hash del Fusion originale.
Report e schermate sono in `.codex-temp/tilesets-tests`.

`tileset-collisions.checks.cjs` usa SAT, RPG Maker e le routine Grid Free reali:
verifica spazio libero e parte solida nello stesso tile, percorso, proiettili,
visione, altri strati, puzzle, materiali estesi ed eccezioni locali.

Il profilo diagnostico `-p:ZiapUiSmokeTest=true`, con `--tileset-smoke`,
`ZIAP_TILESET_PROJECT` su una copia `.codex-temp` predisposta per WebView e
`ZIAP_TILESET_UI_OUTPUT`, collauda il controllo WinUI/WebView2 reale. Passano
modifica nativa tramite mouse, disegno Pixel-Free, pubblicazione e riapertura.
Evidenze locali: `.codex-temp/tilesets-native/results/report.json` e `webview.png`.

Esiti verificati:

- 9 test dedicati del servizio Tilesets superati: nessuna scrittura in apertura,
  maschere native conservative, cronologie, eredità/clear, concorrenza,
  fingerprint delle mappe disegnate, pubblicazione, backup/riallineamento e MZ.
- Suite .NET senza i test differenziali Git: **872 Services + 56 ViewModels =
  928 test superati**. I 40 test Git sono esclusi da questa esecuzione per
  l'interferenza già rilevata nella verifica dell'editor Collisioni; non sono
  stati modificati da questa attività.
- Smoke browser Tilesets superato con sessioni C# e scritture reali sulla copia:
  54 tileset, mouse, famiglie/varianti e gruppi, salvataggio, bridge, pubblicazione,
  riapertura, protezione MZ e layout a 1540/1100/900/600 px; nessuna eccezione.
- Smoke WinUI/WebView2 superato con input mouse nativo, salvataggio dei flag,
  disegno Pixel-Free, pubblicazione e ripristino dello stato alla riapertura.
- Prove JavaScript di movimento/percorso/strati/puzzle, authoring, bridge e
  regressioni dell'editor Collisioni superate. L'anteprima della mappa usa le
  stesse forme precise del gioco e ne mostra la provenienza.
- I file del Fusion originale sono invariati; nessun profilo di prova è stato
  pubblicato nel progetto ordinario.
