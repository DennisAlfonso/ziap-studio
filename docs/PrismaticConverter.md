# Convertitore Prismatico

Il workspace **Database → Convertitore Prismatico** modifica il catalogo `data/FHD_PrismaticConverter.json` del progetto aperto. La disponibilità dipende dalla presenza del file, così si può lavorare anche quando il plugin di gioco è disattivato.

Il contratto v1 è consumato da `FHD_PrismaticConverter.js` nel gioco. Gli ID degli oggetti puntano ai database RPG Maker; Studio risolve i nomi tramite la localizzazione del progetto. Il catalogo contiene categorie, gruppi espliciti di materiali alternativi, ricette con uno o più risultati, costi, catalizzatori, visibilità, sblocco, mascheramento, impostazioni e testi del menu.

Quando è presente `data/FHD_DropTables.json`, la disponibilità delle Sintocasse dipende esclusivamente dai collegamenti centrali e dalle tabelle pronte con runtime attivo. I premi si modificano nel [pannello Sintocasse e premi](DropTables.md), accessibile anche dall'oggetto. I parametri precedenti sono letti soltanto nei progetti senza il nuovo master.

Il selettore a sinistra apre Ricette, Categorie, Gruppi materiali, Impostazioni e Testi del menu. I campi guidati preservano proprietà sconosciute e localizzazioni. La sorgente avanzata modifica l'intero record soltanto premendo **Applica sorgente JSON**. I controlli sui riferimenti impediscono di salvare categorie/gruppi mancanti e ricette con ID duplicati, oggetti inesistenti o quantità non valide.

Le condizioni accettano booleani, switch, confronti di variabili, possesso, conteggi di conversioni, all/any/not e corpi JavaScript. Lo script deve restituire esattamente `true`. Studio non esegue JavaScript del progetto: gli script hanno una diagnostica esplicita e devono essere verificati nel playtest. Uno sblocco può seguire la condizione attuale (`dynamic`) oppure essere acquisito permanentemente nel salvataggio (`permanent`). Gli ID ricetta devono quindi restare stabili dopo la pubblicazione.

Le ricette mostrano nome e icona già prima della prima conversione. Il mascheramento resta soltanto una scelta esplicita per le ricette bloccate (`lockedPresentation: "masked"`); non dipende dai conteggi delle conversioni.

`requireUsableSynthChest` viene confrontato con le associazioni di FHD_InventoryCore e le tabelle CGMZ configurate. L'assenza di una tabella è un avviso: il catalogo si può salvare, mentre il runtime blocca la conversione. Non vengono generate ricompense automaticamente.

Il salvataggio attraversa `AtomicJsonFileWriter` e `ProjectWriteCoordinator`: controllo del contenuto originario, scrittura atomica e protezione con RPG Maker aperto. Le bozze JSON incomplete impediscono il salvataggio e rimangono disponibili cambiando selezione. Undo/redo e chiusura del documento usano la shell Studio esistente. Le diagnostiche compaiono anche nel Pre-Flight e aprono il workspace.

Le modifiche al catalogo vengono caricate dal gioco all'avvio: riavviare il playtest dopo il salvataggio. Nessun codice di conversione o inventario viene eseguito da Studio.

Copertura: `PrismaticConverterTests`, `PrismaticConverterViewModelTests` e controlli di concorrenza del coordinatore. Durante la verifica con il playtest completo è stata corretta anche una race nel monitor dei file temporanei: file scomparsi o bloccati non fanno terminare Studio; le verifiche di commit restano nel coordinatore.
