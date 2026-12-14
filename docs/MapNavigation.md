# Inquadratura, misure e segnalibri

**Misure e punti** apre un pannello condiviso da Disegno, Illuminazione e
Collisioni. Le schede **Vista**, **Righello** e **Segnalibri** mantengono gli
strumenti accessibili senza occupare tutta la mappa. Chiudere il pannello non
cancella l'overlay o una misura completata.

La casella scelta è indicata dalle coordinate X/Y e dal marcatore **P**. Si può
scegliere con un clic sulla mappa, digitare le coordinate, usare il punto
osservato o copiare la posizione del personaggio dello scenario. Questo non
sposta il personaggio della prova e non modifica lo scenario.

## Inquadratura di gioco

Il riquadro usa la risoluzione logica in `System.json` e la dimensione dei tile,
con il comportamento della camera RPG Maker MZ standard: posizione centrata
sulla casella scelta, limiti ai bordi, centratura delle mappe più piccole dello
schermo e wrapping nelle mappe cicliche. Eventuali plugin di camera, zoom,
shake o coperture HUD vanno verificati nel playtest.

Nel progetto Fusion la risoluzione è 1920 × 1080: con tile da 48 px il riquadro
misura **40 × 22,5 caselle**. Le dimensioni non dipendono dallo zoom dell'editor
né dalla dimensione della sua finestra.

**Centra sul punto** porta la camera dell'editor alla casella scelta.
**Adatta inquadratura** adatta il riquadro allo spazio visibile: mantiene
separati il punto del personaggio e il centro del riquadro, anche ai bordi.

## Righello

**Misura due punti** accetta due clic oppure un trascinamento. Durante la scelta
i clic sinistri sono riservati al righello; non dipingono tile, luci o collisioni.
Rotellina e tasto centrale continuano a navigare. **Esc** termina la scelta.

Il riepilogo distingue:

- differenze X/Y fra i centri delle caselle;
- ingombro del rettangolo, comprese entrambe le caselle estreme;
- distanza in linea retta, in caselle e pixel logici;
- numero geometrico di passi su una griglia a quattro o otto direzioni.

Per esempio, una differenza di 3 caselle in X e 4 in Y corrisponde a una linea
di 5 caselle, 240 px con tile da 48, 7 passi a quattro direzioni e un ingombro
di 4 × 5 caselle. Questo evita di confondere la larghezza di un corridoio con
la distanza fra i centri delle caselle estreme.

**Via più breve sulle mappe cicliche** considera gli attraversamenti dei bordi.
Il righello non calcola percorsi, raggiungibilità o collisioni. La misura può
essere nascosta o cancellata senza modificare la mappa.

## Segnalibri

Un segnalibro conserva mappa, casella e zoom dell'editor, con nome, categoria e
nota. Le categorie suggerite sono Ingresso, Arena e Da rifinire; si possono
scrivere categorie personalizzate. La ricerca considera nome, categoria, nota,
nome mappa e ID. L'elenco può mostrare la mappa corrente o l'intero progetto.

Il pulsante con il nome del segnalibro apre il punto, anche su un'altra mappa.
Il passaggio usa il protocollo del contesto mappa condiviso: conserva le bozze
e usa revisioni e conferme per il caricamento. Gli scenari delle mappe già
visitate restano distinti; il segnalibro non contiene preset di switch o
variabili e non sostituisce implicitamente quelli della mappa di destinazione.

**Modifica** cambia nome, categoria e nota conservando il punto originale.
**Usa punto attuale** permette di riposizionare esplicitamente un segnalibro.
Le coordinate fuori mappa o le mappe mancanti disabilitano il salto e mostrano
il motivo, conservando il segnalibro per poterlo correggere. Un cambiamento delle
dimensioni della mappa viene indicato anche quando il punto è ancora valido.
La rimozione richiede una conferma nel pannello e cancella solo il segnalibro.

I dati persistenti sono in `.ziap/map-navigation.json`, schema
`ziap.map-navigation/v1`. Le scritture passano per `ProjectWriteCoordinator`,
con hash SHA-256 e sostituzione atomica. Un conflitto fra editor mantiene i
campi digitati; ricaricare l'elenco non li scarta. Un file non valido viene
conservato e non può essere sovrascritto dal pannello. Sono ammessi al massimo
500 segnalibri e 1 MB di metadata.

Inquadratura, misure, scheda attiva e campi non salvati appartengono alla
sessione dello strumento e sopravvivono alla ricreazione del renderer. I
segnalibri salvati sono invece condivisi e disponibili dopo il riavvio di
Studio. Non vengono modificati mappe native, punto iniziale del gioco,
database, file dei plugin o salvataggi.

## Verifiche

- `MapNavigationTests`: persistenza, limiti, conflitti, scritture concorrenti,
  metadata sconosciuti, file non validi, mappe ridimensionate/mancanti e hash
  nativi invariati.
- `MapContextEndpointTests`: salti fra mappe, scenari separati, OFF/zero,
  revisione e conferma del contesto.
- `map-navigation.checks.cjs`: inquadratura MZ, bordi, mappe piccole/cicliche,
  distanze e ingombri inclusivi.
- `map-navigation.smoke.mjs`: tre renderer reali e servizio C#, Map091
  159 × 200, overlay verificato sui pixel, righello con trascinamento, salti
  fra mappe, zoom, bozze intatte, conflitti e ricreazione dei renderer.
- Regressioni di Illuminazione, Collisioni e contesto mappa condiviso.
