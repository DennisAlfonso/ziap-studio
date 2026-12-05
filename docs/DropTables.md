# Sintocasse e premi

Il workspace **Database → Sintocasse e premi** modifica `data/FHD_DropTables.json`. Da **Database → Oggetti**, il pulsante **Tabella Sintocassa** apre direttamente la cassa selezionata nella stessa sessione del catalogo. Compare per gli oggetti collegati nel master o con notetag `<Category: Sintocassa>`; le categorie generiche dei frammenti non bastano.

Il pannello a tabella include tipo, premio con icona, quantità minima, extra casuale 0–N, peso e probabilità effettiva. Sono supportati oggetti, armi, armature, Rod (icona 1472), ID valuta CGMZ e riferimenti ad altre tabelle. Il pulsante «Apri» entra nella tabella referenziata. La vista «Tutte le tabelle» include quelle usate solo dagli eventi, come `cassaAP`. Se più casse condividono una tabella, il pannello lo indica.

I pesi vengono normalizzati: ogni tabella pronta assegna un premio positivo. Non è prevista una probabilità di estrazione vuota. Le nuove tabelle partono come bozze disabilitate: aggiungere premi e abilitare «Tabella pronta». I problemi di una bozza sono avvisi, mentre riferimenti inesistenti, cicli, quantità non valide e assenza di pesi positivi impediscono di salvare una tabella abilitata. Il gioco impedisce di aprire e consumare una cassa con tabella non pronta.

Sono modificabili anche messaggio predefinito e messaggi dei premi, con token `%amt`, `%name`, `%icon`, `%cunit`, `%ccolor`. Nomi e icone provengono dai database del progetto e dal relativo IconSet. Le modifiche conservano i campi aggiuntivi del JSON, condividono Annulla/Ripristina e usano il salvataggio atomico esistente, con hash del file e controllo della convivenza con RPG Maker. Il Pre-Flight espone errori e bozze ancora da completare.

Il runtime richiede `CGMZ_DropTables` seguito da `FHD_DropTables`, prima di `FHD_InventoryCore`. Con il master presente il Convertitore legge esclusivamente i suoi collegamenti e le tabelle pronte, senza unirli ai parametri precedenti. I parametri restano un fallback solo nei progetti precedenti privi del nuovo file.

La migrazione del gioco conserva tutte le 71 righe delle quattro tabelle esistenti e collega tutte le nove Sintocasse (#36–42, #214 e #215). Rara, Leggendaria, Mitologica, Città Diruta, Terre sconfinate e Lame infrante sono bozze senza premi inventati. Le ultime due non avevano notetag o collegamento; il master le identifica esplicitamente. I totali originali diventano pesi relativi: i premi in coda sono raggiungibili e il totale effettivo è sempre 100%.

Verifiche: `DropTablesTests` (validazione, persistenza, concorrenza, rilevamento casse, integrazione e Convertitore), `DropTablesViewModelTests` (pannello, probabilità, bozze e cronologia), compilazione WinUI e playtest NW.js completo del gioco.
