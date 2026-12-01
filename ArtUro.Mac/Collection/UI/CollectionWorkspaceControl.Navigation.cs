using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Persistence;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AtelierIndexDesktop.Collection.UI;

public partial class CollectionWorkspaceControl
{
    private List<string> _viewerIds = [];
    private int _viewerIndex = -1;
    private string? _openingItemId;
    internal CollectionItem? VisibleArtwork => ImageViewer.VisibleArtwork;

    private List<string> ReadGalleryOrder(string? search) =>
        _currentTab == CollectionSectionTab.Duplicates
            ? _currentItems.Select(item => item.Id).ToList()
            : CollectionDatabase.Instance.QueryItemIds(search, _selectedArchivePrefix, _selectedCollectionId,
                _selectedTag, _sizeFilterMode, _currentTab == CollectionSectionTab.Trash, _sortMode,
                _smartFilterMode, _selectedTags, IncludeArchiveSubfolders);

    internal Task OpenImageAsync(CollectionItem item, Control? origin = null)
    {
        _cardDetailTimer?.Stop();
        RememberDetailDraft();
        if (!ImageViewer.IsVisible)
        {
            _galleryOffset = ContentScrollViewer.Offset;
            _viewerOrigin = origin;
        }
        // Keep the filtered order stable while downloads or a scan update the catalogue.
        // Only the current artwork needs its full record and original bitmap.
        _viewerIds = ReadGalleryOrder(_gallerySearch);
        _viewerIndex = _viewerIds.IndexOf(item.Id);
        if (_viewerIndex < 0 && item.PreferredAssetPath is { } path &&
            CollectionDatabase.Instance.GetItemByFilePath(path) is { } linked)
            _viewerIndex = _viewerIds.IndexOf(linked.Id);
        _openingItemId = _viewerIndex >= 0 ? _viewerIds[_viewerIndex] : null;
        CollectionBrowser.IsVisible = false;
        ImageViewer.IsVisible = true;
        ImageViewer.SetNavigation(_viewerIndex, _viewerIds.Count);
        return ImageViewer.OpenAsync(item);
    }

    private async void MoveViewer(int direction)
    {
        if (_viewerIndex < 0) return;
        int next = _viewerIndex + direction;
        while (next >= 0 && next < _viewerIds.Count)
        {
            var item = CollectionDatabase.Instance.GetItem(_viewerIds[next], _selectedArchivePrefix, IncludeArchiveSubfolders);
            if (item is not null)
            {
                _viewerIndex = next;
                ImageViewer.SetNavigation(_viewerIndex, _viewerIds.Count);
                await ImageViewer.OpenAsync(item);
                return;
            }
            // A permanent deletion may have arrived since the viewer opened.
            _viewerIds.RemoveAt(next);
            if (direction < 0) { _viewerIndex--; next--; }
        }
        ImageViewer.SetNavigation(_viewerIndex, _viewerIds.Count);
    }

    private void CloseImageViewer()
    {
        if (!ImageViewer.IsVisible) return;
        var id = _viewerIndex >= 0 ? _viewerIds[_viewerIndex] : null;
        var index = _viewerIndex;
        var origin = _viewerOrigin;
        var sameItem = id == _openingItemId;
        _viewerIds = [];
        _viewerIndex = -1;
        _viewerOrigin = null;
        ImageViewer.Clear();
        ImageViewer.IsVisible = false;
        CollectionBrowser.IsVisible = true;
        if (TopLevel.GetTopLevel(this) is null) return;

        var pageBefore = _page;
        if (id is not null && _currentTab != CollectionSectionTab.Duplicates)
        {
            if (_refreshPending) index = ReadGalleryOrder(SearchBox.Text?.Trim()).IndexOf(id);
            if (index >= 0) _page = index / PageSize;
        }
        if (_refreshPending) Refresh();
        else if (_page != pageBefore) ReloadData();
        Dispatcher.UIThread.Post(() =>
        {
            if (ImageViewer.IsVisible || TopLevel.GetTopLevel(this) is null) return;
            var card = _currentTab == CollectionSectionTab.Duplicates
                ? DuplicatesContainer.GetVisualDescendants().OfType<Border>().FirstOrDefault(c => id is not null && Equals(c.Tag, id))
                : CardsContainer.Children.FirstOrDefault(c => Equals(c.Tag, id));
            if (card is not null)
            {
                card.Focus(NavigationMethod.Directional);
                if (sameItem && _page == pageBefore)
                {
                    ContentScrollViewer.Offset = _galleryOffset;
                    var top = card.TranslatePoint(default, ContentScrollViewer)?.Y;
                    if (top < ContentScrollViewer.Viewport.Height && top + card.Bounds.Height > 0) return;
                }
                card.BringIntoView();
            }
            else if (origin?.IsEffectivelyVisible == true && origin.IsAttachedToVisualTree()) origin.Focus();
            else SidebarDrawerTabButton.Focus();
        }, DispatcherPriority.Loaded);
    }

    private async void OnGalleryCardKeyDown(object? sender, KeyEventArgs e)
    {
        if (sender is not Border card || e.Source != card || e.KeyModifiers != KeyModifiers.None) return;
        var local = CardsContainer.Children.IndexOf(card);
        if (local < 0 || local >= _currentItems.Count) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await OpenImageAsync(_currentItems[local], card);
            return;
        }
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return;
        e.Handled = true;
        _cardDetailTimer?.Stop();

        var cards = CardsContainer.Children;
        int count = cards.Count;
        int columns = cards.TakeWhile(c => c.Bounds.Y == cards[0].Bounds.Y).Count();
        var target = e.Key switch
        {
            Key.Left => local - 1,
            Key.Right => local + 1,
            Key.Up => local - columns,
            Key.Down when (local / columns + 1) * columns < count => Math.Min(local + columns, count - 1),
            _ => count
        };
        if (target < 0 || target >= count)
        {
            var nextPage = _page + (target < 0 ? -1 : 1);
            if (nextPage < 0 || nextPage * PageSize >= _galleryItemCount) return;
            _page = nextPage;
            ReloadData();
            if (cards.Count == 0) return;
            CardsContainer.UpdateLayout();
            target = e.Key switch
            {
                Key.Left => cards.Count - 1,
                Key.Right => 0,
                Key.Up => Math.Min(cards.TakeWhile(c => c.Bounds.Y < cards[^1].Bounds.Y).Count() + local, cards.Count - 1),
                _ => Math.Min(local % columns, cards.Count - 1)
            };
        }
        cards[target].Focus(NavigationMethod.Directional);
        cards[target].BringIntoView();
    }
}
