using System.Text.Json.Serialization;

namespace AtelierIndexDesktop.Collection.Models;

public sealed class CollectionItem
{
    // Open the exact downloaded asset even while background indexing is still running,
    // or when another variant of the same work is marked as preferred in the collection.
    internal static CollectionItem FromDownload(DownloadQueueItem download) => new()
    {
        Title = download.Title,
        Artist = download.Artist,
        Assets = [new CollectionAsset { FilePath = download.Destination }]
    };

    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Title { get; set; } = string.Empty;
    public string Artist { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string ExternalId { get; set; } = string.Empty;
    public string SourceName { get; set; } = string.Empty;
    public string SourceUrl { get; set; } = string.Empty;
    public string License { get; set; } = string.Empty;
    public string AcquiredAtUtc { get; set; } = DateTimeOffset.UtcNow.ToString("o");
    public bool IsTrash { get; set; }
    public string? TrashAtUtc { get; set; }

    public List<CollectionAsset> Assets { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    public List<string> CollectionIds { get; set; } = [];

    [JsonIgnore]
    public CollectionAsset? PreferredAsset => Assets.FirstOrDefault(a => a.IsPreferred) ?? Assets.FirstOrDefault();

    [JsonIgnore]
    public string? PreferredAssetPath => PreferredAsset?.FilePath;

    [JsonIgnore]
    public int PreferredWidth => PreferredAsset?.Width ?? 0;

    [JsonIgnore]
    public int PreferredHeight => PreferredAsset?.Height ?? 0;

    [JsonIgnore]
    public long PreferredSizeBytes => PreferredAsset?.FileSizeBytes ?? 0;

    [JsonIgnore]
    public string ResolutionString => (PreferredWidth > 0 && PreferredHeight > 0)
        ? $"{PreferredWidth:N0} × {PreferredHeight:N0}"
        : "Dimensioni non note";

    [JsonIgnore]
    public string FileSizeString => PreferredSizeBytes switch
    {
        > 1024 * 1024 => $"{PreferredSizeBytes / (1024.0 * 1024.0):F1} MB",
        > 1024 => $"{PreferredSizeBytes / 1024.0:F1} KB",
        > 0 => $"{PreferredSizeBytes} B",
        _ => ""
    };

    [JsonIgnore]
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? "Opera senza titolo" : Title;

    [JsonIgnore]
    public string DisplayArtist => string.IsNullOrWhiteSpace(Artist) ? "Autore sconosciuto" : Artist;
}

public sealed class CollectionAsset
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string ItemId { get; set; } = string.Empty;
    public string FilePath { get; set; } = string.Empty;
    public string MimeType { get; set; } = "image/jpeg";
    public int Width { get; set; }
    public int Height { get; set; }
    public long FileSizeBytes { get; set; }
    public string Sha256 { get; set; } = string.Empty;
    public string? PerceptualHash { get; set; }
    public bool IsPreferred { get; set; } = true;
    public string Role { get; set; } = "Original"; // Original, Variant, Cover
    public string Status { get; set; } = "Available"; // Available, Missing
    public string AddedAtUtc { get; set; } = DateTimeOffset.UtcNow.ToString("o");

    [JsonIgnore]
    public string FileName => Path.GetFileName(FilePath);
}

public sealed class ArchiveRoot
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public bool IsDefaultDownload { get; set; }
    public bool IsRecursive { get; set; } = true;
    public string Status { get; set; } = "Available"; // Available, Offline
    public int ItemCount { get; set; }
    public string? LastScannedAtUtc { get; set; }

    [JsonIgnore]
    public string DisplayStatus => Status == "Available" ? "Disponibile" : "Non accessibile";
}

public sealed class CollectionTag
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;
    public string NormalizedKey { get; set; } = string.Empty;
    public int ItemCount { get; set; }
}

public sealed class CollectionGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? CoverAssetPath { get; set; }
    public int SortOrder { get; set; }
    public int ItemCount { get; set; }
    public string CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow.ToString("o");
}

public enum DuplicatePreference
{
    ItemA,
    ItemB,
    Equal
}

public sealed class DuplicateCandidate
{
    public CollectionItem ItemA { get; set; } = null!;
    public CollectionItem ItemB { get; set; } = null!;
    public string Reason { get; set; } = "Contenuto identico (SHA-256)";
    public double SimilarityScore { get; set; } = 1.0;
    public bool IsExactByteMatch { get; set; } = true;

    [JsonIgnore]
    public string ComparisonSummary => IsExactByteMatch
        ? $"File identici al 100% · {ItemA.ResolutionString} · {ItemA.FileSizeString}"
        : $"Immagini simili ({SimilarityScore:P0}) · A: {ItemA.ResolutionString} vs B: {ItemB.ResolutionString}";

    [JsonIgnore]
    public (DuplicatePreference Preferred, string ReasonA, string ReasonB) Recommendation
    {
        get
        {
            long areaA = (long)ItemA.PreferredWidth * ItemA.PreferredHeight;
            long areaB = (long)ItemB.PreferredWidth * ItemB.PreferredHeight;

            if (areaA > areaB)
                return (DuplicatePreference.ItemA, "⭐ Consigliata (risoluzione maggiore)", "Risoluzione inferiore");
            if (areaB > areaA)
                return (DuplicatePreference.ItemB, "Risoluzione inferiore", "⭐ Consigliata (risoluzione maggiore)");

            long sizeA = ItemA.PreferredSizeBytes;
            long sizeB = ItemB.PreferredSizeBytes;

            if (sizeA > sizeB)
                return (DuplicatePreference.ItemA, "⭐ Consigliata (dettaglio / peso file maggiore)", "Dimensione file inferiore");
            if (sizeB > sizeA)
                return (DuplicatePreference.ItemB, "Dimensione file inferiore", "⭐ Consigliata (dettaglio / peso file maggiore)");

            return (DuplicatePreference.Equal, "Qualità equivalente", "Qualità equivalente");
        }
    }
}

public enum CollectionSectionTab
{
    AllItems,
    Duplicates,
    Trash,
    Archive,
    Collection,
    Tag
}
