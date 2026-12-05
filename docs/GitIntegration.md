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
- Regole di sicurezza del sync: il token va solo a `https://github.com/...`; pull solo
  fast-forward (divergenza = errore, niente merge automatici); push rifiutato se il
  remote ha commit che non hai; il commit usa l'identità myZenkai.
- Non testato automaticamente: fetch/pull/push reali (richiedono GitHub e il broker).
- Fatto (app): broker e servizi registrati in `App.xaml.cs` (URL sovrascrivibile con
  `ZIAP_GIT_ACCESS_URL`); `GitPanelDialog` apribile da «Git del progetto» nel menu account
  (solo con login e progetto aperto); logica in `GitPanelModel` (testata). Il pull è
  bloccato se RPG Maker è aperto; al logout i token Git in memoria vengono azzerati.
- Primo download: nello stato vuoto (nessun progetto aperto) il pulsante «Scarica da Git»
  (attivo solo con login) clona il repository predefinito (`ZIAP_GIT_DEFAULT_REPOSITORY`,
  default `DennisAlfonso/fusion-hexella-dive`) in una nuova sottocartella scelta dall'utente
  e apre il progetto. Rifiuta destinazioni già popolate; non salva il token nel clone.
  LFS: NON usarlo. Verificato il 5 dic 2026: `fusion-hexella-dive` non usa LFS, il file più
  grande è 37 MB (limite GitHub 100 MB), pack ~1,2 GiB. libgit2 non scarica i file LFS:
  attivarlo romperebbe il primo download dell'app (resterebbero solo i puntatori).
- Flusso a due persone (revisione 5 dic 2026): lavoro direttamente su `main`, senza branch.
  Pulsante «Sincronizza» = scarica le novità delle altre persone + invia i propri commit. Se due persone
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
- Da fare: verifica visiva del pannello con un login reale, creazione di branch dall'app,
  `.gitignore`/LFS per il progetto RPG Maker, strategia conflitti sui JSON.
