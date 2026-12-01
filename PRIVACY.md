# Privacy e dati locali di ArtUro

Versione del documento: 20 ottobre 2026. Riferimento: ArtUro 2.8 beta.

## Dove sono i dati

ArtUro gestisce raccolta, note, tag, preferenze, temi e cronologia della coda
sul dispositivo. Non richiede un account ArtUro e non invia automaticamente
questi archivi a un server del progetto. Non offre sincronizzazione cloud
di un account ArtUro. La cartella download può essere una destinazione
scelta dall'utente, anche esterna o gestita da un altro servizio.

Sul desktop i dati del profilo sono nella cartella `AtelierIndex` all'interno
della directory dati locali dell'utente. Su Windows è
`%LOCALAPPDATA%\AtelierIndex`; sulle altre piattaforme il percorso dipende
dal sistema. La funzione **Apri cartella dei dati locali**, nelle preferenze
di backup, mostra la destinazione effettiva quando il sistema lo consente.

Il catalogo SQLite contiene percorsi dei file, metadati, note, tag e legami
fra opere e appunti. Le immagini originali restano nella cartella scelta;
la cache delle anteprime e i metadati delle ricerche sono dati distinti.

## Quando usi la rete

Una ricerca contatta i fornitori selezionati, ai quali diventano visibili
l'indirizzo IP e i dati necessari alla richiesta: autore, titolo, filtri,
identificativi e richieste di immagini o metadati. Alcune funzioni interrogano
Wikidata o traduzioni dei titoli per risolvere l'identità dell'artista e
ampliare la ricerca. Le condizioni e le politiche dei singoli fornitori si
applicano ai loro servizi.

L'email di contatto configurata può essere inserita nello User-Agent delle
richieste del client. Le chiavi API vengono inviate ai relativi fornitori
per l'autenticazione. Usare un contatto istituzionale del docente o della
scuola evita di richiedere un indirizzo personale agli studenti.

Aprire la pagina di una fonte o un collegamento avvia il browser o il
gestore del sistema: da quel momento si applicano anche le sue impostazioni
e le condizioni del sito visitato. Consultazione e download non comportano
una concessione automatica dei diritti sulle immagini.

## Credenziali e dispositivi condivisi

Le impostazioni proteggono le chiavi API con DPAPI su Windows. Sulle altre
piattaforme viene usata cifratura AES-GCM con una chiave locale del profilo;
sui sistemi Unix il nuovo file della chiave viene creato con accesso riservato
all'utente. Gli errori di creazione o lettura della chiave vengono segnalati:
una chiave danneggiata non viene sostituita silenziosamente.

Questa protezione non separa persone che condividono lo stesso account del
sistema operativo. Chi accede a quel profilo può accedere ai dati locali;
ArtUro non implementa profili o autorizzazioni separati per singolo studente.
Nei laboratori usare account distinti del sistema o un profilo di laboratorio
gestito dal referente informatico. Non distribuire cartelle dati personali
o configurazioni contenenti chiavi API insieme al programma.

## Backup e ripristino

Il backup esportato è un file ZIP **non cifrato**. Comprende il catalogo,
note e tag, le preferenze previste dal formato e le immagini registrate
disponibili. Le chiavi API, l'email di contatto, i permessi persistenti delle
cartelle esterne e i download in corso sono esclusi dall'esportazione.
Un'immagine non disponibile viene segnalata come non inclusa.

Il ripristino viene verificato e programmato per il successivo avvio.
Le immagini incluse sono collocate in una nuova cartella del profilo e i
riferimenti del catalogo vengono aggiornati. Le immagini originali restano
al loro posto. Le credenziali già presenti sul dispositivo destinatario
restano locali. La coda riparte vuota e in pausa; le cartelle esterne possono
richiedere una nuova scelta da parte dell'utente.

Prima della sostituzione il programma conserva i dati precedenti nella
sottocartella `Recovery` del profilo. Questa copia contiene informazioni
personali e può comprendere le impostazioni cifrate: proteggerla come il
resto della raccolta. Il backup non è una verifica dei diritti di distribuzione
delle immagini che contiene.

## Diagnostica e cancellazione

Il riepilogo delle ricerche viene conservato localmente nella sottocartella
`diagnostics`. L'esportazione della diagnostica è un'azione esplicita e non
invia automaticamente il file ai manutentori. I parametri riconoscibili
come credenziali vengono oscurati; query, messaggi di errore e altri dettagli
possono comunque contenere dati personali. Leggere il file prima di condividerlo.

Per eliminare le credenziali, svuotare i relativi campi e salvare le impostazioni.
Per le anteprime temporanee usare **Svuota cache**. Il Cestino della Raccolta
e l'eliminazione definitiva agiscono secondo le indicazioni dell'interfaccia.

Per rimuovere l'intero profilo, chiudere tutte le istanze, salvare gli eventuali
backup necessari e rimuovere la cartella dati `AtelierIndex` dell'account.
Considerare anche `Recovery`, i backup esportati e le immagini nelle cartelle
esterne: rimuovere il profilo non elimina automaticamente questi ultimi file.
La cancellazione su disco non costituisce una promessa di cancellazione forense
o di rimozione dalle copie gestite dal sistema e da servizi di terzi.

## Uso nelle scuole e contatti

La scuola e il referente informatico valutano destinazioni di salvataggio,
account condivisi, fornitori abilitati e regole d'uso nel proprio contesto.
Questo documento descrive il programma; non certifica la conformità di ogni
configurazione scolastica né sostituisce le informative dei fornitori.

Per problemi del programma usare il repository
https://github.com/ilankilank/ArtUro. Non inserire dati di studenti, password,
chiavi API o backup personali nelle segnalazioni pubbliche. Per vulnerabilità
seguire SECURITY.md.
