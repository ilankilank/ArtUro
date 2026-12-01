# ArtUro

ArtUro cerca opere d’arte nei cataloghi online e ti permette di salvare le immagini nella tua raccolta locale, organizzarle e aggiungere note. Questa edizione usa Avalonia per Windows e macOS.

## Scarica ArtUro

| Piattaforma | Download | Avvio |
| --- | --- | --- |
| Windows 64 bit | [Scarica ZIP per Windows](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-win-x64.zip) | Estrai tutto lo ZIP e avvia `ArtUro.exe`. |
| Mac con chip Apple (serie M) | [Scarica ZIP per Apple Silicon](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-osx-arm64-unsigned.zip) | Estrai lo ZIP e apri `ArtUro-osx-arm64.app`. |
| Mac con processore Intel | [Scarica ZIP per Intel](https://github.com/ilankilank/ArtUro/releases/download/v2.8.0-beta.1/ArtUro-2.8.0-beta.1-osx-x64-unsigned.zip) | Estrai lo ZIP e apri `ArtUro-osx-x64.app`. |

La versione disponibile è la **2.8.0-beta.1**. I pacchetti macOS sono **sperimentali**, senza firma Developer ID e senza notarizzazione. Il collaudo di avvio su Mac è ancora in corso.

Le note di versione, l’archivio dei sorgenti e i checksum sono disponibili nella [pagina della release](https://github.com/ilankilank/ArtUro/releases/tag/v2.8.0-beta.1).

## Compilazione

Installa l’SDK .NET indicato in `global.json` ed esegui dalla radice del repository:

```sh
dotnet build ArtUro.Mac/ArtUro.Mac.csproj -c Release
```

Per produrre i pacchetti usa `tools/Publish-WindowsBeta.ps1` su Windows oppure `ArtUro.Mac/Publish-Mac.ps1` con PowerShell e Python 3.

## Verifiche

Il pacchetto Windows include i rapporti di autodiagnosi e di avvio. Per ripetere la verifica di avvio in Windows, usa `tools/Test-DesktopStartup.ps1` con il percorso di `ArtUro.exe` e quello del rapporto JSON da creare.

## Licenze

Il codice originale di ArtUro è distribuito con licenza GPL-3.0-only. I testi originali della Biblioteca sono distribuiti con licenza CC BY-SA 4.0. Le immagini trovate nei cataloghi conservano le condizioni indicate dalle rispettive fonti. [Licenze e attribuzioni](LICENSING.md) · [Informativa privacy](PRIVACY.md) · [Contribuire](CONTRIBUTING.md)
