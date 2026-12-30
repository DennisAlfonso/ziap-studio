# Quote (Fusion Traversal)

Voce **Quote** nel Project Explorer, presente quando il progetto ha `ZDP_FusionTraversal.js`. Scrive
`data/fusion/traversal.json` (schema `fhd.traversal/v1`), letto nel gioco da `FHD_TraversalMaps`.
Le mappe RPG Maker sono in sola lettura.

Con il motore TR.10 (`VERSION` ≥ 0.28.0 in `ZDP_FusionTraversal.js`) movimento e salto valgono su ogni mappa: una mappa
senza quote è **terreno piano a quota 0** con le sue collisioni, e aprirla o esplorarla non scrive nulla.

## Uso

1. Scegliere la mappa; per darle dei piani, **Comincia: tutta la mappa a quota 0** (il suolo nasce con «Vale anche la
   passabilità dei tile», così la stanza resta com'è) e poi ritagliare il suolo (nel vuoto non deve esserci superficie).
   Per tornare piana, **Togli tutte le quote di questa mappa**: una voce senza superfici, piattaforme né cadute non si
   salva, perché nel gioco tutta la mappa sarebbe vuoto.
2. **＋ Superficie**, **＋ Rampa**, **＋ Parete**: trascinare sulla mappa (Maiusc: mezze caselle). La quota nuova è nella
   barra; 48 pixel = una casella.
3. **Parete sotto** chiude una piattaforma dal basso. Dove arriva una rampa va ritirata di mezza casella.
4. **Eventi**: clic su un evento per dargli la quota.
5. **＋ Caduta**: trascinare sul vuoto, scegliere la mappa d'arrivo e il rettangolo dove si atterra. **Sicuro**: dove si
   torna se non c'è un punto migliore. I pali del rampino (commento `CGMZDT hookshot`) si vedono come rombi.
6. **＋ Mobile** (M): trascinare la partenza di una **piattaforma mobile**; nasce con due tappe e va e torna. Le tappe si
   trascinano (con Ctrl tutto il percorso); nel riquadro velocità e salita (a passi di 0,625 caselle al secondo, così il
   movimento resta fluido), sosta (anche per tappa), quota, **▶ Anteprima** (come nel gioco: il fianco sotto la
   piattaforma e, in quota, l'impronta chiara a terra).
   **Solo con l'interruttore** e **Solo se la variabile** (almeno N) sono condizioni come quelle di una pagina evento:
   finché non sono vere la piattaforma resta dov'è. Sulla mappa compare «se interr. …».
   Il suo disegno si prende dai livelli 3 e 4 alla partenza; senza, il gioco mostra una lastra.
7. **Salva**, poi **▶ Prova da qui**.

Il riquadro tratteggiato sopra una piattaforma indica dove vanno disegnati i suoi tile (livelli 3 e 4 di RPG Maker).
Con **Vale anche la passabilità dei tile** spenta contano solo superfici e pareti: acqua e muri dei tile non bloccano più.

**Motori precedenti** (`VERSION` sotto 0.28.0, o non leggibile): la mappa deve avere la nota `<fusionTraversal:on>`;
la pagina avvisa se manca e **Accendi il Traversal su questa mappa** la scrive (se RPG Maker è aperto, riaprire il
progetto prima di salvare da lì).

## Scrittura

Passa da `ProjectWriteCoordinator` con confronto SHA-256: un file cambiato fuori da Studio non viene sovrascritto.
Le altre mappe e i campi sconosciuti sono conservati; un elemento per riga.

## Buche di forma libera

«＋ Buca» (B) toglie il pavimento senza spezzare il suolo (gli angoli si agganciano sempre a mezze caselle): trascinando nasce un rettangolo; con un clic si comincia una
forma, un angolo per volta, che si chiude sul primo angolo, con Invio o ripetendo l'ultimo;
Backspace toglie l'ultimo angolo, Esc annulla. Sulla buca scelta si trascinano forma e angoli, i punti a metà lato
aggiungono angoli, Ctrl+clic li toglie. In `traversal.json` è `holes: [{id, z?, points}]`; il gioco la applica in
`FHD_TraversalMaps` e toglie solo il pavimento alla quota `z` (non rampe, piani di altra quota o piattaforme mobili).
Una buca viaggia negli stampi se tutti i suoi angoli stanno nell'area. La stima «Portata» non ne tiene conto.

## Verifica

- `dotnet test tests/ZiapStudio.Services.Tests -p:Platform=x64 --filter FullyQualifiedName~Traversal`
- App compilata con `-p:ZiapUiSmokeTest=true`, argomento `--traversal-smoke`, variabili
  `ZIAP_TRAVERSAL_PROJECT` (copia del gioco in una cartella temporanea) e `ZIAP_TRAVERSAL_UI_OUTPUT`.
  Copre anche la mappa piana (nessuna scrittura), il ciclo piano → rialzato → salva → riapri → togli (file identico) e
  la compatibilità con i motori precedenti; lascia `raised-25.json` per la prova nel gioco sulla copia.

## Limiti

**Con Disegno:** la pagina mostra i tile disegnati (bozza o applicati, anche non salvati se la scheda Disegno è aperta),
«Continua in…» passa dall'uno all'altro sulla stessa mappa, punto e zoom, e «Prova da qui» porta con sé il disegno.

**Stampi con le quote:** uno stampo salvato in Disegno da un’area porta le superfici, le pareti e le piattaforme mobili
(con tutte le tappe) che stanno **per intero** nell’area (non il terreno più grande, né cadute, eventi o punto sicuro). Posandolo, le quote si
aggiungono subito a `traversal.json` con nomi liberi (Annulla e Ripeti valgono anche per loro); vale pure per
copia e incolla. Il disegno resta una bozza: scartandola, le quote restano e vanno tolte da Quote.

**Semplificazioni:** «＋ Piattaforma» in alto nasce con la parete sotto, che la segue (casella «Chiusa sotto»); la rampa
prende le altezze da ciò che collega; ogni altezza ha le scorciatoie 0/48/96/144 e dice come ci si sale; «Dettagli» ed
«Elementi» sono chiusi finché non servono.

**Portata** (casella nella barra): con una superficie scelta mostra fin dove si salta di corsa (bianco) e col doppio
salto (giallo), il raggio dei pali (viola) e in rosso dove non si arriva. Gli avvisi elencano ciò che non si raggiunge
e ciò da cui non si torna; per le piattaforme mobili anche disegno mancante, pareti sul percorso e tappe coincidenti.
Alle tappe di una piattaforma la stima considera di poter salire e scendere. È una stima: non considera le pareti che sbarrano il volo né la velocità dell'equipaggiamento
(`Assets/Traversal/reach.js`). Ogni caduta può avere un tema (abisso, cielo, grotta, nebbia) o un'immagine di
`img/parallaxes`.
La mappa sotto le quote comprende anche le celle di Disegno, con tutti i loro tileset.
