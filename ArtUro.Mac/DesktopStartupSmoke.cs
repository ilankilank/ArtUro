using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;

namespace AtelierIndexDesktop;

// Exercise the real apphost and native window with a new, explicitly isolated profile.
internal static class DesktopStartupSmoke
{
    private static string? _reportPath;

    internal static bool Prepare(string[] args)
    {
        var argument = args.FirstOrDefault(a => a.StartsWith("--startup-smoke=", StringComparison.OrdinalIgnoreCase));
        if (argument is null) return true;
        try
        {
            _reportPath = Path.GetFullPath(argument["--startup-smoke=".Length..]);
            var profile = Environment.GetEnvironmentVariable("ARTURO_TEST_DATA_DIRECTORY");
            if (string.IsNullOrWhiteSpace(profile)) throw new InvalidOperationException("La prova di avvio richiede un profilo temporaneo esplicito.");
            profile = Path.GetFullPath(profile);
            var realProfile = Path.GetFullPath(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtelierIndex"));
            if (string.Equals(Path.TrimEndingDirectorySeparator(profile), realProfile, StringComparison.OrdinalIgnoreCase)
                || (Directory.Exists(profile) && Directory.EnumerateFileSystemEntries(profile).Any()))
                throw new InvalidOperationException("La prova di avvio richiede una cartella di profilo nuova e vuota.");
            return true;
        }
        catch (Exception ex) { ReportFailure(ex); return false; }
    }

    internal static bool Complete(Window window, IClassicDesktopStyleApplicationLifetime lifetime)
    {
        if (_reportPath is null) return false;
        var handle = window.TryGetPlatformHandle();
        var nativeWindow = handle is not null && handle.Handle != IntPtr.Zero;
        var badge = window.FindControl<TextBlock>("HeaderVersionText")?.Text;
        var caption = window.FindControl<TextBlock>("DesktopVersionText")?.Text;
        var versionMatches = window.Title == ProductInfo.DesktopTitle
            && badge == ProductInfo.VersionBadge && caption == ProductInfo.DesktopCaption;
        var ok = window.IsVisible && window.Bounds.Width > 0 && window.Bounds.Height > 0 && nativeWindow && versionMatches;
        Write(new { ok, nativeWindow, visible = window.IsVisible, windowType = window.GetType().Name,
            title = window.Title, version = ProductInfo.Version, badge, caption, versionMatches, runtime = Environment.Version.ToString() });
        lifetime.Shutdown(ok ? 0 : 1);
        return true;
    }

    internal static void ReportFailure(Exception exception)
    {
        if (_reportPath is null) return;
        try { Write(new { ok = false, error = exception.ToString(), runtime = Environment.Version.ToString() }); }
        catch (Exception reportError) { Console.Error.WriteLine(reportError.Message); }
    }

    private static void Write(object report)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_reportPath!)!);
        File.WriteAllText(_reportPath!, JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }
}
