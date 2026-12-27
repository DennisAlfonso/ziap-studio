# Prova da qui

Il pulsante **Prova da qui** è condiviso da Disegno, Illuminazione e Collisioni.
Apre la stessa finestra e usa il runtime NW.js configurato nel playtest Arena di
Studio, oppure un'installazione di RPG Maker MZ rilevata automaticamente.

1. Aprire la mappa nell'editor e premere **Prova da qui**.
2. Scegliere X/Y, espresse in caselle a partire da zero, oppure premere
   **Scegli sulla mappa** e cliccare una casella. Esc annulla la scelta e riapre
   la finestra, senza disegnare o cambiare la cronologia.
3. Scegliere personaggio e direzione. La squadra contiene il solo attore scelto,
   con livello, abilità ed equipaggiamento iniziali del database MZ.
4. Aggiungere switch ON/OFF e variabili numeriche, oppure richiamare un preset.
   **Salva preset** aggiorna quello selezionato; **Nuovo / azzera** prepara un
   preset distinto. L'eliminazione richiede un secondo clic di conferma.
5. **Avvia prova** entra direttamente nella mappa con tutti i plugin del gioco.

I preset persistono in `.ziap/map-playtest.json` e sono condivisi fra i tre
editor. Le scritture passano dal coordinatore del progetto, con confronto SHA-256
e sostituzione atomica: una finestra con dati vecchi deve ricaricare i preset
prima di modificarli. L'ultima configurazione avviata resta disponibile nei tre
editor durante la sessione di Studio; la posizione viene riproposta sulla stessa
mappa. I preset contengono esclusivamente switch e variabili.

I valori elencati vengono applicati prima della selezione delle pagine evento.
OFF, zero e numeri interi negativi sono valori espliciti. Le variabili numeriche
seguono i valori interi del comando nativo MZ, evitando arrotondamenti impliciti.
Gli ID non validi,
gli attori rimossi e le coordinate fuori dalla mappa bloccano l'avvio con un
messaggio nella finestra. I valori non elencati partono dallo stato di una nuova
partita; gli eventi reali possono successivamente modificarli.

## Bozze e runtime

La prova include le modifiche in memoria dell'editor che la avvia. Gli altri
editor contribuiscono con i dati già pubblicati nel gioco:

- Disegno invia la composizione corrente, compresi tile provenienti da più
  tileset, senza richiedere salvataggio o pubblicazione. Il renderer distribuito
  con Studio viene installato soltanto nel processo di prova quando necessario.
- Illuminazione invia la mappa modificata e conserva lo scenario luci corrente.
  Switch e variabili scelti nella finestra hanno la precedenza sullo scenario.
  F7 continua a esportare PNG, maschera e stato importabile in Illuminazione.
- Collisioni compila la bozza, comprese forme, varianti e profili attore, in un
  database temporaneo. Il bridge Fusion Collisioni deve essere già attivo nel
  progetto. Le sorgenti cambiate richiedono la rivalidazione della bozza.

In Fusion il bootstrap attivo `ZDP_ZiapArenaPlaytest.js` supporta il protocollo
`ZIAP_MAP_PLAYTEST_V1`. Senza una sessione esplicita il nuovo percorso è inattivo.
Il confronto luci statico e i playtest Arena mantengono il proprio comportamento.

Le copie di mappa, database e sessione sono sotto
`%LOCALAPPDATA%/Zenkaiverse/ZIAP Studio/map-playtest/<sessionId>/`.
La sessione può essere avviata entro 15 minuti. Il punto iniziale del progetto,
i file nativi MZ e i dati pubblicati restano invariati. Salvataggi manuali,
autosave e scritture di StorageManager sono disabilitati nel processo temporaneo.

## Risonanza Psichica

La sessione può portare `mapPreview.psychic`: `grant` concede l'Accordatore Psichico (spunta in «Prova da qui»),
`open` con `puzzle` e `title` apre subito la scena con la bozza («Prova rompicapo» dell'editor). Il protocollo resta
`ZIAP_MAP_PLAYTEST_V1`; il contratto è in [PsychicResonanceAuthoringContract.md](PsychicResonanceAuthoringContract.md).

## Verifica

`MapPlaytestTests` copre persistenza e conflitti dei preset, OFF/zero, input non
validi e isolamento dei file. Il test del view model verifica la creazione della
scena da una bozza non pubblicata. Gli smoke test dei tre editor verificano la
finestra comune e la scelta delle coordinate; quello Disegno usa il servizio C#
reale per CRUD dei preset e preparazione della sessione.

`tests/map-playtest.runtime.mjs <progetto-isolato> <session.json> <nw.exe>
[drawing|lighting|collisions]` verifica il gioco completo in una finestra nascosta,
inclusi composizione, personaggio, preset, F7 e collisioni condizionate. Usare
esclusivamente copie di test sotto `.codex-temp`.
