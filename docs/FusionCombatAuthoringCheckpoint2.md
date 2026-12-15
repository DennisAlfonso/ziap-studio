# Checkpoint Class Authoring 2 — gate conclusivo

15 dicembre 2026. **Mathematical Typesetting accettata dal Game Designer**, senza espansioni del catalogo. Tag annotato coordinato: `checkpoint/fca-class-authoring-2` nei repository Fusion e Studio. Nessuna nuova build distribuita.

## Diagnosi dei 40 fallimenti Git

La prima ripetizione riproduce 40/40 fallimenti, tutti prima del fetch effettivo. Il test ora mostra il testo già catturato da stderr, senza cambiare la condizione di successo:

```text
git fetch origin: exit 128
error: missing config value GIT_CONFIG_VALUE_0
fatal: unable to parse command-line config
```

L'ambiente del runner Codex aggiunge un blocco temporaneo `GIT_CONFIG_COUNT=10` con due valori vuoti (`GIT_CONFIG_VALUE_0`, `GIT_CONFIG_VALUE_5`) che azzerano credential helper per URL del runner. Nel processo Git avviato tramite .NET il valore vuoto non arriva: Git rifiuta il blocco prima di accedere all'origine locale. Non è un errore del merge, del repository remoto o delle modifiche FCA.

Per la ripetizione nelle normali condizioni si rimuove **solo dal processo PowerShell della prova** il blocco aggiunto dal runner (`GIT_CONFIG_COUNT`, `GIT_CONFIG_KEY_n`, `GIT_CONFIG_VALUE_n`); `dotnet test` e il codice dei test rimangono gli stessi. Nessuna modifica persistente a Git, helper, credenziali, protocollo, protezioni o codice Git di Studio. Il test non sopprime errori e non altera le aspettative. **40/40 passano**, nessun test ignorato o non eseguibile.

Confronto aggiuntivo: sorgenti esportati da `checkpoint/fca-class-authoring-1` (`7d0fba6d2bc62b84fa8820373aa6d7bceeaab44d`) in una cartella isolata, stesso ambiente normale, stessi 40 semi. Risultato: **40/40 Git superati**, e lo stesso fallimento `BuildExplorerAsync_BuildsSemanticRpgMakerMzTree` della versione corrente. Quest'ultimo aspetta due nodi mappa e trova anche «Collegamenti mappe». Nessuna regressione FCA emersa.

## Esiti completi

| Prova | Superati | Falliti | Ignorati |
| --- | ---: | ---: | ---: |
| Git differenziale, ambiente del runner (diagnosi) | 0 | 40, blocco di configurazione invalido | 0 |
| Git differenziale, ambiente normale | 40 | 0 | 0 |
| Checkpoint 1, Git + caso Explorer nello stesso ambiente normale | 40 | 1, Explorer preesistente | 0 |
| Services corrente, suite completa in ambiente normale | **1131** | **1, Explorer preesistente** | **0** |
| ViewModels, suite completa | **66** | **0** | **0** |
| Fusion, contratto e plugin veri | **13** | **0** | **0** |
| Renderer, WebView reale offline | **269 controlli**, 24 modelli, 35 blocchi | **0** | **0** |

I 129 test di combattimento sono inclusi nella suite Services completa. Il gate passa con l'unico difetto preesistente riprodotto sul checkpoint precedente; non si dichiara una suite completamente verde. Dati macchina e messaggi dei fallimenti: [tests.json](fcaCheckpoint2/tests.json).

## Rifiniture approvate

- Le abilità implementate di Ressaw mostrano **«In attesa del primo bilanciamento»**. La regola generale delle durate è indicata come procedurale, non oggetto di bilanciamento. Classificazione e valori non cambiano.
- `latex` viene dichiarato solo per i simboli matematici. Etichette come durata, raggio e finestra usano il normale carattere dell'interfaccia; la colonna è «Simbolo / etichetta». Nessun redesign.
- Tutti i 35 blocchi, le condizioni, le eccezioni e l'ordine approvati restano identici alle definizioni validate prima delle rifiniture. **CV1** mantiene rami inattivi con prelievo e quota zero, condizione del massimo/tasso positivo, quota PT mancante per il ramo PS, soglia PS, floor, resti, peso, limite e reset. Nessuna valutazione matematica delle espressioni in Studio.

## Preflight dei due repository

Riesaminati inventario e diff dal checkpoint 1, compresi D4, snapshot storico, catalogo, contratto, renderer, licenza, test, strumenti e documentazione. Snapshot V1.0 e impronte congelate conservati; protezione D4 sempre facoltativa. Il contratto mantiene `schemaVersion: 1` e introduce opzionalmente notazione e blocchi in **1.4.0**. Studio accetta ancora i contratti 1.1–1.3, con fallback testuale e senza compromettere l'editing.

Verificati **615/615 hash** dei file protetti e **24/24 espressioni originali** del catalogo 1.3.0. Il registro portabile [integrity.json](fcaCheckpoint2/integrity.json) conserva gli SHA-256 e specifica che la modifica preesistente di `data/Tilesets.json` è preservata sul disco, ma esclusa dal checkpoint. Nessun plugin, coefficiente, baseline, dato di gioco o riferimento Normale modificato dal lavoro FCA.

Build normale **Release win-x64 self-contained**, con `ZiapUiSmokeTest=false`, prodotta esclusivamente in `.codex-temp` per il preflight. Tutti i **67 file** di `Assets/Math`, inclusi KaTeX 0.19.1, CSS, **60 font**, licenza MIT e metadati, sono presenti e identici ai sorgenti; le impronte del distributable coincidono con `UPSTREAM.json`. Il tipo diagnostico `CombatMathUiSmoke` e il suo interruttore sono assenti dall'assembly normale. Esito: [release-assets.json](fcaCheckpoint2/release-assets.json). Nessuna firma, upload, rilascio o modifica di versione/build distribuita.

Screenshot finali e report della prova offline nella vista reale sono in [fcaMath](fcaMath/). Condivisione rigenerata; il diff sorgenti usa come base il checkpoint 1, così resta disponibile anche dopo i commit.

Esclusi dai commit: `.codex-attachments/`, `.codex-temp/`, output di build, copie del progetto, journal e resoconti di salvataggio delle prove; in Fusion anche `data/Tilesets.json` e `.ziap/map-material-library.json`, modifiche concorrenti estranee. Nessuno di questi file viene eliminato o ripristinato.

## Storia e identificazione coordinata

D4, snapshot e catalogo erano già pubblicati insieme nei commit **Fusion `50bb9b57acb14c35b155dd619a8a4bde8a4c06eb`** e **Studio `d44db34ea223ca320c38aa774c5cb8446f7d6028`**. Sono mantenuti come antenati: separarli ora richiederebbe riscrivere storia condivisa. Il nuovo commit autosufficiente di ciascun repository consolida la sola presentazione matematica, le rifiniture e questo gate. Nessun amend o force push.

Gli **SHA completi di entrambi i nuovi commit** sono registrati nel messaggio del tag annotato in **entrambi** i repository; costituiscono il registro coordinato immutabile senza un riferimento circolare al commit che contiene questo documento:

```powershell
git rev-parse 'checkpoint/fca-class-authoring-2^{commit}'
git for-each-ref --format='%(contents)' refs/tags/checkpoint/fca-class-authoring-2
```

Pubblicazione autorizzata nell'ordine **Fusion, poi Studio**, con branch e relativo tag nella medesima operazione atomica per ogni repository. Il vecchio tag rimane intatto:

| Repository | Checkpoint 1: commit | Oggetto del tag annotato conservato |
| --- | --- | --- |
| Fusion | `fae492979c62c0d90ad863ddf54acd51bfe01a02` | `ab8f2bf1adad7c1fcc3e4da8e5477f3e7cddfb78` |
| Studio | `7d0fba6d2bc62b84fa8820373aa6d7bceeaab44d` | `3ff23fb68208b06ce2d37f470c78ef22f9c9e4fa` |

**STOP dopo il checkpoint.** FCA.3–FCA.7 rinviate; PAB.6.9 e PT02 in pausa fino alla decisione del Game Designer. Nessuna nuova funzionalità FCA e nessuna nuova build distribuita autorizzata da questo checkpoint.
