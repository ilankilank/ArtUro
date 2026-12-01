using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AtelierIndexDesktop;

internal static class LocalCache
{
    private const string WikimediaSearchSource = "wikimedia:paintings-v1";
    private const string PagedWikimediaSearchSource = "wikimedia:paintings-paged-v1";
    private static string OpenverseSearchSource => OpenverseClient.FlickrPageAccessEnabled
        ? "openverse:flickr:work-match-v1"
        : "openverse:flickr:api-only-v1";
    private static readonly string Root = Path.Combine(
        Environment.GetEnvironmentVariable("ARTURO_TEST_DATA_DIRECTORY") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtelierIndex"), "cache-v14");

    private static readonly string LegacyV13Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AtelierIndex",
        "cache-v13");

    private static readonly string LegacyRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AtelierIndex",
        "cache");

    private static readonly string Searches = Path.Combine(Root, "searches");
    private static readonly string Thumbnails = Path.Combine(Root, "thumbnails");
    private static readonly string FlickrSizes = Path.Combine(Root, "flickr-sizes");
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    public static bool TryReadWikimediaSearch(
        ArtistIdentity identity,
        string originalQuery,
        bool extended,
        bool completeInventory,
        out List<Artwork> artworks,
        out WikimediaSearchContinuation? continuation)
    {
        var source = completeInventory ? WikimediaSearchSource : PagedWikimediaSearchSource;
        var envelope = ReadSearchEnvelope(source, identity, originalQuery, extended, completeInventory);
        artworks = envelope?.Artworks ?? [];
        continuation = completeInventory ? null : envelope?.WikimediaContinuation;
        return envelope is not null;
    }

    internal static List<Artwork> ReadWikimediaPreview(ArtistIdentity identity, string query, bool extended) =>
        ReadPreview(PagedWikimediaSearchSource, identity, query, extended);

    internal static List<Artwork> ReadOpenversePreview(ArtistIdentity identity, string query) =>
        ReadPreview(OpenverseSearchSource, identity, query, true);

    internal static List<Artwork> ReadMuseumPreview(string provider, ArtistIdentity identity, string query) =>
        ReadPreview(provider, identity, query, true);

    private static List<Artwork> ReadPreview(string provider, ArtistIdentity identity, string query, bool extended)
    {
        try
        {
            var identityPath = SearchPath(provider + ":preview-identity", identity, query, extended, false);
            if (File.Exists(identityPath))
            {
                var previous = JsonSerializer.Deserialize<ArtistIdentity>(File.ReadAllText(identityPath));
                if (previous is not null && HybridCommonsClient.IsExactIdentityMatch(identity.Label, previous))
                {
                    var preview = ReadSearchEnvelope(provider, previous, query, extended, false);
                    if (preview is not null) return preview.Artworks;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return ReadSearchEnvelope(provider, identity, query, extended, false)?.Artworks ?? [];
    }

    private static void WritePreviewIdentity(string provider, ArtistIdentity identity, string query, bool extended)
    {
        if (string.IsNullOrEmpty(identity.Qid)) return;
        var unresolved = identity with { Qid = string.Empty };
        var path = SearchPath(provider + ":preview-identity", unresolved, query, extended, false);
        WriteAtomically(path, JsonSerializer.Serialize(identity, JsonOptions));
    }

    private static SearchCacheEnvelope? ReadSearchEnvelope(
        string source, ArtistIdentity identity, string originalQuery, bool extended, bool completeInventory)
    {
        try
        {
            var path = SearchPath(source, identity, originalQuery, extended, completeInventory);
            if (!File.Exists(path) && source == WikimediaSearchSource && !string.IsNullOrWhiteSpace(identity.Qid))
            {
                // Fallback: se la cache è stata salvata con il nome dell'autore invece del QID
                var fallbackIdentity = new ArtistIdentity(string.Empty, identity.Label, identity.Description, identity.Aliases);
                path = SearchPath(source, fallbackIdentity, originalQuery, extended, completeInventory);
            }
            if (!File.Exists(path)) return null;
            var envelope = JsonSerializer.Deserialize<SearchCacheEnvelope>(File.ReadAllText(path));
            if (envelope is null || envelope.SchemaVersion != 14) return null;
            var lifetime = envelope.Artworks.Count == 0
                ? TimeSpan.FromHours(1)
                : completeInventory ? TimeSpan.FromDays(14) : TimeSpan.FromDays(3);
            return DateTimeOffset.UtcNow - envelope.SavedAtUtc <= lifetime ? envelope : null;
        }
        catch
        {
            return null;
        }
    }

    // Compatibilità interna con il vecchio motore 1.2, mantenuto soltanto per
    // le primitive di download finché l'interfaccia usa il client ibrido.
    public static bool TryReadSearch(string artist, bool extended, out List<Artwork> artworks, out int? continuation)
    {
        var envelope = ReadSearchEnvelope(WikimediaSearchSource, new ArtistIdentity(string.Empty, artist, string.Empty, []), artist, extended, false);
        artworks = envelope?.Artworks ?? [];
        continuation = envelope?.Continuation;
        return envelope is not null;
    }

    public static void WriteWikimediaSearch(
        ArtistIdentity identity,
        string originalQuery,
        bool extended,
        bool completeInventory,
        List<Artwork> artworks,
        WikimediaSearchContinuation? continuation) =>
        WriteSearchEnvelope(completeInventory ? WikimediaSearchSource : PagedWikimediaSearchSource,
            identity, originalQuery, extended, completeInventory,
            new SearchCacheEnvelope(14, DateTimeOffset.UtcNow, artworks, null, continuation));

    private static void WriteSearchEnvelope(
        string source, ArtistIdentity identity, string originalQuery, bool extended,
        bool completeInventory, SearchCacheEnvelope envelope)
    {
        try
        {
            Directory.CreateDirectory(Searches);
            var path = SearchPath(source, identity, originalQuery, extended, completeInventory);
            var json = JsonSerializer.Serialize(envelope, JsonOptions);
            WriteAtomically(path, json);
            if (source == PagedWikimediaSearchSource && !completeInventory)
                WritePreviewIdentity(source, identity, originalQuery, extended);

            // Sincronizza anche la chiave fallback per massima interoperabilità tra ricerche con/senza QID
            if (source == WikimediaSearchSource && !string.IsNullOrWhiteSpace(identity.Qid))
            {
                var fallbackIdentity = new ArtistIdentity(string.Empty, identity.Label, identity.Description, identity.Aliases);
                var fallbackPath = SearchPath(source, fallbackIdentity, originalQuery, extended, completeInventory);
                if (fallbackPath != path) WriteAtomically(fallbackPath, json);
            }
        }
        catch
        {
            // La cache è un'ottimizzazione: un errore non deve bloccare la ricerca.
        }
    }

    public static void WriteSearch(string artist, bool extended, List<Artwork> artworks, int? continuation) =>
        WriteSearchEnvelope(WikimediaSearchSource, new ArtistIdentity(string.Empty, artist, string.Empty, []),
            artist, extended, false, new SearchCacheEnvelope(14, DateTimeOffset.UtcNow, artworks, continuation));

    private static void WriteAtomically(string path, string json)
    {
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            File.WriteAllText(temporaryPath, json);
            File.Move(temporaryPath, path, true);
        }
        finally
        {
            if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
        }
    }

    public static bool TryReadFlickrSearch(
        string source,
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        out List<Artwork> artworks,
        out int? nextPage)
    {
        artworks = [];
        nextPage = null;
        try
        {
            var path = SearchPath($"flickr:{source}", identity, originalQuery, true, completeInventory);
            if (!File.Exists(path)) return false;
            var envelope = JsonSerializer.Deserialize<SearchCacheEnvelope>(File.ReadAllText(path));
            if (envelope is null || envelope.SchemaVersion != 14) return false;
            var lifetime = envelope.Artworks.Count == 0 ? TimeSpan.FromHours(1) : TimeSpan.FromDays(3);
            if (DateTimeOffset.UtcNow - envelope.SavedAtUtc > lifetime) return false;
            artworks = envelope.Artworks;
            nextPage = envelope.Continuation;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void WriteFlickrSearch(
        string source,
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        List<Artwork> artworks,
        int? nextPage)
    {
        try
        {
            Directory.CreateDirectory(Searches);
            var path = SearchPath($"flickr:{source}", identity, originalQuery, true, completeInventory);
            var temporaryPath = path + ".new";
            File.WriteAllText(
                temporaryPath,
                JsonSerializer.Serialize(new SearchCacheEnvelope(14, DateTimeOffset.UtcNow, artworks, nextPage), JsonOptions));
            File.Move(temporaryPath, path, true);
        }
        catch
        {
            // La cache non deve mai bloccare la ricerca Flickr.
        }
    }

    public static bool TryReadOpenverseSearch(
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        out List<Artwork> artworks,
        out int? nextPage) =>
        TryReadProviderSearch(OpenverseSearchSource, identity, originalQuery, completeInventory, out artworks, out nextPage);

    public static void WriteOpenverseSearch(
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        List<Artwork> artworks,
        int? nextPage) =>
        WriteProviderSearch(OpenverseSearchSource, identity, originalQuery, completeInventory, artworks, nextPage);

    public static bool TryReadFlickrPublicSize(string photoId, out FlickrPublicSize size)
    {
        size = FlickrPublicSize.Unavailable(photoId);
        try
        {
            var path = Path.Combine(FlickrSizes, Hash(photoId) + ".json");
            if (!File.Exists(path)) return false;
            var envelope = JsonSerializer.Deserialize<FlickrPublicSizeCacheEnvelope>(File.ReadAllText(path));
            if (envelope is null || envelope.SchemaVersion != 1) return false;
            var lifetime = envelope.Size.Available ? TimeSpan.FromDays(30) : TimeSpan.FromHours(6);
            if (DateTimeOffset.UtcNow - envelope.SavedAtUtc > lifetime) return false;
            size = envelope.Size;
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static void WriteFlickrPublicSize(FlickrPublicSize size)
    {
        try
        {
            Directory.CreateDirectory(FlickrSizes);
            var path = Path.Combine(FlickrSizes, Hash(size.PhotoId) + ".json");
            var temporaryPath = path + ".new";
            File.WriteAllText(
                temporaryPath,
                JsonSerializer.Serialize(
                    new FlickrPublicSizeCacheEnvelope(1, DateTimeOffset.UtcNow, size),
                    JsonOptions));
            File.Move(temporaryPath, path, true);
        }
        catch
        {
            // La risoluzione delle taglie Flickr continua anche senza cache.
        }
    }

    public static bool TryReadAuctionSearch(
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        out List<Artwork> artworks,
        out int? nextPage) =>
        TryReadProviderSearch("auctions:invaluable:original-v2", identity, originalQuery, completeInventory, out artworks, out nextPage);

    public static void WriteAuctionSearch(
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        List<Artwork> artworks,
        int? nextPage) =>
        WriteProviderSearch("auctions:invaluable:original-v2", identity, originalQuery, completeInventory, artworks, nextPage);

    public static bool TryReadMuseumSearch(
        string provider,
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        out List<Artwork> artworks,
        out int? nextPage) =>
        TryReadProviderSearch(provider, identity, originalQuery, completeInventory, out artworks, out nextPage);

    public static void WriteMuseumSearch(
        string provider,
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        List<Artwork> artworks,
        int? nextPage) =>
        WriteProviderSearch(provider, identity, originalQuery, completeInventory, artworks, nextPage);

    private static bool TryReadProviderSearch(
        string provider,
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        out List<Artwork> artworks,
        out int? nextPage)
    {
        artworks = [];
        nextPage = null;
        try
        {
            var path = SearchPath(provider, identity, originalQuery, true, completeInventory);
            if (!File.Exists(path)) return false;
            var envelope = JsonSerializer.Deserialize<SearchCacheEnvelope>(File.ReadAllText(path));
            if (envelope is null || envelope.SchemaVersion != 14) return false;
            var lifetime = envelope.Artworks.Count == 0 ? TimeSpan.FromHours(1) : TimeSpan.FromDays(3);
            if (DateTimeOffset.UtcNow - envelope.SavedAtUtc > lifetime) return false;
            artworks = envelope.Artworks;
            nextPage = envelope.Continuation;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void WriteProviderSearch(
        string provider,
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        List<Artwork> artworks,
        int? nextPage)
    {
        try
        {
            Directory.CreateDirectory(Searches);
            var path = SearchPath(provider, identity, originalQuery, true, completeInventory);
            WriteAtomically(path, JsonSerializer.Serialize(new SearchCacheEnvelope(14, DateTimeOffset.UtcNow, artworks, nextPage), JsonOptions));
            if (!completeInventory) WritePreviewIdentity(provider, identity, originalQuery, true);
        }
        catch
        {
            // La cache non deve mai bloccare una fonte esterna.
        }
    }

    public static async Task<byte[]?> TryReadThumbnailAsync(string url)
    {
        try
        {
            var path = ThumbnailPath(url);
            return File.Exists(path) ? await File.ReadAllBytesAsync(path) : null;
        }
        catch
        {
            return null;
        }
    }

    public static async Task WriteThumbnailAsync(string url, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(Thumbnails);
            var path = ThumbnailPath(url);
            if (!File.Exists(path)) await File.WriteAllBytesAsync(path, bytes);
        }
        catch
        {
            // La visualizzazione continua anche se la cache non è scrivibile.
        }
    }

    public static void Clear()
    {
        try
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
            if (Directory.Exists(LegacyV13Root)) Directory.Delete(LegacyV13Root, true);
            if (Directory.Exists(LegacyRoot)) Directory.Delete(LegacyRoot, true);
        }
        catch
        {
            // La cache può contenere un file ancora in uso: verrà riutilizzato.
        }
    }

    public static long GetCacheSizeBytes()
    {
        long size = 0;
        string[] dirs = [Root, LegacyV13Root, LegacyRoot];
        foreach (var d in dirs)
        {
            if (Directory.Exists(d))
            {
                try
                {
                    var di = new DirectoryInfo(d);
                    foreach (var fi in di.EnumerateFiles("*", SearchOption.AllDirectories))
                    {
                        size += fi.Length;
                    }
                }
                catch { }
            }
        }
        return size;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{(bytes / 1024.0):F1} KB";
        return $"{(bytes / (1024.0 * 1024.0)):F1} MB";
    }

    private static string SearchPath(string provider, ArtistIdentity identity, string originalQuery, bool extended, bool completeInventory)
    {
        var identityKey = string.IsNullOrWhiteSpace(identity.Qid) ? identity.Label : identity.Qid;
        return Path.Combine(
            Searches,
            Hash($"v14|{provider}|{identityKey}|{originalQuery.Trim().ToLowerInvariant()}|{extended}|{completeInventory}") + ".json");
    }
    private static string ThumbnailPath(string url) => Path.Combine(Thumbnails, Hash(url) + ".bin");
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
}

internal sealed record SearchCacheEnvelope(
    int SchemaVersion,
    DateTimeOffset SavedAtUtc,
    List<Artwork> Artworks,
    int? Continuation,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    WikimediaSearchContinuation? WikimediaContinuation = null);

internal sealed record FlickrPublicSizeCacheEnvelope(
    int SchemaVersion,
    DateTimeOffset SavedAtUtc,
    FlickrPublicSize Size);
