# ArtUro

ArtUro è un progetto open source atto a promuovere la divulgazione della storia dell'arte.
Si tratta di una piattaforma multifunzione che si fonda su un motore di ricerca di immagini open di alta qualità, e permette di salvare, organizzare, ingrandire o commentare le immagini ricercate.
Al motore di ricerca vengono affiancati un blocco note, una biblioteca di saggi brevi attualmente in corso di revisione ed una serie di percorsi tematici da cui partire.
Questa edizione usa Avalonia per Windows, macOS e Linux.
Ulteriori versioni mobile saranno disponibili in futuro, ottimizzate per tablet e smartphone.

Lo spirito che anima questo progetto è la promozione libera della cultura, nella convinzione che un mondo educato sia un mondo più libero, consapevole, giusto.

## Scarica ArtUro

| Piattaforma | Download | Avvio |
| --- | --- | --- |
| Windows 64 bit | **[Scarica installer (.exe)](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-win-x64-Setup-r2.exe)** · [ZIP portatile](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-win-x64.zip) | Avvia il setup, scegli la cartella e i collegamenti. Per lo ZIP, estrai tutti i file e avvia `ArtUro.exe`. |
| Mac con chip Apple (serie M) | [Scarica ZIP per Apple Silicon](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-osx-arm64-unsigned.zip) | Estrai lo ZIP e apri `ArtUro-osx-arm64.app`. |
| Mac con processore Intel | [Scarica ZIP per Intel](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-osx-x64-r2-adhoc.zip) | Estrai lo ZIP e apri `ArtUro-osx-x64.app`. |
| Linux 64 bit (Intel/AMD) | [Scarica archivio portatile (.tar.gz)](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-linux-x64.tar.gz) | Estrai l’archivio ed esegui `./arturo.sh` dalla cartella estratta. |

La versione disponibile è la **2.8.0-beta.1**. I pacchetti macOS sono **sperimentali** e senza notarizzazione. Il pacchetto Intel ha una firma locale ad hoc e l’apertura dell’app è stata verificata su macOS Sequoia 15.7.9. [Collaudo Mac Intel](https://github.com/ilankilank/ArtUro/actions/runs/47069913469)

Il setup Windows propone `%LOCALAPPDATA%\Programs\ArtUro` alla prima installazione e ricorda la cartella scelta. Puoi decidere se creare un collegamento sul desktop, nel menu Start o in entrambi. Immagini scaricate, note e impostazioni restano disponibili dopo aggiornamenti e disinstallazione. Il setup è senza firma digitale e Windows può mostrare un avviso SmartScreen.

Il pacchetto Linux include .NET ed è stato collaudato su Ubuntu 24.04.5 LTS in WSL 2 con un display X11 virtuale. [Guida e dipendenze per Linux](tools/linux/LINUX.md)

Le note di versione, l’archivio dei sorgenti e i checksum sono disponibili nella [pagina della release](https://github.com/ilankilank/ArtUro/releases/tag/v2.8.0-beta.1).

## Compilazione

Installa l’SDK .NET indicato in `global.json` ed esegui dalla radice del repository:

```sh
dotnet build ArtUro.Mac/ArtUro.Mac.csproj -c Release
```

Per produrre i pacchetti usa `tools/Publish-WindowsBeta.ps1` su Windows oppure `ArtUro.Mac/Publish-Mac.ps1` con PowerShell e Python 3.

Per compilare i binari Linux x64, esegui `dotnet publish ArtUro.Mac/ArtUro.Mac.csproj -c Release -r linux-x64 --self-contained true`. Il launcher, la guida inclusa e lo script Python che imposta i permessi nell’archivio sono in [tools/linux](tools/linux).

Per ricostruire il setup della beta, salva lo ZIP Windows nella radice del repository ed estrai NSIS in `nsis-3.13`. Il comando richiede Python 3.11 o successivo e verifica lo SHA-256 dello ZIP prima di compilare. [NSIS 3.13](https://sourceforge.net/projects/nsis/files/NSIS%203/3.13/)

```powershell
python tools/Build-WindowsInstaller.py ArtUro-2.8.0-beta.1-win-x64.zip --sha256 ea9514591d8e8b14504110e8ab522f3b2b555f81ad0059ebeb7687f3bf088044 --nsis-dir nsis-3.13
```

## Verifiche

Il pacchetto Windows include i rapporti di autodiagnosi e di avvio. Per ripetere la verifica di avvio in Windows, usa `tools/Test-DesktopStartup.ps1` con il percorso di `ArtUro.exe` e quello del rapporto JSON da creare.

## Licenze

Il codice originale di ArtUro è distribuito con licenza GPL-3.0-only. I testi originali della Biblioteca sono distribuiti con licenza CC BY-SA 4.0. Le immagini trovate nei cataloghi conservano le condizioni indicate dalle rispettive fonti. [Licenze e attribuzioni](LICENSING.md) · [Informativa privacy](PRIVACY.md) · [Contribuire](CONTRIBUTING.md)
