using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AtelierIndexDesktop;

internal static class OpenverseClient
{
    // I risultati indicizzati restano disponibili tramite l'API di Openverse.
    // Sospende la ricerca e la verifica degli originali sulle pagine Flickr.
    internal static bool FlickrPageAccessEnabled { get; } = false;

    private const string Endpoint = "https://api.openverse.org/v1/images/";
    internal const string Provider = "Flickr via Openverse";
    // Il livello anonimo Openverse accetta al massimo 20 risultati per pagina
    // e 20 richieste/minuto. Restiamo deliberatamente sotto entrambe le soglie.
    private const int PageSize = 20;
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly HttpClient FlickrPageHttp = CreateFlickrPageHttpClient();
    internal static readonly RequestPacer ApiPacer = new(TimeSpan.FromMilliseconds(3_200));
    private static readonly RequestPacer FlickrPagePacer = new(TimeSpan.FromMilliseconds(425));
    private static readonly SemaphoreSlim FlickrPageSlots = new(3, 3);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex HtmlTags = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex ExplicitFlickrOriginal = new(@"_[^_/]+_o\.[a-z0-9]+(?:\?|$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FlickrPhotoId = new(
        @"flickr\.com/photos/(?<owner>[^/\s\""']+)/(?<id>\d+)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PublicSearchResultId = new(
        @"data-view-signature=\""[^\""\r\n]*__id_(?<id>\d+)__",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex PublicPhotoModel = new(
        @"\{\""data\"":\{\""_flickrModelRegistry\"":\""photo-lite-models\"".*?\},\""exportMetaType\"":\""model\""\}",
        RegexOptions.Singleline | RegexOptions.Compiled);
    public static async Task<OpenverseSearchOutcome> SearchAsync(
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken) =>
        await SearchAsync(identity, originalQuery, completeInventory, string.Empty, progress, cancellationToken);

    public static async Task<OpenverseSearchOutcome> SearchAsync(
        ArtistIdentity identity,
        string originalQuery,
        bool completeInventory,
        string workTitle,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        var cacheQuery = CacheQuery(originalQuery, workTitle);
        if (LocalCache.TryReadOpenverseSearch(identity, cacheQuery, completeInventory, out var cached, out var cachedPage))
        {
            if (FlickrPageAccessEnabled)
            {
                cached = await EnrichPublicFlickrSizesAsync(cached, 20, progress, cancellationToken);
                LocalCache.WriteOpenverseSearch(identity, cacheQuery, completeInventory, cached, cachedPage);
            }
            progress?.Report(new SearchProgress($"Openverse dalla cache: {cached.Count:N0}", cached.Count, cached.Count, cached));
            return new OpenverseSearchOutcome(cached, true, cachedPage);
        }

        var queries = SearchQueries(identity, originalQuery, workTitle).Take(completeInventory ? 6 : 4).ToList();
        var candidates = new Dictionary<string, OpenverseCandidate>(StringComparer.OrdinalIgnoreCase);
        int? primaryNextPage = null;

        for (var queryIndex = 0; queryIndex < queries.Count; queryIndex++)
        {
            var query = queries[queryIndex];
            var first = await QueryPageAsync(query, 1, cancellationToken);
            AddCandidates(candidates, first.Results, identity, originalQuery, workTitle);
            if (queryIndex == 0 && first.Page < first.PageCount) primaryNextPage = first.Page + 1;
            progress?.Report(new SearchProgress(
                $"Openverse: {candidates.Count:N0} risultati affidabili",
                candidates.Count,
                0,
                candidates.Count > 0 ? ToArtworks(candidates.Values) : null));

            if (!completeInventory || queryIndex > 0) continue;
            var finalPage = Math.Min(first.PageCount, 20);
            for (var page = 2; page <= finalPage; page++)
            {
                var batch = await QueryPageAsync(query, page, cancellationToken);
                AddCandidates(candidates, batch.Results, identity, originalQuery, workTitle);
                progress?.Report(new SearchProgress(
                    $"Openverse: pagina {page}/{finalPage}; valide {candidates.Count:N0}",
                    candidates.Count,
                    page * PageSize,
                    page % 4 == 0 ? ToArtworks(candidates.Values) : null));
            }
            primaryNextPage = null;
        }

        var artworks = ToArtworks(candidates.Values);
        if (FlickrPageAccessEnabled)
        {
            artworks = await ExpandPublicFlickrAccountsAsync(
                artworks, identity, originalQuery, workTitle, completeInventory, progress, cancellationToken);
            artworks = await EnrichPublicFlickrSizesAsync(artworks, 20, progress, cancellationToken);
        }
        if (completeInventory) primaryNextPage = null;
        LocalCache.WriteOpenverseSearch(identity, cacheQuery, completeInventory, artworks, primaryNextPage);
        return new OpenverseSearchOutcome(artworks, false, primaryNextPage);
    }

    public static async Task<OpenverseSearchOutcome> LoadMoreAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        List<Artwork> existing,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken) =>
        await LoadMoreAsync(identity, originalQuery, page, existing, string.Empty, progress, cancellationToken);

    public static async Task<OpenverseSearchOutcome> LoadMoreAsync(
        ArtistIdentity identity,
        string originalQuery,
        int page,
        List<Artwork> existing,
        string workTitle,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        var primaryQuery = SearchQueries(identity, originalQuery, workTitle).First();
        var response = await QueryPageAsync(primaryQuery, page, cancellationToken);
        var candidates = new Dictionary<string, OpenverseCandidate>(StringComparer.OrdinalIgnoreCase);
        AddCandidates(candidates, response.Results, identity, originalQuery, workTitle);
        var additional = ToArtworks(candidates.Values);
        if (FlickrPageAccessEnabled)
            additional = await EnrichPublicFlickrSizesAsync(additional, 20, progress, cancellationToken);
        var merged = Merge(existing, additional);
        if (FlickrPageAccessEnabled && additional.Count > 0)
            merged = await ExpandPublicFlickrAccountsAsync(
                merged, identity, originalQuery, workTitle, false, progress, cancellationToken);
        int? nextPage = page < response.PageCount ? page + 1 : null;
        LocalCache.WriteOpenverseSearch(identity, CacheQuery(originalQuery, workTitle), false, merged, nextPage);
        progress?.Report(new SearchProgress(
            $"Openverse: pagina {page}; valide {additional.Count:N0}",
            response.Results.Count,
            response.Results.Count,
            additional.Count > 0 ? merged : null));
        return new OpenverseSearchOutcome(merged, false, nextPage);
    }

    private static async Task<OpenversePage> QueryPageAsync(string query, int page, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            ["q"] = query,
            ["source"] = "flickr",
            ["license"] = "by,by-sa,cc0,pdm",
            ["page"] = page.ToString(CultureInfo.InvariantCulture),
            ["page_size"] = PageSize.ToString(CultureInfo.InvariantCulture),
            ["mature"] = "false"
        };
        var url = Endpoint + "?" + string.Join('&', parameters.Select(item =>
            $"{Uri.EscapeDataString(item.Key)}={Uri.EscapeDataString(item.Value)}"));
        var root = await GetJsonWithRetryAsync(url, cancellationToken);
        var results = root.TryGetProperty("results", out var array) && array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray().Select(item => item.Clone()).ToList()
            : [];
        return new OpenversePage(
            Math.Max(1, GetInt(root, "page")),
            Math.Max(1, GetInt(root, "page_count")),
            results);
    }

    private static void AddCandidates(
        Dictionary<string, OpenverseCandidate> candidates,
        IEnumerable<JsonElement> results,
        ArtistIdentity identity,
        string originalQuery,
        string workTitle = "")
    {
        foreach (var item in results)
        {
            var id = GetString(item, "id");
            var mediaUrl = SecureUrl(GetString(item, "url"));
            var landingUrl = SecureUrl(GetString(item, "foreign_landing_url"));
            var licenseUrl = SecureUrl(GetString(item, "license_url"));
            if (id.Length == 0 || !ArtworkRights.IsWebUrl(mediaUrl) ||
                !Uri.TryCreate(landingUrl, UriKind.Absolute, out var landing) ||
                landing.Scheme != "https" || landing.Host is not ("www.flickr.com" or "flickr.com") ||
                !FlickrPhotoId.Match(landing.GetLeftPart(UriPartial.Path)).Success || OpenImageLicense(licenseUrl) is null)
                continue;

            var title = Collapse(GetString(item, "title"));
            var description = PlainText(GetString(item, "description"));
            var tags = ReadTags(item);
            var license = GetString(item, "license");
            var licenseVersion = GetString(item, "license_version");
            var reliability = Reliability(identity, originalQuery, title, description, tags, license, workTitle);
            if (reliability.Confidence < 72) continue;

            var candidate = new OpenverseCandidate(
                id,
                string.IsNullOrWhiteSpace(title) ? $"Immagine Flickr {id[..Math.Min(8, id.Length)]}" : title,
                description,
                mediaUrl,
                SecureUrl(GetString(item, "thumbnail")),
                landingUrl,
                GetInt(item, "width"),
                GetInt(item, "height"),
                GetLong(item, "filesize"),
                GetString(item, "filetype"),
                license,
                licenseVersion,
                licenseUrl,
                Collapse(GetString(item, "creator")),
                tags,
                reliability.Confidence,
                reliability.Evidence);
            var key = FlickrMarker(landingUrl);
            if (!candidates.TryGetValue(key, out var existing) || candidate.Confidence > existing.Confidence ||
                (candidate.Confidence == existing.Confidence && candidate.Width * (long)candidate.Height > existing.Width * (long)existing.Height))
                candidates[key] = candidate;
        }
    }

    private static ReliabilityResult Reliability(
        ArtistIdentity identity,
        string originalQuery,
        string title,
        string description,
        string tags,
        string license,
        string workTitle = "")
    {
        if (!HybridCommonsClient.MatchesWorkTitle(workTitle, title, description, tags))
            return new ReliabilityResult(0, "Titolo dell’opera non corrispondente");

        var combined = Normalize($"{title} {description} {tags}");
        var fullNames = FullNames(identity, originalQuery)
            .Select(Normalize)
            .Where(name => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2)
            .Distinct()
            .ToList();

        if (string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label) &&
            !string.IsNullOrWhiteSpace(workTitle))
            return new ReliabilityResult(88, "Titolo dell’opera nei metadati Flickr indicizzati da Openverse");

        if (fullNames.Any(name => combined.Contains(name, StringComparison.Ordinal)))
            return new ReliabilityResult(92, "Nome completo dell’autore nei metadati Flickr indicizzati da Openverse");
        if (fullNames.Any(name => MatchesInitialAndSurname(combined, name)))
            return new ReliabilityResult(84, "Iniziale e cognome dell’autore nei metadati Flickr indicizzati");

        var surnames = fullNames
            .Select(name => name.Split(' ', StringSplitOptions.RemoveEmptyEntries)[^1])
            .Append(Normalize(originalQuery).Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty)
            .Where(surname => surname.Length >= 4)
            .Distinct()
            .ToList();
        var hasSurname = surnames.Any(surname => ContainsWord(combined, surname));
        var artContext = Regex.IsMatch(combined,
            @"\b(paint(?:ed|ing|er)?|illustrat(?:ed|ion|or)?|art(?:ist|work)?|watercolou?r|drawing|print|poster|bookplate|by)\b",
            RegexOptions.IgnoreCase);
        if (hasSurname && artContext)
            return new ReliabilityResult(78, "Cognome dell’autore con contesto artistico nei metadati: verificare");
        if (hasSurname && license.Equals("pdm", StringComparison.OrdinalIgnoreCase))
            return new ReliabilityResult(72, "Solo cognome in un risultato Public Domain Mark: verificare con attenzione");
        return new ReliabilityResult(0, "Attribuzione insufficiente");
    }

    private static List<Artwork> ToArtworks(IEnumerable<OpenverseCandidate> candidates) =>
        candidates
            .Select(candidate =>
            {
                var explicitOriginal = ExplicitFlickrOriginal.IsMatch(candidate.MediaUrl);
                var preview = string.IsNullOrWhiteSpace(candidate.ThumbnailUrl) ? candidate.MediaUrl : candidate.ThumbnailUrl;
                var license = DisplayLicense(candidate.License, candidate.LicenseVersion);
                return new Artwork(
                    StableId(candidate.Id),
                    candidate.Title,
                    "attribuzione ricavata dai metadati Flickr/Openverse",
                    candidate.MediaUrl,
                    preview,
                    candidate.LandingUrl,
                    candidate.Width,
                    candidate.Height,
                    candidate.Filesize,
                    Mime(candidate.Filetype, candidate.MediaUrl),
                    license,
                    candidate.Confidence,
                    candidate.Evidence,
                    $"Openverse {candidate.Id} · {FlickrMarker(candidate.LandingUrl)} · uploader Flickr: {candidate.Creator}",
                    string.Empty,
                    Provider,
                    explicitOriginal
                        ? "Originale Flickr esplicito nell’indice Openverse"
                        : "Massima copia indicizzata da Openverse; originale non verificato",
                    candidate.LicenseUrl);
            })
            .OrderByDescending(item => item.Confidence)
            .ThenByDescending(item => item.Width * (long)item.Height)
            .ToList();

    internal static async Task<List<Artwork>> ExpandPublicFlickrAccountsAsync(
        IReadOnlyList<Artwork> artworks,
        ArtistIdentity identity,
        string originalQuery,
        string workTitle,
        bool completeInventory,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!FlickrPageAccessEnabled || artworks.Count == 0) return artworks.ToList();

        var accountLimit = completeInventory ? 6 : 2;
        var pageLimit = completeInventory ? 2 : 1;
        var candidateLimit = completeInventory ? 120 : 36;
        var accounts = artworks
            .Where(item => item.Confidence >= 84)
            .Select(item => (Artwork: item, Match: FlickrPhotoId.Match(item.SourceUrl)))
            .Where(item => item.Match.Success)
            .Select(item => new
            {
                Owner = Uri.UnescapeDataString(item.Match.Groups["owner"].Value),
                item.Artwork.Confidence
            })
            .GroupBy(item => item.Owner, StringComparer.OrdinalIgnoreCase)
            .Select(group => new
            {
                Owner = group.Key,
                Count = group.Count(),
                Confidence = group.Max(item => item.Confidence)
            })
            .OrderByDescending(item => item.Count)
            .ThenByDescending(item => item.Confidence)
            .Take(accountLimit)
            .ToList();
        if (accounts.Count == 0) return artworks.ToList();

        var queryNames = new[] { identity.Label, originalQuery }
            .Concat(identity.Aliases)
            .Select(Collapse)
            .Where(value => value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .Take(completeInventory ? 2 : 1)
            .ToList();
        if (queryNames.Count == 0 || (queryNames.Count == 1 && string.IsNullOrWhiteSpace(queryNames[0])))
        {
            queryNames.Clear();
            if (!string.IsNullOrWhiteSpace(originalQuery)) queryNames.Add(Collapse(originalQuery));
            else if (!string.IsNullOrWhiteSpace(workTitle)) queryNames.Add(Collapse(workTitle));
        }

        var existingPhotoIds = artworks
            .Select(ExtractFlickrPhotoId)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToHashSet(StringComparer.Ordinal);
        var publicCandidates = new Dictionary<string, FlickrPublicSearchItem>(StringComparer.Ordinal);

        foreach (var account in accounts)
        {
            foreach (var name in queryNames)
            {
                var searchText = string.IsNullOrWhiteSpace(workTitle) || name.Equals(Collapse(workTitle), StringComparison.OrdinalIgnoreCase)
                    ? name
                    : $"{Collapse(workTitle)} {name}";
                for (var page = 1; page <= pageLimit; page++)
                {
                    var url = PublicFlickrSearchUrl(account.Owner, searchText, page);
                    var html = await GetPublicFlickrHtmlAsync(url, "https://www.flickr.com/", cancellationToken);
                    foreach (var item in ParsePublicFlickrSearch(html, account.Owner))
                    {
                        if (existingPhotoIds.Contains(item.PhotoId)) continue;
                        var reliability = Reliability(
                            identity,
                            originalQuery,
                            item.Title,
                            item.Description,
                            string.Empty,
                            item.License.Code,
                            workTitle);
                        if (reliability.Confidence < 72) continue;
                        var candidate = item with
                        {
                            Confidence = reliability.Confidence,
                            Evidence = reliability.Evidence + "; ricerca pubblica limitata a un account Flickr già confermato"
                        };
                        if (!publicCandidates.TryGetValue(item.PhotoId, out var previous) || candidate.Confidence > previous.Confidence)
                            publicCandidates[item.PhotoId] = candidate;
                        if (publicCandidates.Count >= candidateLimit) break;
                    }
                    progress?.Report(new SearchProgress(
                        $"Flickr pubblico: account {account.Owner}; candidati aggiuntivi {publicCandidates.Count:N0}",
                        publicCandidates.Count,
                        0,
                        null));
                    if (publicCandidates.Count >= candidateLimit) break;
                }
                if (publicCandidates.Count >= candidateLimit) break;
            }
            if (publicCandidates.Count >= candidateLimit) break;
        }
        if (publicCandidates.Count == 0) return artworks.ToList();

        var discovered = publicCandidates.Values
            .OrderByDescending(item => item.Confidence)
            .Select(item =>
            {
                var sourceUrl = $"https://www.flickr.com/photos/{FlickrOwnerPath(item.Owner)}/{item.PhotoId}/";
                var displayArtist = !string.IsNullOrWhiteSpace(identity.Label)
                    ? $"{identity.Label} (attribuzione verificata nei metadati Flickr pubblici)"
                    : "Attribuzione verificata nei metadati Flickr pubblici";
                return new Artwork(
                    StableId("flickr-public:" + item.PhotoId),
                    item.Title,
                    displayArtist,
                    item.PreviewUrl,
                    item.PreviewUrl,
                    sourceUrl,
                    item.PreviewWidth,
                    item.PreviewHeight,
                    0,
                    Mime(string.Empty, item.PreviewUrl),
                    item.License.Display,
                    item.Confidence,
                    item.Evidence,
                    $"Flickr ricerca pubblica · account:{item.Owner} · flickr-photo:{item.PhotoId}",
                    string.Empty,
                    Provider,
                    "Massima copia della ricerca pubblica; originale non ancora verificato",
                    item.License.Url,
                    sourceUrl);
            })
            .ToList();
        discovered = await EnrichPublicFlickrSizesAsync(
            discovered, discovered.Count, progress, cancellationToken);
        return Merge(artworks, discovered);
    }

    internal static List<FlickrPublicSearchItem> ParsePublicFlickrSearch(string html, string expectedOwner)
    {
        var visibleIds = PublicSearchResultId.Matches(html)
            .Select(match => match.Groups["id"].Value)
            .Where(value => value.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
        if (visibleIds.Count == 0) return [];

        var results = new Dictionary<string, FlickrPublicSearchItem>(StringComparer.Ordinal);
        foreach (Match match in PublicPhotoModel.Matches(html))
        {
            try
            {
                using var document = JsonDocument.Parse(match.Value);
                var data = document.RootElement.GetProperty("data");
                var photoId = GetString(data, "id");
                var owner = GetString(data, "ownerNsid");
                if (!visibleIds.Contains(photoId) ||
                    (!string.IsNullOrWhiteSpace(expectedOwner) && !owner.Equals(expectedOwner, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var license = PublicFlickrLicense(GetInt(data, "license"));
                if (license is null) continue;
                var preview = PublicFlickrPreview(data);
                if (preview is null) continue;
                var title = PlainText(GetString(data, "title"));
                var description = PlainText(GetString(data, "description"));
                if (string.IsNullOrWhiteSpace(title)) title = $"Foto Flickr {photoId}";
                results[photoId] = new FlickrPublicSearchItem(
                    photoId,
                    owner,
                    title,
                    description,
                    preview.Url,
                    preview.Width,
                    preview.Height,
                    license,
                    0,
                    string.Empty);
            }
            catch (JsonException)
            {
                // Flickr può includere modelli incompleti durante un aggiornamento della pagina.
            }
        }
        return results.Values.ToList();
    }

    private static FlickrPublicPreview? PublicFlickrPreview(JsonElement data)
    {
        if (!data.TryGetProperty("sizes", out var sizes) ||
            !sizes.TryGetProperty("data", out var sizeData)) return null;
        foreach (var key in new[] { "l", "c", "z", "m", "n" })
        {
            if (!sizeData.TryGetProperty(key, out var size) ||
                !size.TryGetProperty("data", out var value)) continue;
            var url = AbsoluteFlickrUrl(GetString(value, "url"));
            if (string.IsNullOrWhiteSpace(url)) url = AbsoluteFlickrUrl(GetString(value, "displayUrl"));
            if (string.IsNullOrWhiteSpace(url)) continue;
            return new FlickrPublicPreview(url, GetInt(value, "width"), GetInt(value, "height"));
        }
        return null;
    }

    private static FlickrPublicLicense? PublicFlickrLicense(int id) => id switch
    {
        4 => new FlickrPublicLicense("by", "2.0", "CC BY 2.0", "https://creativecommons.org/licenses/by/2.0/"),
        5 => new FlickrPublicLicense("by-sa", "2.0", "CC BY-SA 2.0", "https://creativecommons.org/licenses/by-sa/2.0/"),
        7 => new FlickrPublicLicense("pdm", "1.0", "Nessuna restrizione di copyright nota", "https://www.flickr.com/commons/usage/"),
        8 => new FlickrPublicLicense("pdm", "1.0", "Opera del governo degli Stati Uniti", "https://www.usa.gov/government-copyright"),
        9 => new FlickrPublicLicense("cc0", "1.0", "CC0 1.0", "https://creativecommons.org/publicdomain/zero/1.0/"),
        10 => new FlickrPublicLicense("pdm", "1.0", "Public Domain Mark 1.0", "https://creativecommons.org/publicdomain/mark/1.0/"),
        11 => new FlickrPublicLicense("by", "4.0", "CC BY 4.0", "https://creativecommons.org/licenses/by/4.0/"),
        12 => new FlickrPublicLicense("by-sa", "4.0", "CC BY-SA 4.0", "https://creativecommons.org/licenses/by-sa/4.0/"),
        _ => null
    };

    private static string PublicFlickrSearchUrl(string owner, string query, int page)
    {
        var values = new Dictionary<string, string>
        {
            ["text"] = query,
            ["user_id"] = owner
        };
        if (page > 1) values["page"] = page.ToString(CultureInfo.InvariantCulture);
        return "https://www.flickr.com/search/?" + string.Join('&', values.Select(item =>
            $"{Uri.EscapeDataString(item.Key)}={Uri.EscapeDataString(item.Value)}"));
    }

    private static async Task<string> GetPublicFlickrHtmlAsync(
        string url,
        string referrer,
        CancellationToken cancellationToken)
    {
        await FlickrPageSlots.WaitAsync(cancellationToken);
        try
        {
            const int maximumAttempts = 4;
            for (var attempt = 0; attempt < maximumAttempts; attempt++)
            {
                await FlickrPagePacer.WaitAsync(cancellationToken);
                HttpResponseMessage? response = null;
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.Referrer = new Uri(referrer);
                    request.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml");
                    response = await FlickrPageHttp.SendAsync(
                        request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                    if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
                    {
                        var delay = RetryDelay(response, attempt);
                        response.Dispose();
                        FlickrPagePacer.Postpone(delay);
                        if (attempt == maximumAttempts - 1) break;
                        await Task.Delay(delay, cancellationToken);
                        continue;
                    }
                    if (!response.IsSuccessStatusCode)
                    {
                        response.Dispose();
                        return string.Empty;
                    }
                    var html = await response.Content.ReadAsStringAsync(cancellationToken);
                    response.Dispose();
                    return html;
                }
                catch (HttpRequestException) when (attempt < maximumAttempts - 1)
                {
                    response?.Dispose();
                    var delay = TimeSpan.FromSeconds(Math.Min(12, Math.Pow(2, attempt + 1)));
                    FlickrPagePacer.Postpone(delay);
                    await Task.Delay(delay, cancellationToken);
                }
                catch (HttpRequestException)
                {
                    response?.Dispose();
                    return string.Empty;
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested && attempt < maximumAttempts - 1)
                {
                    response?.Dispose();
                    var delay = TimeSpan.FromSeconds(Math.Min(12, Math.Pow(2, attempt + 1)));
                    FlickrPagePacer.Postpone(delay);
                    await Task.Delay(delay, cancellationToken);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    response?.Dispose();
                    return string.Empty;
                }
            }
            return string.Empty;
        }
        finally
        {
            FlickrPageSlots.Release();
        }
    }

    public static async Task<List<Artwork>> EnrichPublicFlickrSizesAsync(
        IReadOnlyList<Artwork> artworks,
        int maximumToResolve,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!FlickrPageAccessEnabled || maximumToResolve <= 0 || artworks.Count == 0) return artworks.ToList();
        var targets = artworks
            .Where(NeedsPublicSizeResolution)
            .Select(artwork => (Artwork: artwork, PhotoId: ExtractFlickrPhotoId(artwork)))
            .Where(item => !string.IsNullOrWhiteSpace(item.PhotoId))
            .GroupBy(item => item.PhotoId, StringComparer.Ordinal)
            .Select(group => group.First())
            .Take(maximumToResolve)
            .ToList();
        if (targets.Count == 0) return artworks.ToList();

        var processed = 0;
        var tasks = targets.Select(async target =>
        {
            var size = await ResolvePublicFlickrSizeAsync(
                target.Artwork.SourceUrl, target.PhotoId, cancellationToken);
            var completed = Interlocked.Increment(ref processed);
            progress?.Report(new SearchProgress(
                $"Flickr: verifica originali pubblici {completed:N0}/{targets.Count:N0}",
                targets.Count,
                completed,
                null));
            return (target.PhotoId, Size: size);
        }).ToArray();
        var resolved = await Task.WhenAll(tasks);
        var byPhotoId = resolved
            .Where(item => item.Size is { Available: true })
            .ToDictionary(item => item.PhotoId, item => item.Size!, StringComparer.Ordinal);
        if (byPhotoId.Count == 0) return artworks.ToList();

        return artworks.Select(artwork =>
        {
            var photoId = ExtractFlickrPhotoId(artwork);
            if (string.IsNullOrWhiteSpace(photoId) || !byPhotoId.TryGetValue(photoId, out var size))
                return artwork;
            return ApplyPublicFlickrSize(artwork, size);
        })
        .OrderByDescending(item => item.Confidence)
        .ThenByDescending(item => item.Width * (long)item.Height)
        .ToList();
    }

    internal static Artwork ApplyPublicFlickrSize(Artwork artwork, FlickrPublicSize size)
    {
        if (!size.Available || string.IsNullOrWhiteSpace(size.Source) || size.Width <= 0 || size.Height <= 0)
            return artwork;
        var discovery = artwork.DiscoverySources.Contains("Flickr sizes:o", StringComparison.OrdinalIgnoreCase)
            ? artwork.DiscoverySources
            : artwork.DiscoverySources + " | Flickr sizes:o";
        return artwork with
        {
            OriginalUrl = size.Source,
            Width = size.Width,
            Height = size.Height,
            Mime = size.Mime,
            OriginalStatus = "Originale Flickr verificato dalla pagina dimensioni",
            DiscoverySources = discovery,
            DownloadReferer = artwork.SourceUrl
        };
    }

    private static bool NeedsPublicSizeResolution(Artwork artwork) =>
        artwork.Provider.Equals(Provider, StringComparison.OrdinalIgnoreCase) &&
        !artwork.OriginalStatus.StartsWith("Originale Flickr", StringComparison.OrdinalIgnoreCase) &&
        !ExplicitFlickrOriginal.IsMatch(artwork.OriginalUrl);

    private static string ExtractFlickrPhotoId(Artwork artwork)
    {
        var marker = Regex.Match(artwork.DiscoverySources, @"flickr-photo:(?<id>\d+)", RegexOptions.IgnoreCase);
        if (marker.Success) return marker.Groups["id"].Value;
        var page = FlickrPhotoId.Match(artwork.SourceUrl);
        return page.Success ? page.Groups["id"].Value : string.Empty;
    }

    private static async Task<FlickrPublicSize?> ResolvePublicFlickrSizeAsync(
        string photoPageUrl,
        string photoId,
        CancellationToken cancellationToken)
    {
        if (LocalCache.TryReadFlickrPublicSize(photoId, out var cached))
            return cached.Available ? cached : null;

        await FlickrPageSlots.WaitAsync(cancellationToken);
        try
        {
            var sizesPage = photoPageUrl.TrimEnd('/') + "/sizes/o/";
            const int maximumAttempts = 4;
            var definitiveUnavailable = false;
            for (var attempt = 0; attempt < maximumAttempts; attempt++)
            {
                await FlickrPagePacer.WaitAsync(cancellationToken);
                HttpResponseMessage? response = null;
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, sizesPage);
                    request.Headers.Referrer = new Uri(photoPageUrl);
                    request.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml");
                    response = await FlickrPageHttp.SendAsync(
                        request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                    if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
                    {
                        var delay = RetryDelay(response, attempt);
                        response.Dispose();
                        FlickrPagePacer.Postpone(delay);
                        if (attempt == maximumAttempts - 1) break;
                        await Task.Delay(delay, cancellationToken);
                        continue;
                    }
                    if (!response.IsSuccessStatusCode)
                    {
                        definitiveUnavailable = response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden;
                        response.Dispose();
                        break;
                    }

                    var html = await response.Content.ReadAsStringAsync(cancellationToken);
                    response.Dispose();
                    var parsed = await ParseFlickrOriginalAsync(
                        html, photoId, photoPageUrl, cancellationToken);
                    if (parsed is not null)
                    {
                        LocalCache.WriteFlickrPublicSize(parsed);
                        return parsed;
                    }
                    definitiveUnavailable = true;
                    break;
                }
                catch (HttpRequestException)
                {
                    response?.Dispose();
                    if (attempt == maximumAttempts - 1) break;
                    var delay = TimeSpan.FromSeconds(Math.Min(12, Math.Pow(2, attempt + 1)));
                    FlickrPagePacer.Postpone(delay);
                    await Task.Delay(delay, cancellationToken);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    response?.Dispose();
                    if (attempt == maximumAttempts - 1) break;
                    var delay = TimeSpan.FromSeconds(Math.Min(12, Math.Pow(2, attempt + 1)));
                    FlickrPagePacer.Postpone(delay);
                    await Task.Delay(delay, cancellationToken);
                }
            }

            if (definitiveUnavailable)
                LocalCache.WriteFlickrPublicSize(FlickrPublicSize.Unavailable(photoId));
            return null;
        }
        finally
        {
            FlickrPageSlots.Release();
        }
    }

    internal static async Task<FlickrPublicSize?> ParseFlickrOriginalAsync(
        string html,
        string photoId,
        string photoPageUrl,
        CancellationToken cancellationToken)
    {
        var normalized = WebUtility.HtmlDecode(html)
            .Replace("\\/", "/", StringComparison.Ordinal)
            .Replace("\\u002F", "/", StringComparison.OrdinalIgnoreCase)
            .Replace("\\u0026", "&", StringComparison.OrdinalIgnoreCase);
        var imageMatch = Regex.Match(
            normalized,
            $@"https://[^/\""'<>\\\s]*staticflickr\.com/[^\""'<>\\\s]+/{Regex.Escape(photoId)}_[a-z0-9]+_o(?:_d)?\.(?<ext>jpe?g|png|gif|webp|tiff?)",
            RegexOptions.IgnoreCase);
        if (!imageMatch.Success) return null;

        var source = imageMatch.Value;
        var width = 0;
        var height = 0;
        var dimensions = Regex.Match(
            normalized,
            @"photoWidth\s*=\s*(?<width>\d+)\s*,[\s\S]{0,500}?photoHeight\s*=\s*(?<height>\d+)",
            RegexOptions.IgnoreCase);
        if (dimensions.Success)
        {
            int.TryParse(dimensions.Groups["width"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out width);
            int.TryParse(dimensions.Groups["height"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out height);
        }
        if (width <= 0 || height <= 0)
        {
            var visibleDimensions = Regex.Match(
                normalized,
                @"\bOriginal(?:e)?\b[\s\S]{0,160}?\(\s*(?<width>\d+)\D{1,12}(?<height>\d+)\s*\)",
                RegexOptions.IgnoreCase);
            if (visibleDimensions.Success)
            {
                int.TryParse(visibleDimensions.Groups["width"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out width);
                int.TryParse(visibleDimensions.Groups["height"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out height);
            }
        }
        if (width <= 0 || height <= 0)
        {
            var metaWidth = Regex.Match(normalized, @"property=[\""']og:image:width[\""'][^>]*content=[\""'](?<value>\d+)", RegexOptions.IgnoreCase);
            var metaHeight = Regex.Match(normalized, @"property=[\""']og:image:height[\""'][^>]*content=[\""'](?<value>\d+)", RegexOptions.IgnoreCase);
            if (metaWidth.Success && metaHeight.Success)
            {
                int.TryParse(metaWidth.Groups["value"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out width);
                int.TryParse(metaHeight.Groups["value"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out height);
            }
        }
        if (width <= 0 || height <= 0)
            (width, height) = await ProbeFlickrImageDimensionsAsync(source, photoPageUrl, cancellationToken);
        if (width <= 0 || height <= 0) return null;

        return new FlickrPublicSize(
            photoId,
            source,
            width,
            height,
            Mime(imageMatch.Groups["ext"].Value, source),
            true);
    }

    private static async Task<(int Width, int Height)> ProbeFlickrImageDimensionsAsync(
        string imageUrl,
        string photoPageUrl,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, imageUrl);
            request.Headers.Referrer = new Uri(photoPageUrl);
            request.Headers.TryAddWithoutValidation("Range", "bytes=0-131071");
            using var response = await FlickrPageHttp.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode) return (0, 0);
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var buffer = new MemoryStream();
            var block = new byte[16_384];
            while (buffer.Length < 131_072)
            {
                var wanted = (int)Math.Min(block.Length, 131_072 - buffer.Length);
                var read = await stream.ReadAsync(block.AsMemory(0, wanted), cancellationToken);
                if (read == 0) break;
                buffer.Write(block, 0, read);
            }
            return ReadImageDimensions(buffer.ToArray());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return (0, 0);
        }
    }

    private static (int Width, int Height) ReadImageDimensions(byte[] bytes)
    {
        if (bytes.Length >= 24 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47)
            return (ReadBigEndianInt32(bytes, 16), ReadBigEndianInt32(bytes, 20));
        if (bytes.Length >= 10 && bytes[0] == (byte)'G' && bytes[1] == (byte)'I' && bytes[2] == (byte)'F')
            return (bytes[6] | bytes[7] << 8, bytes[8] | bytes[9] << 8);
        if (bytes.Length < 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) return (0, 0);

        var offset = 2;
        while (offset + 8 < bytes.Length)
        {
            if (bytes[offset] != 0xFF) { offset++; continue; }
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

    private static List<Artwork> Merge(IEnumerable<Artwork> existing, IEnumerable<Artwork> additional) =>
        existing.Concat(additional)
            .GroupBy(item => FlickrMarker(item.SourceUrl), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.Confidence).ThenByDescending(item => item.Width * (long)item.Height).First())
            .OrderByDescending(item => item.Confidence)
            .ThenByDescending(item => item.Width * (long)item.Height)
            .ToList();

    private static IEnumerable<string> SearchNames(ArtistIdentity identity, string originalQuery)
    {
        var full = FullNames(identity, originalQuery).ToList();
        var values = new List<string>();
        foreach (var name in full.Take(1))
        {
            var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            values.Add(name);
            if (words.Length < 2) continue;
            if (Normalize(words[^1]).Length >= 4)
            {
                values.Add(words[^1]);
                values.Add($"{words[0][0]}. {words[^1]}");
            }
        }
        values.AddRange(full.Skip(1));
        return values.Select(Collapse).Where(value => value.Length >= 2).Distinct(StringComparer.CurrentCultureIgnoreCase);
    }

    private static IEnumerable<string> SearchQueries(ArtistIdentity identity, string originalQuery, string workTitle)
    {
        var names = SearchNames(identity, originalQuery).ToList();
        if (names.Count == 0)
        {
            if (!string.IsNullOrWhiteSpace(workTitle))
            {
                var t = Collapse(workTitle);
                return [$"\"{t}\"", t];
            }
            return [];
        }
        if (string.IsNullOrWhiteSpace(workTitle)) return names;
        var title = Collapse(workTitle).Replace("\"", "", StringComparison.Ordinal);
        return names
            .Take(5)
            .Select(name => $"\"{title}\" {name}")
            .Concat(names.Take(1).Select(name => $"{title} {name}"))
            .Distinct(StringComparer.CurrentCultureIgnoreCase);
    }

    internal static string CacheQuery(string originalQuery, string workTitle) =>
        string.IsNullOrWhiteSpace(workTitle) ? originalQuery : $"{originalQuery} | opera:{Collapse(workTitle)}";

    private static IEnumerable<string> FullNames(ArtistIdentity identity, string originalQuery) =>
        new[] { identity.Label, originalQuery }
            .Concat(identity.Aliases)
            .Select(Collapse)
            .Where(value => value.Length >= 2)
            .Distinct(StringComparer.CurrentCultureIgnoreCase);

    private static bool MatchesInitialAndSurname(string combined, string fullName)
    {
        var words = fullName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return false;
        var surname = words[^1];
        var initial = words[0][0];
        return Regex.IsMatch(combined, $@"\b{Regex.Escape(initial.ToString())}\.?\s+{Regex.Escape(surname)}\b", RegexOptions.IgnoreCase);
    }

    private static string ReadTags(JsonElement item)
    {
        if (!item.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Array) return string.Empty;
        return Collapse(string.Join(' ', tags.EnumerateArray().Select(tag => GetString(tag, "name"))));
    }

    private static async Task<JsonElement> GetJsonWithRetryAsync(string url, CancellationToken cancellationToken)
    {
        const int maximumAttempts = 6;
        for (var attempt = 0; attempt < maximumAttempts; attempt++)
        {
            await ApiPacer.WaitAsync(cancellationToken);
            HttpResponseMessage? response = null;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent", BuildUserAgent());
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
                response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
                {
                    if (response.StatusCode == HttpStatusCode.TooManyRequests &&
                        response.Headers.TryGetValues("X-RateLimit-Available-anon_sustained", out var sustainedValues) &&
                        sustainedValues.Any(value => value == "0"))
                    {
                        response.Dispose();
                        throw new OpenverseRateLimitException("Limite anonimo giornaliero Openverse raggiunto (200 richieste per indirizzo IP). Riprova domani.");
                    }
                    var delay = RetryDelay(response, attempt);
                    response.Dispose();
                    ApiPacer.Postpone(delay);
                    if (attempt == maximumAttempts - 1)
                        throw new HttpRequestException("Openverse sta limitando temporaneamente le richieste.", null, HttpStatusCode.TooManyRequests);
                    await Task.Delay(delay, cancellationToken);
                    continue;
                }
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    response.Dispose();
                    throw new OpenverseRateLimitException("Openverse ha rifiutato la richiesta anonima. Verifica i limiti del servizio e riprova più tardi.");
                }
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                return document.RootElement.Clone();
            }
            catch (HttpRequestException) when (attempt < maximumAttempts - 1)
            {
                response?.Dispose();
                var delay = TimeSpan.FromSeconds(Math.Min(45, Math.Pow(2, attempt + 1)));
                ApiPacer.Postpone(delay);
                await Task.Delay(delay, cancellationToken);
            }
        }
        throw new HttpRequestException("Openverse non ha risposto dopo diversi tentativi.");
    }

    private static TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        var delay = response.Headers.RetryAfter?.Delta;
        if (delay is null && response.Headers.RetryAfter?.Date is not null)
            delay = response.Headers.RetryAfter.Date.Value - DateTimeOffset.UtcNow;
        delay ??= TimeSpan.FromSeconds(attempt switch { 0 => 3, 1 => 8, 2 => 20, _ => 45 });
        if (delay < TimeSpan.FromSeconds(2)) delay = TimeSpan.FromSeconds(2);
        if (delay > TimeSpan.FromSeconds(90)) delay = TimeSpan.FromSeconds(90);
        return delay.Value + TimeSpan.FromMilliseconds(Random.Shared.Next(150, 650));
    }

    private static string BuildUserAgent() => "ArtUro/2.6.0";

    private static HttpClient CreateHttpClient() => new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(90)
    };

    private static HttpClient CreateFlickrPageHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(45)
        };
        client.DefaultRequestHeaders.TryAddWithoutValidation(
            "User-Agent",
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36 ArtUro/2.6.0");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "it-IT,it;q=0.9,en;q=0.7");
        return client;
    }

    private static string SecureUrl(string value) => value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
        ? "https://" + value[7..]
        : value;
    private static string FlickrMarker(string landingUrl)
    {
        var match = Regex.Match(landingUrl, @"flickr\.com/photos/[^/]+/(?<id>\d+)", RegexOptions.IgnoreCase);
        return match.Success ? $"flickr-photo:{match.Groups["id"].Value}" : landingUrl;
    }

    internal static string? OpenImageLicense(string value)
    {
        var license = ArtworkRights.OpenImageLicense(value);
        if (license is not null) return license;
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("http" or "https") || uri.Host != "creativecommons.org")
            return null;

        var parts = uri.AbsolutePath.Trim('/').ToLowerInvariant().Split('/');
        if (parts.Length is < 4 or > 5) return null;
        var suffix = parts[^1].Split('.')[0];
        var localized = suffix is "deed" or "legalcode";
        var port = parts[3];
        var national = parts[0] == "licenses" && parts[2] != "4.0" &&
            (port == "igo" || (port.Length == 2 && port.All(char.IsAsciiLetterLower)));
        if (parts.Length == 4 ? !localized && !national : !national || !localized) return null;
        return ArtworkRights.OpenImageLicense($"https://creativecommons.org/{string.Join('/', parts.Take(3))}/");
    }
    private static string DisplayLicense(string license, string version) => string.IsNullOrWhiteSpace(version)
        ? license.ToUpperInvariant()
        : $"{license.ToUpperInvariant()} {version}";
    private static string Mime(string filetype, string url)
    {
        var value = filetype.Trim().TrimStart('.').ToLowerInvariant();
        if (value.Length == 0)
        {
            try { value = Path.GetExtension(new Uri(url).AbsolutePath).TrimStart('.').ToLowerInvariant(); }
            catch { value = "jpg"; }
        }
        return value switch { "png" => "image/png", "webp" => "image/webp", "tif" or "tiff" => "image/tiff", _ => "image/jpeg" };
    }
    private static int StableId(string value)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return BitConverter.ToInt32(hash, 0) & int.MaxValue;
    }
    private static string PlainText(string value) =>
        Collapse(HtmlTags.Replace(value ?? string.Empty, " "));
    private static string Collapse(string value) => Spaces.Replace(WebUtility.HtmlDecode(value ?? string.Empty), " ").Trim();
    private static string AbsoluteFlickrUrl(string value)
    {
        if (value.StartsWith("//", StringComparison.Ordinal)) return "https:" + value;
        return SecureUrl(value);
    }
    private static string FlickrOwnerPath(string owner) =>
        Uri.EscapeDataString(owner).Replace("%40", "@", StringComparison.OrdinalIgnoreCase);
    private static string Normalize(string value)
    {
        var decomposed = Collapse(value).Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(character));
        }
        return Spaces.Replace(builder.ToString(), " ").Trim();
    }
    private static bool ContainsWord(string text, string word) =>
        Regex.IsMatch(text, $@"\b{Regex.Escape(word)}\b", RegexOptions.IgnoreCase);
    private static string GetString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return string.Empty;
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : value.GetRawText();
    }
    private static int GetInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return 0;
        if (value.TryGetInt32(out var number)) return number;
        return int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number) ? number : 0;
    }
    private static long GetLong(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return 0;
        if (value.TryGetInt64(out var number)) return number;
        return long.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number) ? number : 0;
    }

    private sealed record OpenverseCandidate(
        string Id,
        string Title,
        string Description,
        string MediaUrl,
        string ThumbnailUrl,
        string LandingUrl,
        int Width,
        int Height,
        long Filesize,
        string Filetype,
        string License,
        string LicenseVersion,
        string LicenseUrl,
        string Creator,
        string Tags,
        int Confidence,
        string Evidence);
    private sealed record OpenversePage(int Page, int PageCount, List<JsonElement> Results);
    private sealed record ReliabilityResult(int Confidence, string Evidence);
    private sealed record FlickrPublicPreview(string Url, int Width, int Height);
}

internal sealed record OpenverseSearchOutcome(List<Artwork> Artworks, bool FromCache, int? NextPage);

internal sealed record FlickrPublicSize(
    string PhotoId,
    string Source,
    int Width,
    int Height,
    string Mime,
    bool Available)
{
    public static FlickrPublicSize Unavailable(string photoId) =>
        new(photoId, string.Empty, 0, 0, "image/jpeg", false);
}

internal sealed record FlickrPublicSearchItem(
    string PhotoId,
    string Owner,
    string Title,
    string Description,
    string PreviewUrl,
    int PreviewWidth,
    int PreviewHeight,
    FlickrPublicLicense License,
    int Confidence,
    string Evidence);

internal sealed record FlickrPublicLicense(
    string Code,
    string Version,
    string Display,
    string Url);

internal sealed class OpenverseRateLimitException(string message) : Exception(message);
