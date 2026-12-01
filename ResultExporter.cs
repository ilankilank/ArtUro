using System.Globalization;
using System.Text;
using System.Text.Json;

namespace AtelierIndexDesktop;

internal static class ResultExporter
{
    private static readonly string[] CsvHeaders =
    [
        "Titolo", "Autore", "Fonte", "Larghezza", "Altezza", "Megapixel",
        "Formato", "Licenza", "URL licenza", "Affidabilità", "Stato originale",
        "URL originale", "Scheda fonte", "Conferma attribuzione", "Percorso di scoperta",
        "Accesso", "Scaricabile", "Nota diritti", "Tipo scheda"
    ];

    public static async Task ExportAsync(
        string destination,
        string query,
        ArtistIdentity? identity,
        IEnumerable<Artwork> artworks,
        CancellationToken cancellationToken = default)
    {
        var rows = artworks.Select(ToRow).ToList();
        if (Path.GetExtension(destination).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            var document = new ResultExportDocument(
                "ArtUro",
                "2.6.0",
                DateTimeOffset.Now,
                query,
                identity?.Qid ?? string.Empty,
                identity?.Label ?? query,
                rows.Count,
                rows);
            await using var stream = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, 65_536, true);
            await JsonSerializer.SerializeAsync(stream, document, new JsonSerializerOptions { WriteIndented = true }, cancellationToken);
            return;
        }

        var builder = new StringBuilder();
        builder.AppendLine(string.Join(';', CsvHeaders.Select(EscapeCsv)));
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            builder.AppendLine(string.Join(';', new[]
            {
                row.Title,
                row.Artist,
                row.Provider,
                row.Width.ToString(CultureInfo.InvariantCulture),
                row.Height.ToString(CultureInfo.InvariantCulture),
                row.Megapixels.ToString("0.###", CultureInfo.InvariantCulture),
                row.Mime,
                row.License,
                row.LicenseUrl,
                row.Confidence.ToString(CultureInfo.InvariantCulture),
                row.OriginalStatus,
                row.OriginalUrl,
                row.SourceUrl,
                row.AttributionEvidence,
                row.DiscoverySources,
                row.Access,
                row.CanDownload ? "Sì" : "No",
                row.RightsNote,
                row.Kind
            }.Select(EscapeCsv)));
        }
        await File.WriteAllTextAsync(destination, builder.ToString(), new UTF8Encoding(true), cancellationToken);
    }

    private static ResultExportRow ToRow(Artwork artwork) => new(
        artwork.Title,
        artwork.Artist,
        artwork.Provider,
        artwork.Width,
        artwork.Height,
        artwork.Megapixels,
        artwork.Mime,
        artwork.License,
        artwork.LicenseUrl,
        artwork.Confidence,
        artwork.OriginalStatus,
        artwork.OriginalUrl,
        artwork.PreviewUrl,
        artwork.SourceUrl,
        artwork.AttributionEvidence,
        artwork.DiscoverySources,
        artwork.AccessLabel,
        artwork.CanDownload,
        artwork.RightsNote,
        artwork.Kind);

    private static string EscapeCsv(string? value)
    {
        value ??= string.Empty;
        return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }
}

internal sealed record ResultExportDocument(
    string Application,
    string Version,
    DateTimeOffset ExportedAt,
    string Query,
    string ArtistQid,
    string ArtistLabel,
    int ResultCount,
    IReadOnlyList<ResultExportRow> Results);

internal sealed record ResultExportRow(
    string Title,
    string Artist,
    string Provider,
    int Width,
    int Height,
    double Megapixels,
    string Mime,
    string License,
    string LicenseUrl,
    int Confidence,
    string OriginalStatus,
    string OriginalUrl,
    string PreviewUrl,
    string SourceUrl,
    string AttributionEvidence,
    string DiscoverySources,
    string Access,
    bool CanDownload,
    string RightsNote,
    string Kind);
