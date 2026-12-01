using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AtelierIndexDesktop.Services;

public sealed record MonographInfo(
    string Title,
    string RelativePath,
    string ArtistName);

public static class LibraryMonographLookup
{
    private static readonly object _lock = new();
    private static List<MonographInfo>? _cachedMonographs;

    public static MonographInfo? FindMonograph(string? artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return null;

        var stripped = StripDatesAndAnnotations(artist);
        var cleanArtist = NormalizeKey(stripped);
        if (cleanArtist.Length < 2) return null;

        EnsureLoaded();

        lock (_lock)
        {
            if (_cachedMonographs == null || _cachedMonographs.Count == 0) return null;

            // 1. Corrispondenza esatta sulla chiave dell'artista
            var exact = _cachedMonographs.FirstOrDefault(m => NormalizeKey(m.ArtistName) == cleanArtist);
            if (exact != null) return exact;

            // Inversione "Cognome, Nome" se presente la virgola
            if (artist.Contains(','))
            {
                var parts = artist.Split(',', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2)
                {
                    var reversed = NormalizeKey(StripDatesAndAnnotations(parts[1] + " " + parts[0]));
                    var revMatch = _cachedMonographs.FirstOrDefault(m => NormalizeKey(m.ArtistName) == reversed);
                    if (revMatch != null) return revMatch;
                }
            }

            // 2. Corrispondenza se l'artista della scheda contiene la chiave della monografia o viceversa
            var partial = _cachedMonographs.FirstOrDefault(m =>
            {
                var mKey = NormalizeKey(m.ArtistName);
                return cleanArtist.Contains(mKey, StringComparison.Ordinal) || mKey.Contains(cleanArtist, StringComparison.Ordinal);
            });
            if (partial != null) return partial;

            // 3. Corrispondenza su cognome / parole significative (es. "Klimt", "Khnopff", "Moreau", "Vrubel")
            var words = cleanArtist.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            foreach (var w in words.Where(w => w.Length >= 4))
            {
                var byWord = _cachedMonographs.FirstOrDefault(m =>
                {
                    var mWords = NormalizeKey(m.ArtistName).Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    return mWords.Contains(w, StringComparer.Ordinal);
                });
                if (byWord != null) return byWord;
            }

            return null;
        }
    }

    public static string StripDatesAndAnnotations(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var withoutParens = Regex.Replace(text, @"\([^\)]*\)", " ");
        var withoutDates = Regex.Replace(withoutParens, @"\b(ca\.?|circa)?\s*\d{3,4}\s*[-–/]\s*\d{3,4}\b", " ");
        return withoutDates.Trim();
    }

    public static void Invalidate()
    {
        lock (_lock)
        {
            _cachedMonographs = null;
        }
    }

    private static void EnsureLoaded()
    {
        lock (_lock)
        {
            if (_cachedMonographs != null) return;

            var list = new List<MonographInfo>();
            var prefs = UiPreferencesStore.Load();
            var libraryPath = UiPreferencesStore.ResolveLibraryPath(prefs);

            if (!string.IsNullOrWhiteSpace(libraryPath) && Directory.Exists(libraryPath))
            {
                var monographsDir = Path.Combine(libraryPath, "02_Monografie_Artisti");
                if (Directory.Exists(monographsDir))
                {
                    foreach (var file in Directory.EnumerateFiles(monographsDir, "*.md", SearchOption.AllDirectories))
                    {
                        var fileName = Path.GetFileNameWithoutExtension(file);
                        var rel = Path.GetRelativePath(libraryPath, file).Replace('\\', '/');

                        // Cerca prima il titolo H1 nel file se presente
                        string inferredArtist = string.Empty;
                        try
                        {
                            var firstLine = File.ReadLines(file).FirstOrDefault(l => l.StartsWith('#'));
                            if (!string.IsNullOrWhiteSpace(firstLine))
                            {
                                var heading = firstLine.TrimStart('#', ' ').Trim();
                                if (MarkdownLibraryParser.TryInferArtistHeading(heading, out var artistFromHeading))
                                {
                                    inferredArtist = artistFromHeading;
                                }
                            }
                        }
                        catch { }

                        // Fallback estrazione da nome file
                        if (string.IsNullOrWhiteSpace(inferredArtist))
                        {
                            inferredArtist = ExtractArtistFromFileName(fileName);
                        }
                        var docTitle = CleanTitle(fileName);

                        list.Add(new MonographInfo(docTitle, rel, inferredArtist));
                    }
                }
            }

            _cachedMonographs = list;
        }
    }

    private static string ExtractArtistFromFileName(string fileName)
    {
        var clean = fileName.Replace('_', ' ');
        // Tronca prima di espressioni come "guida completa", "oro eros", "romanticismo", "simbolismo", ecc.
        var markers = new[]
        {
            " guida", " saggio", " studio", " epopea", " oro eros", " isola morti", " linea ideale",
            " sinestesia", " preraffaelliti", " estetismo", " chiaroscuro", " cavalleria", " peccato",
            " demone", " fortuna critica", " frontiera", " luce ombra", " trionfo barocco", " classicismo",
            " giardino delizie", " festa rococo", " silenzio", " enigma", " scenografia", " affresco", " mistica",
            " colore furore", " pitture nere", " visione monumentale", " incubo sublime", " verita",
            " sublime apocalittico", " immaginazione", " luce vortice", " art nouveau"
        };

        var minIdx = clean.Length;
        foreach (var m in markers)
        {
            var idx = clean.IndexOf(m, StringComparison.OrdinalIgnoreCase);
            if (idx > 0 && idx < minIdx) minIdx = idx;
        }

        var candidate = clean[..minIdx].Trim();
        return MarkdownLibraryParser.ToTitleCase(candidate);
    }

    private static string CleanTitle(string fileName)
    {
        var words = fileName.Replace('_', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var cleanWords = words.Where(w => !string.Equals(w, "guida", StringComparison.OrdinalIgnoreCase) &&
                                          !string.Equals(w, "completa", StringComparison.OrdinalIgnoreCase));
        return MarkdownLibraryParser.ToTitleCase(string.Join(" ", cleanWords));
    }

    private static string NormalizeKey(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var normalized = text.Trim().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var c in normalized)
        {
            var uc = CharUnicodeInfo.GetUnicodeCategory(c);
            if (uc != UnicodeCategory.NonSpacingMark && (char.IsLetterOrDigit(c) || char.IsWhiteSpace(c)))
                sb.Append(char.ToLowerInvariant(c));
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }
}
