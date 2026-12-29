# Manifest delle build di ZIAP Studio

Il manifest v1 descrive la release disponibile di ZIAP Studio e i pacchetti da
scaricare dopo l'autorizzazione myZenkai. La release Stabile online è la `0.8.1`,
build `15`, per Windows x64, pubblicata il 29 dicembre 2026: supporto completo alle abilità
di Edre in Classi, che richiede il contratto di combattimento 1.33.0 del gioco. Novità in
[releases/0.8.1.md](releases/0.8.1.md). Pacchetto di 126337746 byte, SHA-256
`ec8dd3aaa768d1cbc85409a9d14ab2a77ac594ceef511ba418218538a5a2db39`. Verificati i byte online di
manifest, firma e ZIP. La `0.8.0` (build `14`: pagine Classi e Quote, Eventi nel Disegno,
Risonanza psichica in prova, anteprima luci sui formati larghi) e la `0.7.1` (build `13`)
restano nel catalogo.
La `0.7.0` (build `12`), la `0.6.0` (build `11`), che ha
introdotto l'installazione firmata, e la `0.5.0` (build `10`) restano nel catalogo come
release archiviate. I pacchetti delle build precedenti rimangono immutati. La sola
preparazione locale non pubblica il manifest online.

Rimane archiviata l'**Anteprima diagnostica 0.3.3, build 6**, descritta in
[CrashReports.md](CrashReports.md). Il suo puntatore è `channels/preview.json`:
è separato dalla release Stabile. I suoi log hanno individuato l'eccezione precisa,
ora corretta nella 0.3.4. La cattura first-chance mirata resta disattivata nel
pacchetto Stabile; i normali report di errore e sessione rimangono disponibili.

La pagina **Impostazioni → Aggiornamenti** è disponibile anche senza un progetto
aperto, dal pulsante con l'ingranaggio nel pannello Progetti o nel rail compatto.
Il client e le API autenticate sono implementati; le due Cloud Functions sono
attive su `myzenkai-c58ee` nella regione `europe-west1`. Dalla 0.6.0 l'installazione
nella stessa cartella, con conferma, chiusura protetta e riavvio, è implementata
per le release firmate. Architettura, recupero e preparazione dei pacchetti sono
descritti in [StudioUpdater.md](StudioUpdater.md). Le vecchie release restano
installabili manualmente. Il backend del catalogo aggiornato e le firme della
build 11 sono attivi online.

## Preferenze e gestione delle versioni

- Controllo automatico dopo il ripristino della sessione, dopo il login e ogni sei
  ore mentre Studio è aperto; disattivandolo rimane soltanto il controllo manuale.
- Download automatico opzionale, disattivato per impostazione iniziale. Si applica
  solo alla release corrente più recente, compatibile e non ignorata.
- Canali Stabile e Anteprima separati; il cambio di canale lascia all'utente la
  scelta di controllarne le versioni.
- Catalogo con release corrente e fino a 50 manifest archiviati, selezionabili
  anche per scaricare una versione precedente o quella già in uso.
- Le versioni ignorate non attivano i download automatici e restano scaricabili
  manualmente; l'esclusione può essere rimossa dalla stessa pagina.
- Cartella dei download personalizzabile, annullamento, apertura cartella e
  rimozione del solo ZIP selezionato. L'updater viene avviato soltanto tramite
  il comando esplicito **Installa e riavvia**, dopo conferma.

Le preferenze sono salvate in
`%LOCALAPPDATA%/Zenkaiverse/ZIAP Studio/updates.json`, separatamente dal layout.
Gli ZIP sono salvati sotto `{cartellaDownload}/{build}/{rid}/{fileName}`. Dimensione
e SHA-256 vengono verificati prima di sostituire il file finale; un download
fallito o annullato non sostituisce un file esistente. Una copia già presente con
hash corretto viene riutilizzata dopo una nuova autorizzazione del backend.
Il logout annulla richieste e download in corso. L'apertura della cartella locale
e la modifica delle preferenze rimangono disponibili senza login.

## File e destinazione Storage

- [`manifest.json`](../distribution/ziap-studio-builds/manifest.json): release corrente.
- [`manifest.schema.json`](../distribution/ziap-studio-builds/manifest.schema.json): contratto JSON Schema 2020-12.
- [`New-StudioBuildManifest.ps1`](../scripts/New-StudioBuildManifest.ps1): generatore e preparazione dei file da caricare.

La sezione Storage della Console deve contenere questi oggetti:

```text
ziap_main_storage/ziap-studio-builds/
├── manifest.json
├── manifest.schema.json
├── manifest.json.sig                    # presente soltanto se firmato
└── releases/
    ├── 1/
    │   ├── manifest.json               # metadati conservati per la cronologia
    │   ├── manifest.schema.json
    │   └── win-x64/
    │       └── ZIAP-Studio-0.2.1-win-x64.zip
    ├── 2/
    │   ├── manifest.json
    │   ├── manifest.schema.json
    │   └── win-x64/
    │       └── ZIAP-Studio-0.2.2-win-x64.zip
    ├── 3/
    │   ├── manifest.json
    │   ├── manifest.schema.json
    │   └── win-x64/
    │       └── ZIAP-Studio-0.3.0-win-x64.zip
    ├── 4/
    │   ├── manifest.json
    │   ├── manifest.schema.json
    │   └── win-x64/
    │       └── ZIAP-Studio-0.3.1-win-x64.zip
    ├── 5/
    │   ├── manifest.json
    │   ├── manifest.schema.json
    │   └── win-x64/
    │       └── ZIAP-Studio-0.3.2-win-x64.zip
    ├── 6/                              # Anteprima diagnostica
    │   ├── manifest.json
    │   ├── manifest.schema.json
    │   └── win-x64/
    │       └── ZIAP-Studio-0.3.3-win-x64.zip
    └── 7/
        ├── manifest.json
        ├── manifest.schema.json
        └── win-x64/
            └── ZIAP-Studio-0.3.4-win-x64.zip
```

Per il canale Anteprima il puntatore corrente è `channels/preview.json`; i manifest
archiviati usano sempre `releases/{build}/manifest.json` e contengono il proprio
canale. I numeri build sono condivisi fra i canali. Senza manifest archiviati il
catalogo continua a funzionare con la sola release corrente.

`Storage` non è una parte del nome dell'oggetto. Il percorso del pacchetto si
ricava con `releases/{build}/{rid}/{fileName}`, relativo alla directory del
manifest. Le build pubblicate sono immutabili: un pacchetto diverso richiede un
nuovo numero build. Non usare URL pubblici, download token Firebase o URL firmati
persistenti nel manifest.

## Contratto v1

| Campo | Significato |
| --- | --- |
| `schemaVersion` | Sempre `1`; una versione ignota deve essere rifiutata. |
| `appId` | Sempre `ziap-studio`. |
| `channel` | `stable` o `preview`; la prima release usa `stable`. |
| `version` | SemVer dell'applicazione, ricavato da `ZiapStudio.deps.json` nello ZIP. |
| `build` | Intero positivo crescente, univoco fra release e canali. Non confrontare le versioni come stringhe. |
| `publishedAt` | Data UTC della pubblicazione prevista, in ISO 8601 con suffisso `Z`. |
| `releaseNotes` | Testo semplice delle novità, senza HTML o comandi. |
| `minimumWindowsBuild` | Build Windows minima; `19041` corrisponde al requisito del progetto. |
| `minimumUpdaterVersion` | SemVer minima del componente updater; `1.0.0` definisce la prima versione del futuro updater, indipendente dalla versione di Studio. |
| `packages` | Uno o più pacchetti, al massimo uno per RID. Il generatore attuale prepara un singolo RID per release. |
| `packages[].rid` | `win-x64`, `win-x86` o `win-arm64`; il client sceglie il proprio RID. |
| `packages[].format` | Sempre `zip` nella v1. |
| `packages[].fileName` | Nome semplice del file ZIP, senza percorso. |
| `packages[].size` | Dimensione dello ZIP in byte. |
| `packages[].sha256` | SHA-256 dello ZIP, 64 caratteri esadecimali minuscoli. |
| `packages[].archiveRoot` | Cartella interna da cui estrarre l'app, oppure stringa vuota per ZIP senza cartella radice. L'eseguibile è sempre `ZiapStudio.exe`. |

La build 1 precede l'introduzione del numero build nei binari. Dalla build 2 il
progetto incorpora `StudioBuild` come attributo `AssemblyMetadata` e la UI legge
versione e build dall'assembly dell'applicazione. In compilazione è possibile
usare `-p:StudioBuild=<numero>`; lo stesso numero deve essere passato al generatore.
Il generatore legge versione e RID dal pacchetto, senza dedurli dal codice sorgente.

## Generazione e caricamento

Da PowerShell 7.6 o successivo, nella radice del repository:

```powershell
dotnet publish ./src/ZiapStudio/ZiapStudio.csproj `
    -c Release -r win-x64 --self-contained true `
    -p:Platform=x64 -p:WindowsPackageType=None -p:PublishTrimmed=false `
    -p:StudioBuild=9 -p:StudioDiagnosticCapture=false -p:ZiapUiSmokeTest=false `
    -o ./artifacts/release-content/ZIAP-Studio-0.4.1-win-x64

Compress-Archive `
    -LiteralPath ./artifacts/release-content/ZIAP-Studio-0.4.1-win-x64 `
    -DestinationPath ./artifacts/ZIAP-Studio-0.4.1-win-x64.zip `
    -CompressionLevel Optimal

./scripts/New-StudioBuildManifest.ps1 `
    -PackagePath ./artifacts/ZIAP-Studio-0.4.1-win-x64.zip `
    -Build 9 `
    -ReleaseNotes 'Corretto il crash all’apertura dei progetti con flag tileset null; errori Pre-Flight isolati senza chiudere il progetto.'

Copy-Item ./artifacts/storage/ziap_main_storage/ziap-studio-builds/manifest.json `
    ./distribution/ziap-studio-builds/manifest.json
```

Il risultato è in `artifacts/storage/ziap_main_storage/ziap-studio-builds`, già
organizzato per lo Storage. La cartella `artifacts` è esclusa da Git. Per una
nuova release usare il nuovo ZIP e incrementare `Build`; omettere `PublishedAt`
per usare l'ora UTC corrente. `OutputDirectory` permette una destinazione diversa.
Con `-Channel preview` il generatore prepara `channels/preview.json` nello stesso
albero, lasciando intatto il puntatore Stabile. Conservare la cartella di staging
fra le release per mantenere anche i manifest e i pacchetti precedenti.

Prima di preparare un altro pacchetto aggiornare `Version` e `StudioBuild` in
`src/ZiapStudio/ZiapStudio.csproj` e le versioni in `Package.appxmanifest` e
`app.manifest`. Usare una directory di publish nuova e un nome ZIP nuovo:
non sovrascrivere i pacchetti delle release già pubblicate. La build viene
incorporata nell'assembly, mentre il generatore legge la versione dal `.deps.json`
del pacchetto e calcola dimensione e SHA-256 dello ZIP definitivo.

Il generatore verifica schema, versione, RID, struttura dello ZIP e assenza di
percorsi pericolosi; calcola dimensione e hash sul file reale. Rifiuta una build
inferiore a quella già preparata nella destinazione e la sostituzione di un
pacchetto con lo stesso numero build. Il controllo della progressione globale dei
build nello Storage rimane responsabilità del processo di pubblicazione.

Caricare prima il pacchetto, il manifest archiviato e lo schema sotto `releases/`,
poi lo schema principale e infine il manifest corrente e la firma.
Conservare i byte originali del manifest, senza riformattarlo dopo la firma.
Il client deve rifiutare una coppia manifest/firma incompleta o incoerente
e riprovare al controllo successivo.

## Firma della release

Il generatore può produrre `manifest.json.sig` usando una chiave RSA privata PEM
non cifrata di almeno 3072 bit, conservata fuori dal repository:

```powershell
./scripts/New-StudioBuildManifest.ps1 `
    -PackagePath ./artifacts/ZIAP-Studio-0.2.2-win-x64.zip `
    -Build 2 `
    -ReleaseNotes 'Impostazioni e Aggiornamenti di ZIAP Studio.' `
    -SigningKeyPath 'C:/percorso-protetto/ziap-release-private.pem' `
    -KeyId 'ziap-release-2026-01'
```

La firma separata è un oggetto JSON con `schemaVersion: 1`,
`algorithm: "RSA-PSS-SHA256"`, `keyId`, `manifestSha256` e `signature` in Base64.
Viene firmato l'intero `manifest.json` come sequenza di byte UTF-8 senza BOM,
incluso il newline finale. RSA-PSS usa SHA-256 e salt lungo quanto l'hash
(32 byte), come l'implementazione .NET. La chiave privata non viene copiata
nell'output. `keyId` deve risolvere una chiave pubblica inclusa nel client;
una chiave scaricata insieme al manifest non costituisce una prova di fiducia.

## Backend e attivazione online

Nel repository `D:/Zenkaiverse/Firebase`, `functions/src/ziapStudioBuilds.ts`
implementa le due nuove API HTTP nella regione `europe-west1`:

- `GET getZiapStudioBuildCatalog?channel=stable` restituisce `{ releases: [{ manifest,
  isCurrent, signedManifest? }] }`, usando il manifest corrente e gli archivi.
  `signedManifest` conserva i byte originali in Base64 e la firma separata.
- `POST createZiapStudioBuildDownload` accetta soltanto `{ build, channel, rid }`
  e restituisce nome file, hash, dimensione, URL temporaneo ed expiry.

Entrambe richiedono `Authorization: Bearer <Firebase ID token>`. Il server verifica
anche revoca/disabilitazione dell'account e il documento della sessione corrente,
con applicazione `ziap_editor`. Non richiedono i permessi Git o di un progetto.
Non accettano percorsi Storage o URL arbitrari dal client. Il broker verifica
la dimensione del file pubblicato e firma un URL di dieci minuti vincolato alla
generazione dell'oggetto Storage. Il client non invia il token Firebase a tale URL.

Il service account delle Functions deve poter leggere gli oggetti e firmare URL
con IAM `signBlob`. Le regole client di `ziap_main_storage` rimangono riservate agli
amministratori; non occorre renderne pubblici i file.

Il deploy iniziale delle due Functions è stato completato il 6 dicembre 2026.
Il 13 dicembre è stato aggiornato il solo `getZiapStudioBuildCatalog`, con supporto
ai manifest firmati, e pubblicata la release Stabile 0.6.0 build 11 nel bucket
`myzenkai-c58ee.firebasestorage.app`, sotto `ziap_main_storage/ziap-studio-builds/`.
La funzione risulta `ACTIVE`, revisione `getziapstudiobuildcatalog-00002-jiq`.

Sono stati verificati il catalogo dalla sessione myZenkai reale di Studio, la firma
RSA-PSS e l'identità dei byte del manifest. Il client ha scaricato integralmente
lo ZIP tramite il broker autenticato: `124765761` byte, SHA-256
`635bb3c17c7c66082afe620ea6c4088d3714d33ac5df42bf370ff712fcf407e3`.
Le richieste anonime al catalogo ricevono HTTP 401. Anche il pacchetto della
precedente build 10 è stato verificato e il suo manifest conservato nell'archivio.

Le ricevute locali del deploy, del caricamento e della verifica end-to-end sono in
`artifacts/updater-validated/publication/`. Per passare dalla 0.5.0 alla prima
versione con updater occorre ancora installare manualmente il pacchetto completo.

Il comando per aggiornare questi due endpoint dal repository Firebase è:

```powershell
firebase deploy --only functions:getZiapStudioBuildCatalog,functions:createZiapStudioBuildDownload
```

Per endpoint HTTPS alternativi il client supporta
`ZIAP_STUDIO_BUILD_CATALOG_URL` e `ZIAP_STUDIO_BUILD_DOWNLOAD_URL`.

## Installazione nella stessa cartella

Il download usa l'API HTTPS autenticata e verifica dimensione e SHA-256. Il comando
di installazione richiede inoltre un manifest firmato da una chiave incorporata
nell'app. L'updater separato verifica i percorsi, attende la chiusura protetta,
applica il pacchetto con backup e riavvia Studio. In caso di errore tenta il
ripristino della versione precedente. [Dettagli e limiti del recupero](StudioUpdater.md).

## Verifica

```powershell
./tests/studio-build-manifest.checks.ps1
dotnet test ./ZiapStudio.sln -p:Platform=x64 -p:WindowsPackageType=None -p:PublishTrimmed=false
```
