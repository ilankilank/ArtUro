using System.Runtime.CompilerServices;
using System.Text.Json;
using Avalonia;

namespace AtelierIndexDesktop;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (!DesktopStartupSmoke.Prepare(args)) return 2;
        // Assicura consapevolezza DPI PerMonitorV2 all'avvio del processo prima di qualsiasi finestra
        if (OperatingSystem.IsWindows())
        {
            NativeSplashScreen.EnsureDpiAwareness();
        }

        // Maintenance command: annotate the current downloads without opening UI or resuming the queue.
        if (args.FirstOrDefault(value => value.StartsWith("--tag-downloads=", StringComparison.OrdinalIgnoreCase)) is { } tagDownloads)
        {
            var reportPath = Path.GetFullPath(tagDownloads["--tag-downloads=".Length..]);
            Directory.CreateDirectory(Path.GetDirectoryName(reportPath)!);
            try
            {
                using var profile = Services.ProfileLease.Acquire(Services.ApplicationDataPaths.DirectoryPath);
                var backupPath = reportPath + ".backup.db";
                Collection.Persistence.CollectionDatabase.Instance.BackupTo(backupPath);
                var result = Collection.Services.CollectionManager.Instance.FillMissingDownloadTagsAsync().GetAwaiter().GetResult();
                File.WriteAllText(reportPath, JsonSerializer.Serialize(new { ok = result.Errors.Count == 0, backupPath, result }, new JsonSerializerOptions { WriteIndented = true }));
                return result.Errors.Count == 0 ? 0 : 1;
            }
            catch (Exception ex)
            {
                File.WriteAllText(reportPath, JsonSerializer.Serialize(new { ok = false, error = ex.ToString() }));
                return 1;
            }
        }

        // Supporto self-test per collaudo automatico (headless)
        if (args.FirstOrDefault(v => v.StartsWith("--self-test=", StringComparison.OrdinalIgnoreCase)) is { } selfTest)
        {
            var reportPath = selfTest["--self-test=".Length..];
            try
            {
                var restricted = new Artwork(1, "Scheda Test", "Autore Test", "https://example.test/image.jpg", "",
                    "https://example.test/work", 0, 0, 0, "", "Diritti riservati", 90,
                    Access: ArtworkAccess.MetadataOnly, RightsNote: "Solo consultazione");

                var testDownloadBlocked = !restricted.CanDownload;
                var testKey = SearchCoordinator.MergeKey(restricted).Contains("example.test/work");

                // Test cifratura credenziali cross-platform
                var secretTest = "chiave-segreta-di-prova-12345";
                var encrypted = CredentialProtector.Protect(secretTest);
                var decrypted = CredentialProtector.Unprotect(encrypted);
                var cryptoOk = decrypted == secretTest;

                // Test catalogo percorsi
                var pathsCount = ArtistPathCatalog.Paths.Count;

                // Test Raccolta Locale (SQLite, tabelle e archivio predefinito)
                AtelierIndexDesktop.Collection.Services.CollectionManager.Instance.Initialize();
                var collectionDbOk = File.Exists(AtelierIndexDesktop.Collection.Persistence.CollectionDatabase.Instance.DatabasePath);
                var archives = AtelierIndexDesktop.Collection.Services.CollectionManager.Instance.GetArchives();
                var collectionArchiveOk = archives.Count >= 1;

                var ok = testDownloadBlocked && testKey && cryptoOk && pathsCount >= 20 && collectionDbOk && collectionArchiveOk;

                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(reportPath))!);
                File.WriteAllText(reportPath, JsonSerializer.Serialize(new
                {
                    ok,
                    platform = Environment.OSVersion.Platform.ToString(),
                    cryptoOk,
                    pathsCount,
                    downloadBlockedOk = testDownloadBlocked,
                    collectionDbOk,
                    collectionArchiveOk
                }));

                return ok ? 0 : 1;
            }
            catch (Exception ex)
            {
                File.WriteAllText(reportPath, JsonSerializer.Serialize(new { ok = false, error = ex.ToString() }));
                return 1;
            }
        }

        // Mostra istantaneamente la schermata di caricamento nativa Win32 (in < 25ms)
        // prima che il JIT compiler del CLR inizi a risolvere le librerie pesanti (Avalonia, Skia, HarfBuzz, SQLite).
        var isHeadless = args.Length > 0 && Array.Exists(args, a =>
            a.StartsWith("--self-test", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("--headless", StringComparison.OrdinalIgnoreCase));

        if (!isHeadless && OperatingSystem.IsWindows())
        {
            NativeSplashScreen.Show();
        }

        return RunApplication(args);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RunApplication(string[] args)
    {
        // Avvio applicazione desktop nativa
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            DesktopStartupSmoke.ReportFailure(ex);
            try
            {
                var logFile = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "arturo-crash.txt");
                File.WriteAllText(logFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}\n{ex}");
            }
            catch { }
            NativeSplashScreen.Close();
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
