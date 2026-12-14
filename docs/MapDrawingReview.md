# Controllo visivo delle modifiche in Disegno

Il pulsante **Confronta** apre il controllo delle tre versioni mantenendo centro,
zoom e selezione della mappa:

- **Originale**: i tile nativi di `data/MapXXX.json`, livelli 1–4. Applicare un
  disegno di Studio non cambia questo file.
- **Bozza**: il disegno corrente, incluse le modifiche non ancora salvate.
- **Applicato**: l'ultima versione letta da `data/fusion/maps.json`, aggiornata
  dopo la pubblicazione. Se la mappa non ha estensioni applicate, coincide con
  l'originale nativo.

Originale e Applicato sono viste di sola lettura. Pennelli, incolla, cronologia,
pubblicazione e prova dal punto corrente sono disabilitati finché non si torna
a Bozza. Selezione, copia dell'area visualizzata, navigazione e ripristino
dall'originale restano disponibili. Chiudere Confronta torna a Bozza.

## Celle cambiate

**Celle cambiate della bozza** confronta sempre la bozza con la base scelta in
**Rispetto a**, indipendentemente dalla versione attualmente visualizzata.
I colori indicano aggiunte, rimozioni e sostituzioni; più tipi di variazione su
livelli della stessa casella sono rappresentati come sostituzione.

Il riepilogo conta caselle distinte, singoli tile modificati e variazioni per
livello. I livelli nascosti sono esclusi. Rientrano nel confronto anche cambi di
tileset sorgente e forme autotile, senza confondere un ID locale di un tileset
con lo stesso numero di un altro. **Prossima modifica** scorre le caselle
modificate spostando solo la camera.

Aprire il confronto, cambiare versione e attivare l'overlay non modifica i tile,
la cronologia, il flag di bozza modificata o i file del progetto. Anche la
modalità di confronto e i suoi filtri sopravvivono alla ricreazione del renderer.

## Ripristinare un'area

Selezionare un rettangolo con **Seleziona area**, scegliere i livelli nella
barra della selezione e premere **Ripristina originale**. Il pulsante indica il
numero di tile che cambieranno. Si usano solo i livelli selezionati e visibili,
anche quando si sta osservando Originale o Applicato.

Il desktop legge i riferimenti dalla propria copia nativa della mappa, verifica
rettangolo, livelli e revisione, quindi applica una sola operazione alla bozza.
Sono ripristinati anche i tile vuoti e le forme autotile esatte. Non vengono
raccordati automaticamente i vicini fuori dalla selezione.

Livelli esclusi, tile esterni al rettangolo, eventi, ombre e Regioni rimangono
invariati. L'operazione non usa né cancella gli appunti e non considera
**Ignora tile vuoti**, che appartiene all'incolla. Si può annullare o ripetere
l'intero ripristino con un solo comando. Non salva o pubblica implicitamente.

## Sorgenti e pubblicazione

Il confronto Applicato conserva una copia distinta dalla bozza. **Salva bozza**
non aggiorna questa base. Ogni mappa effettivamente pubblicata aggiorna invece
la copia applicata, anche se una successiva mappa della stessa pubblicazione
dovesse fallire.

Un database applicato non valido o riferito a geometria/proprietà tileset
diverse rende indisponibile la relativa vista e mostra il motivo; non viene
sostituito silenziosamente da un'altra versione. La bozza resta separata.
Le modifiche esterne continuano a seguire le normali verifiche di sorgenti e
rivalidazione di Disegno.

## Verifiche

- `MapDrawingTests`: separazione e aggiornamento della versione applicata,
  copie indipendenti, ripristino esatto e annullabile, livelli esclusi, celle
  esterne, sorgenti non valide e revisioni non più correnti.
- `map-authoring.checks.cjs`: confronti fra riferimenti di tileset diversi,
  aggiunte/rimozioni, aggregazione fra livelli e nessuna mutazione durante
  l'analisi.
- `map-review.smoke.mjs`: pagina reale e servizio C#, tre versioni renderizzate,
  differenza effettiva dei pixel dell'overlay, camera invariata, ripristino
  filtrato con Annulla/Ripeti, salvataggio/pubblicazione, ricreazione del
  renderer e hash delle mappe native e del database tileset invariati.
- `map-drawing.smoke.mjs`: regressione dei pennelli, appunti multilivello,
  biblioteca, pubblicazione, finestre separate e protezioni RPG Maker.
