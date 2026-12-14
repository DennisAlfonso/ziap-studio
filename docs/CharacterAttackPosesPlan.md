# Pose d'attacco di Yato: analisi e piano

14 dicembre 2026. Solo analisi: nessun file di gioco è stato modificato per
questo piano. Verifiche su sorgenti e database, più una misura del movimento nel
motore nascosto.

## Si può camminare mentre si attacca: sì

Misurato con spada, ascia, lancia, doppie spade, tirapugni e daga, colpo leggero
e pesante: tenendo una direzione, in 48 aggiornamenti Yato percorre 1,56 caselle
come senza attaccare (ascia leggera 1,5) e non si ferma mai. Non misurati:
stocco, bastone, pistola, il pesante caricato tenendo premuto e la combo intera.
Lo speciale della sega (`FHD_RessawCombat`) invece blocca il movimento.

## Come funziona oggi

**Quale abilità usa un colpo.** `FHD_MeleeComboBridge` legge la sequenza
dall'arma (`<meleeComboSkills>`, `<meleeHeavySkill>`); senza tag usa l'abilità
d'attacco dell'arma + 4, 5, 6 e pesante 7.

| Tipo (armi) | Leggeri | Pesante | Pausa s | Impatto (agg.) | Note |
| --- | --- | --- | --- | --- | --- |
| Spada (35) | 3, 4, 5, 6 | 7 | 0,5 | 10 | senza tag |
| Stocco (14) | 352–355 | 356 | 0,5 | 10 | pesante 2 colpi |
| Daga (11) | 357–360 | 361 | 0,35 | 7 | |
| Ascia (11) | 349, 350 | 351 | 0,75 | 15 | |
| Lancia (11) | 362–365 | 366 | 0,5 | 10 | |
| Tirapugni (11) | 367–369 | 370 | 0,3 / 0,9 | 6 / 12 | |
| Doppie spade (11) | 371–374 | 375 | 0,5 / 1,4 | 10 | 2 colpi; pesante 15 |
| Bastone (11) | 344–347 | 348 | 0,5 | 10 | proiettili, `FHD_StaffCombat` |
| Pistola (14) | 343 | — | 0,35 | — | `FHD_Firearms` |

**Cosa si vede.** Il foglio arma generico di RPG Maker (`weaponMotion:1`); il
corpo non si muove.

**Cosa permette AnimaX.**

- Un'azione è un foglio con 4 righe (direzioni) e N colonne; N è libero e le
  celle possono essere più grandi di 96×96 (serve per la portata delle armi).
- Ha **una sola velocità** per tutti i fotogrammi: tempi diversi per fotogramma
  richiedono codice nostro.
- Un'azione «con attesa» **blocca il movimento** fino alla fine: per mantenere
  il comportamento attuale il plugin non deve usarla.
- Fuori da `Move` il nostro plugin spegne i layer, e la correzione dei bordi
  (`ZDP_AnimaX_SpritesheetCompat`) copre solo `Yato/Move`.

## Modello proposto

La **mossa** è l'unità di lavoro: tipo d'arma + posizione nella combo
(Leggero 1…4, Pesante). Ogni mossa ha:

1. l'**abilità** (dal tag dell'arma);
2. i **tempi**: impatto, pausa, ripetizioni;
3. l'**animazione**: un intervallo di fotogrammi di un file Aseprite;
4. il **fotogramma d'impatto**.

L'animazione si sceglie con le stesse regole dei livelli (tipi, armi precise,
gruppo): un'animazione generica per tipo, una diversa per un'arma leggendaria.
Più mosse possono condividere la stessa animazione. La scelta avviene per mossa e
non dentro l'abilità, perché le abilità 3–6 non appartengono a una sola arma.

## Come si disegna

- **Un file Aseprite per tipo d'arma, un tag per animazione** (`leggero-1`,
  `pesante`). Ogni tag contiene 4 × N fotogrammi: fronte, sinistra, destra,
  schiena.
- Le durate dei fotogrammi di Aseprite diventano i tempi dell'animazione.
- Livelli come oggi: corpo, arma in mano, e ciò che resta addosso.
- **Arma riposta, cinturino e scudo** non vanno ridisegnati a ogni attacco:
  Studio riusa il disegno di `Move` e permette di spostarlo fotogramma per
  fotogramma. Un livello disegnato nel file d'attacco, se c'è, ha la precedenza.

**Fotogrammi consigliati** (da confermare sul primo prototipo): leggero 4
(carica, impatto, seguito, rientro), pesante 6. Daga e tirapugni hanno solo
18–21 aggiornamenti tra un colpo e l'altro: non più di 4. Il colpo ripetuto
delle doppie spade usa un ciclo breve.

Carico minimo: un leggero e un pesante per tipo, circa 17 animazioni; una per
ogni mossa sarebbero 38.

### Busto e gambe separati (deciso il 14 dicembre)

Durante il colpo il busto esegue l'attacco; le gambe continuano a camminare se
Yato si muove, altrimenti usano la posa d'attacco.

- **Gambe in cammino.** Arrivano dal disegno di `Move`. Studio le ricava con una
  **linea della vita** regolabile sul livello del corpo; se nel file disegni un
  livello `gambe` separato, ha la precedenza. Nessun ridisegno obbligatorio.
- **File d'attacco.** Busto, braccia e arma, più le gambe della posa da fermo.
- **In gioco.** Il plugin non usa le azioni di AnimaX (bloccherebbero il
  movimento o spegnerebbero i layer): mostra i layer d'attacco sopra `Move` con
  un proprio contatore di fotogrammi e sostituisce il corpo con le sole gambe
  fino alla fine del colpo.
- **Da verificare nel prototipo.** La giuntura in vita nelle quattro direzioni.
  La sagoma di `Move` è alta uguale in tutti i fotogrammi tranne uno di schiena
  (1 pixel), quindi non dovrebbero servire correzioni.

## Un solo posto in ZIAP Studio

Nuova vista **Attacchi** dentro «Aspetto personaggio», stessa struttura a tre
pannelli.

- **Sinistra:** tipi d'arma → mosse, ognuna con stato: senza animazione,
  animazione condivisa, pronta.
- **Centro:** anteprima nelle quattro direzioni e **linea del tempo** sotto:
  fotogrammi, durate, segno dell'impatto, fine della pausa. Riproduzione a
  velocità di gioco, rallentata o a passo; combo intera in sequenza; area colpita
  sovrapposta al disegno.
- **Destra:** abilità della mossa, animazione (scelta del tag), impatto, pausa,
  ripetizioni, e «Solo per queste armi».
- **Avvisi:** animazione più lunga della pausa, impatto fuori dal disegno, mossa
  senza abilità, arma con sequenza diversa dal resto del suo tipo.

**Cosa scrive.** L'animazione in `FHD_CharacterLayers.json` (con Esporta).
Abilità e tempi stanno in `Weapons.json` e `Skills.json`: si modificano da qui
con gli editor già presenti in Studio. Cambiare pausa, impatto o ripetizioni è
una **modifica di bilanciamento**: Studio lo segnala, e vanno aggiornati
FormulaBook, roadmap e report dei colpi come chiede il progetto.

## Fasi

| Fase | Contenuto | Si vede |
| --- | --- | --- |
| 1 | Vista Attacchi in sola lettura: mosse, abilità, tempi, cosa manca | in Studio |
| 2 | Tag e durate Aseprite, assegnazione, linea della vita, linea del tempo e anteprima (anche in cammino) | in Studio |
| 3 | Plugin: layer d'attacco, gambe in cammino, spegne il foglio generico, gestisce schivata, danno, morte, cambio arma. **Prototipo: spada, leggero e pesante** | in gioco |
| 4 | Modifica di abilità e tempi da Studio | entrambi |
| 5 | Altri tipi, bastone e pistola, aspetti unici | entrambi |

La fase 3 va provata in partita prima di disegnare gli altri tipi.

## Stato

**Fase 1 fatta (14 dicembre).** «Aspetto personaggio → Attacchi», in sola
lettura: 38 mosse, abilità, tempi su una linea del tempo per combo, armi con una
sequenza diversa. Studio legge il tag dell'arma, i parametri di
`FHD_MeleeComboBridge`, la sequenza del bastone da `FHD_StaffCombat.js` e il
blocco `<ABS>` delle abilità. Non interpreta i perk che cambiano le sequenze in
partita, né le formule nei tempi.

Trovato: `Il Commediante` (#112) non ha abilità d'attacco né tag, quindi usa la
sequenza generica e non quella delle doppie spade.

**Prototipo della spada fatto (fasi 2 e 3, 14 dicembre).** Un'animazione è un
tag di un file Aseprite, o il file intero se non ha tag; un file per attacco o
più attacchi nello stesso file sono entrambi validi. Canvas libero, fotogrammi e
durate dal file, quattro direzioni nell'ordine di `Move`, piedi al centro e 18 px
sopra il bordo basso. In «Attacchi» si aggiunge il file, si sceglie il disegno di
ogni mossa, l'altezza delle gambe e per ogni livello «Sempre», «Solo da fermo» o
«Ignora». Nel gioco resta solo la parte bassa del corpo di `Move`, senza esportare
un foglio di gambe.

Il disegno attuale è un **segnaposto generato**
(`Attacco_spada_SEGNAPOSTO.aseprite`, accanto agli altri file grafici).

Non ancora fatto: spostare arma riposta e cinturino fotogramma per fotogramma,
scelta per armi precise, colpi ripetuti, modifica di abilità e tempi, mosse
diverse da quelle della combo in mischia.

## Decisioni

Prese: si continua a camminare mentre si attacca; busto e gambe sono separati.

Aperte:

1. Un file Aseprite per tipo d'arma con tag (proposto) oppure un file per
   animazione.
2. Se i tempi si modificano subito da Studio o restano in sola lettura fino alla
   fase 4.
