using Microsoft.VisualBasic.FileIO;

namespace AtelierIndexDesktop;

internal static class MomaCatalog
{
    private const string DatasetUrl = "https://media.githubusercontent.com/media/MuseumofModernArt/collection/main/Artworks.csv";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private static List<MomaRow>? _rows;
    private static DateTime _loadedAt;
    private static string CatalogPath => Path.Combine(
        Environment.GetEnvironmentVariable("ARTURO_TEST_DATA_DIRECTORY") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtelierIndex"),
        "catalogs", "moma", "Artworks.csv");

    internal static bool HasLocalIndex => File.Exists(CatalogPath);

    internal static async Task PrepareIndexAsync(IProgress<SearchProgress>? progress, CancellationToken ct) =>
        _ = await EnsureIndexAsync(progress, ct, localOnly: false);

    public static async Task<MuseumSourcePage> SearchAsync(ArtistIdentity identity, string query, int page,
        IProgress<SearchProgress>? progress, CancellationToken ct, bool localOnly = false)
    {
        try
        {
            var rows = await EnsureIndexAsync(progress, ct, localOnly);
            return await Task.Run(() => SelectPage(rows, identity, query, page, ct), ct);
        }
        catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
        {
            throw new HttpRequestException("MoMA: download dell'indice scaduto. Riprovare con una connessione disponibile.", exception);
        }
    }

    internal static MuseumSourcePage SelectPage(List<MomaRow> rows, ArtistIdentity identity, string query, int page, CancellationToken ct)
    {
        var creators = new HashSet<string>(StringComparer.Ordinal);
        foreach (var creator in rows.Select(row => row.Artist).Distinct())
        {
            ct.ThrowIfCancellationRequested();
            if (ExpandedCatalogClient.MatchesCreator(identity, query, creator)) creators.Add(creator);
        }
        var matching = rows.Where(row => creators.Contains(row.Artist)).OrderBy(row => row.Id).ToList();
        const int pageSize = 500;
        var artworks = matching.Skip((page - 1) * pageSize).Take(pageSize).Select(row =>
            ExpandedCatalogClient.CatalogCard("MoMA", row.Title, row.Artist, row.Url, row.Kind,
                "MoMA Collection Data · Artist · " + row.Date + (row.Cataloged ? "" : " · scheda non curator-approved"),
                "Metadati CC0. Le immagini non sono incluse nella licenza del dataset.",
                "CC0 (solo metadati)", "https://github.com/MuseumofModernArt/collection") with
                { Confidence = row.Cataloged ? 94 : 86 }).ToList();
        return new(artworks, page * pageSize < matching.Count);
    }

    private static async Task<List<MomaRow>> EnsureIndexAsync(IProgress<SearchProgress>? progress, CancellationToken ct, bool localOnly)
    {
        await Gate.WaitAsync(ct);
        try
        {
            if (_rows is not null && DateTime.UtcNow - _loadedAt < TimeSpan.FromDays(30)) return _rows;
            var path = CatalogPath;
            var exists = File.Exists(path);
            if (localOnly && !exists) throw new IOException("Prepara l’indice MoMA per consultarlo.");
            var fresh = exists && (localOnly || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < TimeSpan.FromDays(30));
            if (!fresh)
            {
                progress?.Report(new SearchProgress("MoMA: download dell'indice ufficiale (~73 MB), conservato localmente…", 0, 0, null));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".partial";
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Get, DatasetUrl);
                    request.Headers.UserAgent.ParseAdd("ArtUro/2.6.0");
                    using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
                    response.EnsureSuccessStatusCode();
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(TimeSpan.FromMinutes(5));
                    await using (var stream = await response.Content.ReadAsStreamAsync(timeout.Token))
                    await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                    {
                        var buffer = new byte[65536];
                        long total = 0;
                        int read;
                        while ((read = await stream.ReadAsync(buffer, timeout.Token)) != 0)
                        {
                            total += read;
                            if (total > 200_000_000) throw new InvalidDataException("MoMA: indice oltre il limite previsto (200 MB)");
                            await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
                        }
                    }
                    var parsed = await Task.Run(() => ReadFile(temporary, ct), ct);
                    if (parsed.Count == 0) throw new InvalidDataException("MoMA: indice vuoto, copia precedente conservata");
                    File.Move(temporary, path, true);
                    _rows = parsed;
                }
                catch (Exception exception) when (!ct.IsCancellationRequested && File.Exists(path) &&
                    exception is HttpRequestException or IOException or OperationCanceledException)
                {
                    progress?.Report(new SearchProgress("MoMA: aggiornamento non disponibile; uso la copia locale precedente.", 0, 0, null));
                    _rows = await Task.Run(() => ReadFile(path, ct), ct);
                }
                finally
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
            }
            else _rows = await Task.Run(() => ReadFile(path, ct), ct);
            _loadedAt = DateTime.UtcNow;
            progress?.Report(new SearchProgress($"MoMA: {_rows!.Count:N0} schede con link ufficiale nell'indice locale", 0, 0, null));
            return _rows!;
        }
        finally { Gate.Release(); }
    }

    private static List<MomaRow> ReadFile(string path, CancellationToken ct)
    {
        using var reader = new StreamReader(path);
        return Parse(reader, ct);
    }

    internal static List<MomaRow> Parse(TextReader input, CancellationToken ct)
    {
        using var parser = new TextFieldParser(input) { TextFieldType = FieldType.Delimited, HasFieldsEnclosedInQuotes = true };
        parser.SetDelimiters(",");
        var headers = parser.ReadFields() ?? throw new InvalidDataException("MoMA: intestazione mancante");
        var indices = headers.Select((name, index) => (name: name.TrimStart('\uFEFF'), index)).ToDictionary(item => item.name, item => item.index);
        foreach (var required in new[] { "Title", "Artist", "ObjectID", "URL", "Classification", "Date", "Cataloged" })
            if (!indices.ContainsKey(required)) throw new InvalidDataException("MoMA: colonna mancante: " + required);
        var rows = new List<MomaRow>();
        while (!parser.EndOfData)
        {
            ct.ThrowIfCancellationRequested();
            var fields = parser.ReadFields();
            if (fields is null) continue;
            if (fields.Length != headers.Length) throw new InvalidDataException("MoMA: riga incompleta");
            string Field(string name) => fields[indices[name]];
            // ImageURL is deliberately not consumed: metadata CC0 does not license images.
            var url = Field("URL");
            if (!int.TryParse(Field("ObjectID"), out var id) || !ExpandedCatalogClient.IsHost(url, "www.moma.org") ||
                string.IsNullOrWhiteSpace(Field("Artist"))) continue;
            rows.Add(new(id, Field("Title"), Field("Artist"), url, Field("Classification"), Field("Date"), Field("Cataloged") == "Y"));
        }
        return rows;
    }
}

internal sealed record MomaRow(int Id, string Title, string Artist, string Url, string Kind, string Date, bool Cataloged);
