# FCA — Mathematical Typesetting (15 dicembre 2026)

Implementazione funzionale e grafica **accettata dal Game Designer**. Consolidata nel checkpoint Class Authoring 2 dopo il [gate conclusivo](FusionCombatAuthoringCheckpoint2.md). Rifinitura di presentazione del catalogo approvato: nessuna nuova fase di bilanciamento o simulazione FCA.3. Politica D4, primo bilanciamento V1.0, riferimento Normale, coefficienti e formule runtime invariati.

## Rendering e contratto

KaTeX **0.19.1** distribuito in `Assets/Math/katex-0.19.1`: JavaScript, CSS, tutti i 60 font nei tre formati e licenza MIT originali. Pacchetto ufficiale npm, versione fissata, nessuna CDN e nessun caricamento esterno. Provenienza e impronte in `UPSTREAM.json`.

`Assets/Math/formula-renderer.js` è riutilizzabile senza dipendenze Fusion. Il componente serve sia le schede contestuali sia il catalogo. Equazioni principali in display mode, MathML per accessibilità, frazioni, sommatorie, prodotti, indici, esponenti, parentesi dimensionate, min/max/round, floor, casi e righe multiple. Blocchi separati con etichetta e copia del sorgente LaTeX; quando l'accesso agli appunti è negato si seleziona il sorgente in un campo di sola lettura. Formule centrate, temi chiaro/scuro, scorrimento orizzontale delle sole espressioni lunghe senza ritaglio.

Contratto Fusion **1.4.0**, `schemaVersion: 1`: estensione additiva, compatibile con le letture precedenti. Campo opzionale `mathBlocks: [{label, latex}]`; campo opzionale `latex` su variabili, coefficienti e costanti per usare la medesima notazione nelle tabelle. `expression` resta obbligatoria e **tutti i 24 testi originali sono conservati identici**. Nessun valore corrente di bilanciamento nel LaTeX: si usano simboli, risolti nelle tabelle dal percorso di editing già esistente. I numeri delle equazioni sono identità, conversioni di unità o costanti fissate nel runtime, non copie dei coefficienti del database.

## Sicurezza e compatibilità

- `trust:false`, `strict:'error'`, `throwOnError:true`, macro nuove per ogni chiamata, `maxExpand:200`, `maxSize:20`.
- Massimo 4096 caratteri per espressione, 32 livelli di parentesi graffe e 16 blocchi per modello; etichette fino a 200 caratteri. Elenco esplicito di comandi consentiti e ambienti `aligned`, `gathered`, `cases`.
- Vietati definizioni di macro, HTML, link, risorse esterne, URL e comandi di layout arbitrario. Il contratto non viene valutato come matematica o eseguito come codice. Il renderer passa il testo solo a KaTeX, le etichette a `textContent`.
- LaTeX assente, malformato, troppo complesso, invalido o non supportato: ritorna **l'intera `expression` originale**. Un blocco invalido non lascia un'equazione parziale. Le altre formule e l'editing restano disponibili. Il parser C# tollera anche una struttura `mathBlocks` di tipo errato senza scartare il modello testuale.
- CSP invariata, senza `unsafe-inline` o `unsafe-eval`. WebView con strumenti sviluppatore e host objects disabilitati, permessi negati e nuove finestre bloccate. Navigazione e messaggi limitati alla pagina Classi; richieste ammesse solo per i file della pagina, del renderer e di KaTeX/font locali. Il virtual host espone asset dell'app, mai il progetto.
- Contratti 1.1/1.2: formule non disponibili ed editing intatto. 1.3: catalogo testuale senza `mathBlocks`. 1.4: tipografia opzionale. Nessuna modifica alla compatibilità dello schema.

Classificazione, runtime e bilanciamento sono riuniti in una riga compatta. Un coefficiente assente dal contesto è «non applicabile nel contesto», senza presentarlo come un ripiego in uso; i campi realmente risolti conservano provenienza e indicazione di ripiego ignorato/usato.

## Riesame dei 24 modelli

| Modello | Presentazione e semantica conservata |
| --- | --- |
| Danno nativo e pipeline | Prodotto iniziale e frazione della guardia; varianza, arrotondamento, minimo, barriere e modificatori successivi restano nell'ordine naturale documentato |
| M0 | Statistica attuale e variante PS massimi + Maestria; minimo prima della pipeline |
| B2 | Taratura, rapporto dei riferimenti, miscela con peso simbolico; massimo prima di round, poi pipeline; nessun riferimento inventato |
| Danno periodico | Casi alternativi B2/non B2; quota e minimo del ripiego non applicati al ramo B2; intervallo e durata restano naturali |
| CC1a | Confronto dei tick ricalcolati adesso; inferiore respinta, parità sostituisce; timer spiegato in linguaggio naturale |
| Spirito della Fiamma | Centro e ricaduta B2 distinti; condizioni di marchio, innesco e raggio conservate |
| W2 — Sussurro | Sommatoria dei PS effettivi della Combustione e round una volta alla chiusura; nessuna seconda MDR o Frattura |
| Frattura Celeste | Round del danno dopo il bonus del lanciatore; eccezioni e primo colpo di Ascesa conservati |
| Impatti casuali | Floor del rapporto più caso condizionale sul resto; ondate indicizzate da zero |
| Critico | Probabilità, bonus ed eccedenza, danno in tre passaggi; moltiplicatori simbolici, critico garantito ed esclusioni conservati |
| Sacrificio PS periodico | Floor, minimo del prelievo e tetto che preserva la soglia, nello stesso ordine |
| CV1 | Dovuto intero con floor e tolleranza runtime, quote effettivamente pagate, peso PS, accumulo limitato e bonus proporzionali; resti, soglia, rami inattivi, nessun debito e reset al rilancio spiegati naturalmente |
| H0 | Costo di una carica in notazione; ricarica ed esclusioni restano procedurali |
| Potenziamenti/tratti | Somma dei bonus piatti, prodotto dei moltiplicatori e somma dei punti percentuali |
| Stati legati alla classe | Testo procedurale, nessuna equazione forzata |
| Recupero vitale | Floor sulla quota dei PS realmente sottratti, poi fisso e tetto dei PS mancanti |
| Cure e recupero PT | Tre passaggi: lancio, reattiva e PT al secondo; floor solo dove previsto |
| Prezzo dell'Abisso | Sacrificio, rimborso e ricaduta separati; floor, PS − 1, primo impatto riuscito, pagamento positivo e finestra fissa conservati |
| Condanna Idrica | Esplosione con minimo, solo a scadenza naturale; bolle e annullamenti restano procedurali |
| Convergenza Implosiva | Primo colpo, implosione a due statistiche e cura per istanza separati; minimi, danno effettivo e ritardo conservati |
| Punto Zero | Potere meno sola RES non ignorata, minimo e critico garantito |
| Ascesa A0 | Testo procedurale; usa la scarica W2 già descritta, nessuna formula aggiuntiva inventata |
| Protezioni e controllo | Testo procedurale |
| Precedenza delle durate | Catena naturale, differenze per effetto conservate |

Totale: **24 modelli riesaminati, 20 con 35 blocchi matematici**, quattro procedurali conservati in testo.

## Verifiche

| Verifica | Esito |
| --- | --- |
| Build dell'app con diagnostica nativa | Superata |
| Test Services di combattimento | **129/129** (inclusi 8 nuovi casi parser e compatibilità 1.1–1.4) |
| Test ViewModels | **66/66** (incluso aggiornamento accodato del catalogo) |
| Contratto e plugin veri Fusion | **13/13**, con casi runtime esistenti, precedenze, baseline e nuovo controllo della notazione simbolica |
| Renderer nella WebView reale | **267 controlli**, 24 modelli, tutti i 35 blocchi e notazioni delle tabelle renderizzabili |
| Fallback e isolamento | Contratti precedenti, `mathBlocks` malformati, sorgenti invalidi, HTML, URL, comandi vietati, limiti, blocco valido seguito da invalido e formula successiva valida |
| Copia LaTeX | Sorgente esatto e percorso alternativo con appunti negati |
| Offline | Rete della WebView impostata **offline**, pagina ricaricata, equazioni e font renderizzati; tutte le richieste osservate sono al virtual host locale |
| Bozza → Applica → Undo → Redo → Salva | Provata tramite pagina/bridge/VM/store veri su copia isolata: 500 → 600, valore su disco aggiornato e V1.0 fermo a 500; ripristino a 500 tramite lo stesso flusso |
| Tema chiaro e finestra ridotta | Provati nella WebView reale a 780×850; espressione B2 raggiungibile integralmente mediante scorrimento |
| Dati e runtime protetti | Impronte dei **615 file** sotto `data/` e `js/` (escluso il contratto descrittivo) invariate, comprese le modifiche locali preesistenti |

La prova del ciclo rapido ha rilevato una ricarica persa nella vista: `ClassWorkspaceViewModel` ora accoda un aggiornamento quando ne arriva un altro durante una lettura. Test dedicato con lettura ritardata e verifica reale dopo il salvataggio; nessuna modifica al percorso di scrittura o al runtime.

La suite Services completa è stata eseguita: **1091 superati e 41 falliti**. Uno è il caso già documentato `BuildExplorerAsync_BuildsSemanticRpgMakerMzTree`; gli altri 40 sono i semi di `GitMergeDifferentialTests`, che si fermano a `git fetch origin` con codice 128. Nessuno dei file Git è modificato da questa attività. I 129 test di combattimento passano. La suite completa non viene quindi dichiarata verde.

Riproduzione della prova nativa: `./scripts/Test-CombatMath.ps1`. Compila un'app diagnostica, crea una copia sotto `.codex-temp`, usa la **vista di produzione** e salva report/screenshot nella cartella della prova. Gli hook sono compilati solo con `ZiapUiSmokeTest=true`, come gli altri smoke test del repository. Nessun test esegue il LaTeX come calcolo.

## Screenshot nell'app reale

- [B2](fcaMath/B2.png)
- [W2 — Sussurro della Brace](fcaMath/W2.png)
- [CV1](fcaMath/CV1.png)
- [Prezzo dell'Abisso](fcaMath/Prezzo-dell-Abisso.png)
- [B2 — tema chiaro, finestra ridotta](fcaMath/B2-light-narrow.png)

Report macchina e richieste locali in `docs/fcaMath/`. Controllo manuale dell'interfaccia interrotto dall'utente con Esc dopo l'acquisizione e le prove automatiche; nessun ulteriore controllo del computer effettuato.

Gli esiti sopra riportano la prima validazione. Il gate conclusivo identifica la causa ambientale dei 40 errori Git e porta i risultati correnti a **1131 Services superati, un solo fallimento preesistente**, 66 ViewModels, 13 prove Fusion e **269 controlli** della vista reale offline. Rifiniture limitate a etichette di bilanciamento Ressaw e distinzione simboli/etichette; formule e condizioni identiche. Screenshot e report macchina aggiornati. Documentazione e Condivisione sincronizzate; commit/push del checkpoint 2 autorizzati. Nessuna nuova baseline, simulazione o build distribuita. STOP dopo il checkpoint.
