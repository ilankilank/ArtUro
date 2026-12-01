using System.Security.Cryptography;
using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Persistence;
using AtelierIndexDesktop.Services;
using Avalonia.Media.Imaging;

namespace AtelierIndexDesktop.Collection.Services;

public sealed partial class CollectionManager
{
    private static readonly Lazy<CollectionManager> _instance = new(() => new CollectionManager());
    public static CollectionManager Instance => _instance.Value;

    private readonly CollectionDatabase _db = CollectionDatabase.Instance;
    private readonly object _lock = new();
    private bool _initialized;
    private bool _isScanning;
    private readonly HashSet<Guid> _reconciledDownloads = [];
    private readonly SemaphoreSlim _imports = new(1, 1);
    public string LastError { get; private set; } = "";

    public event EventHandler? CollectionChanged;
    public event EventHandler? ArchivesChanged;

    public bool IsScanning
    {
        get { lock (_lock) return _isScanning; }
        private set { lock (_lock) _isScanning = value; }
    }

    public void Initialize()
    {
        lock (_lock)
        {
            if (_initialized) return;

            _db.Initialize();
            EnsureDefaultDownloadArchive();

            // Aggancia il completamento dei download in background
            DownloadQueueManager.QueueChanged += OnDownloadQueueChanged;

            _initialized = true;
            DownloadQueueManager.Initialize();
            _ = Task.Run(async () =>
            {
                await ReconcileCompletedDownloadsAsync();
                AutoTagCurationForItems();
            });
        }
    }

    public void EnsureDefaultDownloadArchive()
    {
        var defaultFolder = ResolveDefaultDownloadFolder();
        var available = true;
        try { if (!CollectionPaths.IsProviderPath(defaultFolder)) Directory.CreateDirectory(defaultFolder); }
        catch (Exception ex) { available = false; LastError = $"Cartella download non disponibile: {ex.Message}"; }
        var archives = _db.GetArchiveRoots();
        var current = archives.FirstOrDefault(a => CollectionPaths.Equal(a.Path, defaultFolder));
        foreach (var old in archives.Where(a => a.IsDefaultDownload && a.Id != current?.Id))
        {
            old.IsDefaultDownload = false;
            old.Name = "Download ArtUro precedenti";
            _db.UpsertArchiveRoot(old);
        }
        current ??= new ArchiveRoot { Path = defaultFolder, IsRecursive = true };
        current.Status = available ? "Available" : "Offline";
        current.IsDefaultDownload = true;
        current.Name = "Download ArtUro";
        current.ItemCount = _db.CountItems(archivePath: current.Path);
        _db.UpsertArchiveRoot(current);
        ArchivesChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string ResolveDefaultDownloadFolder()
    {
        var configured = SettingsStore.Load().DownloadFolder;
        return string.IsNullOrWhiteSpace(configured) ? SettingsStore.ResolveDefaultDownloadFolder() : CollectionPaths.Normalize(configured);
    }

    private void OnDownloadQueueChanged(object? sender, EventArgs e) => _ = Task.Run(ReconcileCompletedDownloadsAsync);

    private async Task ReconcileCompletedDownloadsAsync()
    {
        await _imports.WaitAsync();
        try
        {
            var imported = false;
            foreach (var item in DownloadQueueManager.Snapshot().Where(i => i.Status == DownloadQueueStatus.Completed))
            {
                try
                {
                    if (_reconciledDownloads.Contains(item.Id)) continue;
                    var collectionItem = _db.GetItemByFilePath(item.Destination);
                    if (collectionItem is null)
                    {
                        if (CollectionPaths.IsProviderPath(item.Destination))
                            collectionItem = await ImportProviderFileAsync(item.Destination, item.Title, item.Artist, item.Provider, item.SourceUrl, item.License);
                        else if (File.Exists(item.Destination))
                            collectionItem = ImportFileInternal(item.Destination, item.Title, item.Artist, item.Provider, item.SourceUrl, item.License);
                        imported |= collectionItem is not null;
                    }
                    if (collectionItem is not null && !item.ArtistTagApplied)
                    {
                        if (!string.IsNullOrWhiteSpace(item.Artist))
                        {
                            _db.AddTagToItem(collectionItem.Id, item.Artist);
                            imported = true;
                        }
                        DownloadQueueManager.MarkArtistTagApplied(item.Id);
                    }
                    _reconciledDownloads.Add(item.Id);
                }
                catch (Exception ex) { LastError = $"{item.Title}: {ex.Message}"; }
            }
            if (imported) NotifyCollectionChanged();
        }
        finally { _imports.Release(); }
    }

    // ----------------------------------------------------
    // GESTIONE ARCHIVI
    // ----------------------------------------------------

    public List<ArchiveRoot> GetArchives() => _db.GetArchiveRoots();

    public ArchiveRoot AddArchive(string name, string directoryPath, bool isRecursive = true)
    {
        Initialize();
        var fullPath = CollectionPaths.Canonical(directoryPath);
        var existing = _db.GetArchiveRoots().FirstOrDefault(a => CollectionPaths.Equal(a.Path, fullPath));
        if (existing is not null) return existing;
        var archive = new ArchiveRoot
        {
            Name = string.IsNullOrWhiteSpace(name) ? Path.GetFileName(fullPath) : name.Trim(),
            Path = fullPath,
            IsDefaultDownload = false,
            IsRecursive = isRecursive,
            Status = Directory.Exists(fullPath) ? "Available" : "Offline"
        };

        _db.UpsertArchiveRoot(archive);
        ArchivesChanged?.Invoke(this, EventArgs.Empty);
        return archive;
    }

    public void RemoveArchive(string archiveId)
    {
        Initialize();
        _db.DeleteArchiveRoot(archiveId);
        ArchivesChanged?.Invoke(this, EventArgs.Empty);
        NotifyCollectionChanged();
    }

    public List<ArchiveFolderNode> GetArchiveFolderTree(string archivePath)
    {
        Initialize();
        return _db.GetArchiveFolderTree(archivePath);
    }

    // ----------------------------------------------------
    // SCANSIONE ARCHIVI
    // ----------------------------------------------------

    public async Task ScanAllArchivesAsync(IProgress<(int current, int total, string currentFile)>? progress = null, CancellationToken ct = default)
    {
        Initialize();
        lock (_lock)
        {
            if (_isScanning) return;
            _isScanning = true;
        }
        LastError = "";
        try
        {
            var archives = _db.GetArchiveRoots();
            foreach (var archive in archives)
            {
                ct.ThrowIfCancellationRequested();
                if (!CollectionPaths.IsProviderPath(archive.Path) && !Directory.Exists(archive.Path))
                {
                    archive.Status = "Offline";
                    _db.UpsertArchiveRoot(archive);
                    continue;
                }

                archive.Status = "Available";
                try { await ScanSingleArchiveAsync(archive, progress, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { archive.Status = "Error"; _db.UpsertArchiveRoot(archive); LastError += $"{archive.Name}: {ex.Message}\n"; }
            }
        }
        finally
        {
            IsScanning = false;
            ArchivesChanged?.Invoke(this, EventArgs.Empty);
            NotifyCollectionChanged();
        }
    }

    public async Task ScanSingleArchiveAsync(ArchiveRoot archive, IProgress<(int current, int total, string currentFile)>? progress = null, CancellationToken ct = default)
    {
        if (!IsScanning) LastError = "";
        try { await ScanSingleArchiveCoreAsync(archive, progress, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { throw; }
        catch
        {
            archive.Status = "Error";
            _db.UpsertArchiveRoot(archive);
            throw;
        }
        finally
        {
            // Single-archive scans must invalidate the same UI state as a full scan.
            ArchivesChanged?.Invoke(this, EventArgs.Empty);
            NotifyCollectionChanged();
        }
    }

    private async Task ScanSingleArchiveCoreAsync(ArchiveRoot archive, IProgress<(int current, int total, string currentFile)>? progress, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (CollectionPaths.IsProviderPath(archive.Path))
        {
            var current = 0;
            var seen = new HashSet<string>();
            await foreach (var file in MappedStorage.EnumerateAsync(archive.Path, archive.IsRecursive, ct))
            {
                var path = MappedStorage.Key(file);
                seen.Add(path);
                if (!IsImage(file.Name)) continue;
                progress?.Report((++current, current, file.Name));
                await _imports.WaitAsync(ct);
                try { await ImportProviderFileAsync(path, Path.GetFileNameWithoutExtension(file.Name), ct: ct); _db.RecordArchiveFile(archive.Id, path); }
                finally { _imports.Release(); }
            }
            ct.ThrowIfCancellationRequested();
            await _imports.WaitAsync(ct);
            try
            {
                foreach (var asset in _db.GetArchiveAssets(archive.Path))
                    if (CollectionPaths.IsProviderPath(asset.FilePath) && !seen.Contains(asset.FilePath))
                        _db.MarkAssetMissing(asset.Id);
                _db.ReplaceArchiveFiles(archive.Id, seen);
            }
            finally { _imports.Release(); }
            archive.ItemCount = _db.CountItems(archivePath: archive.Path);
            archive.LastScannedAtUtc = DateTimeOffset.UtcNow.ToString("o"); archive.Status = "Available";
            _db.UpsertArchiveRoot(archive);
            return;
        }
        if (!Directory.Exists(archive.Path))
        {
            archive.Status = "Offline";
            _db.UpsertArchiveRoot(archive);
            return;
        }

        await Task.Run(() =>
        {
            var searchOption = new EnumerationOptions
            {
                RecurseSubdirectories = archive.IsRecursive,
                IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System
            };
            var files = Directory.EnumerateFiles(archive.Path, "*.*", searchOption)
                .Where(f => IsImage(Path.GetFileName(f)) && !Path.GetFileName(f).StartsWith('.') && !f.Contains(".arturo-part"))
                .ToList();

            int total = files.Count;
            int current = 0;
            int importedCount = 0;

            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                current++;
                progress?.Report((current, total, Path.GetFileName(file)));

                _imports.Wait(ct);
                try { ImportFileInternal(file); importedCount++; }
                catch (IOException ex) { LastError += $"{file}: {ex.Message}\n"; }
                finally { _imports.Release(); }
            }

            ct.ThrowIfCancellationRequested();
            _imports.Wait(ct);
            try
            {
                foreach (var asset in _db.GetArchiveAssets(archive.Path))
                {
                    if (CollectionPaths.IsProviderPath(asset.FilePath)) continue;
                    if (!archive.IsRecursive && !CollectionPaths.Equal(Path.GetDirectoryName(asset.FilePath), archive.Path)) continue;
                    if (!File.Exists(asset.FilePath)) _db.MarkAssetMissing(asset.Id);
                }
            }
            finally { _imports.Release(); }
            archive.ItemCount = _db.CountItems(archivePath: archive.Path);
            archive.LastScannedAtUtc = DateTimeOffset.UtcNow.ToString("o");
            archive.Status = "Available";
            _db.UpsertArchiveRoot(archive);
        }, ct).ConfigureAwait(false);
    }

    private static bool IsImage(string name) => new[] { ".jpg", ".jpeg", ".png", ".webp", ".tif", ".tiff", ".bmp", ".gif", ".avif", ".jp2", ".svg" }.Contains(Path.GetExtension(name).ToLowerInvariant());

    private async Task<CollectionItem?> ImportProviderFileAsync(string path, string title, string? artist = null,
        string? source = null, string? sourceUrl = null, string? license = null, CancellationToken ct = default)
    {
        string hash; long length;
        using (var stream = await MappedStorage.OpenReadAsync(path, ct))
        {
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[81920]; length = 0;
            int count;
            while ((count = await stream.ReadAsync(buffer, ct)) > 0) { hasher.AppendData(buffer, 0, count); length += count; }
            hash = Convert.ToHexString(hasher.GetHashAndReset()).ToLowerInvariant();
        }
        var existing = _db.GetItemByFilePath(path);
        if (existing is null && _db.IsExcluded(path, hash)) return null;
        var item = existing ?? new CollectionItem
        {
            Title = title,
            Artist = artist ?? "Autore locale",
            SourceName = source ?? "Archivio mappato",
            SourceUrl = sourceUrl ?? "",
            License = license ?? "",
            Assets = [new CollectionAsset { FilePath = path, IsPreferred = true, Role = "Original" }]
        };
        var asset = item.Assets.First(a => CollectionPaths.Equal(a.FilePath, path));
        asset.Sha256 = hash; asset.FileSizeBytes = length; asset.Status = "Available";
        try
        {
            using var stream = await MappedStorage.OpenReadAsync(path, ct);
            using var codec = SkiaSharp.SKCodec.Create(stream);
            if (codec is not null) { asset.Width = codec.Info.Width; asset.Height = codec.Info.Height; }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { LastError = ex.Message; }
        if (existing is null)
        {
            _db.UpsertItem(item);
            ApplyCurationTags(item.Id, title, source);
        }
        else _db.UpdateAsset(asset);
        return item;
    }

    private CollectionItem? ImportFileInternal(
        string filePath,
        string? explicitTitle = null,
        string? explicitArtist = null,
        string? sourceName = null,
        string? sourceUrl = null,
        string? license = null)
    {
        filePath = CollectionPaths.Canonical(filePath);
        var fileInfo = new FileInfo(filePath);
        if (!fileInfo.Exists) throw new FileNotFoundException("File non trovato", filePath);

        // Calcola hash SHA-256
        string sha256;
        using (var fs = fileInfo.OpenRead())
        {
            var hashBytes = SHA256.HashData(fs);
            sha256 = Convert.ToHexString(hashBytes).ToLowerInvariant();
        }

        var existing = _db.GetItemByFilePath(filePath);
        if (existing is null && _db.IsExcluded(filePath, sha256)) return null;

        // Leggi dimensioni immagine tramite Avalonia Bitmap
        int width = 0;
        int height = 0;
        try
        {
            using var imgStream = fileInfo.OpenRead();
            using var codec = SkiaSharp.SKCodec.Create(imgStream);
            if (codec is not null) { width = codec.Info.Width; height = codec.Info.Height; }
        }
        catch
        {
            // Fallback se il formato non è decodificabile
        }

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        var mime = ext switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".tif" or ".tiff" => "image/tiff",
            ".bmp" => "image/bmp",
            _ => "image/jpeg"
        };

        // Estrai titolo e artista dal nome del file se non forniti esplicitamente
        var (parsedArtist, parsedTitle) = InferArtistAndTitle(Path.GetFileNameWithoutExtension(filePath));
        var title = !string.IsNullOrWhiteSpace(explicitTitle) ? explicitTitle : parsedTitle;
        var artist = !string.IsNullOrWhiteSpace(explicitArtist) ? explicitArtist : parsedArtist;

        if (existing is not null)
        {
            var asset = existing.Assets.First(a => CollectionPaths.Equal(a.FilePath, filePath));
            asset.Sha256 = sha256; asset.FileSizeBytes = fileInfo.Length;
            asset.Width = width; asset.Height = height; asset.Status = "Available";
            _db.UpdateAsset(asset);
            return existing;
        }

        var item = new CollectionItem
        {
            Title = title,
            Artist = artist,
            SourceName = sourceName ?? "Archivio Locale",
            SourceUrl = sourceUrl ?? "",
            License = license ?? "",
            AcquiredAtUtc = fileInfo.CreationTimeUtc.ToString("o"),
            Assets =
            [
                new CollectionAsset
                {
                    FilePath = Path.GetFullPath(filePath),
                    MimeType = mime,
                    Width = width,
                    Height = height,
                    FileSizeBytes = fileInfo.Length,
                    Sha256 = sha256,
                    IsPreferred = true,
                    Role = "Original",
                    Status = "Available",
                    AddedAtUtc = DateTimeOffset.UtcNow.ToString("o")
                }
            ]
        };

        _db.UpsertItem(item);
        ApplyCurationTags(item.Id, title, sourceName);
        return item;
    }

    private static (string Artist, string Title) InferArtistAndTitle(string filename)
    {
        // Se il nome è tipo "Vincent van Gogh - Notte stellata"
        var clean = filename.Replace('_', ' ').Trim();
        var dashIndex = clean.IndexOf(" - ", StringComparison.Ordinal);
        if (dashIndex > 0)
        {
            var artistPart = clean[..dashIndex].Trim();
            var titlePart = clean[(dashIndex + 3)..].Trim();
            // Rimuovi eventuali suffissi d'asta o ID tipo (MeisterDrucke-11281)
            var parenIndex = titlePart.LastIndexOf('(');
            if (parenIndex > 3 && titlePart.EndsWith(')'))
            {
                titlePart = titlePart[..parenIndex].Trim();
            }
            return (artistPart, titlePart);
        }

        return ("Autore locale", clean);
    }

    // ----------------------------------------------------
    // QUERY RACCOLTA
    // ----------------------------------------------------

    public List<CollectionItem> GetItems(
        string? searchText = null,
        string? archivePath = null,
        string? collectionId = null,
        string? tag = null,
        int sizeFilterMode = 0,
        bool isTrash = false, int limit = -1, int offset = 0, int sortMode = 0,
        int smartFilterMode = 0, IReadOnlyCollection<string>? anyTags = null, bool includeSubfolders = true)
    {
        Initialize();
        return _db.QueryItems(searchText, archivePath, collectionId, tag, sizeFilterMode, isTrash, limit, offset, sortMode, smartFilterMode, anyTags, includeSubfolders);
    }

    public int CountDuplicates(string? archivePathPrefix = null)
    {
        Initialize();
        return _db.CountDuplicates(archivePathPrefix);
    }

    public List<DuplicateCandidate> GetDuplicates(string? archivePathPrefix = null)
    {
        Initialize();
        return _db.FindExactDuplicates(archivePathPrefix);
    }

    public void SetItemTrash(string itemId, bool isTrash)
    {
        Initialize();
        if (!isTrash) RestoreFiles(itemId);
        _db.SetItemTrash(itemId, isTrash);
        NotifyCollectionChanged();
    }

    public void DeletePermanently(string itemId, bool deletePhysicalFile = false)
    {
        Initialize();
        var item = _db.GetItem(itemId);
        if (item is null) return;
        // Keep the record and its recovery manifest if any file operation fails.
        if (deletePhysicalFile)
        {
            foreach (var asset in item.Assets)
            {
                if (CollectionPaths.IsProviderPath(asset.FilePath))
                    throw new InvalidOperationException("Per questo archivio rimuovere l'opera dal catalogo; l'eliminazione del documento si esegue nel gestore file.");
                if (_db.HasOtherReference(asset.FilePath, item.Id)) throw new IOException("Il file è utilizzato anche da un’altra scheda. Nessuna cancellazione eseguita.");
                if (File.Exists(asset.FilePath)) File.Delete(asset.FilePath);
                var trashDir = Path.GetDirectoryName(asset.FilePath);
                if (trashDir is not null && trashDir.Contains(".arturo-trash") && Directory.Exists(trashDir) && !Directory.EnumerateFileSystemEntries(trashDir).Any())
                {
                    try { Directory.Delete(trashDir); } catch { }
                }
            }
        }
        _db.RemoveFromCatalog(item);
        NotifyCollectionChanged();
    }

    public async Task EmptyCatalogTrashAsync(CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var batch = _db.QueryItems(isTrash: true, limit: 100);
                if (batch.Count == 0) break;
                foreach (var item in batch) { ct.ThrowIfCancellationRequested(); _db.RemoveFromCatalog(item); }
            }
        }, ct).ConfigureAwait(false);
        NotifyCollectionChanged();
    }

    public void ResolveDuplicate(CollectionItem keepItem, CollectionItem discardItem, bool deletePhysicalFile = false)
    {
        Initialize();
        _imports.Wait();
        var readers = new List<Stream>();
        try
        {
            var keep = _db.GetItem(keepItem.Id) ?? throw new InvalidOperationException("Opera da conservare non più presente.");
            var discard = _db.GetItem(discardItem.Id) ?? throw new InvalidOperationException("Opera da scartare non più presente.");
            if (keep.Id == discard.Id || keep.IsTrash || discard.IsTrash || keep.Assets.Count == 0 || discard.Assets.Count == 0)
                throw new InvalidOperationException("Selezione non valida. Aggiornare i duplicati.");
            var keepHashes = new HashSet<string>();
            foreach (var asset in keep.Assets)
            {
                var stream = OpenVerifiedFile(asset.FilePath, false);
                readers.Add(stream);
                var hash = Convert.ToHexString(SHA256.HashData(stream));
                keepHashes.Add(hash);
                asset.Sha256 = hash.ToLowerInvariant();
            }
            foreach (var asset in discard.Assets)
            {
                var canonical = CollectionPaths.Canonical(asset.FilePath);
                if (keep.Assets.Any(a => CollectionPaths.Equal(CollectionPaths.Canonical(a.FilePath), canonical) ||
                    (OperatingSystem.IsMacOS() && string.Equals(CollectionPaths.Canonical(a.FilePath), canonical, StringComparison.OrdinalIgnoreCase))))
                    throw new InvalidOperationException("I percorsi indicano lo stesso file: nessuna copia è stata rimossa.");
                var stream = OpenVerifiedFile(asset.FilePath, true);
                readers.Add(stream);
                var hash = Convert.ToHexString(SHA256.HashData(stream));
                asset.Sha256 = hash.ToLowerInvariant();
                if (!keepHashes.Contains(hash))
                    throw new InvalidOperationException("I file sono cambiati o contengono varianti diverse. Ripetere la scansione prima del confronto.");
            }
            if (deletePhysicalFile && discard.Assets.Any(a => CollectionPaths.IsProviderPath(a.FilePath)))
                throw new InvalidOperationException("Per questo archivio usare il cestino del catalogo, senza spostare il documento.");
            foreach (var asset in keep.Assets.Concat(discard.Assets)) _db.UpdateAsset(asset);
            // Both records retain notes, provenance and variants. Only additive metadata is merged.
            foreach (var tag in discard.Tags) _db.AddTagToItem(keep.Id, tag);
            foreach (var col in discard.CollectionIds) _db.AddItemToCollection(col, keep.Id);

            // Rilascia i reader di file prima dello spostamento fisico nel cestino
            foreach (var reader in readers) reader.Dispose();
            readers.Clear();

            if (deletePhysicalFile) MoveToRecoveryTrash(discard);
            _db.SetItemTrash(discard.Id, true);
            _db.SaveDuplicateDecision(keep.Id, discard.Id, "Resolved");
        }
        finally
        {
            foreach (var reader in readers) reader.Dispose();
            readers.Clear();
            _imports.Release();
            NotifyCollectionChanged();
        }
    }

    private static Stream OpenVerifiedFile(string path, bool allowMove) => CollectionPaths.IsProviderPath(path)
        ? Task.Run(() => MappedStorage.OpenReadAsync(path)).GetAwaiter().GetResult()
        : new FileStream(path, FileMode.Open, FileAccess.Read, allowMove ? FileShare.Read | FileShare.Delete : FileShare.Read);

    private void MoveToRecoveryTrash(CollectionItem item)
    {
        // A durable intent precedes each move. The original path remains available for recovery after a crash.
        _db.SetItemTrash(item.Id, true);
        item.IsTrash = true; item.TrashAtUtc = DateTimeOffset.UtcNow.ToString("o");
        foreach (var asset in item.Assets)
        {
            if (CollectionPaths.IsProviderPath(asset.FilePath))
                throw new InvalidOperationException("Per questo archivio usare il cestino del catalogo, senza spostare il documento.");
            var original = asset.FilePath;
            var folder = Path.Combine(Path.GetDirectoryName(original)!, ".arturo-trash", item.Id);
            Directory.CreateDirectory(folder);
            if (OperatingSystem.IsWindows()) File.SetAttributes(Path.GetDirectoryName(folder)!, File.GetAttributes(Path.GetDirectoryName(folder)!) | FileAttributes.Hidden);
            var destination = Path.Combine(folder, asset.Id + Path.GetExtension(original));
            _db.RecordTrashFile(asset.Id, item.Id, original, destination, asset.Sha256);
            File.Move(original, destination, overwrite: true);
            asset.FilePath = destination;
            _db.UpdateAsset(asset);
        }
    }

    private void RestoreFiles(string itemId)
    {
        var item = _db.GetItem(itemId);
        if (item is null) return;
        foreach (var record in _db.GetTrashFiles(itemId))
        {
            var asset = item.Assets.FirstOrDefault(a => a.Id == record.AssetId);
            if (asset is null) continue;
            if (File.Exists(record.TrashPath))
            {
                if (File.Exists(record.OriginalPath)) throw new IOException("La posizione originale è occupata; nessun file è stato sovrascritto.");
                Directory.CreateDirectory(Path.GetDirectoryName(record.OriginalPath)!);
                File.Move(record.TrashPath, record.OriginalPath, false);
            }
            else if (!File.Exists(record.OriginalPath)) throw new FileNotFoundException("File da ripristinare non trovato.", record.TrashPath);
            asset.FilePath = record.OriginalPath;
            asset.Status = "Available";
            _db.UpdateAsset(asset);
            _db.ClearTrashFile(asset.Id);
        }
    }

    // ----------------------------------------------------
    // TAG E COLLEZIONI
    // ----------------------------------------------------

    public List<CollectionTag> GetTags(string? archivePath = null, bool includeSubfolders = true)
    {
        Initialize();
        return _db.GetAllTags(archivePath, includeSubfolders);
    }

    public void AddTag(string itemId, string tag)
    {
        Initialize();
        _db.AddTagToItem(itemId, tag);
        NotifyCollectionChanged();
    }

    public void RemoveTag(string itemId, string tag)
    {
        Initialize();
        _db.RemoveTagFromItem(itemId, tag);
        NotifyCollectionChanged();
    }

    public void ApplyCurationTags(string itemId, string title, string? provider = null)
    {
        var category = ArtworkCurationClassifier.Classify(title, provider);
        if (category == ArtworkCurationCategory.DocumentaryPhoto)
        {
            _db.AddTagToItem(itemId, "da-vagliare");
        }
        else if (category == ArtworkCurationCategory.StudyOrSketch)
        {
            _db.AddTagToItem(itemId, "studio");
        }
    }

    public int AutoTagCurationForItems(IEnumerable<CollectionItem>? items = null)
    {
        Initialize();
        int tagged = 0;
        if (items is not null)
        {
            foreach (var item in items)
            {
                var category = ArtworkCurationClassifier.Classify(item.Title, item.SourceName);
                if (category == ArtworkCurationCategory.DocumentaryPhoto)
                {
                    if (!item.Tags.Contains("da-vagliare", StringComparer.OrdinalIgnoreCase))
                    {
                        _db.AddTagToItem(item.Id, "da-vagliare");
                        tagged++;
                    }
                }
                else if (category == ArtworkCurationCategory.StudyOrSketch)
                {
                    if (!item.Tags.Contains("studio", StringComparer.OrdinalIgnoreCase))
                    {
                        _db.AddTagToItem(item.Id, "studio");
                        tagged++;
                    }
                }
            }
        }
        else
        {
            var summaries = _db.GetItemCurationSummaries();
            foreach (var (id, title, sourceName, hasVagliare, hasStudio) in summaries)
            {
                var category = ArtworkCurationClassifier.Classify(title, sourceName);
                if (category == ArtworkCurationCategory.DocumentaryPhoto && !hasVagliare)
                {
                    _db.AddTagToItem(id, "da-vagliare");
                    tagged++;
                }
                else if (category == ArtworkCurationCategory.StudyOrSketch && !hasStudio)
                {
                    _db.AddTagToItem(id, "studio");
                    tagged++;
                }
            }
        }
        if (tagged > 0)
        {
            NotifyCollectionChanged();
        }
        return tagged;
    }

    public List<CollectionGroup> GetCollections()
    {
        Initialize();
        return _db.GetAllCollections();
    }

    public CollectionGroup CreateCollection(string name, string description = "")
    {
        Initialize();
        var group = new CollectionGroup
        {
            Name = name.Trim(),
            Description = description.Trim()
        };
        _db.UpsertCollection(group);
        NotifyCollectionChanged();
        return group;
    }

    public void DeleteCollection(string collectionId)
    {
        Initialize();
        _db.DeleteCollection(collectionId);
        NotifyCollectionChanged();
    }

    public void RenameCollection(string collectionId, string newName)
    {
        Initialize();
        var existing = _db.GetAllCollections().FirstOrDefault(c => c.Id == collectionId);
        if (existing != null && !string.IsNullOrWhiteSpace(newName))
        {
            existing.Name = newName.Trim();
            _db.UpsertCollection(existing);
            NotifyCollectionChanged();
        }
    }

    public void ToggleItemCollection(string collectionId, string itemId, bool addToCollection)
    {
        Initialize();
        if (addToCollection)
            _db.AddItemToCollection(collectionId, itemId);
        else
            _db.RemoveItemFromCollection(collectionId, itemId);

        NotifyCollectionChanged();
    }

    public void AddTagToItems(IEnumerable<string> itemIds, string tag)
    {
        Initialize();
        if (string.IsNullOrWhiteSpace(tag)) return;
        var trimmed = tag.Trim();
        foreach (var id in itemIds)
        {
            _db.AddTagToItem(id, trimmed);
        }
        NotifyCollectionChanged();
    }

    public void RemoveTagFromItems(IEnumerable<string> itemIds, string tag)
    {
        Initialize();
        if (string.IsNullOrWhiteSpace(tag)) return;
        var trimmed = tag.Trim();
        foreach (var id in itemIds)
        {
            _db.RemoveTagFromItem(id, trimmed);
        }
        NotifyCollectionChanged();
    }

    public void AddItemsToCollection(string collectionId, IEnumerable<string> itemIds)
    {
        Initialize();
        if (string.IsNullOrWhiteSpace(collectionId)) return;
        foreach (var id in itemIds)
        {
            _db.AddItemToCollection(collectionId, id);
        }
        NotifyCollectionChanged();
    }

    public void SetItemsTrash(IEnumerable<string> itemIds, bool isTrash)
    {
        Initialize();
        foreach (var id in itemIds)
        {
            SetItemTrash(id, isTrash);
        }
        NotifyCollectionChanged();
    }

    public void DeletePermanentlyMultiple(IEnumerable<string> itemIds, bool deletePhysicalFiles)
    {
        Initialize();
        foreach (var id in itemIds.ToList())
        {
            try
            {
                DeletePermanently(id, deletePhysicalFiles);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }
        }
        NotifyCollectionChanged();
    }

    public void NotifyCollectionChanged()
    {
        CollectionChanged?.Invoke(this, EventArgs.Empty);
    }
}
