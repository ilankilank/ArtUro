using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AtelierIndexDesktop;

/// <summary>
/// Aggrega cataloghi museali open access. La scoperta resta specifica per
/// fonte, mentre la risoluzione delle immagini IIIF è condivisa.
/// </summary>
internal static class MuseumClient
{
    private const int ArticPageSize = 60;
    private const int SmkPageSize = 40;
    private const int ClevelandPageSize = 60;
    private const int MetPageSize = 40;
    private const int YalePageSize = 40;
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly RequestPacer SmkPacer = new(TimeSpan.FromMilliseconds(300));
    private static readonly RequestPacer ClevelandPacer = new(TimeSpan.FromMilliseconds(350));
    private static readonly RequestPacer MetPacer = new(TimeSpan.FromMilliseconds(140));
    private static readonly RequestPacer YalePacer = new(TimeSpan.FromMilliseconds(120));
    private static readonly RequestPacer RijksPacer = new(TimeSpan.FromMilliseconds(120));
    private static readonly RequestPacer GettyPacer = new(TimeSpan.FromMilliseconds(180));
    private static readonly RequestPacer DefaultPacer = new(TimeSpan.FromMilliseconds(120));
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static string _contactEmail = string.Empty;
    private static string _smithsonianApiKey = string.Empty;
    private static string _europeanaApiKey = string.Empty;
    private static string _harvardApiKey = string.Empty;

    public static void SetContactEmail(string email)
    {
        Volatile.Write(ref _contactEmail, email.Trim());
        IiifClient.SetContactEmail(email);
    }

    public static void Configure(AppSettings settings)
    {
        SetContactEmail(settings.ContactEmail);
        Volatile.Write(ref _smithsonianApiKey, settings.SmithsonianApiKey.Trim());
        Volatile.Write(ref _europeanaApiKey, settings.EuropeanaApiKey.Trim());
        Volatile.Write(ref _harvardApiKey, settings.HarvardApiKey.Trim());
    }

    public static bool HasSmithsonianApiKey => !string.IsNullOrWhiteSpace(Volatile.Read(ref _smithsonianApiKey));
    public static bool HasEuropeanaApiKey => !string.IsNullOrWhiteSpace(Volatile.Read(ref _europeanaApiKey));
    public static bool HasHarvardApiKey => !string.IsNullOrWhiteSpace(Volatile.Read(ref _harvardApiKey));

    public static async Task<MuseumSearchOutcome> SearchAsync(
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        MuseumSources selectedSources,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken,
        string workTitle = "",
        bool localCatalogsOnly = false)
    {
        selectedSources = WithoutSuspendedSources(selectedSources);
        if (selectedSources == MuseumSources.None) return new MuseumSearchOutcome([], false, null);

        var cacheKey = SearchCacheKey(selectedSources, workTitle);
        var cacheAllowed = !selectedSources.HasFlag(MuseumSources.Harvard);
        if (cacheAllowed && LocalCache.TryReadMuseumSearch(cacheKey, identity, originalQuery, completeInventory, out var cached, out var cachedPage))
        {
            progress?.Report(new SearchProgress(
                $"Cataloghi e archivi: {cached.Count:N0} risultati dalla cache",
                cached.Count,
                cached.Count,
                cached));
            return new MuseumSearchOutcome(cached, true, cachedPage);
        }

        var merged = new List<Artwork>();
        var page = 1;
        int? nextPage = null;
        var maximumPages = completeInventory ? 12 : 1;
        do
        {
            var result = await SearchPageAsync(identity, originalQuery, page, selectedSources, progress, cancellationToken, workTitle, localCatalogsOnly);
            cacheAllowed &= result.Cacheable;
            merged = Merge(merged, result.Artworks);
            nextPage = result.HasMore ? page + 1 : null;
            page++;
        }
        while (page <= maximumPages && nextPage.HasValue);

        // Keep continuation after the automatic inventory cap: it is not an exhaustive count.
        if (cacheAllowed) LocalCache.WriteMuseumSearch(cacheKey, identity, originalQuery, completeInventory, merged, nextPage);
        return new MuseumSearchOutcome(merged, false, nextPage);
    }

    public static async Task<MuseumSearchOutcome> LoadMoreAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        List<Artwork> existing,
        MuseumSources selectedSources,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken,
        string workTitle = "",
        bool localCatalogsOnly = false)
    {
        selectedSources = WithoutSuspendedSources(selectedSources);
        if (!MeisterdruckeClient.IsEnabled)
            existing = existing.Where(item => item.Provider != MeisterdruckeClient.Provider).ToList();
        if (selectedSources == MuseumSources.None) return new MuseumSearchOutcome(existing, false, null);

        var result = await SearchPageAsync(identity, originalQuery, page, selectedSources, progress, cancellationToken, workTitle, localCatalogsOnly);
        var merged = Merge(existing, result.Artworks);
        int? nextPage = result.HasMore ? page + 1 : null;
        if (result.Cacheable && !selectedSources.HasFlag(MuseumSources.Harvard))
            LocalCache.WriteMuseumSearch(SearchCacheKey(selectedSources, workTitle), identity, originalQuery, false, merged, nextPage);
        return new MuseumSearchOutcome(merged, false, nextPage);
    }

    internal static MuseumSources WithoutSuspendedSources(MuseumSources sources) =>
        MeisterdruckeClient.IsEnabled ? sources : sources & ~MuseumSources.Meisterdrucke;

    internal static MuseumSources MissingLocalIndexes(MuseumSources sources)
    {
        var missing = MuseumSources.None;
        if (sources.HasFlag(MuseumSources.Moma) && !MomaCatalog.HasLocalIndex) missing |= MuseumSources.Moma;
        if (sources.HasFlag(MuseumSources.NgaWashington) && !NgaCatalog.HasLocalIndex) missing |= MuseumSources.NgaWashington;
        return missing;
    }

    internal static async Task PrepareLocalIndexesAsync(MuseumSources missing, IProgress<SearchProgress>? progress, CancellationToken token)
    {
        if (missing.HasFlag(MuseumSources.Moma)) await MomaCatalog.PrepareIndexAsync(progress, token);
        if (missing.HasFlag(MuseumSources.NgaWashington)) await NgaCatalog.PrepareIndexAsync(progress, token);
    }

    internal static string SearchCacheKey(MuseumSources sources, string workTitle) =>
        MuseumSourceCatalog.CacheKey(sources) +
        (sources.HasFlag(MuseumSources.ArtInstituteChicago) ? ":artic-allowed-sizes-v1" : "") +
        (sources.HasFlag(MuseumSources.OpenverseCollections) ? ":openverse-queries-v1" : "") + ":" + workTitle.Trim();

    private static async Task<MuseumSourcePage> SearchPageAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        MuseumSources selectedSources,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken,
        string workTitle,
        bool localCatalogsOnly)
    {
        progress?.Report(new SearchProgress(
            $"Cataloghi e archivi: pagina {page:N0} nelle fonti selezionate",
            0,
            0,
            null));

        var jobs = new List<Task<MuseumSourceAttempt>>();
        if (selectedSources.HasFlag(MuseumSources.ArtInstituteChicago))
            jobs.Add(SafeSourceAsync("Art Institute of Chicago", () => SearchArticAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Smk))
            jobs.Add(SafeSourceAsync("SMK", () => SearchSmkAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Cleveland))
            jobs.Add(SafeSourceAsync("Cleveland Museum of Art", () => SearchClevelandAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Metropolitan))
            jobs.Add(SafeSourceAsync("Metropolitan Museum of Art", () => SearchMetAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.NgaWashington))
            jobs.Add(SafeSourceAsync("National Gallery of Art, Washington", () => NgaCatalog.SearchAsync(identity, originalQuery, page, progress, cancellationToken, localCatalogsOnly)));
        if (selectedSources.HasFlag(MuseumSources.YaleLux))
            jobs.Add(SafeSourceAsync("Yale LUX", () => SearchYaleLuxAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Rijksmuseum))
            jobs.Add(SafeSourceAsync("Rijksmuseum", () => SearchRijksmuseumAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Berlin))
            jobs.Add(SafeSourceAsync(ExpandedCatalogClient.BerlinName,
                () => ExpandedCatalogClient.SearchBerlinAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Getty))
            jobs.Add(SafeSourceAsync("J. Paul Getty Museum", () => SearchGettyAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Smithsonian))
            jobs.Add(SafeSourceAsync("Smithsonian Open Access", () => SearchSmithsonianAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Europeana))
            jobs.Add(SafeSourceAsync("Europeana", () => SearchEuropeanaAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Harvard))
            jobs.Add(SafeSourceAsync("Harvard Art Museums", () => SearchHarvardAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.OpenverseCollections))
            jobs.Add(SafeSourceAsync("Openverse · altre collezioni", () => ExpandedCatalogClient.SearchOpenverseAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Gallica))
            jobs.Add(SafeSourceAsync("Gallica / BnF", () => ExpandedCatalogClient.SearchGallicaAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Moma))
            jobs.Add(SafeSourceAsync("MoMA", () => MomaCatalog.SearchAsync(identity, originalQuery, page, progress, cancellationToken, localCatalogsOnly), progress));
        if (selectedSources.HasFlag(MuseumSources.ChicagoCatalog))
            jobs.Add(SafeSourceAsync("Chicago · catalogo", () => ExpandedCatalogClient.SearchChicagoCatalogAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Gcd))
            jobs.Add(SafeSourceAsync("Grand Comics Database", () => GcdCatalog.SearchAsync(identity, originalQuery, workTitle, page, progress, cancellationToken), progress));
        if (selectedSources.HasFlag(MuseumSources.ArchiveOrg))
            jobs.Add(SafeSourceAsync("Internet Archive (Fumetti & BD)", () => ArchiveOrgComicClient.SearchAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (selectedSources.HasFlag(MuseumSources.Meisterdrucke))
            jobs.Add(SafeSourceAsync("Meisterdrucke", () => MeisterdruckeClient.SearchAsync(identity, originalQuery, page, cancellationToken, workTitle), progress));
        if (jobs.Count == 0) return new MuseumSourcePage([], false);
        var attempts = await Task.WhenAll(jobs);
        cancellationToken.ThrowIfCancellationRequested();
        var failures = attempts.Where(item => item.Error is not null).ToList();
        if (failures.Count == attempts.Length)
            throw new HttpRequestException("Nessun catalogo museale ha risposto: " +
                string.Join(" · ", failures.Select(item => $"{item.Source}: {item.Error!.Message}")));
        if (failures.Count > 0)
            progress?.Report(new SearchProgress(
                "Cataloghi e archivi: alcune fonti non sono momentaneamente disponibili (" +
                string.Join(", ", failures.Select(item => item.Source)) + ")",
                0,
                0,
                null));
        var pages = attempts.Select(item => item.Page).ToArray();
        var artworks = Merge([], pages.SelectMany(item => item.Artworks));
        progress?.Report(new SearchProgress(
            $"Cataloghi e archivi: {artworks.Count:N0} risultati nella pagina {page:N0}",
            artworks.Count,
            artworks.Count,
            artworks));
        return new MuseumSourcePage(artworks, pages.Any(item => item.HasMore), failures.Count == 0);
    }

    private static async Task<MuseumSourceAttempt> SafeSourceAsync(
        string source,
        Func<Task<MuseumSourcePage>> operation,
        IProgress<SearchProgress>? progress = null)
    {
        DiagnosticsStore.BeginSource("Museo · " + source);
        try
        {
            var page = await operation();
            DiagnosticsStore.CompleteSource("Museo · " + source, new SourceRunSummary(page.Artworks.Count, page.HasMore, false));
            if (progress is not null && page.Artworks.Count > 0)
            {
                progress.Report(new SearchProgress(
                    $"{source}: trovati {page.Artworks.Count} elementi",
                    page.Artworks.Count,
                    page.Artworks.Count,
                    page.Artworks));
            }
            return new MuseumSourceAttempt(source, page, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            // Una singola fonte non deve bloccare le altre. Se falliscono
            // tutte, SearchPageAsync espone invece l'errore al chiamante.
            DiagnosticsStore.FailSource("Museo · " + source, exception);
            return new MuseumSourceAttempt(source, new MuseumSourcePage([], false), exception);
        }
    }

    private static async Task<MuseumSourcePage> SearchArticAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        CancellationToken cancellationToken,
        string workTitle = "")
    {
        var artworks = new List<Artwork>();
        var hasMore = false;
        foreach (var name in IdentityNames(identity, originalQuery, workTitle).Take(3))
        {
            var url = "https://api.artic.edu/api/v1/artworks/search" +
                $"?q={Uri.EscapeDataString(name)}" +
                "&query%5Bterm%5D%5Bis_public_domain%5D=true" +
                $"&limit={ArticPageSize}&page={page}" +
                "&fields=id,title,artist_title,artist_display,image_id,is_public_domain,copyright_notice";
            var root = await GetJsonAsync(url, OpenAccessRequestPolicies.Artic, "Art Institute of Chicago", cancellationToken);
            var imageBase = root.TryGetProperty("config", out var config)
                ? GetString(config, "iiif_url").TrimEnd('/') : string.Empty;
            if (!Uri.TryCreate(imageBase, UriKind.Absolute, out var imageBaseUri) || imageBaseUri.Scheme != Uri.UriSchemeHttps)
                imageBase = "https://www.artic.edu/iiif/2";
            var totalPages = root.TryGetProperty("pagination", out var pagination) ? GetInt(pagination, "total_pages") : 0;
            var compatibleOnPage = 0;
            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                var candidates = new List<(JsonElement Item, int Confidence, string Artist)>();
                foreach (var item in data.EnumerateArray())
                {
                    if (!GetBool(item, "is_public_domain")) continue;
                    var imageId = GetString(item, "image_id");
                    var artist = FirstNonEmpty(GetString(item, "artist_title"), GetString(item, "artist_display"));
                    var title = GetString(item, "title");
                    var confidence = IdentityConfidence(identity, originalQuery, artist, workTitle, title);
                    if (confidence < 84 || string.IsNullOrWhiteSpace(imageId)) continue;
                    compatibleOnPage++;
                    candidates.Add((item.Clone(), confidence, artist));
                }

                var converted = await Task.WhenAll(candidates.Select(async candidate =>
                {
                    var id = GetInt(candidate.Item, "id");
                    var imageId = GetString(candidate.Item, "image_id");
                    var service = $"{imageBase}/{imageId}";
                    var resolved = await IiifClient.ResolveImageServiceAsync(
                        service,
                        service + "/full/full/0/default.jpg",
                        service + "/full/843,/0/default.jpg",
                        0,
                        0,
                        GetString(candidate.Item, "title"),
                        "https://creativecommons.org/publicdomain/mark/1.0/",
                        cancellationToken);
                    if (resolved is null) return null;
                    return new Artwork(
                        id,
                        FirstNonEmpty(GetString(candidate.Item, "title"), $"Opera {id}"),
                        candidate.Artist,
                        resolved.OriginalUrl,
                        resolved.PreviewUrl,
                        $"https://www.artic.edu/artworks/{id}",
                        resolved.Width,
                        resolved.Height,
                        0,
                        resolved.Mime,
                        "Public Domain Mark",
                        candidate.Confidence,
                        string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label)
                            ? "Titolo dell'opera nel catalogo museale Art Institute of Chicago"
                            : "Autore nel campo strutturato artist_title del catalogo museale",
                        $"ArtIC API · artist_title · IIIF {resolved.ServiceId}",
                        string.Empty,
                        "Museo · Art Institute of Chicago",
                        resolved.Status,
                        "https://creativecommons.org/publicdomain/mark/1.0/",
                        $"https://www.artic.edu/artworks/{id}");
                }));
                artworks.AddRange(converted.Where(item => item is not null).Cast<Artwork>());
            }
            hasMore |= compatibleOnPage > 0 && page < totalPages;
            if (compatibleOnPage > 0) break;
        }
        return new MuseumSourcePage(Merge([], artworks), hasMore);
    }

    private static async Task<MuseumSourcePage> SearchSmkAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        CancellationToken cancellationToken,
        string workTitle = "")
    {
        var artworks = new List<Artwork>();
        var hasMore = false;
        foreach (var name in IdentityNames(identity, originalQuery, workTitle).Take(2))
        {
            var offset = (page - 1) * SmkPageSize;
            var url = "https://api.smk.dk/api/v1/art/search/" +
                $"?keys={Uri.EscapeDataString(name)}" +
                "&filters=%5Bhas_image:true%5D,%5Bpublic_domain:true%5D" +
                $"&offset={offset}&rows={SmkPageSize}";
            var root = await GetJsonAsync(url, SmkPacer, "SMK", cancellationToken);
            var found = GetInt(root, "found");
            var compatibleOnPage = 0;
            if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                var candidates = new List<(JsonElement Item, int Confidence, string Artist)>();
                foreach (var item in items.EnumerateArray())
                {
                    if (!GetBool(item, "public_domain")) continue;
                    var artist = SmkArtist(item);
                    var title = SmkTitle(item);
                    var confidence = IdentityConfidence(identity, originalQuery, artist, workTitle, title);
                    if (confidence < 84) continue;
                    var service = FirstNonEmpty(GetString(item, "image_iiif_id"),
                        StripInfoJson(GetString(item, "image_iiif_info")));
                    if (string.IsNullOrWhiteSpace(service) && string.IsNullOrWhiteSpace(GetString(item, "image_native"))) continue;
                    compatibleOnPage++;
                    candidates.Add((item.Clone(), confidence, artist));
                }

                var converted = await Task.WhenAll(candidates.Select(async candidate =>
                {
                    var objectNumber = GetString(candidate.Item, "object_number");
                    var title = SmkTitle(candidate.Item);
                    var resolved = await IiifClient.ResolveImageServiceAsync(
                        FirstNonEmpty(GetString(candidate.Item, "image_iiif_id"), StripInfoJson(GetString(candidate.Item, "image_iiif_info"))),
                        GetString(candidate.Item, "image_native"),
                        GetString(candidate.Item, "image_thumbnail"),
                        GetInt(candidate.Item, "image_width"),
                        GetInt(candidate.Item, "image_height"),
                        title,
                        GetString(candidate.Item, "rights"),
                        cancellationToken);
                    if (resolved is null) return null;
                    return new Artwork(
                        StableId("smk:" + objectNumber),
                        FirstNonEmpty(title, objectNumber, "Opera SMK"),
                        candidate.Artist,
                        resolved.OriginalUrl,
                        resolved.PreviewUrl,
                        FirstNonEmpty(GetString(candidate.Item, "frontend_url"), $"https://open.smk.dk/artwork/image/{Uri.EscapeDataString(objectNumber)}"),
                        resolved.Width,
                        resolved.Height,
                        GetLong(candidate.Item, "image_size"),
                        resolved.Mime,
                        "Public Domain Mark",
                        candidate.Confidence,
                        string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label)
                            ? "Titolo dell'opera nel catalogo SMK"
                            : "Autore nel campo strutturato production.creator del catalogo SMK",
                        $"SMK API · production.creator · IIIF {resolved.ServiceId}",
                        string.Empty,
                        "Museo · SMK National Gallery of Denmark",
                        resolved.Status,
                        FirstNonEmpty(GetString(candidate.Item, "rights"), "https://creativecommons.org/publicdomain/mark/1.0/"),
                        FirstNonEmpty(GetString(candidate.Item, "frontend_url"), $"https://open.smk.dk/artwork/image/{Uri.EscapeDataString(objectNumber)}"));
                }));
                artworks.AddRange(converted.Where(item => item is not null).Cast<Artwork>());
            }
            hasMore |= compatibleOnPage > 0 && offset + SmkPageSize < found;
        }
        return new MuseumSourcePage(Merge([], artworks), hasMore);
    }

    private static async Task<MuseumSourcePage> SearchClevelandAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        CancellationToken cancellationToken,
        string workTitle = "")
    {
        var artworks = new List<Artwork>();
        var hasMore = false;
        var isTitleOnly = string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label);
        foreach (var name in IdentityNames(identity, originalQuery, workTitle).Take(2))
        {
            var skip = (page - 1) * ClevelandPageSize;
            var queryParam = isTitleOnly
                ? $"title={Uri.EscapeDataString(name)}"
                : $"artists={Uri.EscapeDataString(name)}";
            var url = "https://openaccess-api.clevelandart.org/api/artworks/" +
                $"?{queryParam}&has_image=1&cc0=1" +
                $"&limit={ClevelandPageSize}&skip={skip}";
            var root = await GetJsonAsync(url, ClevelandPacer, "Cleveland Museum of Art", cancellationToken);
            var total = root.TryGetProperty("info", out var info) ? GetInt(info, "total") : 0;
            var compatibleOnPage = 0;
            if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in data.EnumerateArray())
                {
                    if (!string.Equals(GetString(item, "share_license_status"), "CC0", StringComparison.OrdinalIgnoreCase)) continue;
                    var (artist, confidence, evidence) = ClevelandArtist(identity, originalQuery, item, workTitle);
                    if (confidence < 84) continue;
                    if (!TryClevelandImage(item, out var image)) continue;
                    compatibleOnPage++;
                    var id = GetInt(item, "id");
                    artworks.Add(new Artwork(
                        id,
                        FirstNonEmpty(GetString(item, "title"), $"Opera {id}"),
                        artist,
                        image.OriginalUrl,
                        image.PreviewUrl,
                        FirstNonEmpty(GetString(item, "url"), $"https://www.clevelandart.org/art/{id}"),
                        image.Width,
                        image.Height,
                        image.Bytes,
                        image.Mime,
                        "CC0",
                        confidence,
                        evidence,
                        "Cleveland Open Access API · creators[].role=artist · file full",
                        string.Empty,
                        "Museo · Cleveland Museum of Art",
                        image.Status,
                        "https://creativecommons.org/publicdomain/zero/1.0/",
                        FirstNonEmpty(GetString(item, "url"), $"https://www.clevelandart.org/art/{id}")));
                }
            }
            hasMore |= compatibleOnPage > 0 && skip + ClevelandPageSize < total;
        }
        return new MuseumSourcePage(Merge([], artworks), hasMore);
    }

    private static async Task<MuseumSourcePage> SearchMetAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        CancellationToken cancellationToken,
        string workTitle = "")
    {
        var objectIds = new List<int>();
        var offset = (Math.Max(1, page) - 1) * MetPageSize;
        if (offset >= 10_000) return new MuseumSourcePage([], false);
        var hasMore = false;
        var isTitleOnly = string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label);
        foreach (var name in IdentityNames(identity, originalQuery, workTitle).Take(2))
        {
            var searchUrl = "https://collectionapi.metmuseum.org/public/collection/v1.1/search" +
                (isTitleOnly
                    ? $"?hasImages=true&q={Uri.EscapeDataString(name)}"
                    : $"?artistOrCulture=true&hasImages=true&q={Uri.EscapeDataString(name)}") + $"&offset={offset}&limit={MetPageSize}";
            var search = await GetJsonAsync(searchUrl, MetPacer, "Metropolitan Museum of Art", cancellationToken);
            if (!search.TryGetProperty("objectIDs", out var ids) || ids.ValueKind != JsonValueKind.Array) continue;
            objectIds.AddRange(ids.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out _))
                .Select(item => item.GetInt32()));
            var total = Math.Min(10_000, GetInt(search, "total"));
            hasMore = offset + objectIds.Count < total;
            if (objectIds.Count > 0) break;
        }

        objectIds = objectIds.Distinct().ToList();
        var pageIds = objectIds.Take(MetPageSize).ToList();
        var records = await Task.WhenAll(pageIds.Select(id => GetJsonAsync(
            $"https://collectionapi.metmuseum.org/public/collection/v1/objects/{id}",
            MetPacer,
            "Metropolitan Museum of Art",
            cancellationToken)));
        var candidates = records.Where(item =>
        {
            if (!GetBool(item, "isPublicDomain") || string.IsNullOrWhiteSpace(GetString(item, "primaryImage"))) return false;
            return IdentityConfidence(identity, originalQuery, GetString(item, "artistDisplayName"), workTitle, GetString(item, "title")) >= 84;
        }).ToList();

        var artworks = await Task.WhenAll(candidates.Select(async item =>
        {
            var id = GetInt(item, "objectID");
            var artist = GetString(item, "artistDisplayName");
            var original = GetString(item, "primaryImage");
            var source = FirstNonEmpty(GetString(item, "objectURL"), $"https://www.metmuseum.org/art/collection/search/{id}");
            var probe = await ImageProbeClient.ProbeAsync(original, source, cancellationToken);
            return new Artwork(
                StableId("met:" + id),
                FirstNonEmpty(GetString(item, "title"), $"Opera {id}"),
                artist,
                original,
                FirstNonEmpty(GetString(item, "primaryImageSmall"), original),
                source,
                probe.Width,
                probe.Height,
                probe.Bytes,
                probe.Mime,
                "Public Domain",
                IdentityConfidence(identity, originalQuery, artist, workTitle, GetString(item, "title")),
                isTitleOnly ? "Titolo dell'opera nel catalogo Met" : "Autore nel campo strutturato artistDisplayName del catalogo Met",
                "Met Collection API · artistDisplayName · isPublicDomain=true · primaryImage",
                string.Empty,
                "Museo · The Metropolitan Museum of Art",
                "File originale Public Domain esposto dal catalogo",
                "https://creativecommons.org/publicdomain/mark/1.0/",
                source);
        }));
        return new MuseumSourcePage(Merge([], artworks), hasMore);
    }

    private static async Task<MuseumSourcePage> SearchYaleLuxAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        CancellationToken cancellationToken,
        string workTitle = "")
    {
        string query;
        if (string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label) && !string.IsNullOrWhiteSpace(workTitle))
        {
            query = workTitle;
        }
        else
        {
            var agentId = await ResolveYaleAgentAsync(identity, originalQuery, cancellationToken);
            if (string.IsNullOrWhiteSpace(agentId)) return new MuseumSourcePage([], false);

            query = JsonSerializer.Serialize(new
            {
                AND = new object[]
                {
                    new Dictionary<string, object> { ["producedBy"] = new { id = agentId } },
                    new Dictionary<string, object> { ["hasDigitalImage"] = 1 }
                }
            });
        }
        var url = "https://lux.collections.yale.edu/api/search/item" +
            $"?q={Uri.EscapeDataString(query)}&pageLength={YalePageSize}&page={page}";
        var search = await GetJsonAsync(url, YalePacer, "Yale LUX", cancellationToken);
        var total = GetInt(search, "totalItems");
        var itemIds = ReadOrderedItemIds(search).ToList();
        var records = await Task.WhenAll(itemIds.Select(id => GetJsonAsync(id, YalePacer, "Yale LUX", cancellationToken)));
        var converted = await Task.WhenAll(records.Select(async item =>
        {
            var artist = ReadYaleArtist(item);
            var title = FirstNonEmpty(GetString(item, "_label"), "Opera Yale");
            var confidence = IdentityConfidence(identity, originalQuery, artist, workTitle, title);
            if (confidence < 84) return null;
            var manifest = FindStringRecursive(item, value =>
                value.Contains("manifests.collections.yale.edu", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(manifest)) return null;
            var resolved = (await IiifClient.ResolveManifestAsync(manifest, 1, cancellationToken)).FirstOrDefault();
            if (resolved is null || !IsOpenRights(resolved.Rights)) return null;

            var itemId = FirstNonEmpty(GetString(item, "id"), GetString(item, "@id"));
            var displayTitle = FirstNonEmpty(GetString(item, "_label"), resolved.Label, "Opera Yale");
            var owner = ReadYaleOwner(item);
            var source = FindStringRecursive(item, value =>
                (value.Contains("artgallery.yale.edu", StringComparison.OrdinalIgnoreCase) ||
                 value.Contains("britishart.yale.edu", StringComparison.OrdinalIgnoreCase)) &&
                !value.Contains("manifests.", StringComparison.OrdinalIgnoreCase));
            source = FirstNonEmpty(source, itemId);
            return new Artwork(
                StableId("yale:" + itemId),
                displayTitle,
                artist,
                resolved.OriginalUrl,
                resolved.PreviewUrl,
                source,
                resolved.Width,
                resolved.Height,
                0,
                resolved.Mime,
                RightsLabel(resolved.Rights),
                confidence,
                "Autore nella relazione strutturata produced_by / carried_out_by di Yale LUX",
                $"Yale LUX · produced_by · manifesto IIIF {manifest}",
                string.Empty,
                $"Museo · {FirstNonEmpty(owner, "Yale open collections")}",
                resolved.Status,
                resolved.Rights,
                source);
        }));
        var artworks = converted.Where(item => item is not null).Cast<Artwork>().ToList();
        return new MuseumSourcePage(Merge([], artworks), page * YalePageSize < total);
    }

    private static async Task<string> ResolveYaleAgentAsync(
        ArtistIdentity identity,
        string originalQuery,
        CancellationToken cancellationToken)
    {
        foreach (var name in IdentityNames(identity, originalQuery).Take(3))
        {
            var search = await GetJsonAsync(
                $"https://lux.collections.yale.edu/api/search/agent?q={Uri.EscapeDataString(name)}&pageLength=8",
                YalePacer,
                "Yale LUX",
                cancellationToken);
            var candidates = ReadOrderedItemIds(search).Take(8).ToList();
            foreach (var candidateId in candidates)
            {
                var record = await GetJsonAsync(candidateId, YalePacer, "Yale LUX", cancellationToken);
                var label = FirstNonEmpty(GetString(record, "_label"), GetString(record, "label"));
                var hasQid = !string.IsNullOrWhiteSpace(identity.Qid) &&
                    FindStringRecursive(record, value => value.Contains(identity.Qid, StringComparison.OrdinalIgnoreCase)).Length > 0;
                if (hasQid || IdentityConfidence(identity, originalQuery, label) >= 94)
                    return FirstNonEmpty(GetString(record, "id"), GetString(record, "@id"), candidateId);
            }
        }
        return string.Empty;
    }

    private static async Task<MuseumSourcePage> SearchRijksmuseumAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        CancellationToken cancellationToken,
        string workTitle = "")
    {
        const int localPageSize = 60;
        const int remotePageSize = 100;
        var name = IdentityNames(identity, originalQuery, workTitle).First();
        var isTitleOnly = string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label);
        var queryParam = isTitleOnly
            ? $"?q={Uri.EscapeDataString(name)}&imageAvailable=true"
            : $"?creator={Uri.EscapeDataString(name)}&imageAvailable=true";
        var searchUrl = "https://data.rijksmuseum.nl/search/collection" + queryParam;
        var remotePageIndex = (page - 1) * localPageSize / remotePageSize;
        JsonElement search = default;
        for (var index = 0; index <= remotePageIndex; index++)
        {
            search = await GetJsonAsync(searchUrl, RijksPacer, "Rijksmuseum", cancellationToken);
            if (index == remotePageIndex) break;
            if (!search.TryGetProperty("next", out var next)) return new MuseumSourcePage([], false);
            searchUrl = FirstNonEmpty(GetString(next, "id"), GetString(next, "@id"));
            if (string.IsNullOrWhiteSpace(searchUrl)) return new MuseumSourcePage([], false);
        }

        var allIds = ReadOrderedItemIds(search).ToList();
        var localOffset = (page - 1) * localPageSize % remotePageSize;
        var itemIds = allIds.Skip(localOffset).Take(localPageSize).ToList();
        var records = await Task.WhenAll(itemIds.Select(id => GetJsonAsync(
            ToRijksDataUrl(id), RijksPacer, "Rijksmuseum", cancellationToken)));
        var converted = await Task.WhenAll(records.Select(async item =>
        {
            var artist = ReadRijksCreator(item);
            var title = FirstNonEmpty(ReadRijksTitle(item), GetString(item, "_label"), "Opera Rijksmuseum");
            var confidence = IdentityConfidence(identity, originalQuery, artist, workTitle, title);
            if (confidence < 84 || !HasOpenRijksRights(item)) return null;
            var visualId = ReadFirstLinkedId(item, "shows");
            if (string.IsNullOrWhiteSpace(visualId)) return null;
            var visual = await GetJsonAsync(ToRijksDataUrl(visualId), RijksPacer, "Rijksmuseum", cancellationToken);
            var digitalId = ReadFirstLinkedId(visual, "digitally_shown_by");
            if (string.IsNullOrWhiteSpace(digitalId)) return null;
            var digital = await GetJsonAsync(ToRijksDataUrl(digitalId), RijksPacer, "Rijksmuseum", cancellationToken);
            var imageUrl = FindStringRecursive(digital, value =>
                value.Contains("iiif.micr.io/", StringComparison.OrdinalIgnoreCase) &&
                value.Contains("/full/", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(imageUrl)) return null;
            var marker = imageUrl.IndexOf("iiif.micr.io/", StringComparison.OrdinalIgnoreCase);
            var tail = imageUrl[(marker + "iiif.micr.io/".Length)..];
            var imageId = tail.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(imageId)) return null;
            var manifest = $"https://iiif.micr.io/{imageId}/manifest";
            var resolved = (await IiifClient.ResolveManifestAsync(manifest, 1, cancellationToken)).FirstOrDefault();
            if (resolved is null) return null;
            var recordId = FirstNonEmpty(GetString(item, "id"), GetString(item, "@id"));
            var source = recordId.Replace("data.rijksmuseum.nl", "id.rijksmuseum.nl", StringComparison.OrdinalIgnoreCase)
                .Replace("?_profile=la-framed", string.Empty, StringComparison.OrdinalIgnoreCase);
            return new Artwork(
                StableId("rijks:" + recordId),
                title,
                artist,
                resolved.OriginalUrl,
                resolved.PreviewUrl,
                source,
                resolved.Width,
                resolved.Height,
                0,
                resolved.Mime,
                "Public Domain / CC0",
                confidence,
                "Autore nella relazione strutturata produced_by / carried_out_by del catalogo Rijksmuseum",
                $"Rijksmuseum Search API · Linked Art · IIIF {manifest}",
                string.Empty,
                "Museo · Rijksmuseum",
                resolved.Status,
                "https://creativecommons.org/publicdomain/zero/1.0/",
                source);
        }));
        var artworks = converted.Where(item => item is not null).Cast<Artwork>().ToList();
        var hasNextRemote = search.TryGetProperty("next", out _);
        var hasMore = localOffset + localPageSize < allIds.Count || hasNextRemote;
        return new MuseumSourcePage(Merge([], artworks), hasMore);
    }

    private static string ToRijksDataUrl(string id)
    {
        var url = id.Replace("id.rijksmuseum.nl", "data.rijksmuseum.nl", StringComparison.OrdinalIgnoreCase);
        return url.Contains('?') ? url : url + "?_profile=la-framed";
    }

    private static string ReadFirstLinkedId(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var values) || values.ValueKind != JsonValueKind.Array)
            return string.Empty;
        foreach (var value in values.EnumerateArray())
        {
            var id = FirstNonEmpty(GetString(value, "id"), GetString(value, "@id"));
            if (!string.IsNullOrWhiteSpace(id)) return id;
        }
        return string.Empty;
    }

    private static string ReadRijksTitle(JsonElement item)
    {
        if (!item.TryGetProperty("identified_by", out var values) || values.ValueKind != JsonValueKind.Array)
            return string.Empty;
        foreach (var value in values.EnumerateArray())
        {
            if (!string.Equals(GetString(value, "type"), "Name", StringComparison.OrdinalIgnoreCase)) continue;
            var content = GetString(value, "content");
            if (!string.IsNullOrWhiteSpace(content)) return content;
        }
        return string.Empty;
    }

    private static string ReadRijksCreator(JsonElement item)
    {
        if (!item.TryGetProperty("produced_by", out var production) || production.ValueKind != JsonValueKind.Object ||
            !production.TryGetProperty("part", out var parts) || parts.ValueKind != JsonValueKind.Array)
            return string.Empty;
        foreach (var part in parts.EnumerateArray())
        {
            if (!part.TryGetProperty("carried_out_by", out var actors) || actors.ValueKind != JsonValueKind.Array) continue;
            foreach (var actor in actors.EnumerateArray())
            {
                if (actor.TryGetProperty("notation", out var notations) && notations.ValueKind == JsonValueKind.Array)
                    foreach (var notation in notations.EnumerateArray())
                    {
                        var value = FirstNonEmpty(GetString(notation, "@value"), GetString(notation, "value"));
                        if (!string.IsNullOrWhiteSpace(value)) return value;
                    }
                var label = FirstNonEmpty(GetString(actor, "_label"), GetString(actor, "label"));
                if (!string.IsNullOrWhiteSpace(label)) return label;
            }
        }
        return string.Empty;
    }

    private static bool HasOpenRijksRights(JsonElement item) =>
        !string.IsNullOrWhiteSpace(FindStringRecursive(item, value =>
            value.Contains("public domain", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("publicdomain", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("creativecommons.org/publicdomain", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("creativecommons.org/licenses/by/", StringComparison.OrdinalIgnoreCase)));

    private static async Task<MuseumSourcePage> SearchGettyAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        CancellationToken cancellationToken,
        string workTitle = "")
    {
        const int pageSize = 20;
        var name = IdentityNames(identity, originalQuery, workTitle).First();
        var literal = name.ToLowerInvariant().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        var isTitleOnly = string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label);
        var query = isTitleOnly
            ? $$"""
              PREFIX crm: <http://www.cidoc-crm.org/cidoc-crm/>
              PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
              SELECT DISTINCT ?object WHERE {
                ?object crm:P65_shows_visual_item ?visual ;
                        rdfs:label ?label .
                FILTER(CONTAINS(LCASE(STR(?label)), "{{literal}}"))
              }
              LIMIT {{pageSize}} OFFSET {{(page - 1) * pageSize}}
              """
            : $$"""
              PREFIX crm: <http://www.cidoc-crm.org/cidoc-crm/>
              PREFIX rdfs: <http://www.w3.org/2000/01/rdf-schema#>
              SELECT DISTINCT ?object ?actorLabel WHERE {
                ?object crm:P108i_was_produced_by ?production ;
                        crm:P65_shows_visual_item ?visual .
                ?production (crm:P9_consists_of)* ?part .
                ?part crm:P14_carried_out_by ?actor .
                ?actor rdfs:label ?actorLabel .
                FILTER(CONTAINS(LCASE(STR(?actorLabel)), "{{literal}}"))
              }
              LIMIT {{pageSize}} OFFSET {{(page - 1) * pageSize}}
              """;
        var endpoint = "https://data.getty.edu/museum/collection/sparql" +
            $"?query={Uri.EscapeDataString(query)}&format={Uri.EscapeDataString("application/sparql-results+json")}";
        var result = await GetJsonAsync(endpoint, GettyPacer, "J. Paul Getty Museum", cancellationToken);
        var ids = new List<string>();
        if (result.TryGetProperty("results", out var results) && results.TryGetProperty("bindings", out var bindings) &&
            bindings.ValueKind == JsonValueKind.Array)
        {
            foreach (var binding in bindings.EnumerateArray())
            {
                if (!binding.TryGetProperty("object", out var objectBinding)) continue;
                var value = GetString(objectBinding, "value");
                if (!string.IsNullOrWhiteSpace(value)) ids.Add(value);
            }
        }
        ids = ids.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var records = await Task.WhenAll(ids.Select(id => GetJsonAsync(id, GettyPacer, "J. Paul Getty Museum", cancellationToken)));
        var converted = await Task.WhenAll(records.Select(item => ConvertGettyAsync(identity, originalQuery, item, cancellationToken, workTitle)));
        var artworks = converted.Where(item => item is not null).Cast<Artwork>().ToList();
        return new MuseumSourcePage(Merge([], artworks), ids.Count == pageSize);
    }

    private static async Task<Artwork?> ConvertGettyAsync(
        ArtistIdentity identity,
        string originalQuery,
        JsonElement item,
        CancellationToken cancellationToken,
        string workTitle = "")
    {
        if (!HasGettyCc0Rights(item)) return null;
        var artist = ReadYaleArtist(item);
        var title = FirstNonEmpty(GetString(item, "_label"), "Opera Getty");
        var confidence = IdentityConfidence(identity, originalQuery, artist, workTitle, title);
        if (confidence < 84) return null;
        var visualId = ReadFirstLinkedId(item, "shows");
        if (string.IsNullOrWhiteSpace(visualId)) return null;
        var visual = await GetJsonAsync(visualId, GettyPacer, "J. Paul Getty Museum", cancellationToken);
        var digitalId = ReadFirstLinkedId(visual, "digitally_shown_by");
        var media = string.IsNullOrWhiteSpace(digitalId)
            ? visual
            : await GetJsonAsync(digitalId, GettyPacer, "J. Paul Getty Museum", cancellationToken);
        if (!HasGettyCc0Rights(media)) return null;

        var manifest = FindStringRecursive(media, value =>
            value.Contains("media.getty.edu/iiif/manifest/", StringComparison.OrdinalIgnoreCase));
        IiifResolvedImage? resolved = null;
        if (!string.IsNullOrWhiteSpace(manifest))
            resolved = (await IiifClient.ResolveManifestAsync(manifest, 1, cancellationToken)).FirstOrDefault();
        if (resolved is null)
        {
            var image = FindStringRecursive(media, value =>
                value.Contains("media.getty.edu/iiif/image/", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(image))
            {
                var service = image;
                var fullMarker = service.IndexOf("/full/", StringComparison.OrdinalIgnoreCase);
                if (fullMarker > 0) service = service[..fullMarker];
                if (service.EndsWith("/info.json", StringComparison.OrdinalIgnoreCase)) service = service[..^10];
                resolved = await IiifClient.ResolveImageServiceAsync(
                    service, image, image, 0, 0, GetString(item, "_label"),
                    "https://creativecommons.org/publicdomain/zero/1.0/", cancellationToken);
            }
        }
        if (resolved is null) return null;

        var id = FirstNonEmpty(GetString(item, "id"), GetString(item, "@id"));
        var source = FindStringRecursive(item, value =>
            value.Contains("www.getty.edu/art/collection/object/", StringComparison.OrdinalIgnoreCase));
        source = FirstNonEmpty(source, id);
        return new Artwork(
            StableId("getty:" + id),
            FirstNonEmpty(GetString(item, "_label"), resolved.Label, "Opera Getty"),
            artist,
            resolved.OriginalUrl,
            resolved.PreviewUrl,
            source,
            resolved.Width,
            resolved.Height,
            0,
            resolved.Mime,
            "CC0",
            confidence,
            "Autore nella relazione Linked Art produced_by / carried_out_by del Getty Museum",
            $"Getty Museum SPARQL · Linked Art · immagine con subject_to CC0{(string.IsNullOrWhiteSpace(manifest) ? string.Empty : " · IIIF " + manifest)}",
            string.Empty,
            "Museo · J. Paul Getty Museum",
            resolved.Status,
            "https://creativecommons.org/publicdomain/zero/1.0/",
            source);
    }

    private static bool HasGettyCc0Rights(JsonElement item)
    {
        if (!item.TryGetProperty("subject_to", out var rights)) return false;
        return !string.IsNullOrWhiteSpace(FindStringRecursive(rights, value =>
            value.Contains("creativecommons.org/publicdomain/zero/1.0", StringComparison.OrdinalIgnoreCase) ||
            value.Equals("CC0", StringComparison.OrdinalIgnoreCase)));
    }

    private static async Task<MuseumSourcePage> SearchSmithsonianAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        CancellationToken cancellationToken,
        string workTitle = "")
    {
        const int pageSize = 20;
        var key = Volatile.Read(ref _smithsonianApiKey);
        if (string.IsNullOrWhiteSpace(key)) return new MuseumSourcePage([], false);
        var name = IdentityNames(identity, originalQuery, workTitle).First();
        var query = $"\"{name}\" AND online_media_type:\"Images\" AND media_usage:CC0";
        var url = "https://api.si.edu/openaccess/api/v1.0/search" +
            $"?api_key={Uri.EscapeDataString(key)}&q={Uri.EscapeDataString(query)}" +
            $"&start={(page - 1) * pageSize}&rows={pageSize}";
        var root = await GetJsonAsync(url, null, "Smithsonian Open Access", cancellationToken);
        if (!root.TryGetProperty("response", out var response)) return new MuseumSourcePage([], false);
        var rowCount = GetInt(response, "rowCount");
        var artworks = new List<Artwork>();
        if (response.TryGetProperty("rows", out var rows) && rows.ValueKind == JsonValueKind.Array)
        {
            foreach (var row in rows.EnumerateArray())
            {
                var artist = ReadSmithsonianArtist(row);
                var title = FirstNonEmpty(GetString(row, "title"), "Opera Smithsonian");
                var confidence = IdentityConfidence(identity, originalQuery, artist, workTitle, title);
                if (confidence < 84) continue;
                var source = FindStringRecursive(row, value =>
                    value.Contains("si.edu/object/", StringComparison.OrdinalIgnoreCase));
                source = FirstNonEmpty(source, GetString(row, "url"));
                if (!source.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    source = "https://www.si.edu/search?edan_q=" + Uri.EscapeDataString(GetString(row, "id"));
                var media = ReadSmithsonianMedia(row)
                    .Where(item => item.Access.Equals("CC0", StringComparison.OrdinalIgnoreCase))
                    .Take(4)
                    .ToList();
                foreach (var image in media)
                {
                    var original = FirstNonEmpty(image.MasterUrl, image.ContentUrl);
                    if (string.IsNullOrWhiteSpace(original)) continue;
                    artworks.Add(new Artwork(
                        StableId("smithsonian:" + GetString(row, "id") + ":" + original),
                        title,
                        artist,
                        original,
                        FirstNonEmpty(image.ThumbnailUrl, image.ContentUrl, original),
                        source,
                        image.Width,
                        image.Height,
                        0,
                        image.Mime,
                        "CC0",
                        confidence,
                        "Nome dell’autore nel gruppo descrittivo strutturato freetext.name del record Smithsonian",
                        "Smithsonian Open Access API · media.usage.access=CC0 · risorsa ad alta risoluzione",
                        string.Empty,
                        "Museo · Smithsonian Open Access",
                        image.MasterUrl.EndsWith(".tif", StringComparison.OrdinalIgnoreCase)
                            ? "TIFF master CC0 esposto dal record Smithsonian"
                            : "Massima risorsa CC0 esposta dal record Smithsonian",
                        "https://creativecommons.org/publicdomain/zero/1.0/",
                        source));
                }
            }
        }
        return new MuseumSourcePage(Merge([], artworks), page * pageSize < rowCount);
    }

    private static string ReadSmithsonianArtist(JsonElement row)
    {
        if (!row.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("freetext", out var freetext) ||
            !freetext.TryGetProperty("name", out var names) || names.ValueKind != JsonValueKind.Array)
            return string.Empty;
        foreach (var name in names.EnumerateArray())
        {
            var label = GetString(name, "label");
            if (!label.Contains("artist", StringComparison.OrdinalIgnoreCase) &&
                !label.Contains("maker", StringComparison.OrdinalIgnoreCase) &&
                !label.Contains("creator", StringComparison.OrdinalIgnoreCase)) continue;
            var value = GetString(name, "content");
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return string.Empty;
    }

    private static IEnumerable<SmithsonianMedia> ReadSmithsonianMedia(JsonElement row)
    {
        if (!row.TryGetProperty("content", out var content) ||
            !content.TryGetProperty("descriptiveNonRepeating", out var description) ||
            !description.TryGetProperty("online_media", out var online) ||
            !online.TryGetProperty("media", out var media) || media.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var item in media.EnumerateArray())
        {
            if (!GetString(item, "type").Contains("Image", StringComparison.OrdinalIgnoreCase)) continue;
            var access = item.TryGetProperty("usage", out var usage) ? GetString(usage, "access") : string.Empty;
            var bestUrl = string.Empty;
            var bestMime = "image/jpeg";
            var width = 0;
            var height = 0;
            long bestArea = -1;
            if (item.TryGetProperty("resources", out var resources) && resources.ValueKind == JsonValueKind.Array)
            {
                foreach (var resource in resources.EnumerateArray())
                {
                    var url = GetString(resource, "url");
                    if (string.IsNullOrWhiteSpace(url)) continue;
                    var resourceWidth = GetInt(resource, "width");
                    var resourceHeight = GetInt(resource, "height");
                    var area = resourceWidth * (long)resourceHeight;
                    var isTiff = url.EndsWith(".tif", StringComparison.OrdinalIgnoreCase) ||
                        GetString(resource, "label").Contains("TIFF", StringComparison.OrdinalIgnoreCase);
                    if (area < bestArea || (area == bestArea && !isTiff)) continue;
                    bestArea = area;
                    bestUrl = url;
                    width = resourceWidth;
                    height = resourceHeight;
                    bestMime = isTiff ? "image/tiff" : "image/jpeg";
                }
            }
            yield return new SmithsonianMedia(
                access,
                bestUrl,
                GetString(item, "content"),
                GetString(item, "thumbnail"),
                width,
                height,
                bestMime);
        }
    }

    private static async Task<MuseumSourcePage> SearchEuropeanaAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        CancellationToken cancellationToken,
        string workTitle = "")
    {
        const int pageSize = 20;
        var key = Volatile.Read(ref _europeanaApiKey);
        if (string.IsNullOrWhiteSpace(key)) return new MuseumSourcePage([], false);
        var name = IdentityNames(identity, originalQuery, workTitle).First();
        var isTitleOnly = string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label);
        var query = isTitleOnly ? $"title:\"{name}\"" : $"who:\"{name}\"";
        var url = "https://api.europeana.eu/record/v2/search.json" +
            $"?wskey={Uri.EscapeDataString(key)}&query={Uri.EscapeDataString(query)}" +
            $"&media=true&reusability=open&qf=TYPE%3AIMAGE&profile=rich&rows={pageSize}&start={(page - 1) * pageSize + 1}";
        var root = await GetJsonAsync(url, null, "Europeana", cancellationToken);
        var total = GetInt(root, "totalResults");
        var artworks = new List<Artwork>();
        if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in items.EnumerateArray())
            {
                var rightsValues = ReadStrings(item, "rights").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                // Mixed-rights records require per-image rights resolution: do not infer the most permissive one.
                if (rightsValues.Count != 1) continue;
                var rights = rightsValues[0];
                var imageLicense = ArtworkRights.OpenImageLicense(rights);
                if (imageLicense is null) continue;
                var artist = FirstNonEmpty(ReadFirstString(item, "dcCreator"), ReadFirstString(item, "edmAgentLabel"));
                var title = FirstNonEmpty(ReadFirstString(item, "title"), "Opera Europeana");
                var confidence = IdentityConfidence(identity, originalQuery, artist, workTitle, title);
                if (confidence < 84) continue;
                var originals = ReadStrings(item, "edmIsShownBy")
                    .Concat(ReadStrings(item, "edmHasView"))
                    .Where(value => value.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(3)
                    .ToList();
                var probes = await Task.WhenAll(originals.Select(value => ImageProbeClient.ProbeAsync(value, null, cancellationToken)));
                var source = FirstNonEmpty(ReadFirstString(item, "edmIsShownAt"), StripQuery(GetString(item, "guid")));
                for (var index = 0; index < originals.Count; index++)
                {
                    var probe = probes[index];
                    artworks.Add(new Artwork(
                        StableId("europeana:" + GetString(item, "id") + ":" + originals[index]),
                        title + (index == 0 ? string.Empty : $" · immagine {index + 1}"),
                        artist,
                        originals[index],
                        FirstNonEmpty(ReadFirstString(item, "edmPreview"), originals[index]),
                        source,
                        probe.Width,
                        probe.Height,
                        probe.Bytes,
                        probe.Mime,
                        imageLicense,
                        confidence,
                        "Autore nel campo dcCreator/edmAgentLabel del record Europeana",
                        "Europeana Search API · licenza aperta dichiarata dal fornitore",
                        string.Empty,
                        "Museo · Europeana",
                        "File multimediale massimo indicato dal fornitore Europeana",
                        rights,
                        source));
                }
            }
        }
        return new MuseumSourcePage(Merge([], artworks), page * pageSize < total);
    }

    private static async Task<MuseumSourcePage> SearchHarvardAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        CancellationToken cancellationToken,
        string workTitle = "")
    {
        const int pageSize = 20;
        var key = Volatile.Read(ref _harvardApiKey);
        if (string.IsNullOrWhiteSpace(key)) return new MuseumSourcePage([], false);
        var name = IdentityNames(identity, originalQuery, workTitle).First();
        var isTitleOnly = string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label);
        var queryParam = isTitleOnly ? $"title={Uri.EscapeDataString(name)}" : $"person={Uri.EscapeDataString(name)}";
        var url = "https://api.harvardartmuseums.org/object" +
            $"?apikey={Uri.EscapeDataString(key)}&{queryParam}" +
            $"&hasimage=1&size={pageSize}&page={page}";
        var root = await GetJsonAsync(url, null, "Harvard Art Museums", cancellationToken);
        var pages = root.TryGetProperty("info", out var info) ? GetInt(info, "pages") : 0;
        var artworks = new List<Artwork>();
        if (root.TryGetProperty("records", out var records) && records.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in records.EnumerateArray())
            {
                if (GetInt(item, "imagepermissionlevel") != 0) continue;
                var artist = ReadHarvardArtist(item);
                var title = FirstNonEmpty(GetString(item, "title"), $"Opera {GetInt(item, "id")}");
                var confidence = IdentityConfidence(identity, originalQuery, artist, workTitle, title);
                if (confidence < 84) continue;
                var id = GetInt(item, "id");
                var imageUrl = GetString(item, "primaryimageurl").Replace("http://", "https://", StringComparison.OrdinalIgnoreCase);
                if (string.IsNullOrWhiteSpace(imageUrl)) continue;
                var resolved = await IiifClient.ResolveImageServiceAsync(
                    imageUrl, imageUrl + "/full/full/0/default.jpg", imageUrl + "/full/1200,/0/default.jpg",
                    0, 0, GetString(item, "title"), "Harvard imagepermissionlevel=0", cancellationToken);
                if (resolved is null) continue;
                var source = GetString(item, "url").Replace("http://", "https://", StringComparison.OrdinalIgnoreCase);
                artworks.Add(new Artwork(
                    StableId("harvard:" + id),
                    title,
                    artist,
                    resolved.OriginalUrl,
                    resolved.PreviewUrl,
                    source,
                    resolved.Width,
                    resolved.Height,
                    0,
                    resolved.Mime,
                    "Harvard Open Access",
                    confidence,
                    "Autore nel campo strutturato people[] con ruolo Artist del catalogo Harvard",
                    "Harvard Art Museums API · imagepermissionlevel=0 · IIIF",
                    string.Empty,
                    "Museo · Harvard Art Museums",
                    resolved.Status,
                    "imagepermissionlevel=0",
                    source));
            }
        }
        return new MuseumSourcePage(Merge([], artworks), page < pages);
    }

    private static string ReadHarvardArtist(JsonElement item)
    {
        if (!item.TryGetProperty("people", out var people) || people.ValueKind != JsonValueKind.Array) return string.Empty;
        foreach (var person in people.EnumerateArray())
        {
            if (!GetString(person, "role").Equals("Artist", StringComparison.OrdinalIgnoreCase)) continue;
            return FirstNonEmpty(GetString(person, "name"), GetString(person, "displayname"));
        }
        return string.Empty;
    }

    private static IEnumerable<string> ReadStrings(JsonElement item, string property)
    {
        if (!item.TryGetProperty(property, out var value)) yield break;
        if (value.ValueKind == JsonValueKind.String)
        {
            var text = value.GetString();
            if (!string.IsNullOrWhiteSpace(text)) yield return text;
            yield break;
        }
        if (value.ValueKind != JsonValueKind.Array) yield break;
        foreach (var child in value.EnumerateArray())
            if (child.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(child.GetString()))
                yield return child.GetString()!;
    }

    private static string ReadFirstString(JsonElement item, string property) => ReadStrings(item, property).FirstOrDefault() ?? string.Empty;

    private static bool IsStrictPublicDomain(string rights) =>
        rights.Contains("creativecommons.org/publicdomain/zero/1.0", StringComparison.OrdinalIgnoreCase) ||
        rights.Contains("creativecommons.org/publicdomain/mark/1.0", StringComparison.OrdinalIgnoreCase);

    private static string StripQuery(string value)
    {
        var marker = value.IndexOf('?');
        return marker > 0 ? value[..marker] : value;
    }

    private static IEnumerable<string> ReadOrderedItemIds(JsonElement root)
    {
        if (!root.TryGetProperty("orderedItems", out var items) || items.ValueKind != JsonValueKind.Array) yield break;
        foreach (var item in items.EnumerateArray())
        {
            var id = item.ValueKind == JsonValueKind.String
                ? item.GetString() ?? string.Empty
                : FirstNonEmpty(GetString(item, "id"), GetString(item, "@id"));
            if (!string.IsNullOrWhiteSpace(id)) yield return id;
        }
    }

    private static string ReadYaleArtist(JsonElement item)
    {
        if (!item.TryGetProperty("produced_by", out var production) || production.ValueKind != JsonValueKind.Object)
            return string.Empty;
        if (!production.TryGetProperty("part", out var parts) || parts.ValueKind != JsonValueKind.Array)
            return string.Empty;
        foreach (var part in parts.EnumerateArray())
        {
            if (!part.TryGetProperty("carried_out_by", out var agents) || agents.ValueKind != JsonValueKind.Array) continue;
            foreach (var agent in agents.EnumerateArray())
            {
                var label = FirstNonEmpty(GetString(agent, "_label"), GetString(agent, "label"));
                if (!string.IsNullOrWhiteSpace(label)) return label;
            }
        }
        return string.Empty;
    }

    private static string ReadYaleOwner(JsonElement item)
    {
        if (!item.TryGetProperty("current_owner", out var owners) || owners.ValueKind != JsonValueKind.Array)
            return string.Empty;
        foreach (var owner in owners.EnumerateArray())
        {
            var label = FirstNonEmpty(GetString(owner, "_label"), GetString(owner, "label"));
            if (!string.IsNullOrWhiteSpace(label)) return label;
        }
        return string.Empty;
    }

    private static string FindStringRecursive(JsonElement element, Func<string, bool> predicate)
    {
        if (element.ValueKind == JsonValueKind.String)
        {
            var value = element.GetString() ?? string.Empty;
            return predicate(value) ? value : string.Empty;
        }
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
            {
                var found = FindStringRecursive(child, predicate);
                if (!string.IsNullOrWhiteSpace(found)) return found;
            }
        }
        else if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var found = FindStringRecursive(property.Value, predicate);
                if (!string.IsNullOrWhiteSpace(found)) return found;
            }
        }
        return string.Empty;
    }

    private static bool IsOpenRights(string rights)
    {
        var value = rights.ToLowerInvariant();
        return value.Contains("publicdomain") || value.Contains("creativecommons.org/publicdomain") ||
            value.Contains("no copyright") || value.Contains("cc0");
    }

    private static string RightsLabel(string rights) =>
        rights.Contains("zero", StringComparison.OrdinalIgnoreCase) || rights.Contains("cc0", StringComparison.OrdinalIgnoreCase)
            ? "CC0"
            : "Public Domain";

    internal static (string Artist, int Confidence, string Evidence) ClevelandArtist(
        ArtistIdentity identity,
        string originalQuery,
        JsonElement item,
        string workTitle = "")
    {
        var bestArtist = string.Empty;
        var bestDescription = string.Empty;
        var bestScore = 0;
        var title = GetString(item, "title");
        if (item.TryGetProperty("creators", out var creators) && creators.ValueKind == JsonValueKind.Array)
        {
            foreach (var creator in creators.EnumerateArray())
            {
                var role = GetString(creator, "role");
                if (!string.IsNullOrWhiteSpace(role) && !role.Contains("artist", StringComparison.OrdinalIgnoreCase)) continue;
                var description = GetString(creator, "description");
                var name = CreatorName(description);
                var score = IdentityConfidence(identity, originalQuery, name, workTitle, title);
                if (score <= bestScore) continue;
                bestScore = score;
                bestArtist = name;
                bestDescription = description;
            }
        }
        if (bestScore == 0 && string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label) && !string.IsNullOrWhiteSpace(workTitle))
        {
            bestScore = IdentityConfidence(identity, originalQuery, string.Empty, workTitle, title);
        }
        return (
            bestArtist,
            bestScore,
            string.IsNullOrWhiteSpace(bestDescription)
                ? (bestScore >= 84 ? "Titolo dell'opera nel catalogo Cleveland Museum of Art" : "Autore non verificato nel campo creators")
                : $"Autore nel campo strutturato creators con ruolo artist: {bestDescription}");
    }

    internal static bool TryClevelandImage(JsonElement item, out MuseumImage image)
    {
        image = new MuseumImage(string.Empty, string.Empty, 0, 0, 0, "image/jpeg", string.Empty);
        if (!item.TryGetProperty("images", out var images) || images.ValueKind != JsonValueKind.Object) return false;
        var preview = images.TryGetProperty("web", out var web) ? GetString(web, "url") : string.Empty;
        foreach (var choice in new[] { "full", "print", "web" })
        {
            if (!images.TryGetProperty(choice, out var candidate) || candidate.ValueKind != JsonValueKind.Object) continue;
            var url = GetString(candidate, "url");
            if (string.IsNullOrWhiteSpace(url)) continue;
            var mime = url.EndsWith(".tif", StringComparison.OrdinalIgnoreCase) || url.EndsWith(".tiff", StringComparison.OrdinalIgnoreCase)
                ? "image/tiff"
                : url.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg";
            image = new MuseumImage(
                url,
                FirstNonEmpty(preview, url),
                GetInt(candidate, "width"),
                GetInt(candidate, "height"),
                GetLong(candidate, "filesize"),
                mime,
                choice == "full" ? "File master completo esposto dal museo" : "Massima derivata esposta dal museo");
            return true;
        }
        return false;
    }

    internal static string SmkArtist(JsonElement item)
    {
        if (item.TryGetProperty("production", out var production) && production.ValueKind == JsonValueKind.Array)
            foreach (var creator in production.EnumerateArray())
            {
                var value = GetString(creator, "creator");
                if (!string.IsNullOrWhiteSpace(value)) return value;
            }
        if (item.TryGetProperty("artist", out var artists) && artists.ValueKind == JsonValueKind.Array)
            foreach (var artist in artists.EnumerateArray())
                if (artist.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(artist.GetString())) return artist.GetString()!;
        return string.Empty;
    }

    internal static string SmkTitle(JsonElement item)
    {
        if (!item.TryGetProperty("titles", out var titles) || titles.ValueKind != JsonValueKind.Array) return string.Empty;
        foreach (var title in titles.EnumerateArray())
        {
            var value = GetString(title, "title");
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return string.Empty;
    }

    internal static int IdentityConfidence(
        ArtistIdentity identity,
        string originalQuery,
        string sourceArtist,
        string workTitle = "",
        string sourceTitle = "")
    {
        if (string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label) && !string.IsNullOrWhiteSpace(workTitle))
        {
            var normWork = Normalize(workTitle);
            var normTitle = Normalize(sourceTitle);
            if (!string.IsNullOrWhiteSpace(normTitle))
            {
                if (normTitle == normWork) return 96;
                if (normTitle.Contains(normWork, StringComparison.Ordinal) || normWork.Contains(normTitle, StringComparison.Ordinal)) return 92;
                var tokens = normWork.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => t.Length > 2 && !IsCommonStopWord(t)).ToList();
                if (tokens.Count > 0 && tokens.All(t => normTitle.Contains(t, StringComparison.Ordinal))) return 88;
                if (tokens.Count > 0 && tokens.Any(t => normTitle.Contains(t, StringComparison.Ordinal))) return 85;
            }
            return 0;
        }

        var source = Normalize(sourceArtist);
        if (string.IsNullOrWhiteSpace(source)) return 0;
        foreach (var name in CoreIdentityNames(identity, originalQuery, workTitle))
        {
            var target = Normalize(name);
            if (string.IsNullOrWhiteSpace(target)) continue;
            if (source == target) return 99;
            if (source.StartsWith(target + " ", StringComparison.Ordinal) ||
                source.StartsWith(target + ",", StringComparison.Ordinal) ||
                source.StartsWith(target + " (", StringComparison.Ordinal)) return 94;
            if (ContainsWholePhrase(source, target)) return 88;
        }
        foreach (var name in CoreIdentityNames(identity, originalQuery, workTitle).SelectMany(DerivedNameVariants))
        {
            var target = Normalize(name);
            if (string.IsNullOrWhiteSpace(target)) continue;
            if (source == target) return 91;
            if (source.StartsWith(target + " ", StringComparison.Ordinal)) return 89;
            if (ContainsWholePhrase(source, target)) return 86;
        }
        return 0;
    }

    private static bool IsCommonStopWord(string word) =>
        word is "il" or "lo" or "la" or "i" or "gli" or "le" or "un" or "uno" or "una"
             or "del" or "dello" or "della" or "dei" or "degli" or "delle"
             or "di" or "da" or "in" or "con" or "su" or "per" or "tra" or "fra"
             or "the" or "of" or "and" or "at" or "to" or "by";

    private static IEnumerable<string> IdentityNames(ArtistIdentity identity, string originalQuery, string workTitle = "") =>
        CoreIdentityNames(identity, originalQuery, workTitle)
            .Concat(CoreIdentityNames(identity, originalQuery, workTitle).SelectMany(DerivedNameVariants))
            .DistinctBy(Normalize);

    private static IEnumerable<string> CoreIdentityNames(ArtistIdentity identity, string originalQuery, string workTitle = "")
    {
        var names = new[] { identity.Label, originalQuery }
            .Concat(identity.Aliases)
            .Where(value => !string.IsNullOrWhiteSpace(value) && value.Trim().Length >= 3);
        var list = names.ToList();
        if (list.Count == 0 && !string.IsNullOrWhiteSpace(workTitle) && workTitle.Trim().Length >= 3)
            return [workTitle.Trim()];
        return list.DistinctBy(Normalize);
    }

    private static IEnumerable<string> DerivedNameVariants(string name)
    {
        var parts = Spaces.Replace(WebUtility.HtmlDecode(name ?? string.Empty), " ")
            .Trim()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => Regex.Replace(part, @"[^\p{L}\p{N}]", string.Empty))
            .Where(part => part.Length > 0)
            .ToArray();
        if (parts.Length < 2) yield break;
        var surname = parts[^1];
        if (surname.Length >= 4) yield return surname;
        yield return $"{string.Join(" ", parts[..^1].Select(part => part[0]))} {surname}";
        yield return $"{surname} {string.Join(" ", parts[..^1])}";
    }

    private static bool ContainsWholePhrase(string source, string target) =>
        Regex.IsMatch(source, $@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(target)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase);

    private static string CreatorName(string description)
    {
        var clean = Spaces.Replace(WebUtility.HtmlDecode(description ?? string.Empty), " ").Trim();
        var parenthesis = clean.IndexOf(" (", StringComparison.Ordinal);
        return parenthesis > 0 ? clean[..parenthesis].Trim() : clean;
    }

    private static string Normalize(string value)
    {
        var decomposed = Spaces.Replace(WebUtility.HtmlDecode(value ?? string.Empty), " ").Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        }
        return Spaces.Replace(builder.ToString(), " ").Trim();
    }

    private static List<Artwork> Merge(IEnumerable<Artwork> first, IEnumerable<Artwork> second) =>
        first.Concat(second)
            .GroupBy(item => $"{item.Provider}|{item.SourceUrl}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.Confidence)
                .ThenByDescending(item => item.Width * (long)item.Height)
                .First())
            .OrderByDescending(item => item.Confidence)
            .ThenByDescending(item => item.Width * (long)item.Height)
            .ToList();

    private static async Task<JsonElement> GetJsonAsync(
        string url,
        RequestPacer? pacer,
        string source,
        CancellationToken cancellationToken)
    {
        var effectivePacer = pacer ?? DefaultPacer;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            await effectivePacer.WaitAsync(cancellationToken);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (url.Contains("data.getty.edu/museum/collection/sparql", StringComparison.OrdinalIgnoreCase))
                request.Headers.TryAddWithoutValidation("Accept", "application/sparql-results+json, application/json;q=0.9");
            else if (source.Equals("J. Paul Getty Museum", StringComparison.Ordinal))
                request.Headers.TryAddWithoutValidation("Accept", "application/ld+json, application/json;q=0.9");
            var email = Volatile.Read(ref _contactEmail);
            if (source.StartsWith("Art Institute", StringComparison.Ordinal))
                request.Headers.TryAddWithoutValidation("AIC-User-Agent",
                    SettingsStore.IsValidContactEmail(email)
                    ? $"ArtUro/2.6.0 ({email})"
                    : "ArtUro/2.6.0");
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.IsSuccessStatusCode)
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                return document.RootElement.Clone();
            }
            if (response.StatusCode != HttpStatusCode.TooManyRequests && (int)response.StatusCode < 500)
                response.EnsureSuccessStatusCode();
            var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMilliseconds(750 * Math.Pow(2, attempt));
            effectivePacer.Postpone(delay);
            await Task.Delay(delay, cancellationToken);
        }
        throw new HttpRequestException($"{source} non ha risposto dopo diversi tentativi.");
    }

    private static string StripInfoJson(string value) => value.EndsWith("/info.json", StringComparison.OrdinalIgnoreCase)
        ? value[..^10]
        : value;

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;

    private static string GetString(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return string.Empty;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.GetRawText(),
            _ => string.Empty
        };
    }

    private static int GetInt(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return 0;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        if (value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)) return number;
        return 0;
    }

    private static long GetLong(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return 0;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)) return number;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var real)) return (long)Math.Round(real);
        if (value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)) return number;
        return 0;
    }

    private static bool GetBool(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) &&
        (value.ValueKind == JsonValueKind.True ||
         value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var parsed) && parsed);

    private static int StableId(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return BitConverter.ToInt32(hash, 0) & int.MaxValue;
    }

    private static string BuildUserAgent()
    {
        var email = Volatile.Read(ref _contactEmail);
        return SettingsStore.IsValidContactEmail(email)
            ? $"ArtUro/2.6.0 ({email})"
            : "ArtUro/2.6.0";
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(12),
            PooledConnectionLifetime = TimeSpan.FromMinutes(8)
        }) { Timeout = TimeSpan.FromSeconds(90) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(BuildUserAgent());
        return client;
    }
}

internal sealed record MuseumSearchOutcome(List<Artwork> Artworks, bool FromCache, int? NextPage);
internal sealed record MuseumSourcePage(List<Artwork> Artworks, bool HasMore, bool Cacheable = true);
internal sealed record MuseumSourceAttempt(string Source, MuseumSourcePage Page, Exception? Error);
internal sealed record MuseumImage(
    string OriginalUrl,
    string PreviewUrl,
    int Width,
    int Height,
    long Bytes,
    string Mime,
    string Status);

internal sealed record SmithsonianMedia(
    string Access,
    string MasterUrl,
    string ContentUrl,
    string ThumbnailUrl,
    int Width,
    int Height,
    string Mime);
