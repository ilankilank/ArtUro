using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace AtelierIndexDesktop;

/// <summary>
/// Risolutore condiviso per IIIF Presentation 2/3 e Image API 2/3.
/// I connettori delle collezioni devono occuparsi soltanto della scoperta:
/// questo componente traduce manifesti e servizi immagine nel file massimo
/// effettivamente esposto dal server.
/// </summary>
internal static class IiifClient
{
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly SemaphoreSlim NetworkSlots = new(4, 4);
    private static readonly ConcurrentDictionary<string, IiifResolvedImage> MemoryCache =
        new(StringComparer.OrdinalIgnoreCase);
    private static string _contactEmail = string.Empty;

    public static void SetContactEmail(string email) => Volatile.Write(ref _contactEmail, email.Trim());

    public static async Task<List<IiifResolvedImage>> ResolveManifestAsync(
        string manifestUrl,
        int maximumImages,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(manifestUrl) || maximumImages <= 0) return [];

        var json = await GetStringAsync(manifestUrl, cancellationToken);
        var manifest = ParseManifestDocument(json);
        var selected = manifest.Images.Take(maximumImages).ToList();
        var tasks = selected.Select(candidate => ResolveCandidateAsync(candidate, cancellationToken));
        var resolved = await Task.WhenAll(tasks);
        return resolved.Where(image => image is not null).Cast<IiifResolvedImage>().ToList();
    }

    public static async Task<IiifResolvedImage?> ResolveImageServiceAsync(
        string serviceId,
        string? fallbackImageUrl,
        string? previewUrl,
        int fallbackWidth,
        int fallbackHeight,
        string label,
        string rights,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(serviceId) && string.IsNullOrWhiteSpace(fallbackImageUrl)) return null;
        var candidate = new IiifImageCandidate(
            label,
            string.Empty,
            NormalizeServiceId(serviceId),
            fallbackImageUrl ?? string.Empty,
            previewUrl ?? string.Empty,
            fallbackWidth,
            fallbackHeight,
            "image/jpeg",
            rights,
            GuessImageApiVersion(serviceId),
            string.Empty,
            string.Empty);
        return await ResolveCandidateAsync(candidate, cancellationToken);
    }

    private static async Task<IiifResolvedImage?> ResolveCandidateAsync(
        IiifImageCandidate candidate,
        CancellationToken cancellationToken)
    {
        var cacheKey = string.IsNullOrWhiteSpace(candidate.ServiceId)
            ? candidate.DirectImageUrl
            : candidate.ServiceId;
        if (!string.IsNullOrWhiteSpace(cacheKey) && MemoryCache.TryGetValue(cacheKey, out var cached)) return cached;

        IiifImageInfo? info = null;
        if (!string.IsNullOrWhiteSpace(candidate.ServiceId))
        {
            try
            {
                var json = await GetStringAsync(candidate.ServiceId.TrimEnd('/') + "/info.json", cancellationToken);
                info = ParseImageInfoDocument(json, candidate.ServiceId);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Un manifesto può essere valido anche quando info.json è
                // temporaneamente bloccato: in quel caso usiamo i dati del canvas.
            }
        }

        var resolved = BuildResolvedImage(candidate, info);
        if (resolved is not null && !string.IsNullOrWhiteSpace(cacheKey)) MemoryCache[cacheKey] = resolved;
        return resolved;
    }

    internal static IiifManifestDocument ParseManifestDocument(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var label = ReadLanguageValue(root, "label");
        var rights = FirstNonEmpty(
            ReadLanguageValue(root, "rights"),
            ReadLanguageValue(root, "license"),
            ReadLanguageValue(root, "requiredStatement"),
            ReadLanguageValue(root, "attribution"));
        var images = new List<IiifImageCandidate>();

        if (root.TryGetProperty("sequences", out var sequences) && sequences.ValueKind == JsonValueKind.Array)
            ParsePresentation2(sequences, label, rights, images);
        if (root.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            ParsePresentation3(items, label, rights, images);

        return new IiifManifestDocument(label, rights, images
            .Where(image => !string.IsNullOrWhiteSpace(image.ServiceId) ||
                !string.IsNullOrWhiteSpace(image.DirectImageUrl) ||
                !string.IsNullOrWhiteSpace(image.MasterImageUrl))
            .GroupBy(image => FirstNonEmpty(image.MasterImageUrl, image.ServiceId, image.DirectImageUrl), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList());
    }

    private static void ParsePresentation2(
        JsonElement sequences,
        string manifestLabel,
        string manifestRights,
        List<IiifImageCandidate> images)
    {
        foreach (var sequence in sequences.EnumerateArray())
        {
            if (!sequence.TryGetProperty("canvases", out var canvases) || canvases.ValueKind != JsonValueKind.Array) continue;
            foreach (var canvas in canvases.EnumerateArray())
            {
                var canvasId = ReadId(canvas);
                var canvasLabel = FirstNonEmpty(ReadLanguageValue(canvas, "label"), manifestLabel);
                var canvasWidth = ReadInt(canvas, "width");
                var canvasHeight = ReadInt(canvas, "height");
                var rendering = ReadRendering(canvas);
                if (!canvas.TryGetProperty("images", out var annotations) || annotations.ValueKind != JsonValueKind.Array) continue;
                foreach (var annotation in annotations.EnumerateArray())
                {
                    if (!annotation.TryGetProperty("resource", out var resource)) continue;
                    foreach (var body in EnumerateObjects(resource))
                    {
                        var service = ReadService(body);
                        var direct = ReadId(body);
                        images.Add(new IiifImageCandidate(
                            canvasLabel,
                            canvasId,
                            service.Id,
                            direct,
                            direct,
                            PositiveOr(ReadInt(body, "width"), canvasWidth),
                            PositiveOr(ReadInt(body, "height"), canvasHeight),
                            FirstNonEmpty(ReadLanguageValue(body, "format"), "image/jpeg"),
                            FirstNonEmpty(ReadLanguageValue(body, "license"), manifestRights),
                            PositiveOr(service.Version, 2),
                            rendering.Url,
                            rendering.Mime));
                    }
                }
            }
        }
    }

    private static void ParsePresentation3(
        JsonElement canvases,
        string manifestLabel,
        string manifestRights,
        List<IiifImageCandidate> images)
    {
        foreach (var canvas in canvases.EnumerateArray())
        {
            var canvasId = ReadId(canvas);
            var canvasLabel = FirstNonEmpty(ReadLanguageValue(canvas, "label"), manifestLabel);
            var canvasRights = FirstNonEmpty(ReadLanguageValue(canvas, "rights"), manifestRights);
            var canvasWidth = ReadInt(canvas, "width");
            var canvasHeight = ReadInt(canvas, "height");
            var rendering = ReadRendering(canvas);
            if (!canvas.TryGetProperty("items", out var pages) || pages.ValueKind != JsonValueKind.Array) continue;
            foreach (var page in pages.EnumerateArray())
            {
                if (!page.TryGetProperty("items", out var annotations) || annotations.ValueKind != JsonValueKind.Array) continue;
                foreach (var annotation in annotations.EnumerateArray())
                {
                    if (!annotation.TryGetProperty("body", out var bodyElement)) continue;
                    foreach (var body in EnumerateObjects(bodyElement))
                    {
                        var service = ReadService(body);
                        var direct = ReadId(body);
                        images.Add(new IiifImageCandidate(
                            FirstNonEmpty(ReadLanguageValue(body, "label"), canvasLabel),
                            canvasId,
                            service.Id,
                            direct,
                            ReadThumbnail(body, direct),
                            PositiveOr(ReadInt(body, "width"), canvasWidth),
                            PositiveOr(ReadInt(body, "height"), canvasHeight),
                            FirstNonEmpty(ReadLanguageValue(body, "format"), "image/jpeg"),
                            FirstNonEmpty(ReadLanguageValue(body, "rights"), canvasRights),
                            PositiveOr(service.Version, 3),
                            rendering.Url,
                            rendering.Mime));
                    }
                }
            }
        }
    }

    internal static IiifImageInfo ParseImageInfoDocument(string json, string fallbackServiceId)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var serviceId = NormalizeServiceId(FirstNonEmpty(ReadId(root), fallbackServiceId));
        var width = ReadInt(root, "width");
        var height = ReadInt(root, "height");
        var version = GuessImageApiVersion(FirstNonEmpty(ReadContext(root), ReadProfile(root), serviceId));
        var maxWidth = 0;
        var maxHeight = 0;
        long maxArea = 0;

        if (root.TryGetProperty("profile", out var profile) && profile.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in profile.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                maxWidth = PositiveOr(ReadInt(item, "maxWidth"), maxWidth);
                maxHeight = PositiveOr(ReadInt(item, "maxHeight"), maxHeight);
                maxArea = PositiveOr(ReadLong(item, "maxArea"), maxArea);
            }
        }

        if (root.TryGetProperty("maxWidth", out _)) maxWidth = PositiveOr(ReadInt(root, "maxWidth"), maxWidth);
        if (root.TryGetProperty("maxHeight", out _)) maxHeight = PositiveOr(ReadInt(root, "maxHeight"), maxHeight);
        if (root.TryGetProperty("maxArea", out _)) maxArea = PositiveOr(ReadLong(root, "maxArea"), maxArea);
        (width, height) = ApplyLimits(width, height, maxWidth, maxHeight, maxArea);
        return new IiifImageInfo(serviceId, width, height, PositiveOr(version, 2), maxWidth, maxHeight, maxArea);
    }

    internal static IiifResolvedImage? BuildResolvedImage(IiifImageCandidate candidate, IiifImageInfo? info)
    {
        var serviceId = NormalizeServiceId(FirstNonEmpty(info?.ServiceId, candidate.ServiceId));
        var width = PositiveOr(info?.Width ?? 0, candidate.Width);
        var height = PositiveOr(info?.Height ?? 0, candidate.Height);
        var version = PositiveOr(info?.Version ?? 0, candidate.ImageApiVersion);
        if (IsArticImageService(serviceId))
        {
            // Chicago's public endpoint allowlist is narrower than info.json's
            // generic IIIF capabilities. Full/max/!w,h requests are not supported.
            var publicDomain = ArtworkRights.OpenImageLicense(candidate.Rights) is "Public Domain Mark" or "CC0";
            var originalWidth = ArticImageWidth(width, publicDomain ? 1686 : 843);
            var previewWidth = ArticImageWidth(width, 843);
            var availableHeight = width > 0 && height > 0
                ? Math.Max(1, (int)Math.Round(height * (double)originalWidth / width)) : 0;
            return new IiifResolvedImage(
                $"{serviceId}/full/{originalWidth},/0/default.jpg",
                $"{serviceId}/full/{previewWidth},/0/default.jpg",
                originalWidth, availableHeight, "image/jpeg", candidate.Label, candidate.Rights,
                serviceId, candidate.CanvasId,
                $"Immagine IIIF nelle dimensioni consentite da Chicago ({originalWidth} px di larghezza)");
        }
        var original = !string.IsNullOrWhiteSpace(candidate.MasterImageUrl)
            ? candidate.MasterImageUrl
            : string.IsNullOrWhiteSpace(serviceId)
                ? candidate.DirectImageUrl
                : BuildImageUrl(serviceId, version, width, height, original: true, constrained: IsConstrained(info));
        if (string.IsNullOrWhiteSpace(original)) return null;

        var preview = candidate.PreviewUrl;
        if (string.IsNullOrWhiteSpace(preview))
            preview = string.IsNullOrWhiteSpace(serviceId)
                ? original
                : BuildImageUrl(serviceId, version, width, height, original: false, constrained: false);

        var status = !string.IsNullOrWhiteSpace(candidate.MasterImageUrl)
            ? "File master esposto dal manifesto IIIF"
            : string.IsNullOrWhiteSpace(serviceId)
                ? "File massimo indicato dal manifesto IIIF"
                : info is null
                    ? $"Massimo IIIF costruito dal manifesto (Image API v{version})"
                    : $"Originale IIIF verificato tramite info.json (Image API v{version})";
        return new IiifResolvedImage(
            original,
            preview,
            width,
            height,
            NormalizeMime(FirstNonEmpty(candidate.MasterMime, candidate.Mime)),
            candidate.Label,
            candidate.Rights,
            serviceId,
            candidate.CanvasId,
            status);
    }

    private static int ArticImageWidth(int nativeWidth, int maximumWidth)
    {
        foreach (var size in new[] { 1686, 1200, 843, 800, 600, 400, 200, 112 })
            if (size <= maximumWidth && (nativeWidth <= 0 || size <= nativeWidth)) return size;
        return 112;
    }

    private static bool IsArticImageService(string serviceId) =>
        Uri.TryCreate(serviceId, UriKind.Absolute, out var uri) &&
        OpenAccessRequestPolicies.IsArticUrl(uri) && uri.AbsolutePath.StartsWith("/iiif/2/", StringComparison.Ordinal);

    internal static string NormalizeLegacyArticImageUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !OpenAccessRequestPolicies.IsArticUrl(uri) ||
            uri.Query.Length > 0 || uri.Fragment.Length > 0) return url;
        var legacy = System.Text.RegularExpressions.Regex.Match(uri.AbsolutePath,
            @"^(?<service>/iiif/2/[^/]+)/full/(?:full|max|!\d+,\d+)/0/default\.jpg$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        // Cached URLs and old queue items carry no trustworthy image-rights
        // context. The universally documented 843px rendition is safe for both.
        return legacy.Success
            ? uri.GetLeftPart(UriPartial.Authority) + legacy.Groups["service"].Value + "/full/843,/0/default.jpg"
            : url;
    }

    internal static string BuildImageUrl(
        string serviceId,
        int version,
        int width,
        int height,
        bool original,
        bool constrained)
    {
        var root = NormalizeServiceId(serviceId).TrimEnd('/');
        if (original)
        {
            if (constrained && width > 0 && height > 0) return $"{root}/full/!{width},{height}/0/default.jpg";
            return version >= 3
                ? $"{root}/full/max/0/default.jpg"
                : $"{root}/full/full/0/default.jpg";
        }

        if (width > 0 && height > 0 && Math.Max(width, height) <= 1200)
            return version >= 3
                ? $"{root}/full/max/0/default.jpg"
                : $"{root}/full/full/0/default.jpg";
        return $"{root}/full/1200,/0/default.jpg";
    }

    private static bool IsConstrained(IiifImageInfo? info) =>
        info is not null && (info.MaxWidth > 0 || info.MaxHeight > 0 || info.MaxArea > 0) &&
        (info.Width > 0 && info.Height > 0);

    private static (int Width, int Height) ApplyLimits(
        int width,
        int height,
        int maxWidth,
        int maxHeight,
        long maxArea)
    {
        if (width <= 0 || height <= 0) return (width, height);
        var scale = 1d;
        if (maxWidth > 0 && width > maxWidth) scale = Math.Min(scale, maxWidth / (double)width);
        if (maxHeight > 0 && height > maxHeight) scale = Math.Min(scale, maxHeight / (double)height);
        if (maxArea > 0 && width * (long)height > maxArea)
            scale = Math.Min(scale, Math.Sqrt(maxArea / (double)(width * (long)height)));
        return scale >= 1d
            ? (width, height)
            : (Math.Max(1, (int)Math.Floor(width * scale)), Math.Max(1, (int)Math.Floor(height * scale)));
    }

    private static IiifService ReadService(JsonElement body)
    {
        if (!body.TryGetProperty("service", out var serviceElement)) return new IiifService(string.Empty, 0);
        foreach (var service in EnumerateObjects(serviceElement))
        {
            var id = NormalizeServiceId(ReadId(service));
            if (string.IsNullOrWhiteSpace(id)) continue;
            var version = GuessImageApiVersion(FirstNonEmpty(ReadContext(service), ReadProfile(service), id));
            return new IiifService(id, version);
        }
        return new IiifService(string.Empty, 0);
    }

    private static string ReadThumbnail(JsonElement element, string fallback)
    {
        if (!element.TryGetProperty("thumbnail", out var thumbnail)) return fallback;
        foreach (var item in EnumerateObjects(thumbnail))
        {
            var id = ReadId(item);
            if (!string.IsNullOrWhiteSpace(id)) return id;
        }
        return fallback;
    }

    private static (string Url, string Mime) ReadRendering(JsonElement canvas)
    {
        if (!canvas.TryGetProperty("rendering", out var rendering)) return (string.Empty, string.Empty);
        foreach (var item in EnumerateObjects(rendering))
        {
            var id = ReadId(item);
            if (string.IsNullOrWhiteSpace(id)) continue;
            return (id, FirstNonEmpty(ReadLanguageValue(item, "format"), "image/tiff"));
        }
        return (string.Empty, string.Empty);
    }

    private static IEnumerable<JsonElement> EnumerateObjects(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            yield return element;
            yield break;
        }
        if (element.ValueKind != JsonValueKind.Array) yield break;
        foreach (var item in element.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Object) yield return item;
    }

    private static string ReadLanguageValue(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return string.Empty;
        return ReadLanguageValue(value);
    }

    private static string ReadLanguageValue(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String) return value.GetString() ?? string.Empty;
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in value.EnumerateArray())
            {
                var text = ReadLanguageValue(item);
                if (!string.IsNullOrWhiteSpace(text)) return text;
            }
            return string.Empty;
        }
        if (value.ValueKind != JsonValueKind.Object) return string.Empty;
        foreach (var key in new[] { "value", "@value", "none", "en", "it", "fr", "de", "da" })
            if (value.TryGetProperty(key, out var item))
            {
                var text = ReadLanguageValue(item);
                if (!string.IsNullOrWhiteSpace(text)) return text;
            }
        foreach (var property in value.EnumerateObject())
        {
            var text = ReadLanguageValue(property.Value);
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }
        return string.Empty;
    }

    private static string ReadId(JsonElement element) => FirstNonEmpty(
        ReadString(element, "id"),
        ReadString(element, "@id"));

    private static string ReadContext(JsonElement element) =>
        element.TryGetProperty("@context", out var context) ? ReadLanguageValue(context) : string.Empty;

    private static string ReadProfile(JsonElement element) =>
        element.TryGetProperty("profile", out var profile) ? ReadLanguageValue(profile) : string.Empty;

    private static string ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static int ReadInt(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return 0;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)) return number;
        return value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), out number) ? number : 0;
    }

    private static long ReadLong(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return 0;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)) return number;
        return value.ValueKind == JsonValueKind.String && long.TryParse(value.GetString(), out number) ? number : 0;
    }

    private static int GuessImageApiVersion(string value)
    {
        if (value.Contains("/image/3", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("/iiif/3/", StringComparison.OrdinalIgnoreCase)) return 3;
        if (value.Contains("/image/2", StringComparison.OrdinalIgnoreCase) ||
            value.Contains("/iiif/2/", StringComparison.OrdinalIgnoreCase)) return 2;
        return 0;
    }

    private static string NormalizeServiceId(string? value)
    {
        var clean = value?.Trim() ?? string.Empty;
        if (clean.EndsWith("/info.json", StringComparison.OrdinalIgnoreCase)) clean = clean[..^10];
        return clean.TrimEnd('/');
    }

    private static string NormalizeMime(string value) => value.ToLowerInvariant() switch
    {
        "image/tif" => "image/tiff",
        "image/tiff" => "image/tiff",
        "image/png" => "image/png",
        "image/webp" => "image/webp",
        _ => "image/jpeg"
    };

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim() ?? string.Empty;

    private static int PositiveOr(int value, int fallback) => value > 0 ? value : fallback;
    private static long PositiveOr(long value, long fallback) => value > 0 ? value : fallback;

    private static async Task<string> GetStringAsync(string url, CancellationToken cancellationToken)
    {
        var isArtic = Uri.TryCreate(url, UriKind.Absolute, out var parsedUrl) && OpenAccessRequestPolicies.IsArticUrl(parsedUrl);
        await NetworkSlots.WaitAsync(cancellationToken);
        try
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                if (isArtic) await OpenAccessRequestPolicies.Artic.WaitAsync(cancellationToken);
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                var email = Volatile.Read(ref _contactEmail);
                if (isArtic)
                    request.Headers.TryAddWithoutValidation("AIC-User-Agent",
                        SettingsStore.IsValidContactEmail(email)
            ? $"ArtUro/2.6.0 ({email})"
            : "ArtUro/2.6.0");
                using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (response.IsSuccessStatusCode) return await response.Content.ReadAsStringAsync(cancellationToken);
                if (response.StatusCode == HttpStatusCode.NotFound) return string.Empty;
                if (response.StatusCode != HttpStatusCode.TooManyRequests && (int)response.StatusCode < 500)
                    response.EnsureSuccessStatusCode();
                var delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMilliseconds(650 * Math.Pow(2, attempt));
                await Task.Delay(delay, cancellationToken);
            }
        }
        finally
        {
            NetworkSlots.Release();
        }
        throw new HttpRequestException("Il servizio IIIF non ha risposto dopo diversi tentativi.");
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(8),
            ConnectTimeout = TimeSpan.FromSeconds(12)
        };
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(35) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) ArtUro/2.6.0");
        return client;
    }
}

internal sealed record IiifManifestDocument(string Label, string Rights, List<IiifImageCandidate> Images);

internal sealed record IiifImageCandidate(
    string Label,
    string CanvasId,
    string ServiceId,
    string DirectImageUrl,
    string PreviewUrl,
    int Width,
    int Height,
    string Mime,
    string Rights,
    int ImageApiVersion,
    string MasterImageUrl,
    string MasterMime);

internal sealed record IiifImageInfo(
    string ServiceId,
    int Width,
    int Height,
    int Version,
    int MaxWidth,
    int MaxHeight,
    long MaxArea);

internal sealed record IiifResolvedImage(
    string OriginalUrl,
    string PreviewUrl,
    int Width,
    int Height,
    string Mime,
    string Label,
    string Rights,
    string ServiceId,
    string CanvasId,
    string Status);

internal sealed record IiifService(string Id, int Version);

internal static class OpenAccessRequestPolicies
{
    internal static bool IsArticUrl(Uri uri) => uri.Scheme == Uri.UriSchemeHttps &&
        (uri.Host.Equals("artic.edu", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith(".artic.edu", StringComparison.OrdinalIgnoreCase));

    // L'Art Institute of Chicago richiede di non superare 60 richieste/minuto.
    internal static readonly RequestPacer Artic = new(TimeSpan.FromMilliseconds(1_050));
}
