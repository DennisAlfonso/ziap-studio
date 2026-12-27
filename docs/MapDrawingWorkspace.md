# Disegno delle mappe — seconda tranche

**World → Mappe → Disegno** apre la pagina di authoring. La disposizione riprende
MZ: strumenti in alto, palette e albero mappe a sinistra, vista centrale e barra
di stato. Il separatore permette di allargare la palette. Le finestre più strette
compattano i pulsanti conservando etichette accessibili e suggerimenti.

## Disegnare

1. Selezionare una mappa dall'albero, ricercabile per nome o ID, anche con zeri
   iniziali. Si apre la palette del suo tileset principale.
2. Scegliere un altro tileset dal menu ricercabile. Tutte le definizioni del
   progetto sono disponibili; non occorre sacrificare uno sheet per aggiungerne
   un altro. I pulsanti sopra la palette richiamano i tileset usati o recenti.
3. Le schede A–E seguono MZ. A raccoglie A1–A5 con intestazioni; B–E sono
   organizzati in otto colonne, nell'ordine degli ID locali MZ.
4. Cliccare un tile oppure trascinare sulla palette per selezionare un gruppo.
   L'anteprima dello stampo rimane visibile nell'angolo della mappa.
5. Selezionare uno strumento e disegnare. Il tratto interpola le celle anche
   quando il mouse si sposta velocemente. Rettangoli ed ellissi ripetono lo
   stampo; il riempimento opera sulle celle connesse del materiale selezionato.

Strumenti: Matita **P**, Gomma **E**, Rettangolo **R**, Ellisse **O**,
Riempimento **F**, Contagocce **I**, Sposta **H**. Il tasto destro copia il tile
della mappa e porta la palette alla sua sorgente. **Maiusc** conserva il raccordo
esatto; Maiusc + contagocce crea uno stampo esatto riconoscibile nell'anteprima.
Il contagocce attiva anche la scheda A–E corretta e porta il tile in vista;
se la ricerca nasconde il tileset campionato, la ricerca viene rimossa. Lo stesso
comportamento di apertura della sorgente vale per i pulsanti dei tileset recenti.
Gli stampi singoli hanno dimensioni 1, 2, 3, 4 o 8 caselle. I gruppi selezionati
mantengono le proprie dimensioni.

**Spazio + trascinamento** o tasto centrale spostano la vista. La rotellina fa
zoom sul cursore; Maiusc/Alt + rotellina scorrono sui due assi. **0 / Adatta**
mostra l'intera mappa; **100%** imposta la scala reale. Esc annulla un tratto
ancora in corso senza aggiungerlo alla cronologia.

## Selezione di aree e copia/incolla su più livelli

**Seleziona area (M)** permette di trascinare un rettangolo direttamente sulla
mappa, anche dal basso verso l'alto. Il contorno azzurro e la barra dedicata
mostrano le dimensioni. Selezionare o copiare non modifica la bozza.

1. Selezionare l'area, poi scegliere i livelli **1–4** nella barra della selezione.
   Per impostazione iniziale sono inclusi tutti e quattro; i livelli nascosti
   sono sempre esclusi dalla copia e protetti nell'incolla.
2. **Copia area / Ctrl+C** acquisisce una fotografia dei tile effettivi, comprese
   le modifiche della bozza e i riferimenti ai diversi tileset sorgenti.
3. **Incolla area / Ctrl+V** mostra il risultato sotto il cursore con contorno
   dorato. L'anteprima non modifica i dati né aggiunge operazioni alla cronologia.
   Il clic applica l'area usando la casella indicata come angolo superiore sinistro.
4. **Esc** annulla il posizionamento; fuori dal posizionamento deseleziona l'area.
   Se è in corso il trascinamento della selezione, Esc ripristina la selezione
   precedente. Gli appunti rimangono disponibili.

I livelli mantengono le loro posizioni, indipendentemente da Auto o dal livello
di disegno attivo. Gli autotile conservano le forme esatte della sorgente; non
vengono ricalcolati i raccordi dei vicini. Per impostazione iniziale anche i
tile vuoti sovrascrivono la destinazione; **Ignora tile vuoti** permette di
sovrapporre solo il contenuto. Ai bordi viene incollata soltanto la parte interna,
anche sulle mappe cicliche, senza riportarla sul bordo opposto.

L'incolla completo è una sola operazione **Annulla/Ripeti** e segue il normale
salvataggio e la pubblicazione delle bozze. Eventi, ombre e Regioni non fanno
parte degli appunti e conservano i dati della destinazione. Gli appunti sono
locali alla sessione del documento Disegno: si possono usare fra le mappe dello
stesso progetto e restano disponibili durante sgancio/riaggancio del renderer,
insieme alla selezione e all'eventuale anteprima in corso. Non vengono aggiunti
ai file del gioco né agli appunti di Windows. Le protezioni MZ e i controlli
di revisione continuano a valere per ogni incolla.

## Biblioteca di stampi e materiali preferiti

La scheda **Biblioteca**, accanto a **Palette**, conserva elementi riutilizzabili
per tutte le mappe del progetto. Ogni elemento ha miniatura, nome, categoria e
stella di preferito. Ricerca e filtri per tipo, categoria e soli preferiti
permettono di ritrovarlo; i preferiti compaiono per primi.

- **Salva stampo**, nella barra della selezione, acquisisce l'area corrente con
  i livelli scelti e visibili. **＋ Stampo** nella biblioteca usa la selezione
  quando disponibile oppure l'ultima area copiata negli appunti.
- La **stella nella palette** e **☆ Materiale** salvano il tile o il gruppo
  selezionato come pennello preferito, conservando l'eventuale raccordo esatto.
- Il modulo permette di assegnare nome, categoria libera e stato preferito.
  **Salva nella biblioteca** scrive subito l'elemento; Annulla non lo aggiunge.
- Un clic sulla miniatura dello **stampo** prepara l'anteprima di incolla già
  descritta sopra; il clic sulla mappa applica e resta una sola operazione
  annullabile. Un **materiale** richiama invece il pennello e attiva la Matita.
- La stella della scheda modifica il preferito; la matita modifica nome e
  categoria. **Elimina** richiede la conferma dell'elemento da rimuovere dalla
  biblioteca e non modifica copie già disegnate sulle mappe.

Gli elementi sono persistenti in `.ziap/map-material-library.json`, schema
`ziap.map-material-library/v1`, separati dalla bozza e dai dati runtime. Salvare
o organizzare la biblioteca non modifica la mappa né la sua cronologia.
Le scritture sono atomiche, controllano l'hash del file e rispettano il blocco MZ.
Una modifica esterna richiede **Ricarica biblioteca**, senza sovrascriverla.
Un file non leggibile viene segnalato e non viene rimpiazzato con uno vuoto.

Stampi e materiali conservano ID locali, tileset sorgenti e nomi dei fogli usati.
Se un tileset scompare, cambia un foglio usato o manca il PNG, il solo elemento
interessato mostra un avviso e non può essere posizionato. Rimane possibile
rinominarlo o rimuoverlo; per aggiornare la grafica si ricrea dalla nuova sorgente.
Le miniature usano le immagini correnti, anche cifrate. La biblioteca gestisce
solo tile: non duplica eventi, Regioni, ombre o logica di gioco. I filtri e la
scheda attiva si conservano durante sgancio/riaggancio; gli elementi restano
disponibili anche dopo aver chiuso e riaperto Studio.

## Finestra separata

**Sgancia da ZIAP Studio** apre l'intero editor Disegno in una finestra dedicata.
Rimane un solo renderer attivo e la sessione C# è condivisa: modifiche non salvate,
cronologia per mappa e comandi generali di salvataggio restano gli stessi.
Si conservano mappa, camera, livelli e visibilità, palette A–E, pennello, strumento,
filtri e opzioni di visualizzazione. Non viene salvata o pubblicata la bozza
automaticamente durante il trasferimento.

Nella scheda originale compaiono **Mostra finestra** e **Riaggancia a ZIAP Studio**.
Il comando nella finestra separata e la sua chiusura riportano il disegno nella
scheda. Chiudere il documento o Studio chiude anche la finestra esterna. Il blocco
con MZ aperto e la rivalidazione richiesta restano attivi dopo ogni trasferimento.

## Livelli e autotile

I quattro livelli logici MZ sono selezionabili con i tasti **1–4**. Le caselle
accanto ai pulsanti ne controllano la visibilità, senza cambiare il disegno.
I livelli nascosti non sono modificabili direttamente.

**Auto** segue le convenzioni di base: terreno sul fondo, decorazioni A2 sul
secondo livello, oggetti sui due livelli superiori. I livelli manuali permettono
di decidere esplicitamente le sovrapposizioni. La stella e le altre proprietà
provengono dal tileset sorgente: la profondità visiva non coincide necessariamente
con il numero del livello logico.

Il modello ricalcola i raccordi di pavimenti, pareti e cascate dopo disegno e
gomma, comprese le celle vicine. Usa le tabelle delle forme del motore del
progetto. I materiali di tileset diversi restano distinti anche quando hanno
lo stesso ID locale. Le mappe cicliche considerano i vicini sull'altro bordo.
Non vengono replicate tutte le correzioni speciali dell'Auto Field Type MZ e
non è incluso un pennello per le ombre: ombre e Regioni native restano preservate.

Gli eventi sono visibili come grafica MZ e riquadri; la barra di stato ne mostra
ID e nome nella casella sorvolata. Pagine, condizioni e comandi restano gestiti
in RPG Maker. La pagina non esegue gli interpreti degli eventi o la catena dei
plugin di gioco.

## Cronologia, salvataggio e applicazione

Ogni tratto, gruppo o riempimento è una singola operazione annullabile, compresi
i raccordi aggiornati. **Ctrl+Z**, **Ctrl+Y / Ctrl+Maiusc+Z** e i comandi generali
di Studio usano la stessa sessione C#. La cronologia è indipendente per mappa,
rimane disponibile passando da una mappa all'altra e comprende fino a 100
operazioni, con un limite complessivo di un milione di celle nella cronologia
di ciascuna mappa. Una nuova modifica dopo Annulla elimina il ramo Ripeti.

**Salva bozza / Ctrl+S** salva tutte le modifiche locali in
`.ziap/maps.draft.json`, schema `ziap.maps-draft/v1`. La tab mostra l'asterisco
e partecipa alla protezione di chiusura e a Salva tutto. Una riapertura ricostruisce
il disegno dalla bozza; la cronologia in memoria non viene salvata su disco.
La sola apertura della pagina non crea file.

**Applica nel gioco** salva prima la bozza, poi pubblica tutte le sue mappe in
`data/fusion/maps.json`, installando/aggiornando il bridge e la lista degli asset
richiesti. Riavviare il playtest per caricare la nuova composizione. La prima
installazione, gli aggiornamenti e il salvataggio seguono la politica esclusiva
descritta sotto: RPG Maker MZ deve essere chiuso per tutta la sessione Disegno.

La pubblicazione funziona anche dopo un salvataggio separato della bozza: una
scheda senza asterisco può contenere disegno salvato ma non ancora applicato.
Il salvataggio generale non viene richiamato quando la bozza è già salvata.
Se una bozza modificata non può essere salvata, la pubblicazione si interrompe
con un errore esplicito; una sessione assente o vuota non viene segnalata come
applicata. Il test della tab copre il percorso **Salva bozza → Applica nel gioco**,
compresa una seconda applicazione della stessa bozza.

## Sicurezza: RPG Maker MZ chiuso

La pagina Disegno richiede che **tutte le istanze di RPGMZ.exe siano chiuse**,
anche quelle aperte su altri progetti. La verifica riguarda apertura, caricamento
mappe, modifiche, Annulla/Ripeti, salvataggio e pubblicazione. Se il controllo
dei processi non è disponibile, le operazioni vengono bloccate.

La vista nativa controlla ogni 250 ms e i servizi verificano nuovamente lo stato
ad ogni operazione. Se MZ viene aperto, la pagina si sospende e annulla soltanto
il tratto di anteprima non ancora acquisito dal servizio. Le modifiche già
acquisite e la cronologia restano in memoria. Non si può salvare mentre MZ è
aperto o il suo stato non è verificabile.

Dopo la chiusura compare **Rivalida e riprendi**. Non avviene una ripresa
automatica: si confrontano catalogo dei tileset, albero mappe, impostazioni,
script del motore, registry, bozza e dati pubblicati. Si ricontrollano geometria
e proprietà delle sorgenti e si ricaricano gli eventi. Una modifica al solo
`System.versionId` o alla mappa selezionata nell'editor non crea un conflitto.
La pagina viene ricaricata dopo la verifica per eliminare anche le immagini
in cache, mantenendo sessione, cronologia e vista.

Quando MZ risulta chiuso si può **salvare la sola bozza locale anche prima di
rivalidare**, così un conflitto sulle sorgenti non impedisce di conservare il
lavoro. Disegno e pubblicazione restano bloccati fino alla verifica riuscita.
Una bozza modificata esternamente conserva comunque la protezione contro la
sovrascrittura.

Il servizio usa `ProjectWriteCoordinator`, hash ottimistici e sostituzioni atomiche
per file. Una bozza modificata esternamente non viene sovrascritta. La pubblicazione
verifica nuovamente geometria, proprietà delle sorgenti e versione del database
pubblicato, anche dentro il compilatore finale. Gli eventi e i file MapNNN.json
non vengono riscritti.

Il coordinatore ricontrolla il processo e la politica specifica del disegno
immediatamente prima della sostituzione finale, dopo la validazione del file
temporaneo. Questo restringe la finestra di concorrenza; non impedisce a Windows
di avviare MZ nell'intervallo residuo fra controllo e rinomina. MZ non partecipa
al lock di Studio. Le scritture sono atomiche per file, non per l'intera
pubblicazione: un errore dopo un primo commit può lasciare un insieme parzialmente
aggiornato. Transazione, journal e rollback restano da realizzare.

Modifiche esterne a eventi, note, ombre e Regioni non invalidano il disegno.
Cambiare i tile nativi o le proprietà dei tileset richiede invece riallineare le
sorgenti: la bozza può comunque essere salvata e conservata, mentre la pubblicazione
viene fermata. Il riallineamento guidato che conserva i tile dopo modifiche alla
geometria o ai tileset è una fase successiva.

## Lavoro ancora necessario

1. Pubblicazione dell'intero insieme di file con journal, rollback e ripresa
   dopo interruzione, accompagnata da backup versionati e ripristino.
2. Recupero delle modifiche non salvate dopo crash, con checkpoint e scelta
   esplicita della versione da recuperare.
3. Riallineamento guidato di bozze su mappe ridimensionate o tileset modificati,
   con anteprima dei conflitti e conservazione della cronologia compatibile.
4. Collaudo dell'app WinUI completa e di sessioni prolungate, del Deployment MZ
   con esclusione degli asset inutilizzati e dei plugin reali del progetto;
   misurazione di memoria e prestazioni con molte sorgenti.
5. Strumenti successivi: selezione/copia/incolla di aree, creazione/ridimensionamento
   delle mappe, pennelli ombre e Regioni e parità più completa con Auto Field Type.
   Verifica del flusso fra disegno, illuminazione e collisioni dopo la pubblicazione.

## Verifiche

Test automatici con il progetto Fusion in una copia isolata:

- 256 combinazioni di vicini per i raccordi, pareti/cascate, bordi ciclici,
  cancellazione con riparazione, stampi esatti e pattern rettangolari.
- Sessione C#: cronologia per mappa, salvataggio, riapertura, conflitti, eventi
  aggiornati indipendentemente e blocco della pubblicazione su geometria cambiata.
- Sicurezza C#: MZ aperto all'ingresso e durante il lavoro, blocco anche con
  registry già installato, errore nel controllo dei processi, chiusura senza
  ripresa automatica, rivalidazione delle sorgenti e avvio prima del commit.
- Tab nativa: asterisco, Annulla/Ripeti e salvataggio generale.
- Finestra WinUI/WebView2: sgancio e riaggancio con un solo renderer, stato della
  palette e della camera, cronologia condivisa, cattura alla chiusura e chiusura
  del documento. Il controllo MZ resta attivo fra le due superfici.
- Pagina reale con mouse/tastiera e servizio C# collegato: sette operazioni,
  selezione multipla, Ctrl+Z/Ctrl+Maiusc+Z, contagocce esatto, Esc, salvataggio,
  pubblicazione e riapertura dopo riavvio del servizio. File nativi verificati
  invariati mediante SHA-256.
- Nella stessa pagina: sospensione durante un tratto, conservazione delle
  modifiche precedenti, rifiuto di comandi diretti, ripresa esplicita ed errore
  del controllo dei processi. Il processo è simulato nel solo host di laboratorio.
- Map073 (50×60, riferimento dell'utente) e Map091 (159×200, 31.800 caselle).
- Finestra 1580×1000 e variante compatta 1100×760 senza overflow orizzontale.

La prova sulla mappa grande ha richiesto il bridge **0.1.1**: i fogli PNG più
piccoli dello slot sono ritagliati sullo spazio effettivo, mantenendo trasparente
il resto come nell'atlante MZ. Il confronto GPU con il motore nativo restituisce
zero differenze anche con un foglio parziale.

Comandi principali:

```powershell
dotnet test tests/ZiapStudio.Services.Tests/ZiapStudio.Services.Tests.csproj --filter FullyQualifiedName~MapDrawingTests
dotnet test tests/ZiapStudio.ViewModels.Tests/ZiapStudio.ViewModels.Tests.csproj -p:Platform=x64 --filter FullyQualifiedName~MapDrawingViewModelTests
node tests/map-authoring.checks.cjs
dotnet build tools/ZiapStudio.MapLab/ZiapStudio.MapLab.csproj
node tests/collision-e2e.setup.cjs ../Fusion-Hexella-Dive .codex-temp/map-drawing/project --runtime-copy
dotnet tools/ZiapStudio.MapLab/bin/Debug/net8.0/ZiapStudio.MapLab.dll publish .codex-temp/map-drawing/project 22 .codex-temp/fusion-maps-lab/cells.json
node tests/map-drawing.smoke.mjs
```

Lo smoke test richiede un laboratorio inizializzato con i dati della prima
tranche (Map022, 41 sostituzioni) e una destinazione nuova per la bozza. Usa
`drawing-host` di MapLab per il servizio C# e Chromium per la pagina di produzione;
non è un'automazione dell'interfaccia WinUI completa. Il routing WinUI è coperto
dalla build e dal test della tab.

Schermate e report: `.codex-temp/map-drawing/drawing-map073.png`,
`drawing-compact.png`, `drawing-report.json`. Nessuna mappa di produzione è stata
convertita durante lo sviluppo.

## Prova da qui

Il comando condiviso [Prova da qui](MapPlaytest.md) avvia il gioco dalla casella
scelta con personaggio, direzione e preset di switch e variabili. Include la bozza
dell’editor aperto senza pubblicarla; gli altri editor usano i dati pubblicati.

## Mappe bloccate da modifiche esterne

Se la mappa o un tileset usato cambiano fuori da Disegno (RPG Maker, Git), la barra
sopra la mappa dice cosa è cambiato. **Riallinea il disegno** riapplica i tile
disegnati sulle sorgenti attuali (quelli che non entrano più vengono tolti e
contati); **Scarta il disegno** torna alla mappa di RPG Maker, dopo una conferma.
Entrambi copiano prima la voce in `.ziap/backups/maps/`; poi va salvata la bozza.
Una voce senza tile si riallinea da sola. Se un tileset è cambiato per più mappe
già applicate, riallineale tutte prima di **Applica nel gioco**.

## Scheda «Eventi»: prefabbricati

Accanto a Palette e Biblioteca. Mentre è aperta, i clic sulla mappa lavorano sui prefabbricati e non sui tile.

- **Hookshot** (bersaglio del rampino): evento con grafica `$Tool_Stake` e commento `CGMZDT hookshot`. Si posa con un
  clic, si sposta trascinandolo, si regolano nome, quota (in `traversal.json`) e interruttore di comparsa. Il cerchio è la
  portata letta dai parametri di `CGMZ_DungeonTools`. Vengono elencati anche quelli creati in RPG Maker.
- **Schede:** come quelle degli stampi, con la grafica dell’evento; gli eventi «passo-passo» sono animati nella scheda e
  sulla mappa (spunta «Animazioni»). I nuovi Hookshot nascono animati.
- **Risonanza Psichica** (FHD): terminale che apre un rompicapo e, risolto, attiva il Self Switch di un altro evento.
  Catalogo, editor visuale, generazione e prova sono nella stessa scheda: vedi
  [PsychicResonanceEditor.md](PsychicResonanceEditor.md). Disattivato, con il motivo, se il progetto non ha il plugin.
- **È l’unica scrittura di Disegno in `MapNNN.json`:** cambia solo l’elemento di quell’evento, subito (non è una bozza),
  con RPG Maker chiuso. Annulla e Ripeti valgono anche per questi passi.
- Eventi con più pagine: condizioni ed eliminazione restano a RPG Maker; con altri comandi non si eliminano da qui.
