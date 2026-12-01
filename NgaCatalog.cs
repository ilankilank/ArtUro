using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace AtelierIndexDesktop;

internal static class NgaCatalog
{
    private const int PageSize = 500;
    private const string RawRoot = "https://raw.githubusercontent.com/NationalGalleryOfArt/opendata/main/data/";
    private static readonly string CatalogDirectory = Path.Combine(
        Environment.GetEnvironmentVariable("ARTURO_TEST_DATA_DIRECTORY") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtelierIndex"),
        "catalogs", "nga");
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly SemaphoreSlim IndexLock = new(1, 1);
    private static readonly string[] Files =
    [
        "constituents.csv",
        "constituents_altnames.csv",
        "objects_constituents.csv",
        "objects.csv",
        "published_images.csv"
    ];

    internal static bool HasLocalIndex => Files.All(name => File.Exists(Path.Combine(CatalogDirectory, name)));

    internal static Task PrepareIndexAsync(IProgress<SearchProgress>? progress, CancellationToken cancellationToken) =>
        EnsureCatalogAsync(progress, cancellationToken);

    public static async Task<MuseumSourcePage> SearchAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken,
        bool localOnly = false)
    {
        if (localOnly)
        {
            if (!HasLocalIndex) throw new IOException("Prepara l’indice NGA per consultarlo.");
        }
        else await EnsureCatalogAsync(progress, cancellationToken);
        return await Task.Run(() => SearchIndex(identity, originalQuery, page, progress, cancellationToken), cancellationToken);
    }

    private static MuseumSourcePage SearchIndex(
        ArtistIdentity identity, string originalQuery, int page, IProgress<SearchProgress>? progress, CancellationToken token)
    {
        progress?.Report(new SearchProgress("NGA: identificazione dell’autore nell’indice locale…", 0, 0, null));
        var constituents = FindConstituents(identity, originalQuery, token);
        if (constituents.Count == 0) return new MuseumSourcePage([], false);

        var objectIds = FindObjectIds(constituents.Keys, token);
        if (objectIds.Count == 0) return new MuseumSourcePage([], false);
        progress?.Report(new SearchProgress($"NGA: {objectIds.Count:N0} opere collegate all’autore", objectIds.Count, 0, null));

        var objects = ReadObjects(objectIds, token);
        var images = ReadOpenImages(objectIds, token)
            .OrderBy(image => image.ObjectId)
            .ThenBy(image => image.ViewType.Equals("primary", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(image => image.Sequence)
            .ToList();
        var selected = images.Skip((page - 1) * PageSize).Take(PageSize).ToList();
        var artworks = new List<Artwork>();
        foreach (var image in selected)
        {
            if (!objects.TryGetValue(image.ObjectId, out var item)) continue;
            var source = $"https://www.nga.gov/artworks/{image.ObjectId}";
            var dimensions = ApplyNgaLimit(image.Width, image.Height, image.MaxPixels);
            var service = image.IiifUrl.TrimEnd('/');
            var original = dimensions.Width > 0 && dimensions.Height > 0
                ? $"{service}/full/{dimensions.Width},{dimensions.Height}/0/default.jpg"
                : $"{service}/full/full/0/default.jpg";
            var viewSuffix = image.ViewType.Equals("primary", StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : $" · vista {image.Sequence}";
            var artist = FirstNonEmpty(item.Attribution, constituents.Values.FirstOrDefault(), identity.Label);
            artworks.Add(new Artwork(
                StableId("nga:" + image.Uuid),
                FirstNonEmpty(item.Title, $"Opera {image.ObjectId}") + viewSuffix,
                artist,
                original,
                FirstNonEmpty(image.ThumbUrl, $"{service}/full/1200,/0/default.jpg"),
                source,
                dimensions.Width,
                dimensions.Height,
                0,
                "image/jpeg",
                "NGA Open Access",
                99,
                "Relazione ufficiale objects_constituents con roleType=artist e identità NGA verificata",
                $"NGA Open Data · published_images.openaccess=1 · {image.ViewType}",
                string.Empty,
                "Museo · National Gallery of Art, Washington",
                image.MaxPixels > 0 && Math.Max(image.Width, image.Height) > image.MaxPixels
                    ? "Massimo open access consentito dal campo maxpixels NGA"
                    : "Originale IIIF open access alle dimensioni pubblicate da NGA",
                "https://www.nga.gov/open-access-images.html",
                source));
        }
        progress?.Report(new SearchProgress(
            $"NGA: {artworks.Count:N0} immagini open access nella pagina {page:N0}",
            images.Count,
            selected.Count,
            artworks));
        return new MuseumSourcePage(artworks, page * PageSize < images.Count);
    }

    private static async Task EnsureCatalogAsync(IProgress<SearchProgress>? progress, CancellationToken cancellationToken)
    {
        if (HasLocalIndex) return;
        await IndexLock.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(CatalogDirectory);
            for (var index = 0; index < Files.Length; index++)
            {
                var name = Files[index];
                var destination = Path.Combine(CatalogDirectory, name);
                if (File.Exists(destination)) continue;
                progress?.Report(new SearchProgress(
                    $"NGA: scaricamento indice ufficiale {index + 1}/{Files.Length} ({name})…",
                    0, 0, null));
                var temporary = destination + ".new";
                using var response = await Http.GetAsync(RawRoot + name, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var target = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None, 131_072, true))
                    await source.CopyToAsync(target, cancellationToken);
                File.Move(temporary, destination, true);
            }
        }
        finally
        {
            IndexLock.Release();
        }
    }

    private static Dictionary<int, string> FindConstituents(ArtistIdentity identity, string originalQuery, CancellationToken token)
    {
        var matches = new Dictionary<int, string>();
        foreach (var row in ReadCsv("constituents.csv", token))
        {
            if (!Get(row, "artistofngaobject").Equals("1", StringComparison.Ordinal)) continue;
            var qid = Get(row, "wikidataid");
            var name = FirstNonEmpty(Get(row, "forwarddisplayname"), Get(row, "preferreddisplayname"));
            var exactQid = !string.IsNullOrWhiteSpace(identity.Qid) && qid.Equals(identity.Qid, StringComparison.OrdinalIgnoreCase);
            if (!exactQid && MuseumClient.IdentityConfidence(identity, originalQuery, name) < 94) continue;
            if (int.TryParse(Get(row, "constituentid"), out var id)) matches[id] = name;
        }
        if (matches.Count > 0) return matches;

        var candidateIds = new HashSet<int>();
        foreach (var row in ReadCsv("constituents_altnames.csv", token))
        {
            var name = FirstNonEmpty(Get(row, "forwarddisplayname"), Get(row, "displayname"));
            if (MuseumClient.IdentityConfidence(identity, originalQuery, name) < 94) continue;
            if (int.TryParse(Get(row, "constituentid"), out var id)) candidateIds.Add(id);
        }
        if (candidateIds.Count == 0) return matches;
        foreach (var row in ReadCsv("constituents.csv", token))
        {
            if (!int.TryParse(Get(row, "constituentid"), out var id) || !candidateIds.Contains(id)) continue;
            matches[id] = FirstNonEmpty(Get(row, "forwarddisplayname"), Get(row, "preferreddisplayname"));
        }
        return matches;
    }

    private static HashSet<int> FindObjectIds(IEnumerable<int> constituentIds, CancellationToken token)
    {
        var wanted = constituentIds.ToHashSet();
        var result = new HashSet<int>();
        foreach (var row in ReadCsv("objects_constituents.csv", token))
        {
            if (!Get(row, "roletype").Equals("artist", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(Get(row, "constituentid"), out var constituentId) || !wanted.Contains(constituentId)) continue;
            if (int.TryParse(Get(row, "objectid"), out var objectId)) result.Add(objectId);
        }
        return result;
    }

    private static Dictionary<int, NgaObject> ReadObjects(HashSet<int> wanted, CancellationToken token)
    {
        var result = new Dictionary<int, NgaObject>();
        foreach (var row in ReadCsv("objects.csv", token))
        {
            if (!int.TryParse(Get(row, "objectid"), out var id) || !wanted.Contains(id)) continue;
            result[id] = new NgaObject(Get(row, "title"), Get(row, "attribution"));
        }
        return result;
    }

    private static IEnumerable<NgaImage> ReadOpenImages(HashSet<int> wanted, CancellationToken token)
    {
        foreach (var row in ReadCsv("published_images.csv", token))
        {
            if (!Get(row, "openaccess").Equals("1", StringComparison.Ordinal)) continue;
            if (!int.TryParse(Get(row, "depictstmsobjectid"), out var objectId) || !wanted.Contains(objectId)) continue;
            var iiif = Get(row, "iiifurl");
            if (string.IsNullOrWhiteSpace(iiif)) continue;
            _ = int.TryParse(Get(row, "width"), out var width);
            _ = int.TryParse(Get(row, "height"), out var height);
            _ = int.TryParse(Get(row, "maxpixels"), out var maxPixels);
            _ = int.TryParse(Get(row, "sequence"), out var sequence);
            yield return new NgaImage(
                Get(row, "uuid"), objectId, iiif, Get(row, "iiifthumburl"),
                Get(row, "viewtype"), sequence, width, height, maxPixels);
        }
    }

    private static IEnumerable<Dictionary<string, string>> ReadCsv(string name, CancellationToken token)
    {
        using var parser = new TextFieldParser(Path.Combine(CatalogDirectory, name), Encoding.UTF8)
        {
            TextFieldType = FieldType.Delimited,
            HasFieldsEnclosedInQuotes = true,
            TrimWhiteSpace = false
        };
        parser.SetDelimiters(",");
        var header = parser.ReadFields() ?? [];
        var keys = header.Select(value => value.Trim().ToLowerInvariant()).ToArray();
        while (!parser.EndOfData)
        {
            token.ThrowIfCancellationRequested();
            string[]? fields;
            try { fields = parser.ReadFields(); }
            catch (MalformedLineException) { continue; }
            if (fields is null) continue;
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < Math.Min(keys.Length, fields.Length); index++) row[keys[index]] = fields[index];
            yield return row;
        }
    }

    private static string Get(Dictionary<string, string> row, string key) => row.GetValueOrDefault(key) ?? string.Empty;

    private static (int Width, int Height) ApplyNgaLimit(int width, int height, int maxPixels)
    {
        if (width <= 0 || height <= 0 || maxPixels <= 0 || Math.Max(width, height) <= maxPixels) return (width, height);
        var scale = maxPixels / (double)Math.Max(width, height);
        return (Math.Max(1, (int)Math.Floor(width * scale)), Math.Max(1, (int)Math.Floor(height * scale)));
    }

    private static int StableId(string value)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return BitConverter.ToInt32(bytes, 0) & int.MaxValue;
    }

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(20),
            PooledConnectionLifetime = TimeSpan.FromMinutes(8)
        }) { Timeout = TimeSpan.FromMinutes(15) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("ArtUro/2.6.0 (+https://github.com/NationalGalleryOfArt/opendata)");
        return client;
    }
}

internal sealed record NgaObject(string Title, string Attribution);
internal sealed record NgaImage(
    string Uuid,
    int ObjectId,
    string IiifUrl,
    string ThumbUrl,
    string ViewType,
    int Sequence,
    int Width,
    int Height,
    int MaxPixels);
