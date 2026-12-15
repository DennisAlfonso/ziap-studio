# Report: consultazione semantica delle formule («Formule e meccaniche»)

Nota di consolidamento: implementazione funzionale approvata, preservata nei commit già pubblicati e inclusa nel [checkpoint Class Authoring 2](FusionCombatAuthoringCheckpoint2.md), con tipografia KaTeX accettata. Le misure sotto descrivono il catalogo originale 1.3.0.

**Stato:** implementata, **non committata**, in attesa della revisione. Proposta approvata: [FusionCombatFormulas_Proposal.md](FusionCombatFormulas_Proposal.md). Nessuna modifica a formule runtime, coefficienti, baseline, riferimento Normale, politica D4; nessuna simulazione numerica (FCA.3). PAB, Ressaw e PT02 in pausa.

## Che cosa c'è

- **Contratto 1.3.0, voce `formulas`** (Fusion): 24 modelli. Ogni modello ha: nome e identificativo, tipo (**formula** matematica, **regola procedurale**, **comportamento nel codice**), espressione leggibile (mai eseguita), spiegazione, variabili con origine, **nomi** dei coefficienti (nessun valore), ordine di applicazione, condizioni/precedenze, eccezioni, interazioni, consumatori runtime, riferimenti a FormulaBook e SkillBook, costanti fissate nel runtime, candidati non adottati e gli **usi** (abilità/stati) con classificazione e bilanciamento propri.
- **Servizio riutilizzabile** `CombatFormulaService` (Studio): parte dal contratto e dal workspace, restituisce per ogni abilità e stato i modelli pertinenti con i coefficienti del contesto. Nessuna formula nel codice di Studio, nessuna esecuzione, nessun accesso in scrittura (test dedicato). I futuri workspace possono usarlo così com'è; nessuna integrazione è stata fatta ora.
- **Sezione espandibile «Formule e meccaniche»** nelle schede di abilità e stato, solo con i modelli pertinenti.
- **Sottoscheda «Formule»** (settima sezione del workspace Classi): catalogo con ricerca per nome e identificativo, filtro per classificazione, formula, spiegazione, variabili, coefficienti (nomi), provenienza, regole/precedenze/eccezioni e **«Usato da»** con collegamenti alle abilità e agli stati.

## Tre informazioni indipendenti (D1)

| Informazione | Valori | Fonte |
| --- | --- | --- |
| **Runtime** | «implementato nel gioco» (tutti i 24 modelli) | plugin / codice |
| **Classificazione** | ATTIVA · CANDIDATA · SPERIMENTALE · SOSTITUITA · **NON CLASSIFICATA** | FormulaBook, **per uso** (M0 è ATTIVA sui fendenti di Reuef e NON CLASSIFICATA su Ressaw) |
| **Bilanciamento** | Primo bilanciamento V1.0 · non bilanciato (segnaposto) · motore | SkillBook / CurrentState |

«NON CLASSIFICATA» significa solo assenza di una classificazione nel FormulaBook (che copre Reuef): non approva nulla. Per Ressaw le fonti sono SkillBook (C.3, D.2) e i consumatori runtime. Un test impedisce che un modello di Ressaw risulti ATTIVO. Edre e Dniw: nessuna formula inventata.

## Coefficienti: valori correnti della sessione

Per ogni coefficiente la tabella mostra: **Primo bilanciamento V1.0** (se disponibile), **Su disco**, **In memoria** (applicato) e **Bozza** (identificata come «anteprima»), più la provenienza (dati/ripiego/derivato, file, record, tag). Si aggiorna con bozza, Applica, Annulla/Ripeti e Salva (test e prova nell'app). I ripieghi non usati si distinguono dai valori in uso: **FHD_DOT_RATE e FHD_DOT_MIN sono ripieghi del ramo non B2** (ignorati nello stato 101, in uso nell'Annegamento 107): non sono dati per inutilizzati in generale.

## Precisazioni semantiche richieste

- **B2:** minimo, arrotondamento e posizione nella pipeline (poi elemento, resistenze, varianza, guardia, minimo del danno).
- **CC1a:** confronto della potenza del tick **ricalcolata adesso** di entrambe le Combustioni con le statistiche attuali; la nuova più debole è respinta, pari o più forte sostituisce.
- **H0** verificata in CurrentState (ogni colpo a segno ricarica, esclusi periodico ed esplosioni di Spirito); **H2 e CM3** compaiono solo come candidati non adottati.
- Nessuna classificazione globale quando dipende dall'uso; **danno nominale** (prima di mitigazioni, protezioni e regole del runtime) distinto dall'**effettivo** (chip «valore nominale/effettivo» e modello «Danno nativo e sua pipeline»).
- Costanti fissate nel runtime separate dai coefficienti del database (es. i 15 s del rimborso PT di Prezzo dell'Abisso, il minimo di danno, il livello di taratura B2).

## Copertura (matrice)

Tutte le 16 abilità di Reuef e Ressaw e gli stati con modelli: **danno** (pipeline, M0, B2, critico, Punto Zero, Convergenza), **scaling** (B2), **cure** (vitale, al lancio, reattiva, PT al secondo), **sacrifici** (PS al secondo, Prezzo dell'Abisso), **conversioni** (CV1), **ricarica Hex** (H0), **periodici** (tick, CC1a), **detonazioni** (Spirito, Sussurro, Annegamento, Convergenza, Ascesa A0), **potenziamenti** (tratti e bonus), **controllo** (protezioni, Confusione, blocco) e **precedenze** (durate). Matrice completa: [fcaF/matrice-copertura.md](fcaF/matrice-copertura.md).

## Validazione

| Verifica | Esito |
| --- | --- |
| Coerenza documentale (Fusion, `test_fhd_combat_authoring.js`, 12 prove) | ogni scheda FormulaBook e sezione SkillBook citata esiste; ogni tag/variabile è nel contratto; ogni funzione dei consumatori compare nei plugin; la classificazione ATTIVA corrisponde alla scheda; nessun numero (decimale o percentuale) fuori dalle costanti dichiarate; tutte le 16 abilità coperte |
| Esempi contro il runtime | i valori correnti dei coefficienti del catalogo, inseriti nelle espressioni, coincidono con i plugin veri (M0, cura al lancio, recupero vitale, implosione, primo colpo, Punto Zero, moltiplicatore di tratto) |
| Associazioni e precedenze | test sull'applicabilità per uso e per modello di danno, sui ripieghi e sui rami B2/non B2 |
| Coefficienti dopo bozza, Applica, Undo/Redo, Salva | test (500 → 600: V1.0 500, disco 500 → 600 dopo il salvataggio, scostamento persistente) e app |
| Contratti 1.1.0, 1.2.0, 1.3.0 | test su tre varianti: senza formule le sezioni sono «non disponibili» e l'editing e i valori V1.0 (dove esistono) restano intatti; 4 definizioni non valide dichiarate non disponibili senza intaccare le altre 22 né l'editing |
| Lettura del 1.3.0 da Studio precedente | la build del checkpoint (`7d0fba6`) legge il contratto 1.3.0: i suoi 18 test del workspace passano |
| Nessun nuovo percorso di scrittura | test sul sorgente (nessun accesso a file, processi o valutazione) e hash dei file invariati |
| Applicazione reale su copia isolata | catalogo (24 modelli), ricerca e filtro («NON CLASSIFICATA»: 14), sezioni di abilità e stato, anteprima in bozza, applicato in memoria |

Test Studio: **1.188** superati (65 + 1.123) e 1 fallito preesistente (`BuildExplorerAsync_BuildsSemanticRpgMakerMzTree`); Fusion 12/12. Hash dei 515 file protetti e dei dati di Fusion invariati; nessuna modifica ai dati reali (le prove usano copie isolate, poi eliminate). Screenshot in `docs/fcaF/`: `f1` (sezione contestuale, B2), `f2` (bozza → «anteprima»), `f3` (applicato in memoria), `f4` (stato 101), `f5` (catalogo), `f6` (catalogo filtrato, Prezzo dell'Abisso).

## Limitazioni residue

- Il contratto è una **seconda rappresentazione** dei modelli (testo e nomi di coefficienti): la deriva è contenuta dai test di coerenza e dalla regola in `AGENTS.md`, non eliminata.
- Le meccaniche di Ressaw restano «NON CLASSIFICATA» finché il FormulaBook non avrà le loro schede (lavoro PAB, in pausa); la riga «Precedenza delle durate» è descritta dal contratto, non da una scheda.
- Alcune citazioni storiche del FormulaBook (per esempio la Frattura +10% nel testo di Ascesa, precedente al ×1,15 di AB-08) non sono riportate come valori: i numeri non compaiono nei modelli.
- Le variabili e i coefficienti sono nomi: il catalogo non calcola danni (FCA.3) né somma valori teorici.
- Il catalogo è sola consultazione; nessuna integrazione con altri workspace.
