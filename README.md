# ArtUro

ArtUro cerca opere d’arte nei cataloghi online e ti permette di salvare le immagini nella tua raccolta locale, organizzarle e aggiungere note. Questa edizione usa Avalonia per Windows e macOS.

## Scarica ArtUro

| Piattaforma | Download | Avvio |
| --- | --- | --- |
| Windows 64 bit | **[Scarica installer (.exe)](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-win-x64-Setup.exe)** · [ZIP portatile](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-win-x64.zip) | Avvia il setup e cerca ArtUro nel menu Start. Per lo ZIP, estrai tutti i file e avvia `ArtUro.exe`. |
| Mac con chip Apple (serie M) | [Scarica ZIP per Apple Silicon](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-osx-arm64-unsigned.zip) | Estrai lo ZIP e apri `ArtUro-osx-arm64.app`. |
| Mac con processore Intel | [Scarica ZIP per Intel](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-osx-x64-unsigned.zip) | Estrai lo ZIP e apri `ArtUro-osx-x64.app`. |

La versione disponibile è la **2.8.0-beta.1**. I pacchetti macOS sono **sperimentali**, senza firma Developer ID e senza notarizzazione. Il collaudo di avvio su Mac è ancora in corso.

Il setup Windows installa ArtUro per l’utente corrente e lascia raccolta, note e impostazioni al loro posto durante la disinstallazione. Il file è senza firma digitale e Windows può mostrare un avviso SmartScreen.

Le note di versione, l’archivio dei sorgenti e i checksum sono disponibili nella [pagina della release](https://github.com/ilankilank/ArtUro/releases/tag/v2.8.0-beta.1).

## Compilazione

Installa l’SDK .NET indicato in `global.json` ed esegui dalla radice del repository:

```sh
dotnet build ArtUro.Mac/ArtUro.Mac.csproj -c Release
```

Per produrre i pacchetti usa `tools/Publish-WindowsBeta.ps1` su Windows oppure `ArtUro.Mac/Publish-Mac.ps1` con PowerShell e Python 3.

Per ricostruire il setup della beta, salva lo ZIP Windows nella radice del repository ed estrai NSIS in `nsis-3.13`. Il comando richiede Python 3.11 o successivo e verifica lo SHA-256 dello ZIP prima di compilare. [NSIS 3.13](https://sourceforge.net/projects/nsis/files/NSIS%203/3.13/)

```powershell
python tools/Build-WindowsInstaller.py ArtUro-2.8.0-beta.1-win-x64.zip --sha256 ea9514591d8e8b14504110e8ab522f3b2b555f81ad0059ebeb7687f3bf088044 --nsis-dir nsis-3.13
```

## Verifiche

Il pacchetto Windows include i rapporti di autodiagnosi e di avvio. Per ripetere la verifica di avvio in Windows, usa `tools/Test-DesktopStartup.ps1` con il percorso di `ArtUro.exe` e quello del rapporto JSON da creare.

## Licenze

Il codice originale di ArtUro è distribuito con licenza GPL-3.0-only. I testi originali della Biblioteca sono distribuiti con licenza CC BY-SA 4.0. Le immagini trovate nei cataloghi conservano le condizioni indicate dalle rispettive fonti. [Licenze e attribuzioni](LICENSING.md) · [Informativa privacy](PRIVACY.md) · [Contribuire](CONTRIBUTING.md)
