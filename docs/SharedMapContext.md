# Contesto mappa condiviso

Disegno, Illuminazione, Collisioni e Story & Events condividono un contesto di
lavoro nella sessione di Studio. Il comando **Continua in…** nei tre editor
grafici apre lo strumento scelto sulla stessa mappa; Story espone direttamente
i pulsanti Disegno, Illuminazione e Collisioni. Gli strumenti non disponibili
nel progetto sono esclusi dal menu.

Anche selezionando una delle schede già aperte viene trasferito l'ultimo
contesto dello strumento lasciato. Non è necessario salvare o pubblicare una
bozza per cambiare editor.

## Cosa viene mantenuto

- ID della mappa, centro osservato e zoom effettivo.
- Punto di interesse e area selezionata, oppure evento e pagina quando noti.
- Switch, variabili, Self Switch, ora, stato delle luci e personaggio dello
  scenario di anteprima; posizione e direzione del giocatore.
- I campi di scenario specifici di uno strumento, come abilità e variante
  tileset, vengono conservati anche quando un altro editor non li espone.

Il centro e il punto sono espressi in coordinate della mappa, anche frazionarie,
con il centro della prima casella in `(0.5, 0.5)`. Disegno e Collisioni convertono
la loro camera; Illuminazione converte il display MZ e lo spostamento del canvas.
Il campo di zoom comune va dal 4% al 2400%. Illuminazione conserva i propri
vincoli sui bordi: il punto resta identificato dal marcatore anche dove il
renderer deve adattare il centro per non mostrare spazio oltre la mappa.

Un riquadro verde acqua identifica l'area o il punto condiviso. In Disegno si
conserva la selezione di caselle; in Collisioni si può partire anche da una forma
o da una casella ispezionata. Quando è noto un evento, gli altri strumenti
selezionano la sua sorgente compatibile senza aggiungere luci o collisioni.

## Story e il punto osservato

Story mostra mappa, punto, zoom e riepilogo dello scenario ricevuto. Un evento
esplicito porta alla relativa pagina. Altrimenti, se nell'area c'è un solo evento,
lo seleziona; se ci sono più eventi li propone come pulsanti, senza scegliere
arbitrariamente. Senza eventi nell'area, il contesto rimane disponibile e la
timeline non mostra un evento lontano come se fosse il ponte selezionato.

Cambiare pagina dello stesso evento mantiene area e camera. Selezionare un altro
evento sposta il punto di interesse alle sue coordinate, conservando lo zoom.
Un Common Event può essere consultato mantenendo la mappa da cui si proveniva.

## Scenari e bozze

I contesti sono isolati per percorso di progetto e ID mappa. Disegno e Story
conservano i campi di scenario che non modificano. I valori OFF e zero sono
espliciti; un dizionario vuoto cancella i relativi override. I Self Switch vengono
normalizzati fra i formati usati dai due renderer e restano circoscritti alla
mappa corretta.

Il personaggio scelto viene usato anche nell'anteprima, mantenendo i dati iniziali
del database. I campi scenario di Illuminazione digitati ma non ancora applicati
restano una bozza locale: non sostituiscono lo scenario attivo passato agli altri
strumenti. Al ritorno sono riproposti con un'indicazione **Campi non applicati
conservati**. **Applica stato** usa esplicitamente quei campi.

Bozze grafiche, cronologia, pennello, appunti e anteprime di incolla rimangono nel
proprio editor. Il contesto non fonde i dati non pubblicati fra strumenti e non
scrive mappe native, punto iniziale o salvataggi del gioco. Le normali protezioni
di Disegno e Collisioni restano attive.

Staccare o ricreare lo stesso renderer ripristina la vista privata e il centro
osservato, senza riapplicare lo scenario sopra i campi ancora in modifica. Il
passaggio a uno strumento diverso applica invece il contesto ricevuto. Richieste
ravvicinate usano una revisione: una conferma vecchia non cancella una richiesta
più recente e messaggi tardivi del renderer non sovrascrivono un contesto in
attesa.

Il contesto comune vive nella sessione di Studio. Le bozze salvate continuano a
usare i propri file; non viene introdotto un nuovo file di configurazione nel
progetto.

Illuminazione riceve dal desktop l'effettiva presenza di
`data/fusion/maps.json` a ogni caricamento della mappa. Se il database opzionale
è assente usa direttamente i dati RPG Maker, anche applicando uno scenario.
Questo evita l'errore `Failed to fetch` dei file assenti negli host virtuali di
WebView2. Se il database è presente, resta attiva la normale validazione delle
mappe estese: un file non valido non viene ignorato.

## Verifica

- `MapContextTests`: camera frazionaria, zoom, selezione, scenario, OFF/zero,
  Self Switch e isolamento tra mappe e progetti.
- Test dei view model: revisione/acknowledgment, mappa e strumenti disponibili,
  selezione del ponte in Story e assenza di eventi nell'area.
- `map-context.smoke.mjs`: pagina reale e coordinatore C#, percorso
  Disegno → Illuminazione → Collisioni → Illuminazione → Disegno, incluso
  personaggio, campi scenario non applicati, ricreazione del renderer,
  navigazioni ravvicinate, bozza grafica intatta e hash dei file nativi invariati.
- Smoke test dei singoli editor: appunti e incolla multilivello, finestre
  separate, condizioni/eventi luce, sorgenti di collisione e cronologia.
- `LightingContextUiSmoke`: WebView2 nativo, comando Continua in… da Collisioni
  a Illuminazione sulla mappa 42 senza database opzionale, conferma del
  contesto, applicazione di uno scenario e hash dei file nativi invariati.
  Build con `-p:ZiapUiSmokeTest=true`, avvio con `--lighting-context-smoke` e
  `ZIAP_LIGHTING_CONTEXT_PROJECT` impostato a una fixture isolata creata con
  `collision-e2e.setup.cjs <originale> <fixture> --webview --lighting-context`.
