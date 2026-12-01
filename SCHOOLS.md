# ArtUro — guida per il laboratorio e per i docenti

Questa versione è una **beta di collaudo tecnico**. La revisione dei connettori
Meisterdrucke e Invaluable e la revisione editoriale integrale della Biblioteca
sono ancora in sospeso. La licenza dei testi originali è CC BY-SA 4.0; citazioni,
immagini e materiali di terzi conservano diritti distinti.

## Preparare un PC Windows

1. Usare il pacchetto proveniente dai canali indicati nel repository ufficiale.
   Confrontare il suo SHA-256 con `SHA256SUMS.txt` del distributore e verificare
   versione e revisione in `release-manifest.json`. Il checksum controlla
   l'integrità rispetto a quel riferimento; non sostituisce la verifica della
   provenienza del riferimento stesso.
2. Estrarre tutto lo ZIP in una cartella accessibile all'utente e avviare
   `ArtUro.exe`. Il pacchetto autonomo comprende il runtime: sul PC destinatario
   non occorre installare l'SDK .NET.
3. Verificare con il referente informatico che le politiche del laboratorio
   consentano l'esecuzione dalla cartella scelta. Il pacchetto può essere
   prodotto senza certificato di firma: lo stato effettivo è nel manifesto.
   La distribuzione ordinaria con firma attendibile richiede un certificato
   del manutentore o del distributore, non una firma di prova.
4. Provare l'avvio con un account senza privilegi amministrativi, una cartella
   download scrivibile e la rete effettiva dell'istituto. Per la prima prova
   usare dati sintetici e una cartella dedicata.

I dati personali sono conservati nel profilo del sistema operativo, separati
dalla cartella del programma. Su Windows il percorso è
`%LOCALAPPDATA%\AtelierIndex`. Gli archivi delle immagini possono essere
altrove, secondo la destinazione scelta.

## Prima lezione

Aprire una monografia nella Biblioteca, scegliere un artista e avviare una
ricerca. Consultare provenienza e licenza della singola immagine; salvare
un'opera in una cartella di prova, aggiungere un tag e scrivere una nota.
Verificare la nota nel Blocco Note e provare la ricerca nella raccolta locale.

La Biblioteca installata, le note e le immagini disponibili localmente
possono essere consultate senza rete. Nuove ricerche, anteprime non già
disponibili e collegamenti alle fonti richiedono invece l'accesso a Internet.
Confrontare le informazioni dei saggi con le fonti citate prima di adottarle
nel proprio percorso didattico.

Per un primo percorso si possono confrontare due opere sullo stesso tema,
annotarne differenze e provenienza e discutere le licenze delle immagini.
Il docente può adattare i testi originali secondo CC BY-SA 4.0, conservando
attribuzioni, avvisi e distinzione dai materiali di terzi.

## Account, contatti e rete

ArtUro non richiede un account proprio e non gestisce profili separati degli
studenti. Chi condivide l'account Windows condivide anche il profilo ArtUro.
Usare account del sistema distinti o una configurazione di laboratorio gestita
dal referente. Un'istanza alla volta può usare lo stesso profilo.

Configurare come contatto delle API un indirizzo istituzionale del docente
o dell'istituto. Alcune fonti richiedono chiavi API: devono essere ottenute
e usate secondo le condizioni del fornitore. Il programma non richiede che
gli studenti forniscano un proprio indirizzo personale.

Le ricerche e i download contattano i domini delle fonti scelte e talvolta
i loro CDN. Il referente può osservare le richieste della configurazione
effettiva per applicare le regole di rete dell'istituto; un elenco statico di
soli domini dei musei non copre necessariamente tutte le immagini.
Evitare di disattivare controlli TLS o di inserire chiavi nei pacchetti distribuiti.
L'informativa completa è in `Legal/PRIVACY.md` e nelle preferenze dell'app.

## Backup e passaggio a un altro PC

1. Nelle preferenze espandere **Backup e ripristino**, scegliere **Esporta
   backup ZIP** e attendere la conferma con il numero di immagini incluse e
   non disponibili. La coda viene temporaneamente sospesa durante l'esportazione.
2. Conservare il file in una destinazione adeguata: contiene note e metadati
   personali e non è cifrato. Le chiavi API e il contatto configurato restano
   esclusi; i percorsi originali possono comunque contenere nomi dell'account.
3. Sul PC destinatario aprire ArtUro, confermare l'avviso di sostituzione,
   selezionare il backup e attendere la verifica. Chiudere e riaprire ArtUro
   per applicare il ripristino prima di iniziare altro lavoro.
4. Controllare note, tag e immagini e configurare le credenziali necessarie
   sul dispositivo destinatario. La coda riparte vuota e in pausa.

Il ripristino crea nuove copie delle immagini sotto `Restored` nella cartella
dati e aggiorna i riferimenti. Le immagini originali non vengono eliminate.
Una copia coerente dei dati precedenti viene conservata sotto `Recovery`.
Per recuperare manualmente quel profilo, chiudere tutte le istanze e chiedere
al referente di conservare il profilo corrente prima di ripristinare i file
della cartella di recupero. Non copiare un database SQLite aperto da solo
ignorando i file WAL: usare l'esportazione dell'app o una copia a programma chiuso.

Il formato copre le immagini registrate nel catalogo, non cartelle non
indicizzate, la cache o una Biblioteca personalizzata esterna. Conservare
questi materiali separatamente quando necessario. I permessi delle cartelle
esterne non sono trasferibili fra dispositivi.

## Aggiornare e rimuovere

Prima di aggiornare esportare un backup e chiudere il programma. Estrarre
la nuova versione in una cartella distinta e provarla con lo stesso account.
Conservare temporaneamente il pacchetto precedente e il backup. Un catalogo
di una versione più recente non viene aperto silenziosamente da una versione
che non ne supporta lo schema.

Rimuovere la cartella del programma non elimina i dati del profilo o le immagini.
Per la cancellazione dei dati seguire `Legal/PRIVACY.md`, includendo eventuali
backup esportati e copie di recupero.

## Raccogliere riscontri

Per il pilota seguire [le istruzioni](https://github.com/ilankilank/ArtUro/blob/main/docs/PILOT_GUIDE.md)
e usare [la scheda di verifica](https://github.com/ilankilank/ArtUro/blob/main/docs/PILOT_CHECKLIST.md)
con due o tre docenti. Segnalare versione, sistema e passaggi riproducibili
con dati di prova; non inviare archivi di studenti nelle issue pubbliche.
Nel pacchetto Windows i due documenti sono disponibili anche offline nella
cartella `Pilot`. Le prove non ancora svolte restano indicate come NON ESEGUITO.
La compilazione e i test automatici non sostituiscono le prove con rete,
dispositivi, lettori di schermo e politiche del laboratorio reale.
