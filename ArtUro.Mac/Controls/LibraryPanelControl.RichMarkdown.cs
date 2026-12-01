using AtelierIndexDesktop.Services;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Button = Avalonia.Controls.Button;

namespace AtelierIndexDesktop.Controls;

public partial class LibraryPanelControl
{
    private void RenderMarkdown(string markdown)
    {
        _readerAppearanceActions.Clear();
        _readerAppearanceRevision++;
        if (_readerVirtualItems is not null) _readerVirtualItems.ItemsSource = null;
        _readerDocumentRoots.Clear();
        ReaderContent.Children.Clear(); _outlineItems.Clear();
        _foldedContents.Clear();
        _findMatchElements.Clear(); _currentFindIndex = -1;
        var blocks = LibraryMarkdownLayout.Parse(markdown, _inferredArtist);
        var largeCatalog = blocks.Count(b => b.Kind == LibraryBlockKind.Artwork) > 100 && markdown.Count(c => c == '\n') > 1200;
        var count = 0;
        var contents = LibraryContentsPresentation.FindInitialContents(blocks);
        for (var index = 0; index < blocks.Count; index++)
        {
            var block = blocks[index];
            if (contents is { } range)
            {
                if (block.Kind == LibraryBlockKind.Rule && (index == range.Start - 1 || index == range.End)) continue;
                if (index == range.Start)
                {
                    _readerDocumentRoots.Add(CreateInitialContents(blocks, range.Start, range.End));
                    index = range.End - 1;
                    continue;
                }
            }
            if (!_forceFullCatalogRender && largeCatalog && block.Kind == LibraryBlockKind.Artwork && ++count > 100)
            {
                _readerDocumentRoots.Add(CreateCatalogNoticeCard(markdown.Count(c => c == '\n') + 1, markdown));
                break;
            }
            _readerDocumentRoots.Add(RenderLibraryBlock(block));
        }
        PresentReaderDocument();
        OutlineListBox.ItemsSource = _outlineItems.Select(o => o.Title).ToList();
        OutlineButton.IsEnabled = _outlineItems.Count > 0;
    }

    private Control RenderLibraryBlock(LibraryBlock block, bool listParagraph = false)
    {
        switch (block.Kind)
        {
            case LibraryBlockKind.Heading:
                var title = MarkdownLibraryParser.StripInline(block.Text);
                var heading = CreateHeadingControl(block.Level, block.Text, title);
                _outlineItems.Add((new string(' ', (block.Level - 1) * 2) + title, heading));
                return heading;
            case LibraryBlockKind.Paragraph:
                var match = System.Text.RegularExpressions.Regex.Match(block.Text, @"^!\[(?<alt>[^\]]*)\]\((?<url>[^\)]+)\)$");
                if (match.Success && CreateImageBlock(match.Groups["alt"].Value, match.Groups["url"].Value) is { } image) return image;
                return CreateParagraph(block.Text, listParagraph);
            case LibraryBlockKind.Code:
                return CreateCodeBlock(block.Text.Split('\n').ToList());
            case LibraryBlockKind.Table:
                return CreateResponsiveTable(block);
            case LibraryBlockKind.SynopticColumns:
                return CreateSynopticColumns(block);
            case LibraryBlockKind.Artwork:
            case LibraryBlockKind.Panel:
                return CreateEditorialPanel(block);
            case LibraryBlockKind.Quote:
                var quote = new Border
                {
                    Background = AvaloniaThemeManager.Brush("SageBrush"),
                    BorderBrush = AvaloniaThemeManager.Brush("VermilionBrush"), BorderThickness = new Thickness(3, 0, 0, 0),
                    Padding = new Thickness(12, 8), Margin = new Thickness(0, 4, 0, 8),
                    Child = RenderChildren(block)
                };
                RegisterReaderSurface(quote, ReaderSurface.Quote);
                return quote;
            case LibraryBlockKind.ListItem:
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(6, 0, 0, 4) };
                var marker = new TextBlock { Text = block.Marker + "  ", Foreground = AvaloniaThemeManager.Brush("VermilionBrush") };
                RegisterReaderText(marker, ReaderTextRole.Marker);
                grid.Children.Add(marker);
                var items = RenderChildren(block, listParagraph: true); Grid.SetColumn(items, 1); grid.Children.Add(items); return grid;
            default:
                return new Border { Height = 1, Margin = new Thickness(0, 12), Background = AvaloniaThemeManager.Brush("BorderSubtleBrush") };
        }
    }

    private StackPanel RenderChildren(LibraryBlock block, int skip = 0, bool listParagraph = false)
    {
        var stack = new StackPanel { Spacing = 4 };
        foreach (var child in block.Children.Skip(skip)) stack.Children.Add(RenderLibraryBlock(child, listParagraph));
        return stack;
    }

    private Control CreateEditorialPanel(LibraryBlock block)
    {
        var stack = new StackPanel { Spacing = 8 };
        var artwork = block.Kind == LibraryBlockKind.Artwork;
        var label = new TextBlock
        {
            Text = artwork ? "SCHEDA D’OPERA" : block.Marker == "•" ? "QUADRO SINOTTICO" : block.Marker,
            FontSize = 13, FontWeight = FontWeight.SemiBold, LetterSpacing = .4,
            Foreground = AvaloniaThemeManager.Brush("VermilionBrush"), TextWrapping = TextWrapping.Wrap
        };
        RegisterReaderText(label, ReaderTextRole.Label);
        stack.Children.Add(label);
        var hasHeading = block.Children.FirstOrDefault()?.Kind == LibraryBlockKind.Heading;
        if (hasHeading) stack.Children.Add(RenderLibraryBlock(block.Children[0]));
        else if (block.Text.Length > 0)
            stack.Children.Add(CreateHeadingControl(3, block.Text, MarkdownLibraryParser.StripInline(block.Text)));
        if (block.Search is { } search)
        {
            var button = new Button
            {
                Content = new TextBlock { Text = "Cerca quest’opera ↗", TextWrapping = TextWrapping.Wrap },
                Classes = { "secondary" }, MinHeight = 44, Padding = new Thickness(12, 8),
                HorizontalAlignment = HorizontalAlignment.Left, Tag = search
            };
            AutomationProperties.SetName(button, $"Cerca {search.WorkTitle}" + (search.Artist.Length > 0 ? $" di {search.Artist}" : ""));
            ToolTip.SetTip(button, search.Artist.Length > 0 ? $"{search.Artist} · {search.WorkTitle}" : search.WorkTitle);
            button.Click += (_, _) => TransferRequested?.Invoke(search.Artist, search.WorkTitle);
            stack.Children.Add(button);
        }
        stack.Children.Add(RenderChildren(block, hasHeading ? 1 : 0));
        var panel = new Border
        {
            Background = AvaloniaThemeManager.Brush(artwork ? "CardBrush" : "SageBrush"),
            BorderBrush = AvaloniaThemeManager.Brush(artwork ? "VermilionBrush" : "BorderSubtleBrush"),
            BorderThickness = new Thickness(artwork ? 2 : 1, 1, 1, 1), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(14, 12), Margin = new Thickness(0, 8, 0, 12), Child = stack
        };
        RegisterReaderSurface(panel, artwork ? ReaderSurface.Artwork : ReaderSurface.Panel);
        return panel;
    }

    private Control CreateResponsiveTable(LibraryBlock table)
    {
        var host = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 0, 12) };
        if (table.Text.Length > 0) host.Children.Add(CreateHeadingControl(3, table.Text, MarkdownLibraryParser.StripInline(table.Text)));
        if (table.Rows.Count == 0) return host;
        var columns = table.Rows.Max(r => r.Length);
        var grid = new Grid { Tag = "LibraryTableColumns" };
        for (var i = 0; i < columns; i++) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (var r = 0; r < table.Rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (var c = 0; c < columns; c++)
            {
                var header = table.HasHeader && r == 0;
                var text = TableCell(c < table.Rows[r].Length ? table.Rows[r][c] : "", header);
                if (c < table.Alignments.Count) text.TextAlignment = table.Alignments[c] switch
                { TableColumnAlign.Center => TextAlignment.Center, TableColumnAlign.Right => TextAlignment.Right, _ => TextAlignment.Left };
                var border = CellBorder(text, header || r % 2 == 0);
                Grid.SetRow(border, r); Grid.SetColumn(border, c); grid.Children.Add(border);
            }
        }
        var cards = new StackPanel { Spacing = 8, Tag = "LibraryTableCards" };
        var start = table.HasHeader ? 1 : 0;
        // A table containing only a header still displays all its cells on mobile.
        if (start == table.Rows.Count) start = 0;
        for (var r = start; r < table.Rows.Count; r++)
        {
            var row = new StackPanel { Spacing = 6 };
            for (var c = 0; c < columns; c++)
            {
                if (table.HasHeader && r > 0 && c < table.Rows[0].Length)
                    row.Children.Add(TableCell(table.Rows[0][c], true));
                row.Children.Add(TableCell(c < table.Rows[r].Length ? table.Rows[r][c] : "", false));
            }
            var card = new Border
            {
                Child = row, Padding = new Thickness(12, 10), CornerRadius = new CornerRadius(4),
                Background = AvaloniaThemeManager.Brush(r % 2 == 0 ? "SageBrush" : "CardBrush"),
                BorderBrush = AvaloniaThemeManager.Brush("BorderSubtleBrush"), BorderThickness = new Thickness(1)
            };
            RegisterReaderSurface(card, ReaderSurface.TableRow);
            cards.Children.Add(card);
        }
        host.Children.Add(grid); host.Children.Add(cards);
        void Adapt()
        {
            var wide = host.Bounds.Width >= Math.Max(580, columns * 135);
            grid.IsVisible = wide; cards.IsVisible = !wide;
        }
        host.SizeChanged += (_, _) => Adapt(); Adapt();
        return host;
    }

    private Control CreateSynopticColumns(LibraryBlock synopsis)
    {
        var host = new StackPanel { Spacing = 10, Margin = new Thickness(0, 8, 0, 12) };
        if (synopsis.Text.Length > 0)
            host.Children.Add(CreateHeadingControl(3, synopsis.Text, MarkdownLibraryParser.StripInline(synopsis.Text)));
        var grid = new Grid { Tag = "LibrarySynopticColumns" };
        var cards = new StackPanel { Spacing = 10, Tag = "LibrarySynopticCards" };
        for (var i = 0; i < synopsis.Children.Count; i++)
        {
            if (i > 0) grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            var column = synopsis.Children[i];
            var wide = SynopticColumnControl(column); Grid.SetColumn(wide, i * 2); grid.Children.Add(wide);
            cards.Children.Add(SynopticColumnControl(column));
            if (i < synopsis.Children.Count - 1 && column.Relation.Length > 0)
            {
                var relation = new TextBlock
                {
                    Text = column.Relation, FontWeight = FontWeight.Bold, FontSize = 15, Margin = new Thickness(7, 25, 7, 0),
                    Foreground = AvaloniaThemeManager.Brush("VermilionBrush"), VerticalAlignment = VerticalAlignment.Top
                };
                RegisterReaderText(relation, ReaderTextRole.Marker);
                Grid.SetColumn(relation, i * 2 + 1); grid.Children.Add(relation);
                // Keep the named endpoints on a narrow screen; a bare right arrow
                // between stacked cards would suggest the wrong visual direction.
                var namedRelation = new TextBlock
                {
                    Text = $"{SynopticEndpoint(column)} {column.Relation} {SynopticEndpoint(synopsis.Children[i + 1])}",
                    TextWrapping = TextWrapping.Wrap, FontSize = 11, FontWeight = FontWeight.SemiBold,
                    Foreground = AvaloniaThemeManager.Brush("VermilionBrush"), Margin = new Thickness(6, 0)
                };
                RegisterReaderText(namedRelation, ReaderTextRole.Label);
                cards.Children.Add(namedRelation);
            }
        }
        host.Children.Add(grid); host.Children.Add(cards);
        void Adapt()
        {
            var wide = host.Bounds.Width >= Math.Max(580, synopsis.Children.Count * 200);
            grid.IsVisible = wide; cards.IsVisible = !wide;
        }
        host.SizeChanged += (_, _) => Adapt(); Adapt(); return host;
    }

    private static string SynopticEndpoint(LibraryBlock column) => MarkdownLibraryParser.StripInline(
        column.Text.Length > 0 ? column.Text : column.Children.FirstOrDefault(b => b.Kind == LibraryBlockKind.Panel)?.Text ?? "");

    private Control SynopticColumnControl(LibraryBlock column)
    {
        var stack = new StackPanel { Spacing = 8 };
        if (column.Text.Length > 0) stack.Children.Add(CreateHeadingControl(3, column.Text, MarkdownLibraryParser.StripInline(column.Text)));
        foreach (var child in column.Children)
        {
            if (child.Kind != LibraryBlockKind.Panel) { stack.Children.Add(RenderLibraryBlock(child)); continue; }
            var body = new StackPanel { Spacing = 4 };
            if (child.Text.Length > 0) body.Children.Add(CreateHeadingControl(3, child.Text, MarkdownLibraryParser.StripInline(child.Text)));
            body.Children.Add(RenderChildren(child));
            var panel = new Border
            {
                Child = body, Background = AvaloniaThemeManager.Brush("SageBrush"), CornerRadius = new CornerRadius(5),
                BorderBrush = AvaloniaThemeManager.Brush("BorderSubtleBrush"), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10)
            };
            RegisterReaderSurface(panel, ReaderSurface.Panel);
            stack.Children.Add(panel);
        }
        return stack;
    }

    private SelectableTextBlock TableCell(string markdown, bool header)
    {
        markdown = System.Text.RegularExpressions.Regex.Replace(markdown, @"(?<!\\)\\\|", "|");
        var text = new SelectableTextBlock
        {
            FontFamily = AvaloniaThemeManager.EditorialSerif, FontSize = header ? 12 : 12.5, LineHeight = 20,
            FontWeight = header ? FontWeight.Bold : FontWeight.Normal,
            TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush(header ? "VermilionBrush" : "InkBrush"),
            Tag = MarkdownLibraryParser.StripInline(markdown)
        };
        RegisterReaderText(text, header ? ReaderTextRole.TableHeader : ReaderTextRole.TableBody);
        AppendInlines(text, markdown); return text;
    }

    private Border CellBorder(Control child, bool shaded)
    {
        var border = new Border { Child = child };
        RegisterReaderSurface(border, ReaderSurface.TableCell, shaded);
        return border;
    }

    private void AppendInlines(SelectableTextBlock tb, string markdown)
    {
        // Keep explicit line breaks and safely recognize the common table <br> marker.
        markdown = System.Text.RegularExpressions.Regex.Replace(markdown, "<br\\s*/?>", "  \n", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var document = Markdown.Parse(markdown, LibraryMarkdownLayout.InlinePipeline);
        foreach (var leaf in document.Descendants<LeafBlock>())
            if (leaf.Inline is { } inline) AppendParsedInlines(tb, inline, false, false);
    }

    private void AppendParsedInlines(SelectableTextBlock tb, ContainerInline inline, bool bold, bool italic)
    {
        var inlines = tb.Inlines ??= [];
        foreach (var child in inline)
        {
            switch (child)
            {
                case LinkInline link:
                    var label = LibraryMarkdownLayout.PlainInline(link);
                    if (link.IsImage) { inlines.Add(new Run(label)); break; }
                    var target = link.Url ?? "";
                    var words = System.Text.RegularExpressions.Regex.Split(label, "(\\s+)");
                    foreach (var word in words)
                    {
                        if (string.IsNullOrWhiteSpace(word)) { inlines.Add(new Run(word)); continue; }
                        var control = new TextBlock
                        {
                            Text = word, Foreground = AvaloniaThemeManager.Brush("VermilionBrush"),
                            TextDecorations = TextDecorations.Underline, Cursor = new Cursor(StandardCursorType.Hand),
                            FontWeight = bold ? FontWeight.Bold : FontWeight.SemiBold,
                            FontStyle = italic ? FontStyle.Italic : FontStyle.Normal, Focusable = true, Tag = target,
                            VerticalAlignment = VerticalAlignment.Center
                        };
                        RegisterReaderLink(control, tb);
                        AutomationProperties.SetName(control, label); ToolTip.SetTip(control, target);
                        control.PointerPressed += (_, _) => HandleLinkNavigation(target, label);
                        control.KeyDown += (_, e) =>
                        {
                            if (e.Key is Key.Enter or Key.Space) { HandleLinkNavigation(target, label); e.Handled = true; }
                        };
                        inlines.Add(new InlineUIContainer(control));
                    }
                    break;
                case EmphasisInline emphasis:
                    AppendParsedInlines(tb, emphasis, bold || emphasis.DelimiterCount >= 2, italic || emphasis.DelimiterCount == 1); break;
                case CodeInline code:
                    inlines.Add(new Run(code.Content) { FontFamily = new FontFamily("Consolas,Menlo,monospace"), Background = AvaloniaThemeManager.Brush("SageBrush") }); break;
                case LiteralInline literal:
                    var run = new Run(literal.Content.ToString()) { FontWeight = bold ? FontWeight.Bold : tb.FontWeight, FontStyle = italic ? FontStyle.Italic : tb.FontStyle };
                    RegisterReaderInline(run, tb, bold);
                    inlines.Add(run); break;
                case LineBreakInline line:
                    if (line.IsHard) inlines.Add(new LineBreak()); else inlines.Add(new Run(" ")); break;
                case ContainerInline nested:
                    AppendParsedInlines(tb, nested, bold, italic); break;
            }
        }
    }
}
