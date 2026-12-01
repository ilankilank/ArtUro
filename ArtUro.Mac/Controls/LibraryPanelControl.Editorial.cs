using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using AtelierIndexDesktop.Services;

namespace AtelierIndexDesktop.Controls;

internal sealed record LibraryDocumentEntry(MarkdownDocument Document)
{
    public string DisplayTitle => LibraryEditorialPresentation.NavigationTitle(Document);
    public string FullTitle => Document.Title;
    public string Location => LibraryEditorialPresentation.Location(Document);
}

internal static class LibraryEditorialPresentation
{
    internal static string NavigationTitle(MarkdownDocument document)
    {
        var artist = LibraryMarkdownLayout.DocumentArtist(document);
        if (!string.IsNullOrWhiteSpace(artist)) return artist;
        var title = document.Title;
        return title.Any(char.IsLetter) && !title.Any(char.IsLower) ? MarkdownLibraryParser.ToTitleCase(title) : title;
    }

    internal static string Location(MarkdownDocument document)
    {
        var parts = document.RelativePath.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1
            ? string.Join(" › ", parts[..^1].Select(part => System.Text.RegularExpressions.Regex.Replace(part, @"^\d+_", "").Replace('_', ' ')))
            : "Biblioteca";
    }
}

public partial class LibraryPanelControl
{
    private bool _synchronizingDocumentSelection;
    private bool _lastExplorerNarrow;
    private double _savedExplorerWidth = 216;
    private string _lastFindQuery = "";
    private readonly Dictionary<Control, IDisposable> _treeExpansionBindings = [];

    private void InitializeEditorialLibrary()
    {
        // Expansion is shared by the native arrow, keyboard and the all-folders command.
        // Bind on the container so a native value cannot mask a lower-priority style binding.
        DocumentTreeView.ContainerPrepared += OnLibraryContainerPrepared;
        DocumentTreeView.ContainerClearing += OnLibraryContainerClearing;
        foreach (var box in new[] { SearchBox, FindTextBox })
        {
            box.Resources["TextControlBorderBrushFocused"] = AvaloniaThemeManager.Brush("VermilionBrush");
            box.Resources["TextControlBackgroundFocused"] = AvaloniaThemeManager.Brush("CardBrush");
        }
        FindTextBox.TextChanged += (_, _) => RefreshFindMatches(reset: true);
    }

    private void OnLibraryContainerPrepared(object? sender, ContainerPreparedEventArgs args)
    {
        if (args.Container is not TreeViewItem container || container.DataContext is not LibraryTreeItem item) return;
        container.ContainerPrepared -= OnLibraryContainerPrepared;
        container.ContainerClearing -= OnLibraryContainerClearing;
        container.ContainerPrepared += OnLibraryContainerPrepared;
        container.ContainerClearing += OnLibraryContainerClearing;
        if (_treeExpansionBindings.Remove(container, out var previous)) previous.Dispose();
        _treeExpansionBindings[container] = container.Bind(TreeViewItem.IsExpandedProperty, new Binding(nameof(LibraryTreeItem.IsExpanded)) { Source = item, Mode = BindingMode.TwoWay });
    }
    private void OnLibraryContainerClearing(object? sender, ContainerClearingEventArgs args)
    {
        if (args.Container is TreeViewItem container)
        {
            container.ContainerPrepared -= OnLibraryContainerPrepared;
            container.ContainerClearing -= OnLibraryContainerClearing;
        }
        if (_treeExpansionBindings.Remove(args.Container, out var binding)) binding.Dispose();
    }

    private static IEnumerable<LibraryTreeItem> TreeItems(IEnumerable<LibraryTreeItem> roots)
    {
        foreach (var root in roots)
        {
            yield return root;
            foreach (var child in TreeItems(root.Children)) yield return child;
        }
    }

    private void UpdateTreeCollapseButton()
    {
        var anyExpanded = TreeItems(_treeRootItems).Any(item => item.IsFolder && item.IsExpanded);
        CollapseAllButton.Content = anyExpanded ? "Comprimi" : "Espandi";
    }

    private void SynchronizeDocumentSelection(MarkdownDocument document)
    {
        LibraryTreeItem? Find(IEnumerable<LibraryTreeItem> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Document?.Path.Equals(document.Path, StringComparison.OrdinalIgnoreCase) == true) return node;
                var found = Find(node.Children);
                if (found is not null) { node.IsExpanded = true; return found; }
            }
            return null;
        }
        _synchronizingDocumentSelection = true;
        try
        {
            var target = Find(_treeRootItems);
            var expanded = TreeItems(_treeRootItems).Where(item => item.IsFolder && item.IsExpanded).ToHashSet();
            DocumentTreeView.SelectedItem = target;
            // Native selection may expand branches while locating an unrealized item.
            // Keep only the user's open branches and the path explicitly revealed above.
            foreach (var folder in TreeItems(_treeRootItems).Where(item => item.IsFolder)) folder.IsExpanded = expanded.Contains(folder);
            DocumentListBox.SelectedItem = DocumentListBox.Items.OfType<LibraryDocumentEntry>().FirstOrDefault(entry => entry.Document.Path.Equals(document.Path, StringComparison.OrdinalIgnoreCase));
        }
        finally { _synchronizingDocumentSelection = false; }
    }

    private void OnDocumentIndexKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        var document = sender == DocumentTreeView
            ? (DocumentTreeView.SelectedItem as LibraryTreeItem)?.Document
            : (DocumentListBox.SelectedItem as LibraryDocumentEntry)?.Document;
        if (document is null) return;
        DisplayDocument(document);
        if (IsNarrow) { _explorerVisible = false; ApplyExplorerVisibility(); }
        e.Handled = true;
    }

    private void SetFindVisible(bool visible)
    {
        LibraryFindBar.IsVisible = visible;
        if (visible) { if (IsNarrow) { _explorerVisible = false; ApplyExplorerVisibility(); } FindTextBox.Focus(); }
        else { FindTextBox.Text = ""; ClearFindDecoration(); ToggleFindButton.Focus(); }
    }
    private void OnToggleFindClicked(object? sender, RoutedEventArgs e) => SetFindVisible(!LibraryFindBar.IsVisible);
    private void OnCloseFindClicked(object? sender, RoutedEventArgs e) => SetFindVisible(false);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control) && _currentDocument is not null)
        { SetFindVisible(true); e.Handled = true; }
        else if (e.Key == Key.Escape && LibraryFindBar.IsVisible)
        { SetFindVisible(false); e.Handled = true; }
    }

    private void ClearFindDecoration()
    {
        foreach (var element in _findMatchElements) element.Classes.Remove("library-find-current");
    }
    private void RefreshFindMatches(bool reset)
    {
        var query = FindTextBox.Text?.Trim() ?? "";
        ClearFindDecoration();
        _findMatchElements.Clear();
        if (reset || !query.Equals(_lastFindQuery, StringComparison.OrdinalIgnoreCase)) _currentFindIndex = -1;
        _lastFindQuery = query;
        if (query.Length > 0)
        {
            foreach (var child in GetDocumentTextBlocks())
                if (IsReaderVariantVisible(child) && ((child.Tag as string) ?? child.Text)?.Contains(query, StringComparison.OrdinalIgnoreCase) == true)
                    _findMatchElements.Add(child);
            foreach (var (_, body) in _foldedContents.Where(contents => !contents.Expander.IsExpanded))
                foreach (var child in body.GetLogicalDescendants().OfType<SelectableTextBlock>())
                    if (((child.Tag as string) ?? child.Text)?.Contains(query, StringComparison.OrdinalIgnoreCase) == true && !_findMatchElements.Contains(child))
                        _findMatchElements.Add(child);
        }
        if (_currentFindIndex >= _findMatchElements.Count) _currentFindIndex = -1;
        UpdateFindStatus();
    }
    private void UpdateFindStatus()
    {
        FindMatchStatusText.Text = _lastFindQuery.Length == 0 ? "" : _findMatchElements.Count == 0 ? "0 risultati" : _currentFindIndex < 0 ? $"{_findMatchElements.Count} passaggi" : $"{_currentFindIndex + 1} / {_findMatchElements.Count}";
        FindNextButton.IsEnabled = _findMatchElements.Count > 0;
    }
}
