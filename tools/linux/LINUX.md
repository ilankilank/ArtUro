# Avviare ArtUro su Linux

Questa beta per processori Intel e AMD a 64 bit include il runtime .NET.
Estrai tutto l’archivio in una cartella a cui il tuo utente può accedere.

```bash
tar -xzf ArtUro-2.8.0-beta.1-linux-x64.tar.gz
cd ArtUro-linux-x64
./arturo.sh
```

Il pacchetto è portatile. ArtUro usa le librerie grafiche del sistema e si
collega a X11 o a XWayland. Su un’installazione minimale di Ubuntu 24.04,
puoi installare le librerie e il font usato per le icone con questo comando.

```bash
sudo apt install libx11-6 libice6 libsm6 libfontconfig1 libgl1 libgl1-mesa-dri \
    libicu74 libssl3t64 libgssapi-krb5-2 fonts-noto-color-emoji
```

Le prove sono state eseguite su Ubuntu 24.04 x64 con WSL 2 e un display X11
virtuale. Per chi usa una distribuzione o un desktop diverso, la
compatibilità va verificata sul proprio ambiente.

Le condizioni di licenza e l’informativa sulla privacy sono nella cartella
`Legal`.
