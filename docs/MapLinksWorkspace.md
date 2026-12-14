# Navigatore dei collegamenti fra mappe

**Mappe → Collegamenti mappe** indicizza i dati nativi salvati del progetto MZ.
L'apertura e **Aggiorna** sono operazioni di lettura, utilizzabili anche con
RPG Maker aperto. Le bozze non ancora salvate degli altri editor non fanno parte
dell'indice.

## Esplorazione

- Il navigatore a sinistra mostra mappe, dimensioni e conteggi di ingressi e
  uscite. Include le mappe senza collegamenti, i file mancanti e i file MapNNN
  presenti su disco ma assenti da MapInfos.
- Selezionando una mappa, il diagramma mostra le mappe da cui si arriva e quelle
  raggiunte. I pulsanti portano alla relativa mappa. La vista iniziale riassume
  l'intero progetto.
- L'elenco è filtrabile per evento/destinazione, ingressi/uscite, problemi,
  destinazioni dinamiche e assenza di un ritorno vicino.
- L'ispettore espone evento, pagina, condizioni, Common Event e comando. Le due
  anteprime usano i tile MZ originali, le immagini cifrate e, se compatibili, la
  composizione multi-tileset pubblicata. I punti blu identificano gli eventi;
  il marcatore evidenzia partenza o arrivo. Un arrivo fuori mappa resta segnalato
  come tale, senza normalizzarne le coordinate.
- **Evento in Story & Events** apre l'evento e la pagina sorgente. Un richiamo
  Common Event offre anche il salto al comando effettivo nel Common Event.
  Story ricarica la proiezione nativa prima del salto, includendo i nuovi eventi
  appena creati.

## Interpretazione dei trasferimenti

Il comando nativo 201 distingue destinazioni fisse e coordinate da variabili.
Le seconde conservano i tre ID variabile; non vengono sostituite con ipotesi sullo
stato corrente. Direzione e dissolvenza sono visualizzate e validate per i
trasferimenti fissi. Le coordinate devono appartenere alla destinazione, anche
se la mappa ha lo scorrimento ciclico.

I richiami 117 vengono espansi mantenendo mappa, evento e pagina del chiamante;
ogni occorrenza mantiene un indirizzo distinto. I cicli e le catene oltre 24
Common Event interrompono l'espansione e producono una nota. I Common Event
automatici/paralleli e quelli senza un chiamante noto compaiono anche senza una
mappa sorgente determinata. I richiami a Common Event mancanti sono segnalati.

I blocchi script 355/655 contenenti `reserveTransfer` sono elencati come da
verificare, senza eseguirli. I trasferimenti nascosti nei plugin, nelle route
script o in altre API non vengono dedotti. Le condizioni di pagina sono
riportate; l'indice non decide quali pagine o rami saranno attivi nel gioco.
Le anteprime verificano posizioni e tile, senza simulare movimento, collisioni,
illuminazione o eventi della partita.

Un **possibile ritorno vicino** è un trasferimento fisso valido nella direzione
opposta, con entrambe le estremità entro due caselle dalle estremità originali.
È un candidato da controllare, non la dimostrazione di reciprocità nella storia.
L'assenza di un ritorno non è trattata come errore.

## Assistente del ritorno

**Prepara collegamento di ritorno** è disponibile per i trasferimenti fissi
validi con una sorgente nota. L'assistente permette di scegliere:

1. Posizione del nuovo evento nella mappa di destinazione.
2. Coordinate d'arrivo nella mappa originale.
3. Nome, direzione e attivazione tramite azione o contatto.

Le coordinate si inseriscono oppure si scelgono cliccando sulle anteprime.
Viene suggerita una casella libera per l'evento e una casella adiacente al
trasferimento originale per l'arrivo. **Prepara anteprima** non scrive file:
mostra il riepilogo del nuovo evento e, su richiesta, i dati MZ.

**Crea evento di ritorno** aggiunge in coda un solo evento nativo: invisibile,
attraversabile, sotto il giocatore, senza condizioni, con un trasferimento 201 e
dissolvenza nera. Non copia condizioni o logica di storia del collegamento
originale. L'azione si attiva stando sulla casella; per il contatto si deve
evitare la casella d'ingresso. L'assistente rifiuta coordinate fuori mappa,
caselle evento già occupate e combinazioni che possono riattivare immediatamente
un trasferimento al contatto. La percorribilità della casella va verificata nel
gioco.

La creazione richiede MZ chiuso. Dopo una sua apertura, **Rivalida sorgenti**
verifica i file, quindi si prepara una nuova anteprima. Cambiare un campo
invalida l'anteprima precedente. Le modifiche esterne alle mappe coinvolte,
MapInfos o CommonEvents bloccano la scrittura fino all'aggiornamento dell'indice.

Il servizio usa `ProjectWriteCoordinator`, confronto SHA-256 prima e durante
il commit, validazione JSON e sostituzione atomica. Il serializzatore
`RpgMakerMapEventAppender` conserva gli eventi esistenti, i buchi negli ID,
gli altri dati e i byte originali, compreso l'eventuale BOM UTF-8. Dopo la
creazione l'indice viene ricaricato e seleziona il nuovo ritorno.

## Verifica

- `MapLinksTests`: tipi di trasferimento, contesto e cicli Common Event, ritorni
  candidati, mappe fuori catalogo, eventi MZ, preservazione dei byte, conflitti,
  coordinate, caselle occupate e coesistenza con MZ.
- Test del navigatore Story e dei view model: registrazione sotto Mappe, URI
  per evento e Common Event, ricaricamento e selezione del comando.
- `tests/map-links.smoke.mjs <progetto-isolato>`: pagina reale e servizio C#,
  filtri, anteprime native, assistente, Unicode, controlli delle sorgenti e
  creazione limitata alla sola mappa di destinazione. Usare una nuova copia
  sotto `.codex-temp`, preparata con `tests/collision-e2e.setup.cjs`.

Scansione Fusion del 14 dicembre 2026: 90 mappe, 148 occorrenze indicizzate
(135 fisse, 12 da variabili e una script). Rilevati l'arrivo fuori mappa di
Map069 EV041 verso Map018 `(147, 15)` su una mappa `39 × 76`, e due richiami
Common Event mancanti in Map072 EV003 (#652 e #650). La scansione non li modifica.
