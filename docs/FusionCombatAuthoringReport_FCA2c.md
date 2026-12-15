# Report FCA.2c: Class Authoring Readiness (15 dicembre 2026)

**Stato:** FCA.2b ACCEPTED; **FCA.2c ACCEPTED** (dopo i controlli conclusivi del §10). Nessun commit, push o pubblicazione. Nessun dato di gioco, plugin, baseline, curva, riferimento Normale o `abilityProfiles` modificato; nessun nuovo bilanciamento. PAB, Ressaw e PT02 restano in pausa; FCA.3, FCA.4 e FCA.5 non anticipate; Arsenale non rimosso.

## 1. Traits degli stati

I tratti numerici si modificano **per significato**, non per riga: ogni collegamento (`CombatEditBinding`, tipo `trait`) è identificato da **codice, dataId e posizione** nel record (chiave `States:114:trait:21/0#0`). Prima di scrivere il servizio verifica che alla posizione indicata ci sia ancora quel codice e quel dataId, altrimenti rifiuta («il tratto non è più in quella posizione»). Si riscrive l'elenco `traits` del record con **un solo valore cambiato**: gli altri tratti restano identici (test byte per byte sullo stato 119, che ha tre tratti).

| Codice | Significato | Come si modifica | Memorizzato |
| --- | --- | --- | --- |
| 21 | moltiplicatore di parametro (PS massimi, Potere, Resistenza…) | numero «×», 0–10 | 1,2 |
| 22 | **bonus additivo** in punti percentuali (Tasso critico, Evasione) | «punti %», −100…100 | 0,15 per +15 punti |
| 23 | moltiplicatore di parametro speciale (Ricarica Hex, RES Guardia) | numero «×», 0–10 | 1,25 |
| 24 | moltiplicatore di parametro personalizzato (Maestria Hex) | numero «×», 0–10 | 1,1 |

Gli altri codici restano in sola lettura (nessun editor universale dei traits). Anteprima, Annulla/Ripeti, protezione delle baseline e salvataggio sono quelli esistenti: i tratti degli stati di Reuef (101, 108, 109, 111, 112, 115, 122) sono **rifiutati** con la baseline bloccata e modificabili solo dopo lo sblocco (provato). Verificati gli stati **114, 116, 119, 120, 121** di Ressaw e i potenziamenti numerici di Reuef.

**Il motore usa il valore.** `tests/fca2b.engine-proof.cjs` valuta i tratti con il **nucleo vero di RPG Maker** (`js/rmmz_objects.js`, `Game_BattlerBase`: `paramRate`, `sparam`, `xparam`) sui dati di una copia isolata, prima e dopo l'editor + salvataggio:

| Tratto | Prima | Dopo |
| --- | ---: | ---: |
| Stato 114, PS massimi (×) | 1,1 | 1,2 |
| Stato 116, Ricarica Hex (×) | 1,1 | 1,25 |
| Stato 119, Potere (×) | 1,1 | 1,3 (Resistenza vicina invariata: 1,1) |
| Stato 120, Tasso critico (+) | 0,10 | 0,15 |
| Stato 121, Evasione (+) | 0,10 | 0,125 |
| Stato 115 (Reuef, solo copia, sbloccato), Potere (×) | 1,15 | 1,2 |

Limite: la Maestria Hex (codice 24) la legge un plugin di Fusion non coperto dalla prova; il suo tratto è modificabile ma non misurato nel motore.

## 2. Copertura dei coefficienti

Un test (`EveryNumericTagOfTheSixteenAbilitiesAndTheirStates_IsEditableOrDeclaredStructural`) scansiona **ogni tag numerico** presente nelle note delle 16 abilità e degli stati collegati: o ha un controllo, o è in un elenco esplicito di valori strutturali. Esito: nessun coefficiente di combattimento resta non rappresentato.

| Voce richiesta | Esito |
| --- | --- |
| Sussurro della Brace | `FHD_WHISPER_RATE` (stato 103) modificabile; durata = `maxTurns` (18) modificabile; `FHD_WHISPER_REQUIRED_STATE`, `FHD_WHISPER_DATA`, `FHD_WHISPER_PRECAST` strutturali, sola lettura |
| Frattura Celeste | `FHD_DAMAGE_BONUS_RATE` (stato 104) e durata (`SkillDuration`) modificabili |
| Durate effettive degli stati | modificabili sulla **fonte che vince** nella catena del contratto; ripieghi nascosti mostrati come «ignorati dal gioco» |
| Esplosione finale di Condanna Idrica | `FHD_DOT_EXPLOSION_MHP_RATE` (stato 107) modificabile, insieme a tick, intervallo, minimo, elemento e durata |
| Potenziamenti di Convergenza Implosiva | i tre tratti dello stato 119 (Potere, Resistenza, Maestria Hex) modificabili; `FHD_CONVERGENCE_*` dell'abilità già modificabili |
| Tasso critico ed evasione di Punto Zero | stati 120 e 121: tratti 22/2 e 22/1 (punti %), più `FHD_CRITICAL_DAMAGE_RATE` e `FHD_CRITICAL_OVERFLOW_MULTIPLIER` |
| Recupero PT di Prezzo dell'Abisso | `FHD_SACRIFICE_MP_RATE` modificabile. **Condizione di attivazione (nel plugin, non nei dati):** il recupero avviene **una sola volta per lancio, al primo impatto riuscito della stessa abilità entro 15 secondi** (limite fisso in `FHD_RessawCombat`), e solo se sono stati sacrificati PS (>0). La riga di Sostenibilità lo dice |

**Valori fissati nel plugin (dichiarati, non modificabili da Studio, runtime intatto):** i 15 s di validità del recupero PT di Prezzo dell'Abisso; gli ID di stato 101 (Combustione), 102 (Spirito), 108, 109 e 118 (Tifone) e la variabile 229 in `ZDP_FusionCombat_AlphaABS`; l'intervallo di 1 s dei recuperi PT al secondo (`FHD_MP_REGEN_RATE` è «quota dei PT massimi al secondo»); la regola «una carica per ogni Hex» (il costo Hex `tpu_cost` **non è più modificabile**: era l'unico campo che potesse violarla).

**Flag strutturali in sola lettura (possibili interventi durante PAB):** `FHD_SPIRIT_DATA`, `FHD_WHISPER_DATA`, `FHD_*_REQUIRED_STATE`, `FHD_SELF_STATE_ON_CAST`, `FHD_SINGLE_PRIMARY`, `FHD_WHISPER_PRECAST`, `FHD_SWEEP_VISUAL_RADIUS`, `FHD_GUARANTEED_CRITICAL`, `FHD_SPIRIT_MARK`, `FHD_DAMAGE_IMMUNITY`, `FHD_DEBUFF_IMMUNITY`, `FHD_CLEANSE_DEBUFFS`, `FHD_CONFUSION`, `FHD_MOVEMENT_LOCK`, `FHD_RESOURCE_CONVERSION`, `FHD_PROPORTIONAL_HP`, chiavi `<ABS>` binarie. Se il bilanciamento di Ressaw richiederà di accenderli o spegnerli (per esempio l'immunità di Furia di Umi o il critico garantito di Punto Zero) servirà una decisione esplicita: non sono coefficienti.

## 3. Coerenza delle regole

- **Una carica per ogni Hex:** il costo Hex non si modifica (test `OneChargePerHex_AndUniqueSlots_AreEnforced`).
- **Posizioni:** minimo 1; nessun duplicato nella stessa classe, anche con più modifiche insieme (lo **scambio** di due posizioni è accettato). Il costo di sblocco resta un intero ≥ 0.
- **Valori sovrascritti dal runtime:** invariato e riprovato: `abilityProfiles` (posizione/costo/classe) in sola lettura con la spiegazione; ripieghi nascosti dalla scala B2 o dal tag dell'abilità non modificabili.
- Curve di classe, riferimento Normale e `abilityProfiles`: nessun campo modificabile.

## 4. Rifiniture UI

- Dopo un **Annulla completo** il banner «modifiche applicate in memoria» scompare (verificato nell'app).
- Tre stati distinti: **Bozza** (bordo arancione, chip «Bozza (non applicata)» e pannello in alto), **Applicato in memoria, non salvato** (chip e titolo della barra «MODIFICHE NON SALVATE: file»), **salvato** (la barra torna «MODIFICABILE», messaggio con il resoconto).
- **Valori attivi, ripieghi, ignorati:** chip «Valore attivo» sui valori risolti da una precedenza, «Ignorato dal gioco» sui ripieghi.
- **Bozze:** restano cambiando abilità o vista (verificato: una bozza con un campo dell'abilità e uno di uno stato, su due schede diverse, è un solo gesto); non sopravvivono alla chiusura della pagina o al cambio di progetto (non sono mai state applicate né salvate). Le macro delle descrizioni sono invariate. Terminologia e unità riesaminate: «punti %» per i bonus additivi, «×» per i moltiplicatori.

## 5. Validazione nell'app reale (copia isolata di Fusion)

Eseguita con l'app costruita (Debug), UI Automation e WebView2, su una copia del progetto; impostazioni locali ripristinate.

| Prova | Esito |
| --- | --- |
| Modifica di un tratto numerico (stato 114, PS massimi ×1,1 → ×1,2) | ok, anteprima con «stato condiviso» |
| Modifica coordinata Skills.json + States.json, bozza fra due schede | ok, un solo gesto |
| Annulla / Ripristina dalla **shell** (pulsanti) e **Ctrl+Z / Ctrl+Y** | ok |
| Salva dalla **shell** (pulsante «Salva documento»), **Ctrl+S** e **Ctrl+Maiusc+S** | ok (il clic automatizzato sul pulsante «Salva tutti i documenti» non ha attivato il comando, mentre la sua scorciatoia sì: artefatto della prova automatica, non verificato oltre) |
| Tratto di Reuef (stato 115, Potere) | campo disabilitato, «Baseline bloccata: PAB.6.1a» |
| Viste Offensiva e Sostenibilità dopo la modifica | aggiornate (13% e ×1,2 visibili senza salvare) |
| Chiusura e riapertura del progetto | il valore salvato (×1,2) c'è |
| **Round trip** (modifica, salva, ripristina i valori, salva) | `Skills.json` e `States.json` della copia **identici byte per byte** al progetto vero (SHA-256) |

**Difetto trovato e corretto grazie alla prova nell'app:** «Salva» salvava solo i file legati al *primo* gesto in sospeso (due gesti su file diversi lasciavano un file non salvato). Ora `CombatDocumentStore.SaveAllAsync` salva tutto ciò che è pendente, con un test dedicato. Screenshot in `docs/fca2c/`: `c1-bozza-due-file`, `c2-applicate-in-memoria`, `c4-trait-reuef-protetto`, `d1-sostenibilita-prezzo-abisso`, `c6-offensiva-dopo-trait`.

## 6. Test

| Suite | Superati | Falliti |
| --- | ---: | ---: |
| ZiapStudio.ViewModels.Tests | 65 | 0 |
| ZiapStudio.Services.Tests | 1.114 | 1 (preesistente `BuildExplorerAsync_BuildsSemanticRpgMakerMzTree`) |
| Fusion `tools/test_fhd_combat_authoring.js` | 10 | 0 |

Nuovi (+5 rispetto a FCA.2b): tratti per significato con tratti vicini intatti, rifiuti e baseline dei tratti, una carica per Hex e posizioni, copertura numerica, `SaveAll`; più la prova nel motore estesa ai tratti. **Matrice aggiornata:** [`docs/fca2c/matrice-campi.md`](fca2c/matrice-campi.md) (16 abilità, anche i tratti).

## 7. Hash del progetto reale

Controllo dei **515 file** protetti (hash di inizio FCA.1): tutti identici. `git status` di Fusion invariato rispetto alla consegna FCA.2b (solo documentazione, authoring e contratto già presenti). Nessun salvataggio del progetto vero: le prove stanno in copie in cartella temporanea, poi eliminate.

## 8. Inventario per il futuro checkpoint (nessun commit eseguito)

**ZIAP Studio** (modificati): `Core/Editing/DocumentChangeSet.cs`, `DocumentEditSession.cs`, `Core/Fusion/Skills/FusionSkillInventory.cs`, `Services/Editing/DocumentValidationService.cs`, `Services/Fusion/Skills/FusionSkillWorkspaceService.cs`, `Services/ProjectSafety/ProjectWriteContracts.cs`, `ProjectWriteCoordinator.cs`, `App.xaml.cs`, `MainPage.xaml`, `MainPage.xaml.cs`, `MainWindow.xaml.cs`, `ViewModels/{DocumentTabViewModel,FusionSkillDocumentViewModel,MainPageViewModel,RpgMakerDatabaseDocumentViewModel,WeaponAdvancedEditorViewModel}.cs`, `ZiapStudio.csproj`. **Nuovi:** `Core/Documents/FusionClassWorkspaceDocument.cs`, `Core/Editing/EditAbstractions.cs`, `Core/Fusion/Combat/`, `Services/Documents/FusionClassDocumentProvider.cs`, `Services/Fusion/Combat/`, `ViewModels/ClassWorkspaceViewModel.cs`, `Views/ClassWorkspaceView.cs`, `Assets/ClassWorkspace/`, `tests/…/{CombatEditTests,CombatStoreTests,CombatWorkspaceTests}.cs`, `tests/fca2b.engine-proof.cjs`, `docs/FusionCombatAuthoring*.md`, `docs/fca1…fca2c/`. **Da non includere:** `.codex-attachments/` (preesistente, non mio).

**Fusion:** `AGENTS.md`, `data/fusion/combat-authoring.json`, `docs/FHD_CombatAuthoring.md`, `docs/FHD_SkillBook_D1_Verifica_2026-12-15.md`, `docs/FHD_PlayerAbilityBalance_CurrentState.md`, `docs/FHD_PlayerAbilityBalance_SkillBook.md`, `tools/{build_combat_baselines,test_fhd_combat_authoring,sync_pab_share}.js`, `tools/pab_share.json`, `docs/performance/PAB/Condivisione/`. **Da non includere:** `data/Tilesets.json` e `.ziap/map-material-library.json` (modifiche di altri lavori, già presenti prima di FCA).

## 9. Limiti residui

Il salvataggio su più file non è atomico; lo sblocco non è persistente; la cronologia Annulla riparte dopo un salvataggio; Studio modifica solo tag **presenti** (non ne aggiunge); i flag strutturali restano in sola lettura; la Maestria Hex (tratto 24) non è misurata nel motore.

## 10. Controlli conclusivi (15 dicembre 2026)

| Controllo | Esito |
| --- | --- |
| «Salva tutti i documenti» | Il comando **funziona**: richiamato con UI Automation (`InvokePattern`) salva Skills.json e States.json; funzionava già con la scorciatoia Ctrl+Maiusc+S. Il mancato effetto del clic era un limite dell'automazione a coordinate, non un difetto |
| Tratto 24 (Maestria Hex) nel motore | Provato con il consumatore vero, `JJMENET_CustomParametersPlus` (`customParamRate` → `traitsPi`, plugin non modificato): stato 119, base 100, tratto ×1,1 → ×1,4 = **110 → 140**. La prova (`tests/fca2b.engine-proof.cjs`, test `Engine_UsesTheNewValues_NotJustTheNewJson`) ora lo include |
| Prezzo dell'Abisso, Sostenibilità | Lo screenshot c5 era precedente alla correzione. La riga ora dice «al primo impatto riuscito entro 15 s dal lancio (limite fissato nel plugin), sui PS sacrificati» (nuovo screenshot `d1-…`, c5 rimosso) |
| Sussurro, Frattura Celeste, esplosione di Condanna Idrica dalla scheda Stati associati | Modificabili: 103 (`FHD_WHISPER_RATE`, durata), 104 (`FHD_DAMAGE_BONUS_RATE`, durata), 107 (`FHD_DOT_EXPLOSION_MHP_RATE`, tick, intervallo, minimo, elemento, durata). Test `StatesTab_ExposesWhisperFractureAndTheDrowningExplosion_AsEditableFields`; la matrice ha ora la sezione «Stati» |
| Posizioni e regole del runtime | `FHD_ClassData` usa la posizione solo come ordine: assente o 0 = in coda (999), pari merito risolti per ID, nessun massimo. La validazione (intero ≥ 1, ≤ 20, unica per classe, scambi ammessi) è **più restrittiva** del runtime e compatibile; il costo Hex resta non modificabile (una carica per Hex) |

Nessun problema di sicurezza, perdita di dati o regressione strutturale. Test aggiunti nei controlli: 1 (`StatesTab_…`) più l'asserzione sul tratto 24.
