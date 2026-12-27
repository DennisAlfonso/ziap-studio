# Illuminazione delle mappe

La pagina **World → Mappe → Illuminazione** viene rilevata quando
`Community_Lighting_MZ` è attivo nel registry `js/plugins.js` del progetto.

L'editor carica PIXI, le classi MZ e il file originale del plugin dal progetto.
Il suo SHA-256 viene verificato prima dell'esecuzione e nuovamente al salvataggio.
Le formule di luminosità, taglio, offset, tremolio, ciclo colore e compositing
appartengono al plugin: Studio non le riscrive in C# o CSS.

## Uso

1. Selezionare una mappa nell'albero ricercabile, poi una sorgente nell'elenco
   o sulla mappa. La sorgente indica nota evento oppure primo commento di una pagina.
2. Modificare colore, raggio in pixel, B, D, offset in tile, condizione giorno/notte,
   ID, fascio o ciclo colore. Sono disponibili il tag completo e le maniglie del raggio/offset.
3. In **Ambiente**, selezionare il comando `setTint` da modificare. Quando manca,
   **Crea inizializzazione ambiente** aggiunge un evento autorun senza grafica, con
   `setTint` e `Erase Event`, eseguito nuovamente a ogni ingresso nella mappa.
4. Il ciclo giorno/notte della nota mappa mantiene la precedenza che ha nel plugin.
   I comandi CL per Region/Terrain e gli altri comandi esistenti sono modificabili
   nei propri argomenti. Le sorgenti di Common Events richiamati sono consultabili.
5. **Stato** controlla ora, giocatore, switch, variabili, Self Switch e ID luci.
   Gli scenari sono preferenze locali del WebView, indicizzate per progetto e mappa.
   Non vengono aggiunte proprietà di illuminazione che il gioco non leggerebbe.
6. **Salva**, Ctrl+S e i comandi di Studio salvano le mappe modificate. Annulla/ripeti
   e il prompt di chiusura documento condividono la stessa sessione.

**＋** crea un normale evento luce nella casella scelta. Muovere la maniglia centrale
modifica l'offset della luce, senza spostare l'evento che potrebbe avere altri ruoli.

**Elimina evento fonte luce** e il tasto **Delete** rimuovono esclusivamente una
fonte ZIAP dedicata. Si verifica il contenuto completo: una pagina, nessuna grafica
o movimento, nessuna nota estranea, nessun comando aggiunto e nessun campo JSON
di altri sistemi. Sono ammessi solo il commento di proprietà ZIAP o il controller
Quando esattamente riconosciuto. Per le vecchie luci senza commento si accetta il
nome originale `ZIAP · Luce` insieme alla struttura vuota verificata. Il nome da
solo non autorizza l’eliminazione. Gli eventi di gioco restano protetti; Delete
nei campi di testo, nei menu o nei dialoghi non elimina eventi.

L’eliminazione lascia `null` nello slot originale, senza rinumerare gli eventi.
Le nuove luci si aggiungono in fondo e non riutilizzano gli ID eliminati.
**Ctrl+Z / Ctrl+Y** ripristinano o ripetono l’operazione completa.

**Copia** (anche **Ctrl+C**, fuori dai campi e senza testo selezionato) prepara la
luce selezionata: un clic su una casella crea un nuovo evento ZIAP. **Esc** annulla.
Si copiano tag, colori, raggio, offset, ciclo, giorno/notte e orientamento corrente
del fascio che segue l’evento. Da eventi esistenti si prende soltanto la luce,
senza grafica, pagine, dialoghi o comandi di gioco. Gli ID personalizzati nel tag
restano tali. Le condizioni Quando supportate vengono invece ricreate con un
nuovo ID luce indipendente: i Self Switch della sorgente diventano quelli della
copia, mentre i riferimenti ad altri eventi restano invariati. La copia fotografa
la configurazione al momento del comando e rimane pronta anche se si sgancia la
finestra. Cambiare mappa annulla il posizionamento. Copia e condizioni costituiscono
un’unica operazione annullabile, senza modifiche all’evento di partenza.

Le nuove fonti usano il commento nativo `ZIAP_LIGHT_SOURCE_V1` per identificare
la proprietà senza dipendere dal nome; Community Lighting continua a leggere il
tag dalla nota. Rinominare una fonte ZIAP non ne impedisce l’eliminazione, purché
resti dedicata alla sola luce.

**Aggiungi evento esistente** apre un elenco ricercabile degli eventi della mappa,
con ID, nome e posizione. Si può applicare la luce alla nota dell'evento, come
predefinita per tutte le pagine, oppure al primo commento di una pagina specifica.
Nome, grafica, posizione, condizioni e comandi dell'evento restano preservati.
Se la destinazione contiene già una luce, il pulsante la seleziona senza duplicarla.
Un diverso tag CL nella stessa destinazione viene segnalato: si sceglie un'altra
pagina o la nota, così il primo tag riconosciuto dal plugin non viene sovrascritto.

## Luci dei tile

La scheda **Tile** offre la gestione guidata delle luci che seguono Terrain Tag
e Regioni. **Nuova regola** apre un modulo con selettori, color picker e raggio:
Studio prepara l’evento necessario senza richiederne uno già esistente. Un clic
sulla mappa legge Regione, Terrain effettivo e luci applicate. **Luce da Regione**
crea la regola e assegna subito una Regione alla casella selezionata quando è
libera; **Luce da Terrain** usa il tag già definito nel tileset.

Le regole sono raggruppate con conteggio delle caselle e origine. L’evidenziazione
mostra tutte le corrispondenze. Colore, raggio, acceso/spento e Light / Fire /
Glow si aggiornano dal plugin originale, con uno storico condiviso. La casella
**Accesa** disattiva anche una regola appartenente a un evento di gioco, senza
eliminarlo. **Elimina regola ZIAP** e Delete nella scheda Tile sono riservati ai
controller dedicati riconosciuti. I comandi MV rilevati hanno una conversione
esplicita, che sostituisce soltanto il comando selezionato.

**Pennello Regione** e **Gomma Regione** operano sulla mappa. Ogni trascinamento è
un’unica operazione annullabile e registra soltanto le celle modificate. Per
default il pennello preserva le Regioni già assegnate; la sostituzione richiede
la relativa casella attiva. La gomma rimuove soltanto la Regione selezionata.
Esc torna alla selezione; rotellina centrale e Spazio consentono di spostare la
vista. I Terrain Tag rimangono quelli del tileset: l’editor luce non modifica
globalmente le sue flag. Per assegnazioni locali si usa il pennello Regioni.

Un controller `ZIAP_TILE_LIGHT_V1` è un evento parallelo MZ con luce di raggio
zero, un solo `tileLight` e un ciclo nativo di attesa. Applica la regola una volta
per ingresso e mantiene attiva la maschera senza bloccare il giocatore, cancellare
l’evento o riscrivere ogni frame il registro. Il supporto tecnico non compare
nell’elenco delle luci evento. Il conteggio delle sorgenti tile è separato.

La scheda distingue configurazione locale, registro effettivo e regole ereditate
da uno stato importato. **Prova regola** forza solo l’anteprima e lo segnala;
**Termina prova**, reset e importazione dello stato ripristinano il contesto
ricostruito. Per salvare una configurazione ereditata si crea una regola locale.
Le modifiche di tipo e ID ricostruiscono le registrazioni interessate evitando
accumuli dovuti alla chiave nativa del plugin. Le regole restano persistenti fra
mappe, come nel gioco. Il parametro brightness numerico non viene applicato dalla
versione 4.6 installata: viene conservato e segnalato, senza introdurre uno slider
che prometta un effetto diverso dal gioco. La fase Glow è catturata e ripristinata
ripercorrendo i tick del renderer originale; export, finestra separata e confronto
NW mantengono lo stesso fotogramma.

## Navigazione della mappa

- La rotellina ingrandisce o riduce la vista mantenendo il punto sotto il cursore.
  Funziona sull’intera area di anteprima, compresi i margini esterni al canvas.
- **Maiusc + rotellina** scorre in orizzontale; **Alt + rotellina** scorre in
  verticale. Le rotelline laterali e i gesti su due assi del touchpad scorrono la vista.
- Trascinare lo sfondo sposta la mappa. Il **pulsante centrale** oppure
  **Spazio + trascinamento** spostano la vista anche sopra una maniglia luce.
- **Adatta** usa le dimensioni effettive della mappa quando è più piccola
  dell’inquadratura di gioco; **Centra mappa** torna al suo centro.
- **Confini** distingue il bordo della mappa dalle zone esterne. Il navigatore
  nell’angolo mostra dimensioni, punti luce e rettangolo visibile; clic o
  trascinamento permettono di raggiungere un’altra zona. Con il navigatore
  selezionato si possono usare le frecce, Maiusc per passi di 10 tile e Home per
  centrare. Le mappe cicliche indicano gli assi di ripetizione.

Lo spostamento combina la camera originale MZ con il ritaglio visivo del canvas:
un bordo resta raggiungibile anche quando lo zoom nasconde una parte
dell’inquadratura di gioco. I limiti tengono conto della porzione realmente
visibile nella finestra. Zoom e ridimensionamento non cambiano la risoluzione,
i parametri o le formule della luce. Esportazione e confronto continuano a usare
l’intero fotogramma alla risoluzione del gioco. Posizione, ritaglio e zoom vengono
conservati quando si modificano le condizioni o lo stato e quando si sgancia la
finestra; importare un fotogramma dal playtest applica invece la camera acquisita.

**Schermo** sceglie il formato su cui provare le luci: quello del progetto, 21:9,
2,4:1 o 16:10, con le misure che il gioco assume su quegli schermi. La mappa si
ricarica conservando stato di prova, selezione, zoom e posizione; la scelta resta
salvata per progetto. Cambia solo l’anteprima: il progetto non viene modificato.
Lo zoom di camera applicato dai plugin del gioco non è riprodotto.

## Finestra separata

**Sgancia da ZIAP Studio** apre l'intera pagina Illuminazione in una finestra
ridimensionabile. Nell'app resta un pannello con **Mostra finestra** e
**Riaggancia a ZIAP Studio**. La finestra separata offre anche il pulsante di
riaggancio; chiuderla con la X riporta l'editor nel documento.

La sessione di modifica è la stessa: mappe in memoria, modifiche non salvate e
annulla/ripeti non vengono duplicati. Camera, zoom, selezione, stato di pausa,
fotogramma delle luci, filtri, scheda aperta e campi non ancora applicati vengono
trasferiti al nuovo renderer. Chiudere il documento o Studio chiude anche la
finestra separata; le conferme per le modifiche non salvate restano quelle del documento.

## Resa e stato iniziale

Il canvas mantiene la risoluzione logica di `System.json`, con render resolution 1.
Il ridimensionamento e lo zoom della pagina scalano soltanto il canvas visualizzato.
La maschera mantiene le dimensioni e il padding configurati nel plugin, anche se
diversi dalla risoluzione dello schermo. A `1:1`, un pixel logico occupa un pixel CSS;
il ridimensionamento fisico dello schermo dipende dal DPI di Windows.

Le pagine sono risolte da `Game_Event` originale. L'opzione per isolare una sorgente
è uno stato di prova esplicitamente segnalato, senza modificare le condizioni salvate.
Gli eventi di inizializzazione vengono interpretati con i comandi MZ supportati,
inclusi rami e richiami di Common Events. Script, scelte e plugin estranei che
impediscono di risolvere lo stato producono **Stato iniziale parziale**, visibile
sulla mappa. Non vengono eseguiti arbitrariamente script di storia nell'editor.
In questi casi si importa uno stato acquisito dal playtest.

L'anteprima incorporata include il renderer MZ e Community Lighting. Per gli
effetti aggiunti dagli altri plugin si usa il runtime completo, con il loro ordine
effettivo. La tinta schermo MZ viene applicata dal relativo filtro originale.

## Confronto con il gioco

Il progetto Fusion include l'estensione opt-in `ZIAP_LIGHTING_PREVIEW_V1` nel
bootstrap già attivo `ZDP_ZiapArenaPlaytest.js`.

- **[Prova da qui](MapPlaytest.md)** avvia la mappa con tutti i plugin e gli eventi
  reali, scegliendo casella, personaggio, direzione e preset condivisi con Disegno
  e Collisioni. Include le modifiche luci non salvate. F7 salva
  `runtime.png`, `runtime.lightmask.png` e `runtime.state.json`. Il JSON è importabile
  nella scheda Stato per risolvere configurazioni dinamiche.
- **Confronto nel gioco** riproduce il fotogramma corrente con camera, pagine,
  variabili e sorgenti fissate. Tremolio e clock sono controllati per confrontare
  uno stesso stato. Si usano la mappa in memoria e le modifiche non ancora salvate.
- I file del confronto statico sono sotto `%LOCALAPPDATA%/Zenkaiverse/ZIAP Studio/lighting-playtest`;
  quelli di **Prova da qui** sotto `%LOCALAPPDATA%/Zenkaiverse/ZIAP Studio/map-playtest`.
  Le sessioni scadono dopo 15 minuti. Il bootstrap rimane inattivo negli avvii normali.
- **Confronta PNG** mostra le differenze sul canvas. Il PNG deve avere la stessa
  risoluzione logica, senza cornice o ridimensionamento della finestra.

Lo stato catturato è un fotogramma: le interpolazioni di tinta vengono fissate al
colore effettivo per il riferimento statico. HUD, effetti di altri plugin e fade
della scena possono comparire nel PNG completo; il PNG della maschera permette
di verificare separatamente il risultato di Community Lighting.

## Scritture

In **Quando**, giorno/notte continua a usare i token originali del plugin. Le
condizioni aggiuntive combinano fino a 8 requisiti con AND: switch ON/OFF,
variabili con `=`, `≠`, `≥`, `>`, `≤`, `<` e Self Switch A–D degli eventi della
mappa. I selettori mostrano ID e nomi reali da System.json e dalla mappa.

Sono supportati soltanto eventi dedicati alla luce: una sola pagina senza
grafica, movimento, condizioni pagina, ID personalizzati o altri contenuti. Il
nome dell’evento non concede alcun privilegio. Dialoghi, comandi, altre note o
pagine impediscono la conversione; gli eventi esistenti possono continuare a
ricevere un tag luce senza acquisire un controller.

La prima condizione assegna alla luce un ID univoco riservato e genera sulla sua
pagina un processo parallelo MZ: rami condizionali nativi, `activateById` di
Community Lighting e un’attesa di un frame. Per leggere il Self Switch di un
altro evento viene generata esclusivamente l’espressione nativa
`$gameSelfSwitches.value([mapId,eventId,"A"]) === true` (o `false`); non si
scrive mai nell’evento referenziato. La configurazione risiede in un commento
versionato e nei normali comandi evento, senza nuovi plugin o parametri. Il
contenuto viene confrontato con quello generato prima di ogni modifica: aggiunte
manuali esterne rendono l’evento non supportato per le condizioni. Togliere
l’ultima condizione ripristina la pagina vuota e rimuove l’ID riservato.

L’anteprima esegue questi controller con `Game_Event.updateParallel` e
`Game_Interpreter` originali; ammette solo i comandi previsti e la forma esatta
della lettura del Self Switch. Gli altri script conservano il comportamento di
inizializzazione parziale. Giorno/notte e Kill Switch restano gestiti dal plugin;
con Kill Switch Auto è vietato usare come requisito il Kill Switch della luce
stessa, per evitare che il controller legga il proprio risultato. Il JSON della
mappa, undo/redo e il trasferimento nella finestra separata includono le condizioni.

Il writer cambia i soli valori JSON modificati, conserva gli altri byte e aggiunge
gli eventi senza rinumerare quelli esistenti. I commenti circostanti e gli altri
notetag sono preservati. Il commit passa da `ProjectWriteCoordinator` e mantiene
le protezioni di [Project write safety](ProjectWriteSafety.md), compreso il blocco
dei file RPG Maker quando l'editor MZ è aperto. Una modifica esterna al plugin,
ai parametri o alla mappa impedisce la sovrascrittura. Le sessioni sono bloccate
durante il commit per evitare di marcare come salvate modifiche arrivate nel frattempo.

## Verifica

`LightingWorkspaceTests` copre patch conservative, tag e commenti, creazione di
eventi, history, concorrenza e placement nella navigazione. I test del browser
leggono il progetto reale senza modificarne i dati:

```powershell
dotnet test tests/ZiapStudio.Services.Tests/ZiapStudio.Services.Tests.csproj
node tests/lighting-preview.smoke.mjs D:/path/to/game
node tests/lighting-runtime.reference.mjs D:/path/to/game 'C:/path/to/nw.exe'
```

Il primo test esercita mappe reali, D4, B25, colore, offset, modifiche live, confronto
di un'immagine con se stessa e indipendenza dalla dimensione della pagina.
`lighting-navigation.checks.mjs`, eseguito dallo stesso test, verifica tutti i bordi
a quattro livelli di zoom, mappe piccole o con un solo asse più corto, mappe
cicliche, zoom sul cursore, scorrimento con rotellina, trascinamento da margini
esterni al canvas e navigatore. Il secondo
avvia il gioco reale in una finestra nascosta e confronta la maschera con una
tolleranza massima di 2/255 per canale, dovuta alla rasterizzazione tra versioni
Chromium. Gli output restano in `.codex-temp/lighting-tests` per l'ispezione.

`LightingConditionsTests` produce nel proprio output la fixture dei controller
nativi usata dal test browser (percorso alternativo con
`ZIAP_LIGHTING_CONDITIONS_FIXTURE`). Il browser verifica anche tutte le operazioni
di confronto, condizioni AND, riferimenti ad altri eventi, rimozione e
trasferimento finestra. Il riferimento NW verifica questi stessi comandi con
l’intera pila di plugin del gioco, oltre alla parità della maschera.

`LightingSourceOperationsTests` verifica proprietà e struttura prima della
cancellazione, conservazione degli ID, patch conservative e storia atomica,
copia della sola luce da eventi con altri contenuti, orientamento del fascio,
rigenerazione degli ID condizionali e riferimenti Self Switch. Produce inoltre
`lighting-operations.fixture.json` per i test del browser.
`lighting-source-operations.checks.mjs` esercita pulsanti, Delete, Ctrl+C,
posizionamento con clic, protezione dei campi, Esc durante la risposta asincrona,
undo/redo e trasferimento di una copia pronta tra le finestre.
