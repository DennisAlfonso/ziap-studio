# Quote (Fusion Traversal)

Voce **Quote** nel Project Explorer, presente quando il progetto ha `ZDP_FusionTraversal.js`. Scrive
`data/fusion/traversal.json` (schema `fhd.traversal/v1`), letto nel gioco da `FHD_TraversalMaps`.
Le mappe RPG Maker sono in sola lettura.

## Uso

1. Scegliere la mappa; se non ha quote, **Comincia: tutta la mappa a quota 0** e poi ritagliare il suolo
   (nel vuoto non deve esserci superficie).
2. **＋ Superficie**, **＋ Rampa**, **＋ Parete**: trascinare sulla mappa (Maiusc: mezze caselle). La quota nuova è nella
   barra; 48 pixel = una casella.
3. **Parete sotto** chiude una piattaforma dal basso. Dove arriva una rampa va ritirata di mezza casella.
4. **Eventi**: clic su un evento per dargli la quota.
5. **＋ Caduta**: trascinare sul vuoto, scegliere la mappa d'arrivo e il rettangolo dove si atterra. **Sicuro**: dove si
   torna se non c'è un punto migliore. I pali del rampino (commento `CGMZDT hookshot`) si vedono come rombi.
6. **Salva**, poi **▶ Prova da qui**.

Il riquadro tratteggiato sopra una piattaforma indica dove vanno disegnati i suoi tile (livelli 3 e 4 di RPG Maker).
La mappa deve avere la nota `<fusionTraversal:on>`: la pagina avvisa se manca, va aggiunta in RPG Maker.

## Scrittura

Passa da `ProjectWriteCoordinator` con confronto SHA-256: un file cambiato fuori da Studio non viene sovrascritto.
Le altre mappe e i campi sconosciuti sono conservati; un elemento per riga.

## Verifica

- `dotnet test tests/ZiapStudio.Services.Tests -p:Platform=x64 --filter FullyQualifiedName~Traversal`
- App compilata con `-p:ZiapUiSmokeTest=true`, argomento `--traversal-smoke`, variabili
  `ZIAP_TRAVERSAL_PROJECT` (copia del gioco in una cartella temporanea) e `ZIAP_TRAVERSAL_UI_OUTPUT`.

## Limiti

Non ci sono ancora le distanze raggiungibili e i temi grafici delle cadute (TR.8d).
L'anteprima non compone i tileset multipli di `maps.json`.
