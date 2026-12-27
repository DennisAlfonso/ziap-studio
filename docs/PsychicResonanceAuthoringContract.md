# Contratto di authoring — Risonanza Psichica (versione 1)

Interfaccia fra il runtime di Fusion: Hexella Dive e ZIAP Studio. La copia in `ziap-studio/docs/` è identica a
questa. Ogni modifica alla forma dei dati o alla loro semantica va fatta nei due repository e aumenta la versione.

## Come Studio riconosce il supporto

Il progetto supporta la versione 1 se `js/plugins/zenkaiDevPlugins/FHD_PsychicTerminal.js` esiste, contiene il
testo `FHD_PSYRES_CONTRACT_V1` ed è attivo in `js/plugins.js`. Senza, Studio non offre il prefabbricato e non
scrive nulla.

## Definizioni: `data/FHD_PsychicResonance.json`

```json
{ "schemaVersion": 1, "databaseVersion": "1.0.0", "sectors": 8, "puzzles": [ {
  "id": "rp-3f9a1c2b7d4e", "titleKey": "rp3f9a1c2b7d4eTitle", "difficulty": "medium", "order": 7,
  "tutorialKeys": [], "editorial": { "note": "", "author": "ziap-studio" },
  "rings": [ { "id": "a", "symbol": "triangle", "phase": 0, "target": 3, "links": [ { "to": "b", "k": -1 } ] } ]
} ] }
```

- Da 2 a 6 anelli, il primo è il più esterno. `phase` e `target` da 0 a 7 (in interfaccia 1–8).
- `id` e `id` degli anelli: `^[A-Za-z][A-Za-z0-9_-]*$`. L'id di un puzzle non cambia e non si riusa.
- `symbol`: `triangle`, `square`, `circle`, `diamond`, `cross`, `star`, diversi fra loro.
- `links`: verso un altro anello, al massimo uno per destinazione, `k` in −2, −1, 1, 2. Non sono reciproci.
- `difficulty`: `easy1`, `easy2`, `medium`, `hard`, `veryHard1`, `veryHard2`. `order` intero positivo e unico.
- Ruotare l'anello *i* di *d* (±1) somma *d* a *i* e *d·k* a ogni destinazione diretta, modulo 8, senza cascata.
- Un puzzle che parte risolto o non è risolvibile non si salva.
- `rp01`–`rp06` sono i livelli di playtest: Studio non li modifica, non li toglie e non li rinumera (si duplicano).
- I campi sconosciuti di un puzzle o di `editorial` si conservano.

## Titoli

`locales/<lingua>/plugin.json`, elemento 55 (`name` = `FHD_PsychicResonance`), `strings[0][titleKey]`. Italiano
obbligatorio; nelle altre lingue una chiave nuova vale `""`; le traduzioni esistenti non si toccano.

## Terminale: un evento nativo MZ

Riconosciuto dai commenti della **prima pagina**, una riga per comando:

```text
108  FHD_PsychicTerminal v1
408  instance: pr-<16 cifre esadecimali>
408  puzzle: <id del puzzle>
408  target: <id evento della stessa mappa> <A|B|C|D>      oppure      target: none
355  (vuoto: serve all'area d'interazione di Alpha ABS)
0
```

- `trigger` 0 (tasto azione), priorità 1. La grafica e la condizione di comparsa sono libere.
- `instance` è l'identità del terminale: si crea una volta, resta spostando o rinominando, è nuova in una copia.
- Il bersaglio deve esistere e avere una pagina con condizione Self Switch uguale alla lettera scelta. Studio non
  crea né modifica pagine del bersaglio.
- `target: none` è un terminale di solo rompicapo: ricorda il proprio completamento e non apre nulla.

Un terminale è **puro** (Studio può cambiarlo e toglierlo) se ha una sola pagina e solo questi comandi. Con altro è
in sola lettura in Studio.

## Gadget

Simbolo CGMZ `psyTuner` («Accordatore Psichico»), oggetto con `<FHD_Gadget: psyTuner>`, registrato dal plugin
(nessun parametro di CGMZ_DungeonTools). Il terminale si apre solo con il gadget scoperto, abilitato, con l'accesso
ai gadget consentito ed equipaggiato. Dove e quando Yato lo ottiene non è deciso.

## Completamento e salvataggio

`$gameSystem._fhdPsychicTerminals = { version: 1, completed: { <instance>: { mapId, eventId, puzzleId, target } } }`.

- Si scrive insieme al Self Switch del bersaglio, al ritorno dalla scena con esito `success`.
- Vale solo se `mapId` ed `eventId` coincidono con il terminale: una copia incollata altrove non lo eredita.
- Cambiare `puzzleId` o bersaglio di un terminale già risolto non lo richiude. Per un nuovo cancello si crea un
  nuovo terminale. I completamenti non si cancellano mai.
- `cancelled` ed `error` non cambiano nulla. I salvataggi precedenti non richiedono interventi.

## Prova da Studio

La sessione `ZIAP_MAP_PLAYTEST_V1` non cambia. Il runtime di prova di Studio usa, solo nel proprio processo:

| Voce | Uso |
|---|---|
| `FHD.PsychicResonance.titleOverrides[titleKey]` | titolo di una bozza |
| `$dataFhdPsychicResonance` | definizioni con la bozza, in memoria |
| `FHD.PsychicTerminals.testSession = true` e `.grant()` | gadget concesso alla sola sessione temporanea |
| `FHD.PsychicResonance.open(id, { onResult })` | «Prova rompicapo» |

Nulla di questo scrive in `data/`, `locales/` o nei salvataggi.

## Ordine delle scritture

Localizzazione → definizione → evento. Se il salvataggio si ferma a metà può restare una chiave o una definizione
non usata, mai un terminale che punta a qualcosa che non c'è. Ogni file passa dal coordinatore di Studio con RPG
Maker chiuso e hash atteso; le scritture sono atomiche per file, non nell'insieme.

## Fixture condivise

`tools/fixtures/psychic-resonance-contract.json` (generato da `node tools/build_psychic_resonance_fixtures.js`),
copiato in `ziap-studio/tests/`: validità, transizioni e distanze ottime su definizioni sintetiche. Il runtime JS è
il riferimento; il servizio C# deve dare gli stessi risultati.
