# Fusion Combat Authoring: architettura (FCA)

Documento permanente di architettura. **FCA.0 ACCEPTED** (15 dicembre 2026, con le decisioni della sezione 10).
**FCA.1 ACCEPTED** (sezione 11, con le rifiniture del 15 dicembre). **FCA.2a realizzata, in attesa di revisione**: sezione 12 e [report](FusionCombatAuthoringReport_FCA1_FCA2a.md). Le sezioni 1–4 fotografano il prima di FCA.1.
Fasi e criteri di accettazione: [FusionCombatAuthoringRoadmap.md](FusionCombatAuthoringRoadmap.md).

## 0. In breve

- **Classi si può fare**, ma non è un editor di un solo file: un'abilità vive in `Skills.json`,
  `States.json`, `Classes.json`, nel riferimento Normale e, per sei abilità, nel codice.
- **Oggi Studio mostra valori diversi dal gioco.** Arsenale abilità non conosce la scala B2
  (nessun riferimento a `FHD_B2` nei sorgenti di Studio): per Torrente di Sanji mostra una
  Combustione al 10% di Maestria Hex, mentre il gioco usa B2 al 160%
  (`ZDP_FusionCombat_AlphaABS.js:2780`). Vale per le abilità 31, 32, 34, 35, 36 e 38.
- Delle 45 famiglie di tag `FHD_*` usate dalle abilità 31–48, **40 non sono interpretate** da
  Studio; delle 43 degli stati 101–123, 26.
- La proposta: **un solo livello semantico** in Studio, **una sola sessione di modifica per file**,
  **nessun motore di calcolo in C#**, e per ogni valore la sua provenienza e se è modificabile.

## 1. Provenienza dell'audit

| Repository | Branch | HEAD analizzato | Riferimento richiesto | Modifiche locali (preesistenti, non toccate) |
| --- | --- | --- | --- | --- |
| ZIAP Studio | `main` | `e733dff71532e99b623b2107f7d3b6e67d37ce1b` (0.7.1 build 13) | coincide | `?? .codex-attachments/` |
| Fusion: Hexella Dive | `main` | `e14510220b630f0e2fb2435ac29916bfb54c2132` | `b2daa0bb3c7a1db1f0212c3a57e56ae2e76e2438` (tag `checkpoint/pab-reuef-baseline-1`) | `M data/Tilesets.json`, `?? .ziap/map-material-library.json` |

Fusion è **più avanti del checkpoint**. Differenze che toccano il combattimento:

- `5b04f2d`: mira di Ustione Infernale (tag `FHD_AUTO_TARGET*` in `Skills.json`,
  `FHD_AlphaABS_AimProvider`, `FHD_DescriptionSync`).
- `83e0817`, `502fc38`, `e145102`: layer e attacchi di Yato scelti in Studio
  (`FHD_CharacterLayers.json`, `FHD_PlayerEquipmentVisuals`).
- `1000fc1`: profili di pressione di Khari (`FHD_EnemyScaling`).
- `97192a9`, `5e3db61`: collisioni e tileset (**lavoro in corso**, vedi 3.6).

Documenti consultati: `FHD_CombatBalance_FormulaBook.md`, `FHD_PlayerAbilityBalance_SkillBook.md`,
`FHD_PlayerAbilityBalance_CurrentState.md`, `FHD_PlayerAbilityBalance_Roadmap.md`, `AGENTS.md`.
La tabella D.1 dello SkillBook sugli stati è **superata** (riporta per esempio Sussurro 0,1 e
Frattura 0,1; i dati hanno 0,5 e 0,15): come fonte dei valori vale il dato, non il documento.

Metodo: lettura dei sorgenti, estrazione automatica dei tag dai dati e ricerca dei plugin attivi
che li nominano. Non sono stati eseguiti il gioco, i test di Fusion, né la build o i test di Studio.
La ricerca per nome dimostra che un plugin **nomina** un tag, non ogni suo effetto: i casi non
verificati sono marcati «non certo».

## 2. Classi di provenienza di un valore

Ogni campo mostrato da un workspace deve dichiararne una.

| Sigla | Significato | In Studio |
| --- | --- | --- |
| **DATI** | letto dal gioco da `data/*.json` | modificabile |
| **PARAM** | parametro di plugin in `js/plugins.js` | sola lettura in v1 (file di RPG Maker, riscritto dall'editor) |
| **DERIVATO** | calcolato da una formula su altri valori | mostrato, non scrivibile |
| **CODICE** | scritto nel plugin | sola lettura, con file e riga |
| **DESCRITTIVO** | presente nei dati, nessun effetto sul gioco | mostrato come tale |
| **OBSOLETO** | residuo di un sistema sostituito | avviso |
| **NON CERTO** | consumatore non verificato | sola lettura |

## 3. Audit di Fusion: chi consuma i dati

### 3.1 Abilità di classe e stati

| Dato | Dove | Consumatore | Classe |
| --- | --- | --- | --- |
| Classe, slot, costo di sblocco (Cristalli), oggetto | `<fhd_class*>` | `FHD_ClassData` (`classSkillIndex`, :505) | DATI; il parametro `abilityProfiles` del plugin **prevale** sui tag (oggi vuoto) |
| Costo PT | `mpCost` | motore | DATI |
| Costo Hex | `<tpu_cost>` (10000 = 1 carica) | `SRD_TPUpgrade`, `ZDP_FusionHex` | DATI (regola approvata: ogni Hex una carica) |
| Portata, raggio, ritardo, ricarica, ripetizioni, proiettile | blocco `<ABS>` | Alpha ABS | DATI |
| Formula M0 | `damage.formula` | motore | DATI, **tranne 47 e 48** |
| Modello B2 | `<FHD_B2_STAT/INITIAL/DOT/SPIRIT/SPIRIT_SPLASH/WEIGHT/MIN/CLASS>` | `FHD_BalanceScale.skillValue` (:125) | DATI; il livello di taratura 5 è CODICE |
| Riferimento Normale | `data/FHD_BalanceReference.json` (1.0.0, 396 voci) | `FHD_BalanceScale`, `FHD_EnemyScaling` | **bloccato**: solo `tools/build_balance_reference.js` |
| Combustione: durata | `FHD_DOT_DURATION` > `SkillDuration` > `maxTurns` | `dotSpecFor` (:920) | DATI, catena di precedenza CODICE |
| Combustione: tick | B2 `FHD_B2_DOT` > `FHD_DOT_RATE` di skill > di stato | `createDotAction` (:2771) | DERIVATO; con B2 il 10% dello stato 101 è solo ripiego |
| Priorità CC1a | — | `registerDotApplications` (:1061) | **CODICE** |
| Spirito della Fiamma | stato 102 + `FHD_SPIRIT_DATA` sulla skill | `spiritSpecFrom` (:1335) | DATI; con B2 `FHD_SPIRIT_DAMAGE_PERCENT` è ripiego. Catena e migrazione usano l'abilità 32 per ID: CODICE |
| Sussurro della Brace | stato 103 (`FHD_WHISPER_*`), `FHD_WHISPER_DATA`, `_PRECAST` | stesso plugin | DATI; accumulo e cause di scarica CODICE |
| Frattura Celeste | stato 104 `FHD_DAMAGE_BONUS_RATE` | stesso plugin | DATI; durata da **`SkillDuration`** dell'abilità |
| Fioritura CV1 | stato 110 (`FHD_CONVERSION_*`, `FHD_*_DRAIN_*`) | `selfDrainSpecFor` (:1778) | DATI; il modello CV1 è CODICE |
| Potenziamenti di classe | tratti dello stato, `FHD_PARAM_PLUS_*`, `FHD_CUSTOM_PLUS_*`, `FHD_CRITICAL_*`, `FHD_CLASS_BOUND` | motore, `FHD_StateParamBonuses`, `FHD_ClassData` (:464) | DATI; l'eccedenza di critico scrive la variabile 229 (CODICE) |
| Stati su Yato e durata | `FHD_SELF_STATE`, `_DURATION_<id>` > `_DURATION` > `SkillDuration` > `maxTurns` | stesso plugin | DATI |
| Recupero vitale | `FHD_LIFESTEAL_*`, `FHD_CAST_HEAL_MHP_RATE`, `FHD_REACTIVE_HEAL_RATE`, `FHD_CONVERGENCE_HEAL_*` | FusionCombat, `FHD_RessawCombat`, `FHD_CombatStats` | DATI; tetto, arrotondamento e «Rigenerazione PS» CODICE |
| Impatti multipli | ABS `repeat`/`repeatOnUse`/`repeatDelay`, `FHD_RANDOM_HIT_COUNT`/`WAVE_COUNT`, `FHD_SWEEP_RADII`, `FHD_BUBBLE_COUNT` | Alpha ABS, FusionCombat, Ressaw | DATI |
| Elemento | `damage.elementId`, `FHD_DOT_ELEMENT`, `<fhd_class_element>` | `FHD_ElementalDamage`, `FHD_StaffCombat` | DATI |
| Descrizioni | chiavi `{db[3].…}` con macro `{{fhd:…}}` | `FHD_DescriptionSync` | DERIVATO: i numeri seguono i dati, non vanno riscritti a mano |
| `<SkillTarget>` | skill | `FHD_SkillData` | DESCRITTIVO |
| `<SkillDuration>` | skill | **runtime** (ripiego di durate, Frattura) | DATI, anche se sembra solo testo |
| `SkillCooldownLevel`, `SkillCostLevel` | non presenti in 31–48 | solo schede | DESCRITTIVO; la ricarica vera è `reloadTime` |
| `<No Recover All Clear>` sulle skill | Hex | nessun plugin attivo lo legge lì | DESCRITTIVO |
| `FHD_CONVERGENCE_MARK` | stato 118 | solo `FHD_DescriptionSync`; l'effetto usa l'ID 118 | NON CERTO / CODICE |

### 3.2 Meccaniche legate agli ID (CODICE)

| Abilità / stato | Vincolo | Dove |
| --- | --- | --- |
| 41–48 | Ressaw applica stati, cure e sacrificio **solo** a questo intervallo | `FHD_RessawCombat.js:207-210` |
| 46, stati 106–107 | esplosione di Annegamento e timer | `FHD_RessawCombat.js:252` |
| 47, stato 118 | danno da `FHD_DAMAGE_MHP_RATE`: la formula nei dati è DESCRITTIVA | `ZDP_FusionCombat_AlphaABS.js:2686` |
| 48 | `max(Potere × ATK_RATE − RES × (1 − IGNORE_RATE), 1)`: formula nei dati DESCRITTIVA | `ZDP_FusionCombat_AlphaABS.js:2689` |
| 30 (o 32) | abilità base dei danni derivati (Spirito, periodici) | `ZDP_FusionCombat_AlphaABS.js:1277` |
| 101, 102, 108, 109, 118 | costanti di stato | `ZDP_FusionCombat_AlphaABS.js:741-745` |
| 344–347, 348 | mosse del bastone | `FHD_StaffCombat.js:43-44` |

Conseguenza: **gli ID non si rinumerano** e «Nuova abilità di Ressaw» non è un'operazione solo dati.

### 3.3 Armi e mosse

| Dato | Dove | Consumatore | Classe |
| --- | --- | --- | --- |
| Sequenza leggera e pesante | arma: `<meleeComboSkills>`, `<meleeHeavySkill>`, `<meleeComboWindow>`, `<meleeHeavyHold>` | `FHD_MeleeComboBridge` (`comboProfile`, :424) | DATI |
| Ripiego spada 3, 4, 5, 6 e pesante 7; tempi 0,45 / 0,85 / 0,65 s | parametri del plugin | idem | PARAM |
| Mosse del bastone | codice | `FHD_StaffCombat` | CODICE (`<staffPtCost>` DATI) |
| Danno, tempi, ripetizioni, linea | abilità della mossa: formula, `<ABS>`, `<fhdMeleeLineWidth>` | motore, Alpha ABS, bridge | DATI |
| Profilo di danno dell'arma (armi da fuoco) | `<attackDamageRate/FlatDamage/DefenseRate/Interval/Range/…>`, `customProperties` della copia | `FHD_WeaponCombatProfile` | DATI; **sostituisce** la formula dell'abilità |
| Armi da fuoco | `<magazineSize>`, `<reloadDuration>`, `<firearm*>` | `FHD_Firearms` | DATI; valori predefiniti PARAM |

38 abilità sono mosse d'arma (3–7 della spada, 343 della pistola, 344–348 del bastone, 349–375):
una mossa è condivisa da molte armi (35 spade usano il ripiego), quindi va sempre mostrato «usata da».

### 3.4 Nemici e boss

`Enemies.json` (statistiche e note), `data/FusionCombat.json` (boss, azioni, ricompense),
`FusionEncounters.json`, `FusionActionCatalog.json`, abilità oltre l'ID 80. Consumatori speciali:
`FHD_EnemyScaling`, `FHD_KhariBoss` (abilità 416 nel codice), `FHD_ArcAttack` (`<fhdNoTelegraph>`),
`FHD_EnemyAttackTelegraph`. **Nessun workspace di Studio modifica oggi le abilità nemiche tranne Arsenale.**

### 3.5 Altri file

- `System.json`: elementi, tipi arma, tipi abilità (nomi per le scelte).
- `FHD_CharacterLayers.json`: di Studio (`sources`, `attackSources`) con sezione `export` letta da
  `FHD_PlayerEquipmentVisuals`. Le animazioni riferiscono le mosse come `sword/leggero-1`.
- `FHD_Shield`: usato da altri contenuti, non dalle abilità 31–48.
- Curve di classe (`Classes.json`): le quattro classi hanno le stesse curve (PS 450 → 4725 tra Lv1 e Lv50).
  Da esse dipendono riferimento Normale e scaling: trattarle come modifica ad alto rischio.

### 3.6 Lavoro in corso, escluso

`ZDP_FusionCollisions`, `data/fusion/collisions.json`, `tileset-collisions.json`, geometria d'attacco
e la vista Attacchi/animazioni. L'audit non propone modifiche a queste aree; il «Combat
Environmental Collision Audit» resta non avviato.

## 4. Audit di ZIAP Studio

### 4.1 Cosa esiste e si riusa

| Componente | Cosa fa | Riuso | Limite |
| --- | --- | --- | --- |
| `NotetagParser` / `NotetagPatchSerializer` | parsing con posizioni, patch conservativa | **base unica** | riconosce solo tag su riga propria; il gioco li legge ovunque |
| `JsonTextPatchSerializer` | riscrive solo i valori toccati | sì | modifica record esistenti, non ne crea |
| `DocumentEditSession` / `ChangeSet` | Undo/Redo, sporco, percorsi JSON | sì | una per scheda, non per file |
| `ProjectWriteCoordinator` | hash atteso, lock tra processi, sostituzione atomica, blocco con RPG Maker | sì, invariato | **un file alla volta** |
| `ProjectChangeMonitor` | avvisi di modifiche esterne | sì | solo consultivo |
| `FusionSkillWorkspaceService` (1735 righe) | inventario, riferimenti, diagnosi, DoT | da scomporre | interpreta con regole proprie (no B2, no conversione, no legami di classe) |
| `FusionSkillFieldEditor` | da valore di form a patch | sì, quasi intatto | |
| `FusionSkillEditorCatalog` | campi dichiarativi | sostituire con schema tag | copre pochi tag; `SkillDuration` classificata come presentazione |
| `CharacterAttackReader` + `AttackInventory` | mosse per tipo d'arma | **base del modello Mossa** | legge `Weapons`/`Skills` per conto suo; ricava il bastone leggendo il sorgente JS con regex |
| `WeaponAdvanced*`, `WeaponNotetagCatalogProvider` | tag delle armi | sì, resta in Armi | terzo modo di leggere i tag |
| `FusionEnemyAuthoringService`, `FusionBossAuthoringService` | salvataggio su più file | esempio | preparano tutto e poi scrivono in sequenza; un errore a metà lascia file già scritti |
| `StoryCompositionService` + `StoryCompositionRecoveryStore` | commit con recupero | modello per il recupero | specifico di Storia |
| Localizzazione (`CompositeLocalizationTextResolver`) | risolve le chiavi | sì | in sola lettura per Classi v1 |

### 4.2 Sovrapposizioni e rischi

1. **Almeno quattro lettori di note** (skill, attacchi, armi, nemici/boss) oltre al parser comune.
2. **Più rappresentazioni dello stesso record**: un'abilità è letta da Arsenale, Boss, Nemici,
   Armi (abilità d'attacco) e Aspetto personaggio, ciascuno con il proprio modello.
3. **Sessioni indipendenti sullo stesso file**: la seconda che salva trova l'hash cambiato e
   riceve «modificato esternamente». È sicuro, ma con Classi + Combattimento armi + Stati aperti
   insieme sarebbe continuo.
4. **Nessun aggiornamento tra schede**: il monitor ignora di proposito le scritture di Studio.
5. I controlli di completezza di Arsenale richiedono tag che le abilità 31–48 non hanno
   (`SkillCooldownLevel`, `SkillCostLevel`): non misurano più la completezza reale.
6. `Classes.json`, `States.json` e `Skills.json` nelle tabelle generiche sono in sola lettura:
   **`States.json` e `Classes.json` non hanno oggi alcun editor.**

## 5. Mappa delle responsabilità

| Workspace | Possiede (scrive) | Consulta | Non fa |
| --- | --- | --- | --- |
| **Classi** | identità della classe; abilità con `<fhd_class>`; stati applicati da quelle abilità; sblocco | armi, riferimento Normale, parametri plugin | formule del motore, riferimento Normale |
| **Combattimento armi** (nuovo, singolare) | abilità che sono mosse; sequenze per famiglia; tag combo delle armi; varianti | animazioni | statistiche dell'oggetto |
| **Armi** (esiste) | oggetto equipaggiabile: statistiche, rarità, requisiti, perk, profilo, override | «Mosse associate» con salto a Combattimento armi | modificare l'abilità della mossa |
| **Aspetto personaggio** (esiste) | spritesheet, Aseprite, layer, pose, fotogramma d'impatto | elenco mosse e tempi dal modello condiviso | gameplay |
| **Nemici / Boss** (esistono) | schede, azioni, sequenze; abilità nemiche tramite la scheda condivisa | stati | |
| **Stati** (futuro) | tutti gli stati | «applicato da» | |
| **Arsenale abilità** | in dismissione | | |

Regola di proprietà: **un record ha un solo servizio che lo scrive**; più viste possono incorporare
la stessa scheda modificabile. Un'abilità si modifica nella scheda del suo proprietario
(classe, mossa, nemico), che è lo stesso componente ovunque.

## 6. Architettura proposta

```text
Viste:     Classi | Combattimento armi | Armi | Aspetto | Nemici/Boss | Stati
              \            |              |       |           |        /
ViewModel:   AbilityEditor e StateEditor condivisi (nessun ViewModel dipende da un altro)
              |
Semantica:   ZiapStudio.Core/Fusion/Combat
             - TagSchema      (nome, tipo, unità, precedenza, consumatore, provenienza)
             - AbilityModel, StateModel, ClassModel, MoveModel, AttackRef
             - ReferenceIndex («usato da»)
             - EffectiveValues (catene di precedenza; solo risoluzione, nessun danno)
              |
Documenti:   CombatDocumentStore: UNA sessione per file, condivisa, con notifiche
              |
Scrittura:   CombatChangeTransaction -> ProjectWriteCoordinator (invariato)
```

### 6.1 Identità

- `RecordRef(file, id)` per abilità, stato, classe, arma, nemico. Gli ID non cambiano mai.
- `MoveId = famiglia/posizione` (`sword/leggero-1`), la chiave già usata dalle animazioni;
  `MoveRef(MoveId, skillId, armi)`. Una sequenza che cambia lunghezza deve segnalare le
  animazioni rimaste senza mossa.
- Le relazioni sono calcolate dai dati (`ReferenceIndex`), mai memorizzate in un secondo file.
- Le note non vengono rigenerate: si correggono solo gli intervalli toccati, così i tag sconosciuti
  restano byte per byte.

### 6.2 Un solo schema dei tag

Lo schema sostituisce `FusionSkillEditorCatalog`, `SkillTagsHandled`, `StateTagsHandled` e le
letture sparse. Proposta (decisione D1): un file **di Fusion**, `data/fusion/combat-authoring.json`,
con tag, tipi, consumatori, meccaniche legate agli ID e blocchi di sola lettura, più un test in
Fusion che fallisce se un tag usato nei dati non è dichiarato o il consumatore non esiste. Così chi
cambia un plugin aggiorna il contratto nello stesso commit. Studio ha una copia minima di ripiego e,
senza il file, apre tutto in sola lettura ciò che non conosce.

### 6.3 Niente secondo motore

Studio **risolve** (quale valore vince, da dove viene) ma **non calcola** danni o cure. Per le
anteprime numeriche (fase successiva, decisione D2): uno script di Fusion che carica i plugin veri
in un contesto isolato, come fanno già i test, e restituisce le schede risolte in JSON; Studio lo
esegue se disponibile, altrimenti mostra la formula e «non calcolato». Le varianti di
accumulo/priorità (CC1a, CV1, Sussurro) si descrivono, non si simulano.

### 6.4 Sessioni, anteprima, Undo

- Lo store apre `Skills.json`, `States.json`, `Classes.json`, `Weapons.json`, `Enemies.json` una
  volta sola; anche la tabella database generica e il workspace Armi usano la stessa sessione.
- A ogni modifica le viste ricostruiscono i soli modelli interessati.
- **Undo/Redo per gesto** (un'operazione che tocca più file si annulla insieme), con cronologia del
  progetto e indicazione della scheda che l'ha prodotta.
- **Anteprima prima di salvare**: elenco vecchio → nuovo in parole (abilità, campo, file, «usata da»).

## 7. Sicurezza e sincronizzazione

1. **Coordinatore invariato.** `data/*.json` e `plugins.js` restano bloccati con RPG Maker aperto;
   dopo la chiusura, rivalidazione. Per bilanciare in Studio RPG Maker va chiuso.
2. **Salvataggio su più file**, onesto: non è una transazione atomica. Si preparano tutti i byte,
   si controllano tutti gli hash, si scrive una copia degli originali e un diario in
   `.ziap/recovery/combat/`, si scrivono i file uno alla volta, si elimina il diario. Se una
   scrittura fallisce si ripristinano i file già scritti, solo se il loro hash è quello appena
   scritto da Studio; altrimenti si ferma e si mostra il recupero. All'avvio, un diario rimasto
   viene proposto all'utente.
3. **Conflitto esterno**: nessun rebase automatico. Si mostra cosa è cambiato; l'utente ricarica
   (le proprie modifiche vengono riapplicate solo ai campi non toccati da fuori, su conferma).
4. **Valori protetti**: riferimento Normale sempre sola lettura; le otto baseline di Reuef segnate
   come protette, con conferma esplicita per sbloccarle (decisione D4).
5. **Documentazione**: `AGENTS.md` richiede FormulaBook, SkillBook, roadmap e report aggiornati per
   ogni cambio di valore. Studio non li riscrive: al salvataggio produce un resoconto in
   `.ziap/combat-changes/` (data, file, record, campo, prima, dopo) da cui si aggiornano.
6. **Test di Fusion**: molte aspettative fissano i valori delle baseline. Un test rosso dopo una
   modifica è atteso e va letto, non adattato per farlo passare.
7. **Salvataggi di gioco**: mai aperti né scritti. Avviso se si tocca un dato che vive nei
   salvataggi (copie di armi, stati attivi).

## 8. Classi, prima versione

Obiettivo: bilanciare Ressaw, usando Reuef come verifica.

**Schermata.** Barra delle quattro classi (colore e icona dal dato). Per la classe scelta:
intestazione (nome, elemento, descrizione risolta, abilità gratuite); elenco 2 Hex + 6 di classe
(Edre e Dniw: «segnaposto»); scheda dell'abilità.

**Scheda dell'abilità**, nell'ordine:

1. Riassunto: modello di danno (**M0**, **B2**, **plugin**), costo, ricarica, bersaglio.
2. Danno e coefficienti: campi modificabili; per B2 statistica, moltiplicatori, peso; per 47/48 i
   tag veri, con la formula dei dati marcata «non usata dal gioco».
3. Tempi e impatti: `<ABS>`, ripetizioni, ondate, area.
4. Effetti e stati: ogni stato applicato, con i suoi valori modificabili sul posto, la catena di
   durata («vince `FHD_SELF_STATE_DURATION_114`») e «usato anche da».
5. Recupero, sacrificio, conversione.
6. Regole fisse (CODICE): CC1a, CV1, ID obbligati, con spiegazione e riferimento.
7. Sblocco. Nota grezza in sola lettura.

**Copertura richiesta**

| Voce | v1 |
| --- | --- |
| M0 e B2 | rappresentati; coefficienti modificabili; nessun numero calcolato |
| Costi PT e Hex, cooldown, durate | modificabili, con catena di precedenza |
| Combustione, CC1a | parametri modificabili; priorità sola lettura |
| Spirito della Fiamma, Sussurro, Frattura | modificabili i tag degli stati; regole di accumulo sola lettura |
| Fioritura e CV1 | coefficienti modificabili; modello sola lettura |
| Potenziamenti di classe | tratti e `FHD_*` dello stato modificabili |
| Recupero vitale, impatti multipli | modificabili |
| Meccaniche Ressaw | valori `FHD_*` modificabili; bolle, immunità, confusione, raduno: regole sola lettura |
| Curve di classe, riferimento Normale, parametri plugin | sola lettura |
| Creare o eliminare abilità, classi, stati; testi localizzati | fuori dalla v1 |

## 9. Dismissione di Arsenale abilità

| Funzione attuale | Destinazione | Quando si può togliere |
| --- | --- | --- |
| Inventario abilità di Yato (classe, slot) | Classi | dopo FCA.2 |
| Modifica campi RPG Maker, danno, `<ABS>`, tag | `AbilityEditor` condiviso | dopo FCA.2 |
| Notetag non catalogati, aggiunta di tag | sezione «Avanzate» di `AbilityEditor` | dopo FCA.2 |
| Categoria Armi fisiche | Combattimento armi | dopo FCA.5 |
| Categoria Nemici | Nemici / Boss | dopo FCA.6 |
| Albero abilità e «Altro» | elenco tecnico «Abilità non assegnate» (decisione D5) | dopo FCA.6 |
| Collegamenti agli stati, DoT effettivo | `StateEditor` + `EffectiveValues` | dopo FCA.1 (lettura) |
| Riferimenti (classe, arma, nemico) | `ReferenceIndex` | dopo FCA.1 |
| Ricerca, filtri, intestazioni di sezione | ogni workspace; ricerca globale record | dopo FCA.6 |
| Diagnosi (slot doppi, stati mancanti, ABS non valido, tag obsoleti) | provider di Pre-Flight del combattimento | FCA.1 |
| Controlli di completezza | riscritti sullo schema tag | FCA.1 |

Ordine: estrarre i servizi → nuove viste → Arsenale in sola lettura con rimandi → rimozione di
navigazione, provider, documento e vista. I test esistenti (`FusionSkillWorkspaceTests`) migrano
sui servizi, non si cancellano.

## 10. Decisioni del Game Designer (definitive, 15 dicembre 2026)

| ID | Decisione |
| --- | --- |
| D1 | `data/fusion/combat-authoring.json` è il contratto versionato fra Fusion e Studio. Non copia i coefficienti e non è un motore. Con prove di copertura, compatibilità e semantica: il nome di un tag in un plugin non dimostra che Studio lo interpreti |
| D2 | Anteprime numeriche in FCA.3. FCA.2 accettata basta per riprendere Ressaw |
| D3 | Stati condivisi modificabili dal contesto delle abilità, con dipendenze, utilizzatori e baseline in evidenza; distinti applicazione, consumo e interazione; dipendenze non risolte dichiarate |
| D4 (**rivista il 15 dicembre 2026**) | ~~Blocco automatico delle otto baseline di Reuef~~ → **sostituita**: tutte le abilità sono modificabili per impostazione predefinita; le otto baseline restano registrate come «Primo bilanciamento — V1.0» (riferimento, scostamenti rilevati, ripristino su richiesta); la **protezione è facoltativa**, per baseline, e la attiva il Game Designer. Quando è attiva vale anche per i record condivisi. Il decisione originale (blocco di default con sblocco confermato) è superata |
| D5 | Elenco tecnico «Abilità non assegnate» in sola lettura, dagli strumenti database; non un nuovo Arsenale. Record tecnici, azioni virtuali, Guardia e Schivata preservati |
| D6 | Combattimento armi è un workspace a sé, con il modello delle mosse e gli identificativi di Aspetto personaggio; FCA.5 non interferisce con le animazioni |
| D7 | Curve di classe in sola lettura; riferimento Normale protetto. La progressione si rivede in una fase di bilanciamento dedicata |
| D8 | `abilityProfiles` resta, non modificabile in Studio, ma la sua precedenza va mostrata: valore effettivo, oppure non risolto e campi sottostanti non modificabili |
| D9 | Nomi, descrizioni e tooltip restano di Localizzazione; Classi li mostra risolti e conserva le macro di `FHD_DescriptionSync` |

## 11. FCA.1 (realizzata)

**Fusion** (nessun plugin, database o riferimento toccato): `data/fusion/combat-authoring.json` 1.0.0,
`tools/test_fhd_combat_authoring.js`, `docs/FHD_CombatAuthoring.md`,
`docs/FHD_SkillBook_D1_Verifica_2026-12-15.md`.

**Studio:**

| Livello | Dove |
| --- | --- |
| Contratto, precedenze, formule M0, `ReferenceIndex`, modelli | `ZiapStudio.Core/Fusion/Combat/` |
| Lettura del progetto e costruzione (valori effettivi, riferimenti, diagnosi) | `ZiapStudio.Services/Fusion/Combat/` |
| `Database → Classi` nei progetti Fusion (gli altri restano sulla tabella generica) | `FusionClassDocumentProvider`, `ClassWorkspaceView`, `Assets/ClassWorkspace/` |
| Arsenale: avvisi sui valori non interpretati; `FHD_SPIRIT_DURATION` non è più dato per obsoleto | `FusionSkillWorkspaceService` |

**Limiti dichiarati**

- Sola lettura: nessuna modifica, Undo o salvataggio (FCA.2). Il blocco delle baseline è **mostrato**, non
  ancora applicato: Arsenale può ancora scrivere sulle abilità di Reuef.
- Nessun numero calcolato (FCA.3). Le macro `{{fhd:…}}` nelle descrizioni sono mostrate come etichette: il
  valore lo calcola il gioco.
- La priorità CC1a, CV1, l'accumulo del Sussurro, cure e controllo sono descritti, non provati dai casi di
  conformità (li provano i test di Fusion).
- `ReferenceIndex` vede dati, tag e legami del contratto: non ciò che altri plugin applicano per ID.
- Non fatti, perché di fasi successive: elenco «Abilità non assegnate», scheda Stati globale, abilità
  nemiche, Combattimento armi, sessioni condivise.
- La tabella database generica «Classi» nei progetti Fusion è sostituita dal workspace.

Schermate dall'applicazione reale: cartella `docs/fca1/`.

## 12. FCA.2a: infrastruttura di editing (realizzata)

Dettagli, censimento delle scritture, test e verifiche nel [report](FusionCombatAuthoringReport_FCA1_FCA2a.md).

- **CombatDocumentStore**: una sessione per progetto e file, condivisa da Arsenale, tabelle database e workspace;
  le viste non dipendono l'una dall'altra e non perdono le modifiche non salvate. Gesti con provenienza,
  Annulla/Ripeti per gesto anche su più file (un gesto non si annulla finché uno più recente tocca gli stessi file).
- **Protezione delle baseline (D4)** applicata dal servizio (`IEditGuard`) a ogni modifica, a Ripeti e alla
  convalida del salvataggio: record della baseline, dipendenze tecniche e stati collegati; dipendenza non risolta o
  contratto inutilizzabile = rifiuto; `Classes.json` in sola lettura; sblocco con conferma e riblocco; stati
  distinti (bloccata, sbloccata, applicata o solo informativa, disallineata, modifica non salvata).
- **Contratto 1.1.0**: `baselineDependencies` e `baselineRecords` (impronte SHA-256 della riga del record), generati
  da `tools/build_combat_baselines.js` e verificati dai test di Fusion e di Studio.
- **Salvataggio su più file** con preflight, copia degli originali, journal persistente, verifica, rollback
  condizionato agli hash e recupero all'apertura del progetto. **Non atomico**; `.ziap/recovery/` si ignora da sola
  in Git; resoconto semantico in `.ziap/combat-changes/`.
- **Non incluso** (FCA.2b): controlli di modifica nel workspace Classi, validazione end-to-end, modalità
  di riepilogo della sostenibilità (cure, recupero PT, sacrifici, immunità, potenziamenti).

## 13. Gate FCA.2a e FCA.2b: editor Classi (realizzata)

Dettagli, matrice dei campi, test, prove nel motore e screenshot nel [report FCA.2b](FusionCombatAuthoringReport_FCA2b.md).

**Gate FCA.2a (ACCEPTED).** Conteggio dei test chiarito; nessun percorso di scrittura non protetto; quattro lacune chiuse:
`ProjectWriteCoordinator.GuardTarget/Authorize` (nessun servizio che passi dal coordinatore può scrivere `Skills.json`,
`States.json`, `Classes.json`, il riferimento Normale o il contratto senza l'autorità dello store); modifiche pendenti
senza scheda (la chiusura dell'app o il cambio di progetto le chiede); contratto cambiato fuori durante la sessione
(riletto prima di convalidare il salvataggio); conferma delle modifiche anche dopo il clone di un progetto.

**Editor.** I campi hanno un collegamento di modifica (`CombatEditBinding`) calcolato da Studio dal contratto e dai
dati: file e record, tag, chiave `<ABS>`, campo del record o coefficiente M0, tipo di controllo, conversione fra valore
mostrato e memorizzato (percentuali ×100, cariche Hex ÷10000), intervalli, opzioni. La pagina invia soltanto la chiave del
collegamento e il valore digitato; il servizio (`CombatEditService`) risolve tutto da capo. Nessun campo è modificabile
senza collegamento: i campi calcolati o descrittivi sono in sola lettura.

- **Formule**: mai interpretate. M0: cambia solo il coefficiente di una forma riconosciuta; B2: i tag letti dal
  resolver; 47 e 48: i coefficienti runtime, mai la formula RPG Maker inutilizzata.
- **Precedenze**: un valore effettivo modifica la fonte che vince nella catena del contratto; il ripiego nascosto
  (scala B2, tag dell'abilità che vince, parametro del plugin) si vede ma non è modificabile.
- **Flusso**: bozza → anteprima prima/dopo (campo, record, file, baseline, abilità che condividono lo stato) → «Applica»
  (un gesto, un solo Annulla, solo in memoria) → «Salva» (salvataggio coordinato dello store, resoconto semantico).
  Nessun salvataggio automatico.
- **Sostenibilità**: seconda modalità del Bilanciamento; ogni voce dice quando agisce (al lancio, per impatto riuscito,
  al secondo, in reazione) e non somma valori teorici.

## 14. FCA.2c: Class Authoring Readiness (realizzata)

Dettagli nel [report FCA.2c](FusionCombatAuthoringReport_FCA2c.md). `CombatEditBinding` ha un nuovo tipo `trait` (codice, dataId, posizione); `CombatEditService` riscrive l'elenco `traits` con un solo valore cambiato e rifiuta una posizione che non corrisponde più. Il costo Hex (`tpu_cost`) non ha più un collegamento di modifica; le posizioni (`fhd_class_slot`) sono uniche per classe e ≥ 1. `CombatDocumentStore.SaveAllAsync` salva tutti i gesti pendenti. La prova nel motore valuta i tratti con `js/rmmz_objects.js`. Le condizioni e i valori fissati nei plugin (per esempio i 15 s del recupero PT di Prezzo dell'Abisso) sono dichiarati, non modificabili.

## 15. Revisione D4: baseline come riferimento, protezione facoltativa

Decisione del Game Designer (15 dicembre 2026): Reuef Baseline 1.0 è il **primo bilanciamento**, non un bilanciamento definitivo, e va modificato liberamente in vista delle revisioni con il Combat Designer. Dettagli e verifiche nel [report](FusionCombatAuthoringReport_D4Revision.md). Il checkpoint `checkpoint/fca-class-authoring-1` resta com'è.

- **Predefinito:** nessuna protezione attiva; ogni abilità e stato è modificabile nel rispetto delle validazioni semantiche (unità, intervalli, formule non interpretate, curve delle classi e riferimento Normale in sola lettura, una carica per Hex, posizioni uniche).
- **Primo bilanciamento — V1.0:** conservato integralmente in `data/fusion/combat-baseline-v1.json` (le righe approvate dei 20 record, con le impronte del contratto 1.2.0). Per ogni campo Studio mostra: valore V1.0, valore corrente, valore modificato non salvato (bozza / applicato in memoria), scostamento dal V1.0 (anche per il disco). Una modifica **non** aggiorna la baseline.
- **Protezione facoltativa** (`CombatBaselineService.Protect/Unprotect`): attivata di proposito per una baseline, rifiuta le modifiche ai suoi record e a quelli che condivide (stati, dipendenze tecniche), anche a Ripeti e al salvataggio; con una protezione attiva e un contratto illeggibile si rifiuta tutto invece di indovinare. Non è persistente: vale fino alla disattivazione o alla chiusura del progetto.
- **Ripristino:** «Ripristina i valori del V1.0» prepara una bozza con i valori approvati dei campi scostati; passa dalla normale anteprima (con le abilità che condividono lo stato), si applica con un solo Annulla e si salva come ogni altra modifica; il risultato coincide byte per byte con i dati approvati.
- **Stati condivisi senza protezioni:** l'anteprima mostra le abilità coinvolte e non impone sblocchi.
- **Invariati:** `CombatDocumentStore`, `ProjectWriteCoordinator` (guardia di scrittura), validazione, Annulla/Ripeti, conflitti, journal e recupero, riferimento Normale e curve di classe.

## 16. Catalogo delle formule (contratto 1.3.0)

Approvato il 15 dicembre 2026; dettagli nel [report](FusionCombatFormulas_Report.md). `CombatFormulaCatalog` legge `formulas` dal contratto con tolleranza (definizione assente o non valida = non disponibile); `CombatFormulaService` aggancia i modelli ai campi correnti del workspace; la pagina mostra la sezione «Formule e meccaniche» nelle schede e la sottoscheda «Formule». Classificazione per uso; runtime, classificazione e bilanciamento sono informazioni indipendenti. La politica D4 è invariata.

## 17. Tipografia matematica (contratto 1.4.0)

KaTeX 0.19.1 locale, componente condiviso `Assets/Math`, `mathBlocks` opzionali e notazione `latex` delle tabelle; `expression` originale resta il fallback. 24 modelli riesaminati, 20 con 35 blocchi. Sorgente descrittivo mai eseguito, coefficienti correnti dal servizio esistente. Compatibilità additiva con schema 1; nessuna modifica D4 o FCA.3. Sicurezza, copertura, test, prova offline e screenshot nel [report](FusionCombatMath_Report.md).

Accettazione e consolidamento: [checkpoint Class Authoring 2](FusionCombatAuthoringCheckpoint2.md). Le etichette testuali omettono `latex`; solo i simboli usano KaTeX. Ressaw implementata è «In attesa del primo bilanciamento». Nessuna variazione delle condizioni dei rami CV1.
