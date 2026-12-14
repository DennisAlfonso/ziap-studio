# Analisi del disegno e della cancellazione in Auto

L'analisi conferma difetti di logica riproducibili nell'editor Disegno. In
particolare, un singolo trascinamento della gomma può cancellare più livelli della
stessa casella fino al terreno. Il risultato viene accettato dalla sessione C#,
salvato nella bozza e pubblicato nel gioco: il buco può essere un dato reale,
non soltanto un errore dell'anteprima.

Questa analisi non modifica il comportamento dell'applicazione. Le riproduzioni
usano mappe sintetiche isolate; nessuna mappa del progetto Fusion viene scritta.
Non identifica retroattivamente le caselle della sessione segnalata dall'utente.

## Ambito e riferimenti

- Studio: HEAD `c1bd3b7`; i file JavaScript dell'editor non hanno modifiche locali.
- Motore letto da Fusion: HEAD `5b04f2d`, `js/rmmz_core.js`.
- Input e anteprima: `drawing-editor.js`, in particolare `preview`, `pick` e i
  gestori `pointerdown`, `pointermove`, `pointerup`.
- Scelta del livello e operazioni: `map-authoring.js`, `Model.layer`,
  `paintCells`, `fill`, `line`.
- Acquisizione, cronologia e normalizzazione: `MapDrawingSession.cs`.
- Confronto delle convenzioni con il
  [manuale ufficiale MZ, Editing Map Designs](https://rpgmakerofficial.com/product/MZ_help-en/01_07_01.html).

Le indicazioni `z0`–`z3` qui sotto corrispondono ai pulsanti **1 · Fondo**,
**2 · Terreno**, **3 · Oggetti**, **4 · Dettagli**. I quattro livelli logici
non coincidono con i due piani di rendering sopra/sotto i personaggi.

## Risultati

| Caso | Risultato attuale verificato | Conseguenza |
| --- | --- | --- |
| Gomma Auto, trascinamento | La stessa casella può essere cancellata più volte su livelli diversi | Perdita involontaria del terreno nella bozza |
| Pennello 2×2, spostamento di una casella | Le impronte sovrapposte possono raggiungere tre volte la stessa destinazione | Buco anche con un movimento molto breve |
| Frequenza degli eventi del mouse | Un percorso con punti intermedi può cancellare più livelli dello stesso percorso con meno eventi | Risultato dipendente dal campionamento dell'input |
| Clic su una sovrapposizione con ★ | Si cancella il livello numericamente più alto, anche se sta sotto al tile ★ | Il componente osservato sembra non cancellarsi |
| Livello nascosto | Il controllo iniziale non protegge tutte le celle e i successivi aggiornamenti del tratto | Modifiche a livelli che l'utente non vede |
| Trasparente B0 in Auto | Viene trattato come la gomma generica, con discesa fino a z0 | Può cancellare il terreno; non svuota entrambi i livelli superiori |
| Ridisegno dell'oggetto inferiore | Se il tile è già in z2, resta lì anche quando z3 contiene un altro oggetto | Ridisegnarlo non lo porta sopra come suggerisce il gesto |
| Riempimento Auto di oggetti | L'area viene cercata nel livello di inserimento, eventualmente vuoto | Può riempire tutta la mappa invece dell'isola cliccata |

## 1. Perché la gomma può scavare fino al fondo

`pointerdown` memorizza la fotografia iniziale del tratto (`stroke.before`) e
chiama immediatamente `preview`. Ogni movimento successivo esegue:

```js
state.model.paint(author.line(stroke.last, point), brush, 'auto', { erase: true });
```

`line` comprende entrambi gli estremi: l'ultima casella dell'aggiornamento
precedente viene quindi scritta nuovamente. Le impronte dei pennelli grandi
producono ulteriori sovrapposizioni. La scelta del livello avviene a ogni
scrittura, leggendo il modello già modificato: da z3 si scende a z2, poi a z1/z0.
`stroke.before` è usato per Annulla, ma non per stabilizzare il bersaglio.

Riproduzione nella pagina di produzione, con eventi mouse e servizio C# reali:

| Fase dello stesso gesto | z0 | z1 | z2 | z3 |
| --- | --- | --- | --- | --- |
| Prima del clic | terreno 1536 | 0 | oggetto 3 | oggetto 4 |
| Pressione su (2,2) | terreno 1536 | 0 | oggetto 3 | 0 |
| Movimento a (3,2), osservando ancora (2,2) | terreno 1536 | 0 | 0 | 0 |
| Ritorno a (2,2), senza rilasciare | 0 | 0 | 0 | 0 |

Il delta finale contiene anche `[2,2,0,1,0]`: cancellazione esplicita del fondo.
Rimuovere soltanto l'estremo iniziale da `line` non basta: rimangono i ritorni
sulle celle e le sovrapposizioni fra impronte.

È riprodotto anche il difetto di campionamento: sulla stessa riga, un movimento
diretto da x0 a x3 toglie un oggetto dalla casella intermedia x1; aggiungendo
eventi a x1 e x2 ne toglie due. Con pennello 2×2 basta un avanzamento di una
casella per cancellare anche il terreno di una destinazione sovrapposta.

## 2. Perché un clic singolo può sembrare inefficace

Il renderer MZ instrada ogni tile nel piano inferiore o superiore usando il
flag ★ (`0x10`), poi disegna entrambi i piani. Il piano superiore viene dopo
quello inferiore. Di conseguenza un tile ★ in z2 può coprire un tile normale
in z3. La convenzione è descritta anche nel manuale ufficiale.

La gomma Auto scansiona invece z3 → z0 senza consultare i flag. In una casella
con z2 = tile 1 ★ e z3 = tile 2 normale, il renderer nativo produce l'ordine
`terreno, tile 2, tile 1`; il primo clic cancella tile 2 e lascia il tile 1
visibile. Questa discrepanza è confermata sia invocando i metodi nativi MZ sia
cliccando nella pagina reale. Anche il contagocce Auto usa l'ordine numerico:
la recente correzione della scheda A–E non risolve questa scelta del bersaglio.

Un ID nonzero con grafica completamente trasparente viene inoltre considerato
occupato. Può spiegare altri clic senza un effetto visibile, ma non va scartato
automaticamente: potrebbe contenere proprietà intenzionali. Non è stato
attribuito a uno specifico tile della sessione dell'utente.

## 3. Visibilità: protezione applicata solo all'inizio

`canDraw` lascia passare Auto. Il gestore `pointerdown` controlla la visibilità
del livello previsto soltanto sulla casella di ancoraggio, con il primo tile
del pennello. `paintCells` non riceve la maschera dei livelli visibili.

La riproduzione parte con z3 visibile e z2 nascosto. Il clic cancella z3;
al movimento successivo, la casella iniziale viene riprocessata e viene
cancellato anche z2 nascosto. La medesima lacuna riguarda le altre celle di
uno stampo e le destinazioni attraversate dopo il clic iniziale. Occorre
applicare una politica per ogni destinazione, non soltanto mostrare un avviso
all'inizio del gesto.

## 4. Trasparente B0 e riordino degli oggetti

Il manuale MZ assegna al trasparente in alto a sinistra di B la cancellazione
di tutti i tile superiori. Il modello attuale accomuna `ref[1] === 0` e
`erase === true`: cerca un solo livello nonzero, compreso il terreno.

Due riproduzioni con la matita, un clic e B0 selezionato:

- con z2 e z3 occupati viene cancellato soltanto z3;
- su una casella con il solo terreno viene cancellato z0. Confermato anche nella
  pagina reale e nella bozza riaperta.

La gomma esplicita di Studio è una funzionalità aggiunta: il suo comportamento
va definito separatamente dalla semantica del tile B0. Per conservare un gesto
prevedibile, la proposta è una rimozione per casella per tratto; B0 deve invece
seguire le convenzioni di pulizia degli oggetti superiori.

Esiste una seconda differenza nelle sovrapposizioni B–E: con tile normale 3 in
z2 e tile normale 4 in z3, disegnare nuovamente 3 lascia `[3,4]`. La condizione
`equal(z2, ref)` lo riscrive in z2 e non esegue la promozione. Secondo la regola
del terzo tile documentata da MZ, il risultato dovrebbe essere `[4,3]`; la
protezione contro una promozione inutile riguarda il tile già in cima.

## 5. Il riempimento sceglie l'area dopo il livello di inserimento

`fill` usa `layer(x,y,nuovoTile,'auto')` prima di individuare il materiale
dell'area da sostituire. Con un'isola di 2×2 oggetti 3 in z2 e z3 vuoto su una
mappa 6×6, riempire l'isola con oggetto 4 sceglie z3. Il materiale cercato diventa
lo zero di z3: sono connesse tutte le 36 caselle, quindi vengono riempite tutte.

La riproduzione è sul modello di produzione. Non è una ricostruzione delle
regole private dell'editor MZ: dimostra che nel nostro editor l'area segue un
livello diverso da quello dell'oggetto cliccato. Il manuale descrive il
riempimento come propagazione sulle celle connesse dello stesso tipo a partire
dalla posizione scelta. Bisogna definire esplicitamente come selezionare la
sorgente del riempimento in Auto, prima di decidere dove inserire i risultati.

## Comportamenti corretti e limiti già previsti

- **Annulla/Ripeti:** nella pagina collegata alla sessione C#, Annulla ripristina
  l'intero stato precedente al tratto, inclusi gli aggiornamenti dei vicini;
  Ripeti ricrea lo stesso delta. Il problema nasce prima dell'acquisizione C#.
- **Salvataggio e pubblicazione:** la cancellazione viene conservata
  correttamente come zero nella bozza e nel database runtime. Sono stati
  verificati riavvio sia del renderer sia del servizio e hash invariati di
  `Map001.json` e `Tilesets.json` nel laboratorio. Non serve cambiare il formato
  dei dati per correggere la scelta del bersaglio.
- **Livello manuale:** passaggi ripetuti della gomma su z3 non scendono a z2 o
  z0. Rimane possibile cancellare intenzionalmente il fondo selezionando z0.
- **Cancellare non equivale a ripristinare il nativo:** uno zero in bozza
  sostituisce il tile nativo con il vuoto. Eliminare l'override avrebbe un altro
  significato. Ridisegnare il terreno riempie quel vuoto e ricalcola i raccordi;
  questo spiega perché ricostruendo la zona il buco scompare.
- **Maiusc:** disabilita intenzionalmente il ricalcolo dei raccordi. Uno stampo
  esatto conserva la sua forma; discontinuità in quel caso non dimostrano lo
  stesso difetto della gomma Auto.
- **Raccordi:** superano le verifiche esistenti di pavimenti, pareti, cascate,
  bordi ciclici e separazione fra tileset. Le correzioni speciali dell'Auto Field
  Type sono già dichiarate incomplete. Non è stata dimostrata un'assenza di ogni
  possibile problema grafico: sono state isolate queste cause logiche concrete.

## Correzione consigliata e criteri di verifica

1. **Stabilizzare la gomma per tratto.** Risolvere una volta per ogni casella il
   bersaglio sullo stato iniziale; cancellarlo al massimo una volta nel gesto.
   Non fissare un unico z per tutta la mappa: caselle diverse hanno pile diverse.
   Coprire percorso ripassato, estremi inclusivi e stampi sovrapposti.
2. **Condividere la scelta del tile osservato.** Gomma e contagocce devono usare
   la stessa risoluzione di livelli visibili e piani ★. La scelta deve restare
   una politica di editing esplicita, senza ignorare arbitrariamente tile con
   grafica trasparente o proprietà particolari.
3. **Proteggere ogni destinazione nascosta.** Applicare la stessa regola durante
   clic, trascinamenti, stampi, forme e riempimenti, comprese le promozioni fra
   z2/z3 e gli aggiornamenti indiretti. Non modificare livelli nascosti per
   aggirare un bersaglio visibile.
4. **Separare B0 dalla gomma.** In Auto B0 pulisce gli oggetti superiori senza
   raggiungere il fondo; in manuale ogni strumento modifica soltanto il livello
   scelto. Correggere anche la promozione del tile inferiore ridisegnato.
5. **Stabilizzare il dominio del riempimento.** Determinare sorgente, materiale
   connesso e area sullo stato iniziale, separatamente dalla scelta dei livelli
   di destinazione. Coprire oggetti, terreni, sorgenti diverse e mappe cicliche.
6. **Aggiungere regressioni prima della correzione.** Il vecchio insieme di test
   non riproduce questi gesti. I nuovi test devono fallire sui comportamenti
   descritti e verificare sia modello sia pagina con host C#, Annulla/Ripeti,
   salvataggio, pubblicazione e riapertura.

Non è consigliabile aggiungere una riparazione automatica dei buchi nel runtime:
il vuoto può essere intenzionale. La correzione appartiene alla pianificazione
delle operazioni nell'editor. Un eventuale comando **Ripristina dalla mappa
nativa** deve essere distinto dalla gomma e annullabile.

## Verifiche eseguite e artefatti locali

- `node tests/map-authoring.checks.cjs`: superato, incluse 256 combinazioni dei
  vicini. Non copre i casi di regressione descritti sopra.
- Test C# `MapDrawingTests`: **18 superati, 0 falliti**.
- Build MapLab: **0 errori, 0 avvisi**.
- Diagnostica del modello: otto casi confermati e tre controlli superati.
- Pagina di produzione in Chromium con input mouse e servizio C# reale:
  erosione durante un gesto, clic con ★, clic B0, Annulla/Ripeti, salvataggio,
  pubblicazione e riapertura dopo riavvio; nessuna eccezione JavaScript.

Gli script diagnostici fotografano i difetti attuali: non sono test permanenti
che sanciscono quei risultati come comportamento desiderato. Gli artefatti sono
in `.codex-temp/map-drawing-auto-audit/`, esclusa da Git:

- `audit.cjs` e `model-report.json`: prove sul modello e routing nativo MZ;
- `setup.cjs`, `browser-body.txt`, `browser-audit.mjs`: fixture sintetica e prova
  della pagina reale, adattata dall'harness `tests/map-drawing.smoke.mjs`;
- `browser-report.json`, `after-reopen.png`: risultati e schermata dopo riapertura;
- `project/`: solo progetto sintetico di laboratorio, con bozza e pubblicazione.

La prima inizializzazione della fixture richiede una cartella di destinazione
nuova. Le prove non avviano l'editor RPG Maker MZ; il solo host di laboratorio
usa il provider di processo simulato già previsto da MapLab.

Fino alla correzione, usare i livelli manuali per cancellazioni controllate.
In caso di buco inatteso, Annulla permette di recuperare l'intero tratto finché
la sua cronologia è ancora disponibile. La cronologia non sopravvive alla
chiusura della sessione; ridisegnare a tentativi può aggiungere ulteriori
modifiche sopra la cancellazione iniziale.
