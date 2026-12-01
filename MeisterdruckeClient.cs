using System.Net;
using System.Text.RegularExpressions;

namespace AtelierIndexDesktop;

internal static class MeisterdruckeClient
{
    // Sospesa in attesa di un accordo sul reperimento e l'uso delle riproduzioni.
    internal static bool IsEnabled { get; } = false;
    internal const string Provider = "Meisterdrucke";
    private const string BaseUrl = "https://www.meisterdrucke.it";
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly Regex CardRegex = new(
        @"(?:<a[^>]+href=['""](?<href>/stampe-d-arte/[^'""]+)['""][^>]*>\s*)?<img[^>]+src=['""](?<src>/kunstwerke/400w/(?<fname>[^'""]+?)\.jpg)['""][^>]*alt=['""](?<alt>[^'""]*)['""]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex IdRegex = new(
        @"\(MeisterDrucke-(?<id>\d+)\)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex NextPageRegex = new(
        @"class=""page-item""[^>]*>\s*<a[^>]*class=""page-link""[^>]*href=""[^""]*?/(?<nextPage>\d+)\.html",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            ConnectTimeout = TimeSpan.FromSeconds(15)
        };

        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        client.DefaultRequestHeaders.Add("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
        client.DefaultRequestHeaders.Add("Accept-Language", "it,en;q=0.9");
        return client;
    }

    public static async Task<MuseumSourcePage> SearchAsync(
        ArtistIdentity identity,
        string query,
        int page,
        CancellationToken cancellationToken,
        string? workTitle = null)
    {
        if (!IsEnabled) return new MuseumSourcePage([], false);

        var artist = !string.IsNullOrWhiteSpace(identity?.Label) ? identity.Label.Trim() : query.Trim();

        string searchTerms;
        if (string.IsNullOrWhiteSpace(workTitle))
        {
            searchTerms = artist;
        }
        else
        {
            // Rimuove stop words e articoli che mandano in crisi il motore di ricerca di Meisterdrucke
            var sigTerms = MultilingualArtTitle.ExtractSignificantTerms(workTitle);
            var cleanWork = sigTerms.Count > 0 ? string.Join(' ', sigTerms) : workTitle.Trim();
            searchTerms = string.IsNullOrWhiteSpace(artist)
                ? cleanWork
                : $"{artist} {cleanWork}".Trim();
        }

        if (string.IsNullOrWhiteSpace(searchTerms) || searchTerms.Length < 2)
            return new MuseumSourcePage([], false);

        var pageIndex = Math.Max(1, page);
        var encodedQuery = Uri.EscapeDataString(searchTerms);
        var searchUrl = pageIndex == 1
            ? $"{BaseUrl}/suche/{encodedQuery}.html"
            : $"{BaseUrl}/suche/{encodedQuery}/{pageIndex}.html?engine=standard";

        try
        {
            using var response = await Http.GetAsync(searchUrl, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                if (response.StatusCode == HttpStatusCode.NotFound)
                    return new MuseumSourcePage([], false);
                throw new HttpRequestException($"Meisterdrucke HTTP {(int)response.StatusCode}");
            }

            var html = await response.Content.ReadAsStringAsync(cancellationToken);
            var result = ParseSearchHtml(html, artist, pageIndex);

            // Se la ricerca combinata artista+opera non produce risultati a pagina 1, ripiega sulla ricerca per solo artista
            if (result.Artworks.Count == 0 && pageIndex == 1 && !string.IsNullOrWhiteSpace(workTitle) && !string.IsNullOrWhiteSpace(artist))
            {
                try
                {
                    var artistUrl = $"{BaseUrl}/suche/{Uri.EscapeDataString(artist)}.html";
                    using var fallbackResp = await Http.GetAsync(artistUrl, cancellationToken);
                    if (fallbackResp.IsSuccessStatusCode)
                    {
                        var fallbackHtml = await fallbackResp.Content.ReadAsStringAsync(cancellationToken);
                        var fallbackResult = ParseSearchHtml(fallbackHtml, artist, 1);
                        if (fallbackResult.Artworks.Count > 0)
                        {
                            return fallbackResult;
                        }
                    }
                }
                catch { }
            }

            return result;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new HttpRequestException($"Meisterdrucke: errore durante la ricerca: {ex.Message}", ex);
        }
    }

    internal static MuseumSourcePage ParseSearchHtml(string html, string artistName, int currentPage)
    {
        if (string.IsNullOrWhiteSpace(html))
            return new MuseumSourcePage([], false);

        var artworks = new List<Artwork>();
        var seenIds = new HashSet<int>();
        var matches = CardRegex.Matches(html);

        foreach (Match match in matches)
        {
            var rawFname = match.Groups["fname"].Value.Trim();
            var alt = WebUtility.HtmlDecode(match.Groups["alt"].Value).Trim();

            var idMatch = IdRegex.Match(rawFname);
            var id = 0;
            if (idMatch.Success && int.TryParse(idMatch.Groups["id"].Value, out var parsedId))
            {
                id = parsedId;
            }

            if (id <= 0)
            {
                id = Math.Abs(rawFname.GetHashCode(StringComparison.Ordinal));
            }

            if (!seenIds.Add(id)) continue;

            // Pulizia del titolo dall'attributo alt: "Titolo Opera da Nome Artista"
            var title = alt;
            var daIndex = title.LastIndexOf(" da ", StringComparison.OrdinalIgnoreCase);
            if (daIndex > 0)
            {
                title = title[..daIndex].Trim();
            }

            if (string.IsNullOrWhiteSpace(title))
            {
                title = rawFname.Replace('_', ' ');
                if (idMatch.Success) title = title.Replace(idMatch.Value, "").Trim();
            }

            // Percent-encoding dei singoli segmenti dell'URL immagine per gestire spazi e caratteri speciali
            var escapedFname = Uri.EscapeDataString(rawFname);
            var originalUrl = $"{BaseUrl}/kunstwerke/1260px/{escapedFname}.jpg";
            var previewUrl = $"{BaseUrl}/kunstwerke/400w/{escapedFname}.jpg";
            var sourceHref = match.Groups["href"].Value.Trim();
            var sourceUrl = !string.IsNullOrWhiteSpace(sourceHref)
                ? $"{BaseUrl}{sourceHref}"
                : $"{BaseUrl}/stampe-d-arte/opera/{id}.html";

            artworks.Add(new Artwork(
                Id: id,
                Title: title,
                Artist: string.IsNullOrWhiteSpace(artistName) ? "Artista sconosciuto" : artistName,
                OriginalUrl: originalUrl,
                PreviewUrl: previewUrl,
                SourceUrl: sourceUrl,
                Width: 1260,
                Height: 960,
                Bytes: 320_000,
                Mime: "image/jpeg",
                License: "Riproduzione d'arte · Meisterdrucke",
                Confidence: 85,
                AttributionEvidence: $"Meisterdrucke ID {id}",
                DiscoverySources: "Meisterdrucke",
                Provider: Provider,
                OriginalStatus: "Anteprima HD 1260px",
                Access: ArtworkAccess.Downloadable,
                RightsNote: "Meisterdrucke HD Preview (1260px) · Consultazione e studio",
                Kind: "Opera"
            ));
        }

        var hasMore = false;
        var nextMatches = NextPageRegex.Matches(html);
        foreach (Match nm in nextMatches)
        {
            if (int.TryParse(nm.Groups["nextPage"].Value, out var nextPage) && nextPage > currentPage)
            {
                hasMore = true;
                break;
            }
        }

        return new MuseumSourcePage(artworks, hasMore);
    }
}
