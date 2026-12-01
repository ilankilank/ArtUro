using System.Diagnostics;
using System.Text;
using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Persistence;
using AtelierIndexDesktop.Collection.Services;

namespace AtelierIndexDesktop.Services;

internal enum RepertorySyncPhase
{
    Idle,
    Phase1Fetching,
    Phase2Downloading,
    Completed,
    Cancelled,
    Failed
}

internal enum SyncItemCategory
{
    NewArtwork,
    UpgradeHd,
    AlreadyPresent
}

internal record RepertoryItemResult(
    Artwork Artwork,
    SyncItemCategory Category,
    string StatusReason,
    string? LocalFilePath,
    int LocalResolution = 0,
    int OnlineResolution = 0
);

internal record RepertoryCategorizationResult(
    List<(Artwork Artwork, string Folder)> ToDownload,
    List<RepertoryItemResult> CategorizedItems,
    int SkippedAlreadyPresentCount,
    int UpgradeHdCount,
    int NewArtworkCount
);

internal record RepertoryProgressState(
    RepertorySyncPhase Phase,
    string ArtistName,
    string TargetFolder,
    int DiscoveredCount,
    int TotalToDownload,
    int CompletedDownloads,
    int FailedDownloads,
    int SkippedAlreadyPresent,
    int UpgradeHdCount,
    string StatusMessage,
    string? CatalogPath = null,
    double ProgressPercent = 0.0
);

internal class RepertorySyncManager
{
    public static RepertorySyncManager Instance { get; } = new();

    private readonly object _gate = new();
    private RepertoryProgressState? _currentState;
    private CancellationTokenSource? _syncCts;
    private readonly Dictionary<string, RepertoryItemResult> _categorizedItems = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<Guid> _trackedQueueItemIds = new();
    private bool _isListeningToQueue;

    public RepertoryProgressState? CurrentState
    {
        get { lock (_gate) return _currentState; }
    }

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _currentState is not null &&
                       (_currentState.Phase == RepertorySyncPhase.Phase1Fetching ||
                        _currentState.Phase == RepertorySyncPhase.Phase2Downloading);
            }
        }
    }

    public bool IsPaused => DownloadQueueManager.IsPaused;

    public event EventHandler<RepertoryProgressState>? ProgressChanged;

    // ----------------------------------------------------
    // 1. RISOLUZIONE E RICONOSCIMENTO SOTTOCARTELLA AUTORE
    // ----------------------------------------------------

    public static string ResolveArtistDirectory(string baseDownloadFolder, string artistName)
    {
        if (string.IsNullOrWhiteSpace(baseDownloadFolder))
        {
            baseDownloadFolder = SettingsStore.ResolveDefaultDownloadFolder();
        }

        var cleanArtist = MarkdownLibraryParser.ToTitleCase(
            artistName.Contains(',') ? HybridCommonsClient.InvertCommaName(artistName) : artistName);

        var normalizedClean = MarkdownLibraryParser.Normalize(cleanArtist);

        if (Directory.Exists(baseDownloadFolder))
        {
            try
            {
                var subdirs = Directory.GetDirectories(baseDownloadFolder);
                foreach (var dir in subdirs)
                {
                    var dirName = Path.GetFileName(dir);
                    if (string.Equals(dirName, cleanArtist, StringComparison.OrdinalIgnoreCase))
                        return dir;

                    var inverted = dirName.Contains(',') ? HybridCommonsClient.InvertCommaName(dirName) : dirName;
                    if (string.Equals(inverted, cleanArtist, StringComparison.OrdinalIgnoreCase))
                        return dir;

                    if (MarkdownLibraryParser.Normalize(dirName) == normalizedClean)
                        return dir;
                }
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Errore scansione sottocartelle repertorio: {ex.Message}");
            }
        }

        var safeName = SafeDirectoryName(cleanArtist);
        var targetPath = Path.Combine(baseDownloadFolder, safeName);
        Directory.CreateDirectory(targetPath);
        return targetPath;
    }

    public static string SafeDirectoryName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        var trimmed = clean.Trim(' ', '.');
        return string.IsNullOrWhiteSpace(trimmed) ? "Artista" : trimmed;
    }

    // ----------------------------------------------------
    // 2. DEDUPLICAZIONE SMART E RILEVAMENTO UPGRADE HD
    // ----------------------------------------------------

    public static int WorkTitleMatchScore(string candidateTitle, string requestedTitle)
    {
        var candidate = MarkdownLibraryParser.Normalize(candidateTitle);
        var requested = MarkdownLibraryParser.Normalize(requestedTitle);
        if (candidate.Length == 0 || requested.Length == 0) return 0;
        if (candidate.Equals(requested, StringComparison.Ordinal)) return 1000;
        if (candidate.Contains(requested, StringComparison.Ordinal)) return 900;
        if (requested.Length >= 8 && requested.Contains(candidate, StringComparison.Ordinal)) return 760;

        var ignored = new HashSet<string>(StringComparer.Ordinal)
        {
            "a", "al", "alla", "and", "con", "da", "de", "del", "della", "di", "e", "in", "la", "le", "of", "the", "un", "una"
        };
        var terms = requested.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(term => term.Length >= 2 && !ignored.Contains(term))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (terms.Count == 0) return 0;
        var matched = terms.Count(term => candidate.Contains(term, StringComparison.Ordinal));
        var coverage = matched / (double)terms.Count;
        if (coverage >= 0.999) return 720 + Math.Min(80, matched * 10);
        if (terms.Count >= 3 && coverage >= 0.67) return 480 + (int)(coverage * 100);
        return 0;
    }

    public static RepertoryCategorizationResult CategorizeArtworks(
        string artistName,
        string artistFolder,
        IReadOnlyList<Artwork> onlineArtworks,
        IReadOnlyList<CollectionItem>? localCollectionItems = null)
    {
        if (localCollectionItems is null)
        {
            try
            {
                localCollectionItems = CollectionDatabase.Instance.GetItemsByArtistNormalized(artistName);
            }
            catch
            {
                localCollectionItems = [];
            }
        }

        var localDiskFiles = new List<string>();
        if (Directory.Exists(artistFolder))
        {
            try
            {
                localDiskFiles = Directory.EnumerateFiles(artistFolder, "*.*", SearchOption.TopDirectoryOnly)
                    .Where(f => !f.EndsWith(".arturo-part", StringComparison.OrdinalIgnoreCase) &&
                                !f.EndsWith(".md", StringComparison.OrdinalIgnoreCase) &&
                                !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    .ToList();
            }
            catch { }
        }

        var toDownload = new List<(Artwork Artwork, string Folder)>();
        var categorized = new List<RepertoryItemResult>();
        int skippedCount = 0;
        int upgradeCount = 0;
        int newCount = 0;

        // Deduplicazione preliminare dell'elenco online per evitare duplicati online identici
        var uniqueOnline = new Dictionary<string, Artwork>(StringComparer.OrdinalIgnoreCase);
        foreach (var art in onlineArtworks)
        {
            var key = !string.IsNullOrWhiteSpace(art.OriginalUrl)
                ? art.OriginalUrl
                : $"{MarkdownLibraryParser.Normalize(art.Title)}_{art.Width}x{art.Height}";

            if (!uniqueOnline.TryGetValue(key, out var existing) ||
                (Math.Max(art.Width, art.Height) > Math.Max(existing.Width, existing.Height)))
            {
                uniqueOnline[key] = art;
            }
        }

        foreach (var online in uniqueOnline.Values)
        {
            var onlineRes = Math.Max(online.Width, online.Height);

            // 1. Cerca corrispondenza nella Raccolta
            CollectionItem? matchedItem = null;
            CollectionAsset? matchedAsset = null;

            // Per URL originale / scheda
            matchedItem = localCollectionItems.FirstOrDefault(c =>
                (!string.IsNullOrWhiteSpace(c.SourceUrl) && c.SourceUrl.Equals(online.SourceUrl, StringComparison.OrdinalIgnoreCase)) ||
                (!string.IsNullOrWhiteSpace(c.ExternalId) && c.ExternalId.Equals(online.OriginalUrl, StringComparison.OrdinalIgnoreCase)));

            // Per corrispondenza del titolo
            if (matchedItem is null)
            {
                int bestScore = 0;
                foreach (var item in localCollectionItems)
                {
                    var score = WorkTitleMatchScore(item.Title, online.Title);
                    if (score >= 500 && score > bestScore)
                    {
                        bestScore = score;
                        matchedItem = item;
                    }
                }
            }

            int localRes = 0;
            string? localFilePath = null;

            if (matchedItem is not null)
            {
                foreach (var asset in matchedItem.Assets)
                {
                    var res = Math.Max(asset.Width, asset.Height);
                    if (res > localRes)
                    {
                        localRes = res;
                        matchedAsset = asset;
                    }
                }
                if (matchedAsset is not null && File.Exists(matchedAsset.FilePath))
                {
                    localFilePath = matchedAsset.FilePath;
                }
            }

            // 2. Se non trovato in DB, cerca nei file su disco della cartella autore
            if (localFilePath is null && localDiskFiles.Count > 0)
            {
                foreach (var file in localDiskFiles)
                {
                    var fileNameNoExt = Path.GetFileNameWithoutExtension(file);
                    if (WorkTitleMatchScore(fileNameNoExt, online.Title) >= 500)
                    {
                        localFilePath = file;
                        if (localRes == 0)
                        {
                            try
                            {
                                var fi = new FileInfo(file);
                                if (fi.Length > 0)
                                {
                                    // Stima minima risoluzione basata su file size se non indicizzata
                                    localRes = fi.Length > 2_000_000 ? 3000 : (fi.Length > 500_000 ? 1500 : 800);
                                }
                            }
                            catch { }
                        }
                        break;
                    }
                }
            }

            // 3. Valutazione Categoria (Già presente, Upgrade HD, Nuova Opera)
            if (localRes > 0 || !string.IsNullOrWhiteSpace(localFilePath))
            {
                // Confronto risoluzioni: online è nettamente migliore?
                var isUpgrade = online.CanDownload &&
                                (onlineRes >= localRes + 150 || (localRes > 0 && onlineRes >= (int)(localRes * 1.15)));

                if (isUpgrade)
                {
                    upgradeCount++;
                    var reason = $"⬆️ Upgrade HD ({localRes:N0}px → {onlineRes:N0}px)";
                    var result = new RepertoryItemResult(online, SyncItemCategory.UpgradeHd, reason, localFilePath, localRes, onlineRes);
                    categorized.Add(result);
                    toDownload.Add((online, artistFolder));
                }
                else
                {
                    skippedCount++;
                    var reason = $"✓ Già presente in alta risoluzione ({localRes:N0}px)";
                    var result = new RepertoryItemResult(online, SyncItemCategory.AlreadyPresent, reason, localFilePath, localRes, onlineRes);
                    categorized.Add(result);
                }
            }
            else
            {
                // Nuova opera mai vista
                if (online.CanDownload)
                {
                    newCount++;
                    var reason = "Nuova opera inedita";
                    var result = new RepertoryItemResult(online, SyncItemCategory.NewArtwork, reason, null, 0, onlineRes);
                    categorized.Add(result);
                    toDownload.Add((online, artistFolder));
                }
                else
                {
                    skippedCount++;
                    var reason = "Consultabile online alla fonte";
                    var result = new RepertoryItemResult(online, SyncItemCategory.AlreadyPresent, reason, null, 0, onlineRes);
                    categorized.Add(result);
                }
            }
        }

        return new RepertoryCategorizationResult(toDownload, categorized, skippedCount, upgradeCount, newCount);
    }

    // ----------------------------------------------------
    // 3. GESTIONE STATO E CICLO DI SINCRONIZZAZIONE
    // ----------------------------------------------------

    public bool TryGetItemStatus(Artwork artwork, out SyncItemCategory category, out string reason)
    {
        lock (_gate)
        {
            var key1 = artwork.OriginalUrl;
            var key2 = $"{MarkdownLibraryParser.Normalize(artwork.Title)}_{artwork.Width}x{artwork.Height}";

            if ((!string.IsNullOrWhiteSpace(key1) && _categorizedItems.TryGetValue(key1, out var res)) ||
                _categorizedItems.TryGetValue(key2, out res) ||
                _categorizedItems.TryGetValue(artwork.Title, out res))
            {
                category = res.Category;
                reason = res.StatusReason;
                return true;
            }

            category = SyncItemCategory.NewArtwork;
            reason = string.Empty;
            return false;
        }
    }

    public void StartPhase1(string artistName, string baseDownloadFolder)
    {
        lock (_gate)
        {
            _syncCts?.Cancel();
            _syncCts = new CancellationTokenSource();
            _categorizedItems.Clear();
            _trackedQueueItemIds.Clear();

            var targetFolder = ResolveArtistDirectory(baseDownloadFolder, artistName);

            _currentState = new RepertoryProgressState(
                Phase: RepertorySyncPhase.Phase1Fetching,
                ArtistName: artistName,
                TargetFolder: targetFolder,
                DiscoveredCount: 0,
                TotalToDownload: 0,
                CompletedDownloads: 0,
                FailedDownloads: 0,
                SkippedAlreadyPresent: 0,
                UpgradeHdCount: 0,
                StatusMessage: $"Fase 1/2: Scansione fonti in corso per «{artistName}»…",
                ProgressPercent: 0.0
            );
        }
        PublishState();
    }

    public void ReportPhase1Progress(int discoveredCount)
    {
        lock (_gate)
        {
            if (_currentState is null || _currentState.Phase != RepertorySyncPhase.Phase1Fetching) return;
            _currentState = _currentState with
            {
                DiscoveredCount = discoveredCount,
                StatusMessage = $"Fase 1/2: Scansione fonti in corso… {discoveredCount:N0} opere individuate"
            };
        }
        PublishState();
    }

    public void StartPhase2(string artistName, string baseDownloadFolder, IReadOnlyList<Artwork> discoveredArtworks)
    {
        lock (_gate)
        {
            var targetFolder = ResolveArtistDirectory(baseDownloadFolder, artistName);
            var categorization = CategorizeArtworks(artistName, targetFolder, discoveredArtworks);

            _categorizedItems.Clear();
            foreach (var item in categorization.CategorizedItems)
            {
                if (!string.IsNullOrWhiteSpace(item.Artwork.OriginalUrl))
                    _categorizedItems[item.Artwork.OriginalUrl] = item;
                _categorizedItems[$"{MarkdownLibraryParser.Normalize(item.Artwork.Title)}_{item.Artwork.Width}x{item.Artwork.Height}"] = item;
                _categorizedItems[item.Artwork.Title] = item;
            }

            var catalogItems = categorization.CategorizedItems.Select(i => (i.Artwork, i.StatusReason, i.LocalFilePath)).ToList();
            var catalogPath = MonographicCatalogGenerator.GenerateCatalog(artistName, targetFolder, catalogItems, DateTimeOffset.UtcNow);

            if (categorization.ToDownload.Count == 0)
            {
                // Nessuna opera da scaricare: tutte già presenti
                _currentState = new RepertoryProgressState(
                    Phase: RepertorySyncPhase.Completed,
                    ArtistName: artistName,
                    TargetFolder: targetFolder,
                    DiscoveredCount: discoveredArtworks.Count,
                    TotalToDownload: 0,
                    CompletedDownloads: 0,
                    FailedDownloads: 0,
                    SkippedAlreadyPresent: categorization.SkippedAlreadyPresentCount,
                    UpgradeHdCount: 0,
                    StatusMessage: $"✓ Tutte le {discoveredArtworks.Count:N0} opere censite sono già presenti nella Raccolta · Generato Catalogo Monografico",
                    CatalogPath: catalogPath,
                    ProgressPercent: 100.0
                );
            }
            else
            {
                // Accodamento in batch
                var enqueued = DownloadQueueManager.EnqueueBatch(categorization.ToDownload);
                _trackedQueueItemIds.Clear();
                foreach (var eq in enqueued)
                {
                    _trackedQueueItemIds.Add(eq.Id);
                }

                _currentState = new RepertoryProgressState(
                    Phase: RepertorySyncPhase.Phase2Downloading,
                    ArtistName: artistName,
                    TargetFolder: targetFolder,
                    DiscoveredCount: discoveredArtworks.Count,
                    TotalToDownload: categorization.ToDownload.Count,
                    CompletedDownloads: 0,
                    FailedDownloads: 0,
                    SkippedAlreadyPresent: categorization.SkippedAlreadyPresentCount,
                    UpgradeHdCount: categorization.UpgradeHdCount,
                    StatusMessage: $"Fase 2/2: Download completo in corso… 0/{categorization.ToDownload.Count:N0} (0%) · {categorization.SkippedAlreadyPresentCount:N0} già presenti · {categorization.UpgradeHdCount:N0} upgrade HD",
                    CatalogPath: catalogPath,
                    ProgressPercent: 0.0
                );

                EnsureQueueListener();
            }
        }
        PublishState();
    }

    public async Task<RepertoryProgressState> ExecuteSyncAsync(
        string artistName,
        string baseDownloadFolder,
        IReadOnlyList<Artwork> onlineArtworks,
        IReadOnlyList<CollectionItem>? localItems = null,
        bool waitForDownloads = true,
        CancellationToken ct = default)
    {
        var targetFolder = ResolveArtistDirectory(baseDownloadFolder, artistName);
        var categorization = CategorizeArtworks(artistName, targetFolder, onlineArtworks, localItems);

        lock (_gate)
        {
            _categorizedItems.Clear();
            foreach (var item in categorization.CategorizedItems)
            {
                if (!string.IsNullOrWhiteSpace(item.Artwork.OriginalUrl))
                    _categorizedItems[item.Artwork.OriginalUrl] = item;
                _categorizedItems[$"{MarkdownLibraryParser.Normalize(item.Artwork.Title)}_{item.Artwork.Width}x{item.Artwork.Height}"] = item;
                _categorizedItems[item.Artwork.Title] = item;
            }
        }

        if (categorization.ToDownload.Count == 0)
        {
            var catalogItems = categorization.CategorizedItems.Select(i => (i.Artwork, i.StatusReason, i.LocalFilePath)).ToList();
            var catalogPath = MonographicCatalogGenerator.GenerateCatalog(artistName, targetFolder, catalogItems, DateTimeOffset.UtcNow);

            var state = new RepertoryProgressState(
                Phase: RepertorySyncPhase.Completed,
                ArtistName: artistName,
                TargetFolder: targetFolder,
                DiscoveredCount: onlineArtworks.Count,
                TotalToDownload: 0,
                CompletedDownloads: 0,
                FailedDownloads: 0,
                SkippedAlreadyPresent: categorization.SkippedAlreadyPresentCount,
                UpgradeHdCount: 0,
                StatusMessage: $"✓ Tutte le {onlineArtworks.Count:N0} opere censite sono già presenti nella Raccolta · Generato Catalogo Monografico",
                CatalogPath: catalogPath,
                ProgressPercent: 100.0
            );

            lock (_gate) _currentState = state;
            PublishState();
            return state;
        }

        var enqueued = DownloadQueueManager.EnqueueBatch(categorization.ToDownload);
        var trackedIds = new HashSet<Guid>(enqueued.Select(i => i.Id));

        if (waitForDownloads)
        {
            while (!ct.IsCancellationRequested)
            {
                var snap = DownloadQueueManager.Snapshot().Where(i => trackedIds.Contains(i.Id)).ToList();
                var completed = snap.Count(i => i.Status == DownloadQueueStatus.Completed);
                var failed = snap.Count(i => i.Status == DownloadQueueStatus.Failed);

                if (completed + failed >= enqueued.Count)
                    break;

                await Task.Delay(150, ct);
            }
        }

        // Generazione catalogo finale con percorsi aggiornati
        var snapshot = DownloadQueueManager.Snapshot();
        var finalCatalogItems = categorization.CategorizedItems.Select(item =>
        {
            var finalPath = item.LocalFilePath;
            var qItem = snapshot.FirstOrDefault(q =>
                trackedIds.Contains(q.Id) &&
                q.OriginalUrl == item.Artwork.OriginalUrl &&
                q.Status == DownloadQueueStatus.Completed);

            if (qItem is not null && File.Exists(qItem.Destination))
            {
                finalPath = qItem.Destination;
            }

            return (item.Artwork, item.StatusReason, finalPath);
        }).ToList();

        var finalCatalogPath = MonographicCatalogGenerator.GenerateCatalog(artistName, targetFolder, finalCatalogItems, DateTimeOffset.UtcNow);

        var finalState = new RepertoryProgressState(
            Phase: RepertorySyncPhase.Completed,
            ArtistName: artistName,
            TargetFolder: targetFolder,
            DiscoveredCount: onlineArtworks.Count,
            TotalToDownload: categorization.ToDownload.Count,
            CompletedDownloads: snapshot.Count(i => trackedIds.Contains(i.Id) && i.Status == DownloadQueueStatus.Completed),
            FailedDownloads: snapshot.Count(i => trackedIds.Contains(i.Id) && i.Status == DownloadQueueStatus.Failed),
            SkippedAlreadyPresent: categorization.SkippedAlreadyPresentCount,
            UpgradeHdCount: categorization.UpgradeHdCount,
            StatusMessage: $"✓ Repertorio completato: archiviate opere in {Path.GetFileName(targetFolder)} · Generato Catalogo Monografico",
            CatalogPath: finalCatalogPath,
            ProgressPercent: 100.0
        );

        lock (_gate) _currentState = finalState;
        PublishState();
        return finalState;
    }

    private void EnsureQueueListener()
    {
        if (_isListeningToQueue) return;
        _isListeningToQueue = true;
        DownloadQueueManager.QueueChanged += OnQueueChanged;
    }

    private void OnQueueChanged(object? sender, EventArgs e)
    {
        bool finish = false;
        RepertoryProgressState? stateToPublish = null;

        lock (_gate)
        {
            if (_currentState is null || _currentState.Phase != RepertorySyncPhase.Phase2Downloading) return;

            var snapshot = DownloadQueueManager.Snapshot();
            var relevant = snapshot.Where(i => _trackedQueueItemIds.Contains(i.Id)).ToList();
            if (relevant.Count == 0 && _currentState.TotalToDownload > 0) return;

            var completed = relevant.Count(i => i.Status == DownloadQueueStatus.Completed);
            var failed = relevant.Count(i => i.Status == DownloadQueueStatus.Failed);
            var total = _currentState.TotalToDownload;
            var pct = total > 0 ? (completed + failed) / (double)total * 100.0 : 100.0;

            if (completed + failed >= total)
            {
                finish = true;
                var catalogItems = _categorizedItems.Values.Select(item =>
                {
                    var finalPath = item.LocalFilePath;
                    var qItem = relevant.FirstOrDefault(q => q.OriginalUrl == item.Artwork.OriginalUrl && q.Status == DownloadQueueStatus.Completed);
                    if (qItem is not null && File.Exists(qItem.Destination)) finalPath = qItem.Destination;
                    return (item.Artwork, item.StatusReason, finalPath);
                }).ToList();

                var catalogPath = MonographicCatalogGenerator.GenerateCatalog(
                    _currentState.ArtistName,
                    _currentState.TargetFolder,
                    catalogItems,
                    DateTimeOffset.UtcNow);

                _currentState = _currentState with
                {
                    Phase = RepertorySyncPhase.Completed,
                    CompletedDownloads = completed,
                    FailedDownloads = failed,
                    ProgressPercent = 100.0,
                    StatusMessage = $"✓ Repertorio completato: {completed:N0} opere scaricate in /{Path.GetFileName(_currentState.TargetFolder)}/ · Generato Catalogo Monografico",
                    CatalogPath = catalogPath
                };
            }
            else
            {
                var isPaused = DownloadQueueManager.IsPaused;
                var pauseText = isPaused ? " [IN PAUSA]" : "";
                _currentState = _currentState with
                {
                    CompletedDownloads = completed,
                    FailedDownloads = failed,
                    ProgressPercent = Math.Min(99.0, pct),
                    StatusMessage = $"Fase 2/2: Scaricamento massivo{pauseText}… {completed}/{total:N0} ({pct:0}%) · {_currentState.SkippedAlreadyPresent:N0} già presenti · {_currentState.UpgradeHdCount:N0} upgrade HD"
                };
            }

            stateToPublish = _currentState;
        }

        if (finish)
        {
            DownloadQueueManager.QueueChanged -= OnQueueChanged;
            _isListeningToQueue = false;
        }

        if (stateToPublish is not null)
        {
            ProgressChanged?.Invoke(this, stateToPublish);
        }
    }

    public void Pause()
    {
        DownloadQueueManager.Pause();
        lock (_gate)
        {
            if (_currentState is { Phase: RepertorySyncPhase.Phase2Downloading })
            {
                _currentState = _currentState with
                {
                    StatusMessage = $"Fase 2/2: Scaricamento massivo [IN PAUSA]… {_currentState.CompletedDownloads}/{_currentState.TotalToDownload:N0} ({_currentState.ProgressPercent:0}%)"
                };
            }
        }
        PublishState();
    }

    public void Resume()
    {
        DownloadQueueManager.Resume();
        lock (_gate)
        {
            if (_currentState is { Phase: RepertorySyncPhase.Phase2Downloading })
            {
                _currentState = _currentState with
                {
                    StatusMessage = $"Fase 2/2: Scaricamento massivo… {_currentState.CompletedDownloads}/{_currentState.TotalToDownload:N0} ({_currentState.ProgressPercent:0}%)"
                };
            }
        }
        PublishState();
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _syncCts?.Cancel();
            if (_currentState is not null)
            {
                _currentState = _currentState with
                {
                    Phase = RepertorySyncPhase.Cancelled,
                    StatusMessage = "Sincronizzazione repertorio interrotta dall'utente."
                };
            }
        }
        PublishState();
    }

    public void Reset()
    {
        lock (_gate)
        {
            _currentState = null;
            _categorizedItems.Clear();
            _trackedQueueItemIds.Clear();
        }
        PublishState();
    }

    private void PublishState()
    {
        RepertoryProgressState? state;
        lock (_gate) state = _currentState;
        if (state is not null)
        {
            ProgressChanged?.Invoke(this, state);
        }
    }
}
