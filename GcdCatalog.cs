using System.Collections.Concurrent;
using System.Text.Json;

namespace AtelierIndexDesktop;

internal static class GcdCatalog
{
    private const int IssuesPerPage = 10;
    private static readonly ConcurrentDictionary<string, (DateTime Date, List<string> Issues)> SeriesCache = new();
    private static readonly (string Field, string Label)[] Roles =
        [("pencils", "disegni"), ("inks", "chine"), ("colors", "colori"), ("script", "sceneggiatura"), ("letters", "lettering")];

    public static async Task<MuseumSourcePage> SearchAsync(ArtistIdentity identity, string query, string seriesTitle, int page,
        IProgress<SearchProgress>? progress, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(seriesTitle))
            throw new InvalidOperationException("GCD richiede il titolo della serie nel campo Opera / serie (es. Blueberry).");
        var key = seriesTitle.Trim();
        if (!SeriesCache.TryGetValue(key, out var cached) || DateTime.UtcNow - cached.Date > TimeSpan.FromHours(1))
        {
            var series = new List<JsonElement>();
            var url = "https://www.comics.org/api/series/name/" + Uri.EscapeDataString(key) + "/?format=json";
            for (var discoveryPage = 1; ; discoveryPage++)
            {
                var root = await ExpandedCatalogClient.GetJsonAsync(url, ExpandedCatalogClient.GcdPacer, ct);
                series.AddRange(ExpandedCatalogClient.Array(root, "results").Select(item => item.Clone()));
                var next = ExpandedCatalogClient.Text(root, "next");
                if (string.IsNullOrWhiteSpace(next)) break;
                if (discoveryPage >= 10) throw new InvalidOperationException("GCD: troppe serie. Specificare un titolo più preciso.");
                if (!IsApiUrl(next)) throw new InvalidDataException("GCD: link di paginazione inatteso");
                url = next;
            }
            var issues = series.OrderBy(item => ExpandedCatalogClient.Normalize(ExpandedCatalogClient.Text(item, "name")) == ExpandedCatalogClient.Normalize(key) ? 0 : 1)
                // Original/earlier series first; prioritizing Italian editions hid credited originals
                // behind sparsely indexed translations in the first page.
                .ThenBy(item => ExpandedCatalogClient.Number(item, "year_began") > 0 ? ExpandedCatalogClient.Number(item, "year_began") : int.MaxValue)
                .ThenBy(item => ExpandedCatalogClient.Text(item, "api_url"), StringComparer.Ordinal)
                .SelectMany(item => ExpandedCatalogClient.Array(item, "active_issues"))
                .Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()!)
                .Where(IsIssueUrl).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            cached = (DateTime.UtcNow, issues);
            // Bounded in-memory discovery cache; search outcomes have the usual persistent cache.
            if (SeriesCache.Count > 20) SeriesCache.Clear();
            SeriesCache[key] = cached;
        }
        var results = new List<Artwork>();
        var selected = cached.Issues.Skip((page - 1) * IssuesPerPage).Take(IssuesPerPage).ToList();
        for (var index = 0; index < selected.Count; index++)
        {
            progress?.Report(new SearchProgress($"GCD: verifica crediti {(page - 1) * IssuesPerPage + index + 1}/{cached.Issues.Count} albi; autore {query}", 0, 0, null));
            var root = await ExpandedCatalogClient.GetJsonAsync(selected[index], ExpandedCatalogClient.GcdPacer, ct);
            var artwork = ParseIssue(root, selected[index], identity, query);
            if (artwork is not null) results.Add(artwork);
        }
        return new(results, page * IssuesPerPage < cached.Issues.Count);
    }

    internal static Artwork? ParseIssue(JsonElement root, string apiUrl, ArtistIdentity identity, string query)
    {
        if (!IsIssueUrl(apiUrl)) return null;
        var evidence = new List<string>();
        var creators = new HashSet<string>();
        foreach (var story in ExpandedCatalogClient.Array(root, "story_set"))
        {
            foreach (var role in Roles)
            {
                var credit = ExpandedCatalogClient.Text(story, role.Field);
                if (!ExpandedCatalogClient.MatchesCreator(identity, query, credit)) continue;
                creators.Add(credit);
                var type = ExpandedCatalogClient.Text(story, "type");
                evidence.Add($"{type} · {role.Label}: {credit}");
            }
        }
        if (evidence.Count == 0) return null;
        var id = new Uri(apiUrl).AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)[2];
        var title = ExpandedCatalogClient.Text(root, "series_name") + " · " + ExpandedCatalogClient.Text(root, "descriptor");
        if (string.IsNullOrWhiteSpace(title.Replace("·", ""))) title = "Albo GCD " + id;
        return ExpandedCatalogClient.CatalogCard("Grand Comics Database", title, string.Join("; ", creators),
            "https://www.comics.org/issue/" + id + "/", "Albo / crediti fumetto",
            string.Join(" | ", evidence.Distinct()) + " · " + ExpandedCatalogClient.Text(root, "publication_date"),
            "Crediti GCD: l'autore può lavorare alle storie interne, non alla copertina. Immagini non distribuite.",
            "Consultare condizioni e attribuzioni GCD", "https://www.comics.org/") with { Confidence = 90 };
    }

    private static bool IsApiUrl(string url) => ExpandedCatalogClient.IsHost(url, "www.comics.org") &&
        new Uri(url).AbsolutePath.StartsWith("/api/series/", StringComparison.Ordinal);

    private static bool IsIssueUrl(string url) => ExpandedCatalogClient.IsHost(url, "www.comics.org") &&
        System.Text.RegularExpressions.Regex.IsMatch(new Uri(url).AbsolutePath, @"^/api/issue/\d+/$");
}
