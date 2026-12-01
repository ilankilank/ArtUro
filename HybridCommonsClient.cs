using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AtelierIndexDesktop;

internal static class HybridCommonsClient
{
    private const string CommonsApi = "https://commons.wikimedia.org/w/api.php";
    private const string WikidataApi = "https://www.wikidata.org/w/api.php";
    private const string WikidataPaintingsEndpoint = "https://query-next.wikidata.org/sparql";
    internal const int FirstBatchSize = 1_500;
    internal const int NextBatchSize = 300;
    private const int CompleteCandidateLimit = 20_000;
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly RequestPacer CommonsPacer = new(TimeSpan.FromMilliseconds(450));
    private static readonly RequestPacer WikidataPacer = new(TimeSpan.FromMilliseconds(150));
    private static readonly RequestPacer WikidataPaintingsPacer = new(TimeSpan.FromMilliseconds(500));
    private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
    private static readonly Regex FlickrPhotoId = new(@"flickr\.com/photos/[^/\s\""']+/(?<id>\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static string _contactEmail = string.Empty;

    private static readonly string[] WorkCategoryTerms =
    [
        "works by", "artworks by", "paintings by", "portraits by", "drawings by",
        "illustrations by", "watercolors by", "watercolours by", "prints by",
        "sketches by", "posters by", "stamps by", "designs by", "engravings by", "lithographs by",
        "pastels by", "etchings by", "woodcuts by", "monotypes by", "oil paintings by",
        "sculptures by", "photographs by",
        "google art project works by",
        "comics by", "cartoons by", "caricatures by", "comic strips by", "bandes dessinées par", "strips by", "manga by"
    ];

    private static readonly string[] ArtDescriptionTerms =
    [
        "painter", "painting", "artist", "illustrator", "watercolorist", "draughtsman",
        "incisore", "illustratore", "pittrice", "pittore", "artista", "peintre",
        "maler", "målare", "pintor", "pintora", "malarz", "художник",
        "fumettista", "fumetti", "fumetto", "cartoonist", "bande dessinée", "auteur de bande dessinée",
        "mangaka", "comic book artist", "comic", "comics", "dessinateur", "illustratore di fumetti", "graphic novelist"
    ];

    public static void SetContactEmail(string email)
    {
        var clean = email?.Trim() ?? string.Empty;
        Volatile.Write(ref _contactEmail, clean);
        var hasValidEmail = SettingsStore.IsValidContactEmail(clean);
        if (hasValidEmail)
        {
            CommonsPacer.SetInterval(TimeSpan.FromMilliseconds(220));
            WikidataPacer.SetInterval(TimeSpan.FromMilliseconds(100));
        }
        else
        {
            CommonsPacer.SetInterval(TimeSpan.FromMilliseconds(550));
            WikidataPacer.SetInterval(TimeSpan.FromMilliseconds(200));
        }
    }

    public static async Task<ArtworkResolution?> ResolveWorkEntityAsync(string workTitle, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(workTitle) || workTitle.Trim().Length < 2) return null;
        var clean = Collapse(workTitle);

        var candidatePhrases = new List<string> { clean };
        var parenMatch = Regex.Match(clean, @"^(.*?)\s*[\(\[]\s*(.*?)\s*[\)\]]\s*$");
        if (parenMatch.Success)
        {
            var outside = parenMatch.Groups[1].Value.Trim();
            var inside = parenMatch.Groups[2].Value.Trim();
            if (outside.Length >= 2 && !candidatePhrases.Contains(outside, StringComparer.OrdinalIgnoreCase))
                candidatePhrases.Add(outside);
            if (inside.Length >= 2 && !candidatePhrases.Contains(inside, StringComparer.OrdinalIgnoreCase))
                candidatePhrases.Add(inside);
        }
        if (clean.Contains('/'))
        {
            foreach (var part in clean.Split('/', StringSplitOptions.RemoveEmptyEntries))
            {
                var p = part.Trim();
                if (p.Length >= 2 && !candidatePhrases.Contains(p, StringComparer.OrdinalIgnoreCase))
                    candidatePhrases.Add(p);
            }
        }

        var queriesToTry = new List<(string Query, string Lang)>();
        foreach (var phrase in candidatePhrases)
        {
            queriesToTry.Add((phrase, "it"));
            queriesToTry.Add((phrase, "en"));
            queriesToTry.Add((phrase, "fr"));

            foreach (var variant in MultilingualArtTitle.GenerateMultilingualVariants(phrase))
            {
                queriesToTry.Add((variant, "en"));
                queriesToTry.Add((variant, "fr"));
            }
        }

        var candidateList = new List<(string Qid, string Label, string Description)>();
        var seenQids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (searchQuery, lang) in queriesToTry)
        {
            try
            {
                var searchRoot = await ApiAsync(WikidataApi, new Dictionary<string, string>
                {
                    ["action"] = "wbsearchentities",
                    ["search"] = searchQuery,
                    ["language"] = lang,
                    ["uselang"] = lang,
                    ["type"] = "item",
                    ["limit"] = "8"
                }, cancellationToken);

                if (searchRoot.TryGetProperty("search", out var searchArray) && searchArray.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in searchArray.EnumerateArray())
                    {
                        var qid = GetString(item, "id");
                        var label = GetString(item, "label");
                        var description = GetString(item, "description");
                        if (!string.IsNullOrWhiteSpace(qid) && !string.IsNullOrWhiteSpace(label) && seenQids.Add(qid))
                        {
                            candidateList.Add((qid, label, description));
                        }
                    }
                }
            }
            catch
            {
                // Ignora errori di rete transitori sul singolo tentativo di lingua
            }

            if (candidateList.Count >= 5) break;
        }

        if (candidateList.Count == 0) return null;

        JsonElement entitiesRoot;
        try
        {
            entitiesRoot = await ApiAsync(WikidataApi, new Dictionary<string, string>
            {
                ["action"] = "wbgetentities",
                ["ids"] = string.Join('|', candidateList.Select(c => c.Qid)),
                ["props"] = "claims|labels|descriptions|aliases",
                ["languages"] = "it|en|fr|es|de"
            }, cancellationToken);
        }
        catch
        {
            return null;
        }

        if (!entitiesRoot.TryGetProperty("entities", out var entitiesMap) || entitiesMap.ValueKind != JsonValueKind.Object)
            return null;

        foreach (var (qid, label, desc) in candidateList)
        {
            if (!entitiesMap.TryGetProperty(qid, out var entityElement) || entityElement.ValueKind != JsonValueKind.Object)
                continue;

            if (!entityElement.TryGetProperty("claims", out var claims) || claims.ValueKind != JsonValueKind.Object)
                continue;

            JsonElement creatorClaim = default;
            var foundClaim = claims.TryGetProperty("P170", out creatorClaim) ||
                             claims.TryGetProperty("P50", out creatorClaim) ||
                             claims.TryGetProperty("P86", out creatorClaim);

            if (!foundClaim || creatorClaim.ValueKind != JsonValueKind.Array || creatorClaim.GetArrayLength() == 0)
                continue;

            var firstClaim = creatorClaim[0];
            if (!firstClaim.TryGetProperty("mainsnak", out var mainsnak) ||
                !mainsnak.TryGetProperty("datavalue", out var datavalue) ||
                !datavalue.TryGetProperty("value", out var valObj))
                continue;

            string creatorQid = string.Empty;
            if (valObj.ValueKind == JsonValueKind.Object && valObj.TryGetProperty("id", out var idElem))
            {
                creatorQid = idElem.GetString() ?? string.Empty;
            }

            if (string.IsNullOrWhiteSpace(creatorQid)) continue;

            var creatorName = string.Empty;
            var creatorDesc = string.Empty;
            var creatorAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (entitiesMap.TryGetProperty(creatorQid, out var existingCreator))
            {
                creatorName = GetLabel(existingCreator);
                creatorDesc = GetDescription(existingCreator);
                ExtractAliasesInto(existingCreator, creatorAliases);
            }
            else
            {
                try
                {
                    var creatorRoot = await ApiAsync(WikidataApi, new Dictionary<string, string>
                    {
                        ["action"] = "wbgetentities",
                        ["ids"] = creatorQid,
                        ["props"] = "labels|descriptions|aliases",
                        ["languages"] = "it|en|fr|de|es"
                    }, cancellationToken);

                    if (creatorRoot.TryGetProperty("entities", out var cMap) &&
                        cMap.TryGetProperty(creatorQid, out var cElem))
                    {
                        creatorName = GetLabel(cElem);
                        creatorDesc = GetDescription(cElem);
                        ExtractAliasesInto(cElem, creatorAliases);
                    }
                }
                catch { }
            }

            if (string.IsNullOrWhiteSpace(creatorName))
            {
                var match = Regex.Match(desc, @"(?:dipinto|opera|quadro|scultura|mural)\s+(?:del\s+\d+\s+)?di\s+([^,;()]+)", RegexOptions.IgnoreCase);
                if (match.Success)
                {
                    creatorName = match.Groups[1].Value.Trim();
                }
            }

            if (!string.IsNullOrWhiteSpace(creatorName))
            {
                var workAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrWhiteSpace(label)) workAliases.Add(label);
                if (entityElement.TryGetProperty("labels", out var itemLabels) && itemLabels.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in itemLabels.EnumerateObject())
                    {
                        if (prop.Value.TryGetProperty("value", out var v) && v.GetString() is { } str && !string.IsNullOrWhiteSpace(str))
                            workAliases.Add(str.Trim());
                    }
                }
                ExtractAliasesInto(entityElement, workAliases);

                var creatorIdentity = new ArtistIdentity(creatorQid, creatorName, creatorDesc, creatorAliases.ToList());
                return new ArtworkResolution(label, qid, creatorIdentity, desc, workAliases.ToList());
            }
        }

        return null;
    }

    private static void ExtractAliasesInto(JsonElement element, HashSet<string> set)
    {
        if (element.TryGetProperty("aliases", out var itemAliases) && itemAliases.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in itemAliases.EnumerateObject())
            {
                if (prop.Value.ValueKind == JsonValueKind.Array)
                {
                    foreach (var alias in prop.Value.EnumerateArray())
                    {
                        if (alias.TryGetProperty("value", out var v) && v.GetString() is { } str && !string.IsNullOrWhiteSpace(str))
                            set.Add(str.Trim());
                    }
                }
            }
        }
    }

    private static string GetLabel(JsonElement element)
    {
        if (element.TryGetProperty("labels", out var labels) && labels.ValueKind == JsonValueKind.Object)
        {
            if (labels.TryGetProperty("it", out var it) && it.TryGetProperty("value", out var itVal) && itVal.GetString() is { Length: > 0 } its)
                return its;
            if (labels.TryGetProperty("en", out var en) && en.TryGetProperty("value", out var enVal) && enVal.GetString() is { Length: > 0 } ens)
                return ens;
            if (labels.TryGetProperty("fr", out var fr) && fr.TryGetProperty("value", out var frVal) && frVal.GetString() is { Length: > 0 } frs)
                return frs;
            if (labels.TryGetProperty("de", out var de) && de.TryGetProperty("value", out var deVal) && deVal.GetString() is { Length: > 0 } des)
                return des;
            foreach (var prop in labels.EnumerateObject())
            {
                if (prop.Value.TryGetProperty("value", out var v) && v.GetString() is { Length: > 0 } fallback)
                    return fallback;
            }
        }
        return string.Empty;
    }

    private static string GetDescription(JsonElement element)
    {
        if (element.TryGetProperty("descriptions", out var descs) && descs.ValueKind == JsonValueKind.Object)
        {
            if (descs.TryGetProperty("it", out var it) && it.TryGetProperty("value", out var itVal) && itVal.GetString() is { Length: > 0 } its)
                return its;
            if (descs.TryGetProperty("en", out var en) && en.TryGetProperty("value", out var enVal) && enVal.GetString() is { Length: > 0 } ens)
                return ens;
            if (descs.TryGetProperty("fr", out var fr) && fr.TryGetProperty("value", out var frVal) && frVal.GetString() is { Length: > 0 } frs)
                return frs;
            if (descs.TryGetProperty("de", out var de) && de.TryGetProperty("value", out var deVal) && deVal.GetString() is { Length: > 0 } des)
                return des;
            foreach (var prop in descs.EnumerateObject())
            {
                if (prop.Value.TryGetProperty("value", out var v) && v.GetString() is { Length: > 0 } fallback)
                    return fallback;
            }
        }
        return string.Empty;
    }

    public static async Task<List<ArtistIdentity>> ResolveArtistsAsync(string query, CancellationToken cancellationToken)
    {
        var clean = Collapse(query);
        var searchTarget = InvertCommaName(clean);
        var root = await ApiAsync(WikidataApi, new Dictionary<string, string>
        {
            ["action"] = "wbsearchentities",
            ["search"] = searchTarget,
            ["language"] = "it",
            ["uselang"] = "it",
            ["type"] = "item",
            ["limit"] = "10"
        }, cancellationToken);

        var candidates = new List<(ArtistIdentity Identity, int Score, int Position)>();
        if (!root.TryGetProperty("search", out var search) || search.ValueKind != JsonValueKind.Array)
            return [];

        var position = 0;
        foreach (var item in search.EnumerateArray())
        {
            var qid = GetString(item, "id");
            var label = GetString(item, "label");
            var description = GetString(item, "description");
            if (string.IsNullOrWhiteSpace(qid) || string.IsNullOrWhiteSpace(label)) continue;

            var aliases = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
            if (item.TryGetProperty("aliases", out var aliasesElement) && aliasesElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var alias in aliasesElement.EnumerateArray())
                {
                    var value = alias.GetString();
                    if (!string.IsNullOrWhiteSpace(value)) aliases.Add(value);
                }
            }
            if (item.TryGetProperty("match", out var match) && match.ValueKind == JsonValueKind.Object)
            {
                var matchedText = GetString(match, "text");
                if (!string.IsNullOrWhiteSpace(matchedText) && !string.Equals(matchedText, label, StringComparison.CurrentCultureIgnoreCase))
                    aliases.Add(matchedText);
            }

            var normalizedQuery = Normalize(clean);
            var normalizedTarget = Normalize(searchTarget);
            var normalizedLabel = Normalize(label);
            var normalizedAliases = aliases.Select(Normalize).ToList();
            var score = 500 - position * 8;
            if (normalizedLabel == normalizedQuery || normalizedLabel == normalizedTarget) score += 1_000;
            else if (normalizedAliases.Contains(normalizedQuery) || normalizedAliases.Contains(normalizedTarget)) score += 900;
            else if (MatchesLikeFirstLast(normalizedLabel, normalizedQuery) || MatchesLikeFirstLast(normalizedLabel, normalizedTarget)) score += 800;
            else if (normalizedAliases.Any(alias => MatchesLikeFirstLast(alias, normalizedQuery) || MatchesLikeFirstLast(alias, normalizedTarget))) score += 750;
            else if (normalizedLabel.Contains(normalizedQuery, StringComparison.Ordinal) || normalizedQuery.Contains(normalizedLabel, StringComparison.Ordinal)) score += 300;
            if (IsArtDescription(description)) score += 450;

            candidates.Add((new ArtistIdentity(qid, label, description, aliases.Take(20).ToList()), score, position));
            position++;
        }

        var ordered = candidates
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Position)
            .Select(item => item.Identity)
            .ToList();

        if (clean.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 1)
        {
            var expanded = await ResolveSurnameThroughCategoriesAsync(clean, cancellationToken);
            if (expanded.Count > 0)
            {
                ordered = expanded
                    .Concat(ordered)
                    .GroupBy(identity => identity.Qid, StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.First())
                    .ToList();
            }
        }

        if (ordered.Count == 0)
        {
            var words = searchTarget.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 3)
            {
                var firstLast = $"{words[0]} {words[^1]}";
                var firstLastResult = await ResolveArtistsAsync(firstLast, cancellationToken);
                if (firstLastResult.Count > 0) return firstLastResult;
            }

            var commons = await ApiAsync(CommonsApi, new Dictionary<string, string>
            {
                ["action"] = "query",
                ["list"] = "search",
                ["srnamespace"] = "14",
                ["srlimit"] = "10",
                ["srinfo"] = "suggestion",
                ["srsearch"] = searchTarget
            }, cancellationToken);
            if (commons.TryGetProperty("query", out var queryElement) &&
                queryElement.TryGetProperty("searchinfo", out var searchInfo))
            {
                var suggestion = GetString(searchInfo, "suggestion");
                if (!string.IsNullOrWhiteSpace(suggestion) && Normalize(suggestion) != Normalize(clean))
                    return await ResolveArtistsAsync(suggestion, cancellationToken);
            }
        }

        return ordered;
    }

    private static async Task<List<ArtistIdentity>> ResolveSurnameThroughCategoriesAsync(
        string surname,
        CancellationToken cancellationToken)
    {
        var root = await ApiAsync(CommonsApi, new Dictionary<string, string>
        {
            ["action"] = "query",
            ["list"] = "search",
            ["srnamespace"] = "14",
            ["srlimit"] = "50",
            ["srsearch"] = $"intitle:{surname} (\"works by\" OR \"paintings by\" OR \"artworks by\" OR \"illustrations by\")"
        }, cancellationToken);

        var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        if (root.TryGetProperty("query", out var query) && query.TryGetProperty("search", out var results))
        {
            var expression = new Regex(
                @"(?:works|artworks|paintings|portraits|drawings|illustrations|watercolors|watercolours|prints|sketches|posters|stamps)\s+by\s+(.+?)(?=\s+in\s+|\s+at\s+|\s*\(|$)",
                RegexOptions.IgnoreCase);
            foreach (var result in results.EnumerateArray())
            {
                var title = GetString(result, "title");
                var match = expression.Match(title);
                if (match.Success && ContainsWord(Normalize(match.Groups[1].Value), Normalize(surname)))
                    names.Add(Collapse(match.Groups[1].Value));
            }
        }

        var identities = new List<ArtistIdentity>();
        foreach (var name in names.Take(6))
        {
            var resolved = await ResolveArtistsAsync(name, cancellationToken);
            identities.AddRange(resolved.Where(identity => IsArtDescription(identity.Description)).Take(2));
        }
        return identities
            .GroupBy(identity => identity.Qid, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();
    }

    public static bool IsExactIdentityMatch(string query, ArtistIdentity identity)
    {
        var normalized = Normalize(query);
        if (Normalize(identity.Label) == normalized || identity.Aliases.Any(alias => Normalize(alias) == normalized))
            return true;

        if (MatchesLikeFirstLast(Normalize(identity.Label), normalized))
            return true;

        return identity.Aliases.Any(alias => MatchesLikeFirstLast(Normalize(alias), normalized));
    }

    public static async Task<HybridSearchOutcome> SearchAsync(
        ArtistIdentity identity,
        string originalQuery,
        bool extended,
        int minimumDimension,
        bool completeInventory,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken) =>
        await SearchAsync(identity, originalQuery, extended, minimumDimension, completeInventory, string.Empty, progress, cancellationToken);

    public static async Task<HybridSearchOutcome> SearchAsync(
        ArtistIdentity identity,
        string originalQuery,
        bool extended,
        int minimumDimension,
        bool completeInventory,
        string workTitle,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        var cacheQuery = CacheQuery(originalQuery, workTitle);
        if (LocalCache.TryReadWikimediaSearch(identity, cacheQuery, extended, completeInventory, out var cached, out var cachedContinuation))
        {
            progress?.Report(new SearchProgress("Inventario caricato dalla cache locale", cached.Count, cached.Count, cached));
            return new HybridSearchOutcome(cached, true, cachedContinuation, identity, completeInventory, 0, 0);
        }

        var candidates = new Dictionary<string, DiscoveryCandidate>(StringComparer.Ordinal);
        progress?.Report(new SearchProgress(
            string.IsNullOrWhiteSpace(identity.Label) ? $"Opera: {workTitle}" : $"Identità: {identity.Label} ({identity.QidOrFallback})",
            0, 0, null));

        var expression = BuildTextExpression(identity, originalQuery, extended, workTitle);
        int categoryCount = 0;
        int structuredCount = 0;
        int textCount = 0;
        int? textOffset = null;
        int? structuredOffset = IsQid(identity.Qid) ? 0 : null;

        var isTitleOnly = string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label) && !string.IsNullOrWhiteSpace(workTitle);
        var names = IdentityNames(identity, originalQuery).Take(8).ToList();
        CategoryDiscovery categories;
        List<DiscoveryCandidate> bootstrap = [];
        var previewMetadata = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        if (isTitleOnly)
        {
            categories = await FindWorkCategoriesAsync(workTitle, cancellationToken);
            categoryCount = await DiscoverCategoryPagesAsync(
                categories, names, true, candidates, completeInventory ? 1_000 : FirstBatchSize,
                15, completeInventory, null, progress, cancellationToken);
            (textCount, textOffset) = await DiscoverTextAsync(expression, null, candidates, completeInventory ? 40 : 6, completeInventory, progress, cancellationToken);
        }
        else if (completeInventory)
        {
            categories = await FindArtistCategoriesAsync(names, cancellationToken);
            categoryCount = await DiscoverCategoryPagesAsync(
                categories, names, false, candidates, CompleteCandidateLimit, 600, true, null, progress, cancellationToken);
            structuredCount = await DiscoverPaintingsAsync(identity, workTitle, candidates, progress, cancellationToken);
            var (creatorCount, _) = await DiscoverStructuredAsync(identity, workTitle, structuredOffset, candidates, true, progress, cancellationToken);
            structuredCount += creatorCount;
            (textCount, _) = await DiscoverTextAsync(expression, null, candidates, 40, true, progress, cancellationToken);
        }
        else
        {
            (textCount, textOffset) = await DiscoverTextAsync(expression, null, candidates, 1, false, progress, cancellationToken);
            structuredCount = await DiscoverPaintingsAsync(identity, workTitle, candidates, progress, cancellationToken);
            var (creatorCount, nextStructuredOffset) = await DiscoverStructuredAsync(
                identity, workTitle, structuredOffset, candidates, false, progress, cancellationToken);
            structuredCount += creatorCount;
            structuredOffset = nextStructuredOffset;
            bootstrap = OrderCandidates(candidates.Values).Take(150).ToList();
            _ = await FetchMetadataAsync(identity, originalQuery, bootstrap, progress, cancellationToken, workTitle, previewMetadata, rememberPages: true);

            categories = await FindArtistCategoriesAsync(names, cancellationToken);
            categoryCount = await DiscoverCategoryPagesAsync(
                categories, names, false, candidates, FirstBatchSize, 25, false, null, progress, cancellationToken);
            if (textOffset.HasValue)
            {
                var (moreText, nextTextOffset) = await DiscoverTextAsync(
                    expression, textOffset, candidates, 3, false, progress, cancellationToken);
                textCount += moreText;
                textOffset = nextTextOffset;
            }
        }

        var processed = new Dictionary<string, int>(StringComparer.Ordinal);
        RecordProcessed(bootstrap, candidates, processed);
        var limit = completeInventory ? CompleteCandidateLimit : FirstBatchSize;
        var selected = TakeCandidates(candidates, processed, limit - bootstrap.Count);
        selected.InsertRange(0, bootstrap);

        progress?.Report(new SearchProgress(
            $"Lettura metadati di {selected.Count:N0} candidati",
            selected.Count,
            0,
            null));

        var artworks = MergeArtworks([], await FetchMetadataAsync(
            identity, originalQuery, selected, progress, cancellationToken, workTitle, previewMetadata));

        if (!completeInventory && selected.Count < limit && textOffset.HasValue &&
            artworks.Count(item => Math.Max(item.Width, item.Height) >= minimumDimension) < 20)
        {
            var (moreText, nextTextOffset) = await DiscoverTextAsync(
                expression, textOffset, candidates, 4, false, progress, cancellationToken);
            textCount += moreText;
            textOffset = nextTextOffset;
            var extra = TakeCandidates(candidates, processed, limit - selected.Count);
            var extraArtworks = await FetchMetadataAsync(identity, originalQuery, extra, progress, cancellationToken, workTitle);
            artworks = MergeArtworks(artworks, extraArtworks);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var continuation = completeInventory ? null : CreateContinuation(candidates, processed, categories, expression, textOffset, structuredOffset);
        LocalCache.WriteWikimediaSearch(identity, cacheQuery, extended, completeInventory, artworks, continuation);
        return new HybridSearchOutcome(artworks, false, continuation, identity, completeInventory, categoryCount, structuredCount + textCount);
    }

    public static async Task<HybridSearchOutcome> LoadMoreAsync(
        ArtistIdentity identity,
        string originalQuery,
        WikimediaSearchContinuation continuation,
        List<Artwork> existingArtworks,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken) =>
        await LoadMoreAsync(identity, originalQuery, continuation, existingArtworks, string.Empty, progress, cancellationToken);

    public static async Task<HybridSearchOutcome> LoadMoreAsync(
        ArtistIdentity identity,
        string originalQuery,
        WikimediaSearchContinuation continuation,
        List<Artwork> existingArtworks,
        string workTitle,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        var candidates = continuation.Pending.ToDictionary(item => item.Title, item => item.Copy(), StringComparer.Ordinal);
        var processed = new Dictionary<string, int>(continuation.Processed, StringComparer.Ordinal);
        var categories = continuation.Categories.Copy();
        var textOffset = continuation.TextOffset;
        var structuredOffset = continuation.StructuredOffset;
        var selected = TakeCandidates(candidates, processed, NextBatchSize);
        int categoryCount = 0;
        int searchHits = 0;
        if (selected.Count < NextBatchSize)
        {
            var isTitleOnly = string.IsNullOrWhiteSpace(originalQuery) && string.IsNullOrWhiteSpace(identity.Label);
            var names = IdentityNames(identity, originalQuery).Take(8).ToList();
            var remaining = NextBatchSize - selected.Count;
            categoryCount = await DiscoverCategoryPagesAsync(
                categories, names, isTitleOnly, candidates, remaining,
                12, false, processed, progress, cancellationToken);
            if (candidates.Count < remaining && structuredOffset.HasValue)
            {
                var (creatorCount, nextOffset) = await DiscoverStructuredAsync(
                    identity, workTitle, structuredOffset, candidates, false, progress, cancellationToken);
                searchHits += creatorCount;
                structuredOffset = nextOffset;
                RemoveProcessed(candidates, processed);
            }
            if (candidates.Count < remaining && textOffset.HasValue)
            {
                var (textCount, nextOffset) = await DiscoverTextAsync(
                    continuation.TextExpression, textOffset, candidates, 6, false, progress, cancellationToken);
                searchHits += textCount;
                textOffset = nextOffset;
            }
            // Una nuova categoria può aggiungere prove a un file già in questo lotto.
            foreach (var item in selected)
            {
                if (!candidates.Remove(item.Title, out var rediscovered)) continue;
                item.Sources.UnionWith(rediscovered.Sources);
                processed[item.Title] = item.Priority;
            }
            selected.AddRange(TakeCandidates(candidates, processed, remaining));
        }

        var additional = await FetchMetadataAsync(identity, originalQuery, selected, progress, cancellationToken, workTitle);
        var merged = MergeArtworks(existingArtworks, additional);
        cancellationToken.ThrowIfCancellationRequested();
        var nextContinuation = CreateContinuation(candidates, processed, categories, continuation.TextExpression, textOffset, structuredOffset);
        return new HybridSearchOutcome(merged, false, nextContinuation, identity, false, categoryCount, searchHits);
    }

    private static IOrderedEnumerable<DiscoveryCandidate> OrderCandidates(IEnumerable<DiscoveryCandidate> candidates) =>
        candidates.OrderByDescending(item => item.Priority)
            .ThenBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase);

    internal static List<DiscoveryCandidate> TakeCandidates(
        Dictionary<string, DiscoveryCandidate> candidates, Dictionary<string, int> processed, int limit)
    {
        RemoveProcessed(candidates, processed);
        var selected = OrderCandidates(candidates.Values).Take(limit).ToList();
        RecordProcessed(selected, candidates, processed);
        return selected;
    }

    private static void RecordProcessed(
        List<DiscoveryCandidate> selected, Dictionary<string, DiscoveryCandidate> candidates, Dictionary<string, int> processed)
    {
        foreach (var item in selected)
        {
            candidates.Remove(item.Title);
            processed[item.Title] = item.Priority;
        }
    }

    private static void RemoveProcessed(Dictionary<string, DiscoveryCandidate> candidates, Dictionary<string, int> processed)
    {
        foreach (var (title, item) in candidates)
        {
            if (processed.TryGetValue(title, out var priority) && priority >= item.Priority)
                candidates.Remove(title);
        }
    }

    private static WikimediaSearchContinuation? CreateContinuation(
        Dictionary<string, DiscoveryCandidate> candidates, Dictionary<string, int> processed,
        CategoryDiscovery categories, string textExpression, int? textOffset, int? structuredOffset) =>
        candidates.Count == 0 && categories.Pending.Count == 0 && textOffset is null && structuredOffset is null
            ? null
            : new(candidates.Values.ToList(), processed, categories, textExpression, textOffset, structuredOffset);

    private static async Task<CategoryDiscovery> FindWorkCategoriesAsync(string workTitle, CancellationToken cancellationToken)
    {
        var clean = Collapse(workTitle);
        var guessed = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            $"Category:{clean}",
            $"Category:Paintings of {clean}",
            $"Category:Paintings of the {clean}",
            $"Category:{clean} (painting)"
        };

        var seeds = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in await ExistingCategoriesAsync(guessed, cancellationToken))
            seeds[category] = true;

        var root = await ApiAsync(CommonsApi, new Dictionary<string, string>
        {
            ["action"] = "query",
            ["list"] = "search",
            ["srnamespace"] = "14",
            ["srlimit"] = "20",
            ["srsearch"] = $"\"{clean}\""
        }, cancellationToken);

        if (root.TryGetProperty("query", out var query) && query.TryGetProperty("search", out var results))
        {
            foreach (var result in results.EnumerateArray())
            {
                var title = GetString(result, "title");
                if (string.IsNullOrWhiteSpace(title)) continue;
                seeds[title] = true;
            }
        }

        return CreateCategoryDiscovery(seeds);
    }

    private static async Task<CategoryDiscovery> FindArtistCategoriesAsync(
        List<string> names, CancellationToken cancellationToken)
    {
        var guessed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names.Take(5))
        {
            guessed.Add($"Category:{name}");
            foreach (var prefix in new[] { "Works by", "Artworks by", "Paintings by", "Portraits by", "Drawings by", "Illustrations by", "Watercolors by", "Watercolours by", "Prints by", "Pastels by", "Lithographs by", "Etchings by", "Oil paintings by", "Engravings by", "Google Art Project works by" })
                guessed.Add($"Category:{prefix} {name}");
        }

        var seeds = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var category in await ExistingCategoriesAsync(guessed, cancellationToken))
            seeds[category] = IsTrustedWorkCategory(category, names);

        foreach (var name in names.Take(4))
        {
            var root = await ApiAsync(CommonsApi, new Dictionary<string, string>
            {
                ["action"] = "query",
                ["list"] = "search",
                ["srnamespace"] = "14",
                ["srlimit"] = "50",
                ["srsearch"] = $"\"{name}\""
            }, cancellationToken);

            if (!root.TryGetProperty("query", out var query) || !query.TryGetProperty("search", out var results)) continue;
            foreach (var result in results.EnumerateArray())
            {
                var title = GetString(result, "title");
                if (string.IsNullOrWhiteSpace(title)) continue;
                var trusted = IsTrustedWorkCategory(title, names);
                var categoryName = title.StartsWith("Category:", StringComparison.OrdinalIgnoreCase) ? title[9..] : title;
                var biography = names.Any(candidate => Normalize(categoryName) == Normalize(candidate));
                if (trusted || biography) seeds[title] = trusted;
            }
        }

        return CreateCategoryDiscovery(seeds);
    }

    private static CategoryDiscovery CreateCategoryDiscovery(Dictionary<string, bool> seeds) =>
        new(seeds.Select(seed => new CategoryCursor(seed.Key, 0, seed.Value)).ToList(),
            new HashSet<string>(seeds.Keys, StringComparer.OrdinalIgnoreCase));

    private static async Task<int> DiscoverCategoryPagesAsync(
        CategoryDiscovery categories,
        List<string> names,
        bool isTitleOnly,
        Dictionary<string, DiscoveryCandidate> candidates,
        int targetCandidates,
        int requestBudget,
        bool completeInventory,
        Dictionary<string, int>? processed,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        int visited = 0;
        int pages = 0;
        string? lastCategory = null;
        while (categories.Pending.Count > 0 && candidates.Count < targetCandidates)
        {
            var cursor = categories.Pending[0];
            var isNewCategory = lastCategory != cursor.Title;
            if ((completeInventory ? visited + (isNewCategory ? 1 : 0) > requestBudget : pages >= requestBudget)) break;
            if (isNewCategory) visited++;
            lastCategory = cursor.Title;
            pages++;

            var parameters = new Dictionary<string, string>
            {
                ["action"] = "query",
                ["list"] = "categorymembers",
                ["cmtitle"] = cursor.Title,
                ["cmnamespace"] = "6|14",
                ["cmtype"] = "file|subcat",
                ["cmlimit"] = "500"
            };
            if (cursor.ApiToken is not null) parameters["cmcontinue"] = cursor.ApiToken;
            if (cursor.ContinueToken is not null) parameters["continue"] = cursor.ContinueToken;
            var root = await ApiAsync(CommonsApi, parameters, cancellationToken);
            AccumulateCategoryPage(root, categories, names, isTitleOnly, candidates);
            if (processed is not null) RemoveProcessed(candidates, processed);

            progress?.Report(new SearchProgress(
                $"{(isTitleOnly ? "Categorie opera" : "Categorie")}: {visited:N0}; candidati: {candidates.Count:N0}",
                candidates.Count, 0, null));
        }
        return visited;
    }

    internal static void AccumulateCategoryPage(
        JsonElement root, CategoryDiscovery categories, List<string> names, bool isTitleOnly,
        Dictionary<string, DiscoveryCandidate> candidates)
    {
        var cursor = categories.Pending[0];
        var source = isTitleOnly ? "trusted-work-category" : cursor.Trusted ? "trusted-category" : "biography-category";
        if (root.TryGetProperty("query", out var query) && query.TryGetProperty("categorymembers", out var members))
        {
            foreach (var member in members.EnumerateArray())
            {
                var title = GetString(member, "title");
                var ns = GetInt(member, "ns");
                if (ns == 6)
                {
                    AddCandidate(candidates, title, $"{source}:{cursor.Title}");
                }
                else if (ns == 14 && cursor.Trusted && cursor.Depth < (isTitleOnly ? 2 : 5) &&
                    !string.IsNullOrWhiteSpace(title) &&
                    (isTitleOnly || cursor.Depth == 0 || IsTrustedWorkCategory(title, names) || ContainsIdentityToken(title, names)) &&
                    categories.Known.Add(title))
                {
                    categories.Pending.Add(new CategoryCursor(title, cursor.Depth + 1, true));
                }
            }
        }

        if (root.TryGetProperty("continue", out var next) &&
            GetString(next, "cmcontinue") is { Length: > 0 } apiToken &&
            apiToken != cursor.ApiToken)
        {
            categories.Pending[0] = cursor with { ApiToken = apiToken, ContinueToken = GetString(next, "continue") };
        }
        else
        {
            categories.Pending.RemoveAt(0);
        }
    }

    private static async Task<HashSet<string>> ExistingCategoriesAsync(IEnumerable<string> guessed, CancellationToken cancellationToken)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var titles = guessed.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        for (var offset = 0; offset < titles.Count; offset += 40)
        {
            var root = await ApiAsync(CommonsApi, new Dictionary<string, string>
            {
                ["action"] = "query",
                ["prop"] = "categoryinfo",
                ["titles"] = string.Join('|', titles.Skip(offset).Take(40))
            }, cancellationToken);
            if (!root.TryGetProperty("query", out var query) || !query.TryGetProperty("pages", out var pages)) continue;
            foreach (var page in pages.EnumerateArray())
            {
                if (page.TryGetProperty("missing", out _)) continue;
                var title = GetString(page, "title");
                if (!string.IsNullOrWhiteSpace(title)) found.Add(title);
            }
        }
        return found;
    }

    private static async Task<int> DiscoverPaintingsAsync(
        ArtistIdentity identity,
        string workTitle,
        Dictionary<string, DiscoveryCandidate> candidates,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!IsQid(identity.Qid)) return 0;
        const int maximumPaintings = 1_200;
        var query = $"SELECT ?work ?image ?it ?en WHERE {{ ?work wdt:P170 wd:{identity.Qid}; " +
            "wdt:P31/wdt:P279* wd:Q3305213; wdt:P18 ?image. " +
            "OPTIONAL { ?work rdfs:label ?it FILTER(LANG(?it)=\"it\") } " +
            $"OPTIONAL {{ ?work rdfs:label ?en FILTER(LANG(?en)=\"en\") }} }} LIMIT {maximumPaintings}";
        var url = $"{WikidataPaintingsEndpoint}?query={Uri.EscapeDataString(query)}&timeout=6s";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        List<WikidataPainting> paintings;
        try
        {
            await WikidataPaintingsPacer.WaitAsync(timeout.Token);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", BuildUserAgent());
            request.Headers.TryAddWithoutValidation("Accept", "application/sparql-results+json");
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
                WikidataPaintingsPacer.Postpone(RetryDelay(response, 0));
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: timeout.Token);
            paintings = ParseWikidataPaintings(document.RootElement, workTitle);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested &&
            exception is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            progress?.Report(new SearchProgress("Catalogo dipinti Wikidata temporaneamente non disponibile", candidates.Count, 0, null));
            return 0;
        }

        foreach (var painting in paintings)
        {
            AddCandidate(candidates, painting.File, $"wikidata-painting:{painting.Qid}");
            candidates[painting.File].Painting ??= painting;
        }
        progress?.Report(new SearchProgress($"Dipinti Wikidata con immagine: {paintings.Count:N0}", candidates.Count, 0, null));
        return paintings.Count;
    }

    internal static List<WikidataPainting> ParseWikidataPaintings(JsonElement root, string workTitle)
    {
        var paintings = new List<WikidataPainting>();
        if (!root.TryGetProperty("results", out var results) ||
            !results.TryGetProperty("bindings", out var bindings) || bindings.ValueKind != JsonValueKind.Array)
            return paintings;

        const string filePrefix = "/wiki/Special:FilePath/";
        var works = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in bindings.EnumerateArray())
        {
            var entity = SparqlValue(row, "work");
            var qid = entity[(entity.LastIndexOf('/') + 1)..];
            if (!IsQid(qid) || !Uri.TryCreate(SparqlValue(row, "image"), UriKind.Absolute, out var url) ||
                url.Scheme is not ("http" or "https") || url.Host != "commons.wikimedia.org" ||
                !url.AbsolutePath.StartsWith(filePrefix, StringComparison.Ordinal))
                continue;

            var filename = Uri.UnescapeDataString(url.AbsolutePath[filePrefix.Length..]).Replace('_', ' ').Trim();
            if (filename.Length == 0 || filename.IndexOfAny(['|', '#', '\r', '\n']) >= 0) continue;
            var italian = SparqlValue(row, "it");
            var english = SparqlValue(row, "en");
            if (!MatchesWorkTitle(workTitle, italian, english, filename) || !works.Add(qid)) continue;
            paintings.Add(new WikidataPainting(qid, $"File:{filename}", italian.Length > 0 ? italian : english));
        }
        return paintings;
    }

    private static bool IsQid(string value) =>
        value.Length > 1 && value[0] == 'Q' && value.Skip(1).All(char.IsAsciiDigit);

    private static string SparqlValue(JsonElement row, string key) =>
        row.TryGetProperty(key, out var binding) ? GetString(binding, "value") : string.Empty;

    private static async Task<(int Count, int? Continuation)> DiscoverStructuredAsync(
        ArtistIdentity identity,
        string workTitle,
        int? startOffset,
        Dictionary<string, DiscoveryCandidate> candidates,
        bool completeInventory,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        if (!startOffset.HasValue) return (0, null);
        var expression = $"haswbstatement:P170={identity.Qid}";
        if (!string.IsNullOrWhiteSpace(workTitle))
            expression += $" \"{Collapse(workTitle).Replace("\"", string.Empty, StringComparison.Ordinal)}\"";
        var maximumPages = completeInventory ? 200 : 2;
        var continuation = startOffset;
        var discovered = 0;
        for (var page = 0; page < maximumPages; page++)
        {
            var batch = await SearchTitlesAsync(expression, continuation, cancellationToken);
            foreach (var title in batch.Titles)
            {
                AddCandidate(candidates, title, $"structured-creator:{identity.Qid}");
                discovered++;
            }
            continuation = batch.Continuation == continuation ? null : batch.Continuation;
            progress?.Report(new SearchProgress(
                $"Wikidata P170: {discovered:N0}; candidati unici: {candidates.Count:N0}",
                candidates.Count,
                0,
                null));
            if (!continuation.HasValue || candidates.Count >= (completeInventory ? CompleteCandidateLimit : 2_000)) break;
        }
        return (discovered, continuation);
    }

    private static async Task<(int Count, int? Continuation)> DiscoverTextAsync(
        string expression,
        int? startContinuation,
        Dictionary<string, DiscoveryCandidate> candidates,
        int maximumPages,
        bool completeInventory,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken)
    {
        var continuation = startContinuation;
        var discovered = 0;
        for (var page = 0; page < maximumPages; page++)
        {
            var batch = await SearchTitlesAsync(expression, continuation, cancellationToken);
            foreach (var title in batch.Titles)
            {
                AddCandidate(candidates, title, $"text-search:{expression}");
                discovered++;
            }
            continuation = batch.Continuation == continuation ? null : batch.Continuation;
            progress?.Report(new SearchProgress(
                $"Ricerca testuale: {discovered:N0}; candidati unici: {candidates.Count:N0}",
                candidates.Count,
                0,
                null));
            if (!continuation.HasValue || candidates.Count >= (completeInventory ? CompleteCandidateLimit : 2_000)) break;
        }
        return (discovered, continuation);
    }

    private static async Task<TitleBatch> SearchTitlesAsync(string expression, int? continuation, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            ["action"] = "query",
            ["list"] = "search",
            ["srnamespace"] = "6",
            ["srlimit"] = "50",
            ["srprop"] = "",
            ["srsearch"] = expression
        };
        if (continuation.HasValue) parameters["sroffset"] = continuation.Value.ToString(CultureInfo.InvariantCulture);
        var root = await ApiAsync(CommonsApi, parameters, cancellationToken);
        var titles = new List<string>();
        if (root.TryGetProperty("query", out var query) && query.TryGetProperty("search", out var results))
        {
            foreach (var item in results.EnumerateArray())
            {
                var title = GetString(item, "title");
                if (!string.IsNullOrWhiteSpace(title)) titles.Add(title);
            }
        }
        int? nextContinuation = null;
        if (root.TryGetProperty("continue", out var next) && next.TryGetProperty("sroffset", out var offset) && offset.TryGetInt32(out var value))
            nextContinuation = value;
        return new TitleBatch(titles, nextContinuation);
    }

    internal static async Task<List<Artwork>> FetchMetadataAsync(
        ArtistIdentity identity,
        string originalQuery,
        IReadOnlyList<DiscoveryCandidate> candidates,
        IProgress<SearchProgress>? progress,
        CancellationToken cancellationToken,
        string workTitle = "",
        Dictionary<string, JsonElement>? previewMetadata = null,
        bool rememberPages = false)
    {
        var artworks = new List<Artwork>();
        for (var offset = 0; offset < candidates.Count; offset += 50)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = candidates.Skip(offset).Take(50).ToList();
            var pending = new Dictionary<string, DiscoveryCandidate>(StringComparer.Ordinal);
            foreach (var candidate in batch)
            {
                if (previewMetadata is not null && previewMetadata.TryGetValue(candidate.Title, out var saved))
                    AddArtwork(saved, candidate);
                else
                    pending.Add(candidate.Title, candidate);
            }
            if (pending.Count > 0)
            {
                var root = await ApiAsync(CommonsApi, new Dictionary<string, string>
                {
                    ["action"] = "query",
                    ["prop"] = "imageinfo",
                    ["titles"] = string.Join('|', pending.Keys),
                    ["iiprop"] = "url|size|mime|sha1|extmetadata",
                    ["iiextmetadatafilter"] = "ObjectName|Artist|Credit|LicenseShortName|UsageTerms|ImageDescription|DateTimeOriginal|Categories",
                    ["iiurlwidth"] = "560"
                }, cancellationToken);
                if (root.TryGetProperty("query", out var query) && query.TryGetProperty("pages", out var pages))
                {
                    foreach (var page in pages.EnumerateArray())
                    {
                        var title = GetString(page, "title");
                        pending.TryGetValue(title, out var candidate);
                        if (rememberPages && candidate is not null && previewMetadata is not null)
                            previewMetadata[title] = page;
                        AddArtwork(page, candidate);
                    }
                }
            }

            var processed = Math.Min(offset + batch.Count, candidates.Count);
            List<Artwork>? snapshot = null;
            if (artworks.Count > 0 && (offset == 0 || processed % 250 == 0)) snapshot = MergeArtworks([], artworks);
            progress?.Report(new SearchProgress(
                $"Metadati {processed:N0}/{candidates.Count:N0}; attribuite: {artworks.Count:N0}",
                candidates.Count,
                processed,
                snapshot));
        }
        return artworks;

        void AddArtwork(JsonElement page, DiscoveryCandidate? candidate)
        {
            var artwork = ConvertPage(identity, originalQuery, page, candidate?.Sources ?? [], workTitle, candidate?.Painting);
            if (artwork is not null) artworks.Add(artwork);
        }
    }

    internal static Artwork? ConvertPage(
        ArtistIdentity identity,
        string originalQuery,
        JsonElement page,
        IReadOnlyCollection<string> sources,
        string workTitle = "",
        WikidataPainting? painting = null)
    {
        if (!page.TryGetProperty("pageid", out var idElement) || !page.TryGetProperty("title", out var titleElement)) return null;
        if (!page.TryGetProperty("imageinfo", out var imageInfo) || imageInfo.GetArrayLength() == 0) return null;
        var info = imageInfo[0];
        var originalUrl = GetString(info, "url");
        var previewUrl = GetString(info, "thumburl");
        if (string.IsNullOrWhiteSpace(previewUrl)) previewUrl = originalUrl;
        var mime = GetString(info, "mime");
        if (string.IsNullOrWhiteSpace(originalUrl) || !Regex.IsMatch(mime, @"^image/(jpeg|png|tiff|webp)$", RegexOptions.IgnoreCase)) return null;

        var metadata = info.TryGetProperty("extmetadata", out var metadataElement) ? metadataElement : default;
        var artist = PlainText(GetMeta(metadata, "Artist"));
        var rawDescription = GetMeta(metadata, "ImageDescription");
        var rawCredit = GetMeta(metadata, "Credit");
        var description = PlainText(rawDescription);
        var objectName = PlainText(GetMeta(metadata, "ObjectName"));
        var title = titleElement.GetString() ?? "Senza titolo";
        if (painting is null && !sources.Any(source => source.StartsWith("trusted-work-category:", StringComparison.Ordinal)) &&
            !MatchesWorkTitle(workTitle, objectName, title, description))
            return null;
        var attribution = painting is null
            ? AttributionConfidence(identity, originalQuery, artist, title, description, sources, workTitle, objectName)
            : new AttributionResult(100, $"Dipinto di {identity.Label} collegato a Wikidata {painting.Qid} tramite P18");
        if (attribution.Confidence <= 0) return null;

        var displayTitle = objectName.Length is > 0 and < 220 && !objectName.Contains("label QS:", StringComparison.OrdinalIgnoreCase)
            ? objectName
            : !string.IsNullOrWhiteSpace(painting?.Title) ? painting.Title : DisplayTitle(title);
        var license = PlainText(GetMeta(metadata, "LicenseShortName"));
        if (string.IsNullOrWhiteSpace(license)) license = PlainText(GetMeta(metadata, "UsageTerms"));
        if (string.IsNullOrWhiteSpace(license)) license = "vedi scheda";

        var discoverySources = new HashSet<string>(sources, StringComparer.Ordinal);
        foreach (Match match in FlickrPhotoId.Matches(rawDescription + " " + rawCredit))
            discoverySources.Add($"flickr-photo:{match.Groups["id"].Value}");

        return new Artwork(
            idElement.GetInt32(),
            displayTitle,
            string.IsNullOrWhiteSpace(artist) ? (painting is null ? "non compilato" : identity.Label) : artist,
            originalUrl,
            previewUrl,
            GetString(info, "descriptionurl"),
            GetInt(info, "width"),
            GetInt(info, "height"),
            GetLong(info, "size"),
            mime,
            license,
            attribution.Confidence,
            attribution.Evidence,
            string.Join(" | ", discoverySources.Order(StringComparer.CurrentCultureIgnoreCase)),
            GetString(info, "sha1"));
    }

    private static AttributionResult AttributionConfidence(
        ArtistIdentity identity,
        string originalQuery,
        string artist,
        string title,
        string description,
        IReadOnlyCollection<string> sources,
        string workTitle = "",
        string objectName = "")
    {
        if (sources.Any(source => source.StartsWith("trusted-work-category:", StringComparison.Ordinal)))
            return new AttributionResult(98, "Categoria specifica dell'opera");

        var trustedCategory = sources.FirstOrDefault(source => source.StartsWith("trusted-category:", StringComparison.Ordinal));
        if (trustedCategory is not null)
            return new AttributionResult(100, "Categoria di opere dell’autore");

        if (sources.Any(source => source.StartsWith("structured-creator:", StringComparison.Ordinal)))
            return new AttributionResult(99, $"Wikidata P170 = {identity.Qid}");

        var names = IdentityNames(identity, originalQuery).Select(Normalize).Where(name => name.Length > 1).Distinct().ToList();
        var normalizedArtist = Normalize(artist);
        var normalizedTitle = Normalize(title);
        var normalizedDescription = Normalize(description);
        var normalizedObjectName = Normalize(objectName);
        var normalizedWork = Normalize(workTitle);

        if (names.Count == 0 && !string.IsNullOrWhiteSpace(normalizedWork))
        {
            if (!string.IsNullOrWhiteSpace(normalizedObjectName) && normalizedObjectName.Contains(normalizedWork, StringComparison.Ordinal))
                return new AttributionResult(90, "Titolo corrispondente nei metadati dell'opera");
            if (normalizedTitle.Contains(normalizedWork, StringComparison.Ordinal))
                return new AttributionResult(88, "Titolo corrispondente nel nome del file");
            if (normalizedDescription.Contains(normalizedWork, StringComparison.Ordinal))
                return new AttributionResult(75, "Titolo presente nella descrizione");
            var workTokens = normalizedWork.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(t => t.Length > 2 && !IsCommonStopWord(t))
                .ToList();
            if (workTokens.Count > 0 && workTokens.All(t => normalizedTitle.Contains(t, StringComparison.Ordinal) || normalizedObjectName.Contains(t, StringComparison.Ordinal)))
                return new AttributionResult(86, "Parole chiave dell'opera nel titolo");
            if (workTokens.Count > 0 && workTokens.Any(t => normalizedTitle.Contains(t, StringComparison.Ordinal) || normalizedObjectName.Contains(t, StringComparison.Ordinal)))
                return new AttributionResult(72, "Parola chiave dell'opera nel titolo");
            return new AttributionResult(0, "Titolo dell'opera non corrispondente");
        }

        if (!string.IsNullOrWhiteSpace(normalizedArtist))
        {
            if (names.Any(name => normalizedArtist.Contains(name, StringComparison.Ordinal)))
                return new AttributionResult(97, "Nome completo nel campo autore");
            if (names.Any(name => MatchesLikeFirstLast(normalizedArtist, name)))
                return new AttributionResult(96, "Corrispondenza nome e cognome (Nome%Cognome) nel campo autore");
            if (names.Any(name => MatchesInitialAndSurname(normalizedArtist, name)))
                return new AttributionResult(93, "Nome abbreviato nel campo autore");
            if (names.Any(name => IsSurnameOnly(normalizedArtist, name)))
                return new AttributionResult(72, "Solo cognome nel campo autore: verificare");

            if (names.Any(name => normalizedTitle.Contains(name, StringComparison.Ordinal) || MatchesLikeFirstLast(normalizedTitle, name)))
                return new AttributionResult(80, "Nome/cognome nel titolo; campo autore da verificare");
            if (names.Any(name => normalizedDescription.Contains(name, StringComparison.Ordinal) || MatchesLikeFirstLast(normalizedDescription, name)))
                return new AttributionResult(74, "Nome/cognome nella descrizione; campo autore da verificare");
            return new AttributionResult(0, "Autore differente");
        }

        if (names.Any(name => normalizedTitle.Contains(name, StringComparison.Ordinal) || MatchesLikeFirstLast(normalizedTitle, name)))
            return new AttributionResult(82, "Nome completo nel titolo");
        if (names.Any(name => normalizedDescription.Contains(name, StringComparison.Ordinal) || MatchesLikeFirstLast(normalizedDescription, name)))
            return new AttributionResult(74, "Nome completo nella descrizione");

        foreach (var name in names)
        {
            var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length < 2) continue;
            var surname = words[^1];
            if (ContainsWord(normalizedTitle, surname))
                return new AttributionResult(62, "Solo cognome nel titolo: verificare");
        }
        return new AttributionResult(0, "Attribuzione insufficiente");
    }

    internal static bool MatchesWorkTitle(string workTitle, params string[] metadata)
    {
        var target = Normalize(workTitle);
        if (target.Length == 0) return true;
        var words = target.Split(' ').Where(word => word.Length > 2 && !IsCommonStopWord(word)).ToArray();
        return metadata.Select(Normalize).Any(value => ContainsWord(value, target) ||
            (words.Length > 1 && words.All(word => ContainsWord(value, word))));
    }

    private static bool IsCommonStopWord(string word) =>
        word is "il" or "lo" or "la" or "i" or "gli" or "le" or "un" or "uno" or "una"
             or "del" or "dello" or "della" or "dei" or "degli" or "delle"
             or "di" or "da" or "in" or "con" or "su" or "per" or "tra" or "fra"
             or "the" or "of" or "and" or "at" or "to" or "by";

    private static List<Artwork> MergeArtworks(IEnumerable<Artwork> existing, IEnumerable<Artwork> additional) =>
        existing
            .Concat(additional)
            .GroupBy(item => string.IsNullOrWhiteSpace(item.SourceSha1) ? $"url:{item.OriginalUrl}" : $"sha1:{item.SourceSha1}", StringComparer.OrdinalIgnoreCase)
            .Select(group => group.OrderByDescending(item => item.Confidence).ThenByDescending(item => item.Width * (long)item.Height).First())
            .OrderByDescending(item => item.Confidence)
            .ThenByDescending(item => item.Width * (long)item.Height)
            .ToList();

    private static string BuildTextExpression(ArtistIdentity identity, string originalQuery, bool extended, string workTitle = "")
    {
        var names = IdentityNames(identity, originalQuery).Take(5).ToList();
        if (!string.IsNullOrWhiteSpace(workTitle))
        {
            var title = Collapse(workTitle).Replace("\"", string.Empty, StringComparison.Ordinal);
            if (names.Count == 0)
            {
                return $"intitle:\"{title}\" OR \"{title}\"";
            }
            var targeted = names.Take(4).Select(name => $"\"{title}\" \"{name.Replace("\"", string.Empty, StringComparison.Ordinal)}\"").ToList();
            targeted.Add($"intitle:\"{title}\" {names.FirstOrDefault()}");
            return string.Join(" OR ", targeted.Distinct(StringComparer.OrdinalIgnoreCase));
        }
        var terms = names.Select(name => $"\"{name.Replace("\"", string.Empty)}\"").ToList();
        if (extended)
        {
            foreach (var surname in names.Select(name => name.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault())
                         .Where(value => !string.IsNullOrWhiteSpace(value) && value!.Length >= 4)
                         .Distinct(StringComparer.CurrentCultureIgnoreCase)
                         .Take(3))
                terms.Add($"intitle:{surname}");
        }
        return string.Join(" OR ", terms.Distinct(StringComparer.OrdinalIgnoreCase));
    }

    internal static string CacheQuery(string originalQuery, string workTitle) =>
        string.IsNullOrWhiteSpace(workTitle) ? originalQuery : $"{originalQuery} | opera:{Collapse(workTitle)}";

    public static string InvertCommaName(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || !text.Contains(',')) return text?.Trim() ?? string.Empty;
        var parts = text.Split(',', 2, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 2)
        {
            return $"{parts[1].Trim()} {parts[0].Trim()}".Trim();
        }
        return text.Trim();
    }

    public static string ToTitleCase(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var words = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var isAllUpper = words.All(w => w.All(c => !char.IsLetter(c) || char.IsUpper(c)));
        var isAllLower = words.All(w => w.All(c => !char.IsLetter(c) || char.IsLower(c)));
        if (isAllUpper || isAllLower)
        {
            return CultureInfo.CurrentCulture.TextInfo.ToTitleCase(text.ToLower());
        }
        return text.Trim();
    }

    public static List<string> GenerateAllVariants(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return [];
        var clean = Collapse(name);
        var inverted = InvertCommaName(clean);
        var variants = new HashSet<string>(StringComparer.Ordinal);

        foreach (var seed in new[] { clean, inverted })
        {
            if (string.IsNullOrWhiteSpace(seed)) continue;
            variants.Add(seed);
            variants.Add(ToTitleCase(seed));

            var unhyphenated = seed.Replace('-', ' ');
            var hyphenated = seed.Replace(' ', '-');
            variants.Add(unhyphenated);
            variants.Add(ToTitleCase(unhyphenated));
            variants.Add(hyphenated);
            variants.Add(ToTitleCase(hyphenated));

            var words = unhyphenated.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2)
            {
                var first = words[0];
                var last = words[^1];

                var particles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "de", "du", "des", "d", "del", "della", "dei", "degli", "di", "da",
                    "van", "von", "der", "den", "ter", "la", "le", "les", "y"
                };

                var surnameTokens = new List<string> { last };
                if (words.Length >= 3 && particles.Contains(words[^2]))
                {
                    surnameTokens.Insert(0, words[^2]);
                    if (words.Length >= 4 && particles.Contains(words[^3]))
                    {
                        surnameTokens.Insert(0, words[^3]);
                    }
                }
                var surnamePhrase = string.Join(" ", surnameTokens);

                // 1. Nome + Cognome compatto (omettendo eventuali secondi nomi)
                variants.Add(ToTitleCase($"{first} {surnamePhrase}"));
                variants.Add(ToTitleCase($"{first}-{surnamePhrase}"));

                // 2. Catalogo inverso: Cognome, Nome
                var givenNames = string.Join(" ", words.Take(words.Length - surnameTokens.Count));
                if (!string.IsNullOrWhiteSpace(givenNames))
                {
                    variants.Add($"{ToTitleCase(surnamePhrase)}, {ToTitleCase(givenNames)}");
                    variants.Add($"{ToTitleCase(surnamePhrase)}, {ToTitleCase(first)}");
                }

                // 3. Iniziale + Cognome (es. "J. F. Auburtin", "J. Auburtin")
                variants.Add($"{char.ToUpperInvariant(first[0])}. {ToTitleCase(surnamePhrase)}");
                if (words.Length >= 3)
                {
                    var initials = string.Join(" ", words.Take(words.Length - surnameTokens.Count).Select(w => $"{char.ToUpperInvariant(w[0])}."));
                    variants.Add($"{initials} {ToTitleCase(surnamePhrase)}");
                }

                // 4. Frase cognome se multi-parola (es. "Puvis de Chavannes", "van Gogh")
                if (surnameTokens.Count > 1)
                {
                    variants.Add(ToTitleCase(surnamePhrase));
                }
            }
        }

        return variants
            .Where(v => !string.IsNullOrWhiteSpace(v) && v.Trim().Length >= 3)
            .Select(Collapse)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    private static List<string> IdentityNames(ArtistIdentity identity, string originalQuery)
    {
        var cleanQuery = Collapse(originalQuery);
        var includeOriginalQuery = string.IsNullOrWhiteSpace(identity.Qid) ||
                                   cleanQuery.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length > 1;

        var baseNames = new List<string>();
        if (!string.IsNullOrWhiteSpace(identity.Label)) baseNames.Add(identity.Label);
        if (includeOriginalQuery) baseNames.Add(cleanQuery);
        baseNames.AddRange(identity.Aliases);

        var names = baseNames
            .SelectMany(GenerateAllVariants)
            .Where(value => !string.IsNullOrWhiteSpace(value) && value.Trim().Length >= 3)
            .Select(Collapse)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(value => value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length)
            .ThenByDescending(value => value.Length)
            .ToList();
        return names;
    }

    private static bool IsTrustedWorkCategory(string category, IReadOnlyCollection<string> names)
    {
        var normalized = Normalize(category);
        var workTerm = WorkCategoryTerms.Any(term => normalized.Contains(term, StringComparison.Ordinal));
        var identityMatch = names.Any(name =>
        {
            var normalizedName = Normalize(name);
            return normalizedName.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= 2 &&
                   (normalized.Contains(normalizedName, StringComparison.Ordinal) ||
                    MatchesLikeFirstLast(normalized, normalizedName) ||
                    MatchesInitialAndSurname(normalized, normalizedName));
        });
        return workTerm && identityMatch;
    }

    public static bool MatchesLikeFirstLast(string text, string targetName)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(targetName)) return false;
        var normText = Normalize(text);
        var normTarget = Normalize(targetName);
        if (normText.Equals(normTarget, StringComparison.Ordinal)) return true;
        if (normText.Contains(normTarget, StringComparison.Ordinal)) return true;

        var targetWords = normTarget.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (targetWords.Length < 2)
        {
            return targetWords.Length == 1 && ContainsWord(normText, targetWords[0]);
        }

        var first = targetWords[0];
        var surname = targetWords[^1];

        var particles = new HashSet<string>(StringComparer.Ordinal)
        {
            "de", "du", "des", "d", "del", "della", "dei", "degli", "di", "da",
            "van", "von", "der", "den", "ter", "la", "le", "les", "y"
        };
        var surnamePhrase = surname;
        if (targetWords.Length >= 3 && particles.Contains(targetWords[^2]))
        {
            surnamePhrase = targetWords.Length >= 4 && particles.Contains(targetWords[^3])
                ? $"{targetWords[^3]} {targetWords[^2]} {surname}"
                : $"{targetWords[^2]} {surname}";
        }

        var surnameMatch = normText.Contains(surnamePhrase, StringComparison.Ordinal) || ContainsWord(normText, surname);
        if (!surnameMatch) return false;

        var firstMatch = ContainsWord(normText, first) ||
                         (first.Length >= 2 && Regex.IsMatch(normText, $@"\b{Regex.Escape(first[..1])}\b", RegexOptions.IgnoreCase));
        if (!firstMatch) return false;

        return true;
    }

    private static bool ContainsIdentityToken(string value, IReadOnlyCollection<string> names)
    {
        var normalized = Normalize(value);
        foreach (var name in names)
        {
            var words = Normalize(name).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) continue;
            if (normalized.Contains(Normalize(name), StringComparison.Ordinal)) return true;
            if (words.Any(word => word.Length >= 5 && ContainsWord(normalized, word))) return true;
        }
        return false;
    }

    private static bool MatchesInitialAndSurname(string text, string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length < 2) return false;
        var first = words[0];
        var surname = words[^1];
        return ContainsWord(text, surname) &&
               (ContainsWord(text, first) || Regex.IsMatch(text, $@"\b{Regex.Escape(first[..1])}\b", RegexOptions.IgnoreCase));
    }

    private static bool IsSurnameOnly(string text, string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length >= 2 && text == words[^1];
    }

    internal static bool IsArtDescription(string description)
    {
        var normalized = Normalize(description);
        return ArtDescriptionTerms.Any(term => normalized.Contains(Normalize(term), StringComparison.Ordinal));
    }

    private static void AddCandidate(Dictionary<string, DiscoveryCandidate> candidates, string title, string source)
    {
        if (string.IsNullOrWhiteSpace(title) || !title.StartsWith("File:", StringComparison.OrdinalIgnoreCase)) return;
        if (!candidates.TryGetValue(title, out var candidate))
        {
            candidate = new DiscoveryCandidate(title);
            candidates[title] = candidate;
        }
        candidate.Sources.Add(source);
    }

    private static async Task<JsonElement> ApiAsync(
        string endpoint,
        Dictionary<string, string> parameters,
        CancellationToken cancellationToken)
    {
        const int maximumAttempts = 8;
        var values = new Dictionary<string, string>(parameters)
        {
            ["format"] = "json",
            ["formatversion"] = "2"
        };

        var pacer = endpoint.Contains("wikidata.org", StringComparison.OrdinalIgnoreCase) ? WikidataPacer : CommonsPacer;
        for (var attempt = 0; attempt < maximumAttempts; attempt++)
        {
            await pacer.WaitAsync(cancellationToken);
            HttpResponseMessage? response = null;
            try
            {
                var queryContent = new FormUrlEncodedContent(values);
                var queryString = await queryContent.ReadAsStringAsync(cancellationToken);
                HttpRequestMessage request;
                if (queryString.Length < 1800)
                {
                    request = new HttpRequestMessage(HttpMethod.Get, $"{endpoint}?{queryString}");
                }
                else
                {
                    request = new HttpRequestMessage(HttpMethod.Post, endpoint)
                    {
                        Content = queryContent
                    };
                }
                request.Headers.TryAddWithoutValidation("User-Agent", BuildUserAgent());
                request.Headers.TryAddWithoutValidation("Accept", "application/json");
                response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable || (int)response.StatusCode >= 500)
                {
                    var delay = RetryDelay(response, attempt);
                    response.Dispose();
                    pacer.Postpone(delay);
                    if (attempt == maximumAttempts - 1)
                        throw new HttpRequestException("Wikimedia sta limitando temporaneamente le richieste.", null, HttpStatusCode.TooManyRequests);
                    await Task.Delay(delay, cancellationToken);
                    continue;
                }

                response.EnsureSuccessStatusCode();
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
                using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
                var root = document.RootElement;
                if (root.TryGetProperty("error", out var errorElement))
                {
                    var code = GetString(errorElement, "code");
                    if (string.Equals(code, "maxlag", StringComparison.OrdinalIgnoreCase) && attempt < maximumAttempts - 1)
                    {
                        var delay = RetryDelay(response, attempt);
                        pacer.Postpone(delay);
                        values.Remove("maxlag");
                        await Task.Delay(delay, cancellationToken);
                        continue;
                    }
                }
                return root.Clone();
            }
            catch (HttpRequestException) when (attempt < maximumAttempts - 1)
            {
                response?.Dispose();
                var delay = TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, attempt + 1)));
                pacer.Postpone(delay);
                await Task.Delay(delay, cancellationToken);
            }
        }
        throw new HttpRequestException("Wikimedia non ha risposto dopo diversi tentativi.");
    }

    private static TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        var delay = retryAfter?.Delta;
        if (delay is null && retryAfter?.Date is not null) delay = retryAfter.Date.Value - DateTimeOffset.UtcNow;
        delay ??= TimeSpan.FromSeconds(attempt switch { 0 => 5, 1 => 12, 2 => 30, _ => 60 });
        if (delay < TimeSpan.FromSeconds(2)) delay = TimeSpan.FromSeconds(2);
        if (delay > TimeSpan.FromSeconds(120)) delay = TimeSpan.FromSeconds(120);
        return delay.Value + TimeSpan.FromMilliseconds(Random.Shared.Next(150, 650));
    }

    private static string BuildUserAgent()
    {
        var email = Volatile.Read(ref _contactEmail);
        var version = typeof(HybridCommonsClient).Assembly.GetName().Version?.ToString(3) ?? "2.8.0";
        return SettingsStore.IsValidContactEmail(email)
            ? $"ArtUro/{version} (mailto:{email}; +https://github.com/ilankilank/ArtUro) .NET/{Environment.Version}"
            : $"ArtUro/{version} (+https://github.com/ilankilank/ArtUro) .NET/{Environment.Version}";
    }

    private static HttpClient CreateHttpClient() => new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(120)
    };

    private static string PlainText(string html) => string.IsNullOrWhiteSpace(html)
        ? string.Empty
        : Collapse(WebUtility.HtmlDecode(Tags.Replace(html, " ")));

    private static string DisplayTitle(string title)
    {
        var value = title.StartsWith("File:", StringComparison.OrdinalIgnoreCase) ? title[5..] : title;
        value = Path.GetFileNameWithoutExtension(value.Replace('_', ' '));
        return WebUtility.HtmlDecode(value).Trim();
    }

    private static string Collapse(string text) => Spaces.Replace(text ?? string.Empty, " ").Trim();

    private static string Normalize(string text)
    {
        var decomposed = Collapse(text).Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        }
        return Spaces.Replace(builder.ToString(), " ").Trim();
    }

    private static bool ContainsWord(string text, string word) =>
        Regex.IsMatch(text, $@"\b{Regex.Escape(word)}\b", RegexOptions.IgnoreCase);

    private static string GetMeta(JsonElement metadata, string name)
    {
        if (metadata.ValueKind != JsonValueKind.Object || !metadata.TryGetProperty(name, out var field) || !field.TryGetProperty("value", out var value)) return string.Empty;
        return value.GetString() ?? string.Empty;
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    private static int GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt32(out var number) ? number : 0;

    private static long GetLong(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.TryGetInt64(out var number) ? number : 0;

    internal sealed record DiscoveryCandidate(string Title)
    {
        public HashSet<string> Sources { get; init; } = new(StringComparer.Ordinal);
        public WikidataPainting? Painting { get; set; }
        [System.Text.Json.Serialization.JsonIgnore]
        public int Priority => Painting is not null ? 5
            : Sources.Any(source => source.StartsWith("trusted-category:", StringComparison.Ordinal) ||
                source.StartsWith("trusted-work-category:", StringComparison.Ordinal)) ? 4
            : Sources.Any(source => source.StartsWith("structured-creator:", StringComparison.Ordinal)) ? 3
            : Sources.Any(source => source.StartsWith("biography-category:", StringComparison.Ordinal)) ? 2
            : 1;

        public DiscoveryCandidate Copy() => this with { Sources = new HashSet<string>(Sources, StringComparer.Ordinal) };
    }

    internal sealed record WikidataPainting(string Qid, string File, string Title);
    internal sealed record CategoryCursor(string Title, int Depth, bool Trusted, string? ApiToken = null, string? ContinueToken = null);
    internal sealed record CategoryDiscovery(List<CategoryCursor> Pending, HashSet<string> Known)
    {
        public CategoryDiscovery Copy() => new([.. Pending], new HashSet<string>(Known, StringComparer.OrdinalIgnoreCase));
    }
    private sealed record TitleBatch(List<string> Titles, int? Continuation);
    private sealed record AttributionResult(int Confidence, string Evidence);
}

internal sealed record ArtistIdentity(string Qid, string Label, string Description, List<string> Aliases)
{
    public string QidOrFallback => string.IsNullOrWhiteSpace(Qid) ? "ricerca testuale" : Qid;
    public override string ToString() => string.IsNullOrWhiteSpace(Description)
        ? $"{Label}  ·  {QidOrFallback}"
        : $"{Label}  ·  {Description}  ·  {QidOrFallback}";
}

internal sealed record ArtworkResolution(
    string WorkTitle,
    string WorkQid,
    ArtistIdentity Creator,
    string Description,
    List<string> Aliases);



internal sealed record HybridSearchOutcome(
    List<Artwork> Artworks,
    bool FromCache,
    WikimediaSearchContinuation? Continuation,
    ArtistIdentity Identity,
    bool CompleteInventory,
    int CategoriesVisited,
    int SearchHits);

internal sealed record WikimediaSearchContinuation(
    List<HybridCommonsClient.DiscoveryCandidate> Pending,
    Dictionary<string, int> Processed,
    HybridCommonsClient.CategoryDiscovery Categories,
    string TextExpression,
    int? TextOffset,
    int? StructuredOffset);

internal sealed record SearchProgress(
    string Stage,
    int Candidates,
    int MetadataProcessed,
    List<Artwork>? Snapshot);
