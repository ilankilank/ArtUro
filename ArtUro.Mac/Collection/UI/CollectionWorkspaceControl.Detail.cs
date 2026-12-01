using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Persistence;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace AtelierIndexDesktop.Collection.UI;

public partial class CollectionWorkspaceControl
{
    private sealed record DetailText(string Title, string Artist, string Notes);
    private sealed record DetailDraft(DetailText Text, DetailText Baseline);
    private readonly Dictionary<string, DetailDraft> _detailDrafts = [];
    private DetailText? _detailBaseline;
    private bool _detailLoading, _resizingDetail;
    private double _preferredDetailWidth = 340, _detailDragStartX, _detailDragStartWidth;
    private bool? _galleryToolbarCompact;
    public event Action<string, string>? OpenNotebookRequested;

    private void InitializeEditorialDetail()
    {
        DetailScrollContent.Bind(WidthProperty, new Binding("Bounds.Width")
        {
            Source = DetailDrawer, Converter = new FuncValueConverter<double, double>(width => Math.Max(0, width - 42))
        });
        foreach (var box in new[] { DetailTitleBox, DetailArtistBox, DetailNotesBox, NewTagBox })
            box.Resources["TextControlBorderBrushFocused"] = AvaloniaThemeManager.Brush("VermilionBrush");
        SizeChanged += (_, _) => ArrangeDetailLayout();
        CollectionGalleryPanel.SizeChanged += (_, _) => ArrangeGalleryToolbar();
    }

    private DetailText ReadDetailText() => new(DetailTitleBox.Text ?? "", DetailArtistBox.Text ?? "", DetailNotesBox.Text ?? "");
    private void RememberDetailDraft()
    {
        if (_detailLoading || _selectedItem is null || _detailBaseline is null) return;
        var text = ReadDetailText();
        if (text == _detailBaseline) _detailDrafts.Remove(_selectedItem.Id);
        else _detailDrafts[_selectedItem.Id] = new(text, _detailBaseline);
    }
    private void OnDetailTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_detailLoading || _detailBaseline is null) return;
        RememberDetailDraft(); UpdateDetailSaveState();
    }
    private void UpdateDetailSaveState()
    {
        var dirty = _detailBaseline is not null && ReadDetailText() != _detailBaseline;
        BtnSaveDetail.IsEnabled = _selectedItem is not null && dirty;
        DetailSaveStateText.Text = dirty ? "Modifiche da salvare" : "Tutte le modifiche salvate";
        if (dirty) SaveSuccessBadge.IsVisible = false;
    }

    private void LoadEditorialDetail(CollectionItem requested)
    {
        RememberDetailDraft();
        var sameItem = _selectedItem?.Id == requested.Id;
        var savedBadgeVisible = SaveSuccessBadge.IsVisible;
        var offset = DetailScrollViewer.Offset;
        var item = CollectionDatabase.Instance.GetItem(requested.Id) ?? requested;
        _detailLoading = true;
        _selectedItem = item;
        _detailBaseline = new(item.Title, item.Artist, item.Notes);
        var text = _detailBaseline;
        if (_detailDrafts.TryGetValue(item.Id, out var draft))
        {
            // Refresh untouched fields from the catalogue without replacing local edits.
            text = new(draft.Text.Title == draft.Baseline.Title ? item.Title : draft.Text.Title,
                draft.Text.Artist == draft.Baseline.Artist ? item.Artist : draft.Text.Artist,
                draft.Text.Notes == draft.Baseline.Notes ? item.Notes : draft.Text.Notes);
        }
        DetailTitleBox.Text = text.Title; DetailArtistBox.Text = text.Artist; DetailNotesBox.Text = text.Notes;
        DetailResolutionText.Text = "Risoluzione: " + item.ResolutionString;
        DetailSizeText.Text = $"{item.FileSizeString} · {item.PreferredAsset?.MimeType ?? "Formato non noto"}";
        DetailSourceText.Text = string.IsNullOrWhiteSpace(item.SourceName) ? "File locale" : "Fonte: " + item.SourceName;
        DetailPathText.Text = item.PreferredAssetPath ?? "File non disponibile";
        TrashItemButton.Content = item.IsTrash ? "Ripristina dal Cestino" : "Sposta nel Cestino";
        DeletePermanentlyButton.IsVisible = item.IsTrash;
        SaveSuccessBadge.IsVisible = sameItem && savedBadgeVisible;
        DetailDrawer.IsVisible = true;
        RenderEditorialDetailTags(item);
        RenderEditorialDetailCollections(item);
        UpdateMonographButtonForCurrentDetail();
        LoadLocalThumbnailAsync(item.PreferredAssetPath, DetailImage);
        _detailLoading = false;
        RememberDetailDraft(); UpdateDetailSaveState(); ArrangeDetailLayout(); UpdateCardSelectionHighlights();
        if (sameItem) DetailScrollViewer.Offset = offset;
        else { DetailScrollViewer.Offset = default; DetailFileExpander.IsExpanded = false; DetailCollectionsExpander.IsExpanded = false; DetailTagInputRow.IsVisible = false; }
    }

    private void RenderEditorialDetailTags(CollectionItem item)
    {
        DetailTagsPanel.Children.Clear();
        foreach (var tag in item.Tags)
        {
            var content = new Grid { ColumnDefinitions = new ColumnDefinitions("*,14") };
            content.Children.Add(new TextBlock { Text = tag, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            var close = CreateSidebarGlyph("Close", 11); Grid.SetColumn(close, 1); content.Children.Add(close);
            var button = new Button { Content = content, Classes = { "editorial-secondary" }, MinHeight = 28, Padding = new Thickness(7, 3), Margin = new Thickness(0, 0, 6, 4) };
            button.Bind(MaxWidthProperty, new Binding("Bounds.Width") { Source = DetailDrawer, Converter = new FuncValueConverter<double, double>(width => Math.Max(40, width - 44)) });
            ToolTip.SetTip(button, "Rimuovi tag: " + tag); AutomationProperties.SetName(button, "Rimuovi tag " + tag);
            button.Click += (_, _) => { _manager.RemoveTag(item.Id, tag); RefreshDetailTags(item); };
            DetailTagsPanel.Children.Add(button);
        }
    }

    private void RenderEditorialDetailCollections(CollectionItem item)
    {
        DetailCollectionsPanel.Children.Clear();
        var collections = _manager.GetCollections();
        foreach (var collection in collections)
        {
            var check = new CheckBox
            {
                Content = new TextBlock { Text = collection.Name, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis },
                Classes = { "collection-tag", "collection-folder-option" }, IsChecked = item.CollectionIds.Contains(collection.Id), Tag = collection.Id
            };
            ToolTip.SetTip(check, collection.Name);
            check.IsCheckedChanged += (_, _) =>
            {
                _manager.ToggleItemCollection(collection.Id, item.Id, check.IsChecked == true);
                UpdateDetailCollectionsSummary();
            };
            DetailCollectionsPanel.Children.Add(check);
        }
        if (collections.Count == 0) DetailCollectionsPanel.Children.Add(new TextBlock { Text = "Crea una collezione dal pannello Raccolta.", FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush") });
        UpdateDetailCollectionsSummary();
    }
    private void UpdateDetailCollectionsSummary()
    {
        if (_selectedItem is null) return;
        var memberships = CollectionDatabase.Instance.GetItem(_selectedItem.Id)?.CollectionIds ?? [];
        var names = _manager.GetCollections().Where(collection => memberships.Contains(collection.Id)).Select(collection => collection.Name).ToArray();
        DetailCollectionsSummaryText.Text = names.Length == 0 ? "Nessuna collezione" : string.Join(" · ", names);
        ToolTip.SetTip(DetailCollectionsSummaryText, DetailCollectionsSummaryText.Text);
    }
    private void SaveEditorialDetail()
    {
        if (_selectedItem is null) return;
        try
        {
            var text = ReadDetailText();
            CollectionDatabase.Instance.UpdateDetails(_selectedItem.Id, text.Title.Trim(), text.Artist.Trim(), text.Notes);
            _detailDrafts.Remove(_selectedItem.Id);
            _detailBaseline = new(text.Title.Trim(), text.Artist.Trim(), text.Notes);
            _detailLoading = true; DetailTitleBox.Text = _detailBaseline.Title; DetailArtistBox.Text = _detailBaseline.Artist; _detailLoading = false;
            UpdateDetailSaveState();
            SaveSuccessBadge.IsVisible = true;
            StatusMessage.Text = "Modifiche salvate con successo.";
            _saveSuccessTimer?.Stop();
            _saveSuccessTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
            _saveSuccessTimer.Tick += (_, _) => { _saveSuccessTimer.Stop(); SaveSuccessBadge.IsVisible = false; };
            _saveSuccessTimer.Start();
            _manager.NotifyCollectionChanged(); ReloadData();
        }
        catch (Exception ex) { DetailSaveStateText.Text = "Salvataggio non riuscito"; StatusMessage.Text = ex.Message; }
    }
    private void OnToggleDetailTagInputClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        DetailTagInputRow.IsVisible = !DetailTagInputRow.IsVisible;
        if (DetailTagInputRow.IsVisible) NewTagBox.Focus();
    }
    private void OnOpenDetailNotebookClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        RememberDetailDraft(); OpenNotebookRequested?.Invoke(_selectedItem.Id, DetailNotesBox.Text ?? "");
    }
    internal void SynchronizeNotebookNote(string itemId, string notes)
    {
        if (_detailDrafts.TryGetValue(itemId, out var draft))
            _detailDrafts[itemId] = new(draft.Text with { Notes = notes }, draft.Baseline with { Notes = notes });
        if (_selectedItem?.Id != itemId || _detailBaseline is null) return;
        _detailBaseline = _detailBaseline with { Notes = notes };
        _detailLoading = true; DetailNotesBox.Text = notes; _detailLoading = false;
        RememberDetailDraft(); UpdateDetailSaveState();
    }
    private string? GetViewerNoteContent(string itemId)
    {
        if (_selectedItem?.Id == itemId && _detailBaseline is not null) return DetailNotesBox.Text ?? "";
        return _detailDrafts.TryGetValue(itemId, out var draft) ? draft.Text.Notes : null;
    }
    private void ArrangeDetailLayout()
    {
        if (DetailDrawer is null || Bounds.Width <= 0) return;
        var compact = Bounds.Width < (CollectionSidebar.IsVisible ? 1040 : 760);
        Grid.SetColumn(DetailDrawer, compact ? 0 : 3); Grid.SetColumnSpan(DetailDrawer, compact ? 4 : 1);
        DetailDrawer.HorizontalAlignment = HorizontalAlignment.Right;
        DetailDrawer.ZIndex = 40;
        CollectionColumns.ColumnDefinitions[3].Width = compact ? new GridLength(0) : GridLength.Auto;
        DetailDrawer.Width = Math.Min(_preferredDetailWidth, Bounds.Width);
    }
    private void OnDetailResizePressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _resizingDetail = true; _detailDragStartX = e.GetPosition(this).X; _detailDragStartWidth = DetailDrawer.Bounds.Width;
        e.Pointer.Capture(DetailResizeHandle); e.Handled = true;
    }
    private void ArrangeGalleryToolbar()
    {
        var compact = CollectionGalleryPanel.Bounds.Width < 680;
        if (_galleryToolbarCompact == compact) return;
        _galleryToolbarCompact = compact;
        GalleryToolbarGrid.ColumnDefinitions = new ColumnDefinitions(compact ? "*,Auto" : "*,Auto,Auto");
        GalleryToolbarGrid.RowDefinitions = new RowDefinitions(compact ? "Auto,Auto" : "Auto");
        Grid.SetColumnSpan(SearchBox, compact ? 2 : 1);
        SearchBox.Margin = new Thickness(0, 0, compact ? 0 : 10, 0);
        Grid.SetRow(GalleryDisplayOptions, compact ? 1 : 0);
        Grid.SetColumn(GalleryDisplayOptions, compact ? 0 : 1);
        Grid.SetColumnSpan(GalleryDisplayOptions, 1);
        GalleryDisplayOptions.Margin = new Thickness(0, compact ? 6 : 0, 8, 0);
        Grid.SetRow(GallerySelectionActions, compact ? 1 : 0);
        Grid.SetColumn(GallerySelectionActions, compact ? 1 : 2);
        GallerySelectionActions.Margin = new Thickness(0, compact ? 6 : 0, 0, 0);
    }
    private void OnDetailResizeMoved(object? sender, PointerEventArgs e)
    {
        if (!_resizingDetail) return;
        _preferredDetailWidth = Math.Clamp(_detailDragStartWidth + _detailDragStartX - e.GetPosition(this).X, 300, 440);
        ArrangeDetailLayout(); e.Handled = true;
    }
    private void OnDetailResizeReleased(object? sender, PointerReleasedEventArgs e)
    {
        _resizingDetail = false; e.Pointer.Capture(null); e.Handled = true;
    }
}
