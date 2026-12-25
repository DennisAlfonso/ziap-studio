# Explorer del progetto

L'explorer di un progetto RPG Maker è diviso per lavoro, con un selettore in cima:

| Sezione | Contenuto |
|---|---|
| Strumenti | Mondo, Storia, Combattimento, Oggetti, Audio (compaiono solo i gruppi con strumenti disponibili) |
| Mappe | le mappe del progetto |
| Dati | tabelle di RPG Maker, poi i dati FHD, Fusion, PKD e gli altri |
| File | plugin, configurazione, assets, tutti i file |

- Il riordino sta in `ExplorerSections.Arrange`: sposta le voci senza cambiarne documenti e percorsi.
- Un nuovo strumento non assegnato a un gruppo compare in «Altri strumenti»: aggiungerlo a `ToolGroups`.
- La casella «Cerca nel progetto» attraversa tutte le sezioni (senza maiuscole né accenti, più parole in
  qualunque ordine, almeno una sul nome). Invio apre il primo risultato, Esc torna alle sezioni.
- «Plugin» elenca tutti i file di `js/plugins`, sottocartelle comprese.
- Ogni sezione ha il proprio `TreeView` (`ProjectExplorerView`). Non ricambiare la sorgente di un albero solo:
  chiude l'app con una corruzione di memoria.
- Prova del pannello: build con `-p:ZiapUiSmokeTest=true`, avvio con `--explorer-smoke`.
- Ancora da fare:
  ultima sezione ricordata fra un avvio e l'altro.
