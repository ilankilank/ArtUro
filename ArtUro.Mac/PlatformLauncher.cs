using System;
using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace AtelierIndexDesktop;

internal static class PlatformLauncher
{
    private static WeakReference<TopLevel>? _top;
    public static string LastError { get; private set; } = "";

    public static void Configure(TopLevel top) => _top = new(top);

    public static void OpenUrl(string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
                LastError = "";
                return;
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start("open", url);
                LastError = "";
                return;
            }
            else if (OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid())
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "xdg-open",
                    Arguments = $"\"{url.Replace("\"", "\\\"")}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                LastError = "";
                return;
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"PlatformLauncher.OpenUrl desktop process fallback: {ex.Message}");
        }

        Open(url, false, false);
    }

    public static void OpenDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            path = SettingsStore.ResolveDefaultDownloadFolder();
        }

        try
        {
            var fullPath = Path.GetFullPath(path);
            if (!Directory.Exists(fullPath))
            {
                Directory.CreateDirectory(fullPath);
            }

            if (OperatingSystem.IsWindows())
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = fullPath,
                    UseShellExecute = true
                });
                LastError = "";
                return;
            }
            else if (OperatingSystem.IsMacOS())
            {
                Process.Start("open", fullPath);
                LastError = "";
                return;
            }
            else if (OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid())
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "xdg-open",
                    Arguments = $"\"{fullPath.Replace("\"", "\\\"")}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
                LastError = "";
                return;
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"PlatformLauncher.OpenDirectory desktop process fallback: {ex.Message}");
        }

        Open(path, true, true);
    }

    public static void OpenFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var fullPath = Path.GetFullPath(path);
            if (File.Exists(fullPath))
            {
                if (OperatingSystem.IsWindows())
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = fullPath,
                        UseShellExecute = true
                    });
                    LastError = "";
                    return;
                }
                else if (OperatingSystem.IsMacOS())
                {
                    Process.Start("open", fullPath);
                    LastError = "";
                    return;
                }
                else if (OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid())
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "xdg-open",
                        Arguments = $"\"{fullPath.Replace("\"", "\\\"")}\"",
                        UseShellExecute = false,
                        CreateNoWindow = true
                    });
                    LastError = "";
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"PlatformLauncher.OpenFile desktop process fallback: {ex.Message}");
        }

        Open(path, true, false);
    }

    public static void ShowInFolder(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;

        try
        {
            var fullPath = Path.GetFullPath(path);
            if (File.Exists(fullPath))
            {
                if (OperatingSystem.IsWindows())
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = $"/select,\"{fullPath}\"",
                        UseShellExecute = false
                    });
                    LastError = "";
                    return;
                }
                else if (OperatingSystem.IsMacOS())
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "open",
                        Arguments = $"-R \"{fullPath}\"",
                        UseShellExecute = false
                    });
                    LastError = "";
                    return;
                }
                else if (OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid())
                {
                    var dir = Path.GetDirectoryName(fullPath);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        OpenDirectory(dir);
                        return;
                    }
                }
            }
            else if (Directory.Exists(fullPath))
            {
                OpenDirectory(fullPath);
                return;
            }
            else
            {
                var dir = Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                {
                    OpenDirectory(dir);
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"PlatformLauncher.ShowInFolder desktop process fallback: {ex.Message}");
        }

        if (Path.GetDirectoryName(path) is { } fallbackDir)
        {
            OpenDirectory(fallbackDir);
        }
    }

    private static async void Open(string value, bool storageItem, bool folder)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Open(value, storageItem, folder));
            return;
        }

        try
        {
            TopLevel? top = null;
            if (_top is not null && _top.TryGetTarget(out var resolvedTop))
            {
                top = resolvedTop;
            }

            if (top is null)
            {
                if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop && desktop.MainWindow is { } win)
                {
                    top = win;
                    _top = new(win);
                }
                else if (Avalonia.Application.Current?.ApplicationLifetime is ISingleViewApplicationLifetime single && single.MainView is { } view)
                {
                    top = TopLevel.GetTopLevel(view);
                    if (top is not null) _top = new(top);
                }
            }

            if (top is null) throw new InvalidOperationException("Vista non disponibile per aprire il contenuto.");

            var uri = Uri.TryCreate(value, UriKind.Absolute, out var parsed)
                ? parsed
                : new Uri(Path.GetFullPath(value));

            bool launched;
            if (!storageItem)
            {
                launched = await top.Launcher.LaunchUriAsync(uri);
            }
            else
            {
                if (folder)
                {
                    var folderItem = await top.StorageProvider.TryGetFolderFromPathAsync(uri);
                    if (folderItem is not null)
                    {
                        using (folderItem)
                        {
                            launched = await top.Launcher.LaunchUriAsync(folderItem.Path);
                        }
                    }
                    else
                    {
                        launched = await top.Launcher.LaunchUriAsync(uri);
                    }
                }
                else
                {
                    var fileItem = await top.StorageProvider.TryGetFileFromPathAsync(uri);
                    if (fileItem is not null)
                    {
                        using (fileItem)
                        {
                            launched = await top.Launcher.LaunchFileAsync(fileItem);
                        }
                    }
                    else
                    {
                        launched = await top.Launcher.LaunchUriAsync(uri);
                    }
                }
            }

            LastError = launched ? "" : "Nessuna applicazione disponibile per questo contenuto.";
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Trace.WriteLine(ex);
        }
    }
}
