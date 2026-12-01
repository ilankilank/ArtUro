using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AtelierIndexDesktop;

/// <summary>
/// Ricerca i cataloghi delle case d'asta indicizzati da Invaluable. La ricerca
/// usa esclusivamente il facet strutturato artistName: una parola presente nel
/// titolo o nella descrizione del lotto non basta quindi ad attribuire l'opera.
/// </summary>
internal static class AuctionClient
{
    // Sospesa in attesa di un accordo con Invaluable per l'accesso automatico.
    public static bool IsEnabled { get; } = false;

    private const string InvaluableRoot = "https://www.invaluable.com/";
    private const string SearchPage = "https://www.invaluable.com/search?keyword=";
    private const string ImageRoot = "https://image.invaluable.com/housePhotos/";
    private const int BatchPageSize = 1000;
    private const int RegularArchivePageSize = 1000;
    private const int RegularUpcomingPageSize = 1000;
    private const int CompletePageSize = 1000;
    private const int CompleteArchivePages = 5;
    private const int CompleteUpcomingPages = 2;
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly RequestPacer ApiPacer = new(TimeSpan.FromMilliseconds(275));
    private static readonly SemaphoreSlim ConfigurationGate = new(1, 1);
    private static readonly SemaphoreSlim ImageProbeSlots = new(20, 20);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<string>> ArtistNamesCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Regex InitialState = new(
        @"window\.__APP_INITIAL_STATE__\s*=\s*(?<json>\{[^\r\n]+\})",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex ParentheticalYears = new(
        @"\([^)]*\b(?:18|19|20)\d{2}\b[^)]*\)|\[[^]]*\b(?:18|19|20)\d{2}\b[^]]*\]|\b(?:18|19|20)\d{2}\b",
        RegexOptions.Compiled);
    private static readonly Regex ReducedImageSuffix = new(
        @"_(?:mid|large|small|thumb|thumbnail)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static AuctionConfiguration? _configuration;

    public static async Task<AuctionSearchOutcome> SearchAsync(
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken) =>
        await SearchAsync(identity, originalQuery, completeInventory, string.Empty, progress, cancellationToken);

    public static async Task<AuctionSearchOutcome> SearchAsync(
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        string workTitle,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!IsEnabled) return new AuctionSearchOutcome([], false, null);

        var cacheQuery = CacheQuery(originalQuery, workTitle);
        if (LocalCache.TryReadAuctionSearch(identity, cacheQuery, completeInventory, out var cached, out var cachedPage))
        {
            progress?.Report(new SearchProgress(
                $"Case d'asta dalla cache: {cached.Count:N0}", cached.Count, cached.Count, cached));
            return new AuctionSearchOutcome(cached, true, cachedPage);
        }

        var configQuery = string.IsNullOrWhiteSpace(originalQuery) ? (string.IsNullOrWhiteSpace(workTitle) ? "art" : workTitle) : originalQuery;
        var configuration = await GetConfigurationAsync(configQuery, cancellationToken);
        progress?.Report(new SearchProgress("Case d'asta: identificazione del campo autore…", 0, 0, null));
        var artistNames = await ResolveCatalogArtistNamesAsync(configuration, identity, originalQuery, cancellationToken);
        if (artistNames.Count == 0)
        {
            LocalCache.WriteAuctionSearch(identity, cacheQuery, completeInventory, [], null);
            return new AuctionSearchOutcome([], false, null);
        }

        var hits = new List<AuctionHit>();
        var hasMore = false;
        if (completeInventory)
        {
            for (var page = 0; page < CompleteUpcomingPages; page++)
            {
                var batch = await QueryIndexAsync(
                    configuration, "upcoming_lots_prod", artistNames, page, BatchPageSize, workTitle, cancellationToken);
                hits.AddRange(batch.Hits);
                progress?.Report(new SearchProgress(
                    $"Case d'asta: lotti correnti {page + 1}/{CompleteUpcomingPages}; trovati {hits.Count:N0}",
                    hits.Count, hits.Count, null));
                if (page + 1 >= batch.PageCount) break;
            }

            for (var page = 0; page < CompleteArchivePages; page++)
            {
                var batch = await QueryIndexAsync(
                    configuration, "archive_prod", artistNames, page, BatchPageSize, workTitle, cancellationToken);
                hits.AddRange(batch.Hits);
                progress?.Report(new SearchProgress(
                    $"Case d'asta: archivio {page + 1}/{CompleteArchivePages}; trovati {hits.Count:N0}",
                    hits.Count, hits.Count, null));
                if (page + 1 >= batch.PageCount) break;
            }
        }
        else
        {
            var upcomingTask = QueryIndexAsync(
                configuration, "upcoming_lots_prod", artistNames, 0, BatchPageSize, workTitle, cancellationToken);
            var archiveTask = QueryIndexAsync(
                configuration, "archive_prod", artistNames, 0, BatchPageSize, workTitle, cancellationToken);
            await Task.WhenAll(upcomingTask, archiveTask);
            var upcoming = await upcomingTask;
            var archive = await archiveTask;
            hits.AddRange(upcoming.Hits);
            hits.AddRange(archive.Hits);
            hasMore = upcoming.PageCount > 1 || archive.PageCount > 1;
        }

        var distinct = DistinctHits(hits);
        var artworks = await ToArtworksAsync(distinct, progress, cancellationToken);
        int? nextPage = !completeInventory && hasMore ? 1 : null;
        LocalCache.WriteAuctionSearch(identity, cacheQuery, completeInventory, artworks, nextPage);
        progress?.Report(new SearchProgress(
            $"Case d'asta: {artworks.Count:N0} immagini con autore catalogato",
            hits.Count, artworks.Count, artworks));
        return new AuctionSearchOutcome(artworks, false, nextPage);
    }

    public static async Task<AuctionSearchOutcome> LoadMoreAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        List<Artwork> existing,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken) =>
        await LoadMoreAsync(identity, originalQuery, page, existing, string.Empty, progress, cancellationToken);

    public static async Task<AuctionSearchOutcome> LoadMoreAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        List<Artwork> existing,
        string workTitle,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!IsEnabled) return new AuctionSearchOutcome([], false, null);

        var configQuery = string.IsNullOrWhiteSpace(originalQuery) ? (string.IsNullOrWhiteSpace(workTitle) ? "art" : workTitle) : originalQuery;
        var configuration = await GetConfigurationAsync(configQuery, cancellationToken);
        var artistNames = await ResolveCatalogArtistNamesAsync(configuration, identity, originalQuery, cancellationToken);
        if (artistNames.Count == 0) return new AuctionSearchOutcome(existing, false, null);

        var upcomingTask = QueryIndexAsync(
            configuration, "upcoming_lots_prod", artistNames, page, BatchPageSize, workTitle, cancellationToken);
        var archiveTask = QueryIndexAsync(
            configuration, "archive_prod", artistNames, page, BatchPageSize, workTitle, cancellationToken);
        await Task.WhenAll(upcomingTask, archiveTask);
        var upcoming = await upcomingTask;
        var archive = await archiveTask;
        var additionalHits = DistinctHits(upcoming.Hits.Concat(archive.Hits));
        var additional = await ToArtworksAsync(additionalHits, progress, cancellationToken);
        var merged = existing
            .Concat(additional)
            .GroupBy(item => item.OriginalUrl, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
        int? nextPage = page + 1 < Math.Max(upcoming.PageCount, archive.PageCount) ? page + 1 : null;
        LocalCache.WriteAuctionSearch(identity, CacheQuery(originalQuery, workTitle), false, merged, nextPage);
        progress?.Report(new SearchProgress(
            $"Case d'asta: pagina {page + 1}; nuove immagini {additional.Count:N0}",
            additionalHits.Count, additional.Count, merged));
        return new AuctionSearchOutcome(merged, false, nextPage);
    }

    private static async Task<AuctionConfiguration> GetConfigurationAsync(
        string query,
        CancellationToken cancellationToken)
    {
        if (_configuration is not null) return _configuration;
        await ConfigurationGate.WaitAsync(cancellationToken);
        try
        {
            if (_configuration is not null) return _configuration;
            using var request = new HttpRequestMessage(HttpMethod.Get, SearchPage + Uri.EscapeDataString(query));
            using var response = await SendWithRetryAsync(request, cancellationToken);
            response.EnsureSuccessStatusCode();
            var html = await response.Content.ReadAsStringAsync(cancellationToken);
            var match = InitialState.Match(html);
            if (!match.Success)
                throw new InvalidOperationException("La configurazione pubblica dell'archivio d'aste non è disponibile.");

            using var document = JsonDocument.Parse(match.Groups["json"].Value);
            var root = document.RootElement;
            var appId = GetString(root, "alogliaId");
            var apiKey = GetString(root, "algoliaAPI");
            if (string.IsNullOrWhiteSpace(appId) || string.IsNullOrWhiteSpace(apiKey))
                throw new InvalidOperationException("L'archivio d'aste non ha esposto le credenziali di ricerca pubbliche.");
            _configuration = new AuctionConfiguration(appId, apiKey);
            return _configuration;
        }
        finally
        {
            ConfigurationGate.Release();
        }
    }

    private static async Task<List<string>> ResolveCatalogArtistNamesAsync(
        AuctionConfiguration configuration,
        ArtistIdentity identity,
        string originalQuery,
        CancellationToken cancellationToken)
    {
        var cacheKey = $"{identity.Label}|{originalQuery}";
        if (ArtistNamesCache.TryGetValue(cacheKey, out var cached) && cached.Count > 0)
            return cached;

        var knownNames = new[] { identity.Label, originalQuery }
            .Concat(identity.Aliases)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(10)
            .ToList();
        var candidateCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in knownNames)
        {
            var values = await QueryArtistFacetAsync(configuration, name, cancellationToken);
            foreach (var value in values)
            {
                candidateCounts[value.Value] = Math.Max(
                    candidateCounts.GetValueOrDefault(value.Value), value.Count);
            }
        }

        var normalizedKnown = knownNames
            .Select(NormalizeName)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var fullKnown = normalizedKnown
            .Where(name => NameTokens(name).Count >= 2)
            .ToList();
        var comparisonNames = fullKnown.Count > 0 ? fullKnown : normalizedKnown;

        var resolved = candidateCounts
            .Select(pair => new
            {
                Name = pair.Key,
                pair.Value,
                Score = comparisonNames.Count == 0
                    ? 0
                    : comparisonNames.Max(known => CatalogNameScore(NormalizeName(pair.Key), known))
            })
            .Where(item => item.Score >= (fullKnown.Count > 0 ? 94 : 96))
            .OrderByDescending(item => item.Score)
            .ThenByDescending(item => item.Value)
            .Take(8)
            .Select(item => item.Name)
            .ToList();

        if (resolved.Count > 0)
            ArtistNamesCache[cacheKey] = resolved;

        return resolved;
    }

    private static async Task<List<FacetValue>> QueryArtistFacetAsync(
        AuctionConfiguration configuration,
        string query,
        CancellationToken cancellationToken)
    {
        var url = configuration.Endpoint("archive_prod/facets/artistName/query");
        using var request = CreateAlgoliaRequest(
            configuration,
            url,
            JsonSerializer.Serialize(new { facetQuery = query, maxFacetHits = 12 }));
        using var response = await SendWithRetryAsync(request, cancellationToken, pace: true);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        if (!document.RootElement.TryGetProperty("facetHits", out var hits) || hits.ValueKind != JsonValueKind.Array)
            return [];
        return hits.EnumerateArray()
            .Select(item => new FacetValue(GetString(item, "value"), GetInt(item, "count")))
            .Where(item => !string.IsNullOrWhiteSpace(item.Value))
            .ToList();
    }

    private static async Task<AuctionPage> QueryIndexAsync(
        AuctionConfiguration configuration,
        string index,
        IReadOnlyList<string> artistNames,
        int page,
        int pageSize,
        string workTitle,
        CancellationToken cancellationToken)
    {
        if (artistNames.Count == 0) return new AuctionPage([], 0);
        var artistFilters = artistNames.Select(name => $"artistName:{name}").ToArray();
        var payload = JsonSerializer.Serialize(new
        {
            query = workTitle.Trim(),
            page,
            hitsPerPage = pageSize,
            facetFilters = new object[] { artistFilters, "hasImage:true" },
            attributesToRetrieve = new[]
            {
                "objectID", "lotRef", "lotNumber", "lotTitle", "lotDescription",
                "artistName", "artistRef", "houseName", "houseRef", "photoPath",
                "hasImage", "dateTimeLocal"
            }
        });
        using var request = CreateAlgoliaRequest(
            configuration,
            configuration.Endpoint($"{index}/query"),
            payload);
        using var response = await SendWithRetryAsync(request, cancellationToken, pace: true);
        response.EnsureSuccessStatusCode();
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var root = document.RootElement;
        var pageCount = Math.Max(0, GetInt(root, "nbPages"));
        if (!root.TryGetProperty("hits", out var hitArray) || hitArray.ValueKind != JsonValueKind.Array)
            return new AuctionPage([], pageCount);

        var hits = new List<AuctionHit>();
        foreach (var item in hitArray.EnumerateArray())
        {
            var photoPath = GetString(item, "photoPath").TrimStart('/');
            var artistName = PlainText(GetString(item, "artistName"));
            var lotRef = GetString(item, "lotRef");
            if (string.IsNullOrWhiteSpace(photoPath) ||
                string.IsNullOrWhiteSpace(artistName) ||
                string.IsNullOrWhiteSpace(lotRef)) continue;
            hits.Add(new AuctionHit(
                GetString(item, "objectID"),
                lotRef,
                GetString(item, "lotNumber"),
                PlainText(GetString(item, "lotTitle")),
                PlainText(GetString(item, "lotDescription")),
                artistName,
                PlainText(GetString(item, "houseName")),
                photoPath,
                index));
        }
        return new AuctionPage(hits, pageCount);
    }

    private static HttpRequestMessage CreateAlgoliaRequest(
        AuctionConfiguration configuration,
        string url,
        string json)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("X-Algolia-Application-Id", configuration.ApplicationId);
        request.Headers.TryAddWithoutValidation("X-Algolia-API-Key", configuration.ApiKey);
        return request;
    }

    private static List<AuctionHit> DistinctHits(IEnumerable<AuctionHit> hits) => hits
        .Where(hit => !string.IsNullOrWhiteSpace(hit.PhotoPath))
        .GroupBy(hit => hit.PhotoPath, StringComparer.OrdinalIgnoreCase)
        .Select(group => group.First())
        .ToList();

    private static async Task<List<Artwork>> ToArtworksAsync(
        IReadOnlyList<AuctionHit> hits,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (hits.Count == 0) return [];

        var artworks = new List<Artwork>(hits.Count);
        for (var index = 0; index < hits.Count; index++)
        {
            var hit = hits[index];
            var previewUrl = ImageRoot + hit.PhotoPath.TrimStart('/');
            var originalUrl = BuildOriginalImageUrl(hit.PhotoPath);
            var sourceUrl = $"https://www.invaluable.com/auction-lot/-{Uri.EscapeDataString(hit.LotNumber)}-c-{Uri.EscapeDataString(hit.LotRef)}";
            var house = string.IsNullOrWhiteSpace(hit.HouseName) ? "casa d'asta" : hit.HouseName;
            var title = string.IsNullOrWhiteSpace(hit.Title) ? $"Lotto {hit.LotNumber}" : hit.Title;
            artworks.Add(new Artwork(
                StableId(hit.ObjectId + "|" + hit.LotRef),
                title,
                hit.ArtistName,
                originalUrl,
                previewUrl,
                sourceUrl,
                0,
                0,
                0,
                "image/jpeg",
                "diritti riservati",
                98,
                $"campo autore del catalogo: {hit.ArtistName}",
                $"Invaluable · {house} · artistName · {hit.PhotoPath}",
                string.Empty,
                $"Asta · {house}",
                "Originale Invaluable verificato",
                string.Empty,
                InvaluableRoot));
        }

        // Pubblica subito lo snapshot iniziale: la griglia riceve tutti i lotti in tempo reale
        progress?.Report(new SearchProgress(
            $"Case d'asta: {artworks.Count:N0} lotti catalogati trovati",
            hits.Count, 0, artworks.ToList()));

        // Sonda le dimensioni delle immagini in streaming parallelo (fino a 20 connessioni simultanee)
        var maxProbes = Math.Min(hits.Count, 300);
        var resolvedCount = 0;
        var batchInterval = Math.Min(30, Math.Max(10, maxProbes / 6));

        var probeTasks = new List<Task>();
        for (var index = 0; index < maxProbes; index++)
        {
            var idx = index;
            probeTasks.Add(Task.Run(async () =>
            {
                if (cancellationToken.IsCancellationRequested) return;
                try
                {
                    var art = artworks[idx];
                    var probe = await ProbeImageAsync(art.OriginalUrl, cancellationToken);
                    if (!IsUsable(probe) && !art.OriginalUrl.Equals(art.PreviewUrl, StringComparison.OrdinalIgnoreCase))
                    {
                        probe = await ProbeImageAsync(art.PreviewUrl, cancellationToken);
                    }
                    if (IsUsable(probe))
                    {
                        artworks[idx] = art with
                        {
                            Width = probe.Width,
                            Height = probe.Height,
                            Bytes = probe.Bytes,
                            Mime = probe.Mime
                        };
                    }
                }
                catch { }

                var completed = Interlocked.Increment(ref resolvedCount);
                if (completed % batchInterval == 0 || completed == maxProbes)
                {
                    progress?.Report(new SearchProgress(
                        $"Case d'asta: risoluzione verificata {completed:N0}/{maxProbes:N0}",
                        maxProbes,
                        completed,
                        artworks.ToList()));
                }
            }, cancellationToken));
        }

        try
        {
            await Task.WhenAll(probeTasks);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { }
        catch { }

        progress?.Report(new SearchProgress(
            $"Case d'asta: {artworks.Count:N0} immagini con autore catalogato",
            hits.Count, artworks.Count, artworks.ToList()));

        return artworks;
    }

    private static async Task<AuctionImageResolution> ResolveImageAsync(
        string photoPath,
        CancellationToken cancellationToken)
    {
        var indexedUrl = ImageRoot + photoPath.TrimStart('/');
        var originalUrl = BuildOriginalImageUrl(photoPath);
        if (!originalUrl.Equals(indexedUrl, StringComparison.OrdinalIgnoreCase))
        {
            var originalProbe = await ProbeImageAsync(originalUrl, cancellationToken);
            if (IsUsable(originalProbe))
                return new AuctionImageResolution(
                    originalUrl,
                    originalProbe,
                    "Originale Invaluable verificato",
                    "variante _original verificata");
        }

        var indexedProbe = await ProbeImageAsync(indexedUrl, cancellationToken);
        return new AuctionImageResolution(
            indexedUrl,
            indexedProbe,
            "Massima copia catalogo esposta; variante originale non disponibile",
            "photoPath indicizzato");
    }

    internal static Task<AuctionImageResolution> ResolveImageForTestAsync(
        string photoPath,
        CancellationToken cancellationToken) =>
        ResolveImageAsync(photoPath, cancellationToken);

    internal static string BuildOriginalImageUrl(string photoPath)
    {
        var clean = photoPath.TrimStart('/');
        var extension = Path.GetExtension(clean);
        if (string.IsNullOrWhiteSpace(extension)) return ImageRoot + clean;
        var stem = clean[..^extension.Length];
        if (stem.EndsWith("_original", StringComparison.OrdinalIgnoreCase))
            return ImageRoot + clean;
        stem = ReducedImageSuffix.Replace(stem, string.Empty);
        return ImageRoot + stem + "_original" + extension;
    }

    private static bool IsUsable(ImageProbe probe) =>
        probe.Width > 0 || probe.Height > 0 || probe.Bytes > 0;

    private static async Task<ImageProbe> ProbeImageAsync(string url, CancellationToken cancellationToken)
    {
        await ImageProbeSlots.WaitAsync(cancellationToken);
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));
            var token = timeoutCts.Token;

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Referrer = new Uri(InvaluableRoot);
            request.Headers.Range = new RangeHeaderValue(0, 131_071);
            request.Headers.TryAddWithoutValidation("Accept", "image/avif,image/webp,image/apng,image/*,*/*;q=0.8");
            using var response = await Http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, token);
            if (!response.IsSuccessStatusCode) return ImageProbe.Empty;
            var totalBytes = response.Content.Headers.ContentRange?.Length
                ?? response.Content.Headers.ContentLength
                ?? 0;
            var mime = response.Content.Headers.ContentType?.MediaType ?? MimeFromUrl(url);
            await using var stream = await response.Content.ReadAsStreamAsync(token);
            using var buffer = new MemoryStream();
            var block = new byte[16_384];
            while (buffer.Length < 131_072)
            {
                var wanted = (int)Math.Min(block.Length, 131_072 - buffer.Length);
                var read = await stream.ReadAsync(block.AsMemory(0, wanted), token);
                if (read == 0) break;
                buffer.Write(block, 0, read);
            }
            var (width, height) = ReadImageDimensions(buffer.ToArray());
            return new ImageProbe(width, height, totalBytes, mime);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ImageProbe.Empty;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return ImageProbe.Empty;
        }
        finally
        {
            ImageProbeSlots.Release();
        }
    }

    private static (int Width, int Height) ReadImageDimensions(byte[] bytes)
    {
        if (bytes.Length >= 24 &&
            bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
        {
            return (ReadBigEndianInt32(bytes, 16), ReadBigEndianInt32(bytes, 20));
        }
        if (bytes.Length >= 10 &&
            bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F')
        {
            return (bytes[6] | bytes[7] << 8, bytes[8] | bytes[9] << 8);
        }
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return (0, 0);

        var offset = 2;
        while (offset + 8 < bytes.Length)
        {
            if (bytes[offset] != 0xFF)
            {
                offset++;
                continue;
            }
            var marker = bytes[offset + 1];
            offset += 2;
            if (marker is 0xD8 or 0xD9 || marker is >= 0xD0 and <= 0xD7) continue;
            if (offset + 2 > bytes.Length) break;
            var length = bytes[offset] << 8 | bytes[offset + 1];
            if (length < 2 || offset + length > bytes.Length) break;
            var isStartOfFrame = marker is >= 0xC0 and <= 0xC3
                or >= 0xC5 and <= 0xC7
                or >= 0xC9 and <= 0xCB
                or >= 0xCD and <= 0xCF;
            if (isStartOfFrame && length >= 7)
            {
                var height = bytes[offset + 3] << 8 | bytes[offset + 4];
                var width = bytes[offset + 5] << 8 | bytes[offset + 6];
                return (width, height);
            }
            offset += length;
        }
        return (0, 0);
    }

    private static int ReadBigEndianInt32(byte[] bytes, int offset) =>
        bytes[offset] << 24 | bytes[offset + 1] << 16 | bytes[offset + 2] << 8 | bytes[offset + 3];

    private static int CatalogNameScore(string candidate, string known)
    {
        if (candidate == known) return 100;
        var candidateTokens = NameTokens(candidate);
        var knownTokens = NameTokens(known);
        if (knownTokens.Count == 0) return 0;
        if (knownTokens.All(token => candidateTokens.Contains(token, StringComparer.Ordinal)))
            return knownTokens.Count >= 2 ? 94 : candidateTokens.Count == 1 ? 100 : 88;
        return 0;
    }

    private static List<string> NameTokens(string name) => name
        .Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Where(token => token.Length > 1)
        .ToList();

    private static string NormalizeName(string value)
    {
        value = ParentheticalYears.Replace(WebUtility.HtmlDecode(value), " ")
            .Replace("œ", "oe", StringComparison.OrdinalIgnoreCase)
            .Replace("æ", "ae", StringComparison.OrdinalIgnoreCase)
            .Replace('ł', 'l')
            .Replace('Ł', 'l');
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        }
        return Spaces.Replace(builder.ToString(), " ").Trim();
    }

    private static string PlainText(string value) => string.IsNullOrWhiteSpace(value)
        ? string.Empty
        : Spaces.Replace(WebUtility.HtmlDecode(Tags.Replace(value, " ")), " ").Trim();

    private static int StableId(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return BitConverter.ToInt32(hash, 0) & int.MaxValue;
    }

    private static string MimeFromUrl(string url)
    {
        var path = new Uri(url).AbsolutePath;
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".tif" or ".tiff" => "image/tiff",
            _ => "image/jpeg"
        };
    }

    private static string CacheQuery(string originalQuery, string workTitle) =>
        string.IsNullOrWhiteSpace(workTitle) ? originalQuery : $"{originalQuery} | opera:{Spaces.Replace(workTitle.Trim(), " ")}";

    private static async Task<HttpResponseMessage> SendWithRetryAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken,
        bool pace = false)
    {
        var method = request.Method;
        var uri = request.RequestUri;
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
        var headers = request.Headers.ToDictionary(header => header.Key, header => header.Value.ToArray());
        request.Dispose();

        for (var attempt = 0; attempt < 4; attempt++)
        {
            if (pace) await ApiPacer.WaitAsync(cancellationToken);
            using var retryRequest = new HttpRequestMessage(method, uri);
            if (body is not null) retryRequest.Content = new StringContent(body, Encoding.UTF8, "application/json");
            foreach (var header in headers)
                retryRequest.Headers.TryAddWithoutValidation(header.Key, header.Value);
            var response = await Http.SendAsync(
                retryRequest, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (response.StatusCode is not HttpStatusCode.TooManyRequests and
                not HttpStatusCode.ServiceUnavailable and
                not HttpStatusCode.BadGateway and
                not HttpStatusCode.GatewayTimeout)
                return response;

            var delay = response.Headers.RetryAfter?.Delta
                ?? TimeSpan.FromSeconds(Math.Min(20, Math.Pow(2, attempt + 1)));
            response.Dispose();
            if (attempt == 3) throw new HttpRequestException("L'archivio d'aste sta limitando temporaneamente le richieste.");
            await Task.Delay(delay, cancellationToken);
        }
        throw new HttpRequestException("L'archivio d'aste non ha risposto.");
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static int GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(60)
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36 ArtUro/2.6.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "it-IT,it;q=0.9,en;q=0.7");
        return client;
    }
}

internal sealed record AuctionSearchOutcome(List<Artwork> Artworks, bool FromCache, int? NextPage);
internal sealed record AuctionConfiguration(string ApplicationId, string ApiKey)
{
    public string Endpoint(string path) =>
        $"https://{ApplicationId}-dsn.algolia.net/1/indexes/{path}";
}
internal sealed record FacetValue(string Value, int Count);
internal sealed record AuctionPage(List<AuctionHit> Hits, int PageCount);
internal sealed record AuctionHit(
    string ObjectId,
    string LotRef,
    string LotNumber,
    string Title,
    string Description,
    string ArtistName,
    string HouseName,
    string PhotoPath,
    string Index);
internal sealed record AuctionImageResolution(
    string Url,
    ImageProbe Probe,
    string Status,
    string DiscoveryMarker);
internal sealed record ImageProbe(int Width, int Height, long Bytes, string Mime)
{
    public static readonly ImageProbe Empty = new(0, 0, 0, "image/jpeg");
}
