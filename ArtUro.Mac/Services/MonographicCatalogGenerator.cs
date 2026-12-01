using System.Globalization;
using System.Text;
using AtelierIndexDesktop.Collection.Services;

namespace AtelierIndexDesktop.Services;

internal static class MonographicCatalogGenerator
{
    public static string GenerateCatalog(
        string artistName,
        string artistFolder,
        IReadOnlyList<(Artwork Artwork, string StatusReason, string? LocalFilePath)> items,
        DateTimeOffset timestamp)
    {
        var cleanArtist = MarkdownLibraryParser.ToTitleCase(artistName);
        var sb = new StringBuilder();

        sb.AppendLine($"# CATALOGO GENERALE DELLE OPERE: {cleanArtist.ToUpperInvariant()}");
        sb.AppendLine($"*Archivio digitale ad alta risoluzione e catalogo monografico generato da ArtUro*  ");
        sb.AppendLine($"*Compilato il {timestamp.LocalDateTime:dd/MM/yyyy HH:mm}*");
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();

        // Classificazione Curation per ciascun item
        var classified = items.Select(i => (
            Item: i,
            Category: ArtworkCurationClassifier.Classify(i.Artwork.Title, i.Artwork.Provider)
        )).ToList();

        var masterpieces = classified.Where(c => c.Category == ArtworkCurationCategory.Masterpiece).Select(c => c.Item).ToList();
        var sketches = classified.Where(c => c.Category == ArtworkCurationCategory.StudyOrSketch).Select(c => c.Item).ToList();
        var documentary = classified.Where(c => c.Category == ArtworkCurationCategory.DocumentaryPhoto).Select(c => c.Item).ToList();

        // Prospetto Statistico
        var providers = items
            .GroupBy(i => i.Artwork.Provider)
            .OrderByDescending(g => g.Count())
            .ToList();

        var withFile = items.Count(i => !string.IsNullOrWhiteSpace(i.LocalFilePath) && File.Exists(i.LocalFilePath));
        var highRes = items.Count(i => Math.Max(i.Artwork.Width, i.Artwork.Height) >= 2000);

        sb.AppendLine("## 1. Prospetto e Dati Statistici");
        sb.AppendLine($"- **Autore**: {cleanArtist}");
        sb.AppendLine($"- **Cartella Archivio Locale**: `{artistFolder}`");
        sb.AppendLine($"- **Totale Opere Censite nel Repertorio**: **{items.Count:N0}**");
        sb.AppendLine($"- **Opere Disponibili su Disco**: **{withFile:N0}** (di cui **{highRes:N0}** in alta risoluzione $\\ge 2.000\\text{{ px}}$)");
        sb.AppendLine($"- **Classificazione Tipologica del Repertorio**:");
        sb.AppendLine($"  - 🎨 **Opere e Dipinti Principali**: **{masterpieces.Count:N0}** schede");
        sb.AppendLine($"  - ✏️ **Studi Preparatori, Bozzetti e Disegni**: **{sketches.Count:N0}** schede");
        sb.AppendLine($"  - 📷 **Foto Documentarie, Ritratti e Archivi (da vagliare)**: **{documentary.Count:N0}** schede");
        sb.AppendLine($"- **Banche Dati e Musei di Provenienza**:");
        foreach (var p in providers)
        {
            sb.AppendLine($"  - **{p.Key}**: {p.Count():N0} opere");
        }
        sb.AppendLine();
        sb.AppendLine("---");
        sb.AppendLine();

        int globalIndex = 1;

        // Sezione 2: Opere e Dipinti Principali
        sb.AppendLine($"## 2. Opere e Dipinti Principali ({masterpieces.Count:N0})");
        sb.AppendLine();
        if (masterpieces.Count == 0)
        {
            sb.AppendLine("*Nessun dipinto o opera principale censita separatamente.*");
            sb.AppendLine();
        }
        else
        {
            globalIndex = AppendSection(sb, masterpieces, globalIndex);
        }

        // Sezione 3: Studi, Bozzetti e Disegni
        if (sketches.Count > 0)
        {
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine($"## 3. Studi Preparatori, Bozzetti e Disegni ({sketches.Count:N0})");
            sb.AppendLine();
            globalIndex = AppendSection(sb, sketches, globalIndex);
        }

        // Sezione 4: Fotografie Documentarie e Materiale d'Archivio (Da vagliare)
        if (documentary.Count > 0)
        {
            sb.AppendLine("---");
            sb.AppendLine();
            sb.AppendLine($"## 4. Fotografie Documentarie, Ritratti e Materiale d'Archivio ({documentary.Count:N0})");
            sb.AppendLine();
            sb.AppendLine("> ⚠️ **Materiale d'archivio da vagliare**: Questa sezione include fotografie d'epoca dell'artista, atelier, monumenti o firme. Puoi esaminarli ed eventualmente rimuoverli o conservarli nella Raccolta usando il filtro smart *«Da vagliare (foto/schizzi)»*.");
            sb.AppendLine();
            globalIndex = AppendSection(sb, documentary, globalIndex);
        }

        sb.AppendLine("---");
        sb.AppendLine($"*Catalogo ragionato prodotto automaticamente con ArtUro {ProductInfo.VersionBadge} · {DateTime.Now.Year}*");

        var safeArtistFile = SafeFileName(cleanArtist);
        var targetCatalogPath = Path.Combine(artistFolder, $"Catalogo_{safeArtistFile}.md");

        try
        {
            Directory.CreateDirectory(artistFolder);
            File.WriteAllText(targetCatalogPath, sb.ToString(), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"Errore nel salvataggio del catalogo monografico: {ex.Message}");
        }

        return targetCatalogPath;
    }

    private static int AppendSection(
        StringBuilder sb,
        IReadOnlyList<(Artwork Artwork, string StatusReason, string? LocalFilePath)> list,
        int startIndex)
    {
        var sorted = list
            .OrderBy(i => i.Artwork.Title, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var index = startIndex;
        foreach (var (art, status, localPath) in sorted)
        {
            sb.AppendLine($"### {index}. {art.Title}");
            if (!string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath))
            {
                var relName = Path.GetFileName(localPath);
                sb.AppendLine($"![{art.Title}](./{relName})");
                sb.AppendLine();
            }

            sb.AppendLine($"- **Risoluzione Digitale**: {art.Width:N0} × {art.Height:N0} px ({art.Megapixels:0.0} MP)");
            sb.AppendLine($"- **Fonte Conservatrice / Archivio**: {art.Provider}");
            if (!string.IsNullOrWhiteSpace(art.SourceUrl))
            {
                sb.AppendLine($"- **Scheda Ufficiale Online**: [{art.Provider}]({art.SourceUrl})");
            }
            if (!string.IsNullOrWhiteSpace(art.License))
            {
                sb.AppendLine($"- **Licenza d'Uso**: {art.License}");
            }
            if (!string.IsNullOrWhiteSpace(status))
            {
                sb.AppendLine($"- **Stato Acquisizione**: {status}");
            }
            if (!string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath))
            {
                var fi = new FileInfo(localPath);
                var sizeMb = fi.Length / (1024.0 * 1024.0);
                sb.AppendLine($"- **File Locale**: `{Path.GetFileName(localPath)}` ({sizeMb:F2} MB)");
            }
            sb.AppendLine();
            index++;
        }

        return index;
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var clean = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        return clean.Replace(' ', '_').Trim('_');
    }
}
