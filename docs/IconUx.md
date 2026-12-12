# Icone e comandi di Studio

Revisione del 12 dicembre 2026, Studio 0.4.1/build 9.

## Problemi individuati e interventi

| Area | Problema | Comportamento aggiornato |
|---|---|---|
| Barra del documento | Etichette lunghe, overflow disabilitato | Ionicons, comandi compatti e menu di overflow nativo con etichette complete |
| Navigazione Studio | Simboli eterogenei | Stessa famiglia outline per shell ed Explorer; nomi dei documenti conservati |
| Git | Comandi lunghi e ripetitivi | Icone e verbi brevi; tooltip con il significato di fetch/pull/merge/push |
| Collisioni | Selezione degli strumenti tramite menu | Palette diretta per selezione, rettangolo, cerchio e pennello |
| Editor mappe | Pannelli che comprimono la mappa | Pannelli richiudibili, preferenze locali e adattamento alle finestre strette |
| Accessibilità | Simboli senza descrizione, tab solo con mouse | Nomi accessibili, tooltip al focus, frecce fra tab e strumenti, stato selezionato esplicito |

Le azioni frequenti usano icone; **Applica** e **Salva** mantengono una breve
etichetta dove serve distinguere il risultato. Nomi, proprietà, dati e conferme
di operazioni distruttive conservano il testo. Le icone sono decorative per
lo screen reader: il nome completo appartiene al comando.

## Posizione degli asset

La cartella fornita in `src/ionicons` è stata trasferita in
`src/ZiapStudio/Assets/Icons/Ionicons`: 1.356 SVG, circa 847 KiB. La licenza MIT
di Ionic è inclusa. Non servono CDN o pacchetti JavaScript aggiuntivi.

Il controllo nativo è `Controls/Ionicons.cs`, usato tramite la proprietà
allegata `Ionicons.Name` su `ImageIcon`. Colore, trasparenza e contrasto seguono
il Foreground di WinUI. I gestori sui pennelli vengono rimossi quando il
controllo esce dalla vista. Gli originali SVG restano invariati.

Collisioni e Illuminazione condividono `Assets/EditorUi/`. Gli SVG sono
maschere CSS che seguono il colore del comando. WebView2 espone soltanto i
due file UI e i percorsi SVG previsti, senza estendere l'accesso ai file del
gioco. L'interfaccia conserva i controlli e i messaggi di authoring esistenti.

## Layout e navigazione

- Comandi da 36 px con icone da 20 px; palette da 32 px con icone da 18 px.
- Navigatore nascosto automaticamente sotto 980 px e inspector sotto 720 px.
  I pulsanti in alto riaprono i pannelli. Sotto 960 px rimane aperto un solo
  pannello, anche quando si ridimensiona una finestra con entrambi aperti.
- Preferenze distinte per ciascun editor. Nascondere un pannello non elimina
  la selezione o il documento.
- Tab con frecce sinistra/destra e Home/End; gli strumenti di disegno hanno
  la stessa navigazione. Esc chiude il tooltip e conserva l'annullamento del
  tratto previsto dall'editor.
- I comandi `hidden` restano nascosti. I tooltip funzionano anche da tastiera;
  lo stato disabilitato e il focus non dipendono soltanto dal colore.

## Verifiche

55 test ViewModels e 68 test Services pertinenti superati. SVG nativi verificati
su 24 simboli rappresentativi e su AppBarButton; cambio di Foreground verificato.
Pannello Git nei temi chiaro/scuro a 1100×900 e 900×600, con le operazioni simulate
e senza rete. Prova WinUI/WebView2 di Collisioni: host condiviso accessibile,
editing, salvataggio, recupero, profilo attore e pubblicazione su copia isolata.

Le prove browser di Collisioni e Illuminazione verificano 600/900 px, risorse
SVG locali, comandi nascosti, preferenze dei pannelli, tab e tooltip da tastiera.
Restano eseguite le prove funzionali di disegno, pagine/switch, luci, condizioni,
copia/eliminazione protetta, tile e navigazione. Nessuna mappa del progetto
originale viene modificata da queste prove.

Artefatti locali: `.codex-temp/collision-tests/editor.png`,
`.codex-temp/collision-tests/collisions-compact.png`,
`.codex-temp/lighting-tests/preview.png`,
`.codex-temp/lighting-tests/lighting-compact.png` e i rispettivi `editor-ui.json`.
