# Diagnostica dei crash di ZIAP Studio

## Versioni fino alla 0.3.2

Non scrivono un log di crash interno. Sul PC interessato aprire il Visualizzatore
eventi (`eventvwr.msc`), in **Registri di Windows → Applicazione**. Raccogliere gli
eventi `Application Error` (1000), `Windows Error Reporting` (1001) ed eventuali
`.NET Runtime` (1026), alla stessa ora, che nominano `ZiapStudio.exe`.

Il report del 7 dicembre 2026 identifica `Microsoft.UI.Xaml.dll` con
`0xc000027b` e il bucket WER segnala `combase.dll` con `0x80131509`. Il primo è
un contenitore per una *stowed exception*; il secondo corrisponde a
`InvalidOperationException`. Non identificano da soli il messaggio, la riga che
ha generato l'errore o un difetto in quelle DLL. Vedere la documentazione
[WinUI sui crash](https://github.com/microsoft/microsoft-ui-xaml/blob/main/docs/external/debugging_crashes.md)
e [InvalidOperationException](https://learn.microsoft.com/en-us/dotnet/api/system.invalidoperationexception).

## Anteprima diagnostica 0.3.3, build 6

La build include:

- Log di sessione con versione, build, runtime, sistema e passaggi eseguiti da app
  e pannello Git. Nessun caricamento automatico a un server.
- Report delle eccezioni non gestite WinUI, AppDomain e TaskScheduler con HRESULT,
  eccezioni interne e stack trace.
- Cattura mirata delle `InvalidOperationException` prima dell'interoperabilità
  WinRT: alcuni callback possono terminare il processo senza passare dagli altri
  gestori. Questa cattura viene attivata dal metadato `DiagnosticCapture=true`,
  incluso solo nel pacchetto diagnostico preparato con `StudioDiagnosticCapture=true`.
- Protezione dall'apertura simultanea di più pannelli Git; gli errori gestibili
  durante costruzione e apertura vengono mostrati nel messaggio di errore della
  pagina e registrati nel log.

I log ricevuti hanno poi identificato la causa del crash segnalato: la lettura
di flag tileset null, corretta nella 0.3.4 come descritto sotto. L'anteprima resta
un pacchetto di diagnosi precedente al fix.

## Causa individuata e correzione 0.3.4, build 7

Il report `error-20261207-192429-33064-…` della build 6 contiene:

```text
System.InvalidOperationException:
The requested operation requires an element of type 'Number',
but the target element has type 'Null'.
FusionWorldWorkspaceService.ReadIntArray
FusionWorldWorkspaceService.LoadTilesetsAsync
FusionWorldPreflightProvider.ScanAsync
PreflightScanner.ScanAsync
MainPageViewModel.AnalyzePreflightAsync
MainPageViewModel.LoadProjectAsync
MainPage.RecentProjectsList_ItemClick
```

La chiusura avveniva aprendo il progetto dalla lista dei recenti, durante il
controllo automatico World & Navigation. Il tileset 53 del progetto verificato
contiene 3344 flag, di cui 3295 null: il JSON è valido, ma `TryGetInt32` richiede
comunque un elemento di tipo Number prima di tentare la conversione.

La 0.3.4 verifica il tipo prima della lettura, conserva tutti gli indici e usa
zero per le posizioni non numeriche nella rappresentazione in memoria. Le stesse
verifiche coprono celle mappa, regioni e metadati numerici. Non riscrive i JSON del
progetto. I moduli Pre-Flight vengono isolati: un errore recuperabile produce una
segnalazione visibile e permette agli altri controlli di continuare. Cancellazione
e guasti di integrità del processo non vengono convertiti in normali problemi
dei dati.

Il pacchetto Stabile conserva i log ordinari, con `DiagnosticCapture=false`.

## Recuperare i file

1. Estrarre la build da verificare in una cartella nuova e avviare `ZiapStudio.exe`.
2. Ripetere il passaggio che causava la chiusura e annotare l'ora e l'azione.
3. Aprire in Esplora file:

   ```text
   %LOCALAPPDATA%\Zenkaiverse\ZIAP Studio\logs
   ```

4. Raccogliere i file più recenti di quella sessione:
   - `session-*.log`: sequenza delle operazioni.
   - `error-*.log`: eccezioni registrate dagli handler globali o gestite dal pannello.
   - `firstchance-*.log`: errori intercettati prima di WinRT nella build diagnostica.

I report first-chance sono una finestra di al massimo otto file per sessione e
possono contenere anche eccezioni che l'app ha poi gestito: la loro presenza non
equivale da sola a un crash. Correlare sempre timestamp, ultimo passaggio e report
Windows. Nei log vengono mascherati Bearer, credenziali Git comuni, parametri di
token/firma e chiavi private riconosciute. La scrittura fallita non deve cambiare
il comportamento dell'app.

Per un crash nativo che non produce una corrispondente eccezione gestita può
servire il dump `.dmp` indicato nell'evento 1001, se Windows lo conserva ancora.
Il percorso `ReportArchive` fornito da Windows può contenere ulteriori metadati.
I dump LocalDumps non sono attivi per impostazione iniziale e si configurano
secondo la [procedura Microsoft](https://learn.microsoft.com/en-us/windows/win32/wer/collecting-user-mode-dumps).

## Verifica riproducibile dell'interfaccia e dei report

La modalità di prova viene compilata solo con `ZiapUiSmokeTest=true`. Usa dati
fittizi del caso un commit locale / quattro remoti: non apre né modifica alcun
repository e non effettua richieste di rete.

```powershell
dotnet publish ./src/ZiapStudio/ZiapStudio.csproj `
    -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 -p:WindowsPackageType=None -p:PublishTrimmed=false `
    -p:ZiapUiSmokeTest=true -p:StudioDiagnosticCapture=true `
    -o ./artifacts/ui-smoke-0.3.3
```

Eseguire l'eseguibile di prova con `--git-panel-smoke` per apertura, anteprima,
espansione, scorrimento, annullamento, conferma e chiusura. Le quattro prove usano
1100×900 e 900×600, nei temi chiaro e scuro. Il risultato è nel file
`git-ui-smoke.log` accanto all'eseguibile.

Con gli argomenti `--git-panel-smoke --ui-smoke-crash` il programma provoca
deliberatamente un'eccezione WinRT non gestita in un callback separato. La prova
verifica che il log first-chance contenga `0x80131509`, il messaggio di test e lo
stack trace prima della terminazione nativa. Questa modalità e i servizi fittizi
sono esclusi dal pacchetto per il collega.
