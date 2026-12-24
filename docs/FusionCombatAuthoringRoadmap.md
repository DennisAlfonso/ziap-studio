# Roadmap Fusion Combat Authoring (FCA)

Aggiornata: 15 dicembre 2026. Architettura: [FusionCombatAuthoring.md](FusionCombatAuthoring.md).

**Stato:** FCA.0, FCA.1 e FCA.2a **ACCEPTED** (FCA.2a dopo il gate del 15 dicembre 2026). **FCA.2b ACCEPTED** (funzionale). **FCA.2c (Class Authoring Readiness) ACCEPTED**; checkpoint `checkpoint/fca-class-authoring-1`. FCA.3–FCA.7 non sono autorizzate.
PAB, Ressaw e PT02 restano in pausa. Decisioni D1–D9 definitive (architettura, sezione 10).

## Fasi

| Fase | Contenuto | Priorità | Dipende da | Stato |
| --- | --- | --- | --- | --- |
| FCA.0 | Audit e architettura | — | — | **ACCEPTED** |
| FCA.1 | Livello semantico e **Classi in sola lettura** | 1 | D1 | **ACCEPTED** |
| FCA.2a | Infrastruttura: store condiviso, gesti e Annulla, protezione delle baseline, salvataggio multi-file con recupero | 1 | FCA.1, D3, D4 | **ACCEPTED** (gate 15/12/2026) |
| FCA.2b | Controlli di modifica nel workspace Classi, validazione end-to-end, riepilogo della sostenibilità | 1 | FCA.2a | **ACCEPTED** |
| FCA.2c | Class Authoring Readiness: traits degli stati, copertura dei coefficienti, regole slot/Hex, rifiniture UI, validazione nell'app | 1 | FCA.2b | **ACCEPTED** |
| FCA.3 | Anteprime numeriche dal codice del gioco | 2 | FCA.1, D2 | non avviata |
| FCA.4 | Scheda Stati globale | 3 | FCA.2 | non avviata |
| FCA.5 | Combattimento armi, «Mosse associate» in Armi, modello condiviso con Aspetto | 3 | FCA.2, D6, fine del lavoro su animazioni | non avviata |
| FCA.6 | Abilità nemiche in Nemici e Boss | 3 | FCA.2 | non avviata |
| FCA.7 | Rimozione di Arsenale abilità | 4 | FCA.4, FCA.5, FCA.6, D5 | non avviata |

**Soglia per riprendere Ressaw:** FCA.2b accettata (più FCA.3 se D2 lo richiede).

## Criteri di accettazione

### FCA.1: leggere correttamente
- Schema dei tag, modelli e `ReferenceIndex` in `ZiapStudio.Core`, senza dipendenze tra ViewModel.
- Ogni tag di 31–48 e 101–123 è interpretato o dichiarato «non certo»; zero silenzi.
- Per le otto abilità di Reuef la scheda coincide con la tabella «Valori applicati» di
  `FHD_PlayerAbilityBalance_CurrentState.md` (costo, ricarica, durata, modello e coefficienti).
- Torrente mostra B2 500% / 160%, non la Combustione al 10%.
- 47 e 48 mostrano il danno da tag e la formula dei dati come non usata.
- Ogni campo ha la sua provenienza. Nessuna scrittura nel progetto (verificata con hash).
- Senza il file schema (o con uno più vecchio) la vista si apre e non inventa nulla.

### FCA.2a: infrastruttura (ACCEPTED)
Criteri soddisfatti e prove nel [report](FusionCombatAuthoringReport_FCA1_FCA2a.md): due viste sullo stesso record, Annulla
per gesto con ritorno ai byte originali, gesto su Skills e States, errore alla seconda scrittura, interruzione e
recupero, conflitto esterno prima e durante, RPG Maker aperto, baseline protette anche in modo indiretto, aggiramento
tramite Arsenale e tabelle, contratto assente/incompleto/incompatibile, notetag sconosciuti.

### FCA.2b: modificare in sicurezza dal workspace (realizzata, da rivedere)
- Una sola sessione per file, usata anche dalle tabelle database e da Armi.
- Modifica di un coefficiente e ritorno al valore iniziale: file identico byte per byte.
- I tag sconosciuti e le interruzioni di riga restano invariati.
- Gesto su più file: un solo Undo; errore iniettato alla seconda scrittura → file ripristinati o
  recupero proposto, mai stato silenziosamente a metà.
- Con RPG Maker aperto nessuna scrittura; modifica esterna → conflitto, mai sovrascrittura.
- Baseline di Reuef protette in ogni vista che scrive, Arsenale e tabelle generiche comprese (D4);
  riferimento Normale non scrivibile.
- Stati modificabili dal contesto dell'abilità con dipendenze, utilizzatori e baseline (D3); campi coperti
  da `abilityProfiles` non modificabili (D8).
- Resoconto delle modifiche generato a ogni salvataggio.
- Prova su copia del progetto: una modifica di Ressaw fatta in Studio si vede nel gioco.

### FCA.3: anteprime
- I numeri vengono dai plugin di Fusion; nessuna formula di danno in C#.
- Riproducono gli esempi del FormulaBook per le abilità in ambito; dove non si può, «non calcolato».

### FCA.4: Stati
- Tutti gli stati consultabili, «applicato da», stessa scheda usata dentro Classi.

### FCA.5: armi
- `MoveModel` unico per Combattimento armi, Armi e Aspetto; `CharacterAttackReader` non ha più un
  modello proprio e non legge il sorgente JavaScript (le mosse del bastone arrivano dallo schema).
- I 9 tipi d'arma presenti mostrati come oggi; le armi con sequenza diversa restano visibili.
- Le animazioni esistenti restano collegate (`sword/leggero-1` …) e l'export non cambia se non si
  modifica nulla.

### FCA.6: nemici
- Dalla scheda di un nemico o boss si apre e si modifica la sua abilità con la stessa scheda.

### FCA.7: dismissione
- Ogni riga della tabella di dismissione ha una destinazione verificata; i test dei servizi passano;
  nessun collegamento o Pre-Flight punta più al workspace rimosso.

## Ogni fase

Test di Studio (`ZiapStudio.Services.Tests`, `ViewModels.Tests`) verdi, prova nell'app vera su una
copia del progetto, documenti aggiornati, stop per revisione.

## Fuori roadmap

Creazione di nuove abilità, classi o stati; rinumerazione degli ID; modifica dei parametri di
plugin; riferimento Normale; collisioni e geometria; progettazione di Edre e Dniw (PAB.7).

## Registrato come evoluzione futura: versionamento multiplo delle baseline (17 dicembre 2026, non avviato)

Oggi ogni record ha **una sola impronta storica**: una seconda baseline (V1.1) di un record registrato e poi modificato risulta in conflitto in `build_combat_baselines.js`. Serviranno impronte e righe congelate per versione, composizione storica per baseline, scelta in Studio della versione di confronto e ripristino, compatibilità con i contratti attuali. Da decidere con il Game Designer prima di progettare.

## Contratto 1.5.9 (17 dicembre 2026, PAB.6.12b): precedenza con `zeroWins`

Le regole di precedenza numeriche trattano un valore ≤ 0 come assente. Una catena può dichiarare `zeroWins: true`: un numero dichiarato vince anche se è 0 e le voci successive non tornano attive (oggi solo `mpRegen.amount`: `FHD_MP_REGEN_FLAT` prima di `FHD_MP_REGEN_RATE`). `CombatPrecedenceRule.ZeroWins` (opzionale, valore predefinito falso) e `CombatPrecedenceResolver` la leggono; la quota percentuale di uno stato che dichiara i PT fissi è segnata «non usata» e non modificabile. Provato nell'applicazione su copia isolata (valore fisso: digitare, Applica, Annulla, Ripeti, Salva, zero) e con test.

## Registrato per FCA.2b: riepilogo della sostenibilità

Modalità dedicata del workspace Classi (soprattutto per Ressaw): cure, recupero PT, sacrifici, immunità e
potenziamenti per abilità, per lancio e per secondo, con durata, provenienza e unità, senza calcolare danni. Dati
già nel contratto (`FHD_LIFESTEAL_*`, `FHD_CAST_HEAL_MHP_RATE`, `FHD_REACTIVE_HEAL_RATE`, `FHD_HP_SACRIFICE_RATE`,
`FHD_SACRIFICE_MP_RATE`, `FHD_MP_REGEN_RATE`, immunità, `FHD_PARAM_PLUS_*`). Criterio: per ognuna delle otto abilità
di Ressaw la riga coincide con SkillBook C.3 e con i dati.

## Gate FCA.2a e FCA.2b (15 dicembre 2026)

Il gate ha chiarito i conteggi dei test (1.115 e 1.076 non erano confrontabili: il primo somma Services e ViewModels, il
secondo è solo Services), ha verificato i percorsi di scrittura e ha chiuso quattro lacune di consolidamento (difesa in
profondità nel coordinatore, modifiche pendenti senza scheda alla chiusura, contratto cambiato fuori durante la sessione,
conferma dopo il clone): dettagli nel report FCA.2b. FCA.2b è realizzata; non si procede con FCA.3 senza autorizzazione.
Resta il punto di partenza per riprendere Ressaw: FCA.2b accettata dal Game Designer, più il checkpoint Git.

## FCA.2c (15 dicembre 2026)

Traits degli stati modificabili per significato (21/23/24 moltiplicatori, 22 punti percentuali), copertura numerica verificata da un test su tutte le note delle 16 abilità e dei loro stati, costo Hex non più modificabile (una carica per Hex), posizioni uniche per classe, `SaveAll`, rifiniture UI, validazione nell'app su copia con round trip identico byte per byte. Dopo la revisione: checkpoint Git dei due repository, poi (se autorizzato) ripresa di Ressaw. Report: `FusionCombatAuthoringReport_FCA2c.md`.

## Revisione D4 (15 dicembre 2026)

Correzione circoscritta dopo il checkpoint: le baseline non bloccano più; protezione facoltativa, valori V1.0 visibili, ripristino su richiesta. Non è una nuova fase FCA. Vedi `FusionCombatAuthoringReport_D4Revision.md`; il checkpoint `checkpoint/fca-class-authoring-1` è preservato (la revisione è una modifica successiva, non committata prima della revisione).

## Catalogo delle formule (15 dicembre 2026)

Consultazione semantica delle formule (contratto 1.3.0, sezione «Formule e meccaniche», sottoscheda «Formule»): realizzata, non committata, in revisione. Non è FCA.3. Report: `FusionCombatFormulas_Report.md`.

## Mathematical Typesetting (15 dicembre 2026)

Rifinitura del catalogo funzionale approvato: KaTeX 0.19.1 offline, contratto additivo 1.4.0, notazione comune a equazioni e tabelle, fallback isolato e copia LaTeX. Tutti i 24 modelli riesaminati; 20 con 35 blocchi. Prova nella vista reale con rete offline, editing e temi verificati; report e screenshot: [FusionCombatMath_Report.md](FusionCombatMath_Report.md). D4 preservata; nessun runtime, coefficiente, baseline, riferimento Normale o simulazione FCA.3 modificati. Nessun commit/push; STOP per revisione.

## Accettazione e checkpoint Class Authoring 2 (15 dicembre 2026)

Implementazione funzionale e grafica accettata. [Gate conclusivo e registro coordinato](FusionCombatAuthoringCheckpoint2.md): causa ambientale Git identificata, 40/40 test Git eseguibili e superati; Services 1131 superati e un solo errore Explorer riprodotto sul checkpoint 1, ViewModels 66/66, Fusion 13/13, vista reale offline 269 controlli. 615 hash e 24 espressioni preservati, KaTeX verificato anche nel normale output Release locale. Tag `checkpoint/fca-class-authoring-2` nei due repository; pubblicazione autorizzata Fusion poi Studio, senza riscrivere il checkpoint 1. Nessuna build distribuita pubblicata. FCA.3–FCA.7 rinviate; PAB.6.9 e PT02 in pausa. STOP dopo il checkpoint.
