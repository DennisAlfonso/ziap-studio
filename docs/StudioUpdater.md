# Installazione degli aggiornamenti

ZIAP Studio 0.6.0 (build 11) introduce l'updater 1.0.0. Il catalogo mantiene
compatibilità con le release precedenti: quelle senza firma restano scaricabili,
ma richiedono l'estrazione manuale. Per passare dalla 0.5.0 alla prima versione
che contiene l'updater occorre ancora installare manualmente il pacchetto completo.

La release è online sul canale Stabile dal 13 dicembre 2026. Il catalogo Firebase
aggiornato, il manifest e le firme sono stati pubblicati; la lettura autenticata
e il download completo del pacchetto sono stati verificati con il client di Studio.

## Flusso utente

In **Impostazioni → Aggiornamenti**, scaricare una release firmata e scegliere
**Installa e riavvia**. La conferma mostra versione, build e cartella interessata.
Il download automatico non autorizza mai un'installazione.

L'app prepara il pacchetto prima di chiudersi. Attende che salvataggi, operazioni
Git e operazioni Story/localizzazioni siano terminati. Acquisisce le digitazioni
Boss/Nemici ancora pendenti e offre **Salva tutto / Non salvare / Annulla**.
Un salvataggio fallito, un conflitto o un input non valido impediscono di procedere
con Salva tutto. Una bozza nel Composer deve essere completata con i suoi comandi,
oppure scartata esplicitamente con Non salvare. I leaf Story modificati vengono
salvati nello staging tramite il servizio già utilizzato dall'editor.

Le finestre mappe/illuminazione sganciate tornano al documento prima del controllo;
annullare l'installazione mantiene gli editor utilizzabili e le modifiche presenti.

La destinazione deriva da `Environment.ProcessPath`, acquisita dal processo Studio.
Il nuovo EXE, le DLL, il runtime e le risorse vengono installati nella stessa
directory. `archiveRoot` viene rimosso dal percorso delle voci dello ZIP.
Progetti, preferenze in LocalAppData e file estranei all'inventario non vengono
cancellati. La cartella deve essere scrivibile: non è prevista elevazione UAC
automatica. L'app segnala l'assenza dei permessi prima di chiudersi.

## Componenti e protocollo

- `ZiapStudio.UpdateEngine`: verifica firme, percorsi, ZIP, inventari e transazioni.
- `ZiapStudio.Updater`: processo separato senza dipendenze WinUI; il publish include
  runtime e dipendenze sotto `Updater/`. Prima dell'esecuzione vengono copiati in
  `%LOCALAPPDATA%/Zenkaiverse/ZIAP Studio/updater-runs/{id}`.
- `StudioUpdateHost`: crea la richiesta, copia il pacchetto, avvia l'helper e attende
  che sia pronto. La finestra principale rimane aperta se la preparazione fallisce.
- `StudioUpdateStartup`: identifica il riavvio richiesto e conferma versione/build
  dopo l'inizializzazione della pagina. L'interfaccia resta disabilitata finché il
  registro non è `Complete`.

La richiesta è in `{cartellaStudio}/.ziap-update/{id}/job.json`. Include processo
padre e ora di avvio, un token casuale, RID, destinazione e manifest firmato.
Non contiene credenziali myZenkai o URL di download. Il processo helper verifica
autonomamente firma, dimensione e hash, estrae prima di dichiararsi pronto e
ricontrolla i file preparati prima della sostituzione.

L'helper non applica nulla senza il segnale `armed` e l'uscita del processo padre.
Un lease per directory impedisce le sostituzioni finché altre istanze rimangono
aperte e impedisce nuovi avvii durante la copia. Un lock della richiesta impedisce
due helper concorrenti. Timeout: preparazione 3 minuti, conferma 10 minuti,
chiusura/altre istanze 60 secondi, avvio della nuova build 2 minuti.

Ogni pacchetto installabile deve includere `ziap-update-capabilities.json` con
`protocolVersion: 1`, l'applicazione e `Updater/ZiapStudio.Updater.exe`.
Il requisito `minimumUpdaterVersion` viene applicato prima della chiusura.
ZIP con percorsi esterni, duplicati Windows, nomi riservati, link o dimensioni
eccessive sono rifiutati. Anche junction e link già presenti nella destinazione
sono rifiutati.

## Backup, errori e recupero

Il registro durevole attraversa `BackingUp → Applying → AwaitingStartup → Complete`.
Prima di modificare un file, tutti gli originali interessati vengono copiati e
sincronizzati su disco in `backup/`. Il piano include anche i nuovi file da
rimuovere in caso di ripristino e i vecchi file applicativi da eliminare.

Un errore nella sostituzione o nell'avvio provoca il ripristino e il riavvio della
versione precedente. La nuova istanza, creata dall'helper e ancora priva di UI
abilitata, viene terminata se non conferma l'avvio; le vecchie istanze non vengono
terminate forzatamente. Il motivo viene mostrato dalla versione ripristinata.

Se il ripristino incontra un file ancora bloccato, tenta comunque gli altri file,
conserva il backup e registra `RecoveryFailed`. Un successivo avvio rileva una
transazione interrotta e avvia l'helper conservato per completare il recupero.
È possibile richiamarlo anche manualmente:

```powershell
& '<LocalAppData>/Zenkaiverse/ZIAP Studio/updater-runs/<id>/ZiapStudio.Updater.exe' `
    --recover '<cartellaStudio>/.ziap-update/<id>/job.json' '<token in job.json>'
```

Il recupero all'avvio richiede che Studio riesca ancora a caricare il proprio
runtime. Dopo un'interruzione di alimentazione che lasci il runtime incompleto,
usare direttamente l'helper esterno conservato: il registro e i backup restano
disponibili. La sostituzione di più file non è un'unica operazione atomica.

Gli avvii successivi eliminano ZIP e file temporanei delle transazioni terminate,
conservando il backup dell'ultimo aggiornamento riuscito e quelli dei recuperi
falliti. La pulizia non segue link e non attraversa la directory assegnata.

## Firme e preparazione delle release

La chiave pubblica `ziap-release-2026-12` è incorporata nell'engine. La chiave privata
RSA 3072 è stata creata localmente in
`%LOCALAPPDATA%/Zenkaiverse/ZIAP Studio/release-signing/ziap-release-2026-12.pem`,
con accesso limitato all'account Windows corrente. Non è nel repository né nei
pacchetti: conservarne un backup protetto per poter firmare le release future.

Il backend `Firebase/functions/src/ziapStudioBuilds.ts` restituisce, insieme al
manifest del catalogo, un campo opzionale `signedManifest`:

```json
{
  "manifestBase64": "byte originali del manifest in Base64",
  "signature": {
    "schemaVersion": 1,
    "algorithm": "RSA-PSS-SHA256",
    "keyId": "ziap-release-2026-12",
    "manifestSha256": "sha256 dei byte originali",
    "signature": "firma Base64"
  }
}
```

Il client verifica i byte originali e la corrispondenza semantica con la release
selezionata. Una chiave ottenuta dal catalogo non viene accettata. Una coppia
manifest/firma incompleta o incoerente viene rifiutata. L'assenza completa della
firma conserva il solo download manuale per compatibilità.

Per preparare una nuova release, aggiornare versione/build e manifest Windows,
quindi eseguire:

```powershell
./scripts/Build-StudioRelease.ps1 -ReleaseNotes 'Novità della release'
```

Lo script esegue il publish completo con updater, genera l'inventario dai file
pubblicati, crea lo ZIP e il manifest firmato. Rifiuta cartelle e ZIP già esistenti.
Gli output sono sotto `artifacts/release-content`, `artifacts` e `artifacts/storage`.
Non carica nulla in produzione. Per altre chiavi usare `SigningKeyPath` e `KeyId`,
includendo prima la chiave pubblica attendibile in `UpdateEngine/Keys`.

Per le pubblicazioni successive caricare pacchetto, manifest archiviato, firma
archiviata e puntatore di canale con la sua firma, nell'ordine descritto in
[StudioUpdates.md](StudioUpdates.md). La funzione del catalogo supporta già le firme.
Le build pubblicate restano immutabili.

## Verifiche

```powershell
dotnet test ./ZiapStudio.sln -p:Platform=x64 -p:WindowsPackageType=None -p:PublishTrimmed=false
./tests/studio-build-manifest.checks.ps1
./tests/studio-updater.integration.ps1
./tests/studio-updater.native.ps1 -ArtifactsDirectory ./artifacts/updater-validated
```

Il test di integrazione compila lo stesso engine e lo stesso programma updater
con una chiave pubblica effimera, in una cartella temporanea. Usa processi reali
per successo, annullamento, errore di avvio e recupero dopo interruzione forzata
del solo helper e della sua istanza di prova. Nessuna chiave di test è inclusa
nei pacchetti di produzione.

Il test nativo usa invece il pacchetto firmato già preparato: esegue un aggiornamento
in una copia isolata dell'applicazione WinUI reale, verifica la conferma `Complete`
e chiude soltanto l'istanza creata per la prova.
