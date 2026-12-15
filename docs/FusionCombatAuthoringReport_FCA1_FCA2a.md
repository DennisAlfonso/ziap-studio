# Report FCA.1 (consolidamento) e FCA.2a (infrastruttura di editing)

15 dicembre 2026. FCA.1 accettata; FCA.2a **in attesa di revisione**. Nessun valore di gioco, plugin, riferimento
Normale o salvataggio è stato modificato (verificato con hash prima e dopo le prove nell'app). Nessun commit.

## 1. Consolidamento FCA.1

| Voce | Esito |
| --- | --- |
| `AGENTS.md` di Fusion | nuova sezione «Contratto di authoring»: aggiornare il contratto quando cambiano semantica, precedenze, meccaniche legate agli ID o baseline approvate; impronte con `tools/build_combat_baselines.js` |
| Test del contratto nelle verifiche | prescritto da `AGENTS.md` per plugin di combattimento, `Skills.json` 31–48, `States.json` 101–123, contratto; ora include le impronte delle baseline |
| Tabella D.1 dello SkillBook | rigenerata dai dati con `node tools/sync_pab_share.js` fra `<!-- D1:INIZIO -->` e `<!-- D1:FINE -->` (`--check` per verificare); versione precedente conservata nel report di verifica |
| Storico e attribuzione | il coefficiente 0,15 di Frattura Celeste è di **PAB.6.8a**, non di PAB.6.8-F (che cambia solo la riapplicazione nel Sussurro): corretto nel report; riga di storico aggiunta allo SkillBook |
| Dati di gioco | nessuna modifica numerica |

**Le due diagnostiche mostrate nell'interfaccia (workspace Classi, «Diagnostica (2)»):**

1. «Convergenza Implosiva: la formula di RPG Maker non è usata dal gioco. (abilità 47)».
2. «Punto Zero: la formula di RPG Maker non è usata dal gioco. (abilità 48)».

Sono informative, non errori: per 47 e 48 il danno è calcolato dal plugin da tag propri e la `damage.formula` del
database è descrittiva (dichiarato nel contratto, `damageOverrides`).

**Test di Studio preesistente fallito:** `ProjectProviderServiceTests.BuildExplorerAsync_BuildsSemanticRpgMakerMzTree`.
Si aspetta che sotto «World» ci siano solo le mappe `["002 — Laboratorio", "001 — Prologo"]`, mentre l'albero ora
contiene anche il nodo «Collegamenti mappe», aggiunto dall'integrazione dei collegamenti fra mappe. Fallisce
identico su una copia del commit `e733dff` senza alcuna mia modifica: l'aspettativa è rimasta indietro, non è un
difetto di FCA. Non l'ho adattata.

**Rifiniture di Classi:** il coefficiente B2 è distinto dalla percentuale diretta della statistica viva (note e
«vivo» nei testi); il coefficiente dice se vale per un singolo impatto o per ogni impatto; la tabella Bilanciamento
mostra gli impatti **configurati** (con l'avvertenza che quelli ricevuti dipendono da bersagli, distribuzione,
evasione e immunità); il ripiego dello stato è marcato «non usato» e distinto dal valore effettivo (Combustione e
Spirito); la provenienza resta su ogni campo. Le macro delle descrizioni restano parzialmente risolte (nessun
interprete JavaScript).

## 2. FCA.2a: architettura

```
Viste (Arsenale · tabelle database · Classi · futuro Combattimento armi)
        │ nessuna dipende da un'altra: parlano solo con lo store
CombatDocumentStore ── una DocumentEditSession per progetto e file ──┐
        │  gesti con provenienza · Annulla/Ripeti per gesto          │
        ├─ CombatBaselineService (IEditGuard)  ← contratto 1.1.0     │
        └─ CombatSaveTransaction ── ProjectWriteCoordinator ─────────┘
```

| Pezzo | Dove |
| --- | --- |
| `IEditGuard`, `IEditRecorder`, provenienza nel `ChangeSet`, `Check`/`UndoStep`/`RedoStep` | `ZiapStudio.Core/Editing` |
| `CombatDocumentStore` (sessioni, gesti, testo di lavoro, salvataggio, recupero) | `Services/Fusion/Combat` |
| `CombatBaselineService` (protezione, sblocco, stato, impronte) | `Services/Fusion/Combat` |
| `CombatSaveTransaction` (journal, rollback) | `Services/Fusion/Combat` |
| `ProjectWriteCoordinator.EnsureWritable` (preflight senza scrivere) | `Services/ProjectSafety` |
| Workspace Classi che legge lo store (modifiche non salvate comprese) | `ClassWorkspaceViewModel` |

**Sessioni.** Chiave: percorso normalizzato del file nel progetto. Arsenale e ogni tabella database passano da
`Attach`: due viste sullo stesso file ricevono la stessa istanza. Una sessione con modifiche non salvate resta anche
se tutte le viste si chiudono. `ClassWorkspaceViewModel` si aggiorna dagli eventi dello store senza conoscere gli
altri ViewModel.

**Gesti.** `Apply(modifiche, etichetta, provenienza)` è tutto o niente: una modifica negata annulla l'intero gesto.
Annulla/Ripeti agiscono sul gesto, anche su più file, e un gesto più vecchio non si annulla finché uno più recente
tocca gli stessi file (altrimenti la cronologia dei file si romperebbe). `ChangeSet` porta la provenienza
dell'ultima modifica di ogni campo. Dopo il salvataggio la cronologia riparte da zero, come già faceva la sessione.

**Conservazione.** Si salva con `JsonTextPatchSerializer`: cambiano solo i byte dei valori toccati; tag sconosciuti,
righe e altri record restano identici (provato). Modifica + Annulla riporta al file identico; riportare un valore
com'era e salvare restituisce lo stesso hash dell'originale.

## 3. Censimento dei percorsi di scrittura sui file coinvolti

| File | Chi lo scrive | Strada | Dopo FCA.2a |
| --- | --- | --- | --- |
| `Skills.json` | Arsenale abilità | `DocumentEditSession` → salvataggio | sessione dello store, protezione e Annulla per gesto |
| `Skills.json`, `States.json`, `Classes.json`, `Weapons.json`, altre tabelle | tabelle database (editor generico, per i soli campi che espongono) | `DocumentEditSession` | stesso store e stessa protezione |
| `Weapons.json` (note e tratti) | editor armi, creazione armi | `DocumentEditSession` | stesso store; nessuna baseline sulle armi |
| `Enemies.json`, `FusionCombat.json`, `FusionEncounters.json`, mappe | workspace Nemici e Boss | `FusionBossEditSession` e servizi propri, tramite il coordinatore | **invariati**: non toccano abilità, stati, classi; conflitti rilevati dagli hash del coordinatore |
| `FHD_BalanceReference.json` | nessun editor di Studio | — | resta non scrivibile; solo `tools/build_balance_reference.js` |
| `js/plugins.js` (parametri, `abilityProfiles`) | solo RPG Maker | — | sola lettura in Studio |
| `FHD_CharacterLayers.json`, immagini dei layer | Aspetto personaggio | `CharacterLayerStore` tramite il coordinatore | invariato (animazioni fuori ambito) |

Non esistono altre scritture di Studio su Skills, States, Classes: la ricerca nel codice dei punti di scrittura
(`WriteAsync`, `MoveFile`, `File.WriteAll*`) li riconduce tutti al coordinatore, ad eccezione di anteprime
temporanee e impostazioni locali che non toccano il progetto.

## 4. Protezione delle baseline (D4)

Applicata dal servizio di editing, non dalla UI: `DocumentEditSession.SetValue` interroga `IEditGuard` per ogni
modifica, `Apply` ricontrolla, Ripeti ripassa dalla guardia e **la convalida del salvataggio la ripete** su tutto il
`ChangeSet`. Così Arsenale, le tabelle generiche e qualunque vista futura ricevono lo stesso rifiuto.

**Che cosa è protetto.** I record dichiarati in `baselineRecords` del contratto e, nello stesso modo, quelli che
Studio ricava: l'abilità della baseline, le dipendenze tecniche (`baselineDependencies`, oggi la 30), ogni stato
che applica, consuma o richiede (e quelli che questi richiedono). Oggi: Skills 30–38 delle baseline e States 101,
102, 103, 104, 108, 109, 110, 111, 112, 115, 122. Un test confronta l'elenco dichiarato con quello calcolato e
`tools/build_combat_baselines.js` lo rigenera.

**Dipendenza non risolta ⇒ nessuna autorizzazione.** Contratto assente, incompatibile o illeggibile in un progetto
Fusion: modifiche ad abilità e stati rifiutate; stato richiamato ma inesistente, abilità della baseline mancante o con
tag che Studio non legge: rifiutate finché non si sbloccano tutte le baseline. Progetti non Fusion: nessuna regola.

**Sola lettura per decisione (D7).** `Classes.json`: curve, esperienza, tratti e apprendimenti. Il riferimento Normale
non ha alcun percorso di scrittura.

**Sblocco intenzionale.** `Unlock(baseline, confermato)` richiede la conferma, elenca i record coinvolti e le altre
baseline che li condividono (per modificare un record condiviso vanno sbloccate tutte); vale fino al riblocco o alla
chiusura del progetto, non è salvato su disco. Nella pagina Classi: «Sblocca la baseline…» con riepilogo e
conferma, poi «Ribloccala».

**Stati distinti** (chip e tabella Bilanciamento): *bloccata/sbloccata*; *protezione applicata dal servizio* o *solo
informativa*; *disco = baseline approvata* o *disco diverso*, o *allineamento non verificabile*; *modifica non
salvata*. L'approvazione è l'impronta (SHA-256 della riga del record in `data/*.json`) nel contratto, non i
coefficienti.

## 5. Salvataggio su più file

Riuso: `ProjectWriteCoordinator` per ogni scrittura (hash atteso, lease, file temporaneo, spostamento atomico del
singolo file, verifica, blocco con RPG Maker aperto), schema di recupero ispirato a `StoryCompositionRecoveryStore`
(valutato: il suo journal è fuori dal repository e specifico di Storia, qui serve per progetto e dentro `.ziap`).

**Sequenza.**

1. *Preflight* di tutti i file: convalida, `EnsureWritable` (RPG Maker, ownership), serializzazione, controllo hash.
   Un problema qui non lascia traccia.
2. Copia degli originali in `.ziap/recovery/combat/<op>/original/` e `journal.json` (`Prepared`).
3. Scrittura file per file, journal aggiornato prima e dopo, verifica dell'hash scritto.
4. Errore: rollback in ordine inverso, **solo** dei file il cui hash è ancora quello scritto da Studio; un file
   cambiato da altri non si sovrascrive (`Conflict`). Esito `RolledBack`, `ExternalModification` o `RecoveryRequired`.
5. Successo: journal `Completed`, cartella rimossa, resoconto semantico in `.ziap/combat-changes/<data>-<op>.json`
   (file, record, campo, prima, dopo, provenienza, gesti, baseline sbloccate).
6. Interruzione anomala: all'apertura del progetto Studio cerca i journal non conclusi e li riporta agli originali con
   le stesse regole; il risultato è nel messaggio di stato.

**Non è atomico.** Fra la prima e l'ultima scrittura il progetto ha file di due versioni; il journal permette di
tornare indietro, non impedisce di vedere lo stato intermedio. Un salvataggio su un solo file resta il singolo
spostamento atomico di sempre. L'insieme da salvare è la chiusura dei file legati da gesti non salvati.

**Git.** Studio crea `.ziap/recovery/.gitignore` (`*`): journal e copie non finiscono nel repository. I resoconti in
`.ziap/combat-changes/` sono intenzionali (servono per aggiornare FormulaBook e SkillBook) e non sono ignorati.

## 6. Test

`CombatStoreTests` (24) su progetti temporanei isolati: due viste sullo stesso record; modifica + Annulla e ritorno ai
byte originali; gesto su Skills e States con Annulla/Ripeti da entrambe le viste; Annulla in attesa dei gesti più
recenti; salvataggio su più file con resoconto e `.gitignore`; errore alla seconda scrittura con rollback;
interruzione anomala e recupero al riavvio; recupero che non sovrascrive file cambiati; conflitto esterno prima e
durante il salvataggio; RPG Maker aperto (più file e singolo); tag sconosciuti e altri record invariati; baseline
protetta da modifiche dirette e indirette; gesto con una modifica negata che non cambia nulla; aggiramento tramite
Arsenale e tabelle generiche; convalida al salvataggio e Ripeti dopo il riblocco; sblocco con conferma e riblocco;
stati della baseline (approvata, non salvata, sbloccata, disallineata); curve delle classi in sola lettura; contratto
assente, incompleto e incompatibile; progetti non Fusion; dipendenza non risolta. `CombatWorkspaceTests` (18) sul
progetto vero in sola lettura, comprese le impronte dichiarate contro quelle calcolate. Contratto in Fusion: 10
prove, comprese le impronte.

Totale Studio: 1.076 superati e 1 fallito (quello preesistente descritto sopra).

## 7. Verifica nell'applicazione reale

Nell'app: Classi mostra stato e protezione reali delle baseline; modificare il Costo PT di Torrente in Arsenale è
rifiutato con il messaggio «Il record Skills 31 fa parte di baseline approvate e bloccate: PAB.6.1a. Sbloccale di
proposito per modificarlo.»; lo sblocco in Classi chiede conferma, elenca i record e riporta lo stato «SBLOCCATA»;
«Ribloccala» ripristina la protezione. Schermate in `docs/fca2a/`. Nessun salvataggio eseguito; hash di Skills,
States, Classes, Weapons, Enemies, riferimento Normale e `plugins.js` identici prima e dopo.

## 8. Limiti dichiarati

- Nessun controllo di modifica nel workspace Classi (FCA.2b): oggi le modifiche arrivano da Arsenale e dalle tabelle.
- Lo sblocco non è persistente: alla riapertura del progetto le baseline sono di nuovo bloccate.
- Il salvataggio su più file non è atomico (vedi sopra).
- Il resoconto semantico è scritto dopo il salvataggio: se non si riesce a scriverlo il salvataggio resta valido.
- `ReferenceIndex` non vede ciò che altri plugin applicano per ID.
- Il blocco riguarda abilità e stati di Fusion nel contratto; i file di Nemici e Boss hanno le loro protezioni.

## 9. Registrato per FCA.2b

Modalità di riepilogo dedicata alla **sostenibilità** (cure, recupero PT, sacrifici, immunità e potenziamenti),
particolarmente utile per Ressaw: tabella per abilità con cura e recupero per lancio e per secondo, costi in PS e
PT, durata e copertura delle immunità, potenziamenti attivi e loro durata, sempre con provenienza e unità, senza
calcolare danni. Dati di partenza già nel contratto: `FHD_LIFESTEAL_*`, `FHD_CAST_HEAL_MHP_RATE`,
`FHD_REACTIVE_HEAL_RATE`, `FHD_HP_SACRIFICE_RATE`, `FHD_SACRIFICE_MP_RATE`, `FHD_MP_REGEN_RATE`,
`FHD_DAMAGE_IMMUNITY`, `FHD_DEBUFF_IMMUNITY`, `FHD_PARAM_PLUS_*`, stati 105, 113, 114, 117.
