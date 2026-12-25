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
- Ogni sezione ha il proprio `TreeView` (`ProjectExplorerView`). Non ricambiare la sorgente di un albero solo:
  chiude l'app con una corruzione di memoria.
- Prova del pannello: build con `-p:ZiapUiSmokeTest=true`, avvio con `--explorer-smoke`.
- Ancora da fare: ricerca, elenco completo dei plugin (oggi i primi 100 di `js/plugins`, senza sottocartelle),
  ultima sezione ricordata fra un avvio e l'altro.
