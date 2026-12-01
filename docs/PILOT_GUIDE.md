# ArtUro — istruzioni per il pilota Windows

Questa è una beta di collaudo tecnico destinata a una prova con due o tre
docenti e il referente informatico. La revisione di Meisterdrucke e Invaluable
e quella editoriale della Biblioteca restano aperte. Il pilota verifica il
funzionamento e la comprensibilità dell'applicazione; non attesta la correttezza
di tutti i saggi o le condizioni di tutte le fonti.

## Preparazione

Prevedere circa 45–60 minuti. Servono:

- Il pacchetto ZIP Windows completo, il relativo archivio dei sorgenti e
  `SHA256SUMS.txt`, ottenuti dal manutentore attraverso un canale concordato.
- Un PC A con account ordinario dedicato alla prova, senza dati personali
  preesistenti in ArtUro. Preferire un PC senza SDK .NET installato.
- Un secondo PC B, oppure un secondo account Windows dedicato, per il ripristino.
  Un secondo account prova l'isolamento dei dati; non sostituisce il collaudo
  su un altro dispositivo.
- Accesso alla rete effettiva dell'istituto e una cartella di lavoro scrivibile
  in cui conservare immagini, backup e la scheda compilata.

Il referente verifica che le politiche del laboratorio consentano di eseguire
il pacchetto. Il manifesto dichiara lo stato effettivo della firma Windows.
Se l'esecuzione è bloccata, registrare l'esito e coinvolgere il referente.

Confrontare lo SHA-256 dello ZIP con la riga corrispondente in `SHA256SUMS.txt`.
Il confronto si può fare da PowerShell con:

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath "C:\percorso\ArtUro-pacchetto.zip"
```

Sostituire il percorso con quello dello ZIP ricevuto. Estrarre **tutta** la
cartella in una destinazione locale consentita. Aprire `release-manifest.json`
e riportare versione e `sourceCommit` nella [scheda](PILOT_CHECKLIST.md).
Conservare l'archivio originale e i sorgenti corrispondenti.

## 1. Avvio e prima attività sul PC A

1. Avviare `ArtUro.exe` dalla cartella estratta, con l'account ordinario.
   Controllare che versione nel titolo, badge, barra inferiore e finestra
   Informazioni coincidano con quella del manifesto.
2. Scegliere una cartella download dedicata alla prova. Se occorre un contatto
   per le API, usare quello istituzionale concordato con il docente.
3. Per questa esercitazione selezionare Wikimedia Commons e Met come fonti.
   Cercare un artista, per esempio Claude Monet, e aprire la scheda di un'opera.
   Prima del download leggere provenienza e licenza indicate per quell'immagine.
4. Salvare una sola immagine consentita, aggiungere il tag `pilota-arturo`
   e una nota sintetica: `Prova di conservazione della nota dopo il riavvio`.
5. Chiudere e riaprire il programma. Verificare immagine, tag e nota.

Non occorrono nomi, email personali o elaborati degli studenti. Se una fonte
non risponde, annotare quale e il messaggio osservato; non usare uno dei due
connettori in revisione per completare la prova.

## 2. Rete e lettura

1. Aprire un saggio della Biblioteca, poi interrompere temporaneamente la
   connessione sul solo PC di prova con l'accordo del referente.
2. Verificare che il saggio, la nota e l'immagine già salvata restino consultabili.
3. Provare una nuova ricerca senza rete: osservare l'errore e la possibilità
   di tornare all'attività locale. Ricollegare la rete e riprovare.
4. Se possibile provare l'annullamento di un download e una nuova richiesta.
   Se l'interruzione o la ripresa non sono state osservate, segnare la voce
   come non eseguita, senza dedurne il successo dal solo riavvio della rete.

## 3. Backup e ripristino sul PC B

1. Sul PC A aprire le preferenze di backup ed esportare il backup ZIP.
   Leggere il riepilogo delle immagini incluse e di quelle non disponibili.
2. Trasferire il backup al PC B, dove ArtUro deve usare un profilo dedicato
   e vuoto. Non ripristinare sopra un archivio di lavoro reale.
3. Aprire la stessa beta, importare il backup, confermare la sostituzione
   e chiudere e riaprire ArtUro per applicarla.
4. Ritrovare immagine, tag e nota; verificare l'apertura dell'immagine anche
   senza accedere alla cartella originale del PC A.
5. Controllare che le credenziali del PC A non siano state trasferite e che
   la coda sia in pausa. Riconfigurare eventuali credenziali solo sul PC B.

Se il PC B o il secondo account non sono disponibili, segnare le relative
prove come non eseguite. Il self-test automatico non equivale a questo passaggio.

## 4. Accessibilità e aggiornamento

Provare l'attività con la tastiera, verificando focus visibile e ordine dei
controlli. Controllare leggibilità con l'ingrandimento e il ridimensionamento
effettivamente usati in laboratorio. Se disponibile una tecnologia assistiva,
provarla e annotarne nome e versione; altrimenti segnare la prova come non eseguita.

Se si sta aggiornando una precedente beta di prova, esportarne prima un backup,
chiuderla ed estrarre la nuova versione in una cartella distinta. Verificare
che i dati sintetici restino disponibili dopo l'aggiornamento. Usare un profilo
di prova anche in questo caso; conservare pacchetto precedente e backup.

## Restituire gli esiti

Compilare `PILOT_CHECKLIST.md` con **PASS**, **FAIL** o **NON ESEGUITO** e una
breve osservazione. Per ogni errore riportare versione, revisione, sistema,
passi per riprodurlo, risultato atteso e osservato. Controllare schermate e
diagnostica prima di condividerle; non allegare archivi personali o chiavi API.
Concordare con il manutentore il canale per i riscontri.

Avvio, conservazione di note/tag/immagini e ripristino richiedono esito PASS
prima di proporre l'adozione nel laboratorio. Perdita di dati, errori ripetibili
o ostacoli di accessibilità all'attività prevista richiedono una correzione
e una nuova prova. Le righe NON ESEGUITO restano verifiche aperte.

Dopo aver restituito gli esiti, eliminare i dati sintetici secondo `SCHOOLS.md`
e `Legal/PRIVACY.md`, comprese le copie di backup quando non più necessarie.

Le decisioni sulle due fonti in revisione e sulla Biblioteca restano passaggi
distinti prima della pubblicazione generale. Il pilota non le chiude.
