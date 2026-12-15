# Checkpoint Class Authoring 1.0

Tag annotato `checkpoint/fca-class-authoring-1` in **entrambi** i repository (15 dicembre 2026). Corrisponde a FCA.2c ACCEPTED.

| Repository | Branch | Commit | Contenuto |
| --- | --- | --- | --- |
| `fusion-hexella-dive` | `main` | `fae492979c62c0d90ad863ddf54acd51bfe01a02` | contratto di authoring **1.1.0** (`data/fusion/combat-authoring.json`), strumenti di verifica e sincronizzazione, documentazione; nessun dato di gioco o plugin |
| `ziap-studio` | `main` | il commit puntato dal tag `checkpoint/fca-class-authoring-1` (`git rev-parse checkpoint/fca-class-authoring-1^{commit}`) | implementazione FCA.0–FCA.2c, test, documentazione |

Compatibilità: Studio legge `schema` `fhd.combat-authoring`, `schemaVersion` 1, `contractVersion` 1.1.0 (impronte `baselineRecords`); un contratto assente, incompatibile o incompleto in un progetto Fusion rifiuta le modifiche (test `UnusableContract_…`).

Verifiche al checkpoint: Studio 1.180 test superati e 1 fallito preesistente (`ProjectProviderServiceTests.BuildExplorerAsync_BuildsSemanticRpgMakerMzTree`); Fusion `node tools/test_fhd_combat_authoring.js` 10/10; impronte delle baseline coincidenti; 515 file protetti invariati; build dell'applicazione funzionante, anche da una copia ricostruita dal solo contenuto dei commit. Nessuna nuova build distribuita.
