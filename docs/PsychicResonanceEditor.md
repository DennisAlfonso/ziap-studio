# Risonanza Psichica in ZIAP Studio (RP.6)

Terminali e rompicapi di Fusion Hexella Dive si creano da **World → Mappe → Disegno → Eventi**, senza JavaScript,
JSON o eventi scritti in RPG Maker. Il contratto condiviso con il gioco è
[PsychicResonanceAuthoringContract.md](PsychicResonanceAuthoringContract.md) (versione 1): la copia in questo
repository e quella in `fusion-hexella-dive/docs` devono restare identiche.

## Per il Map Designer

1. Chiudi RPG Maker MZ. Apri la mappa in **Disegno** e scegli la scheda **Eventi**.
2. Clicca la scheda **Risonanza Psichica**. Scegli un rompicapo salvato, oppure **Nuovo rompicapo** o **Catalogo**.
3. Clicca una casella libera: il terminale è posato. **Esc** annulla la posa.
4. Con il terminale selezionato imposta **Alla soluzione attiva**: scegli l'evento dalla lista (cercando per ID o
   nome) oppure con **Seleziona evento sulla mappa**, poi il **Self Switch**. L'evento collegato (per esempio una
   porta) deve già avere una pagina condizionata da quel Self Switch: Studio non lo crea e non lo modifica.
5. Trascina per spostare, **Duplica terminale** per un secondo terminale, **Elimina** o Canc per toglierlo.
   Annulla e ripeti funzionano come per il resto del disegno.
6. **▶ Prova da qui** apre il gioco sulla mappa. Spunta **Concedi l'Accordatore Psichico solo per questa prova**
   per aprire il terminale; senza, resta chiuso come per un giocatore che non ha il gadget.

### Editor dei rompicapi

- Da 2 a 6 anelli; per ciascuno simbolo, fase iniziale, bersaglio (1–8) e i legami: ruotando quell'anello, di
  quanto si trascina ogni altro (nessuno, stesso verso ×1/×2, verso opposto ×1/×2).
- L'anteprima mostra il sigillo (simbolo pieno = posizione, cerchio tratteggiato = bersaglio) e le frecce ↺ ↻
  ruotano un anello senza cambiare la bozza.
- **PASS/FAIL**, mosse minime e difficoltà indicativa sono calcolati da Studio. Un rompicapo impossibile non si
  salva.
- **Generazione assistita**: scegli anelli, difficoltà e schema dei legami, poi **Genera combinazione**. La
  proposta resta in anteprima finché non premi **Accetta**. Se con quei legami la difficoltà non si raggiunge,
  Studio lo dice.
- **▶ Prova rompicapo** apre la scena vera del gioco con la bozza, senza salvare nulla.
- **Salva** scrive il catalogo. Se il rompicapo è già usato, Studio elenca i terminali e propone
  **Duplica e assegna a questo terminale**; «Modifica per tutti» è una scelta esplicita.
- I sei livelli di playtest (`rp01`–`rp06`) si possono duplicare, non modificare né eliminare. Si elimina solo una
  definizione che nessuna mappa usa.

## Dove finiscono i dati

| Cosa | Dove | Chi scrive |
| --- | --- | --- |
| Definizioni | `data/FHD_PsychicResonance.json` | `PsychicResonanceCatalogService` |
| Nomi (chiavi stabili) | `locales/*/plugin.json`, sezione `FHD_PsychicResonance` | idem (italiano pieno, altre lingue vuote) |
| Terminale | un elemento di `events` in `data/MapNNN.json` | `MapPrefabService` |
| Quota | dati del Traversal | come per l'Hookshot |

Ogni scrittura cambia solo l'elemento o la chiave interessata, passa dal `ProjectWriteCoordinator` con l'hash
atteso e si ferma se RPG Maker è aperto. Le scritture non sono una transazione: l'ordine è testo, definizione,
evento. Se la seconda o la terza fallisce può restare una chiave o una definizione non usata, mai un terminale
che punta a un rompicapo inesistente.

Annulla e ripeti riguardano gli eventi, non il catalogo: una definizione salvata resta.

## Limiti

- Un terminale è modificabile solo se è «puro» (una pagina con i soli comandi del contratto). Con comandi
  aggiunti in RPG Maker diventa di sola lettura, con il motivo.
- Una copia incollata in RPG Maker ha la stessa identità: Studio la segnala e va sostituita con
  «Duplica terminale».
- Un solo bersaglio per terminale, e solo un Self Switch.
- Se il progetto non ha il plugin del contratto, la scheda del terminale è disattivata e mostra il motivo.

## Verifiche

- `dotnet test` — `PsychicResonanceTests`: stesse fixture del core JS del gioco, generazione, scritture mirate,
  baseline protetta, definizioni usate, RPG Maker aperto, terminali.
- `tools/qa-psychic-resonance.mjs` — scenario completo nel vero Studio e nel vero gioco, su una copia usa e getta
  del progetto sotto una cartella `.codex-temp`, con la mappa di laboratorio 902 senza terminali. Compilare prima
  con `dotnet build src/ZiapStudio/ZiapStudio.csproj -p:Platform=x64 -p:ZiapUiSmokeTest=true`, poi:

```text
node tools/qa-psychic-resonance.mjs <ZiapStudio.exe> <copia-progetto> <nw.exe> <cartella-risultati>
```

Non coperti dallo scenario: controller fisico, finestra sganciata, lettura da schermo.

Schermate dello scenario (rompicapi di prova, nessuna soluzione): [docs/psychic-resonance](psychic-resonance/).
