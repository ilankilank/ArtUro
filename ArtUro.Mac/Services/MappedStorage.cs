using System.Collections.Concurrent;
using System.Text.Json;
using AtelierIndexDesktop.Collection.Services;
using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace AtelierIndexDesktop;

// Bookmarks retain the provider grant; paths returned by Android are document URIs.
internal static class MappedStorage
{
    private static readonly ConcurrentDictionary<string, IStorageFolder> Folders = new();
    private static readonly ConcurrentDictionary<string, IStorageFile> Files = new();
    private static readonly Dictionary<string, string> Bookmarks = new();
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly TaskCompletionSource<IStorageProvider> Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static string BookmarkPath => Path.Combine(Path.GetDirectoryName(Collection.Persistence.CollectionDatabase.Instance.DatabasePath)!, "storage-bookmarks.json");

    public static string Key(IStorageItem item) => item.Path.IsFile ? CollectionPaths.Normalize(item.Path.LocalPath) : item.Path.AbsoluteUri;

    public static async Task InitializeAsync(TopLevel top)
    {
        PlatformLauncher.Configure(top);
        await Gate.WaitAsync();
        try
        {
            if (Ready.Task.IsCompleted) return;
            if (File.Exists(BookmarkPath))
            {
                var saved = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(BookmarkPath));
                foreach (var pair in saved ?? [])
                {
                    Bookmarks[pair.Key] = pair.Value;
                    try
                    {
                        var folder = await top.StorageProvider.OpenFolderBookmarkAsync(pair.Value);
                        if (folder is not null) Folders[pair.Key] = folder;
                    }
                    catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"Archivio non disponibile: {ex.Message}"); }
                }
            }
        }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"Ripristino permessi: {ex.Message}"); }
        finally { Ready.TrySetResult(top.StorageProvider); Gate.Release(); }
    }

    public static async Task<string> RememberAsync(IStorageFolder folder)
    {
        var key = Key(folder);
        var bookmark = await folder.SaveBookmarkAsync();
        if ((OperatingSystem.IsAndroid() || OperatingSystem.IsIOS()) && string.IsNullOrEmpty(bookmark))
            throw new IOException("Il provider non concede l'accesso persistente. Selezionare una cartella che supporti i permessi permanenti.");
        await Gate.WaitAsync();
        try
        {
            if (!string.IsNullOrEmpty(bookmark))
            {
                Bookmarks[key] = bookmark;
                Directory.CreateDirectory(Path.GetDirectoryName(BookmarkPath)!);
                await File.WriteAllTextAsync(BookmarkPath + ".new", JsonSerializer.Serialize(Bookmarks));
                File.Move(BookmarkPath + ".new", BookmarkPath, true);
            }
            Folders[key] = folder;
        }
        finally { Gate.Release(); }
        return key;
    }

    public static async Task<IStorageFolder> GetFolderAsync(string key, CancellationToken ct = default)
    {
        if (Folders.TryGetValue(key, out var folder)) return folder;
        var provider = await Ready.Task.WaitAsync(ct);
        folder = await provider.TryGetFolderFromPathAsync(new Uri(key));
        return folder ?? throw new IOException("Archivio non accessibile. Selezionare nuovamente la cartella per rinnovare il permesso.");
    }

    public static async IAsyncEnumerable<IStorageFile> EnumerateAsync(string key, bool recursive,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var stack = new Stack<IStorageFolder>();
        stack.Push(await GetFolderAsync(key, ct));
        var visited = new HashSet<string>();
        while (stack.TryPop(out var folder))
        {
            ct.ThrowIfCancellationRequested();
            if (!visited.Add(Key(folder))) continue;
            await foreach (var item in folder.GetItemsAsync())
            {
                ct.ThrowIfCancellationRequested();
                if (item.Name.StartsWith('.') || item.Name.Contains(".arturo-part")) continue;
                if (item is IStorageFile file) { Files[Key(file)] = file; yield return file; }
                else if (recursive && item is IStorageFolder child) stack.Push(child);
            }
        }
    }

    public static async Task<Stream> OpenReadAsync(string path, CancellationToken ct = default)
    {
        if (!CollectionPaths.IsProviderPath(path)) return File.OpenRead(path);
        if (!Files.TryGetValue(path, out var file))
        {
            var provider = await Ready.Task.WaitAsync(ct);
            file = await provider.TryGetFileFromPathAsync(new Uri(path));
        }
        return file is null ? throw new FileNotFoundException("Documento non accessibile.", path) : await file.OpenReadAsync();
    }

    public static async Task ExportDownloadAsync(DownloadQueueItem item, CancellationToken ct)
    {
        var folder = await GetFolderAsync(item.TargetFolder, ct);
        var name = Path.GetFileName(item.Destination);
        // A random suffix avoids overwriting provider documents or concurrent downloads.
        var safeName = Path.GetFileNameWithoutExtension(name) + "_" + item.Id.ToString("N")[..8] + Path.GetExtension(name);
        var existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await foreach (var entry in folder.GetItemsAsync()) existingNames.Add(entry.Name);
        if (existingNames.Contains(safeName)) safeName = Path.GetFileNameWithoutExtension(name) + "_" + Guid.NewGuid().ToString("N") + Path.GetExtension(name);
        var target = await folder.CreateFileAsync(safeName) ?? throw new IOException("Impossibile creare il documento nella cartella scelta.");
        var complete = false;
        try
        {
            await using (var output = await target.OpenWriteAsync())
            await using (var input = File.OpenRead(item.Destination))
                await input.CopyToAsync(output, ct);
            var path = Key(target);
            Files[path] = target;
            item.Destination = path;
            complete = true;
        }
        finally
        {
            if (!complete) { try { await target.DeleteAsync(); } catch { /* A failed provider can leave an incomplete document; queue reports failure. */ } }
        }
    }
}
