# Report FCA.2b: editor Classi (15 dicembre 2026)

**Stato:** FCA.2a **ACCEPTED** dopo il gate; **FCA.2b realizzata, in attesa della revisione del Game Designer.** Nessun commit, push o pubblicazione. FCA.3 non avviata; PAB, Ressaw e PT02 restano in pausa.

## 1. Gate FCA.2a

**1. Conteggio dei test.** Non c'era alcuna perdita: i due numeri non erano confrontabili.

| Misura | Services | ViewModels | Totale |
| --- | ---: | ---: | ---: |
| `e733dff` (nessuna modifica), copia pulita | 1.034 | 65 | 1.099 |
| FCA.1 (+16 casi del workspace) | 1.050 | 65 | **1.115** |
| FCA.2a (+26 casi) | 1.076 | 65 | 1.141 |
| FCA.2b (dopo il gate: +33 casi) | 1.109 superati + 1 fallito = 1.110 | 65 | 1.174 superati, 1 fallito |

Il «1.115» della FCA.1 sommava Services e ViewModels; il «1.076» della FCA.2a era solo Services. Stessa soluzione (`ZiapStudio.sln`), nessun filtro, stessa configurazione; i due progetti di test sono gli stessi e nessun test è stato rimosso o non rilevato (verificato con `--list-tests`). L'unico fallito è `ProjectProviderServiceTests.BuildExplorerAsync_BuildsSemanticRpgMakerMzTree`, già fallito su `e733dff` (attende solo le mappe sotto «World»; l'albero ha anche «Collegamenti mappe»). Non l'ho adattato.

**2. Percorsi di scrittura.** Il censimento era corretto: nessun servizio scrive `Skills.json`, `States.json` o `Classes.json` fuori dalle sessioni dello store (Nemici, Boss, Premi, Prismatico, Armi, Aspetto scrivono i propri file). Per non dipendere da un censimento, ho aggiunto una **difesa in profondità** nel coordinatore: `ProjectWriteCoordinator.GuardTarget/Authorize`. Quei tre file, il riferimento Normale e il contratto si scrivono solo con l'autorità dello store (il salvataggio e il recupero); qualsiasi altro servizio che passi dal coordinatore riceve `ProtectedTarget`. Test: `AnyOtherWriter_GoingThroughTheCoordinator_IsRefusedOnProtectedFiles`.

**3. Casi verificati** (test su fixture isolate): riblocco con modifiche non salvate (restano visibili, non si salvano, Annulla le toglie); sblocco di una baseline con record condiviso da un'altra (resta rifiutato finché non si sbloccano tutte); chiusura del progetto con modifiche pendenti; recupero del journal con modifiche esterne (non si sovrascrive nulla, il journal resta); contratto cambiato fuori durante la sessione; nessuna approvazione automatica dopo il salvataggio (le impronte del contratto non cambiano, la baseline risulta «disallineata» e lo sblocco resta finché non si toglie).

**4. Il recupero rispetta coordinatore e blocco RPG Maker.** Passa da `ProjectWriteCoordinator.WriteAsync`: con RPG Maker aperto non scrive; chiuso RPG Maker chiede comunque la rivalidazione. Test: `Recovery_GoesThroughTheCoordinator_SoRpgMakerStillBlocksIt`.

**Lacune trovate e chiuse nel gate** (nessuna regressione, nessun percorso di scrittura non protetto):
- *Modifiche pendenti senza scheda.* Chiudere una vista non perde la modifica (voluto), ma la chiusura dell'app o il cambio di progetto vedevano solo le schede: ora chiedono anche le sessioni dello store senza scheda (`OrphanCombatChanges`, salva o scarta).
- *Contratto cambiato fuori durante la sessione.* La protezione veniva calcolata all'apertura: ora il contratto si rilegge prima di convalidare il salvataggio.
- *Clone di un progetto.* Il percorso «Clona e apri» non chiedeva conferma delle modifiche non salvate: ora la chiede come «Apri».
- *Messaggio vuoto* nel salvataggio di un solo file: ora «Salvato data/…».

## 2. Che cosa fa l'editor

Le sei sezioni restano (Generale, Progressione, Hex, Abilità di classe, Stati associati, Bilanciamento). Ogni abilità ha i controlli per funzione, nell'ordine: Danno · Costi · Tempi · Geometria e area · Danno periodico · Impatti e bersagli · Mira · Durata · Recupero · Sacrifici · Conversione · Stati · Marchi · Potenziamenti · Protezioni e controllo · Presentazione · Sblocco.

**Come funziona (architettura).**
- Ogni campo modificabile ha un **collegamento di modifica** (`CombatEditBinding`) calcolato da Studio dal contratto e dai dati: file e record, tag / chiave `<ABS>` / campo del record / coefficiente M0, tipo di controllo, fattore di conversione, intervalli, opzioni. La pagina non decide nulla: invia soltanto la *chiave* del collegamento e il valore digitato, e il servizio (`CombatEditService`) risolve tutto da capo.
- **Tipi coerenti:** percentuali con conversione corretta (15 digitato → `0.15` memorizzato; B2 `5` = 500%; cariche Hex ÷10000), durate in secondi, interi per i conteggi, selettori per statistica / elemento / tipo di colpo, sì-no per i flag supportati, elenco di stati con controllo di esistenza.
- **Nessuna formula JavaScript.** M0: si cambia solo il coefficiente di una forma riconosciuta (il resto della formula resta identico, byte per byte). B2: i tag che il resolver legge. 47 e 48: i coefficienti runtime; la formula RPG Maker inutilizzata è in sola lettura e resta com'è.
- **Precedenze.** Un valore effettivo modifica la fonte che vince nella catena del contratto; il ripiego nascosto (scala B2, tag dell'abilità che vince) si vede come «non usato» e non è modificabile; i valori fissati da un parametro del plugin (`abilityProfiles`) sono in sola lettura con la spiegazione. Gli stati non si duplicano: si modificano dal contesto dell'abilità, e l'anteprima elenca le altre abilità che li condividono.
- **Flusso.** Bozza → anteprima prima/dopo (campo, record, file, baseline coinvolte, abilità che condividono lo stato, errori accanto al campo) → «Applica (un solo Annulla)», solo in memoria → «Salva» (barra di Studio o tasto Salva della pagina; salvataggio coordinato dello store, con resoconto in `.ziap/combat-changes/`). **Nessun salvataggio automatico.** Annulla e Ripeti sono quelli condivisi dello store (anche Ctrl+Z / Ctrl+Y dalla shell).
- **Baseline.** I campi protetti sono disabilitati con la causa; lo sblocco chiede conferma ed elenca i record; i chip distinguono bloccata/sbloccata, protezione applicata o informativa, disco = approvata o diverso, modifica non salvata.
- **Sostenibilità** (seconda modalità del Bilanciamento): recupero PS / PT, sacrifici, conversioni, immunità e pulizie, potenziamenti, durate, ciascuno con il suo *momento* (al lancio, per impatto riuscito, sul danno inflitto o fisso, al secondo, reattivo sul danno subito, per la durata). Non somma valori teorici. Ogni riga porta all'abilità. Le abilità di solo potenziamento mostrano «Nessun colpo offensivo» al posto di «1 impatto». La modalità Offensiva ha danno, periodicità, impatti, costi e ricarica.
- Terminologia: «statistica attuale» al posto di «viva» (UI, test e un testo del contratto, senza cambiare `contractVersion`: era solo la dicitura di una regola).

## 3. Matrice dei campi modificabili (16 abilità)

Generata dal progetto vero in sola lettura (test `Matrix_EverySixteenAbilityHasEditableAndReadOnlyFieldsListed`). I campi in sola lettura sono quelli calcolati o descrittivi (modello, formula, «il coefficiente vale per», tag descrittivi, testo del bersaglio, classe) più, per Reuef, ciò che la baseline protegge finché è bloccata. Ogni riga è modificabile **da Studio** dopo l'eventuale sblocco, non dal gioco senza passare dai servizi.

#### 31 · Torrente di Sanji (B2, baseline: PAB.6.1a)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | B2 · statistica | Skills #31 <FHD_B2_STAT> | select | — |
| Danno | B2 · colpo iniziale | Skills #31 <FHD_B2_INITIAL> | percent | % |
| Danno | B2 · periodico al secondo | Skills #31 <FHD_B2_DOT> | percent | % |
| Danno | B2 · peso della statistica | Skills #31 <FHD_B2_WEIGHT> | percent | % |
| Danno | Tipo di colpo | Skills #31 hitType | select | — |
| Danno | Elemento | Skills #31 damage.elementId | select | — |
| Danno | Critico | Skills #31 damage.critical | boolean | — |
| Danno | Varianza | Skills #31 damage.variance | integer | % |
| Costi | Costo PT | Skills #31 mpCost | integer | PT |
| Costi | Costo Hex | Skills #31 <tpu_cost> | number | cariche Hex |
| Tempi | Ritardo di avvio | Skills #31 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #31 <ABS> reloadTime | seconds | s |
| Geometria e area | Portata | Skills #31 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #31 <ABS> radius | number | caselle |
| Danno periodico | Durata del periodico | Skills #31 <FHD_DOT_DURATION> | seconds | s |
| Danno periodico | Periodico · statistica | Skills #31 <FHD_DOT_STAT> | select | — |
| Durata | Durata dichiarata | Skills #31 <SkillDuration> | seconds | s |
| Stati | Stati su Yato | Skills #31 <FHD_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato | Skills #31 <FHD_SELF_STATE_DURATION> | seconds | s |
| Sblocco | Posizione | Skills #31 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #31 <fhd_class_cost> | integer | — |
| Stato collegato | Intervallo periodico | States #101 <FHD_DOT_INTERVAL> | seconds | s |
| Sostenibilità · Potenziamento | Recupero aggiunto | States #115 <FHD_PARAM_PLUS_LUK> | number | — |
| Sostenibilità · Potenziamento | Maestria Hex aggiunta | States #115 <FHD_CUSTOM_PLUS_1> | number | — |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; No Recover All Clear; Bersaglio (testo della scheda); Classe.

#### 32 · Ustione Infernale (M0, baseline: PAB.6.2b)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Coefficiente M0 | Skills #32 formula (solo coefficiente) | percent | % |
| Danno | B2 · statistica | Skills #32 <FHD_B2_STAT> | select | — |
| Danno | B2 · periodico al secondo | Skills #32 <FHD_B2_DOT> | percent | % |
| Danno | B2 · peso della statistica | Skills #32 <FHD_B2_WEIGHT> | percent | % |
| Danno | B2 · esplosione dello Spirito | Skills #32 <FHD_B2_SPIRIT> | percent | % |
| Danno | B2 · ricaduta dello Spirito | Skills #32 <FHD_B2_SPIRIT_SPLASH> | percent | % |
| Danno | Tipo di colpo | Skills #32 hitType | select | — |
| Danno | Elemento | Skills #32 damage.elementId | select | — |
| Danno | Critico | Skills #32 damage.critical | boolean | — |
| Danno | Varianza | Skills #32 damage.variance | integer | % |
| Costi | Costo PT | Skills #32 mpCost | integer | PT |
| Costi | Costo Hex | Skills #32 <tpu_cost> | number | cariche Hex |
| Tempi | Ritardo di avvio | Skills #32 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #32 <ABS> reloadTime | seconds | s |
| Tempi | Ripetizioni | Skills #32 <ABS> repeat | integer | — |
| Tempi | Intervallo fra ripetizioni | Skills #32 <ABS> repeatDelay | integer | ms |
| Geometria e area | Portata | Skills #32 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #32 <ABS> radius | number | caselle |
| Danno periodico | Durata del periodico | Skills #32 <FHD_DOT_DURATION> | seconds | s |
| Danno periodico | Periodico · statistica | Skills #32 <FHD_DOT_STAT> | select | — |
| Mira | Mira · portata | Skills #32 <FHD_AUTO_TARGET_RANGE> | number | caselle |
| Mira | Mira · cono | Skills #32 <FHD_AUTO_TARGET_FOV> | number | ° |
| Durata | Durata dichiarata | Skills #32 <SkillDuration> | seconds | s |
| Stati | Stati su Yato | Skills #32 <FHD_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato | Skills #32 <FHD_SELF_STATE_DURATION> | seconds | s |
| Marchi | Spirito · durata | Skills #32 <FHD_SPIRIT_DURATION> | seconds | s |
| Sblocco | Posizione | Skills #32 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #32 <fhd_class_cost> | integer | — |
| Stato collegato | Intervallo periodico | States #101 <FHD_DOT_INTERVAL> | seconds | s |
| Stato collegato | Raggio dello Spirito | States #102 <FHD_SPIRIT_CHAIN_RADIUS> | number | caselle |
| Sostenibilità · Sacrificio PS | Sacrificio PS al secondo | States #109 <FHD_HP_DRAIN_RATE> | percent | % |
| Sostenibilità · Potenziamento | Maestria Hex aggiunta | States #109 <FHD_CUSTOM_PLUS_1> | number | — |
| Sostenibilità · Potenziamento | Danno critico aggiunto | States #109 <FHD_CRITICAL_DAMAGE_RATE> | percent | % |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Segue la direzione; Mira automatica; Marchio Spirito applicato; No Recover All Clear; Bersaglio (testo della scheda); Classe.

#### 33 · Richiamo della Determinazione (None, baseline: PAB.6.3a)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Costi | Costo PT | Skills #33 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #33 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #33 <ABS> reloadTime | seconds | s |
| Geometria e area | Portata | Skills #33 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #33 <ABS> radius | number | caselle |
| Durata | Durata dichiarata | Skills #33 <SkillDuration> | seconds | s |
| Sblocco | Posizione | Skills #33 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #33 <fhd_class_cost> | integer | — |
| Sostenibilità · Sacrificio PS | Sacrificio PS al secondo | States #108 <FHD_HP_DRAIN_RATE> | percent | % |
| Sostenibilità · Potenziamento | Danno critico aggiunto | States #108 <FHD_CRITICAL_DAMAGE_RATE> | percent | % |
| Sostenibilità · Potenziamento | Eccedenza di critico in danno | States #108 <FHD_CRITICAL_OVERFLOW_MULTIPLIER> | percent | % |

Sola lettura: Modello; Il coefficiente vale per; Effetto su alleati; Effetto su avversari; Bersaglio (testo della scheda); Classe; Durata dello stato.

#### 34 · Inferno Fiorente (M0, baseline: PAB.6.4a)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Coefficiente M0 | Skills #34 formula (solo coefficiente) | percent | % |
| Danno | B2 · statistica | Skills #34 <FHD_B2_STAT> | select | — |
| Danno | B2 · periodico al secondo | Skills #34 <FHD_B2_DOT> | percent | % |
| Danno | B2 · peso della statistica | Skills #34 <FHD_B2_WEIGHT> | percent | % |
| Danno | Tipo di colpo | Skills #34 hitType | select | — |
| Danno | Elemento | Skills #34 damage.elementId | select | — |
| Danno | Critico | Skills #34 damage.critical | boolean | — |
| Danno | Varianza | Skills #34 damage.variance | integer | % |
| Costi | Costo PT | Skills #34 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #34 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #34 <ABS> reloadTime | seconds | s |
| Tempi | Ripetizioni all'uso | Skills #34 <ABS> repeatOnUse | integer | — |
| Tempi | Intervallo fra ripetizioni | Skills #34 <ABS> repeatDelay | integer | ms |
| Geometria e area | Portata | Skills #34 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #34 <ABS> radius | number | caselle |
| Geometria e area | Velocità del proiettile | Skills #34 <ABS> speed | number | — |
| Geometria e area | Raggio del collider | Skills #34 <ABS> colliderRadius | integer | px |
| Danno periodico | Durata del periodico | Skills #34 <FHD_DOT_DURATION> | seconds | s |
| Danno periodico | Periodico · statistica | Skills #34 <FHD_DOT_STAT> | select | — |
| Durata | Durata dichiarata | Skills #34 <SkillDuration> | seconds | s |
| Stati | Stati su Yato | Skills #34 <FHD_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato | Skills #34 <FHD_SELF_STATE_DURATION> | seconds | s |
| Sblocco | Posizione | Skills #34 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #34 <fhd_class_cost> | integer | — |
| Stato collegato | Intervallo periodico | States #101 <FHD_DOT_INTERVAL> | seconds | s |
| Sostenibilità · Sacrificio PS | Sacrificio PS al secondo | States #110 <FHD_HP_DRAIN_RATE> | percent | % |
| Sostenibilità · Sacrificio PT | Sacrificio PT al secondo | States #110 <FHD_MP_DRAIN_RATE> | percent | % |
| Sostenibilità · Conversione | Conversione · Potere massimo | States #110 <FHD_CONVERSION_POWER> | percent | % |
| Sostenibilità · Conversione | Conversione · danno critico massimo | States #110 <FHD_CONVERSION_CRIT> | percent | % |
| Sostenibilità · Conversione | Conversione · numero di quote | States #110 <FHD_CONVERSION_TICKS> | integer | — |
| Sostenibilità · Conversione | Conversione · peso dei PS | States #110 <FHD_CONVERSION_HP_WEIGHT> | percent | % |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Segue la direzione; Stato all'esecuzione; Proiettile animato; Dimensione del proiettile; Scie dei fendenti; Bersaglio (testo della scheda); Classe.

#### 35 · Canto di Cenere (B2, baseline: PAB.6.5a)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | B2 · statistica | Skills #35 <FHD_B2_STAT> | select | — |
| Danno | B2 · colpo iniziale | Skills #35 <FHD_B2_INITIAL> | percent | % |
| Danno | B2 · periodico al secondo | Skills #35 <FHD_B2_DOT> | percent | % |
| Danno | B2 · peso della statistica | Skills #35 <FHD_B2_WEIGHT> | percent | % |
| Danno | Tipo di colpo | Skills #35 hitType | select | — |
| Danno | Elemento | Skills #35 damage.elementId | select | — |
| Danno | Critico | Skills #35 damage.critical | boolean | — |
| Danno | Varianza | Skills #35 damage.variance | integer | % |
| Costi | Costo PT | Skills #35 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #35 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #35 <ABS> reloadTime | seconds | s |
| Geometria e area | Portata | Skills #35 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #35 <ABS> radius | number | caselle |
| Geometria e area | Velocità del proiettile | Skills #35 <ABS> speed | number | — |
| Danno periodico | Durata del periodico | Skills #35 <FHD_DOT_DURATION> | seconds | s |
| Danno periodico | Periodico · statistica | Skills #35 <FHD_DOT_STAT> | select | — |
| Impatti e bersagli | Ricaduta · raggio | Skills #35 <FHD_SPLASH_RADIUS> | number | caselle |
| Impatti e bersagli | Ricaduta · quota del colpo centrale | Skills #35 <FHD_SPLASH_CENTER_RATE> | percent | % |
| Mira | Mira · portata | Skills #35 <FHD_AUTO_TARGET_RANGE> | number | caselle |
| Mira | Mira · cono | Skills #35 <FHD_AUTO_TARGET_FOV> | number | ° |
| Durata | Durata dichiarata | Skills #35 <SkillDuration> | seconds | s |
| Stati | Stati su Yato | Skills #35 <FHD_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato · {db[4].cantoCenere} (111) | Skills #35 <FHD_SELF_STATE_DURATION_111> | seconds | s |
| Sblocco | Posizione | Skills #35 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #35 <fhd_class_cost> | integer | — |
| Stato collegato | Intervallo periodico | States #101 <FHD_DOT_INTERVAL> | seconds | s |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Senza contatto; Segue la direzione; Un solo bersaglio principale; Mira automatica; Sussurro applicato; Sussurro solo su chi bruciava prima; Bersaglio (testo della scheda); Classe.

#### 36 · Crepuscolo Vampirico (M0, baseline: PAB.6.6a)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Coefficiente M0 | Skills #36 formula (solo coefficiente) | percent | % |
| Danno | B2 · statistica | Skills #36 <FHD_B2_STAT> | select | — |
| Danno | B2 · periodico al secondo | Skills #36 <FHD_B2_DOT> | percent | % |
| Danno | B2 · peso della statistica | Skills #36 <FHD_B2_WEIGHT> | percent | % |
| Danno | Tipo di colpo | Skills #36 hitType | select | — |
| Danno | Elemento | Skills #36 damage.elementId | select | — |
| Danno | Critico | Skills #36 damage.critical | boolean | — |
| Danno | Varianza | Skills #36 damage.variance | integer | % |
| Costi | Costo PT | Skills #36 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #36 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #36 <ABS> reloadTime | seconds | s |
| Geometria e area | Portata | Skills #36 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #36 <ABS> radius | number | caselle |
| Geometria e area | Velocità del proiettile | Skills #36 <ABS> speed | number | — |
| Geometria e area | Limite di bersagli | Skills #36 <ABS> targetLimit | integer | — |
| Geometria e area | Raggio del collider | Skills #36 <ABS> colliderRadius | integer | px |
| Danno periodico | Durata del periodico | Skills #36 <FHD_DOT_DURATION> | seconds | s |
| Danno periodico | Periodico · statistica | Skills #36 <FHD_DOT_STAT> | select | — |
| Durata | Durata dichiarata | Skills #36 <SkillDuration> | seconds | s |
| Recupero | Cura sul danno effettivo | Skills #36 <FHD_LIFESTEAL_RATE> | percent | % |
| Sblocco | Posizione | Skills #36 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #36 <fhd_class_cost> | integer | — |
| Stato collegato | Intervallo periodico | States #101 <FHD_DOT_INTERVAL> | seconds | s |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Segue la direzione; Solo il primo contatto; Correzione del contatto; Proiettile animato; Dimensione del proiettile; Scie dei fendenti; Bersaglio (testo della scheda); Classe.

#### 37 · Ascesa Incandescente (M0, baseline: PAB.6.7a)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Coefficiente M0 | Skills #37 formula (solo coefficiente) | percent | % |
| Danno | Tipo di colpo | Skills #37 hitType | select | — |
| Danno | Elemento | Skills #37 damage.elementId | select | — |
| Danno | Critico | Skills #37 damage.critical | boolean | — |
| Danno | Varianza | Skills #37 damage.variance | integer | % |
| Costi | Costo PT | Skills #37 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #37 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #37 <ABS> reloadTime | seconds | s |
| Tempi | Ripetizioni | Skills #37 <ABS> repeat | integer | — |
| Tempi | Intervallo fra ripetizioni | Skills #37 <ABS> repeatDelay | integer | ms |
| Geometria e area | Portata | Skills #37 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #37 <ABS> radius | number | caselle |
| Geometria e area | Velocità del proiettile | Skills #37 <ABS> speed | number | — |
| Geometria e area | Limite di bersagli | Skills #37 <ABS> targetLimit | integer | — |
| Impatti e bersagli | Raggi dei cerchi | Skills #37 <FHD_SWEEP_RADII> | numbers | caselle |
| Durata | Durata dichiarata | Skills #37 <SkillDuration> | seconds | s |
| Stati | Stati su Yato | Skills #37 <FHD_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato | Skills #37 <FHD_SELF_STATE_DURATION> | seconds | s |
| Stati | Stati rimossi dal bersaglio | Skills #37 <FHD_REMOVE_TARGET_STATES> | stateIds | — |
| Sblocco | Posizione | Skills #37 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #37 <fhd_class_cost> | integer | — |
| Sostenibilità · Potenziamento | Maestria Hex aggiunta | States #112 <FHD_CUSTOM_PLUS_1> | number | — |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Segue la direzione; Animazioni dei cerchi; Scala visiva dei cerchi; Bersaglio (testo della scheda); Classe.

#### 38 · Caduta del Firmamento (B2, baseline: PAB.6.8a)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | B2 · statistica | Skills #38 <FHD_B2_STAT> | select | — |
| Danno | B2 · colpo iniziale | Skills #38 <FHD_B2_INITIAL> | percent | % |
| Danno | B2 · periodico al secondo | Skills #38 <FHD_B2_DOT> | percent | % |
| Danno | B2 · peso della statistica | Skills #38 <FHD_B2_WEIGHT> | percent | % |
| Danno | Tipo di colpo | Skills #38 hitType | select | — |
| Danno | Elemento | Skills #38 damage.elementId | select | — |
| Danno | Critico | Skills #38 damage.critical | boolean | — |
| Danno | Varianza | Skills #38 damage.variance | integer | % |
| Costi | Costo PT | Skills #38 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #38 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #38 <ABS> reloadTime | seconds | s |
| Tempi | Ripetizioni | Skills #38 <ABS> repeat | integer | — |
| Geometria e area | Portata | Skills #38 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #38 <ABS> radius | number | caselle |
| Geometria e area | Velocità del proiettile | Skills #38 <ABS> speed | number | — |
| Danno periodico | Durata del periodico | Skills #38 <FHD_DOT_DURATION> | seconds | s |
| Danno periodico | Periodico · statistica | Skills #38 <FHD_DOT_STAT> | select | — |
| Impatti e bersagli | Impatti casuali totali | Skills #38 <FHD_RANDOM_HIT_COUNT> | integer | — |
| Durata | Durata dichiarata | Skills #38 <SkillDuration> | seconds | s |
| Stati | Stati su Yato | Skills #38 <FHD_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato · {db[4].potenzaFirmamento} (122) | Skills #38 <FHD_SELF_STATE_DURATION_122> | seconds | s |
| Sblocco | Posizione | Skills #38 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #38 <fhd_class_cost> | integer | — |
| Stato collegato | Intervallo periodico | States #101 <FHD_DOT_INTERVAL> | seconds | s |
| Sostenibilità · Potenziamento | Maestria Hex aggiunta | States #122 <FHD_CUSTOM_PLUS_1> | number | — |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Senza contatto; Segue la direzione; Bersaglio (testo della scheda); Classe.

#### 41 · Alterazione Acquatica (M0, baseline: nessuna)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Coefficiente M0 | Skills #41 formula (solo coefficiente) | percent | % |
| Danno | Tipo di colpo | Skills #41 hitType | select | — |
| Danno | Elemento | Skills #41 damage.elementId | select | — |
| Danno | Critico | Skills #41 damage.critical | boolean | — |
| Danno | Varianza | Skills #41 damage.variance | integer | % |
| Costi | Costo PT | Skills #41 mpCost | integer | PT |
| Costi | Costo Hex | Skills #41 <tpu_cost> | number | cariche Hex |
| Tempi | Ritardo di avvio | Skills #41 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #41 <ABS> reloadTime | seconds | s |
| Tempi | Ripetizioni | Skills #41 <ABS> repeat | integer | — |
| Tempi | Intervallo fra ripetizioni | Skills #41 <ABS> repeatDelay | integer | ms |
| Geometria e area | Portata | Skills #41 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #41 <ABS> radius | number | caselle |
| Durata | Durata dichiarata | Skills #41 <SkillDuration> | seconds | s |
| Recupero | Cura al lancio sui PS massimi | Skills #41 <FHD_CAST_HEAL_MHP_RATE> | percent | % |
| Stati | Stati su Yato (Ressaw, al rilascio) | Skills #41 <FHD_RESSAW_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato · {db[4].anelliRisacca} (113) | Skills #41 <FHD_SELF_STATE_DURATION_113> | seconds | s |
| Sblocco | Posizione | Skills #41 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #41 <fhd_class_cost> | integer | — |
| Sostenibilità · Recupero PS | Cura sul danno subito | States #113 <FHD_REACTIVE_HEAL_RATE> | percent | % |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Segue la direzione; No Recover All Clear; Bersaglio (testo della scheda); Classe.

#### 42 · Furia di Umi (M0, baseline: nessuna)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Coefficiente M0 | Skills #42 formula (solo coefficiente) | percent | % |
| Danno | Tipo di colpo | Skills #42 hitType | select | — |
| Danno | Elemento | Skills #42 damage.elementId | select | — |
| Danno | Critico | Skills #42 damage.critical | boolean | — |
| Danno | Varianza | Skills #42 damage.variance | integer | % |
| Costi | Costo PT | Skills #42 mpCost | integer | PT |
| Costi | Costo Hex | Skills #42 <tpu_cost> | number | cariche Hex |
| Tempi | Ritardo di avvio | Skills #42 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #42 <ABS> reloadTime | seconds | s |
| Tempi | Ripetizioni | Skills #42 <ABS> repeat | integer | — |
| Tempi | Intervallo fra ripetizioni | Skills #42 <ABS> repeatDelay | integer | ms |
| Geometria e area | Portata | Skills #42 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #42 <ABS> radius | number | caselle |
| Geometria e area | Velocità del proiettile | Skills #42 <ABS> speed | number | — |
| Impatti e bersagli | Impatti casuali totali | Skills #42 <FHD_RANDOM_HIT_COUNT> | integer | — |
| Impatti e bersagli | Ondate | Skills #42 <FHD_RANDOM_WAVE_COUNT> | integer | — |
| Durata | Durata dichiarata | Skills #42 <SkillDuration> | seconds | s |
| Recupero | Cura sul danno effettivo | Skills #42 <FHD_LIFESTEAL_RATE> | percent | % |
| Recupero | Cura fissa per impatto | Skills #42 <FHD_LIFESTEAL_FLAT> | number | — |
| Stati | Stati su Yato (Ressaw, al rilascio) | Skills #42 <FHD_RESSAW_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato · {db[4].custodeMari} (105) | Skills #42 <FHD_SELF_STATE_DURATION_105> | seconds | s |
| Sblocco | Posizione | Skills #42 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #42 <fhd_class_cost> | integer | — |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Senza contatto; No Recover All Clear; Bersaglio (testo della scheda); Classe.

#### 43 · Frusta della Risacca (M0, baseline: nessuna)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Coefficiente M0 | Skills #43 formula (solo coefficiente) | percent | % |
| Danno | Tipo di colpo | Skills #43 hitType | select | — |
| Danno | Elemento | Skills #43 damage.elementId | select | — |
| Danno | Critico | Skills #43 damage.critical | boolean | — |
| Danno | Varianza | Skills #43 damage.variance | integer | % |
| Costi | Costo PT | Skills #43 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #43 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #43 <ABS> reloadTime | seconds | s |
| Geometria e area | Portata | Skills #43 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #43 <ABS> radius | number | caselle |
| Geometria e area | Spinta | Skills #43 <ABS> impulse | number | — |
| Durata | Durata dichiarata | Skills #43 <SkillDuration> | seconds | s |
| Stati | Stati su Yato (Ressaw, al rilascio) | Skills #43 <FHD_RESSAW_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato · {db[4].vigoreRisacca} (123) | Skills #43 <FHD_SELF_STATE_DURATION_123> | seconds | s |
| Sblocco | Posizione | Skills #43 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #43 <fhd_class_cost> | integer | — |
| Sostenibilità · Potenziamento | Resistenza aggiunta | States #123 <FHD_PARAM_PLUS_DEF> | number | — |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Bersaglio (testo della scheda); Classe.

#### 44 · Benedizione delle Maree (None, baseline: nessuna)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Costi | Costo PT | Skills #44 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #44 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #44 <ABS> reloadTime | seconds | s |
| Geometria e area | Portata | Skills #44 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #44 <ABS> radius | number | caselle |
| Durata | Durata dichiarata | Skills #44 <SkillDuration> | seconds | s |
| Stati | Stati su Yato (Ressaw, al rilascio) | Skills #44 <FHD_RESSAW_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato · {db[4].benedizioneMaree} (114) | Skills #44 <FHD_SELF_STATE_DURATION_114> | seconds | s |
| Stati | Durata degli stati su Yato · {db[4].rigenerazionePT} (117) | Skills #44 <FHD_SELF_STATE_DURATION_117> | seconds | s |
| Sblocco | Posizione | Skills #44 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #44 <fhd_class_cost> | integer | — |
| Sostenibilità · Potenziamento | Resistenza aggiunta | States #114 <FHD_PARAM_PLUS_DEF> | number | — |
| Sostenibilità · Potenziamento | Recupero aggiunto | States #114 <FHD_PARAM_PLUS_LUK> | number | — |
| Sostenibilità · Recupero PT | Recupero PT al secondo | States #117 <FHD_MP_REGEN_RATE> | percent | % |

Sola lettura: Modello; Il coefficiente vale per; Effetto su alleati; Effetto su avversari; Bersaglio (testo della scheda); Classe.

#### 45 · Prezzo dell'abisso (M0, baseline: nessuna)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Coefficiente M0 | Skills #45 formula (solo coefficiente) | percent | % |
| Danno | Tipo di colpo | Skills #45 hitType | select | — |
| Danno | Elemento | Skills #45 damage.elementId | select | — |
| Danno | Critico | Skills #45 damage.critical | boolean | — |
| Danno | Varianza | Skills #45 damage.variance | integer | % |
| Costi | Costo PT | Skills #45 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #45 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #45 <ABS> reloadTime | seconds | s |
| Geometria e area | Portata | Skills #45 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #45 <ABS> radius | number | caselle |
| Geometria e area | Velocità del proiettile | Skills #45 <ABS> speed | number | — |
| Impatti e bersagli | Ricaduta · raggio | Skills #45 <FHD_SPLASH_RADIUS> | number | caselle |
| Impatti e bersagli | Ricaduta · quota dei PS massimi | Skills #45 <FHD_SPLASH_MHP_RATE> | percent | % |
| Sacrifici | PS sacrificati al lancio | Skills #45 <FHD_HP_SACRIFICE_RATE> | percent | % |
| Sacrifici | PT recuperati sui PS sacrificati | Skills #45 <FHD_SACRIFICE_MP_RATE> | percent | % |
| Sblocco | Posizione | Skills #45 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #45 <fhd_class_cost> | integer | — |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Senza contatto; Segue la direzione; Bersaglio (testo della scheda); Classe.

#### 46 · Condanna Idrica (None, baseline: nessuna)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Costi | Costo PT | Skills #46 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #46 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #46 <ABS> reloadTime | seconds | s |
| Geometria e area | Portata | Skills #46 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #46 <ABS> radius | number | caselle |
| Geometria e area | Velocità del proiettile | Skills #46 <ABS> speed | number | — |
| Danno periodico | Durata del periodico | Skills #46 <FHD_DOT_DURATION> | seconds | s |
| Impatti e bersagli | Numero di bolle | Skills #46 <FHD_BUBBLE_COUNT> | integer | — |
| Impatti e bersagli | Vita delle bolle | Skills #46 <FHD_BUBBLE_LIFETIME> | seconds | s |
| Durata | Durata dichiarata | Skills #46 <SkillDuration> | seconds | s |
| Stati | Stati su Yato (Ressaw, al rilascio) | Skills #46 <FHD_RESSAW_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato · {db[4].mareaRicarica} (116) | Skills #46 <FHD_SELF_STATE_DURATION_116> | seconds | s |
| Sblocco | Posizione | Skills #46 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #46 <fhd_class_cost> | integer | — |
| Stato collegato | Tick | States #107 <FHD_DOT_RATE> | percent | % |
| Stato collegato | Intervallo periodico | States #107 <FHD_DOT_INTERVAL> | seconds | s |
| Stato collegato | Minimo periodico | States #107 <FHD_DOT_MIN> | number | — |

Sola lettura: Modello; Il coefficiente vale per; Senza contatto; Segue la direzione; Proiettile a ricerca; Bersaglio (testo della scheda); Classe.

#### 47 · Convergenza Implosiva (Plugin, baseline: nessuna)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Primo colpo · quota dei PS massimi | Skills #47 <FHD_DAMAGE_MHP_RATE> | percent | % |
| Danno | Implosione · quota dei PS massimi | Skills #47 <FHD_CONVERGENCE_BURST_MHP_RATE> | percent | % |
| Danno | Implosione · quota della Maestria Hex | Skills #47 <FHD_CONVERGENCE_BURST_MSH_RATE> | percent | % |
| Danno | Tipo di colpo | Skills #47 hitType | select | — |
| Danno | Elemento | Skills #47 damage.elementId | select | — |
| Danno | Critico | Skills #47 damage.critical | boolean | — |
| Danno | Varianza | Skills #47 damage.variance | integer | % |
| Costi | Costo PT | Skills #47 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #47 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #47 <ABS> reloadTime | seconds | s |
| Geometria e area | Portata | Skills #47 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #47 <ABS> radius | number | caselle |
| Geometria e area | Velocità del proiettile | Skills #47 <ABS> speed | number | — |
| Impatti e bersagli | Ritardo dell'implosione | Skills #47 <FHD_CONVERGENCE_DELAY> | seconds | s |
| Impatti e bersagli | Intervallo del raduno | Skills #47 <FHD_CONVERGENCE_PULL_INTERVAL> | seconds | s |
| Durata | Durata dichiarata | Skills #47 <SkillDuration> | seconds | s |
| Recupero | Cura per istanza sul danno | Skills #47 <FHD_CONVERGENCE_HEAL_RATE> | percent | % |
| Recupero | Cura fissa per istanza | Skills #47 <FHD_CONVERGENCE_HEAL_FLAT> | number | — |
| Stati | Stati su Yato (Ressaw, al rilascio) | Skills #47 <FHD_RESSAW_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato · {db[4].risonanzaMarea} (119) | Skills #47 <FHD_SELF_STATE_DURATION_119> | seconds | s |
| Sblocco | Posizione | Skills #47 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #47 <fhd_class_cost> | integer | — |

Sola lettura: Modello; Calcolo usato dal gioco; Il coefficiente vale per; Senza contatto; Segue la direzione; Bersaglio (testo della scheda); Classe; Durata dello stato.

#### 48 · Punto Zero (Plugin, baseline: nessuna)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Quota del Potere | Skills #48 <FHD_DAMAGE_ATK_RATE> | percent | % |
| Danno | Resistenza ignorata | Skills #48 <FHD_DEFENSE_IGNORE_RATE> | percent | % |
| Danno | Tipo di colpo | Skills #48 hitType | select | — |
| Danno | Elemento | Skills #48 damage.elementId | select | — |
| Danno | Critico | Skills #48 damage.critical | boolean | — |
| Danno | Varianza | Skills #48 damage.variance | integer | % |
| Costi | Costo PT | Skills #48 mpCost | integer | PT |
| Tempi | Ritardo di avvio | Skills #48 <ABS> actionStartDelay | integer | fotogrammi |
| Tempi | Ricarica | Skills #48 <ABS> reloadTime | seconds | s |
| Geometria e area | Portata | Skills #48 <ABS> range | number | caselle |
| Geometria e area | Raggio | Skills #48 <ABS> radius | number | caselle |
| Geometria e area | Velocità del proiettile | Skills #48 <ABS> speed | number | — |
| Durata | Durata dichiarata | Skills #48 <SkillDuration> | seconds | s |
| Stati | Stati su Yato (Ressaw, al rilascio) | Skills #48 <FHD_RESSAW_SELF_STATE> | stateIds | — |
| Stati | Durata degli stati su Yato · {db[4].puntoZero} (120) | Skills #48 <FHD_SELF_STATE_DURATION_120> | seconds | s |
| Stati | Durata degli stati su Yato · {db[4].evasioneAcquatica} (121) | Skills #48 <FHD_SELF_STATE_DURATION_121> | seconds | s |
| Sblocco | Posizione | Skills #48 <fhd_class_slot> | integer | — |
| Sblocco | Costo di sblocco | Skills #48 <fhd_class_cost> | integer | — |
| Sostenibilità · Potenziamento | Danno critico aggiunto | States #120 <FHD_CRITICAL_DAMAGE_RATE> | percent | % |
| Sostenibilità · Potenziamento | Eccedenza di critico in danno | States #120 <FHD_CRITICAL_OVERFLOW_MULTIPLIER> | percent | % |

Sola lettura: Modello; Calcolo usato dal gioco; Critico garantito; Il coefficiente vale per; Senza contatto; Segue la direzione; Bersaglio (testo della scheda); Classe.


## 4. Ancora in sola lettura

- Formule JavaScript non riconosciute o con più termini (nessun interprete): si vedono, non si cambiano.
- Tratti degli stati (`traits`: moltiplicatori di parametro, evasione, critico, ricarica Hex): mostrati, non modificabili in FCA.2b.
- Flag e interruttori (`FHD_DAMAGE_IMMUNITY`, `FHD_CONFUSION`…), tag di testo e presentazione (animazioni, sprite, scie), identificativi di animazione, chiavi `<ABS>` binarie (`noContact`, `direction`, `homingProjectile`, `friendlyEffect`, `opponentsEffect`).
- Assegnazione a classe (`fhd_class`), curve e progressione delle classi (D7), riferimento Normale, `abilityProfiles` di `plugins.js`.
- Tag mancanti: Studio modifica un tag **presente**; non ne aggiunge di nuovi (decisione di prudenza: aggiungere un tag cambia ciò che il plugin legge).
- L'elenco «Abilità non assegnate», Edre e Dniw (nessuna abilità nei dati), la scheda Stati globale (FCA.4), le anteprime numeriche (FCA.3).
- Lo sblocco di una baseline non è persistente (alla riapertura il progetto torna bloccato).
- Il salvataggio su più file non è atomico: è ripristinabile (journal, rollback condizionato agli hash).
- Dopo un salvataggio la cronologia Annulla riparte da zero.
- **Salvataggio dalla shell di Studio:** collegato (la scheda Classi risulta «modificata», `Salva` e `Ctrl+Z/Ctrl+Y` passano dallo store), ma nell'applicazione reale ho verificato soltanto il tasto Salva della pagina; il percorso della shell è coperto dalla compilazione e dagli stessi servizi, non da una prova a video. Da guardare nella revisione.

## 5. Risultati dei test

| Suite | Superati | Falliti |
| --- | ---: | ---: |
| ZiapStudio.ViewModels.Tests | 65 | 0 |
| ZiapStudio.Services.Tests | 1.109 | 1 (preesistente, vedi §1) |
| `node tools/test_fhd_combat_authoring.js` (Fusion) | 10 | 0 |
| `node tools/build_combat_baselines.js` | 20 record, impronte coincidenti | 0 |

Nuovi in questa fase: `CombatEditPrimitivesTests` (conversioni, editor di note a byte intatti, riconoscimento M0), `CombatEditTests` (Alterazione Acquatica, Furia di Umi, Benedizione delle Maree, 47 e 48, Reuef rifiutata e sbloccata nella copia, stato condiviso, gesto su più file con Annulla / Ripeti / salvataggio / recupero, chiavi ostili e campi in sola lettura, coerenza di tutti i collegamenti, nessuna scrittura accidentale) e i test del gate in `CombatStoreTests`. Tutti su **copie isolate** (cartella temporanea): il progetto vero non viene mai aperto in scrittura.

## 6. Prove nel motore

Non basta che il JSON cambi. `tests/fca2b.engine-proof.cjs` carica i **plugin veri** di Fusion (`FHD_BalanceScale`, `ZDP_FusionCombat_AlphaABS`, `FHD_RessawCombat`) e i dati di una cartella in un contesto Node isolato (stesse stub della prova del contratto, nessun gioco avviato) e misura che cosa fanno: valuta la formula di danno come RPG Maker, esegue `beginCast` (cura al lancio, durate), `executeHpDamage` con lo stato attivo (cura reattiva), i colpi (`skill:lifesteal`, `skill:randomDistribution`) e il tempo (recupero PT, implosione). Il test `Engine_UsesTheNewValues_NotJustTheNewJson` parte dalla copia identica al progetto vero, applica le modifiche con l'editor, **salva** e rimisura:

| Abilità | Misura | Prima | Dopo | Modifica |
| --- | --- | ---: | ---: | --- |
| Alterazione Acquatica | danno M0 (PS massimi 500) | 50 | 75 | coefficiente 10% → 15% |
| Alterazione Acquatica | cura al lancio | 50 | 60 | 10% → 12% dei PS massimi |
| Alterazione Acquatica | cura reattiva su un colpo da 80 | 8 | 6 | 10% → 8% (stato 113) |
| Furia di Umi | impatti totali | 50 | 60 | 50 → 60 |
| Furia di Umi | ondate | 2 | 3 | 2 → 3 |
| Furia di Umi | impatti della prima ondata | 25 | 20 | conseguenza |
| Furia di Umi | recupero per impatto (danno 60) | 16 | 21 | 10% + 10 fisso → 15% + 12 fisso |
| Benedizione delle Maree | durata stato 114 (s) | 22 | 25 | 22 → 25 |
| Benedizione delle Maree | durata stato 117 (s) | 10 | 14 | 10 → 14 |
| Benedizione delle Maree | PT dopo 5 s (PT massimi 100) | 50 | 60 | recupero 10% → 12% al secondo |
| Convergenza Implosiva | primo colpo | 50 | 60 | PS massimi × 10% → 12% |
| Convergenza Implosiva | implosione | 60 | 86 | PS 10% → 14%, Maestria Hex 10% → 16% |
| Punto Zero | danno contro Resistenza 5 | 5.5 | 46.25 | Potere 10% → 50%, ignora 10% → 25% |
| Torrente di Sanji (solo copia, sbloccata) | colpo iniziale B2 | 295 | 354 | 500% → 600% |

Dati completi in [`docs/fca2b/engine-proof.json`](fca2b/engine-proof.json). Lo stato di Torrente è stato sbloccato **solo nella copia di prova**; le baseline reali di Reuef non sono state toccate.

Limite dichiarato: è il codice vero dei plugin su battler e azioni simulati, non una partita nel gioco; per questo non sostituisce il playtest.

## 7. Verifica dell'applicazione reale

Applicazione costruita (Debug), aperta su una **copia** del progetto (non sul vero) e pilotata con UI Automation e WebView2. Le impostazioni locali dell'app sono state ripristinate. Schermate in `docs/fca2b/`:

- `01-alterazione-acquatica-editor.png`, `02-anteprima-bozza.png`: controlli, unità e anteprima prima/dopo.
- `03-applicata-non-salvata.png`, `10-salvato-nella-copia.png`: modifica applicata in memoria, poi salvata (resoconto semantico).
- `04-errore-di-validazione.png`: «Serve un numero intero.» accanto al campo.
- `05-bilanciamento-sostenibilita.png`, `06-bilanciamento-offensiva.png`: le due modalità.
- `07-…`, `08-pannello-sblocco.png`, `09-reuef-sbloccata-bozza.png`: Reuef protetta, pannello di sblocco e modifica dopo lo sblocco (nella copia).

## 8. Vincoli rispettati e verifica degli hash

- Nessuna modifica ai dati di gioco, ai plugin runtime, al riferimento Normale, ai salvataggi, alle baseline reali di Reuef, a quelle sperimentali di Ressaw, alle curve delle classi. Rieseguito il controllo dei **515 file** protetti (hash presi a inizio FCA.1): tutti identici. `git status` di Fusion: invariato (solo i file di documentazione e di authoring già presenti, più il ritocco di testo del contratto e i documenti aggiornati).
- Nessuna anticipazione di FCA.3; Arsenale non rimosso (condivide lo stesso store e la stessa protezione); nessuna interferenza con animazioni e collisioni (il coordinatore ha solo la guardia dei file di combattimento; `plugins.js` resta scrivibile dal proprio editor).
- Nessun commit, push o pubblicazione.

## 9. Modifiche del codice (Studio, non committate)

Core: `CombatModels` (collegamento di modifica, voci di sostenibilità), `NoteEditor`, `CombatDamage.WithM0Coefficient`. Services: `CombatBindings`, `CombatEditService`, estensioni di `CombatWorkspaceService` e `CombatDocumentStore` (sessioni aperte dal workspace, Annulla/Ripeti condivisi, rilettura del contratto), `ProjectWriteCoordinator` (guardia). App: `ClassWorkspaceViewModel`, `ClassWorkspaceView`, `DocumentTabViewModel` (sporco / Annulla / Salva), `MainPageViewModel` e `MainPage` (conferme), pagina `Assets/ClassWorkspace`. Fusion: solo documentazione, `tools/pab_share.json`, una dicitura del contratto.
