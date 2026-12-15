# Matrice dei campi modificabili (FCA.2c, generata dal progetto vero in sola lettura)

Tratti: nome «codice/dataId#posizione» (21, 23, 24 moltiplicatori ×; 22 bonus additivo in punti %). L'ultima sezione elenca i campi modificabili di ogni stato nella scheda «Stati associati» (Sussurro = 103, Frattura Celeste = 104, esplosione finale di Condanna Idrica = 107).

##### 31 · Torrente di Sanji (B2, baseline: PAB.6.1a)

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
| Stato collegato | Intervallo periodico | Stato 101 <FHD_DOT_INTERVAL> | seconds | s |
| Sostenibilità · Potenziamento | Recupero aggiunto | Stato 115 <FHD_PARAM_PLUS_LUK> | number | — |
| Sostenibilità · Potenziamento | Maestria Hex aggiunta | Stato 115 <FHD_CUSTOM_PLUS_1> | number | — |
| Sostenibilità · Potenziamento | Potere | Stato 115 21/2#0 | number | × |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Costo Hex; No Recover All Clear; Bersaglio (testo della scheda); Classe.

##### 32 · Ustione Infernale (M0, baseline: PAB.6.2b)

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
| Stato collegato | Intervallo periodico | Stato 101 <FHD_DOT_INTERVAL> | seconds | s |
| Stato collegato | Raggio dello Spirito | Stato 102 <FHD_SPIRIT_CHAIN_RADIUS> | number | caselle |
| Sostenibilità · Sacrificio PS | Sacrificio PS al secondo | Stato 109 <FHD_HP_DRAIN_RATE> | percent | % |
| Sostenibilità · Potenziamento | Maestria Hex aggiunta | Stato 109 <FHD_CUSTOM_PLUS_1> | number | — |
| Sostenibilità · Potenziamento | Danno critico aggiunto | Stato 109 <FHD_CRITICAL_DAMAGE_RATE> | percent | % |
| Sostenibilità · Potenziamento | Potere | Stato 109 21/2#0 | number | × |
| Sostenibilità · Potenziamento | Resistenza | Stato 109 21/3#1 | number | × |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Costo Hex; Segue la direzione; Mira automatica; Marchio Spirito applicato; No Recover All Clear; Bersaglio (testo della scheda); Classe.

##### 33 · Richiamo della Determinazione (None, baseline: PAB.6.3a)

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
| Sostenibilità · Sacrificio PS | Sacrificio PS al secondo | Stato 108 <FHD_HP_DRAIN_RATE> | percent | % |
| Sostenibilità · Potenziamento | Danno critico aggiunto | Stato 108 <FHD_CRITICAL_DAMAGE_RATE> | percent | % |
| Sostenibilità · Potenziamento | Eccedenza di critico in danno | Stato 108 <FHD_CRITICAL_OVERFLOW_MULTIPLIER> | percent | % |
| Sostenibilità · Potenziamento | Tasso critico | Stato 108 22/2#0 | number | punti % |
| Sostenibilità · Potenziamento | Resistenza | Stato 108 21/3#1 | number | × |

Sola lettura: Modello; Il coefficiente vale per; Effetto su alleati; Effetto su avversari; Bersaglio (testo della scheda); Classe; Durata dello stato.

##### 34 · Inferno Fiorente (M0, baseline: PAB.6.4a)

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
| Stato collegato | Intervallo periodico | Stato 101 <FHD_DOT_INTERVAL> | seconds | s |
| Sostenibilità · Sacrificio PS | Sacrificio PS al secondo | Stato 110 <FHD_HP_DRAIN_RATE> | percent | % |
| Sostenibilità · Sacrificio PT | Sacrificio PT al secondo | Stato 110 <FHD_MP_DRAIN_RATE> | percent | % |
| Sostenibilità · Conversione | Conversione · Potere massimo | Stato 110 <FHD_CONVERSION_POWER> | percent | % |
| Sostenibilità · Conversione | Conversione · danno critico massimo | Stato 110 <FHD_CONVERSION_CRIT> | percent | % |
| Sostenibilità · Conversione | Conversione · numero di quote | Stato 110 <FHD_CONVERSION_TICKS> | integer | — |
| Sostenibilità · Conversione | Conversione · peso dei PS | Stato 110 <FHD_CONVERSION_HP_WEIGHT> | percent | % |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Segue la direzione; Stato all'esecuzione; Proiettile animato; Dimensione del proiettile; Scie dei fendenti; Bersaglio (testo della scheda); Classe.

##### 35 · Canto di Cenere (B2, baseline: PAB.6.5a)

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
| Stato collegato | Intervallo periodico | Stato 101 <FHD_DOT_INTERVAL> | seconds | s |
| Sostenibilità · Potenziamento | Potere | Stato 111 21/2#0 | number | × |
| Sostenibilità · Potenziamento | RES Guardia | Stato 111 23/1#1 | number | × |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Senza contatto; Segue la direzione; Un solo bersaglio principale; Mira automatica; Sussurro applicato; Sussurro solo su chi bruciava prima; Bersaglio (testo della scheda); Classe.

##### 36 · Crepuscolo Vampirico (M0, baseline: PAB.6.6a)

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
| Stato collegato | Intervallo periodico | Stato 101 <FHD_DOT_INTERVAL> | seconds | s |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Segue la direzione; Solo il primo contatto; Correzione del contatto; Proiettile animato; Dimensione del proiettile; Scie dei fendenti; Bersaglio (testo della scheda); Classe.

##### 37 · Ascesa Incandescente (M0, baseline: PAB.6.7a)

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
| Sostenibilità · Potenziamento | Maestria Hex aggiunta | Stato 112 <FHD_CUSTOM_PLUS_1> | number | — |
| Sostenibilità · Potenziamento | Potere | Stato 112 21/2#0 | number | × |
| Sostenibilità · Potenziamento | Tasso critico | Stato 112 22/2#1 | number | punti % |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Segue la direzione; Animazioni dei cerchi; Scala visiva dei cerchi; Bersaglio (testo della scheda); Classe.

##### 38 · Caduta del Firmamento (B2, baseline: PAB.6.8a)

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
| Stato collegato | Intervallo periodico | Stato 101 <FHD_DOT_INTERVAL> | seconds | s |
| Sostenibilità · Potenziamento | Maestria Hex aggiunta | Stato 122 <FHD_CUSTOM_PLUS_1> | number | — |
| Sostenibilità · Potenziamento | Potere | Stato 122 21/2#0 | number | × |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Senza contatto; Segue la direzione; Bersaglio (testo della scheda); Classe.

##### 41 · Alterazione Acquatica (M0, baseline: nessuna)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Coefficiente M0 | Skills #41 formula (solo coefficiente) | percent | % |
| Danno | Tipo di colpo | Skills #41 hitType | select | — |
| Danno | Elemento | Skills #41 damage.elementId | select | — |
| Danno | Critico | Skills #41 damage.critical | boolean | — |
| Danno | Varianza | Skills #41 damage.variance | integer | % |
| Costi | Costo PT | Skills #41 mpCost | integer | PT |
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
| Sostenibilità · Recupero PS | Cura sul danno subito | Stato 113 <FHD_REACTIVE_HEAL_RATE> | percent | % |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Costo Hex; Segue la direzione; No Recover All Clear; Bersaglio (testo della scheda); Classe.

##### 42 · Furia di Umi (M0, baseline: nessuna)

| Gruppo | Campo | Dove | Controllo | Unità |
| --- | --- | --- | --- | --- |
| Danno | Coefficiente M0 | Skills #42 formula (solo coefficiente) | percent | % |
| Danno | Tipo di colpo | Skills #42 hitType | select | — |
| Danno | Elemento | Skills #42 damage.elementId | select | — |
| Danno | Critico | Skills #42 damage.critical | boolean | — |
| Danno | Varianza | Skills #42 damage.variance | integer | % |
| Costi | Costo PT | Skills #42 mpCost | integer | PT |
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

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Costo Hex; Senza contatto; No Recover All Clear; Bersaglio (testo della scheda); Classe.

##### 43 · Frusta della Risacca (M0, baseline: nessuna)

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
| Sostenibilità · Potenziamento | Resistenza aggiunta | Stato 123 <FHD_PARAM_PLUS_DEF> | number | — |

Sola lettura: Modello; Formula di RPG Maker; Il coefficiente vale per; Bersaglio (testo della scheda); Classe.

##### 44 · Benedizione delle Maree (None, baseline: nessuna)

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
| Sostenibilità · Potenziamento | Resistenza aggiunta | Stato 114 <FHD_PARAM_PLUS_DEF> | number | — |
| Sostenibilità · Potenziamento | Recupero aggiunto | Stato 114 <FHD_PARAM_PLUS_LUK> | number | — |
| Sostenibilità · Potenziamento | PS massimi | Stato 114 21/0#0 | number | × |
| Sostenibilità · Recupero PT | Recupero PT al secondo | Stato 117 <FHD_MP_REGEN_RATE> | percent | % |

Sola lettura: Modello; Il coefficiente vale per; Effetto su alleati; Effetto su avversari; Bersaglio (testo della scheda); Classe.

##### 45 · Prezzo dell'abisso (M0, baseline: nessuna)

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

##### 46 · Condanna Idrica (None, baseline: nessuna)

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
| Stato collegato | Tick | Stato 107 <FHD_DOT_RATE> | percent | % |
| Stato collegato | Intervallo periodico | Stato 107 <FHD_DOT_INTERVAL> | seconds | s |
| Stato collegato | Minimo periodico | Stato 107 <FHD_DOT_MIN> | number | — |
| Sostenibilità · Potenziamento | Ricarica Hex | Stato 116 23/5#0 | number | × |

Sola lettura: Modello; Il coefficiente vale per; Senza contatto; Segue la direzione; Proiettile a ricerca; Bersaglio (testo della scheda); Classe.

##### 47 · Convergenza Implosiva (Plugin, baseline: nessuna)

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
| Sostenibilità · Potenziamento | Potere | Stato 119 21/2#0 | number | × |
| Sostenibilità · Potenziamento | Resistenza | Stato 119 21/3#1 | number | × |
| Sostenibilità · Potenziamento | Parametro personalizzato 1 (Maestria Hex) | Stato 119 24/1#2 | number | × |

Sola lettura: Modello; Calcolo usato dal gioco; Il coefficiente vale per; Senza contatto; Segue la direzione; Bersaglio (testo della scheda); Classe; Durata dello stato.

##### 48 · Punto Zero (Plugin, baseline: nessuna)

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
| Sostenibilità · Potenziamento | Danno critico aggiunto | Stato 120 <FHD_CRITICAL_DAMAGE_RATE> | percent | % |
| Sostenibilità · Potenziamento | Eccedenza di critico in danno | Stato 120 <FHD_CRITICAL_OVERFLOW_MULTIPLIER> | percent | % |
| Sostenibilità · Potenziamento | Tasso critico | Stato 120 22/2#0 | number | punti % |
| Sostenibilità · Potenziamento | Evasione | Stato 121 22/1#0 | number | punti % |

Sola lettura: Modello; Calcolo usato dal gioco; Critico garantito; Il coefficiente vale per; Senza contatto; Segue la direzione; Bersaglio (testo della scheda); Classe.

##### Stati (scheda «Stati associati»)

- Stato 101: Durata dello stato (maxTurns); Resistenza (tratto 21/3#0); Periodico · intervallo (<FHD_DOT_INTERVAL>); Periodico · elemento (<FHD_DOT_ELEMENT>).
- Stato 102: Durata dello stato (maxTurns); Spirito · danno (<FHD_SPIRIT_DAMAGE_PERCENT>); Spirito · raggio (<FHD_SPIRIT_CHAIN_RADIUS>); Spirito · statistica (<FHD_SPIRIT_STAT>); Spirito · ricaduta (<FHD_SPIRIT_SPLASH_PERCENT>).
- Stato 103: Durata dello stato (maxTurns); Sussurro · quota registrata (<FHD_WHISPER_RATE>).
- Stato 104: Durata dello stato (maxTurns); Danno aggiuntivo subito (<FHD_DAMAGE_BONUS_RATE>).
- Stato 105: Durata dello stato (maxTurns).
- Stato 106: Durata dello stato (maxTurns).
- Stato 107: Durata dello stato (maxTurns); Periodico · quota della statistica (<FHD_DOT_RATE>); Periodico · statistica (<FHD_DOT_STAT>); Periodico · intervallo (<FHD_DOT_INTERVAL>); Periodico · minimo (<FHD_DOT_MIN>); Periodico · elemento (<FHD_DOT_ELEMENT>); Esplosione finale sui PS massimi (<FHD_DOT_EXPLOSION_MHP_RATE>).
- Stato 108: Durata dello stato (maxTurns); Tasso critico (tratto 22/2#0); Resistenza (tratto 21/3#1); Danno critico aggiunto (<FHD_CRITICAL_DAMAGE_RATE>); Sacrificio PS al secondo (<FHD_HP_DRAIN_RATE>); Intervallo del sacrificio PS (<FHD_HP_DRAIN_INTERVAL>); Eccedenza di critico in danno (<FHD_CRITICAL_OVERFLOW_MULTIPLIER>); PS minimi conservati (<FHD_HP_DRAIN_FLOOR>).
- Stato 109: Durata dello stato (maxTurns); Potere (tratto 21/2#0); Resistenza (tratto 21/3#1); Maestria Hex aggiunta (<FHD_CUSTOM_PLUS_1>); Danno critico aggiunto (<FHD_CRITICAL_DAMAGE_RATE>); Sacrificio PS al secondo (<FHD_HP_DRAIN_RATE>); Intervallo del sacrificio PS (<FHD_HP_DRAIN_INTERVAL>); PS minimi conservati (<FHD_HP_DRAIN_FLOOR>).
- Stato 110: Durata dello stato (maxTurns); Sacrificio PT al secondo (<FHD_MP_DRAIN_RATE>); Sacrificio PS al secondo (<FHD_HP_DRAIN_RATE>); Intervallo del sacrificio PS (<FHD_HP_DRAIN_INTERVAL>); PS minimi conservati (<FHD_HP_DRAIN_FLOOR>); Conversione · Potere massimo (<FHD_CONVERSION_POWER>); Conversione · danno critico massimo (<FHD_CONVERSION_CRIT>); Conversione · numero di quote (<FHD_CONVERSION_TICKS>); Conversione · peso dei PS (<FHD_CONVERSION_HP_WEIGHT>).
- Stato 111: Durata dello stato (maxTurns); Potere (tratto 21/2#0); RES Guardia (tratto 23/1#1).
- Stato 112: Durata dello stato (maxTurns); Potere (tratto 21/2#0); Tasso critico (tratto 22/2#1); Maestria Hex aggiunta (<FHD_CUSTOM_PLUS_1>).
- Stato 113: Durata dello stato (maxTurns); Cura sul danno subito (<FHD_REACTIVE_HEAL_RATE>).
- Stato 114: Durata dello stato (maxTurns); PS massimi (tratto 21/0#0); Resistenza aggiunta (<FHD_PARAM_PLUS_DEF>); Recupero aggiunto (<FHD_PARAM_PLUS_LUK>).
- Stato 115: Durata dello stato (maxTurns); Potere (tratto 21/2#0); Maestria Hex aggiunta (<FHD_CUSTOM_PLUS_1>); Recupero aggiunto (<FHD_PARAM_PLUS_LUK>).
- Stato 116: Durata dello stato (maxTurns); Ricarica Hex (tratto 23/5#0).
- Stato 117: Durata dello stato (maxTurns); Recupero PT al secondo (<FHD_MP_REGEN_RATE>).
- Stato 118: Durata dello stato (maxTurns).
- Stato 119: Durata dello stato (maxTurns); Potere (tratto 21/2#0); Resistenza (tratto 21/3#1); Parametro personalizzato 1 (Maestria Hex) (tratto 24/1#2).
- Stato 120: Durata dello stato (maxTurns); Tasso critico (tratto 22/2#0); Danno critico aggiunto (<FHD_CRITICAL_DAMAGE_RATE>); Eccedenza di critico in danno (<FHD_CRITICAL_OVERFLOW_MULTIPLIER>).
- Stato 121: Durata dello stato (maxTurns); Evasione (tratto 22/1#0).
- Stato 122: Durata dello stato (maxTurns); Potere (tratto 21/2#0); Maestria Hex aggiunta (<FHD_CUSTOM_PLUS_1>).
- Stato 123: Durata dello stato (maxTurns); Resistenza aggiunta (<FHD_PARAM_PLUS_DEF>).
