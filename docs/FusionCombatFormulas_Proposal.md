# Proposta: consultazione semantica delle formule («Formule e meccaniche»)

Stato: **solo proposta, nessuna implementazione** (15 dicembre 2026). Non tocca D4, formule runtime, coefficienti, baseline, riferimento Normale, FCA.3.

## 1. Architettura circoscritta

**Principio.** Studio non conosce nessuna formula: la **descrive il contratto**, Studio la **mostra** e vi **aggancia i valori correnti** della sessione. Nessun JavaScript eseguito, nessuna formula nel codice dell'interfaccia.

**Contratto 1.3.0, nuova voce `formulas`** (additiva: Studio 1.2.0 ignora la voce, un contratto senza voce non mostra la sezione). Ogni modello:

| Campo | Contenuto |
| --- | --- |
| `id`, `name`, `category` | es. `b2`, «Scala B2», «Danno» |
| `kind` | `formula` (espressione matematica), `procedure` (regola procedurale a passi), `code` (comportamento implementato nel codice) |
| `status` | `ATTIVA` · `CANDIDATA` · `SPERIMENTALE` · `SOSTITUITA` (dal FormulaBook) · **`NON CLASSIFICATA`** (vedi §3) |
| `expression` | testo leggibile con simboli (`D = arrotonda(max(D0 × Rif(L) ÷ Rif(5) × …, 1))`), **mai valutato** |
| `explanation` | spiegazione in linguaggio naturale |
| `variables[]` | simbolo, significato, **origine**: `tag` (nome del tag del contratto), `stat`, `reference` (riferimento Normale), `constant`, `runtime` |
| `coefficients[]` | solo **nomi di tag** e ruolo nella formula: i valori non sono nel contratto |
| `order[]` | passi di applicazione (rimanda a ST-01…ST-04 e alle regole di precedenza già nel contratto) |
| `conditions[]`, `precedence[]` | rimandi a `precedence[].id` e `codeRules[].id` esistenti, più eccezioni scritte |
| `interactions[]` | altri modelli / stati / abilità (es. B2 ↔ CC1a ↔ stato 101) |
| `appliesTo` | selettore dichiarativo: `damageModel` (M0/B2/Plugin), presenza di un tag, o ID espliciti: Studio calcola da solo «questa abilità usa questi modelli» |
| `consumers[]` | plugin · funzione · versione |
| `sources[]` | `formulaBook` (scheda, es. `AB-01`), `skillBook` (sezione), plugin |
| `constants[]` | valori **fissati nel plugin** (non coefficienti del database; es. i 15 s del recupero PT di Prezzo dell'Abisso), con il punto del sorgente |

**Coefficienti correnti, senza duplicarli.** Per ogni nome in `coefficients[]` Studio legge il valore dal **testo di lavoro** (stesso meccanismo dei collegamenti di modifica: tag, `<ABS>`, tratto, coefficiente M0), con unità, provenienza (file, record, tag), valore V1.0 e scostamento (D4). Se il valore cambia in bozza o in memoria, la sezione lo riflette.

**Non divergere dalle fonti.** Un test in Fusion (come i test esistenti dei `codeRules`) verifica che: ogni scheda del FormulaBook citata esista; lo stato del modello coincida con quello della scheda; ogni tag/variabile esista nel contratto; ogni funzione citata esista nel plugin attivo; nessun coefficiente del database compaia nel testo; ogni costante dichiarata compaia nel sorgente indicato. Un test in Studio verifica la coerenza con i collegamenti (nessun coefficiente senza controllo o senza dichiarazione di sola lettura).

## 2. Interfaccia

- **Scheda abilità e scheda stato:** sezione espandibile «Formule e meccaniche» con un blocco per modello applicabile: nome e ID, stato (chip colorato), formula, spiegazione, tabella variabili e coefficienti (valore corrente · unità · origine · V1.0), ordine di applicazione, condizioni/precedenze/eccezioni, interazioni (navigabili), riferimenti (scheda FormulaBook, SkillBook, plugin e funzione).
- **Sottoscheda «Formule» nel workspace Classi** (consigliata): catalogo consultabile, filtro per stato e categoria, ricerca, per ogni modello l'elenco di abilità e stati che lo usano (con link). Sola lettura, nessun numero calcolato (FCA.3 resta fuori).
- Distinzione grafica dei tre tipi (`formula` / `procedure` / `code`), mai presentati allo stesso modo.

## 3. Copertura prevista e punto da decidere

| Modello | Fonte | Stato |
| --- | --- | --- |
| M0 (percentuale della statistica attuale) | ST-01 e schede AB | ATTIVA |
| B2 | AB-01 | ATTIVA |
| Combustione Cremisi (stato 101) e priorità CC1a | AB-01, AB-05 | ATTIVA (CC0 SOSTITUITA) |
| Spirito della Fiamma (102) | AB-02 | ATTIVA |
| Sussurro della Brace (103), W2 (MDR non riapplicata) | AB-05 | ATTIVA |
| Frattura Celeste (104) | AB-08 | ATTIVA |
| Conversione CV1 (Fioritura Cremisi, 110) | AB-04 | ATTIVA |
| Potenziamenti e modificatori degli stati (tratti, `FHD_PARAM_PLUS_*`, critico) | tabella dei coefficienti, SkillBook D.1 | ATTIVA |
| Ricarica Hex | FormulaBook (1 citazione) e SkillBook | da verificare |
| Recupero vitale (`FHD_LIFESTEAL_*`, cure reattive), sacrifici e recupero PT | SkillBook D.2 e plugin | vedi sotto |
| Condanna Idrica, Convergenza Implosiva, Punto Zero, Alterazione Acquatica, Prezzo dell'Abisso (Ressaw) | SkillBook C.3 e plugin | vedi sotto |

**Da decidere.** Il FormulaBook copre **solo Reuef** (AB-01…AB-08): per Condanna Idrica, Convergenza, Punto Zero, Alterazione Acquatica e Prezzo dell'Abisso non c'è una scheda, né quindi una classificazione. Propongo un quinto marcatore **«NON CLASSIFICATA (assente dal FormulaBook)»**, mostrato per tutti i modelli di Ressaw, con la fonte reale (SkillBook C.3, plugin, funzione runtime) e senza dichiarare ATTIVA ciò che non è stato approvato. La classificazione vera arriverà quando il FormulaBook avrà le schede di Ressaw (lavoro PAB, oggi in pausa). In alternativa si possono escludere i modelli di Ressaw dalla prima versione: la scelta è tua.

## 4. Esempio: abilità (Torrente di Sanji, 31)

> **Formule e meccaniche** ▾
> **B2 · Scala B2** · ATTIVA · formula · [AB-01]
> `D = arrotonda( max( D0 × Rif(L) ÷ Rif(5) × [(1 − w) + w × S_eff ÷ S_N(L)], 1 ) )`, con `D0 = moltiplicatore × S_N(5)`.
> *Il danno vale un certo numero di colpi leggeri di riferimento a ogni livello; più Maestria Hex del Normale lo aumenta (con peso w), meno lo riduce.*
>
> | Variabile | Significato | Origine | Valore corrente |
> | --- | --- | --- | --- |
> | moltiplicatore iniziale | colpo iniziale | `FHD_B2_INITIAL` · Skills #31 | 500 % (V1.0: 500 %) |
> | moltiplicatore periodico | ogni tick | `FHD_B2_DOT` · Skills #31 | 160 %/s |
> | w | peso della statistica viva | `FHD_B2_WEIGHT` · Skills #31 | 50 % |
> | statistica | quale statistica scala | `FHD_B2_STAT` · Skills #31 | Maestria Hex |
> | Rif(L), S_N(L) | riferimento Normale | `FHD_BalanceReference` (versionato, sola lettura) | — |
>
> **Ordine:** B2 → minimo 1 → arrotondamento → pipeline ST-01…ST-04. **Condizioni:** riferimento mancante → minimo 1 e avviso. **Interazioni:** Combustione (stato 101, priorità CC1a), Risonanza di Sanji (115: Maestria e Potere). **Riferimenti:** FormulaBook AB-01 · SkillBook C.2 · `FHD_BalanceScale.skillValue` · `ZDP_FusionCombat_AlphaABS.createDotAction`.

## 5. Esempio: stato (Combustione Cremisi, 101)

> **Formule e meccaniche** ▾
> **CC1a · Priorità della Combustione** · ATTIVA · procedure · [AB-05] (CC0 **SOSTITUITA**)
> *Se un nuovo fuoco ha un tick più debole di quello attivo, viene respinto e nulla cambia; altrimenti sostituisce il precedente.*
> Passi: 1) calcola il tick della sorgente (B2 oppure `max(statistica × quota, minimo)` con statistiche vive); 2) confronta con il tick attivo; 3) respingi o sostituisci.
> Coefficienti dello stato: durata (`maxTurns`), intervallo (`FHD_DOT_INTERVAL`) — **ripieghi** `FHD_DOT_RATE`/`FHD_DOT_MIN` mostrati come «ignorati dal gioco» perché le abilità usano B2. Precedenza durata: `FHD_DOT_DURATION` › `SkillDuration` › `maxTurns` (dalla catena del contratto).
> **Usato da:** Torrente, Ustione, Inferno Fiorente, Canto, Crepuscolo, Caduta (link). **Interazioni:** Spirito della Fiamma (102), Sussurro (103), Ascesa (consuma 101).

## 6. Fasi e stima

1. Contratto 1.3.0 + test di coerenza in Fusion (cataloghi di Reuef e degli stati comuni).
2. Lettura e sezione «Formule e meccaniche» in Studio (schede abilità e stato).
3. Sottoscheda «Formule» e (se deciso) modelli di Ressaw «NON CLASSIFICATA».

Rischi: il testo dei modelli è una **seconda rappresentazione** del FormulaBook (mitigata dai test di coerenza e dalle regole di AGENTS.md già vigenti: la modifica di una formula aggiorna anche il contratto); le costanti nei plugin vanno lette a mano una volta.
