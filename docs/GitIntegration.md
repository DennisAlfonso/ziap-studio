# Integrazione Git (GitHub + broker token myZenkai)

## Principio
Git non autentica: lo fa GitHub. Il controllo dei permessi deve stare sul server,
non nel client. ZIAP Studio non conosce mai credenziali GitHub permanenti.

## Flusso
1. Il dev accede con myZenkai (`ZiapAuthenticationService`).
2. Per fetch/push, `HttpGitAccessBroker` chiede un token al backend myZenkai.
3. Il backend verifica ruolo/certificazione e emette un installation token di una
   GitHub App, limitato al repository e al livello (`read`/`write`), scadenza ~1 h.
4. Il token resta solo in memoria (cache, `Clear()` al logout). Mai in `.git/config`.

## Contratto del broker (da implementare lato backend)
`POST https://<endpoint>` — `Authorization: Bearer <ID token myZenkai>`

Richiesta: `{ "repository": "owner/nome", "access": "read" | "write" }`
Risposta 200: `{ "token": "...", "expiresAt": "2026-12-04T12:00:00Z" }`
401/403: dev non certificato o senza permesso → l'app mostra "permessi Git mancanti".

Il backend deve: rifiutare repository non in allowlist, assegnare `write` solo ai
ruoli abilitati, scrivere un audit log (uid, repo, livello, ora).

## Backend (repo `Firebase`, `functions/src/ziapStudioGitAccess.ts`)
Cloud Function `ziapStudioGitAccess` (europe-west1), **scritta ma NON deployata**.
- Verifica l'ID token, richiede membro ZIAP e un grant esplicito per uid nel documento
  Firestore `ziap_git_repositories/{owner__nome}`: `{enabled: true, readUids: [], writeUids: []}`.
  Repository sconosciuto e uid senza grant danno lo stesso 403.
- Emette un installation token GitHub limitato a quel solo repository
  (`contents` read/write + `metadata` read). Audit in `ziap_git_audit` (mai il token).
- Secret richiesti: `ZIAP_GIT_GITHUB_APP_ID`, `ZIAP_GIT_GITHUB_APP_PRIVATE_KEY`.
- Test: `functions/__tests__/ziapStudioGitAccess.test.js`.

## Lato GitHub (obbligatorio per la sicurezza reale)
- Repository privato in organizzazione; nessun accesso diretto ai singoli dev.
- GitHub App con permessi minimi (Contents: read/write, Metadata: read).
- Branch protection su `main`: PR obbligatoria, push diretto vietato, review richiesta.

## Stato implementazione
- Fatto: modelli (`ZiapStudio.Core/Git`), stato/cronologia in sola lettura
  (`LibGit2GitRepositoryService`), client broker (`HttpGitAccessBroker`),
  commit/fetch/pull/push (`LibGit2GitSyncService`), test.
- Regole di sicurezza: il token va solo a `https://github.com/...`; il comando
  `Scarica (pull)` esegue fetch e solo fast-forward (divergenza = stop, nessun merge);
  `Unisci (merge)` integra esplicitamente il remoto già scaricato, senza rete o push.
  Il push è rifiutato se il remote ha commit che non hai; il commit usa l'identità myZenkai.
- Non testato automaticamente: fetch/pull/push reali (richiedono GitHub e il broker).
- Fatto (app): broker e servizi registrati in `App.xaml.cs` (URL sovrascrivibile con
  `ZIAP_GIT_ACCESS_URL`); scheda «Git» (`GitDocumentView`) aperta dalla sidebar, visibile solo
  quando `origin` del progetto è il repository predefinito; logica in `GitPanelModel` (testata).
  Pull e «Annulla modifiche» sono bloccati se RPG Maker è aperto; al logout i token Git in memoria
  vengono azzerati.
- Scheda Git: messaggio e `Commit` (menu: Amend, Commit & Push, Commit & Sync), file preparati e
  modificati con stage/unstage, apri, annulla e menu del tasto destro (differenze, versione HEAD,
  `.gitignore`, Esplora file, albero del progetto), poi grafo di branch corrente e remoto. Senza
  file preparati il commit include tutto, dopo conferma. I file nuovi scartati vanno nel Cestino.
  Amend e annullamento valgono solo per commit non ancora inviati.
- Primo download: nello stato vuoto (nessun progetto aperto) il pulsante «Scarica da Git»
  (attivo solo con login) clona il repository predefinito (`ZIAP_GIT_DEFAULT_REPOSITORY`,
  default `DennisAlfonso/fusion-hexella-dive`) in una nuova sottocartella scelta dall'utente
  e apre il progetto. Rifiuta destinazioni già popolate; non salva il token nel clone.
  LFS: NON usarlo. Verificato il 5 dic 2026: `fusion-hexella-dive` non usa LFS, il file più
  grande è 37 MB (limite GitHub 100 MB), pack ~1,2 GiB. libgit2 non scarica i file LFS:
  attivarlo romperebbe il primo download dell'app (resterebbero solo i puntatori).
- Flusso a due persone: lavoro direttamente su `main`, senza branch.
  Fetch, pull e push sono nella barra del grafo, che mostra anche i commit remoti in arrivo
  dell'ultimo fetch. `Unisci (merge)` compare come avviso quando le cronologie divergono;
  `Unisci`, `Sincronizza` (pull con eventuale merge e push), «Annulla ultimo commit» e «Usa la
  versione del server» stanno nel menu `…`. Se due persone
  hanno toccato file diversi (o righe diverse dello stesso file) l'unione è automatica; se
  hanno toccato le stesse righe non cambia nulla e l'app nomina i file. L'unione richiede
  nessuna modifica non committata (altrimenti: «crea prima un commit»). Operazioni di rete
  e disco su thread di lavoro; un solo tentativo di credenziali (niente loop su token rifiutato).
- Avanzamento del primo download: barra con percentuale, MB scaricati e peso totale stimato
  (libgit2 non conosce il peso in anticipo: stima dagli oggetti, mostrata solo dopo il 5%),
  velocità su finestra mobile di 4 s, tempo rimasto, poi fase «Estrazione dei file». Annulla
  disponibile durante il download (rimuove la cartella parziale), non durante l'estrazione.
- File riscritti dall'editor di RPG Maker (6 dic 2026): `data/System.json` cambia a ogni salvataggio
  per `versionId` e `editMapId`, `data/MapInfos.json` per `scrollX`, `scrollY`, `expanded` (in 40
  commit su 40). Sono dati veri (non vanno esclusi da Git) con rumore dell'editor: in caso di unione
  `GitJsonMerger` ignora il rumore e unisce il resto a tre vie; conflitti veri (stesso campo cambiato
  in due modi) o formato inatteso fermano l'unione come per ogni altro file.
- Nessuna perdita di file nella sincronizzazione (6 dic 2026): mai force-push; pull solo con disco
  pulito o file diversi; un file non tracciato con lo stesso nome di uno in arrivo ferma l'unione
  (prima veniva sovrascritto: corretto, con test).
- Collaudo completo (6 dic 2026): 772 test nella suite Services, di cui ~330 sul Git. Repository veri locali
  (un "GitHub" bare + cloni A e B), nessun mock del codice sotto test; solo la regola sull'host è sostituibile
  nei test (`GitRemoteResolver`), in produzione resta github.com. Copertura: clone (progresso, annulla, cartelle
  esistenti/piene, errori), fetch, pull (fast-forward, unioni pulite, tutti i conflitti, file non tracciati,
  HEAD staccato, storia riscritta, index.lock, file bloccati), push, commit, stato, cronologia, broker (risposte
  malformate, rete, scadenze, cache, parallelo), pannello end-to-end, fine riga, Unicode, indirizzi dei remote.
  `GitMergeDifferentialTests`: unioni casuali confrontate col `git` ufficiale (stessi alberi, stessi conflitti);
  40 semi di serie, `ZIAP_FUZZ_SEEDS=250` per la passata lunga (250/250 identici).
- Limiti noti: nessuna risoluzione dei conflitti nell'app; nomi di file che differiscono solo per maiuscole non
  gestiti su Windows; il ramo remoto cancellato non viene segnalato; push forzato di terzi: l'app si ferma.
- Da fare: verifica visiva del pannello con un login reale, creazione di branch dall'app,
  `.gitignore`/LFS per il progetto RPG Maker, strategia conflitti sui JSON.

## File in attesa e annullamento (0.3.1, build 4)

- Una sola riga per percorso, anche con modifiche sia in staging sia sul disco;
  l'etichetta distingue le due condizioni. La spunta include **tutto il contenuto
  attuale** del file nel commit, non soltanto la versione già in staging.
- Le spunte sono conservate durante aggiornamento, fetch e operazioni successive
  nello stesso pannello. Sono disponibili selezione e deselezione di tutti i file,
  con contatore dei file inclusi. I conflitti non sono selezionabili.
- Un commit parziale conserva lo staging dei file esclusi, inclusi nuovi file e
  cancellazioni. Una selezione vuota viene rifiutata prima di modificare l'indice;
  un commit fallito ripristina lo staging precedente.
- `Annulla ultimo commit locale` mostra SHA e messaggio e richiede conferma nel
  pannello. Il servizio ricontrolla HEAD, operazioni Git in corso, index.lock e
  tutti i branch di origin, anche con refspec di fetch limitati a un solo branch.
- L'annullamento è un soft reset al genitore: conserva esattamente indice e file,
  comprese ulteriori modifiche non committate e file non tracciati. Recupera il
  messaggio originale se non c'è già una bozza nel campo del commit.
- Un commit già pubblicato (anche su un altro branch di origin), un merge, il primo
  commit, HEAD detached o un remoto non verificabile vengono rifiutati. Per i
  commit pubblicati occorre creare un revert con uno strumento Git esterno.
- Il pull, il merge e la sincronizzazione restano bloccati con RPG Maker aperto.
  Un errore dopo il fetch aggiorna comunque contatori ed elenchi senza perdere le spunte.
- Il merge dei JSON RPG Maker conserva anche CRLF e newline finale eventualmente
  introdotti da Git o altri editor, continuando a rifiutare formati incompatibili.

Verifica mirata: `GitWorkflowControlTests` usa un repository bare e due cloni reali
per pull senza merge, merge senza fetch/push, conflitti, staging parziale e protezioni
dell'annullamento. Non richiede GitHub, token di produzione o modifiche ai progetti reali.

## Recupero con commit locali scartabili (0.3.2, build 5)

Un progetto con commit locali e remoti sullo stesso file può fermarsi anche con
zero file in attesa: il conflitto riguarda i commit già creati. Se il lavoro locale
può essere scartato, non serve risolvere quel conflitto tramite un merge.

Nel pannello Git, sotto i commit in arrivo, aprire **I miei commit non servono:
usa la versione remota** e scegliere **Prepara allineamento al remoto…**. Dopo il
fetch l'app mostra i commit locali da scartare (SHA, messaggio e autore), i conteggi
e il commit remoto di destinazione. La conferma esplicita:

1. Verifica di nuovo il remoto e i branch della fotografia confermata.
2. Salva l'intera storia locale in un branch `codex/backup-before-remote-*`.
3. Esegue un reset locale al branch remoto tracciato, conservando il branch attivo.
4. Mostra il nome del branch di sicurezza. Non effettua alcun push.

L'app si ferma prima del reset se RPG Maker è aperto, ci sono file pendenti
(compresi i non tracciati), un index.lock, operazioni Git in corso, HEAD detached,
file ignorati che sarebbero sovrascritti, file bloccati o in sola lettura. Se HEAD,
branch o remoto cambiano dopo l'anteprima, richiede una nuova conferma. Un branch
remoto cancellato non può essere usato tramite riferimenti locali obsoleti.

Questa azione sostituisce **tutti** i commit locali del branch corrente. Il backup
permette il recupero con uno strumento Git, ma non viene inviato automaticamente
al server. È distinta da `Annulla ultimo commit locale`, che conserva sul disco
le modifiche del commit annullato e quindi non risolve da sola questa divergenza.

`GitRemoteResetTests` riproduce il caso di un commit locale, quattro remoti e un
conflitto su `data/Tilesets.json`, verificando l'allineamento e il recupero del
contenuto locale dal branch di sicurezza.
