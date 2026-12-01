using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace AtelierIndexDesktop;

// Discovery uses creator/credit fields, never a name found only in a title or subject.
internal static class ExpandedCatalogClient
{
    private const int PageSize = 20;
    internal const string BerlinName = "Staatliche Museen zu Berlin";
    private const string BerlinSite = "https://search.smb.museum";
    private const int BerlinPageSize = 24;
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(50) };
    private static readonly RequestPacer GallicaPacer = new(TimeSpan.FromMilliseconds(700));
    private static readonly RequestPacer ChicagoPacer = new(TimeSpan.FromMilliseconds(500));
    private static readonly RequestPacer LocPacer = new(TimeSpan.FromSeconds(1));
    private static readonly RequestPacer BerlinPacer = new(TimeSpan.FromMilliseconds(350));
    internal static readonly RequestPacer GcdPacer = new(TimeSpan.FromSeconds(1.2));

    internal static async Task<JsonElement> GetJsonAsync(string url, RequestPacer pacer, CancellationToken ct)
    {
        using var response = await GetAsync(url, pacer, "application/json", ct);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return document.RootElement.Clone();
    }

    private static async Task<HttpResponseMessage> GetAsync(string url, RequestPacer pacer, string accept, CancellationToken ct)
    {
        await pacer.WaitAsync(ct);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd("ArtUro/2.6.0");
        request.Headers.Accept.ParseAdd(accept);
        HttpResponseMessage response;
        try { response = await Http.SendAsync(request, ct); }
        catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
        {
            throw new HttpRequestException("La fonte non ha risposto entro il tempo previsto.", exception);
        }
        if (response.IsSuccessStatusCode) return response;
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            pacer.Postpone(response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1));
        var status = response.StatusCode;
        response.Dispose();
        // In particular, do not retry or bypass access-denied and throttling responses.
        throw new HttpRequestException($"HTTP {(int)status}: fonte temporaneamente non disponibile", null, status);
    }

    internal static string Text(JsonElement item, string property) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(property, out var value) &&
        value.ValueKind is JsonValueKind.String or JsonValueKind.Number ? value.ToString() : string.Empty;

    internal static int Number(JsonElement item, string property) =>
        int.TryParse(Text(item, property), out var number) ? number : 0;

    internal static IEnumerable<JsonElement> Array(JsonElement item, string property) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(property, out var values) && values.ValueKind == JsonValueKind.Array
            ? values.EnumerateArray() : [];

    internal static string Normalize(string text)
    {
        var builder = new StringBuilder();
        foreach (var character in WebUtility.HtmlDecode(text).Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        return Regex.Replace(builder.ToString(), @"\s+", " ").Trim();
    }

    internal static bool MatchesCreator(ArtistIdentity identity, string query, string creator)
    {
        var normalized = " " + Normalize(creator) + " ";
        var fullNames = new[] { identity.Label, query }.Where(value => !string.IsNullOrWhiteSpace(value)).ToArray();
        var surnames = fullNames.Select(Normalize).Where(value => value.Contains(' ')).Select(value => value.Split(' ')[^1]).ToHashSet();
        foreach (var name in fullNames.Concat(identity.Aliases).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var target = Normalize(name);
            if (target.Length < 3 || surnames.Contains(target)) continue;
            if (normalized.Contains(" " + target + " ", StringComparison.Ordinal)) return true;
            // Authority files commonly use "Surname, Given names (dates). Role".
            var comma = creator.IndexOf(',');
            if (comma > 0)
            {
                var reversed = Normalize(creator[(comma + 1)..]);
                var firstSpace = target.LastIndexOf(' ');
                if (firstSpace > 0 && Normalize(creator[..comma]) == target[(firstSpace + 1)..] &&
                    (" " + reversed + " ").StartsWith(" " + target[..firstSpace] + " ", StringComparison.Ordinal)) return true;
            }
        }
        return false;
    }

    internal static string QueryName(ArtistIdentity identity, string query) =>
        string.IsNullOrWhiteSpace(query) ? identity.Label : query.Trim();

    internal static int StableId(string value) => BitConverter.ToInt32(SHA256.HashData(Encoding.UTF8.GetBytes(value)), 0) & int.MaxValue;

    internal static Artwork CatalogCard(string provider, string title, string creator, string source, string kind,
        string evidence, string rights, string license = "Diritti immagine da verificare", string licenseUrl = "",
        string preview = "", ArtworkAccess access = ArtworkAccess.MetadataOnly) =>
        new(StableId(provider + source), title, creator, "", preview, source, 0, 0, 0, "", license, 94,
            evidence, provider + " · metadati strutturati", "", "Museo · " + provider,
            "Nessun originale distribuito da ArtUro", licenseUrl, "", access, rights, kind);

    public static async Task<MuseumSourcePage> SearchOpenverseAsync(ArtistIdentity identity, string query, int page, CancellationToken ct, string workTitle = "")
    {
        var results = new List<Artwork>();
        var responded = false;
        var hasMore = false;
        HttpRequestException? failure = null;
        foreach (var url in OpenverseQueries(identity, query, page, workTitle))
        {
            try
            {
                var result = ParseOpenverse(await GetJsonAsync(url, OpenverseClient.ApiPacer, ct), identity, query, page, workTitle);
                responded = true;
                results.AddRange(result.Artworks);
                hasMore |= result.HasMore;
            }
            catch (HttpRequestException exception)
            {
                failure = exception;
                if (exception.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or
                    HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) break;
            }
        }
        if (!responded && failure is not null) throw failure;

        var resolved = new List<Artwork>();
        foreach (var artwork in results.DistinctBy(item => item.Id))
        {
            ct.ThrowIfCancellationRequested();
            if (!artwork.CanDownload || (artwork.Width > 0 && artwork.Height > 0)) { resolved.Add(artwork); continue; }
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(12));
                var probe = await ImageProbeClient.ProbeAsync(artwork.OriginalUrl, null, timeout.Token);
                resolved.Add(artwork with { Width = probe.Width, Height = probe.Height, Bytes = probe.Bytes, Mime = probe.Mime });
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { resolved.Add(artwork); }
        }
        return new(resolved, hasMore, Cacheable: failure is null);
    }

    internal static IEnumerable<string> OpenverseQueries(ArtistIdentity identity, string query, int page, string workTitle)
    {
        var common = $"&excluded_source=flickr,wikimedia&license=by,by-sa,cc0,pdm&mature=false&page_size={PageSize}&page={page}";
        const string endpoint = "https://api.openverse.org/v1/images/?";
        var artist = QueryName(identity, query);
        var title = workTitle.Trim();
        if (string.IsNullOrWhiteSpace(artist))
        {
            if (title.Length > 0) yield return endpoint + "q=" + Uri.EscapeDataString(title) + common;
            yield break;
        }

        var titleField = title.Length == 0 ? "" : "&title=" + Uri.EscapeDataString(title);
        yield return endpoint + "creator=" + Uri.EscapeDataString(artist) + titleField + common;

        var quotedTitle = title.Length == 0 ? "" : "\"" + title.Replace("\"", "", StringComparison.Ordinal) + "\" ";
        yield return endpoint + "q=" + Uri.EscapeDataString(quotedTitle + artist) + common;
    }

    internal static MuseumSourcePage ParseOpenverse(JsonElement root, ArtistIdentity identity, string query, int page, string workTitle = "")
    {
        var results = new List<Artwork>();
        var isTitleOnly = string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(identity.Label) && !string.IsNullOrWhiteSpace(workTitle);
        foreach (var item in Array(root, "results"))
        {
            var source = Text(item, "source");
            var provider = Text(item, "provider");
            if (IsExcludedOpenverseProvider(source) || IsExcludedOpenverseProvider(provider)) continue;
            var id = Text(item, "id");
            var creator = Text(item, "creator");
            var title = Text(item, "title");
            var original = Text(item, "url");
            var landing = Text(item, "foreign_landing_url");
            var licenseUrl = Text(item, "license_url");
            var license = OpenverseClient.OpenImageLicense(licenseUrl);
            if (id.Length == 0 || license is null || !ArtworkRights.IsWebUrl(original) || !ArtworkRights.IsWebUrl(landing) ||
                !HybridCommonsClient.MatchesWorkTitle(workTitle, title) || (!isTitleOnly && !MatchesCreator(identity, query, creator)))
                continue;

            var filetype = Text(item, "filetype").ToLowerInvariant();
            var mime = filetype.StartsWith("image/", StringComparison.Ordinal) ? filetype : "image/" + filetype;
            var extension = Path.GetExtension(new Uri(original).AbsolutePath).ToLowerInvariant();
            var downloadable = (mime is "image/" or "image/jpg" or "image/jpeg" or "image/png" or "image/tif" or "image/tiff" or "image/webp" or "image/gif") &&
                extension is not (".svg" or ".svgz" or ".bmp" or ".avif" or ".heic" or ".heif");
            var thumbnail = Text(item, "thumbnail");
            var preview = ArtworkRights.IsWebUrl(thumbnail) ? thumbnail : downloadable ? original : "";
            results.Add(new Artwork(StableId("openverse:" + id), title, string.IsNullOrWhiteSpace(creator) ? "Openverse" : creator,
                downloadable ? original : "", preview, landing, Number(item, "width"), Number(item, "height"),
                long.TryParse(Text(item, "filesize"), out var bytes) ? bytes : 0, mime, license, 94,
                isTitleOnly ? "Titolo dell'opera nei metadati Openverse" : "Nome dell'autore nel campo creator", "Openverse · " + source, "",
                "Museo · Openverse / " + source, "File indicizzato da Openverse; non necessariamente il master", licenseUrl,
                Access: downloadable ? ArtworkAccess.Downloadable : ArtworkAccess.ViewOnly,
                RightsNote: "Licenza dichiarata dal fornitore: verificare attribuzione e condizioni nella scheda originale."));
        }
        return new(results, page < Number(root, "page_count"));
    }

    private static bool IsExcludedOpenverseProvider(string provider) =>
        provider.ToLowerInvariant() is "flickr" or "wikimedia" or "invaluable" or "meisterdrucke";

    public static async Task<MuseumSourcePage> SearchBerlinAsync(
        ArtistIdentity identity, string query, int page, CancellationToken ct, string workTitle = "")
    {
        var title = BerlinTitle(workTitle);
        var names = new[] { QueryName(identity, query), identity.Label }.Concat(identity.Aliases)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .DistinctBy(Normalize).Take(2).DefaultIfEmpty(string.Empty);
        if (title.Length == 0 && string.IsNullOrWhiteSpace(QueryName(identity, query))) return new([], false);

        var works = new List<Artwork>();
        var hasMore = false;
        Exception? failure = null;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            string[] ids = [];
            foreach (var name in names)
            {
                var url = $"{BerlinSite}/api/objects/search-expert?has_images=true&page={page}&limit={BerlinPageSize}&sort=score%20desc";
                if (name.Length > 0) url += "&involved=" + Uri.EscapeDataString(name);
                if (title.Length > 0) url += "&title=" + Uri.EscapeDataString(title);
                var search = await GetJsonAsync(url, BerlinPacer, deadline.Token);
                if (search.ValueKind != JsonValueKind.Object || !search.TryGetProperty("artworks", out var hits) ||
                    hits.ValueKind != JsonValueKind.Array)
                    throw new InvalidDataException("Berlino: elenco delle opere non disponibile.");
                ids = hits.EnumerateArray().Select(hit => Text(hit, "id")).Where(IsBerlinId)
                    .Distinct(StringComparer.Ordinal).Take(BerlinPageSize).ToArray();
                hasMore = Number(search, "total") > (long)page * BerlinPageSize;
                if (ids.Length > 0 || hasMore) break;
            }

            foreach (var id in ids)
            {
                try
                {
                    var detail = await GetJsonAsync($"{BerlinSite}/api/objects/detail/{id}", BerlinPacer, deadline.Token);
                    if (Text(detail, "id") != id) throw new InvalidDataException("Berlino: identificativo della scheda incoerente.");
                    if (ParseBerlinArtwork(detail, identity, query, title) is { } work) works.Add(work);
                }
                catch (HttpRequestException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
                {
                    failure ??= exception;
                }
            }
        }
        catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
        {
            failure = new HttpRequestException("Berlino: tempo di ricerca esaurito.", exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or InvalidDataException or JsonException)
        {
            failure = exception;
        }
        ct.ThrowIfCancellationRequested();
        if (failure is not null && works.Count == 0)
            throw new HttpRequestException(failure.Message, failure, (failure as HttpRequestException)?.StatusCode);

        if (!deadline.IsCancellationRequested && works.Count > 0)
        {
            using var probeDeadline = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
            probeDeadline.CancelAfter(TimeSpan.FromSeconds(5));
            works = (await Task.WhenAll(works.Select(work => ProbeBerlinArtworkAsync(work, ct, probeDeadline.Token)))).ToList();
        }
        return new(works, hasMore, Cacheable: failure is null);
    }

    private static async Task<Artwork> ProbeBerlinArtworkAsync(Artwork work, CancellationToken searchToken, CancellationToken probeToken)
    {
        if (work.Width > 0 && work.Height > 0) return work;
        try
        {
            var probe = await ImageProbeClient.ProbeAsync(work.OriginalUrl, work.SourceUrl, probeToken);
            return probe.Width > 0 && probe.Height > 0 ? work with
                { Width = probe.Width, Height = probe.Height, Bytes = probe.Bytes } : work;
        }
        catch (OperationCanceledException) when (!searchToken.IsCancellationRequested)
        {
            return work;
        }
    }

    internal static Artwork? ParseBerlinArtwork(JsonElement detail, ArtistIdentity identity, string query, string workTitle)
    {
        var id = Text(detail, "id");
        var title = WebUtility.HtmlDecode(Text(detail, "title")).Trim();
        var otherTitles = Array(detail, "additionalTitles").Select(item => Text(item, "nameLine")).Prepend(title).ToArray();
        if (!IsBerlinId(id) || title.Length == 0 || !HybridCommonsClient.MatchesWorkTitle(BerlinTitle(workTitle), otherTitles)) return null;

        var creators = Array(detail, "actors").Where(actor => Normalize(Text(actor, "role")) is
            "kunstler in" or "kunstler" or "kunstlerin" or "maler in" or "maler" or "malerin" or
            "zeichner in" or "zeichner" or "zeichnerin" or "stecher in" or "stecher" or "stecherin" or
            "grafiker in" or "grafiker" or "grafikerin" or "bildhauer in" or "bildhauer" or "bildhauerin" or
            "fotograf in" or "fotograf" or "fotografin" or "entwurf");
        var titleOnly = string.IsNullOrWhiteSpace(QueryName(identity, query));
        var artistNames = new[] { identity.Label, query }.Concat(identity.Aliases)
            .Select(name => Normalize(HybridCommonsClient.InvertCommaName(name)))
            .Where(name => name.Length > 0).ToHashSet(StringComparer.Ordinal);
        var creator = creators.FirstOrDefault(actor => titleOnly ||
            MatchesBerlinCreator(Text(actor, "searchLabel"), artistNames) ||
            MatchesBerlinCreator(Text(actor, "nameLine"), artistNames));
        var artist = Text(creator, "searchLabel");
        if (artist.Length == 0) artist = Text(creator, "nameLine");
        if (!titleOnly && artist.Length == 0) return null;

        foreach (var asset in Array(detail, "images"))
        {
            var license = Text(asset, "license").Trim();
            var licenseUrl = BerlinLicenseUrl(license);
            if (licenseUrl is null) continue;
            var master = BerlinMedia(Text(asset, "master_path"), "/images/originals/");
            var large = BerlinMedia(Text(asset, "xl_path"), "/images/thumbs/");
            var download = master ?? large;
            if (download is null) continue;
            var preview = BerlinMedia(Text(asset, "m_path"), "/images/thumbs/") ?? download;
            var credit = string.Join(" / ", new[] { BerlinName, Text(detail, "org_unit"), Text(asset, "photographer") }
                .Where(value => !string.IsNullOrWhiteSpace(value)));
            var mime = Path.GetExtension(new Uri(download).AbsolutePath).ToLowerInvariant() switch
            {
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".gif" => "image/gif",
                _ => "image/jpeg"
            };
            return new Artwork(StableId("berlin:" + id), title, artist.Length == 0 ? "Autore non indicato" : artist,
                download, preview, $"{BerlinSite}/en/object/{id}",
                Number(asset, master is null ? "xl_path_width" : "master_path_width"),
                Number(asset, master is null ? "xl_path_height" : "master_path_height"), 0, mime, license,
                titleOnly ? 88 : 97,
                titleOnly ? "Titolo nel catalogo di Berlino" : "Autore nel ruolo di creatore dell’opera",
                $"Sammlungen Online · {id}", "", "Museo · " + BerlinName,
                master is null ? "Riproduzione grande del museo" : "Originale esposto dalla fonte",
                licenseUrl, RightsNote: $"Foto: {credit}");
        }
        return null;
    }

    private static bool MatchesBerlinCreator(string credit, IReadOnlySet<string> names)
    {
        var fullCredit = Normalize(credit);
        if (Regex.IsMatch(fullCredit, @"\b(schule|werkstatt|umkreis|nachfolger|zugeschrieben|kopie|school of|workshop of|after|attributed to)\b"))
            return false;
        var name = credit.Split('(', 2)[0].Trim();
        var primary = Normalize(HybridCommonsClient.InvertCommaName(name));
        if (names.Contains(primary)) return true;

        // Il museo può includere patronimici o nomi intermedi assenti nella ricerca.
        // Un nome singolo deve corrispondere per intero per evitare omonimi e seguaci.
        foreach (var target in names)
        {
            var firstSpace = target.IndexOf(' ');
            if (firstSpace > 0 && primary.StartsWith(target[..(firstSpace + 1)], StringComparison.Ordinal) &&
                primary.EndsWith(target[firstSpace..], StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static string BerlinTitle(string title) => Normalize(title) switch
    {
        "ruggero e angelica" or "ruggiero e angelica" or "ruggero e angelica o perseo e andromeda" => "Roger et Angélique",
        "perseo e andromeda" => "Persée et Andromède",
        _ => title.Trim()
    };

    private static bool IsBerlinId(string value) =>
        value.StartsWith("obj-", StringComparison.Ordinal) && value.Length is > 4 and <= 19 &&
        value.AsSpan(4).IndexOfAnyExceptInRange('0', '9') < 0;

    private static string? BerlinLicenseUrl(string label)
    {
        if (label is "CC0" or "CC0 1.0") return "https://creativecommons.org/publicdomain/zero/1.0/";
        if (label == "Public Domain Mark 1.0") return "https://creativecommons.org/publicdomain/mark/1.0/";
        var fields = label.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields is not ["CC", "BY" or "BY-SA", var version]) return null;
        var url = $"https://creativecommons.org/licenses/{fields[1].ToLowerInvariant()}/{Uri.EscapeDataString(version)}/";
        return ArtworkRights.OpenImageLicense(url) is not null ? url : null;
    }

    private static string? BerlinMedia(string path, string prefix)
    {
        if (!path.StartsWith(prefix, StringComparison.Ordinal) ||
            !Uri.TryCreate($"{BerlinSite}/media{path}", UriKind.Absolute, out var url) ||
            !url.AbsolutePath.StartsWith("/media" + prefix, StringComparison.Ordinal) ||
            url.Query.Length > 0 || url.Fragment.Length > 0)
            return null;
        return Path.GetExtension(url.AbsolutePath).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".webp" or ".gif"
            ? url.AbsoluteUri : null;
    }

    public static async Task<MuseumSourcePage> SearchGallicaAsync(ArtistIdentity identity, string query, int page, CancellationToken ct, string workTitle = "")
    {
        var isTitleOnly = string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(identity.Label) && !string.IsNullOrWhiteSpace(workTitle);
        var cql = isTitleOnly
            ? "dc.title all \"" + workTitle.Trim().Replace("\\", " ").Replace("\"", " ") + "\""
            : "dc.creator all \"" + QueryName(identity, query).Replace("\\", " ").Replace("\"", " ") + "\"";
        var url = "https://gallica.bnf.fr/SRU?version=1.2&operation=searchRetrieve&query=" + Uri.EscapeDataString(cql) +
            $"&maximumRecords={PageSize}&startRecord={(page - 1) * PageSize + 1}";
        using var response = await GetAsync(url, GallicaPacer, "application/xml", ct);
        return ParseGallica(await response.Content.ReadAsStringAsync(ct), identity, query, page, workTitle);
    }

    internal static MuseumSourcePage ParseGallica(string xml, ArtistIdentity identity, string query, int page, string workTitle = "")
    {
        using var input = new StringReader(xml);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
            { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 16_000_000 });
        var document = XDocument.Load(reader);
        XNamespace srw = "http://www.loc.gov/zing/srw/";
        XNamespace dc = "http://purl.org/dc/elements/1.1/";
        if (document.Descendants().Any(node => node.Name.LocalName == "diagnostic"))
            throw new InvalidDataException("Gallica: query rifiutata dall'API SRU");
        var results = new List<Artwork>();
        var isTitleOnly = string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(identity.Label) && !string.IsNullOrWhiteSpace(workTitle);
        foreach (var record in document.Descendants(srw + "record"))
        {
            var creators = record.Descendants(dc + "creator").Select(node => node.Value).ToArray();
            var title = record.Descendants(dc + "title").FirstOrDefault()?.Value ?? "Documento Gallica";
            if (isTitleOnly)
            {
                var normTitle = Normalize(title);
                var normWork = Normalize(workTitle);
                if (normWork.Length >= 2 && !normTitle.Contains(normWork, StringComparison.Ordinal)) continue;
            }
            else if (!creators.Any(creator => MatchesCreator(identity, query, creator))) continue;
            var source = record.Descendants(dc + "identifier").Select(node => node.Value)
                .FirstOrDefault(value => IsHost(value, "gallica.bnf.fr") && new Uri(value).AbsolutePath.StartsWith("/ark:/", StringComparison.Ordinal));
            if (source is null) continue;
            var rights = string.Join(" · ", record.Descendants(dc + "rights").Select(node => node.Value).Distinct());
            var kind = record.Descendants(dc + "type").Any(node => node.Value == "image fixe") ? "Estampe / illustrazione" : "Documento multipagina";
            results.Add(CatalogCard("Gallica / BnF", title, string.Join("; ", creators), source, kind,
                isTitleOnly ? "Titolo dell'opera trovato su Gallica" : "Auteur/illustrateur nel campo dc:creator. Una scheda per documento, non per pagina.",
                "Consultazione su Gallica; riuso commerciale e fondi partner soggetti alle condizioni della fonte.",
                string.IsNullOrWhiteSpace(rights) ? "Consultare le condizioni Gallica" : rights,
                "https://gallica.bnf.fr/edit/und/conditions-dutilisation-des-contenus-de-gallica", access: ArtworkAccess.ViewOnly));
        }
        var total = int.TryParse(document.Descendants(srw + "numberOfRecords").FirstOrDefault()?.Value, out var count) ? count : 0;
        return new(results.DistinctBy(item => item.SourceUrl).ToList(), page * PageSize < total);
    }

    public static async Task<MuseumSourcePage> SearchChicagoCatalogAsync(ArtistIdentity identity, string query, int page, CancellationToken ct, string workTitle = "")
    {
        var isTitleOnly = string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(identity.Label) && !string.IsNullOrWhiteSpace(workTitle);
        var term = isTitleOnly ? workTitle.Trim() : QueryName(identity, query);
        var url = "https://api.artic.edu/api/v1/artworks/search?q=" + Uri.EscapeDataString(term) +
            $"&query%5Bterm%5D%5Bis_public_domain%5D=false&limit={PageSize}&page={page}" +
            "&fields=id,title,artist_title,is_public_domain,copyright_notice,artwork_type_title,date_display";
        return ParseChicago(await GetJsonAsync(url, ChicagoPacer, ct), identity, query, page, workTitle);
    }

    internal static MuseumSourcePage ParseChicago(JsonElement root, ArtistIdentity identity, string query, int page, string workTitle = "")
    {
        var results = new List<Artwork>();
        var isTitleOnly = string.IsNullOrWhiteSpace(query) && string.IsNullOrWhiteSpace(identity.Label) && !string.IsNullOrWhiteSpace(workTitle);
        foreach (var item in Array(root, "data"))
        {
            if (item.TryGetProperty("is_public_domain", out var pd) && pd.ValueKind == JsonValueKind.True) continue;
            var creator = Text(item, "artist_title");
            var title = Text(item, "title");
            if (isTitleOnly)
            {
                var normTitle = Normalize(title);
                var normWork = Normalize(workTitle);
                if (normWork.Length >= 2 && !normTitle.Contains(normWork, StringComparison.Ordinal)) continue;
            }
            else if (!MatchesCreator(identity, query, creator) || Number(item, "id") <= 0) continue;
            var copyright = Text(item, "copyright_notice");
            results.Add(CatalogCard("Chicago · catalogo", Text(item, "title"), creator,
                $"https://www.artic.edu/artworks/{Number(item, "id")}", Text(item, "artwork_type_title"),
                "Art Institute of Chicago · " + (isTitleOnly ? "titolo opera" : "artist_title") + " · " + Text(item, "date_display"),
                string.IsNullOrWhiteSpace(copyright) ? "Immagine non dichiarata Public Domain: consultare il museo." : copyright,
                "Metadati CC0; immagine non open access", "https://api.artic.edu/docs/"));
        }
        var pages = root.TryGetProperty("pagination", out var pagination) ? Number(pagination, "total_pages") : 0;
        return new(results, page < pages);
    }

    public static async Task<MuseumSourcePage> SearchLocAsync(ArtistIdentity identity, string query, int page, CancellationToken ct)
    {
        var url = "https://www.loc.gov/search/?fo=json&at=pagination,results&c=20&sp=" + page +
            "&q=" + Uri.EscapeDataString(QueryName(identity, query));
        return ParseLoc(await GetJsonAsync(url, LocPacer, ct), identity, query, page);
    }

    internal static MuseumSourcePage ParseLoc(JsonElement root, ArtistIdentity identity, string query, int page)
    {
        var results = new List<Artwork>();
        foreach (var item in Array(root, "results"))
        {
            var creators = Array(item, "contributor").Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()!).ToArray();
            var source = Text(item, "id");
            if (!IsHost(source, "www.loc.gov") || !creators.Any(creator => MatchesCreator(identity, query, creator))) continue;
            results.Add(CatalogCard("Library of Congress", Text(item, "title"), string.Join("; ", creators), source,
                "Documento / immagine", "Nome nel campo contributor (il ruolo può variare): verificare la scheda LoC.",
                "Verificare Rights & Access del singolo documento prima di riutilizzare l'immagine.", access: ArtworkAccess.ViewOnly) with { Confidence = 86 });
        }
        var pages = root.TryGetProperty("pagination", out var pagination) ? Number(pagination, "total") : 0;
        return new(results, page < pages);
    }

    internal static bool IsHost(string url, string host) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase);
}
