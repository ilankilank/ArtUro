using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AtelierIndexDesktop;

internal static class FlickrClient
{
    private const string Endpoint = "https://api.flickr.com/services/rest/";
    private const string OpenLicenses = "4,5,7,8,9,10,11,12";
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly RequestPacer ApiPacer = new(TimeSpan.FromMilliseconds(450));
    private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static string _apiKey = string.Empty;
    private static string _contactEmail = string.Empty;
    private static Dictionary<string, FlickrLicense>? _licenses;

    public static void Configure(string apiKey, string contactEmail)
    {
        Volatile.Write(ref _apiKey, apiKey.Trim());
        Volatile.Write(ref _contactEmail, contactEmail.Trim());
    }

    public static bool HasApiKey => Volatile.Read(ref _apiKey).Length >= 8;

    public static async Task<FlickrSearchOutcome> SearchAsync(
        ArtistIdentity identity,
        string originalQuery,
        bool institutional,
        bool completeInventory,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken) =>
        await SearchAsync(identity, originalQuery, institutional, completeInventory, string.Empty, progress, cancellationToken);

    public static async Task<FlickrSearchOutcome> SearchAsync(
        ArtistIdentity identity,
        string originalQuery,
        bool institutional,
        bool completeInventory,
        string workTitle,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();
        var sourceKey = institutional ? "commons" : "public";
        var cacheQuery = CacheQuery(originalQuery, workTitle);
        if (LocalCache.TryReadFlickrSearch(sourceKey, identity, cacheQuery, completeInventory, out var cached, out var cachedPage))
        {
            progress?.Report(new SearchProgress(
                $"{ProviderName(institutional)} dalla cache: {cached.Count:N0}",
                cached.Count,
                cached.Count,
                cached));
            return new FlickrSearchOutcome(cached, true, cachedPage, institutional);
        }

        var names = SearchQueries(identity, originalQuery, workTitle).Take(institutional ? 5 : 3).ToList();
        var candidates = new Dictionary<string, FlickrCandidate>(StringComparer.Ordinal);
        int? primaryNextPage = null;

        for (var nameIndex = 0; nameIndex < names.Count; nameIndex++)
        {
            var name = names[nameIndex];
            var first = await SearchPageAsync(name, 1, completeInventory ? 200 : 100, institutional, cancellationToken);
            AddCandidates(candidates, first.Photos, identity, originalQuery, institutional);
            if (nameIndex == 0 && first.Page < first.Pages) primaryNextPage = first.Page + 1;
            progress?.Report(new SearchProgress(
                $"{ProviderName(institutional)}: {candidates.Count:N0} candidati",
                candidates.Count,
                0,
                null));

            if (!completeInventory || nameIndex > 0) continue;
            var finalPage = Math.Min(first.Pages, 20);
            for (var page = 2; page <= finalPage; page++)
            {
                var batch = await SearchPageAsync(name, page, 200, institutional, cancellationToken);
                AddCandidates(candidates, batch.Photos, identity, originalQuery, institutional);
                progress?.Report(new SearchProgress(
                    $"{ProviderName(institutional)}: pagina {page}/{finalPage}; candidati {candidates.Count:N0}",
                    candidates.Count,
                    0,
                    null));
            }
            primaryNextPage = null;
        }

        var candidateLimit = completeInventory
            ? (institutional ? 1_000 : 500)
            : (institutional ? 120 : 60);
        var selected = candidates.Values
            .Where(candidate => candidate.Confidence >= (institutional ? 68 : 80))
            .OrderByDescending(candidate => candidate.Confidence)
            .ThenByDescending(candidate => candidate.Views)
            .Take(candidateLimit)
            .ToList();

        var licenses = await GetLicensesAsync(cancellationToken);
        var artworks = new List<Artwork>();
        for (var index = 0; index < selected.Count; index++)
        {
            var candidate = selected[index];
            try
            {
                var (download, preview) = await ResolveDownloadAsync(candidate, cancellationToken);
                if (download is null || preview is null) continue;
                var isOriginal = download.Label.Equals("Original", StringComparison.OrdinalIgnoreCase);
                var license = licenses.GetValueOrDefault(candidate.LicenseId) ?? new FlickrLicense(candidate.LicenseId, "Licenza indicata su Flickr", string.Empty);
                var sourceUrl = $"https://www.flickr.com/photos/{Uri.EscapeDataString(candidate.OwnerId)}/{candidate.Id}";
                artworks.Add(new Artwork(
                    StableId(candidate.Id),
                    string.IsNullOrWhiteSpace(candidate.Title) ? $"Foto Flickr {candidate.Id}" : candidate.Title,
                    $"{identity.Label} (attribuzione ricavata dai metadati Flickr)",
                    download.Source,
                    preview.Source,
                    sourceUrl,
                    download.Width,
                    download.Height,
                    0,
                    MimeFromUrl(download.Source),
                    license.Name,
                    candidate.Confidence,
                    candidate.Evidence,
                    $"owner:{candidate.OwnerName} | flickr-photo:{candidate.Id}",
                    string.Empty,
                    ProviderName(institutional),
                    isOriginal ? "Originale Flickr confermato" : "Massima dimensione disponibile; originale non esposto",
                    license.Url));
            }
            catch (FlickrApiException exception) when (exception.Code is 1 or 2)
            {
                // Foto rimossa o non più accessibile tra ricerca e lettura taglie.
            }

            var processed = index + 1;
            List<Artwork>? snapshot = null;
            if (artworks.Count > 0 && (processed == 1 || processed % 25 == 0)) snapshot = Merge([], artworks);
            progress?.Report(new SearchProgress(
                $"{ProviderName(institutional)}: dimensioni {processed:N0}/{selected.Count:N0}; valide {artworks.Count:N0}",
                selected.Count,
                processed,
                snapshot));
        }

        artworks = Merge([], artworks);
        if (completeInventory) primaryNextPage = null;
        LocalCache.WriteFlickrSearch(sourceKey, identity, cacheQuery, completeInventory, artworks, primaryNextPage);
        return new FlickrSearchOutcome(artworks, false, primaryNextPage, institutional);
    }

    public static async Task<FlickrSearchOutcome> LoadMoreAsync(
        ArtistIdentity identity,
        string originalQuery,
        bool institutional,
        int page,
        List<Artwork> existing,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken) =>
        await LoadMoreAsync(identity, originalQuery, institutional, page, existing, string.Empty, progress, cancellationToken);

    public static async Task<FlickrSearchOutcome> LoadMoreAsync(
        ArtistIdentity identity,
        string originalQuery,
        bool institutional,
        int page,
        List<Artwork> existing,
        string workTitle,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();
        var primaryName = SearchQueries(identity, originalQuery, workTitle).FirstOrDefault() ?? originalQuery;
        var search = await SearchPageAsync(primaryName, page, 100, institutional, cancellationToken);
        var candidates = new Dictionary<string, FlickrCandidate>(StringComparer.Ordinal);
        AddCandidates(candidates, search.Photos, identity, originalQuery, institutional);
        var selected = candidates.Values
            .Where(candidate => candidate.Confidence >= (institutional ? 68 : 80))
            .OrderByDescending(candidate => candidate.Confidence)
            .ThenByDescending(candidate => candidate.Views)
            .Take(institutional ? 120 : 60)
            .ToList();
        var licenses = await GetLicensesAsync(cancellationToken);
        var additional = new List<Artwork>();

        for (var index = 0; index < selected.Count; index++)
        {
            var candidate = selected[index];
            try
            {
                var (download, preview) = await ResolveDownloadAsync(candidate, cancellationToken);
                if (download is null || preview is null) continue;
                var license = licenses.GetValueOrDefault(candidate.LicenseId) ?? new FlickrLicense(candidate.LicenseId, "Licenza indicata su Flickr", string.Empty);
                additional.Add(new Artwork(
                    StableId(candidate.Id), string.IsNullOrWhiteSpace(candidate.Title) ? $"Foto Flickr {candidate.Id}" : candidate.Title, $"{identity.Label} (attribuzione ricavata dai metadati Flickr)",
                    download.Source, preview.Source,
                    $"https://www.flickr.com/photos/{Uri.EscapeDataString(candidate.OwnerId)}/{candidate.Id}",
                    download.Width, download.Height, 0, MimeFromUrl(download.Source), license.Name,
                    candidate.Confidence, candidate.Evidence, $"owner:{candidate.OwnerName} | flickr-photo:{candidate.Id}", string.Empty,
                    ProviderName(institutional),
                    download.Label.Equals("Original", StringComparison.OrdinalIgnoreCase)
                        ? "Originale Flickr confermato"
                        : "Massima dimensione disponibile; originale non esposto",
                    license.Url));
            }
            catch (FlickrApiException exception) when (exception.Code is 1 or 2)
            {
                // Foto rimossa o resa privata dopo la ricerca.
            }
            progress?.Report(new SearchProgress(
                $"{ProviderName(institutional)}: pagina {page}; {index + 1}/{selected.Count}",
                selected.Count,
                index + 1,
                null));
        }

        var merged = Merge(existing, additional);
        int? nextPage = page < search.Pages ? page + 1 : null;
        LocalCache.WriteFlickrSearch(institutional ? "commons" : "public", identity, CacheQuery(originalQuery, workTitle), false, merged, nextPage);
        return new FlickrSearchOutcome(merged, false, nextPage, institutional);
    }

    private static async Task<FlickrPage> SearchPageAsync(
        string text,
        int page,
        int perPage,
        bool institutional,
        CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            ["method"] = "flickr.photos.search",
            ["text"] = text,
            ["license"] = OpenLicenses,
            ["sort"] = "relevance",
            ["safe_search"] = "1",
            ["content_type"] = "1",
            ["media"] = "photos",
            ["extras"] = "description,license,owner_name,original_format,o_dims,url_o,url_l,url_c,url_z,url_m,tags,machine_tags,views,path_alias",
            ["per_page"] = perPage.ToString(CultureInfo.InvariantCulture),
            ["page"] = page.ToString(CultureInfo.InvariantCulture)
        };
        if (institutional) parameters["is_commons"] = "1";
        var root = await ApiAsync(parameters, cancellationToken);
        if (!root.TryGetProperty("photos", out var photos)) return new FlickrPage(page, page, []);
        var items = photos.TryGetProperty("photo", out var photoArray) && photoArray.ValueKind == JsonValueKind.Array
            ? photoArray.EnumerateArray().Select(element => element.Clone()).ToList()
            : [];
        return new FlickrPage(GetInt(photos, "page"), Math.Max(1, GetInt(photos, "pages")), items);
    }

    private static void AddCandidates(
        Dictionary<string, FlickrCandidate> candidates,
        IEnumerable<JsonElement> photos,
        ArtistIdentity identity,
        string originalQuery,
        bool institutional)
    {
        foreach (var photo in photos)
        {
            var id = GetString(photo, "id");
            var owner = GetString(photo, "owner");
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(owner)) continue;
            var title = PlainText(GetString(photo, "title"));
            var description = photo.TryGetProperty("description", out var descriptionElement)
                ? PlainText(GetString(descriptionElement, "_content"))
                : string.Empty;
            var tags = PlainText(GetString(photo, "tags") + " " + GetString(photo, "machine_tags"));
            var reliability = Reliability(identity, originalQuery, title, description, tags, institutional);
            if (reliability.Confidence <= 0) continue;
            var candidate = new FlickrCandidate(
                id,
                owner,
                PlainText(GetString(photo, "ownername")),
                title,
                GetString(photo, "license"),
                GetInt(photo, "views"),
                reliability.Confidence,
                reliability.Evidence,
                GetString(photo, "url_o"),
                GetInt(photo, "o_width"),
                GetInt(photo, "o_height"),
                BestPreviewUrl(photo));
            if (!candidates.TryGetValue(id, out var existing) || candidate.Confidence > existing.Confidence)
                candidates[id] = candidate;
        }
    }

    private static ReliabilityResult Reliability(
        ArtistIdentity identity,
        string originalQuery,
        string title,
        string description,
        string tags,
        bool institutional)
    {
        var combined = Normalize($"{title} {description} {tags}");
        var names = IdentityNames(identity, originalQuery).Select(Normalize).Distinct().ToList();
        if (names.Any(name => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2 && combined.Contains(name, StringComparison.Ordinal)))
            return new ReliabilityResult(institutional ? 96 : 88, institutional
                ? "Account istituzionale Flickr Commons; nome completo nei metadati"
                : "API Flickr diretta; nome completo nei metadati: verificare l’opera");
        if (names.Any(name => MatchesInitialAndSurname(combined, name)))
            return new ReliabilityResult(institutional ? 88 : 80, institutional
                ? "Account istituzionale; nome abbreviato nei metadati"
                : "API Flickr diretta; nome abbreviato nei metadati: verificare");
        if (institutional && names.Any(name => ContainsSurname(combined, name)))
            return new ReliabilityResult(70, "Account istituzionale; solo cognome nei metadati: verificare");
        return new ReliabilityResult(0, "Attribuzione insufficiente");
    }

    private static async Task<List<FlickrSize>> GetSizesAsync(string photoId, CancellationToken cancellationToken)
    {
        var root = await ApiAsync(new Dictionary<string, string>
        {
            ["method"] = "flickr.photos.getSizes",
            ["photo_id"] = photoId
        }, cancellationToken);
        if (!root.TryGetProperty("sizes", out var sizesElement) || !sizesElement.TryGetProperty("size", out var sizeArray)) return [];
        var sizes = new List<FlickrSize>();
        foreach (var item in sizeArray.EnumerateArray())
        {
            sizes.Add(new FlickrSize(
                GetString(item, "label"),
                GetInt(item, "width"),
                GetInt(item, "height"),
                GetString(item, "source"),
                GetString(item, "url"),
                GetString(item, "media")));
        }
        return sizes;
    }

    private static async Task<(FlickrSize? Download, FlickrSize? Preview)> ResolveDownloadAsync(
        FlickrCandidate candidate,
        CancellationToken cancellationToken)
    {
        // Quando photos.search espone esplicitamente url_o e le dimensioni
        // originali, non serve una seconda chiamata per foto.
        if (!string.IsNullOrWhiteSpace(candidate.DirectOriginalUrl) && candidate.OriginalWidth > 0 && candidate.OriginalHeight > 0)
        {
            var original = new FlickrSize(
                "Original", candidate.OriginalWidth, candidate.OriginalHeight,
                candidate.DirectOriginalUrl, string.Empty, "photo");
            var directPreview = string.IsNullOrWhiteSpace(candidate.DirectPreviewUrl)
                ? original
                : new FlickrSize("Preview", 0, 0, candidate.DirectPreviewUrl, string.Empty, "photo");
            return (original, directPreview);
        }

        // Se l’originale non è esposto, getSizes è la verifica autorevole della
        // massima taglia effettivamente scaricabile per quella foto.
        var sizes = await GetSizesAsync(candidate.Id, cancellationToken);
        var valid = sizes
            .Where(size => size.Media.Equals("photo", StringComparison.OrdinalIgnoreCase) && size.Width > 0 && size.Height > 0 && !string.IsNullOrWhiteSpace(size.Source))
            .ToList();
        var download = valid
            .OrderByDescending(size => size.Label.Equals("Original", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(size => size.Width * (long)size.Height)
            .FirstOrDefault();
        if (download is null) return (null, null);
        var preview = valid.OrderBy(size => Math.Abs(Math.Max(size.Width, size.Height) - 800)).FirstOrDefault() ?? download;
        return (download, preview);
    }

    private static string BestPreviewUrl(JsonElement photo)
    {
        foreach (var key in new[] { "url_c", "url_z", "url_l", "url_m" })
        {
            var value = GetString(photo, key);
            if (!string.IsNullOrWhiteSpace(value)) return value;
        }
        return string.Empty;
    }

    private static async Task<Dictionary<string, FlickrLicense>> GetLicensesAsync(CancellationToken cancellationToken)
    {
        if (_licenses is not null) return _licenses;
        var root = await ApiAsync(new Dictionary<string, string>
        {
            ["method"] = "flickr.photos.licenses.getInfo"
        }, cancellationToken);
        var licenses = new Dictionary<string, FlickrLicense>(StringComparer.Ordinal);
        if (root.TryGetProperty("licenses", out var licensesElement) && licensesElement.TryGetProperty("license", out var array))
        {
            foreach (var item in array.EnumerateArray())
            {
                var id = GetString(item, "id");
                if (!string.IsNullOrWhiteSpace(id))
                    licenses[id] = new FlickrLicense(id, GetString(item, "name"), GetString(item, "url"));
            }
        }
        _licenses = licenses;
        return licenses;
    }

    private static async Task<JsonElement> ApiAsync(Dictionary<string, string> parameters, CancellationToken cancellationToken)
    {
        EnsureConfigured();
        const int maximumAttempts = 6;
        var values = new Dictionary<string, string>(parameters)
        {
            ["api_key"] = Volatile.Read(ref _apiKey),
            ["format"] = "json",
            ["nojsoncallback"] = "1"
        };

        for (var attempt = 0; attempt < maximumAttempts; attempt++)
        {
            await ApiPacer.WaitAsync(cancellationToken);
            HttpResponseMessage? response = null;
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint);
                request.Headers.TryAddWithoutValidation("User-Agent", BuildUserAgent());
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
                request.Content = new FormUrlEncodedContent(values);
                response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
                {
                    var delay = RetryDelay(response, attempt);
                    response.Dispose();
                    ApiPacer.Postpone(delay);
                    await Task.Delay(delay, cancellationToken);
                    continue;
                }
                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                var root = document.RootElement.Clone();
                if (GetString(root, "stat") == "fail")
                {
                    var code = GetInt(root, "code");
                    var message = GetString(root, "message");
                    if (code is 10 or 105 && attempt < maximumAttempts - 1)
                    {
                        var delay = TimeSpan.FromSeconds(Math.Min(60, 5 * Math.Pow(2, attempt)));
                        ApiPacer.Postpone(delay);
                        await Task.Delay(delay, cancellationToken);
                        continue;
                    }
                    throw new FlickrApiException(code, code == 100
                        ? "La chiave API Flickr non è valida o è scaduta."
                        : $"Flickr API: {message}");
                }
                return root;
            }
            catch (HttpRequestException) when (attempt < maximumAttempts - 1)
            {
                response?.Dispose();
                var delay = TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, attempt + 1)));
                ApiPacer.Postpone(delay);
                await Task.Delay(delay, cancellationToken);
            }
        }
        throw new FlickrApiException(0, "Flickr non ha risposto dopo diversi tentativi.");
    }

    private static void EnsureConfigured()
    {
        if (!HasApiKey)
            throw new FlickrApiException(100, "Inserisci una chiave API Flickr nelle Impostazioni.");
    }

    private static List<string> IdentityNames(ArtistIdentity identity, string originalQuery)
    {
        var cleanQuery = Collapse(originalQuery);
        var includeQuery = string.IsNullOrWhiteSpace(identity.Qid) || cleanQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 1;
        return new[] { identity.Label }
            .Concat(includeQuery ? [cleanQuery] : [])
            .Concat(identity.Aliases)
            .Where(value => !string.IsNullOrWhiteSpace(value) && value.Trim().Length >= 3)
            .Select(Collapse)
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .OrderByDescending(value => value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length)
            .ThenByDescending(value => value.Length)
            .ToList();
    }

    private static IEnumerable<string> SearchQueries(ArtistIdentity identity, string originalQuery, string workTitle)
    {
        var names = IdentityNames(identity, originalQuery);
        if (string.IsNullOrWhiteSpace(workTitle)) return names;
        var title = Collapse(workTitle);
        return names
            .Take(5)
            .SelectMany(name => new[] { $"\"{title}\" {name}", $"{title} {name}" })
            .Distinct(StringComparer.CurrentCultureIgnoreCase);
    }

    private static string CacheQuery(string originalQuery, string workTitle) =>
        string.IsNullOrWhiteSpace(workTitle) ? originalQuery : $"{originalQuery} | opera:{Collapse(workTitle)}";

    private static bool MatchesInitialAndSurname(string text, string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return false;
        return ContainsWord(text, words[^1]) &&
               (ContainsWord(text, words[0]) || Regex.IsMatch(text, $@"\b{Regex.Escape(words[0][..1])}\b", RegexOptions.IgnoreCase));
    }

    private static bool ContainsSurname(string text, string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length >= 2 && ContainsWord(text, words[^1]);
    }

    private static List<Artwork> Merge(IEnumerable<Artwork> existing, IEnumerable<Artwork> additional) =>
        existing.Concat(additional)
            .GroupBy(item => item.SourceUrl, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.Confidence).ThenByDescending(item => item.Width * (long)item.Height).First())
            .OrderByDescending(item => item.Confidence)
            .ThenByDescending(item => item.Width * (long)item.Height)
            .ToList();

    private static string ProviderName(bool institutional) => institutional ? "Flickr Commons" : "Flickr API diretta";

    private static int StableId(string value)
    {
        unchecked
        {
            var hash = 17;
            foreach (var character in value) hash = hash * 31 + character;
            return hash & int.MaxValue;
        }
    }

    private static string MimeFromUrl(string url)
    {
        var path = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.AbsolutePath : url;
        return Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".tif" or ".tiff" => "image/tiff",
            _ => "image/jpeg"
        };
    }

    private static TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        var delay = response.Headers.RetryAfter?.Delta;
        if (delay is null && response.Headers.RetryAfter?.Date is not null)
            delay = response.Headers.RetryAfter.Date.Value - DateTimeOffset.UtcNow;
        delay ??= TimeSpan.FromSeconds(attempt switch { 0 => 5, 1 => 12, 2 => 30, _ => 60 });
        if (delay < TimeSpan.FromSeconds(2)) delay = TimeSpan.FromSeconds(2);
        if (delay > TimeSpan.FromSeconds(120)) delay = TimeSpan.FromSeconds(120);
        return delay.Value + TimeSpan.FromMilliseconds(Random.Shared.Next(150, 650));
    }

    private static string BuildUserAgent()
    {
        var email = Volatile.Read(ref _contactEmail);
        return SettingsStore.IsValidContactEmail(email)
            ? $"ArtUro/2.6.0 ({email})"
            : "ArtUro/2.6.0";
    }

    private static HttpClient CreateHttpClient() => new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(120)
    };

    private static string PlainText(string value) => Collapse(WebUtility.HtmlDecode(Tags.Replace(value ?? string.Empty, " ")));
    private static string Collapse(string value) => Spaces.Replace(value ?? string.Empty, " ").Trim();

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

    private static bool ContainsWord(string text, string word) => Regex.IsMatch(text, $@"\b{Regex.Escape(word)}\b", RegexOptions.IgnoreCase);

    private static string GetString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return string.Empty;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.GetRawText(),
            _ => string.Empty
        };
    }

    private static int GetInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return 0;
        if (value.TryGetInt32(out var number)) return number;
        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out number)
            ? number
            : 0;
    }

    private sealed record FlickrCandidate(
        string Id,
        string OwnerId,
        string OwnerName,
        string Title,
        string LicenseId,
        int Views,
        int Confidence,
        string Evidence,
        string DirectOriginalUrl,
        int OriginalWidth,
        int OriginalHeight,
        string DirectPreviewUrl);

    private sealed record FlickrPage(int Page, int Pages, List<JsonElement> Photos);
    private sealed record FlickrSize(string Label, int Width, int Height, string Source, string Url, string Media);
    private sealed record FlickrLicense(string Id, string Name, string Url);
    private sealed record ReliabilityResult(int Confidence, string Evidence);
}

internal sealed record FlickrSearchOutcome(List<Artwork> Artworks, bool FromCache, int? NextPage, bool Institutional);

internal sealed class FlickrApiException(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}
