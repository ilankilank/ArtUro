# Componenti e avvisi di terzi

I componenti elencati conservano le proprie licenze e attribuzioni. La GPLv3
applicata al software originale di ArtUro non sostituisce tali avvisi.

## Ambito dell'inventario

Rilevazione del 20 ottobre 2026 dai pacchetti risolti per desktop Avalonia,
Android, web locale e test. Sono comprese dipendenze transitive, strumenti e
pacchetti runtime: la loro presenza nell'inventario non implica che ciascuno
sia incluso in ogni eseguibile. Le versioni sono quelle dei restore disponibili.
Questo documento non è un inventario definitivo di una release multipiattaforma.
Il restore iOS non è disponibile su questa macchina: le dipendenze di quella
release vanno censite e verificate sul Mac usato per produrla.
Le voci Avalonia sono state aggiornate dai restore del 19 novembre 2026.

I testi forniti dai pacchetti sono conservati integralmente, senza duplicare
file identici, in `LICENSES/third-party/`. Ulteriori licenze sono state recuperate
dai repository degli autori e conservate in `LICENSES/upstream/`.
[package-inventory.json](LICENSES/package-inventory.json) riporta versioni,
progetti, repository dichiarati e provenienza dei testi recuperati online.
Prima di distribuire una nuova release occorre aggiornare l'inventario con
le dipendenze effettive del relativo restore e conservare tutti gli avvisi
pertinenti, comprese le librerie native.

I testi originali sono deduplicati per hash e conservati senza modificarne
i byte. L'inventario registra anche i progetti e gli eventuali pacchetti
runtime che non erano disponibili durante la raccolta degli avvisi.

## Icone e caratteri

- **Lucide / Feather:** gli avvisi ISC e MIT già presenti nel progetto sono
  conservati anche in [Lucide-Feather.txt](LICENSES/Lucide-Feather.txt).
- **Inter:** oltre alla licenza del pacchetto Avalonia.Fonts.Inter, il carattere
  mantiene la propria [SIL Open Font License](LICENSES/upstream/Inter-OFL.txt).
- I loghi originali ArtUro sono distinti dalle icone di terzi; consulta
  [LICENSING.md](LICENSING.md) e [TRADEMARKS.md](TRADEMARKS.md).

## Pacchetti risolti

Le espressioni SPDX sono quelle dichiarate nei metadati NuGet. Quando un
pacchetto indica un file di licenza o usa metadati precedenti, fa fede il testo
conservato. I testi delle librerie native possono contenere ulteriori avvisi.

| Pacchetto / versione | Licenza dichiarata | Testi conservati |
| --- | --- | --- |
| Avalonia.Android/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt) |
| Avalonia.Angle.Windows.Natives/2.1.25547.20250602 | LICENSE | [avviso 1](LICENSES/third-party/Avalonia.Angle.Windows.Natives-LICENSE) |
| Avalonia.BuildServices/11.3.2 | MIT | [avviso 1](LICENSES/upstream/Avalonia-BuildServices.txt) |
| Avalonia.Desktop/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt) |
| Avalonia.Fonts.Inter/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt), [avviso 2](LICENSES/upstream/Inter-OFL.txt) |
| Avalonia.FreeDesktop/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt) |
| Avalonia.Headless/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt) |
| Avalonia.Native/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt) |
| Avalonia.Remote.Protocol/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt) |
| Avalonia.Skia/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt) |
| Avalonia.Themes.Fluent/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt) |
| Avalonia.Win32/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt) |
| Avalonia.X11/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt) |
| Avalonia/11.3.23 | MIT | [avviso 1](LICENSES/upstream/Avalonia.txt) |
| HarfBuzzSharp.NativeAssets.Android/8.3.1.1 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt), [avviso 2](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-THIRD-PARTY-NOTICES.txt) |
| HarfBuzzSharp.NativeAssets.Linux/8.3.1.1 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt), [avviso 2](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-THIRD-PARTY-NOTICES.txt) |
| HarfBuzzSharp.NativeAssets.macOS/8.3.1.1 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt), [avviso 2](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-THIRD-PARTY-NOTICES.txt) |
| HarfBuzzSharp.NativeAssets.WebAssembly/8.3.1.1 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt), [avviso 2](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-THIRD-PARTY-NOTICES.txt) |
| HarfBuzzSharp.NativeAssets.Win32/8.3.1.1 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt), [avviso 2](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-THIRD-PARTY-NOTICES.txt) |
| HarfBuzzSharp/8.3.1.1 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt) |
| Markdig/1.3.2 | BSD-2-Clause | [avviso 1](LICENSES/upstream/Markdig.txt) |
| MicroCom.Runtime/0.11.0 | MIT | [avviso 1](LICENSES/upstream/MicroCom.txt) |
| Microsoft.AspNetCore.App.Runtime.linux-arm64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.AspNetCore.App.Runtime.linux-x64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.AspNetCore.App.Runtime.osx-arm64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.AspNetCore.App.Runtime.osx-arm64/9.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.AspNetCore.App.Runtime.osx-x64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.AspNetCore.App.Runtime.osx-x64/9.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.AspNetCore.App.Runtime.win-x64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.NET.ILLink.Tasks-LICENSE.TXT), [avviso 2](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.win-x64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.AspNetCore.App.Runtime.win-x64/9.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.win-x64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.Data.Sqlite.Core/10.0.11 | MIT | [avviso 1](LICENSES/upstream/EFCore.txt) |
| Microsoft.Data.Sqlite/10.0.11 | MIT | [avviso 1](LICENSES/upstream/EFCore.txt) |
| Microsoft.NET.ILLink.Tasks/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.NETCore.App.Runtime.win-x64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NET.ILLink.Tasks/9.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.NET.ILLink.Tasks-LICENSE.TXT), [avviso 2](LICENSES/third-party/Microsoft.NET.ILLink.Tasks-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Host.linux-arm64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Host.linux-x64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Host.osx-arm64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Host.osx-arm64/9.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.osx-arm64-9.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Host.osx-x64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Host.osx-x64/9.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.osx-arm64-9.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Runtime.linux-arm64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Runtime.linux-x64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Runtime.osx-arm64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Runtime.osx-arm64/9.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.osx-arm64-9.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Runtime.osx-x64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.linux-arm64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Runtime.osx-x64/9.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.AspNetCore.App.Runtime.linux-arm64-10.0.13-LICENSE.txt), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Host.osx-arm64-9.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Runtime.win-x64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.NET.ILLink.Tasks-LICENSE.TXT), [avviso 2](LICENSES/third-party/Microsoft.NETCore.App.Runtime.win-x64-10.0.13-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.NETCore.App.Runtime.win-x64/9.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.NET.ILLink.Tasks-LICENSE.TXT), [avviso 2](LICENSES/third-party/Microsoft.NET.ILLink.Tasks-THIRD-PARTY-NOTICES.TXT) |
| Microsoft.WindowsDesktop.App.Runtime.win-x64/10.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.WindowsDesktop.App.Runtime.win-x64-10.0.13-LICENSE) |
| Microsoft.WindowsDesktop.App.Runtime.win-x64/9.0.13 | MIT | [avviso 1](LICENSES/third-party/Microsoft.WindowsDesktop.App.Runtime.win-x64-10.0.13-LICENSE) |
| SkiaSharp.HarfBuzz/3.119.0 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt) |
| SkiaSharp.NativeAssets.Android/3.119.0 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt), [avviso 2](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-THIRD-PARTY-NOTICES.txt) |
| SkiaSharp.NativeAssets.Linux/2.88.9 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt), [avviso 2](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-THIRD-PARTY-NOTICES.txt) |
| SkiaSharp.NativeAssets.Linux/3.119.0 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt), [avviso 2](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-THIRD-PARTY-NOTICES.txt) |
| SkiaSharp.NativeAssets.macOS/3.119.0 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt), [avviso 2](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-THIRD-PARTY-NOTICES.txt) |
| SkiaSharp.NativeAssets.WebAssembly/2.88.9 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt), [avviso 2](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-THIRD-PARTY-NOTICES.txt) |
| SkiaSharp.NativeAssets.Win32/3.119.0 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt), [avviso 2](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-THIRD-PARTY-NOTICES.txt) |
| SkiaSharp/3.119.0 | MIT | [avviso 1](LICENSES/third-party/HarfBuzzSharp.NativeAssets.Android-LICENSE.txt) |
| SQLitePCLRaw.bundle_e_sqlite3/2.1.12 | Apache-2.0 | [avviso 1](LICENSES/upstream/SQLitePCLRaw.txt) |
| SQLitePCLRaw.core/2.1.12 | Apache-2.0 | [avviso 1](LICENSES/upstream/SQLitePCLRaw.txt) |
| SQLitePCLRaw.lib.e_sqlite3.android/2.1.12 | Apache-2.0 | [avviso 1](LICENSES/upstream/SQLitePCLRaw.txt) |
| SQLitePCLRaw.lib.e_sqlite3/2.1.12 | Apache-2.0 | [avviso 1](LICENSES/upstream/SQLitePCLRaw.txt) |
| SQLitePCLRaw.provider.e_sqlite3/2.1.12 | Apache-2.0 | [avviso 1](LICENSES/upstream/SQLitePCLRaw.txt) |
| Tmds.DBus.Protocol/0.21.3 | MIT | [avviso 1](LICENSES/upstream/Tmds-DBus.txt) |
| Xamarin.AndroidX.Activity/1.8.0.1 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Annotation.Experimental/1.3.1.3 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Annotation.Jvm/1.7.0.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Annotation/1.7.0.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.AppCompat.AppCompatResources/1.6.1.6 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.AppCompat/1.6.1.5 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Arch.Core.Common/2.2.0.5 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Arch.Core.Runtime/2.2.0.5 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Collection.Jvm/1.3.0.1 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Collection/1.3.0.1 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Concurrent.Futures/1.1.0.16 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Core.Core.Ktx/1.12.0.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Core/1.12.0.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.CursorAdapter/1.0.0.21 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.CustomView/1.1.0.20 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.DrawerLayout/1.2.0.5 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Emoji2.ViewsHelper/1.4.0.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Emoji2/1.4.0.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Fragment/1.6.1.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Interpolator/1.0.0.21 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Lifecycle.Common/2.6.2.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Lifecycle.LiveData.Core/2.6.2.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Lifecycle.Process/2.6.2.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Lifecycle.Runtime/2.6.2.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Lifecycle.ViewModel/2.6.2.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Lifecycle.ViewModelSavedState/2.6.2.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Loader/1.1.0.21 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.ProfileInstaller.ProfileInstaller/1.3.1.4 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.ResourceInspection.Annotation/1.0.1.9 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.SavedState/1.2.1.5 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Startup.StartupRuntime/1.1.1.9 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.Tracing.Tracing/1.1.0.8 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.VectorDrawable.Animated/1.1.0.21 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.VectorDrawable/1.1.0.21 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.VersionedParcelable/1.1.1.21 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.AndroidX.ViewPager/1.0.0.21 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.AndroidX.Activity-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.AndroidX.Activity-THIRD-PARTY-NOTICES.txt) |
| Xamarin.Google.Guava.ListenableFuture/1.0.0.16 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.Google.Guava.ListenableFuture-License.md), [avviso 2](LICENSES/third-party/Xamarin.Google.Guava.ListenableFuture-THIRD-PARTY-NOTICES.txt) |
| Xamarin.Jetbrains.Annotations/24.0.1.5 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.Jetbrains.Annotations-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.Jetbrains.Annotations-THIRD-PARTY-NOTICES.txt) |
| Xamarin.Kotlin.StdLib.Common/1.9.10.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.Jetbrains.Annotations-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.Jetbrains.Annotations-THIRD-PARTY-NOTICES.txt) |
| Xamarin.Kotlin.StdLib.Jdk7/1.9.10.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.Jetbrains.Annotations-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.Jetbrains.Annotations-THIRD-PARTY-NOTICES.txt) |
| Xamarin.Kotlin.StdLib.Jdk8/1.9.10.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.Jetbrains.Annotations-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.Jetbrains.Annotations-THIRD-PARTY-NOTICES.txt) |
| Xamarin.Kotlin.StdLib/1.9.10.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.Jetbrains.Annotations-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.Jetbrains.Annotations-THIRD-PARTY-NOTICES.txt) |
| Xamarin.KotlinX.Coroutines.Android/1.7.3.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.KotlinX.Coroutines.Android-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.KotlinX.Coroutines.Android-THIRD-PARTY-NOTICES.txt) |
| Xamarin.KotlinX.Coroutines.Core.Jvm/1.7.3.2 | MIT AND Apache-2.0 | [avviso 1](LICENSES/third-party/Xamarin.KotlinX.Coroutines.Android-LICENSE.md), [avviso 2](LICENSES/third-party/Xamarin.KotlinX.Coroutines.Android-THIRD-PARTY-NOTICES.txt) |
