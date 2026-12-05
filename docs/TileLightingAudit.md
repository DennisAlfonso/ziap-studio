# Verifica luci tile — 12 novembre 2026

Progetto verificato: `D:/Zenkaiverse/Fusion-Hexella-Dive`.
Plugin effettivo: Community Lighting MZ 4.6. Verifica del codice, dei dati mappa e
tileset, del runtime originale nell’anteprima e del gioco NW.js con tutti i plugin.
Questa verifica non introduce modifiche alle configurazioni di illuminazione.

## Funzionamento effettivo

`tileLight` associa una luce a **Terrain Tag** oppure **Region ID**, non a un
numero grafico del tile. Il comando supporta `light`, `fire`, `glow`, attivazione,
colore, raggio e un parametro brightness. Il centro della luce è il centro della
casella. Le luci tile non espongono direttamente gli stessi offset, tagli D,
periodi giorno/notte e ID condizionali delle luci evento.

- Il Terrain Tag è letto dalle flag del tileset. Il motore considera il primo
  tag non nullo scorrendo i layer dall’alto: il valore effettivo della casella
  deve essere interrogato con `Game_Map.terrainTag`, non dedotto solo dal tile
  selezionato nella palette. Cambiare una flag del tileset coinvolge le altre
  mappe che usano quel tileset e può coinvolgere altri sistemi di gioco.
- La Regione è memorizzata nel layer 5 di `MapXXX.json`. Una regola regionale
  genera una luce per ogni casella della Regione. È adatta alle assegnazioni
  locali; non bisogna sovrascrivere Regioni destinate ad altri sistemi.
- La chiave di una regola è **tipo di luce + Terrain/Region + ID**. Una luce
  Terrain e una Region sulla stessa casella possono sommarsi: una Regione non
  sostituisce automaticamente una luce Terrain.
- Il registro risiede in `$gameVariables._Community_Lighting_TileArray` e
  persiste fra mappe e nei salvataggi. `Reset Lights` non lo cancella: il relativo
  ramo del plugin azzera soltanto gli array degli ID delle luci evento.
- `GetLightTags()` contiene le sorgenti tile generate dal plugin; il renderer
  originale le disegna. Non serve introdurre un secondo motore di illuminazione.

## Configurazioni trovate

Sono presenti **15 comandi MZ `tileLight` in 10 mappe**, tutti di tipo `light`.
Non sono stati trovati comandi `tileBlock` o regole tile nei Common Events.
Ci sono anche 3 vecchi comandi MV `TileLight` nella mappa 72.

Le quantità seguenti sono le caselle corrispondenti ai dati correnti, dopo
l’esecuzione della regola. La presenza del comando in una pagina non implica
che sia stato eseguito nello stato di gioco corrente.

| Mappa | Origine | Regola | Colore / raggio | Caselle interessate |
|---|---|---|---|---:|
| 007 · Cutscene | EV1, pagina 1, comando 6 | Terrain 1 | #036ffc / 50 px | 12 |
| 019 · Regno Ancestrale | EV3, pagina 1, comandi 6 e 14 | Terrain 1 e 7 | #E8E8E8 e #882B00 / 50 px | 463 + 37 |
| 020 · ToolSet | EV20, pagina 1, comandi 4, 12, 20 | Terrain 1, 2, 7 | Preset diversi / 50 px | 0; evento a pulsante |
| 028 · Nuovomuseo Zenkai | EV10, pagina 1, comando 14 | Region 200 | #ffffff / 48 px | 177 |
| 048 / 049 / 050 | EV9 / EV82 / EV45 | Terrain 7 | #885500 / 1 px | 183 per mappa |
| 058 · Sotterraneo | EV1, pagina 1, comandi 9 e 17 | Terrain 7 e 2 | #d4f022 e #882B00 / 48 px | 3 + 0 |
| 068 · Regno Ancestrale dopo cutscene | EV4, pagina 1, comandi 4 e 12 | Terrain 1 e 7 | #E8E8E8 e #882B00 / 50 px | 533 + 174 |
| 076 · Nuovo laboratorio | EV3, pagina 1, comando 20 | Terrain 1 | #036ffc / 50 px | 0 |

Il tileset 51, `(NEW) Laboratorio del Mausoleo`, ha già 57 definizioni con
Terrain Tag 1. Nella mappa 7 le corrispondenze effettive sono i tile 837 e 838
dello sheet E `LaboratorioMausoleo/scifi-D.png`. La mappa 76 usa lo stesso tileset
ma attualmente non ha caselle con Terrain Tag 1 effettivo. La mappa 44 Casetta
non ha Terrain Tag luminosi, Regione 200 o comandi tileLight locali.

## Problemi verificati

1. **Brightness numerico ignorato.** Il comando MZ registra `75` nel formato
   `3;1;1;#E8E8E8;50;75`, ma `ReloadTagArea` accetta il valore solo se prefissato
   da B. La sorgente risultante termina con brightness `0`. Passare `B75` come
   argomento non risolve, perché il comando lo converte prima a numero. Un futuro
   slider deve indicare il valore realmente applicato. Correggere il plugin
   richiede verificare insieme gioco e anteprima, dato che cambierebbe anche
   l’aspetto delle configurazioni esistenti.
2. **Ereditarietà fra mappe.** Attivando Terrain 1 bianco nella mappa 19 e
   trasferendosi con il motore originale alla 48, la regola resta attiva e genera
   542 sorgenti Terrain 1. Aprire una mappa con un nuovo Game_Variables non
   ricostruisce la cronologia della partita: serve distinguere inizializzazione
   locale, stato importato ed eventuali regole ereditate.
3. **Cambio tipo che accumula luci.** Eseguire prima `light` e poi `fire` sullo
   stesso Terrain 1 mantiene entrambe le registrazioni. Anche cambiare ID o
   Terrain/Region lascia la vecchia chiave. Il pannello generico attuale esegue
   il comando aggiornato sullo stato esistente: un editor dedicato deve
   ricostruire lo stato delle regole senza lasciare sorgenti fantasma.
4. **Vecchi comandi MV inattivi.** I tre `TileLight` della mappa 72 sono codice
   356. È stato verificato anche nel gioco completo che non cambiano il registro
   delle luci tile. Il tileset attuale della mappa non ha inoltre Terrain Tag
   corrispondenti. Un’eventuale migrazione deve essere esplicita, senza
   sostituire o cancellare gli altri comandi di EV3.
5. **È richiesto un evento luce.** Il parametro attuale `Light event required`
   è true: il plugin esce prima del disegno se non trova eventi light/fire/
   flashlight, anche se ci sono sorgenti tile. Una gestione autonoma delle
   luci tile deve prevedere un supporto nativo a raggio zero, senza cambiare
   globalmente il parametro o cancellare l’evento che tiene attiva la maschera.
6. **Inizializzazioni parziali.** Nell’anteprima le inizializzazioni di alcune
   mappe si fermano prima dei comandi tile, a script o plugin non supportati.
   Il test ha eseguito esplicitamente i comandi originali per verificarne le
   corrispondenze, senza presumere che le cutscene siano state riprodotte.

## Integrazione proposta

1. Aggiungere **Tile** accanto a Luce / Ambiente / Stato. Le sorgenti evento e
   quelle tile devono avere conteggi separati. Elencare regole raggruppate, non
   centinaia di righe per casella; mostrare quantità, stato, tipo e origine.
2. Un clic su una casella mostra coordinate, tile e layer, Terrain Tag effettivo,
   Regione e regole che la illuminano. Selezionare una regola evidenzia tutte le
   caselle coinvolte. L’overlay deve usare le interrogazioni del motore e i dati
   prodotti da Community Lighting.
3. Offrire controlli tipizzati per colore, raggio, Light / Fire / Glow e on/off,
   con aggiornamento dal plugin originale. Separare il dato configurato da quello
   effettivo e dalle regole la cui origine non è determinabile nello stato importato.
4. **Automatico per tipo di tile:** sfruttare anzitutto i Terrain Tag già presenti.
   L’assegnazione di nuovi tag deve mostrare quali tileset/mappe condivideranno
   la modifica e preservare le altre flag. **Locale alla mappa:** un pennello
   Region, con anteprima delle caselle coinvolte e annulla/ripeti. Sono due modi
   di selezionare i destinatari di una regola nativa, non due renderer diversi.
5. I comandi esistenti sono già raggiungibili in **Ambiente → Altri comandi luce**.
   Il nuovo pannello deve modificare soltanto gli argomenti del comando selezionato,
   conservando gli eventi di storia. Nuove inizializzazioni devono stare in eventi
   ZIAP dedicati. Disattivare una regola esistente non deve eliminare il suo evento.
6. Riutilizzare l’overlay Regioni già presente in ArenaPreview e il censimento
   degli ID in FusionWorldWorkspaceService. `.ziap/world/regions.json`, quando
   presente, serve per nomi/descrizioni nell’editor; non sostituisce i comandi che
   il gioco deve leggere. Il renderer Illuminazione resta quello originale MZ.
7. Verificare mappe con sole luci tile, più regole sovrapposte, salvataggi importati,
   trasferimenti fra mappe e cambio di tipo/ID. Confrontare PNG e stato con NW.js
   dopo le modifiche, includendo le animazioni Fire / Glow.

Prima fase consigliata: censimento visivo + selezione delle caselle + modifica
delle regole esistenti. Seconda fase: nuove regole e assegnazioni Terrain/Region,
con gestione esplicita della persistenza e del supporto richiesto dalla maschera.

## Evidenze riproducibili

- `D:/Zenkaiverse/ziap-studio/.codex-temp/lighting-tile-audit/runtime-report.json`
- `D:/Zenkaiverse/ziap-studio/.codex-temp/lighting-tile-audit/full-stack-legacy.json`
- Script di controllo temporanei `lighting-tile-audit.mjs` e
  `lighting-tile-reference.mjs` nella stessa cartella `.codex-temp`.
- Sorgenti principali: `Community_Lighting_MZ.js`, righe 484, 1492, 1653,
  2350, 3171 e 3492; `rmmz_objects.js`, `Game_Map.terrainTag`.

I test leggono i dati del progetto e usano mappe/stati temporanei; il codice
del plugin e le mappe del gioco restano quelli analizzati.
