# ArtUro 2.8.0-beta.1 — preparazione per la sperimentazione scolastica

- La ricerca desktop mostra progressivamente i risultati della cache e dei
  cataloghi locali. In modalità **Più grandi** le immagini scaricabili sono
  ordinate per risoluzione. **Aggiorna ordine** consente di applicare il nuovo
  ordine quando si sta già consultando la griglia.
- Wikimedia Commons esamina fino a 1.500 candidati nel primo lotto. La ricerca
  online successiva riprende la scansione e il motore riutilizza i metadati
  già letti. **Prepara indici locali** avvia il download degli indici MoMA e NGA.
- Il catalogo di Berlino è disponibile tra le fonti. Le fonti sospese sono
  nascoste nelle opzioni di ricerca.

- Desktop Avalonia usa .NET 10. Il pacchetto Windows include il runtime.
- Codice originale sotto GPLv3; nome e loghi distinti dalle versioni derivate.
- Testi originali della Biblioteca sotto CC BY-SA 4.0, con esclusione dei
  materiali di terzi e senza certificare una revisione editoriale integrale.
- Backup ZIP con snapshot SQLite coerente, note, tag, preferenze e immagini
  disponibili. Credenziali e permessi del dispositivo esclusi.
- Ripristino al riavvio con verifica dei file, aggiornamento dei percorsi,
  copia dei dati precedenti e recupero di una sostituzione interrotta.
- Protezione da aperture simultanee dello stesso profilo; segnalazione degli
  errori di persistenza della chiave e rifiuto degli schemi di database futuri.
- Informativa privacy disponibile anche senza rete e filtri sulle credenziali
  riconoscibili nella diagnostica.
- Met aggiornato alla ricerca paginata v1.1; la fonte impone un massimo di
  10.000 identificativi per query. Avviso di attribuzione Flickr aggiunto.
- Pacchetti collegati a una revisione Git, con archivio dei sorgenti,
  documenti legali, manifesto e checksum.
- Versione nell'interfaccia e nella schermata iniziale ricavata dai metadati
  della build; verifica della finestra nativa e della versione visualizzata.
- Istruzioni e scheda del pilota scolastico incluse nel pacchetto Windows,
  con prove sul posto da registrare separatamente dai controlli automatici.

La revisione di Meisterdrucke e Invaluable e quella dei testi della Biblioteca
restano in sospeso. Questa è una beta tecnica, non una certificazione di
prontezza per ogni scuola, piattaforma o canale di distribuzione.

Lo stato della firma Windows è indicato in `release-manifest.json`.
I pacchetti macOS sono sperimentali, senza firma Developer ID e senza
notarizzazione. Il collaudo di avvio su Mac è ancora in corso.
