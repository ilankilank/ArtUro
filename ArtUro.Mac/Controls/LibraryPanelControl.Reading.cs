using AtelierIndexDesktop.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AtelierIndexDesktop.Controls;

internal static class LibraryContentsPresentation
{
    // Only an explicit introductory contents heading followed by linked list items
    // is folded. Narrative summaries and ordinary lists remain ordinary text.
    internal static (int Start, int End)? FindInitialContents(IReadOnlyList<LibraryBlock> blocks)
    {
        for (var i = 0; i < Math.Min(blocks.Count, 8); i++)
        {
            var block = blocks[i];
            if (block.Kind == LibraryBlockKind.Rule) continue;
            if (block.Kind != LibraryBlockKind.Heading) break;
            var name = MarkdownLibraryParser.StripInline(block.Text).Trim().TrimEnd(':').Trim().ToUpperInvariant();
            if (i == 0 || block.Level != 2 || name is not ("PROSPETTO DEI CONTENUTI" or "INDICE" or "INDICE DEI CONTENUTI" or "SOMMARIO" or "CONTENUTI" or "TABLE OF CONTENTS")) continue;
            var end = i + 1;
            while (end < blocks.Count && blocks[end].Kind == LibraryBlockKind.ListItem)
            {
                var first = blocks[end].Children.FirstOrDefault();
                if (first?.Kind != LibraryBlockKind.Paragraph || !System.Text.RegularExpressions.Regex.IsMatch(first.Text, @"\[[^\]]+\]\(#[^)]+\)")) return null;
                end++;
            }
            return end > i + 1 ? (i, end) : null;
        }
        return null;
    }
}

public partial class LibraryPanelControl
{
    private Flyout OutlineFlyout => (Flyout)OutlineButton.Flyout!;
    private Flyout DocumentActionsFlyout => (Flyout)DocumentMenuButton.Flyout!;
    private readonly List<(Expander Expander, StackPanel Body)> _foldedContents = [];

    private Control CreateInitialContents(IReadOnlyList<LibraryBlock> blocks, int start, int end)
    {
        var body = new StackPanel { Spacing = 4 };
        var header = new TextBlock { Text = "Prospetto dei contenuti", Foreground = AvaloniaThemeManager.Brush("ReaderHeadingBrush") };
        RegisterReaderText(header, ReaderTextRole.Label);
        var expander = new Expander
        {
            Header = header,
            Content = body, IsExpanded = false, Classes = { "editorial-expander" }, Tag = "LibraryInitialContents"
        };
        _outlineItems.Add(("  " + MarkdownLibraryParser.StripInline(blocks[start].Text), expander));
        for (var index = start + 1; index < end; index++) body.Children.Add(RenderLibraryBlock(blocks[index]));
        _foldedContents.Add((expander, body));
        return new Border
        {
            Child = expander, BorderBrush = AvaloniaThemeManager.Brush("BorderSubtleBrush"),
            BorderThickness = new Thickness(0, 1), Margin = new Thickness(0, 8), Padding = new Thickness(0, 2)
        };
    }

    private void RevealReaderElement(Control target)
    {
        foreach (var (expander, body) in _foldedContents)
            if (target == expander || body.GetLogicalDescendants().Any(child => ReferenceEquals(child, target))) expander.IsExpanded = true;
        EnsureReaderTargetRealized(target);
        target.BringIntoView();
        Dispatcher.UIThread.Post(() => { if (target.IsAttachedToVisualTree()) target.BringIntoView(); }, DispatcherPriority.Loaded);
    }
}
