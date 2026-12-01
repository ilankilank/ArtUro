using System.Diagnostics;
using System.Text.Json;

namespace AtelierIndexDesktop;

internal enum DownloadQueueStatus
{
    Pending,
    Downloading,
    Paused,
    Completed,
    Failed
}

internal sealed class DownloadQueueItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string Provider { get; set; } = string.Empty;
    public string OriginalUrl { get; set; } = string.Empty;
    public string SourceUrl { get; set; } = string.Empty;
    public string Referer { get; set; } = string.Empty;
    public string Destination { get; set; } = string.Empty;
    public string TargetFolder { get; set; } = string.Empty;
    public string TemporaryPath { get; set; } = string.Empty;
    public string License { get; set; } = string.Empty;
    public DownloadQueueStatus Status { get; set; }
    public bool ArtistTagApplied { get; set; }
    public long BytesReceived { get; set; }
    public long? TotalBytes { get; set; }
    public string Error { get; set; } = string.Empty;
    public DateTimeOffset AddedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;

    public int? ProgressPercent => TotalBytes > 0
        ? (int)Math.Clamp(BytesReceived * 100L / TotalBytes.Value, 0, 100)
        : null;

    public DownloadQueueItem Clone() => (DownloadQueueItem)MemberwiseClone();
}

internal static class DownloadQueueManager
{
    private static readonly object Gate = new();
    private static readonly string QueueDirectory = ResolveQueueDirectory();
    private static readonly string QueuePath = Path.Combine(QueueDirectory, "download-queue.json");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private static List<DownloadQueueItem> _items = [];
    private static Task? _worker;
    private static CancellationTokenSource? _activeCancellation;
    private static bool _initialized;
    private static bool _paused;
    private static bool _shuttingDown;
    private static string _lastPersistenceError = string.Empty;

    private static string ResolveQueueDirectory()
    {
        var testDirectory = Environment.GetEnvironmentVariable("ARTURO_TEST_DATA_DIRECTORY");
        return string.IsNullOrWhiteSpace(testDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtelierIndex")
            : Path.GetFullPath(testDirectory);
    }

    public static event EventHandler? QueueChanged;
    // Installed by the Avalonia host. Network transfers remain resumable in private local storage.
    public static Func<DownloadQueueItem, CancellationToken, Task>? ExportToProviderAsync { get; set; }
    private static bool IsProviderFolder(string path) => Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile;


    public static bool IsPaused
    {
        get { lock (Gate) return _paused; }
    }

    public static string LastPersistenceError
    {
        get { lock (Gate) return _lastPersistenceError; }
    }

    public static int ActiveCount
    {
        get
        {
            lock (Gate)
                return _items.Count(item => item.Status != DownloadQueueStatus.Completed);
        }
    }

    public static void Initialize()
    {
        lock (Gate)
        {
            if (_initialized) return;
            _initialized = true;
            _shuttingDown = false;
            LoadLocked();
            foreach (var item in _items)
            {
                if (item.Status == DownloadQueueStatus.Downloading)
                    item.Status = _paused ? DownloadQueueStatus.Paused : DownloadQueueStatus.Pending;
                if (File.Exists(item.TemporaryPath))
                    item.BytesReceived = new FileInfo(item.TemporaryPath).Length;
                if (item.Status == DownloadQueueStatus.Failed && item.Error == "Il file completato non è più presente nella destinazione.")
                {
                    item.Status = DownloadQueueStatus.Completed;
                    item.Error = string.Empty;
                }
            }
            SaveLocked();
            EnsureWorkerLocked();
        }
        PublishChanged();
    }

    public static IReadOnlyList<DownloadQueueItem> Snapshot()
    {
        lock (Gate)
            return _items
                .OrderByDescending(item => item.Status == DownloadQueueStatus.Downloading)
                .ThenBy(item => item.Status == DownloadQueueStatus.Completed)
                .ThenByDescending(item => item.AddedAtUtc)
                .Select(item => item.Clone())
                .ToList();
    }

    public static DownloadQueueItem? Get(Guid id)
    {
        lock (Gate) return _items.FirstOrDefault(item => item.Id == id)?.Clone();
    }

    // Persist the initial tag assignment so removing a tag in the Collection
    // remains effective when the download history is reconciled after a restart.
    internal static void MarkArtistTagApplied(Guid id)
    {
        lock (Gate)
        {
            var item = _items.FirstOrDefault(candidate => candidate.Id == id);
            if (item is null || item.Status != DownloadQueueStatus.Completed || item.ArtistTagApplied) return;
            item.ArtistTagApplied = true;
            SaveLocked();
        }
    }

    internal static void RelocateCompletedFile(string originalPath, string destination)
    {
        var changed = false;
        lock (Gate)
        {
            foreach (var item in _items.Where(item => item.Status == DownloadQueueStatus.Completed &&
                string.Equals(item.Destination, originalPath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)))
            {
                item.Destination = destination;
                item.TemporaryPath = destination + ".arturo-part";
                changed = true;
            }
            if (changed) SaveLocked();
        }
        if (changed) PublishChanged();
    }

    public static DownloadQueueItem? FindLatest(string originalUrl, string folder)
    {
        if (!TryNormalizeFolder(folder, out var fullFolder)) return null;
        lock (Gate)
        {
            return _items
                .Where(item => item.OriginalUrl.Equals(originalUrl, StringComparison.OrdinalIgnoreCase) &&
                    (string.Equals(item.TargetFolder, fullFolder, StringComparison.Ordinal) || IsDestinationInFolder(item.Destination, fullFolder)))
                .OrderByDescending(item => item.AddedAtUtc)
                .FirstOrDefault()
                ?.Clone();
        }
    }

    public static DownloadQueueItem Enqueue(Artwork artwork, string folder)
    {
        if (!artwork.CanDownload)
            throw new InvalidOperationException("Questa scheda è consultabile alla fonte; non autorizza il download dell'immagine.");
        Initialize();
        DownloadQueueItem item;
        lock (Gate)
        {
            var existing = FindEquivalentLocked(artwork.OriginalUrl, folder);
            if (existing is not null)
            {
                if (existing.Status == DownloadQueueStatus.Failed)
                {
                    existing.Status = _paused ? DownloadQueueStatus.Paused : DownloadQueueStatus.Pending;
                    existing.Error = string.Empty;
                    existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
                    SaveLocked();
                    EnsureWorkerLocked();
                }
                item = existing.Clone();
            }
            else
            {
                var providerFolder = IsProviderFolder(folder);
                if (providerFolder && ExportToProviderAsync is null) throw new NotSupportedException("Questa versione non supporta il provider scelto.");
                var localFolder = providerFolder ? Path.Combine(QueueDirectory, "provider-downloads", Guid.NewGuid().ToString("N")) : folder;
                var destination = UniqueDestinationLocked(localFolder, SafeFilename(artwork));
                item = new DownloadQueueItem
                {
                    Id = Guid.NewGuid(),
                    Title = artwork.Title,
                    Artist = artwork.Artist,
                    Provider = artwork.Provider,
                    OriginalUrl = artwork.OriginalUrl,
                    SourceUrl = artwork.SourceUrl,
                    Referer = artwork.DownloadReferer,
                    Destination = destination,
                    TargetFolder = folder,
                    TemporaryPath = destination + ".arturo-part",
                    License = artwork.License,
                    Status = _paused ? DownloadQueueStatus.Paused : DownloadQueueStatus.Pending,
                    AddedAtUtc = DateTimeOffset.UtcNow,
                    UpdatedAtUtc = DateTimeOffset.UtcNow
                };
                _items.Add(item);
                SaveLocked();
                EnsureWorkerLocked();
                item = item.Clone();
            }
        }
        PublishChanged();
        return item;
    }

    public static List<DownloadQueueItem> EnqueueBatch(IEnumerable<(Artwork Artwork, string Folder)> batch)
    {
        Initialize();
        var results = new List<DownloadQueueItem>();
        lock (Gate)
        {
            var needsSave = false;
            foreach (var (artwork, folder) in batch)
            {
                if (!artwork.CanDownload) continue;
                var existing = FindEquivalentLocked(artwork.OriginalUrl, folder);
                if (existing is not null)
                {
                    if (existing.Status == DownloadQueueStatus.Failed)
                    {
                        existing.Status = _paused ? DownloadQueueStatus.Paused : DownloadQueueStatus.Pending;
                        existing.Error = string.Empty;
                        existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
                        needsSave = true;
                    }
                    results.Add(existing.Clone());
                }
                else
                {
                    var providerFolder = IsProviderFolder(folder);
                    if (providerFolder && ExportToProviderAsync is null) continue;
                    var localFolder = providerFolder ? Path.Combine(QueueDirectory, "provider-downloads", Guid.NewGuid().ToString("N")) : folder;
                    var destination = UniqueDestinationLocked(localFolder, SafeFilename(artwork));
                    var item = new DownloadQueueItem
                    {
                        Id = Guid.NewGuid(),
                        Title = artwork.Title,
                        Artist = artwork.Artist,
                        Provider = artwork.Provider,
                        OriginalUrl = artwork.OriginalUrl,
                        SourceUrl = artwork.SourceUrl,
                        Referer = artwork.DownloadReferer,
                        Destination = destination,
                        TargetFolder = folder,
                        TemporaryPath = destination + ".arturo-part",
                        License = artwork.License,
                        Status = _paused ? DownloadQueueStatus.Paused : DownloadQueueStatus.Pending,
                        AddedAtUtc = DateTimeOffset.UtcNow,
                        UpdatedAtUtc = DateTimeOffset.UtcNow
                    };
                    _items.Add(item);
                    needsSave = true;
                    results.Add(item.Clone());
                }
            }

            if (needsSave)
            {
                SaveLocked();
                EnsureWorkerLocked();
            }
        }
        if (results.Count > 0)
        {
            PublishChanged();
        }
        return results;
    }

    public static void Pause()
    {
        lock (Gate)
        {
            _paused = true;
            foreach (var item in _items.Where(item => item.Status == DownloadQueueStatus.Pending))
                item.Status = DownloadQueueStatus.Paused;
            _activeCancellation?.Cancel();
            SaveLocked();
        }
        PublishChanged();
    }

    public static void Resume()
    {
        lock (Gate)
        {
            _paused = false;
            foreach (var item in _items.Where(item => item.Status == DownloadQueueStatus.Paused))
            {
                item.Status = DownloadQueueStatus.Pending;
                item.Error = string.Empty;
            }
            SaveLocked();
            EnsureWorkerLocked();
        }
        PublishChanged();
    }

    internal static async Task WaitForWorkerAsync()
    {
        Task? worker;
        lock (Gate) worker = _worker;
        if (worker is not null) await worker;
    }

    public static void RetryFailed()
    {
        lock (Gate)
        {
            foreach (var item in _items.Where(item => item.Status == DownloadQueueStatus.Failed))
            {
                item.Status = _paused ? DownloadQueueStatus.Paused : DownloadQueueStatus.Pending;
                item.Error = string.Empty;
                item.UpdatedAtUtc = DateTimeOffset.UtcNow;
            }
            SaveLocked();
            EnsureWorkerLocked();
        }
        PublishChanged();
    }

    public static bool RetryItem(Guid id)
    {
        var found = false;
        lock (Gate)
        {
            var item = _items.FirstOrDefault(candidate => candidate.Id == id);
            if (item is not null && item.Status == DownloadQueueStatus.Failed)
            {
                item.Status = _paused ? DownloadQueueStatus.Paused : DownloadQueueStatus.Pending;
                item.Error = string.Empty;
                item.UpdatedAtUtc = DateTimeOffset.UtcNow;
                SaveLocked();
                EnsureWorkerLocked();
                found = true;
            }
        }
        if (found) PublishChanged();
        return found;
    }

    public static bool Remove(Guid id)
    {
        string? partial = null;
        var removed = false;
        lock (Gate)
        {
            var item = _items.FirstOrDefault(candidate => candidate.Id == id);
            if (item is null || item.Status == DownloadQueueStatus.Downloading) return false;
            partial = item.TemporaryPath;
            removed = _items.Remove(item);
            SaveLocked();
        }
        if (removed && !string.IsNullOrWhiteSpace(partial) && File.Exists(partial))
        {
            try { File.Delete(partial); }
            catch { /* La rimozione dalla coda resta valida. */ }
        }
        if (removed) PublishChanged();
        return removed;
    }

    public static void ClearCompleted()
    {
        lock (Gate)
        {
            _items.RemoveAll(item => item.Status == DownloadQueueStatus.Completed);
            SaveLocked();
        }
        PublishChanged();
    }

    public static int ClearFailed()
    {
        List<string> partialsToDelete;
        int count;
        lock (Gate)
        {
            var failedItems = _items.Where(item => item.Status == DownloadQueueStatus.Failed).ToList();
            count = failedItems.Count;
            if (count == 0) return 0;
            partialsToDelete = failedItems
                .Select(item => item.TemporaryPath)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Distinct()
                .ToList();
            _items.RemoveAll(item => item.Status == DownloadQueueStatus.Failed);
            SaveLocked();
        }
        foreach (var partial in partialsToDelete)
        {
            if (File.Exists(partial))
            {
                try { File.Delete(partial); }
                catch { /* Rimozione parziale best-effort */ }
            }
        }
        PublishChanged();
        return count;
    }

    public static void Shutdown()
    {
        lock (Gate)
        {
            _shuttingDown = true;
            _activeCancellation?.Cancel();
            SaveLocked();
        }
    }

    internal static string SerializeForTest(IEnumerable<DownloadQueueItem> items, bool paused) =>
        JsonSerializer.Serialize(new DownloadQueueEnvelope(1, paused, items.ToList()), JsonOptions);

    internal static DownloadQueueEnvelope? DeserializeForTest(string json) =>
        JsonSerializer.Deserialize<DownloadQueueEnvelope>(json, JsonOptions);

    internal static void ResetForTest(IEnumerable<DownloadQueueItem>? items = null, bool paused = true)
    {
        lock (Gate)
        {
            _shuttingDown = false;
            _initialized = true;
            _paused = paused;
            _activeCancellation?.Cancel();
            _items = items?.Select(i => i.Clone()).ToList() ?? [];
            SaveLocked();
        }
        PublishChanged();
    }

    private static async Task ProcessLoopAsync()
    {
        while (true)
        {
            DownloadQueueItem? item;
            CancellationTokenSource cancellation;
            lock (Gate)
            {
                if (_paused || _shuttingDown)
                {
                    _worker = null;
                    return;
                }
                item = _items.FirstOrDefault(candidate => candidate.Status == DownloadQueueStatus.Pending);
                if (item is null)
                {
                    _worker = null;
                    return;
                }
                item.Status = DownloadQueueStatus.Downloading;
                item.Error = string.Empty;
                item.UpdatedAtUtc = DateTimeOffset.UtcNow;
                cancellation = new CancellationTokenSource();
                _activeCancellation = cancellation;
                SaveLocked();
            }
            PublishChanged();

            var stopwatch = Stopwatch.StartNew();
            try
            {
                var progress = new InlineProgress<DownloadTransferProgress>(value =>
                {
                    var publish = false;
                    lock (Gate)
                    {
                        var current = _items.FirstOrDefault(candidate => candidate.Id == item.Id);
                        if (current is null) return;
                        current.BytesReceived = value.BytesReceived;
                        current.TotalBytes = value.TotalBytes;
                        current.UpdatedAtUtc = DateTimeOffset.UtcNow;
                        if (stopwatch.ElapsedMilliseconds >= 500)
                        {
                            stopwatch.Restart();
                            SaveLocked();
                            publish = true;
                        }
                    }
                    if (publish) PublishChanged();
                });
                await CommonsClient.DownloadFileAsync(
                    item.OriginalUrl,
                    item.Destination,
                    item.Referer,
                    cancellation.Token,
                    progress,
                    item.TemporaryPath);
                var stagedDestination = item.Destination;
                var completedLength = new FileInfo(item.Destination).Length;
                var completionPersisted = false;
                if (IsProviderFolder(item.TargetFolder))
                    await (ExportToProviderAsync ?? throw new IOException("Provider non inizializzato."))(item, cancellation.Token);
                lock (Gate)
                {
                    var current = _items.FirstOrDefault(candidate => candidate.Id == item.Id);
                    if (current is not null)
                    {
                        current.Destination = item.Destination;
                        current.Status = DownloadQueueStatus.Completed;
                        current.BytesReceived = completedLength;
                        current.TotalBytes = current.BytesReceived;
                        current.Error = string.Empty;
                        current.UpdatedAtUtc = DateTimeOffset.UtcNow;
                        SaveLocked();
                        completionPersisted = string.IsNullOrEmpty(_lastPersistenceError);
                    }
                }
                if (completionPersisted && IsProviderFolder(item.TargetFolder))
                {
                    try { File.Delete(stagedDestination); }
                    catch (IOException ex) { Trace.WriteLine($"Pulizia download temporaneo: {ex.Message}"); }
                    catch (UnauthorizedAccessException ex) { Trace.WriteLine($"Pulizia download temporaneo: {ex.Message}"); }
                }
            }
            catch (OperationCanceledException)
            {
                lock (Gate)
                {
                    var current = _items.FirstOrDefault(candidate => candidate.Id == item.Id);
                    if (current is not null)
                    {
                        current.Status = _paused ? DownloadQueueStatus.Paused : DownloadQueueStatus.Pending;
                        if (File.Exists(current.TemporaryPath))
                            current.BytesReceived = new FileInfo(current.TemporaryPath).Length;
                        current.UpdatedAtUtc = DateTimeOffset.UtcNow;
                        SaveLocked();
                    }
                }
            }
            catch (Exception exception)
            {
                lock (Gate)
                {
                    var current = _items.FirstOrDefault(candidate => candidate.Id == item.Id);
                    if (current is not null)
                    {
                        current.Status = DownloadQueueStatus.Failed;
                        current.Error = exception.Message;
                        if (File.Exists(current.TemporaryPath))
                            current.BytesReceived = new FileInfo(current.TemporaryPath).Length;
                        current.UpdatedAtUtc = DateTimeOffset.UtcNow;
                        SaveLocked();
                    }
                }
            }
            finally
            {
                cancellation.Dispose();
                lock (Gate)
                {
                    if (ReferenceEquals(_activeCancellation, cancellation)) _activeCancellation = null;
                }
                PublishChanged();
            }
        }
    }

    private static void EnsureWorkerLocked()
    {
        if (!_initialized || _paused || _shuttingDown || !_items.Any(item => item.Status == DownloadQueueStatus.Pending)) return;
        if (_worker is { IsCompleted: false }) return;
        _worker = Task.Run(ProcessLoopAsync);
    }

    private static DownloadQueueItem? FindEquivalentLocked(string originalUrl, string folder)
    {
        if (!TryNormalizeFolder(folder, out var fullFolder)) return null;
        return _items
            .Where(item => item.OriginalUrl.Equals(originalUrl, StringComparison.OrdinalIgnoreCase) &&
                (string.Equals(item.TargetFolder, fullFolder, StringComparison.Ordinal) || IsDestinationInFolder(item.Destination, fullFolder)))
            .OrderByDescending(item => item.AddedAtUtc)
            .FirstOrDefault();
    }

    private static bool IsDestinationInFolder(string destination, string normalizedFolder)
    {
        try
        {
            var candidateFolder = Path.GetDirectoryName(Path.GetFullPath(destination));
            return candidateFolder is not null &&
                string.Equals(candidateFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), normalizedFolder, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryNormalizeFolder(string folder, out string normalizedFolder)
    {
        try
        {
            if (IsProviderFolder(folder)) { normalizedFolder = new Uri(folder).AbsoluteUri.TrimEnd('/'); return true; }
            normalizedFolder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return true;
        }
        catch
        {
            normalizedFolder = string.Empty;
            return false;
        }
    }

    private static string UniqueDestinationLocked(string folder, string filename)
    {
        Directory.CreateDirectory(folder);
        var stem = Path.GetFileNameWithoutExtension(filename);
        var extension = Path.GetExtension(filename);
        for (var index = 1; index < 10_000; index++)
        {
            var name = index == 1 ? filename : $"{stem}_{index}{extension}";
            var candidate = Path.Combine(folder, name);
            if (!File.Exists(candidate) && !_items.Any(item => item.Destination.Equals(candidate, StringComparison.OrdinalIgnoreCase)))
                return candidate;
        }
        return Path.Combine(folder, $"{stem}_{Guid.NewGuid():N}{extension}");
    }

    private static string SafeFilename(Artwork artwork)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var baseName = new string(artwork.Title.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim(' ', '.');
        if (baseName.Length > 120) baseName = baseName[..120].Trim();
        if (string.IsNullOrWhiteSpace(baseName)) baseName = $"opera_{artwork.Id}";
        var extension = artwork.Mime.ToLowerInvariant() switch
        {
            "image/png" => ".png",
            "image/tiff" => ".tif",
            "image/webp" => ".webp",
            "image/gif" => ".gif",
            "image/bmp" => ".bmp",
            "image/svg+xml" => ".svg",
            "image/jp2" or "image/jpeg2000" => ".jp2",
            "image/avif" => ".avif",
            _ => ".jpg"
        };
        return baseName + extension;
    }

    private static void LoadLocked()
    {
        _items = [];
        _paused = false;
        try
        {
            if (!File.Exists(QueuePath)) return;
            var envelope = JsonSerializer.Deserialize<DownloadQueueEnvelope>(File.ReadAllText(QueuePath), JsonOptions);
            if (envelope is null || envelope.SchemaVersion != 1) return;
            _items = envelope.Items ?? [];
            _paused = envelope.Paused;
            _lastPersistenceError = string.Empty;
        }
        catch (Exception exception)
        {
            _lastPersistenceError = exception.Message;
        }
    }

    private static void SaveLocked()
    {
        try
        {
            Directory.CreateDirectory(QueueDirectory);
            var temporary = QueuePath + ".new";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new DownloadQueueEnvelope(1, _paused, _items), JsonOptions));
            File.Move(temporary, QueuePath, true);
            _lastPersistenceError = string.Empty;
        }
        catch (Exception exception)
        {
            _lastPersistenceError = exception.Message;
        }
    }

    private static void PublishChanged()
    {
        try { QueueChanged?.Invoke(null, EventArgs.Empty); }
        catch { /* Una finestra in chiusura non deve fermare la coda. */ }
    }

    private sealed class InlineProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}

internal sealed record DownloadQueueEnvelope(int SchemaVersion, bool Paused, List<DownloadQueueItem>? Items);

internal sealed record DownloadTransferProgress(long BytesReceived, long? TotalBytes);
