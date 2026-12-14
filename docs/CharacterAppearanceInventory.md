# Aspetto di Yato: layer AnimaX e ZIAP Studio

Aggiornato il 14 dicembre 2026. Riguarda ZIAP Studio e `Fusion-Hexella-Dive`.

## Obiettivo

Yato, arma attiva in mano (se non riposta), arma 1 e arma 2 riposte, accessori
legati alle armi equipaggiate (per esempio il cinturino), pose d'attacco.

## Stato dal 14 dicembre 2026

Il gioco (`FHD_PlayerEquipmentVisuals` 0.7.0) carica solo ciò che Studio esporta.
Nel codice non ci sono nomi di livelli, pose, ripieghi o armi: si decide tutto in
Studio, livello per livello. I layer di prova e `sync_yato_equipment_layers.js`
sono stati ritirati (restano nella storia Git).

## In ZIAP Studio

**Database → Aspetto personaggio.** Stessa struttura degli editor Disegno e
Tileset (pagina in `Assets/CharacterAppearance`, regole e file nel ViewModel):

- barra: **Livelli**, **Nel gioco oggi**, **Armi**; Salva ed Esporta nel gioco;
- «Prova con»: armi, scudo, quale si impugna, arma riposta;
- a sinistra i livelli con miniatura, condizioni in breve e un punto se si vedono
  nella prova; sotto, i file Aseprite;
- al centro le quattro direzioni animate (rotella per lo zoom, clic sul valore per
  riadattare), «Solo il selezionato», pausa e fotogramma;
- a destra le condizioni del livello scelto, riscritte in una frase, con «Prova
  questa situazione».

I file Aseprite non vengono mai modificati (griglia attesa 96×96, 20 fotogrammi:
fronte, sinistra, destra, schiena).

| Impostazione del livello | Valori |
| --- | --- |
| Uso | da collegare, segue le armi, segue lo scudo, sempre visibile, corpo, ignora |
| Nome nel gioco | cartella sotto `Layers` (proposto dal nome del livello) |
| Quando | in mano, riposta, riposta da estrarre · scudo: imbracciato, non usabile |
| Slot, tipi di arma, armi o scudi precisi | filtri; vuoto = tutti |
| Gruppo | i livelli dello stesso gruppo si sostituiscono, senza gruppo si sommano |

Nel gruppo vince il più preciso: armi precise, poi tipo di arma, poi «solo da
estrarre», poi slot. Un disegno comune, uno per una Viaggiamondi e uno per una
famiglia di leggendarie sono tre livelli nello stesso gruppo con filtri diversi.
L'ordine di disegno è quello dei livelli nel file. I tipi di arma arrivano dal
database. La tabella segnala le armi con rarità 3+ che non hanno un livello
dedicato (solo informazione, il gioco non ne tiene conto).

**File.** `data/FHD_CharacterLayers.json`: `sources`, `layers` (regola di ogni
livello, per file e nome) ed `export`. Salva (Ctrl+S) non cambia il gioco;
**Esporta nel gioco** scrive i PNG in `Yato/Layers/<nome>/Move.png`, `Move.png`
se c'è un corpo, la sezione `export`, ed elimina i PNG non più collegati.
Rinominare un livello in Aseprite lo riporta «da collegare».

**Resta nel codice:** le situazioni che il gioco conosce (in mano, riposta, da
estrarre, scudo usabile o no), la griglia, e come si ricava il tipo di un'arma.
`LayerRules` (Studio) e il plugin applicano la stessa logica: vanno cambiati
insieme; Studio avvisa se cambia la versione del plugin.

**Stato dei disegni.** `layer-4` (spade, riposta slot I), `layer-3` (spade,
riposta slot II), `layer-1` (cinturino, qualsiasi arma riposta) e il corpo.
Mancano armi in mano, scudo, altri tipi e pose d'attacco.

Verifiche del 14 dicembre 2026: build x64 di una copia dei sorgenti; test dei
servizi (un test dell'albero mappe già fallisce per «Collegamenti mappe»);
esportazione sul progetto reale; collaudo nel motore nascosto superato. Non
provati una partita a mano, il tema chiaro e il cambio arma a tempo.

## Decisioni aperte

- Nel file di prova, se la spada di `Layer 4` è davvero quella dello slot I.
- Prima posa d'attacco: proposta spada, una sola azione a 4 direzioni.

## Vista «Armi»

È la lista dei disegni mancanti. In alto, per tipo di arma, quante non hanno un
disegno in mano, riposta nello slot I e nello slot II; sotto, le singole armi e gli
scudi, con ricerca e filtri (da disegnare, leggendarie senza aspetto proprio,
tutte). Il clic su una riga equipaggia la voce e apre l’anteprima. I livelli
marcati **Accessorio** (cinturini, foderi) si vedono normalmente ma non contano
come disegno dell’arma. Le armature senza tipo (bonus dei set) non sono scudi.
