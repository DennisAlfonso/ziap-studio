# Palette Regioni condivisa

La scheda **Regioni** di World e il pulsante **Regioni…** in Disegno,
Illuminazione e Collisioni usano la stessa palette e lo stesso registry di
progetto: `.ziap/world/regions.json`.

Per ciascun ID da 1 a 255 si possono salvare nome, colore, descrizione,
categoria, responsabile, stato **ID riservato** e sistemi annotati dal designer.
Lo zero indica nessuna Regione e rimane di sola lettura. I colori iniziali sono
deterministici: lo stesso ID ha lo stesso colore in tutti gli strumenti, anche
prima di essere registrato.

La ricerca comprende ID, nome, descrizione, categoria, responsabile e sistemi.
I filtri mostrano tutti gli ID, quelli nella mappa corrente, le Regioni
registrate/con usi rilevati, quelle da registrare o quelle riservate.
**Proponi ID senza usi rilevati** esclude definizioni esistenti, caselle e
riferimenti configurati, inclusi quelli di plugin disattivati. Non garantisce
l'assenza di riferimenti in script arbitrari.

## Dove sono usate

La palette distingue le annotazioni manuali dai riferimenti rilevati nei file
salvati. Questi ultimi riportano sistema, sorgente e, quando disponibile,
mappa/evento/pagina/comando:

- Layer Regioni delle mappe native (`data`, livello 5), con conteggio e prima
  coordinata per ogni mappa; nomi da `MapInfos.json`.
- Limitazioni `regionSet` degli incontri RPG Maker MZ.
- Parametri plugin esplicitamente riferiti a Regioni, comprese strutture JSON
  annidate; regole OcRam di passabilità e regole Alpha ABS di visione.
- Comandi Community Lighting `tileLight` per Regioni, in eventi mappa e Common
  Events. I comandi sono configurazioni condizionali, non una conferma di
  esecuzione. I comandi MV legacy sono indicati come inattivi.
- `noPassRegions` delle abilità Alpha ABS.
- `regionId` nei posizionamenti di `FusionArenas.json` e `FusionEncounters.json`.

I plugin disattivati sono indicati esplicitamente. Script, valori dinamici e
formati non riconosciuti richiedono annotazioni manuali. I file non leggibili
producono avvisi: un elenco vuoto non costituisce una verifica di ID libero.
Gli usi globali derivano dai file salvati; il conteggio nella vista corrente
legge invece anche le modifiche della mappa aperta nello strumento.

## Uso negli editor

La casella **Regioni** mostra un overlay con colori e ID. **Evidenzia nella
mappa** limita l'overlay all'ID scelto; riattivare la casella mostra di nuovo
tutte le Regioni. L'overlay segue la camera e non intercetta i gesti del
pennello. Disegno e Illuminazione rispettano il wrapping delle mappe cicliche;
Collisioni continua a visualizzare un singolo periodo della mappa.

In Illuminazione, **Usa per una luce Regione** seleziona una regola locale già
presente oppure apre la creazione con quell'ID. Il comando non crea una luce o
dipinge caselle prima della conferma. Selettori, elenco regole e ispettore tile
mostrano i nomi del registry; la scelta automatica per una nuova luce esclude
gli ID già registrati o con usi rilevati. Il pennello e la gomma esistenti
mantengono le protezioni delle Regioni già assegnate.

In Collisioni anche l'ispettore della casella mostra il nome della Regione.

## Salvataggio e campi in modifica

**Salva definizione** salva solo i metadata. **Rimuovi definizione** richiede
una conferma nella palette e rimuove solo la voce del registry: caselle,
incontri, luci e parametri plugin mantengono lo stesso ID.

Il formato rimane compatibile con il registry precedente, un oggetto
indicizzato per ID. Le proprietà sconosciute delle voci esistenti vengono
conservate durante la modifica. Non vengono rinumerati ID né riscritti file
nativi RPG Maker o configurazioni di gioco.

Le scritture passano per `ProjectWriteCoordinator`, con confronto SHA-256 e
sostituzione atomica. Se un altro editor cambia il file, il salvataggio segnala
il conflitto e mantiene i campi digitati; **Ricarica registry e usi** aggiorna
la sorgente senza scartare quei campi. Un registry non valido viene mostrato
con un avviso e non può essere sovrascritto dalla palette.

I campi non salvati sono separati per ID e restano nella sessione dello
strumento, anche ricreando il renderer o passando ad altre schede. **Scarta
campi** torna alla definizione letta dal registry. Il cambio di strumento non
pubblica implicitamente questi campi.

## Verifiche

- `RegionRegistryTests`: sorgenti reali, strutture plugin annidate, assenza di
  falsi riferimenti per la dimensione del font, registry legacy, proprietà
  sconosciute, conflitti, scritture concorrenti, ID zero e file non validi.
- `region-palette.smoke.mjs`: renderer dei tre editor e frontend World con il
  vero servizio C#, salvataggio/conflitto/rimozione metadata, selezione nelle
  luci, overlay, campi conservati al cambio di strumento e hash nativi invariati.
- Smoke test Illuminazione, Collisioni e contesto mappa condiviso.
