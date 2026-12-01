using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace AtelierIndexDesktop;

internal sealed record MarkdownSection(
    int Level,
    string Heading,
    string HeadingPath,
    int StartLine,
    string Text,
    string NormalizedText);

internal sealed record MarkdownDocument(
    string Path,
    string RelativePath,
    string Title,
    DateTime LastWriteTime,
    string Markdown,
    string PlainText,
    string NormalizedText,
    IReadOnlyList<MarkdownSection> Sections)
{
    public override string ToString() => Title;
}

internal sealed record LibrarySearchResult(
    MarkdownDocument Document,
    MarkdownSection Section,
    string Snippet,
    int Score);

internal enum LibraryTransferKind { Artist, Work }

internal sealed record LibraryTransfer(LibraryTransferKind Kind, string Artist, string WorkTitle = "");

internal sealed record MarkdownSearchField(
    LibraryTransferKind Kind,
    string Value,
    int ValueStart,
    int ValueLength);

internal static partial class MarkdownLibraryParser
{
    [GeneratedRegex(@"^(?<level>#{1,6})\s+(?<title>.+?)\s*#*\s*$", RegexOptions.Compiled)]
    private static partial Regex HeadingPattern();

    [GeneratedRegex(@"!?(?:\[(?<label>[^\]]+)\])\((?<target>[^)]+)\)", RegexOptions.Compiled)]
    private static partial Regex LinkPattern();

    [GeneratedRegex(@"[`*_~]+", RegexOptions.Compiled)]
    private static partial Regex DecorationPattern();

    [GeneratedRegex(@"<[^>]+>", RegexOptions.Compiled)]
    private static partial Regex HtmlPattern();

    [GeneratedRegex(@"\s+", RegexOptions.Compiled)]
    private static partial Regex SpacesPattern();

    [GeneratedRegex(@"^(?:\s*[|│┃║]\s*)?(?:[-+]\s+)?(?:\*\*)?(?<key>OPERA|TITOL[OI](?:[ \t]+[^:*|│┃║\r\n]{1,60})?|TITLE|AUTORE(?:\s*/\s*STUDIO)?|ARTISTA|ARTIST)(?:\*\*)?\s*:\s*", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex SearchFieldPattern();

    [GeneratedRegex(@"^(?<name>[\p{L}][\p{L}\p{M}.'’\- ]{0,80}?)\s*\(\s*(?:ca\.\s*)?\d{3,4}\s*[–—-]\s*(?:\d{3,4}|oggi)\s*\)", RegexOptions.Compiled | RegexOptions.IgnoreCase)]
    private static partial Regex ArtistHeadingPattern();

    [GeneratedRegex("\"(?<phrase>[^\"]+)\"|(?<word>\\S+)", RegexOptions.Compiled)]
    private static partial Regex QueryTermPattern();

    public static MarkdownDocument ParseFile(string rootPath, string filePath)
    {
        string markdown;
        using (var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var reader = new StreamReader(stream, new UTF8Encoding(false, false), true))
            markdown = reader.ReadToEnd();

        return Parse(rootPath, filePath, markdown, File.GetLastWriteTime(filePath));
    }

    internal static MarkdownDocument Parse(
        string rootPath,
        string filePath,
        string markdown,
        DateTime lastWriteTime)
    {
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var title = Path.GetFileNameWithoutExtension(filePath).Replace('_', ' ');
        var headingStack = new string[6];
        var sections = new List<MarkdownSection>();
        var documentText = new StringBuilder();
        var sectionText = new StringBuilder();
        var sectionHeading = title;
        var sectionHeadingPath = title;
        var sectionLevel = 1;
        var sectionStartLine = 1;
        var inFence = false;

        void FinishSection()
        {
            var text = SpacesPattern().Replace(sectionText.ToString(), " ").Trim();
            if (text.Length == 0) return;
            sections.Add(new MarkdownSection(
                sectionLevel,
                sectionHeading,
                sectionHeadingPath,
                sectionStartLine,
                text,
                Normalize(text)));
            sectionText.Clear();
        }

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                inFence = !inFence;
                continue;
            }

            var heading = !inFence ? HeadingPattern().Match(line) : Match.Empty;
            if (heading.Success)
            {
                FinishSection();
                sectionLevel = heading.Groups["level"].Value.Length;
                sectionHeading = StripInline(heading.Groups["title"].Value);
                if (sectionLevel == 1 && sections.Count <= 1) title = sectionHeading;
                headingStack[sectionLevel - 1] = sectionHeading;
                for (var deeper = sectionLevel; deeper < headingStack.Length; deeper++) headingStack[deeper] = string.Empty;
                sectionHeadingPath = string.Join(" › ", headingStack.Take(sectionLevel).Where(value => !string.IsNullOrWhiteSpace(value)));
                sectionStartLine = index + 1;
                documentText.AppendLine(sectionHeading);
                continue;
            }

            var plain = StripBlock(line, inFence);
            if (plain.Length == 0) continue;
            sectionText.Append(plain).Append(' ');
            documentText.AppendLine(plain);
        }
        FinishSection();

        var relativePath = Path.GetRelativePath(rootPath, filePath);
        var plainText = documentText.ToString().Trim();
        return new MarkdownDocument(
            Path.GetFullPath(filePath),
            relativePath,
            title,
            lastWriteTime,
            markdown,
            plainText,
            Normalize(plainText),
            sections);
    }

    public static IReadOnlyList<LibrarySearchResult> Search(
        IEnumerable<MarkdownDocument> documents,
        string query,
        int maximumResults = 100)
    {
        var terms = QueryTermPattern().Matches(query)
            .Select(match => match.Groups["phrase"].Success ? match.Groups["phrase"].Value : match.Groups["word"].Value)
            .Select(Normalize)
            .Where(term => term.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (terms.Count == 0) return [];

        var results = new List<LibrarySearchResult>();
        foreach (var document in documents)
        {
            var normalizedTitle = Normalize(document.Title);
            var normalizedPath = Normalize(document.RelativePath);
            var documentMatch = terms.All(term =>
                normalizedTitle.Contains(term, StringComparison.Ordinal) ||
                normalizedPath.Contains(term, StringComparison.Ordinal));
            for (var sectionIndex = 0; sectionIndex < document.Sections.Count; sectionIndex++)
            {
                var section = document.Sections[sectionIndex];
                var haystack = Normalize($"{section.Heading} {section.Text}");
                var sectionMatch = terms.All(term => haystack.Contains(term, StringComparison.Ordinal));
                if (!sectionMatch && !(documentMatch && sectionIndex == 0)) continue;

                var score = 10;
                foreach (var term in terms)
                {
                    if (normalizedTitle.Contains(term, StringComparison.Ordinal)) score += 100;
                    if (normalizedPath.Contains(term, StringComparison.Ordinal)) score += 45;
                    if (Normalize(section.Heading).Contains(term, StringComparison.Ordinal)) score += 60;
                    if (section.NormalizedText.Contains($"opera: {term}", StringComparison.Ordinal)) score += 35;
                    score += Math.Min(20, CountOccurrences(section.NormalizedText, term) * 3);
                }
                results.Add(new LibrarySearchResult(document, section, CreateSnippet(section.Text, terms), score));
            }
        }

        return results
            .OrderByDescending(result => result.Score)
            .ThenBy(result => result.Document.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(result => result.Section.StartLine)
            .Take(maximumResults)
            .ToList();
    }

    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) == UnicodeCategory.NonSpacingMark) continue;
            builder.Append(char.IsLetterOrDigit(character) ? char.ToLowerInvariant(character) : ' ');
        }
        return SpacesPattern().Replace(builder.ToString(), " ").Trim();
    }

    public static string Slug(string value) => Normalize(value).Replace(' ', '-');

    public static bool TryParseArturoLink(string target, string label, out LibraryTransfer transfer)
    {
        transfer = new LibraryTransfer(LibraryTransferKind.Artist, string.Empty);
        if (!target.StartsWith("arturo:", StringComparison.OrdinalIgnoreCase)) return false;

        var payload = target["arturo:".Length..];
        var separator = payload.IndexOf('?');
        var kind = (separator >= 0 ? payload[..separator] : payload).Trim('/').ToLowerInvariant();
        var parameters = separator >= 0 ? ParseQuery(payload[(separator + 1)..]) : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var cleanLabel = StripInline(label).Trim();

        if (kind is "artist" or "author" or "autore")
        {
            var artist = parameters.GetValueOrDefault("name", cleanLabel).Trim();
            if (artist.Length < 2) return false;
            transfer = new LibraryTransfer(LibraryTransferKind.Artist, ToTitleCase(artist));
            return true;
        }

        if (kind is "work" or "opera")
        {
            var artist = parameters.GetValueOrDefault("artist", parameters.GetValueOrDefault("autore", string.Empty)).Trim();
            var title = parameters.GetValueOrDefault("title", parameters.GetValueOrDefault("titolo", cleanLabel)).Trim();
            if (title.Length < 2) return false;
            transfer = new LibraryTransfer(LibraryTransferKind.Work, ToTitleCase(artist), title);
            return true;
        }
        return false;
    }

    public static bool TryParseSearchField(string line, out MarkdownSearchField field)
    {
        field = new MarkdownSearchField(LibraryTransferKind.Artist, string.Empty, 0, 0);
        if (string.IsNullOrWhiteSpace(line)) return false;

        var match = SearchFieldPattern().Match(line);
        if (!match.Success) return false;

        var valueStart = match.Length;
        var valueEnd = line.Length;
        while (valueEnd > valueStart && char.IsWhiteSpace(line[valueEnd - 1])) valueEnd--;
        if (valueEnd > valueStart && line[valueEnd - 1] is '|' or '│' or '┃' or '║')
        {
            valueEnd--;
            while (valueEnd > valueStart && char.IsWhiteSpace(line[valueEnd - 1])) valueEnd--;
        }
        while (valueStart < valueEnd && char.IsWhiteSpace(line[valueStart])) valueStart++;
        if (valueEnd <= valueStart) return false;

        var rawValue = line[valueStart..valueEnd];
        var value = StripInline(rawValue).Trim();
        if (value.Length < 2) return false;

        var key = match.Groups["key"].Value;
        var isArtist = key.StartsWith("AUTORE", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("ARTISTA", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("ARTIST", StringComparison.OrdinalIgnoreCase);
        var kind = isArtist ? LibraryTransferKind.Artist : LibraryTransferKind.Work;
        var finalValue = isArtist ? ToTitleCase(value) : value;
        field = new MarkdownSearchField(kind, finalValue, valueStart, valueEnd - valueStart);
        return true;
    }

    public static bool TryInferArtistHeading(string heading, out string artist)
    {
        artist = string.Empty;
        var clean = StripInline(heading).Trim();
        // Rimuove eventuali prefissi redazionali come "Monografia:", "Guida:", "Opere di:"
        clean = Regex.Replace(clean, @"^(?:Monografia\s*(?:di|su)?|Guida\s*(?:a|su)?|Studio\s*(?:su)?|Opere\s*di|Profilo\s*di)\s*:\s*", string.Empty, RegexOptions.IgnoreCase).Trim();

        var match = ArtistHeadingPattern().Match(clean);
        string candidate;
        if (match.Success)
        {
            candidate = SpacesPattern().Replace(match.Groups["name"].Value, " ").Trim();
        }
        else
        {
            // Se non ha date tra parentesi, controlla se l'intestazione ha la struttura di un autore (1-5 parole)
            candidate = clean;
            if (candidate.StartsWith('#')) candidate = candidate.TrimStart('#').Trim();
            candidate = Regex.Replace(candidate, @"^\d+(?:\.\d+)*\s*", string.Empty).Trim();
        }

        if (candidate.Length is < 2 or > 80) return false;
        var normalized = Normalize(candidate);
        var words = candidate.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length is < 1 or > 5) return false;

        var excluded = new[]
        {
            "fase", "periodo", "secolo", "capitolo", "movimento", "cronologia", "eta dell", "epoca",
            "arte", "pittura", "illustrazione", "simbolismo", "romanticismo", "surrealismo", "realismo",
            "impressionismo", "avanguardia", "estetica", "atlante", "guida", "sommario", "indice",
            "prospetto", "bibliografia", "monografia dei capolavori", "storia della ricezione", "antologia"
        };
        if (excluded.Any(term => normalized.Contains(term, StringComparison.Ordinal))) return false;
        artist = ToTitleCase(candidate);
        return true;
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

    internal static string StripInline(string value)
    {
        var withoutLinks = LinkPattern().Replace(value, match => match.Groups["label"].Value);
        withoutLinks = DecorationPattern().Replace(withoutLinks, string.Empty);
        withoutLinks = HtmlPattern().Replace(withoutLinks, string.Empty);
        return WebUtility.HtmlDecode(SpacesPattern().Replace(withoutLinks, " ").Trim());
    }

    private static string StripBlock(string line, bool inFence)
    {
        var value = line.Trim();
        if (value.Length == 0) return string.Empty;
        if (!inFence)
        {
            value = Regex.Replace(value, @"^>\s?", string.Empty);
            value = Regex.Replace(value, @"^(?:[-+*]|\d+[.)])\s+", string.Empty);
            if (Regex.IsMatch(value, @"^(?:---+|___+|\*\*\*+)$")) return string.Empty;
        }
        return StripInline(value);
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var separator = pair.IndexOf('=');
            var key = separator >= 0 ? pair[..separator] : pair;
            var value = separator >= 0 ? pair[(separator + 1)..] : string.Empty;
            values[WebUtility.UrlDecode(key)] = WebUtility.UrlDecode(value.Replace('+', ' '));
        }
        return values;
    }

    private static string CreateSnippet(string text, IReadOnlyList<string> normalizedTerms)
    {
        if (text.Length <= 190) return text;
        var firstIndex = -1;
        foreach (var word in normalizedTerms.SelectMany(term => term.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
        {
            var index = CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace);
            if (index >= 0 && (firstIndex < 0 || index < firstIndex)) firstIndex = index;
        }
        if (firstIndex < 0) firstIndex = 0;
        var start = Math.Max(0, firstIndex - 65);
        var length = Math.Min(190, text.Length - start);
        return (start > 0 ? "…" : string.Empty) + text.Substring(start, length).Trim() + (start + length < text.Length ? "…" : string.Empty);
    }

    private static int CountOccurrences(string text, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += Math.Max(1, value.Length);
        }
        return count;
    }
}

internal sealed class MarkdownLibraryCatalog
{
    private readonly Dictionary<string, MarkdownDocument> _documents = new(StringComparer.OrdinalIgnoreCase);

    public string RootPath { get; private set; } = string.Empty;
    public IReadOnlyList<MarkdownDocument> Documents => _documents.Values
        .OrderBy(document => document.Title, StringComparer.CurrentCultureIgnoreCase)
        .ThenBy(document => document.RelativePath, StringComparer.CurrentCultureIgnoreCase)
        .ToList();

    public void Load(string rootPath)
    {
        _documents.Clear();
        RootPath = string.IsNullOrWhiteSpace(rootPath) ? string.Empty : Path.GetFullPath(rootPath);
        if (!Directory.Exists(RootPath)) return;
        foreach (var file in Directory.EnumerateFiles(RootPath, "*.md", SearchOption.AllDirectories))
            TryRefresh(file, preserveOnFailure: false);
    }

    public bool RefreshPaths(IEnumerable<string> paths)
    {
        var successful = true;
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!IsInsideRoot(path) || !path.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) continue;
            if (!File.Exists(path))
            {
                _documents.Remove(Path.GetFullPath(path));
                continue;
            }
            successful &= TryRefresh(path, preserveOnFailure: true);
        }
        return successful;
    }

    public MarkdownDocument? Find(string path)
    {
        try { return _documents.GetValueOrDefault(Path.GetFullPath(path)); }
        catch { return null; }
    }

    public IReadOnlyList<LibrarySearchResult> Search(string query, int maximumResults = 100) =>
        MarkdownLibraryParser.Search(Documents, query, maximumResults);

    private bool TryRefresh(string path, bool preserveOnFailure)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            _documents[fullPath] = MarkdownLibraryParser.ParseFile(RootPath, fullPath);
            return true;
        }
        catch (IOException)
        {
            if (!preserveOnFailure) _documents.Remove(Path.GetFullPath(path));
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            if (!preserveOnFailure) _documents.Remove(Path.GetFullPath(path));
            return false;
        }
    }

    private bool IsInsideRoot(string path)
    {
        if (string.IsNullOrWhiteSpace(RootPath)) return false;
        try
        {
            var relative = Path.GetRelativePath(RootPath, Path.GetFullPath(path));
            return !relative.Equals("..", StringComparison.Ordinal) &&
                   !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
        }
        catch { return false; }
    }
}
