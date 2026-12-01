using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AtelierIndexDesktop;

internal static class ArchiveOrgComicClient
{
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly RequestPacer Pacer = new(TimeSpan.FromMilliseconds(250));
    private const int PageSize = 100;

    public static async Task<MuseumSourcePage> SearchAsync(
        ArtistIdentity identity,
        string query,
        int page,
        CancellationToken cancellationToken,
        string? workQuery = null)
    {
        try
        {
            var names = CollectArtistNames(identity, query);
            if (names.Count == 0 && string.IsNullOrWhiteSpace(workQuery)) return new([], false);

            var queryTerms = BuildArchiveQuery(names, workQuery);
            var url = $"https://archive.org/advancedsearch.php?q={Uri.EscapeDataString(queryTerms)}&fl[]=identifier,title,creator,year,mediatype,description,downloads&sort[]=downloads+desc&rows={PageSize}&page={page}&output=json";

            await Pacer.WaitAsync(cancellationToken);

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", "ArtUro/2.6.0 (arturo@example.com) Avalonia/11.2.5 .NET/9.0");
            request.Headers.TryAddWithoutValidation("Accept", "application/json");

            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode) return new([], false);

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

            if (!doc.RootElement.TryGetProperty("response", out var respElement)) return new([], false);

            var total = respElement.TryGetProperty("numFound", out var nf) && nf.TryGetInt32(out var t) ? t : 0;
            var results = new List<Artwork>();

            if (respElement.TryGetProperty("docs", out var docs) && docs.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in docs.EnumerateArray())
                {
                    var identifier = GetString(item, "identifier");
                    if (string.IsNullOrWhiteSpace(identifier)) continue;

                    var title = GetString(item, "title");
                    if (string.IsNullOrWhiteSpace(title)) title = identifier;

                    var creator = GetStringOrArray(item, "creator");
                    var year = GetString(item, "year");
                    var description = GetString(item, "description");

                    // Verifica corrispondenza con uno dei nomi dell'autore o dell'opera
                    if (names.Count > 0)
                    {
                        if (!MatchesArtist(names, creator, title, description)) continue;
                    }
                    else if (!string.IsNullOrWhiteSpace(workQuery))
                    {
                        var normWork = Normalize(workQuery);
                        if (normWork.Length >= 2)
                        {
                            var inTitle = !string.IsNullOrWhiteSpace(title) && Normalize(title).Contains(normWork, StringComparison.Ordinal);
                            var inDesc = !string.IsNullOrWhiteSpace(description) && Normalize(description).Contains(normWork, StringComparison.Ordinal);
                            if (!inTitle && !inDesc) continue;
                        }
                    }

                    var stableId = StableId($"archive.org:{identifier}");
                    var previewUrl = $"https://archive.org/services/img/{identifier}";
                    var highResCoverUrl = $"https://archive.org/download/{identifier}/page/n0.jpg";
                    var sourceDetailsUrl = $"https://archive.org/details/{identifier}";

                    var displayArtist = !string.IsNullOrWhiteSpace(creator)
                        ? creator
                        : (!string.IsNullOrWhiteSpace(identity.Label) ? identity.Label : "Internet Archive");
                    var displayTitle = CleanTitle(title);
                    if (!string.IsNullOrWhiteSpace(year) && !displayTitle.Contains(year, StringComparison.Ordinal))
                    {
                        displayTitle += $" ({year})";
                    }

                    var artwork = new Artwork(
                        Id: stableId,
                        Title: displayTitle,
                        Artist: displayArtist,
                        OriginalUrl: highResCoverUrl,
                        PreviewUrl: previewUrl,
                        SourceUrl: sourceDetailsUrl,
                        Width: 1450,
                        Height: 1920,
                        Bytes: 0,
                        Mime: "image/jpeg",
                        License: "Consultazione archivistica · Albo completo",
                        Confidence: 96,
                        AttributionEvidence: $"Internet Archive · Identificatore: {identifier}",
                        DiscoverySources: $"archive.org:{identifier}",
                        Provider: "Internet Archive (Fumetti & BD)",
                        OriginalStatus: "Copertina HD · Albo completo disponibile",
                        Access: ArtworkAccess.Downloadable,
                        RightsNote: "Albo sfogliabile ad alta risoluzione su Internet Archive",
                        Kind: "Albo"
                    );

                    results.Add(artwork);
                }
            }

            var hasMore = page * PageSize < total;
            return new(results, hasMore);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return new([], false);
        }
    }

    private static List<string> CollectArtistNames(ArtistIdentity identity, string query)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(identity.Label)) names.Add(identity.Label.Trim());
        if (!string.IsNullOrWhiteSpace(query)) names.Add(query.Trim());

        foreach (var alias in identity.Aliases)
        {
            if (string.IsNullOrWhiteSpace(alias)) continue;
            var clean = alias.Trim();
            // Escludi alias troppo brevi o generici (es. iniziali singole)
            if (clean.Length >= 3) names.Add(clean);
        }

        return names.ToList();
    }

    private static string BuildArchiveQuery(List<string> names, string? workQuery)
    {
        if (names.Count == 0)
        {
            var escapedWork = (workQuery ?? string.Empty).Replace("\"", " ").Trim();
            return $"(\"{escapedWork}\" OR title:(\"{escapedWork}\")) AND mediatype:(image OR texts)";
        }

        var creatorClauses = new List<string>();
        var topicClauses = new List<string>();

        foreach (var name in names)
        {
            var escaped = name.Replace("\"", " ").Trim();
            if (string.IsNullOrWhiteSpace(escaped)) continue;

            creatorClauses.Add($"creator:(\"{escaped}\")");
            topicClauses.Add($"\"{escaped}\"");
        }

        var creatorPart = string.Join(" OR ", creatorClauses);
        var topicPart = string.Join(" OR ", topicClauses);

        // Combina: o è nel campo creator, oppure è menzionato insieme a parole chiave di fumetto/illustrazione/rivista
        var query = $"({creatorPart} OR (({topicPart}) AND (comic OR comics OR \"bande dessinee\" OR fumetti OR fumetto OR manga OR graphic OR illustration OR magazine OR rivista))) AND mediatype:(image OR texts)";

        if (!string.IsNullOrWhiteSpace(workQuery))
        {
            var escapedWork = workQuery.Replace("\"", " ").Trim();
            if (!string.IsNullOrWhiteSpace(escapedWork))
            {
                query += $" AND (\"{escapedWork}\")";
            }
        }

        return query;
    }

    private static bool MatchesArtist(List<string> names, string creator, string title, string description)
    {
        foreach (var name in names)
        {
            var normalizedName = Normalize(name);
            if (normalizedName.Length < 3) continue;

            if (!string.IsNullOrWhiteSpace(creator) && Normalize(creator).Contains(normalizedName, StringComparison.Ordinal))
                return true;

            if (!string.IsNullOrWhiteSpace(title) && Normalize(title).Contains(normalizedName, StringComparison.Ordinal))
                return true;

            if (!string.IsNullOrWhiteSpace(description) && Normalize(description).Contains(normalizedName, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private static string Normalize(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var decomposed = text.Trim().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    private static string CleanTitle(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Albo / Documento senza titolo";
        var clean = Regex.Replace(raw, @"\s+", " ").Trim();
        // Rimuovi eventuali suffissi tipo _lux73 o [ita/fra] se presenti alla fine
        clean = Regex.Replace(clean, @"\s*\[.*?\]\s*$", "");
        clean = WebUtility.HtmlDecode(clean).Trim();
        return string.IsNullOrWhiteSpace(clean) ? raw : clean;
    }

    private static int StableId(string key)
    {
        unchecked
        {
            var hash = 23;
            foreach (var c in key) hash = hash * 31 + c;
            return Math.Abs(hash == int.MinValue ? 0 : hash);
        }
    }

    private static string GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? string.Empty
            : string.Empty;

    private static string GetStringOrArray(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var prop)) return string.Empty;
        if (prop.ValueKind == JsonValueKind.String) return prop.GetString() ?? string.Empty;
        if (prop.ValueKind == JsonValueKind.Array)
        {
            var items = new List<string>();
            foreach (var item in prop.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
                    items.Add(item.GetString()!.Trim());
            }
            return string.Join(", ", items);
        }
        return string.Empty;
    }

    private static HttpClient CreateHttpClient() => new(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromSeconds(30)
    };
}
