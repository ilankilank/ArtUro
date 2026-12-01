using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Presenters;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace AtelierIndexDesktop.Controls;

public partial class LibraryPanelControl
{
    private readonly List<Control> _readerDocumentRoots = [];
    private readonly HashSet<Control> _readerDocumentRootSet = [];
    private sealed record ReaderBlock(Control Content);
    private sealed class ReaderBlockPresenter(LibraryPanelControl owner) : Border
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            // ScrollIntoView first measures a virtual item with infinite width.
            // Rich responsive tables must use the actual text column even then.
            var width = owner.ReaderContent.Bounds.Width;
            if (width > 0) availableSize = availableSize.WithWidth(Math.Min(width, availableSize.Width));
            return base.MeasureOverride(availableSize);
        }
    }
    private ItemsControl? _readerVirtualItems;
    internal bool UsesVirtualReader => _readerVirtualItems?.Parent is not null;

    private void PresentReaderDocument()
    {
        _readerDocumentRootSet.Clear();
        foreach (var root in _readerDocumentRoots) _readerDocumentRootSet.Add(root);
        if (_readerVirtualItems is not null) _readerVirtualItems.ItemsSource = null;
        ReaderContent.Children.Clear();
        if (_mobile && _readerDocumentRoots.Count >= 40)
        {
            _readerVirtualItems ??= new ItemsControl
            {
                ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel { CacheLength = 1 }),
                ItemContainerTheme = new ControlTheme(typeof(ContentPresenter))
                {
                    Setters = { new Setter(ContentPresenter.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch) }
                },
                ItemTemplate = new FuncDataTemplate<ReaderBlock>((block, _) =>
                {
                    if (block is null) return null;
                    // A recycled presenter releases its wrapper, while the document
                    // retains the rich control and its selection/expanded state.
                    if (block.Content.Parent is Border previous) previous.Child = null;
                    return new ReaderBlockPresenter(this) { Child = block.Content, Margin = new Thickness(0, 0, 0, 6) };
                })
            };
            // Native viewport virtualization keeps complex blocks out of the render
            // tree while retaining their controls, anchors, selection and formatting.
            _readerVirtualItems.ItemsSource = _readerDocumentRoots.Select(root => new ReaderBlock(root)).ToArray();
            ReaderContent.Children.Add(_readerVirtualItems);
        }
        else foreach (var root in _readerDocumentRoots) ReaderContent.Children.Add(root);
    }

    internal IEnumerable<SelectableTextBlock> GetDocumentTextBlocks()
    {
        foreach (var root in _readerDocumentRoots)
        {
            if (root is SelectableTextBlock text) yield return text;
            foreach (var child in root.GetLogicalDescendants().OfType<SelectableTextBlock>()) yield return child;
        }
    }

    private bool IsReaderVariantVisible(Control text)
    {
        // An unrealized block is searchable. Only an explicitly hidden responsive
        // variant is excluded, so a table is not counted twice on a phone.
        if (!text.IsVisible) return false;
        if (_readerDocumentRootSet.Contains(text)) return true;
        foreach (var parent in text.GetLogicalAncestors().OfType<Control>())
        {
            if (_readerDocumentRootSet.Contains(parent)) return parent.IsVisible;
            if (ReferenceEquals(parent, ReaderContent) || ReferenceEquals(parent, _readerVirtualItems)) break;
            if (!parent.IsVisible) return false;
        }
        return true;
    }

    internal void EnsureReaderTargetRealized(Control target)
    {
        var items = _readerVirtualItems;
        if (!UsesVirtualReader || items is null) return;
        var ancestors = target.GetLogicalAncestors().OfType<Control>().ToHashSet();
        var index = _readerDocumentRoots.FindIndex(root => ReferenceEquals(root, target) || ancestors.Contains(root));
        if (index >= 0)
        {
            // Rebase distant jumps using the document extent. Avalonia 11.3's
            // backwards estimate from mixed block heights can become negative.
            var panel = items.GetVisualDescendants().OfType<VirtualizingStackPanel>().FirstOrDefault();
            if (panel is not null && index < panel.FirstRealizedIndex)
            {
                var origin = items.TranslatePoint(default, ReaderScrollViewer);
                var documentTop = ReaderScrollViewer.Offset.Y + (origin?.Y ?? 0);
                var estimatedPosition = items.Bounds.Height * index / Math.Max(1, _readerDocumentRoots.Count);
                ReaderScrollViewer.Offset = new Vector(0, Math.Max(0, documentTop + estimatedPosition));
                UpdateLayout();
            }
            items.ScrollIntoView(index);
        }
    }
}
