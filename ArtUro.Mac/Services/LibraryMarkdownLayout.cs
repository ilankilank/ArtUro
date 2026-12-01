using System.Text;
using System.Text.RegularExpressions;
using Markdig;
using Markdig.Extensions.CustomContainers;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Markdig.Parsers;
using TableRow = Markdig.Extensions.Tables.TableRow;

namespace AtelierIndexDesktop.Services;

internal enum LibraryBlockKind { Heading, Paragraph, Quote, ListItem, Code, Table, Artwork, Panel, Rule, SynopticColumns }

internal sealed class LibraryBlock(LibraryBlockKind kind, string text = "")
{
    public LibraryBlockKind Kind { get; } = kind;
    public string Text { get; set; } = text;
    public int Level { get; init; }
    public string Marker { get; init; } = "•";
    public string Relation { get; set; } = "";
    public List<LibraryBlock> Children { get; } = [];
    public List<string[]> Rows { get; } = [];
    public List<TableColumnAlign?> Alignments { get; } = [];
    public bool HasHeader { get; set; }
    public LibraryTransfer? Search { get; set; }
}

/// <summary>
/// Structured Markdown, following MarkDawn's Markdig pipeline, rendered with native
/// Avalonia controls. The legacy box adapter changes presentation, never the essay on disk.
/// </summary>
internal static partial class LibraryMarkdownLayout
{
    internal static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .UseAdvancedExtensions().UsePreciseSourceLocation().DisableHtml().Build();
    internal static readonly MarkdownPipeline InlinePipeline = BuildInlinePipeline();

    private static MarkdownPipeline BuildInlinePipeline()
    {
        // Cell text and heading text are already extracted from their parent block.
        // Reinterpreting "1. FORMAZIONE" as a list would discard the visible number.
        var builder = new MarkdownPipelineBuilder().UseAdvancedExtensions().DisableHtml();
        builder.BlockParsers.Clear();
        builder.BlockParsers.Add(new ParagraphBlockParser());
        return builder.Build();
    }

    public static List<LibraryBlock> Parse(string markdown, string artist = "")
    {
        var source = FenceLegacyBoxes(markdown);
        var document = Markdown.Parse(source, Pipeline);
        var blocks = ConvertBlocks(document, source);
        ResolveArtworks(blocks, artist);
        var catalogHeading = blocks.FirstOrDefault(b => b.Kind == LibraryBlockKind.Heading && b.Level == 1)?.Text ?? "";
        var catalogArtist = catalogHeading.StartsWith("CATALOGO GENERALE DELLE OPERE:", StringComparison.OrdinalIgnoreCase)
            ? CleanArtist(MarkdownLibraryParser.ToTitleCase(catalogHeading[(catalogHeading.IndexOf(':') + 1)..])) : "";
        return GroupMonographs(blocks, catalogArtist);
    }

    public static string DocumentArtist(MarkdownDocument document)
    {
        if (document.Title.StartsWith("CATALOGO GENERALE DELLE OPERE:", StringComparison.OrdinalIgnoreCase))
            return CleanArtist(MarkdownLibraryParser.ToTitleCase(document.Title[(document.Title.IndexOf(':') + 1)..]));
        // Only artist monographs carry an implicit author. A museum/chapter title is
        // not evidence that it names a painter.
        if (!document.RelativePath.Replace('\\', '/').StartsWith("02_Monografie_Artisti/", StringComparison.OrdinalIgnoreCase))
            return "";
        var title = document.Title.Split(':', '—')[0];
        return MarkdownLibraryParser.TryInferArtistHeading(title, out var artist) ? CleanArtist(artist) : "";
    }

    private static string InlineSource(LeafBlock block, string source)
    {
        if (block.Inline is { Span.Start: >= 0 } inline && inline.Span.End >= inline.Span.Start && inline.Span.End < source.Length)
        {
            var text = source[inline.Span.Start..(inline.Span.End + 1)];
            for (var parent = block.Parent; parent is not null; parent = parent.Parent)
                if (parent is QuoteBlock) return Regex.Replace(text, @"(?m)^\s{0,3}(?:>\s?)+", "");
            return text;
        }
        return block.Lines.ToString();
    }

    private static List<LibraryBlock> ConvertBlocks(ContainerBlock container, string source)
    {
        var result = new List<LibraryBlock>();
        foreach (var block in container)
        {
            switch (block)
            {
                case HeadingBlock heading:
                    result.Add(new(LibraryBlockKind.Heading, InlineSource(heading, source)) { Level = heading.Level });
                    break;
                case FencedCodeBlock code:
                    var text = code.Lines.ToString();
                    var info = code.Info?.ToString().Trim().ToLowerInvariant() ?? "";
                    var boxes = info is "" or "text" or "plaintext" or "md" or "markdown" ? ParseLegacyBoxes(text) : [];
                    if (boxes.Count > 0) result.AddRange(boxes);
                    else result.Add(new(LibraryBlockKind.Code, text));
                    break;
                case CodeBlock code:
                    var indentedBoxes = ParseLegacyBoxes(code.Lines.ToString());
                    if (indentedBoxes.Count > 0) result.AddRange(indentedBoxes);
                    else result.Add(new(LibraryBlockKind.Code, code.Lines.ToString()));
                    break;
                case Table table:
                    var data = new LibraryBlock(LibraryBlockKind.Table);
                    data.Alignments.AddRange(table.ColumnDefinitions.Select(c => c.Alignment));
                    foreach (var row in table.OfType<TableRow>())
                    {
                        data.HasHeader |= row.IsHeader;
                        data.Rows.Add(row.OfType<TableCell>().Select(cell => string.Join("\n", cell.OfType<LeafBlock>().Select(p => InlineSource(p, source)))).ToArray());
                    }
                    result.Add(data);
                    break;
                case CustomContainer custom:
                    var name = custom.Info?.Trim().ToLowerInvariant() ?? "";
                    if (name is not ("artwork" or "opera" or "synopsis" or "sinottico" or "aside" or "nota" or "table"))
                    { result.AddRange(ConvertBlocks(custom, source)); break; }
                    var panel = new LibraryBlock(name is "artwork" or "opera" ? LibraryBlockKind.Artwork : LibraryBlockKind.Panel,
                        custom.Arguments?.Trim() ?? "") { Marker = name is "aside" or "nota" ? "APPROFONDIMENTO" : "QUADRO SINOTTICO" };
                    panel.Children.AddRange(ConvertBlocks(custom, source));
                    // Field lines inside an explicit artwork container remain distinct
                    // even when Markdown groups them into a single paragraph.
                    if (panel.Kind == LibraryBlockKind.Artwork)
                    {
                        var fields = panel.Children.SelectMany(p => p.Kind == LibraryBlockKind.Paragraph
                            ? p.Text.Split('\n').Select(t => new LibraryBlock(LibraryBlockKind.Paragraph, t)) : [p]).ToList();
                        panel.Children.Clear(); panel.Children.AddRange(fields);
                    }
                    result.Add(panel);
                    break;
                case QuoteBlock quote:
                    var quotation = new LibraryBlock(LibraryBlockKind.Quote);
                    quotation.Children.AddRange(ConvertBlocks(quote, source)); result.Add(quotation);
                    break;
                case ListBlock list:
                    var number = int.TryParse(list.OrderedStart, out var start) ? start : 1;
                    foreach (var item in list.OfType<ListItemBlock>())
                    {
                        var li = new LibraryBlock(LibraryBlockKind.ListItem) { Marker = list.IsOrdered ? $"{number++}." : "•" };
                        li.Children.AddRange(ConvertBlocks(item, source)); result.Add(li);
                    }
                    break;
                case ThematicBreakBlock:
                    result.Add(new(LibraryBlockKind.Rule)); break;
                case ParagraphBlock paragraph:
                    result.Add(new(LibraryBlockKind.Paragraph, InlineSource(paragraph, source))); break;
                case ContainerBlock nested:
                    result.AddRange(ConvertBlocks(nested, source)); break;
            }
        }
        return result;
    }

    private static void ResolveArtworks(List<LibraryBlock> blocks, string artist)
    {
        var documentArtist = artist;
        var artistLevel = 0;
        LibraryTransfer? headingWork = null;
        var headingLevel = 0;
        foreach (var block in blocks)
        {
            if (block.Kind == LibraryBlockKind.Heading)
            {
                if (block.Level <= artistLevel) { artist = documentArtist; artistLevel = 0; }
                if (block.Level <= headingLevel) headingWork = null;
                var link = Transfers(block.Text).FirstOrDefault(t => t.Kind == LibraryTransferKind.Work);
                if (link is not null) { headingWork = link; headingLevel = block.Level; }
                // Explicit artist links are safe context for unlabelled cards under that heading.
                var namedArtist = Transfers(block.Text).FirstOrDefault(t => t.Kind == LibraryTransferKind.Artist);
                if (namedArtist is not null) { artist = CleanArtist(namedArtist.Artist); artistLevel = block.Level; }
            }
            if (block.Kind == LibraryBlockKind.Artwork)
            {
                var content = ArtworkFieldLines(block).ToList();
                var fields = content
                    .Select(line => MarkdownLibraryParser.TryParseSearchField(line, out var field) ? field : null)
                    .Where(f => f is not null).ToList();
                var title = fields.LastOrDefault(f => f!.Kind == LibraryTransferKind.Work)?.Value ?? "";
                var author = fields.LastOrDefault(f => f!.Kind == LibraryTransferKind.Artist)?.Value ?? "";
                var explicitLink = content.SelectMany(Transfers).FirstOrDefault(t => t.Kind == LibraryTransferKind.Work);
                var contextual = explicitLink ?? headingWork;
                if (string.IsNullOrWhiteSpace(title)) title = contextual?.WorkTitle ?? MarkdownLibraryParser.StripInline(block.Text);
                if (string.IsNullOrWhiteSpace(title))
                {
                    var titleSection = false;
                    foreach (var line in content)
                    {
                        var label = MarkdownLibraryParser.StripInline(line);
                        titleSection |= Regex.IsMatch(label, @"^(?:Scheda\s+(?:dell|delle|del)\b|Titoli\b)", RegexOptions.IgnoreCase);
                        if (!titleSection) continue;
                        var emphasizedTitle = Regex.Match(line, @"(?<!\*)\*(?!\*)(?<title>[^*\r\n]+)\*");
                        if (!emphasizedTitle.Success) continue;
                        title = MarkdownLibraryParser.StripInline(emphasizedTitle.Groups["title"].Value);
                        break;
                    }
                }
                if (string.IsNullOrWhiteSpace(author) || MarkdownLibraryParser.Normalize(author) is "arte classica" or "autore sconosciuto")
                    author = contextual?.Artist ?? artist;
                if (title.Length >= 2) block.Search = new(LibraryTransferKind.Work, CleanArtist(author), title);
                if (string.IsNullOrWhiteSpace(block.Text)) block.Text = title;
            }
            ResolveArtworks(block.Children, artist);
        }
    }

    private static IEnumerable<string> ArtworkFieldLines(LibraryBlock block)
    {
        foreach (var child in block.Children)
        {
            if (child.Kind == LibraryBlockKind.Table)
                foreach (var row in child.Rows.Where(row => row.Length >= 2))
                    yield return row[0] + ": " + string.Join(" ", row.Skip(1));
            else
                foreach (var line in child.Text.Split('\n'))
                    yield return line;
            foreach (var line in ArtworkFieldLines(child)) yield return line;
        }
    }

    private static List<LibraryBlock> GroupMonographs(List<LibraryBlock> blocks, string catalogArtist)
    {
        var result = new List<LibraryBlock>();
        for (var i = 0; i < blocks.Count; i++)
        {
            var heading = blocks[i];
            if (heading.Kind != LibraryBlockKind.Heading || heading.Level < 2) { result.Add(heading); continue; }
            var end = i + 1;
            while (end < blocks.Count && !(blocks[end].Kind == LibraryBlockKind.Heading && blocks[end].Level <= heading.Level)) end++;
            var contents = blocks.GetRange(i + 1, end - i - 1);
            var work = Transfers(heading.Text).FirstOrDefault(t => t.Kind == LibraryTransferKind.Work);
            var data = contents.TakeWhile(b => b.Kind != LibraryBlockKind.Heading).FirstOrDefault(b => b.Kind == LibraryBlockKind.Paragraph &&
                MarkdownLibraryParser.StripInline(b.Text).StartsWith("Dati e contesto", StringComparison.OrdinalIgnoreCase));
            work ??= data is null ? null : Transfers(data.Text).FirstOrDefault(t => t.Kind == LibraryTransferKind.Work);
            var generatedWork = catalogArtist.Length > 0 && heading.Level == 3;
            if (generatedWork) work = new(LibraryTransferKind.Work, catalogArtist,
                Regex.Replace(MarkdownLibraryParser.StripInline(heading.Text), @"^\d+[.)]\s*", ""));
            // Old auto-linked chapter headings may also point to arturo://work. Only
            // actual catalogue prose, or a labelled legacy card, identifies a monograph.
            if (work is null || (!generatedWork && data is null) || contents.Any(b => b.Kind == LibraryBlockKind.Artwork))
            { result.Add(heading); continue; }
            var card = new LibraryBlock(LibraryBlockKind.Artwork, work.WorkTitle) { Search = work };
            card.Children.Add(heading); card.Children.AddRange(contents);
            result.Add(card); i = end - 1;
        }
        return result;
    }

    internal static IEnumerable<LibraryTransfer> Transfers(string markdown)
    {
        var document = Markdown.Parse(markdown, Pipeline);
        foreach (var link in document.Descendants<LinkInline>())
            if (MarkdownLibraryParser.TryParseArturoLink(link.Url ?? "", PlainInline(link), out var transfer)) yield return transfer;
    }

    internal static string PlainInline(ContainerInline inline) => string.Concat(inline.Select(child => child switch
    {
        LiteralInline literal => literal.Content.ToString(), CodeInline code => code.Content,
        LineBreakInline => " ", ContainerInline nested => PlainInline(nested), _ => ""
    }));

    private static string CleanArtist(string author) => LibraryMonographLookup.StripDatesAndAnnotations(MarkdownLibraryParser.StripInline(author)).Trim();

    private static bool BorderLine(string line) => Regex.IsMatch(line.Trim(), @"^[+┌┐└┘├┤┬┴┼╔╗╚╝╠╣╦╩╬─━═\-\s]+$") &&
        line.Any(c => c is '-' or '─' or '━' or '═');

    private static string FenceLegacyBoxes(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var result = new StringBuilder(); char fence = '\0'; int length = 0;
        for (var i = 0; i < lines.Length; i++)
        {
            var trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith("```") || trimmed.StartsWith("~~~"))
            {
                var count = trimmed.TakeWhile(c => c == trimmed[0]).Count();
                if (fence == '\0') { fence = trimmed[0]; length = count; }
                else if (fence == trimmed[0] && count >= length && trimmed[count..].Trim().Length == 0) fence = '\0';
                result.AppendLine(lines[i]); continue;
            }
            if (fence == '\0' && BorderLine(lines[i]) && trimmed[0] is '+' or '┌' or '╔')
            {
                var end = i + 1;
                while (end < lines.Length && (BorderLine(lines[end]) || lines[end].TrimStart().StartsWith('|') ||
                    lines[end].TrimStart().StartsWith('│') || lines[end].TrimStart().StartsWith('║') ||
                    lines[end].TrimStart().StartsWith('┃') || Regex.IsMatch(lines[end], @"^[\s│┃║▼↓↑▲↕]+$"))) end++;
                if (end > i + 2)
                {
                    result.AppendLine("````text");
                    while (i < end) result.AppendLine(lines[i++]);
                    result.AppendLine("````"); i--; continue;
                }
            }
            result.AppendLine(lines[i]);
        }
        return result.ToString();
    }

    private static List<LibraryBlock> ParseLegacyBoxes(string text)
    {
        if (TryParseParallelSynoptic(text, out var parallel)) return [parallel];
        var lines = text.Split('\n');
        if (!lines.Any(BorderLine)) return [];
        // A diagram or program mixed with box drawing remains a code block.
        if (lines.Any(l => l.Trim().Length > 0 && !BorderLine(l) && l.Trim()[0] is not ('|' or '│' or '║' or '┃'))) return [];
        var groups = new List<List<string>>(); var current = new List<string>();
        foreach (var line in lines)
        {
            if (BorderLine(line))
            {
                if (line.TrimStart()[0] is '└' or '╚' && current.Count > 0) { groups.Add(current); current = []; }
                continue;
            }
            var clean = line.Trim().Trim('|', '│', '║', '┃').Trim();
            if (clean.Length == 0)
            { if (current.Count > 0) { groups.Add(current); current = []; } continue; }
            // Multiple ASCII cards may share one fence without an empty line.
            if (MarkdownLibraryParser.TryParseSearchField(clean, out var f) &&
                current.Any(l => MarkdownLibraryParser.TryParseSearchField(l, out var old) && old.Kind == f.Kind))
            { groups.Add(current); current = []; }
            current.Add(clean);
        }
        if (current.Count > 0) groups.Add(current);
        return groups.Select(ConvertLegacyBox).ToList();
    }

    private static LibraryBlock ConvertLegacyBox(List<string> lines)
    {
        if (lines.Any(l => MarkdownLibraryParser.TryParseSearchField(l, out var f) && f.Kind == LibraryTransferKind.Work))
        {
            var card = new LibraryBlock(LibraryBlockKind.Artwork);
            foreach (var line in lines)
            {
                var field = Regex.Match(line, @"^(?:\*\*)?([\p{L}][\p{L}\s/'’-]{1,45})(?:\*\*)?\s*:\s*(.*)$");
                if (field.Success) card.Children.Add(new(LibraryBlockKind.Paragraph, $"**{field.Groups[1].Value.Trim()}:** {field.Groups[2].Value}"));
                else if (card.Children.Count > 0) card.Children[^1].Text += " " + line;
                else card.Children.Add(new(LibraryBlockKind.Paragraph, line));
            }
            return card;
        }
        var rows = lines.Select(l => Regex.Split(l, "[│║┃]|(?<!\\\\)\\|").Select(c => c.Trim()).ToArray()).ToList();
        if (rows.Any(r => r.Length > 1))
        {
            var columns = rows.Max(r => r.Length);
            var caption = rows.TakeWhile(r => r.Length == 1).Select(r => r[0]).ToList();
            var table = new LibraryBlock(LibraryBlockKind.Table, string.Join(" ", caption)) { HasHeader = true };
            table.Rows.AddRange(rows.Skip(caption.Count).Select(r => r.Length == columns ? r :
                Enumerable.Range(0, columns).Select(i => i < r.Length ? r[i] : "").ToArray()));
            return table;
        }
        var panel = new LibraryBlock(LibraryBlockKind.Panel);
        panel.Children.AddRange(lines.Select(l => new LibraryBlock(LibraryBlockKind.Paragraph, l)));
        return panel;
    }
}
