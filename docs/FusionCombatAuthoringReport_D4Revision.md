# Report: revisione D4 (15 dicembre 2026)

Nota di consolidamento: revisione preservata nei commit già pubblicati e inclusa nel [checkpoint Class Authoring 2](FusionCombatAuthoringCheckpoint2.md). Lo stato e le misure sotto documentano la revisione originaria.

**Stato:** realizzata, **non committata**, in attesa della revisione. Il checkpoint `checkpoint/fca-class-authoring-1` (Fusion `fae4929`, Studio `7d0fba6`) è intatto. Nessuna nuova fase FCA, nessun nuovo bilanciamento, nessun dato di gioco, plugin, riferimento Normale o curva modificato.

## Decisione

Reuef Baseline 1.0 è il **primo bilanciamento**, non definitivo. Tutte le abilità sono modificabili per impostazione predefinita; le otto baseline restano registrate come «Primo bilanciamento — V1.0»; la protezione è **facoltativa**, per baseline, e la attiva il Game Designer. Il concetto «baseline approvata = blocco» è rimosso.

## Che cosa è cambiato

| Area | Prima | Ora |
| --- | --- | --- |
| Predefinito | baseline bloccate, sblocco con conferma | **nessuna protezione**: Reuef modificabile all'apertura |
| Protezione | automatica | `CombatBaselineService.Protect/Unprotect`, per baseline, facoltativa; riusa la stessa guardia di servizio (modifiche, Ripeti, convalida del salvataggio, coordinatore) e rispetta i record condivisi |
| Valori approvati | solo impronte (nessun valore) | `data/fusion/combat-baseline-v1.json`: le righe approvate dei 20 record, congelate; l'impronta di ogni riga coincide con quella del contratto (test in Fusion) |
| Contratto | 1.1.0 | **1.2.0** (`baselineSnapshot`: file ed etichetta); Studio legge anche la 1.1.0 (senza valori V1.0) |
| Interfaccia | «Baseline bloccata/sbloccata», pannello di sblocco | per campo: valore V1.0, valore corrente, **Bozza**, **Applicato in memoria, non salvato** (con il valore su disco), **Scostamento dal V1.0**; per baseline: «Protezione ATTIVA/disattiva» e «Ripristina i valori del V1.0» |
| Stati condivisi | sblocco imposto | senza protezioni l'anteprima mostra le abilità coinvolte; con una protezione attiva si rifiuta nominando tutte le protezioni |
| Ripristino | — | bozza con i valori approvati dei campi scostati → anteprima → applica (un solo Annulla) → salva |

Regole di sicurezza nuove: con una protezione scelta e un contratto illeggibile o cambiato fuori, si rifiuta (non si indovina); la protezione non è persistente (vale fino alla disattivazione o alla chiusura del progetto: se la vuoi permanente è una decisione da prendere).

## Invariato (verificato dai test esistenti)

`CombatDocumentStore`, guardia di scrittura del `ProjectWriteCoordinator`, validazione semantica (unità, intervalli, una carica per Hex, posizioni uniche), Annulla/Ripeti, conflitti, journal e recupero multi-file, riferimento Normale e curve di classe in sola lettura, Arsenale.

## Validazione

| Richiesta | Esito |
| --- | --- |
| 1. Reuef modificabile senza sblocchi all'apertura | test `Reuef_IsEditableAtOpening_…` e prova nell'app: il campo B2 di Torrente è «Modificabile», nessuna protezione attiva |
| 2. Baseline originali invariate | snapshot congelato e verificato contro le impronte del contratto (Fusion 11/11); dopo una modifica e un salvataggio lo snapshot e il contratto non cambiano; la baseline non si aggiorna da sola |
| 3. Scostamenti rilevati | per campo (`Deviates`, valore V1.0 mostrato) e per baseline (`Misaligned` dal disco); test `RestoringV1_…` |
| 4. Protezione facoltativa anche sulle dipendenze | test `OptionalProtection_…` (stato 101 condiviso rifiutato), `SharedRecord_StaysProtected_…`, `SharedState_WithoutProtections_…` |
| 5. Stati condivisi mostrano le conseguenze | anteprima con «stato condiviso: vale anche per…» senza imporre sblocchi (test e app) |
| 6. Nessun coefficiente reale alterato | tutte le prove su copie isolate; copia nell'app identica al progetto vero; hash dei 515 file protetti invariati; ripristino V1.0 = byte per byte i dati approvati (test) |

Test: Studio **1.183** superati (65 ViewModels + 1.118 Services) e 1 fallito preesistente (`BuildExplorerAsync_BuildsSemanticRpgMakerMzTree`); Fusion `node tools/test_fhd_combat_authoring.js` 11/11. Test riscritti per la nuova politica: quelli che presupponevano il blocco di default (ora attivano prima la protezione) e quelli sul contratto inutilizzabile (ora si modifica liberamente, ma non c'è protezione da attivare). Nuovi: Reuef libera all'apertura con valori V1.0, protezione facoltativa con dipendenze, ripristino byte per byte, stato condiviso con e senza protezione, protezione scelta prima di un contratto illeggibile, stato di protezione.

Screenshot (app su copia isolata): `docs/fcaD4/` — `d4-1` (Reuef modificabile, bozza), `d4-2` (valore V1.0 / corrente / applicato in memoria / scostamento), `d4-3` (protezione attiva: campo disabilitato), `d4-4` (ripristino in anteprima).

## File toccati (non committati)

Studio: `CombatBaselineService`, `CombatBindings`, `CombatWorkspaceService`, `CombatDocumentStore`, `CombatContract`, `CombatBaselines`, `CombatModels`, `ClassWorkspaceViewModel`, `ClassWorkspaceView`, pagina `Assets/ClassWorkspace`, test (`CombatStoreTests`, `CombatEditTests`, `CombatWorkspaceTests`), documentazione e screenshot. Fusion: `data/fusion/combat-baseline-v1.json` (nuovo), `data/fusion/combat-authoring.json` (1.2.0), `tools/build_combat_baselines.js`, `tools/test_fhd_combat_authoring.js`, `tools/pab_share.json`, `AGENTS.md`, `docs/FHD_CombatAuthoring.md`, `docs/FHD_PlayerAbilityBalance_CurrentState.md`.
