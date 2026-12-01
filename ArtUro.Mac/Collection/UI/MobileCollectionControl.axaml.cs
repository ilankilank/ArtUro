using Avalonia.VisualTree;
using AtelierIndexDesktop.Controls;
using Orientation = Avalonia.Layout.Orientation;
using CheckBox = Avalonia.Controls.CheckBox;
using AtelierIndexDesktop.Collection.Persistence;
using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Services;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Button = Avalonia.Controls.Button;

namespace AtelierIndexDesktop.Collection.UI;

public partial class MobileCollectionControl : UserControl
{
    private readonly CollectionManager _manager = CollectionManager.Instance;
    private CollectionSectionTab _currentTab = CollectionSectionTab.AllItems;
    private int _sizeFilterMode = 0;
    private bool _isInitialized;
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private readonly DispatcherTimer _collectionRefreshTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private volatile bool _mobilePageActive = true;
    private int _collectionRefreshPending = 1;
    private int _collectionRefreshQueued;
    private string? _detailId;
    private TextBox? _detailTitle, _detailArtist, _detailNotes;
    private bool _detailDirty;
    private (string Title, string Artist, string Notes) _detailSnapshot;
    private Image? _previewImage;
    private double _cardWidth = 160;
    private StackPanel? _detailFields, _detailSummary;
    private TextBlock? _readTitle, _readArtist, _readNotes;

    private void ArrangeMobile()
    {
        GalleryPane.IsVisible = !DetailOverlay.IsVisible;
        Classes.Set("compact-gallery", Bounds.Width >= 600 && Bounds.Height < 400);
        if (_previewImage is not null)
            _previewImage.Height = Math.Clamp(Bounds.Height * 0.48, 150, Math.Max(180, Math.Min(Bounds.Width - 32, 620)));
        var available = Math.Max(240, Bounds.Width - 24);
        MobileEmptyBorder.MaxWidth = available;
        MobileCardsPanel.MaxWidth = available;
        var columns = Math.Max(1, (int)(available / 160));
        _cardWidth = Math.Floor(available / columns) - 8;
        foreach (var card in MobileCardsPanel.Children.OfType<Border>())
        {
            card.Width = card.Tag is CollectionItem ? _cardWidth : Math.Min(available - 8, 440);
            if (card.Child is Button { Content: Grid grid })
                foreach (var image in grid.Children.OfType<Image>()) image.Height = Math.Clamp(_cardWidth * 0.75, 140, 260);
        }
        foreach (var chip in DetailPanel.GetVisualDescendants().OfType<Button>().Where(button => button.Classes.Contains("mobile-tag-chip")))
            chip.MaxWidth = Math.Max(140, available - 56);
    }

    public void OpenItem(string id)
    {
        if (!CanLeaveDetail()) return;
        var item = CollectionDatabase.Instance.GetItem(id);
        if (item is null || item.IsTrash) { StatusMessage.Text = "Opera non disponibile nella raccolta."; return; }
        OpenDetail(item);
    }

    public void SearchArtist(string artist)
    {
        if (!CanLeaveDetail()) return;
        if (DetailOverlay.IsVisible) CloseDetail();
        _currentTab = CollectionSectionTab.AllItems; _organization = new("Tutti gli archivi");
        _sizeFilterMode = 0;
        MobileSizeFilter.SelectedIndex = 0; MobileSmartFilter.SelectedIndex = 0; MobileCollectionSort.SelectedIndex = 0;
        ReloadOrganization(); UpdateTabStyles();
        MobileSearchBox.Text = artist; ReloadData();
    }
    private const int PageSize = 48;
    private int _page;
    private bool _resolvingDuplicate;
    private string _queryKey = "";
    private sealed record FilterChoice(string Label, string? Archive = null, string? Collection = null, string? Tag = null)
    {
        public override string ToString() => Label;
    }
    private FilterChoice _organization = new("Tutti gli archivi");
    private bool _updatingOrganization;

    private void ReloadOrganization()
    {
        _updatingOrganization = true;
        try
        {
            var choices = new List<FilterChoice> { new("Tutti gli archivi") };
            choices.AddRange(_manager.GetArchives().Select(a => new FilterChoice("Cartella: " + a.Name, Archive: a.Path)));
            choices.AddRange(_manager.GetCollections().Select(c => new FilterChoice("Collezione: " + c.Name, Collection: c.Id)));
            choices.AddRange(_manager.GetTags().Select(t => new FilterChoice("Tag: #" + t.Name, Tag: t.NormalizedKey)));
            OrganizationFilter.ItemsSource = choices;
            OrganizationFilter.SelectedItem = choices.FirstOrDefault(c => c.Archive == _organization.Archive && c.Collection == _organization.Collection && c.Tag == _organization.Tag) ?? choices[0];
            _organization = (FilterChoice)OrganizationFilter.SelectedItem;
        }
        finally { _updatingOrganization = false; }
    }

    private void OnOrganizationChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized || _updatingOrganization || OrganizationFilter.SelectedItem is not FilterChoice choice) return;
        _organization = choice; ReloadData();
    }

    public MobileCollectionControl()
    {
        InitializeComponent();
        _isInitialized = true;
        StatusMessage.IsVisible = false;
        StatusMessage.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) StatusMessage.IsVisible = !string.IsNullOrWhiteSpace(StatusMessage.Text); };
        _manager.Initialize();
        _searchTimer.Tick += (_, _) => { _searchTimer.Stop(); ReloadData(); MobileScrollViewer.ScrollToHome(); };
        _collectionRefreshTimer.Tick += (_, _) => { _collectionRefreshTimer.Stop(); RefreshPendingCollection(); };
        SizeChanged += (_, _) => ArrangeMobile();

        AttachedToVisualTree += (_, _) =>
        {
            CollectionDatabase.Instance.ItemDetailsChanged += OnItemDetailsChanged;
            _manager.CollectionChanged += OnCollectionChanged;
            _manager.ArchivesChanged += OnCollectionChanged;
            Interlocked.Exchange(ref _collectionRefreshPending, 1);
            RefreshPendingCollection();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _searchTimer.Stop();
            _collectionRefreshTimer.Stop();
            CollectionDatabase.Instance.ItemDetailsChanged -= OnItemDetailsChanged;
            _manager.CollectionChanged -= OnCollectionChanged;
            _manager.ArchivesChanged -= OnCollectionChanged;
        };
    }

    internal void SetMobilePageActive(bool active)
    {
        _mobilePageActive = active;
        if (active) RefreshPendingCollection();
        else
        {
            _collectionRefreshTimer.Stop();
            if (_searchTimer.IsEnabled) { _searchTimer.Stop(); Interlocked.Exchange(ref _collectionRefreshPending, 1); }
        }
    }

    private void OnCollectionChanged(object? sender, EventArgs e)
    {
        Interlocked.Exchange(ref _collectionRefreshPending, 1);
        if (!_mobilePageActive || Interlocked.Exchange(ref _collectionRefreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _collectionRefreshQueued, 0);
            if (TopLevel.GetTopLevel(this) is null || !_mobilePageActive || DetailOverlay.IsVisible) return;
            if (!_collectionRefreshTimer.IsEnabled) _collectionRefreshTimer.Start();
        }, DispatcherPriority.Background);
    }

    private void RefreshPendingCollection()
    {
        if (!_mobilePageActive || TopLevel.GetTopLevel(this) is null || DetailOverlay.IsVisible || Interlocked.Exchange(ref _collectionRefreshPending, 0) == 0) return;
        var offset = MobileScrollViewer.Offset;
        ReloadOrganization();
        ReloadData();
        Dispatcher.UIThread.Post(() => { if (_mobilePageActive) MobileScrollViewer.Offset = offset; }, DispatcherPriority.Loaded);
    }

    private void ReloadData()
    {
        if (!_isInitialized || MobileCardsPanel is null) return;
        var filterCount = (OrganizationFilter.SelectedIndex > 0 ? 1 : 0) + (MobileSmartFilter.SelectedIndex > 0 ? 1 : 0) + (MobileSizeFilter.SelectedIndex > 0 ? 1 : 0) + (MobileCollectionSort.SelectedIndex > 0 ? 1 : 0);
        OpenCollectionFiltersButton.Content = filterCount == 0 ? "Filtri" : $"Filtri ({filterCount})";

        try
        {
            MobileCardsPanel.Children.Clear();
            PagerHost.Content = null;
            FiltersPanel.IsVisible = _currentTab != CollectionSectionTab.Duplicates;
            EmptyTitle.Text = _currentTab == CollectionSectionTab.Trash ? "Il cestino è vuoto" : _currentTab == CollectionSectionTab.Duplicates ? "Nessun duplicato da verificare" : "Nessuna opera trovata";
            EmptyDescription.Text = _currentTab == CollectionSectionTab.Trash ? "Le opere spostate qui possono essere ripristinate." : _currentTab == CollectionSectionTab.Duplicates ? "Le copie da confrontare appariranno qui." : "Cambia ricerca o filtri, scarica un’opera oppure aggiungi una cartella.";

            var query = MobileSearchBox.Text?.Trim();
            var isTrash = _currentTab == CollectionSectionTab.Trash;

            if (_currentTab == CollectionSectionTab.Duplicates)
            {
                var duplicates = _manager.GetDuplicates(_organization.Archive);
                if (!string.IsNullOrWhiteSpace(query))
                {
                    var terms = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    duplicates = duplicates.Where(pair => terms.All(term =>
                        (pair.ItemA.DisplayTitle + " " + pair.ItemA.DisplayArtist + " " + pair.ItemA.Notes + " " + pair.ItemB.DisplayTitle + " " + pair.ItemB.DisplayArtist + " " + pair.ItemB.Notes)
                        .Contains(term, StringComparison.CurrentCultureIgnoreCase))).ToList();
                }
                MobileEmptyBorder.IsVisible = duplicates.Count == 0;
                foreach (var dup in duplicates)
                {
                    var card = new Border
                    {
                        Width = Math.Min(Math.Max(240, Bounds.Width - 32), 440),
                        Background = AvaloniaThemeManager.Brush("CardBrush"),
                        BorderBrush = AvaloniaThemeManager.Brush("VermilionBrush"),
                        BorderThickness = new Avalonia.Thickness(1),
                        CornerRadius = new Avalonia.CornerRadius(6),
                        Padding = new Avalonia.Thickness(8),
                        Margin = new Avalonia.Thickness(0, 0, 0, 6)
                    };

                    var sp = new StackPanel { Spacing = 3 };
                    sp.Children.Add(new TextBlock { Text = dup.Reason, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.Bold, FontSize = 13, Foreground = AvaloniaThemeManager.Brush("VermilionBrush") });
                    sp.Children.Add(new TextBlock { Text = $"A: {dup.ItemA.DisplayTitle} ({dup.ItemA.ResolutionString})", TextWrapping = TextWrapping.Wrap, FontSize = 14 });
                    sp.Children.Add(new TextBlock { Text = $"B: {dup.ItemB.DisplayTitle} ({dup.ItemB.ResolutionString})", TextWrapping = TextWrapping.Wrap, FontSize = 14 });

                    var btnKeepA = new Button { Content = "Conserva A (B nel cestino)", Classes = { "secondary" }, FontSize = 13, Padding = new Avalonia.Thickness(6, 2), Margin = new Avalonia.Thickness(0, 3, 0, 0) };
                    btnKeepA.Click += async (_, _) =>
                    {
                        await ResolveDuplicateAsync(dup.ItemA, dup.ItemB);
                        ReloadData();
                    };
                    var images = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*") };
                    foreach (var value in new[] { dup.ItemA, dup.ItemB })
                    {
                        var preview = new Image { Height = 140, Stretch = Stretch.Uniform };
                        CollectionThumbnails.Load(value.PreferredAssetPath, preview);
                        Grid.SetColumn(preview, images.Children.Count); images.Children.Add(preview);
                    }
                    sp.Children.Add(images);
                    sp.Children.Add(btnKeepA);
                    var keepB = new Button { Content = "Conserva B (A nel cestino)", FontSize = 14 };
                    keepB.Click += async (_, _) => await ResolveDuplicateAsync(dup.ItemB, dup.ItemA);
                    sp.Children.Add(keepB);
                    var both = new Button { Content = "Conserva entrambe", FontSize = 14 };
                    both.Click += (_, _) => RunAction(() => { CollectionDatabase.Instance.SaveDuplicateDecision(dup.ItemA.Id, dup.ItemB.Id, "KeepBoth"); _manager.NotifyCollectionChanged(); });
                    sp.Children.Add(both);

                    card.Child = sp;
                    MobileCardsPanel.Children.Add(card);
                }
                ArrangeMobile();
                return;
            }

            var smartFilter = Math.Max(0, MobileSmartFilter.SelectedIndex);
            var sortMode = Math.Max(0, MobileCollectionSort.SelectedIndex);
            var key = $"{query}|{_sizeFilterMode}|{isTrash}|{_organization.Archive}|{_organization.Collection}|{_organization.Tag}|{smartFilter}|{sortMode}";
            if (key != _queryKey) { _page = 0; _queryKey = key; }
            var total = CollectionDatabase.Instance.CountItems(searchText: query, archivePath: _organization.Archive, collectionId: _organization.Collection, tag: _organization.Tag, sizeFilterMode: _sizeFilterMode, isTrash: isTrash, smartFilterMode: smartFilter);
            _page = Math.Min(_page, Math.Max(0, (total - 1) / PageSize));
            var items = _manager.GetItems(
                searchText: query, archivePath: _organization.Archive, collectionId: _organization.Collection, tag: _organization.Tag,
                sizeFilterMode: _sizeFilterMode,
                isTrash: isTrash, limit: PageSize, offset: _page * PageSize, sortMode: sortMode, smartFilterMode: smartFilter
            );

            MobileEmptyBorder.IsVisible = items.Count == 0;

            foreach (var item in items)
            {
                var card = new Border
                {
                    Width = _cardWidth,
                    Tag = item,
                    Background = AvaloniaThemeManager.Brush("CardBrush"),
                    BorderBrush = AvaloniaThemeManager.Brush("BorderSubtleBrush"),
                    BorderThickness = new Avalonia.Thickness(1),
                    CornerRadius = new Avalonia.CornerRadius(6),
                    Margin = new Avalonia.Thickness(4),
                    ClipToBounds = true
                };

                var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto") };

                var img = new Image { Stretch = Stretch.Uniform, Height = Math.Clamp(_cardWidth * 0.75, 140, 260) };
                LoadLocalThumbnailAsync(item.PreferredAssetPath, img);
                Grid.SetRow(img, 0);

                var sp = new StackPanel { Margin = new Avalonia.Thickness(6, 4) };
                sp.Children.Add(new TextBlock { Text = item.DisplayTitle, FontFamily = AvaloniaThemeManager.EditorialSerif, FontSize = 16, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
                sp.Children.Add(new TextBlock { Text = item.DisplayArtist, FontSize = 13, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"), TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
                sp.Children.Add(new TextBlock { Text = item.ResolutionString, FontSize = 12, Foreground = AvaloniaThemeManager.Brush("VermilionBrush") });
                var action = new Button { Classes = { "secondary" }, Content = isTrash ? "Ripristina" : "Apri scheda", FontSize = 14, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
                action.Click += (_, _) => RunAction(() => { if (isTrash) _manager.SetItemTrash(item.Id, false); else if (CanLeaveDetail()) OpenDetail(item); });
                if (isTrash) sp.Children.Add(action);
                Grid.SetRow(sp, 1);

                grid.Children.AddRange([img, sp]);
                if (isTrash) card.Child = grid;
                else
                {
                    var open = new Button { Content = grid, Padding = new(0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Classes = { "mobile-card" } };
                    Avalonia.Automation.AutomationProperties.SetName(open, "Apri " + item.DisplayTitle + " di " + item.DisplayArtist);
                    open.Click += (_, _) => OpenGalleryCard(item);
                    card.Child = open;
                }
                MobileCardsPanel.Children.Add(card);
            }
            PagerHost.Content = total > 0 ? Pager(total) : null;
            ArrangeMobile();
        }
        catch (Exception ex)
        {
            StatusMessage.Text = $"Errore raccolta: {ex.Message}";
        }
    }

    private MobileContainerControl? Workspace => this.GetVisualAncestors().OfType<MobileContainerControl>().FirstOrDefault();

    private void OnItemDetailsChanged() => Dispatcher.UIThread.Post(() =>
    {
        if (_detailId is null || CollectionDatabase.Instance.GetItem(_detailId) is not { } item) return;
        if (_readNotes is not null) { _readNotes.Text = item.Notes; _readNotes.IsVisible = item.Notes.Length > 0; }
        if (_detailNotes is not null && _detailNotes.Text == _detailSnapshot.Notes)
        {
            _detailSnapshot.Notes = item.Notes;
            _detailNotes.Text = item.Notes;
        }
    });

    private void OnAnnotate(object? sender, RoutedEventArgs e)
    {
        if (_detailId is not null && CanLeaveDetail() && CollectionDatabase.Instance.GetItem(_detailId) is { } item)
            Workspace?.Annotate(this, item);
    }

    private async void OnExpandImage(object? sender, RoutedEventArgs e)
    {
        if (_detailId is not null && CanLeaveDetail() && Workspace is { } shell && CollectionDatabase.Instance.GetItem(_detailId) is { } item)
            await OpenViewerAsync(item, item, shell);
    }

    internal Task OpenDownloadedImageAsync(CollectionItem download, MobileContainerControl shell)
    {
        var linked = download.PreferredAssetPath is { } path ? CollectionDatabase.Instance.GetItemByFilePath(path) : null;
        return OpenViewerAsync(download, linked, shell);
    }

    private void OpenGalleryCard(CollectionItem item)
    {
        if (!CanLeaveDetail()) return;
        try { OpenDetail(item); }
        catch (Exception ex) { StatusMessage.Text = ex.Message; }
    }

    private List<string> GalleryOrder() => CollectionDatabase.Instance.QueryItemIds(
        MobileSearchBox.Text?.Trim(), _organization.Archive, _organization.Collection, _organization.Tag,
        _sizeFilterMode, _currentTab == CollectionSectionTab.Trash, Math.Max(0, MobileCollectionSort.SelectedIndex),
        Math.Max(0, MobileSmartFilter.SelectedIndex), [], true);

    private Task OpenViewerAsync(CollectionItem original, CollectionItem? linked, MobileContainerControl shell)
    {
        var ids = _currentTab == CollectionSectionTab.Duplicates ? new List<string>() : GalleryOrder();
        var index = linked is null ? -1 : ids.IndexOf(linked.Id);
        var current = linked;
        var viewer = new CollectionImageViewer();
        viewer.ConfigureMobile(linked is null ? null : () => { if (current is not null) shell.Annotate(viewer, current); });
        viewer.PreviousRequested += () => Move(-1);
        viewer.NextRequested += () => Move(1);
        shell.ShowArtwork(this, viewer, () =>
        {
            if (current is null || !CanLeaveDetail()) return;
            var position = GalleryOrder().IndexOf(current.Id);
            if (position >= 0 && _page != position / PageSize)
            {
                _page = position / PageSize;
                ReloadData();
            }
            OpenDetail(current);
            ExpandImageButton.Focus();
        });
        viewer.SetNavigation(index, ids.Count);
        return viewer.OpenAsync(original);

        async void Move(int direction)
        {
            if (index < 0) return;
            int next = index + direction;
            while (next >= 0 && next < ids.Count)
            {
                var item = CollectionDatabase.Instance.GetItem(ids[next], _organization.Archive);
                if (item is not null && item.IsTrash == (_currentTab == CollectionSectionTab.Trash))
                {
                    index = next;
                    current = item;
                    viewer.SetNavigation(index, ids.Count);
                    await viewer.OpenAsync(item);
                    return;
                }
                ids.RemoveAt(next);
                if (direction < 0) { index--; next--; }
            }
            viewer.SetNavigation(index, ids.Count);
        }
    }

    private void OpenDetail(CollectionItem selected)
    {
        var item = CollectionDatabase.Instance.GetItem(selected.Id);
        if (item is null) return;
        _detailId = item.Id; _detailDirty = false;
        _detailSnapshot = (item.Title, item.Artist, item.Notes);
        DetailStatus.Text = ""; DiscardDetailButton.IsVisible = false;
        DetailPanel.Children.Clear(); DetailOverlay.IsVisible = true;
        var image = _previewImage = new Image { Stretch = Stretch.Uniform };
        CollectionThumbnails.Load(item.PreferredAssetPath, image, 1000);
        var preview = new Button { Content = image, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new(0) };
        Avalonia.Automation.AutomationProperties.SetName(preview, "Ingrandisci " + item.DisplayTitle);
        preview.Click += OnExpandImage;
        DetailPanel.Children.Add(preview);
        _readTitle = new TextBlock { Text = item.DisplayTitle, FontFamily = AvaloniaThemeManager.EditorialSerif, FontSize = 24, TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush("InkBrush") };
        _readArtist = new TextBlock { Text = item.DisplayArtist, FontSize = 16, TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush") };
        _readNotes = new TextBlock { Text = item.Notes, FontSize = 16, TextWrapping = TextWrapping.Wrap, IsVisible = !string.IsNullOrWhiteSpace(item.Notes) };
        _detailSummary = new StackPanel { Spacing = 8, Children = { _readTitle, _readArtist, _readNotes } }; DetailPanel.Children.Add(_detailSummary);
        _detailFields = new StackPanel { Spacing = 8, IsVisible = false }; DetailPanel.Children.Add(_detailFields);
        var themeName = new TextBox { Name = "ArtworkThemeName", Text = item.DisplayTitle, Watermark = "Nome del tema" };
        var themeButton = new Button { Name = "CreateArtworkThemeButton", Classes = { "vermilion" }, Content = "Crea e applica tema", HorizontalAlignment = HorizontalAlignment.Stretch };
        var themeStatus = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 13 };
        themeButton.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(themeName.Text)) { themeStatus.Text = "Inserisci un nome per il tema."; return; }
            themeButton.IsEnabled = false;
            themeStatus.Text = "Estrazione della palette…";
            string? temporary = null;
            try
            {
                var path = item.PreferredAssetPath;
                if (string.IsNullOrEmpty(path)) { themeStatus.Text = "Scegli un’opera con un’immagine disponibile."; return; }
                if (CollectionPaths.IsProviderPath(path))
                {
                    temporary = Path.Combine(Path.GetTempPath(), "arturo-theme-" + Guid.NewGuid().ToString("N"));
                    await using (var source = await MappedStorage.OpenReadAsync(path))
                    await using (var target = File.Create(temporary)) await source.CopyToAsync(target);
                    path = temporary;
                }
                var theme = await Task.Run(() => Themes.ArtworkPaletteExtractor.ExtractThemeFromImage(path, item.DisplayTitle, item.DisplayArtist));
                if (theme is null) { themeStatus.Text = "Scegli un’opera con un’immagine disponibile."; return; }
                theme.Name = themeName.Text!.Trim();
                theme.SourceImagePath = item.PreferredAssetPath ?? "";
                Themes.CustomThemeStore.Save(theme);
                AtelierIndexDesktop.Services.MobileThemePreferences.Apply("custom:" + theme.Id);
                themeStatus.Text = "Tema applicato. Lo ritrovi in Impostazioni → Aspetto.";
            }
            catch (Exception ex) { themeStatus.Text = "Impossibile creare il tema: " + ex.Message; }
            finally
            {
                themeButton.IsEnabled = true;
                if (temporary is not null) { try { File.Delete(temporary); } catch { } }
            }
        };
        DetailPanel.Children.Add(new Expander
        {
            Header = "Tema dai colori dell’opera", HorizontalAlignment = HorizontalAlignment.Stretch,
            Content = new StackPanel { Spacing = 8, Children = { themeName, themeButton, themeStatus } }
        });
        TextBox Field(string label, string value, bool multiline = false)
        {
            _detailFields.Children.Add(new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, FontSize = 14 });
            var box = new TextBox { Name = label == "Titolo" ? "MobileDetailTitle" : label == "Autore" ? "MobileDetailArtist" : "MobileDetailNotes", Text = value, FontSize = 16, AcceptsReturn = multiline, TextWrapping = TextWrapping.Wrap, MinHeight = multiline ? 160 : 48 };
            box.TextChanged += (_, _) =>
            {
                if (_detailId is null) return;
                _detailDirty = (_detailTitle?.Text ?? "", _detailArtist?.Text ?? "", _detailNotes?.Text ?? "") != _detailSnapshot;
                DetailStatus.Text = _detailDirty ? "Modifiche da salvare" : "";
            };
            _detailFields.Children.Add(box); return box;
        }
        _detailTitle = Field("Titolo", item.Title);
        _detailArtist = Field("Autore", item.Artist);
        _detailNotes = Field("Appunti · visibili anche nel Blocco note", item.Notes, true);
        SetDetailEditing(false);
        var organization = new StackPanel { Spacing = 8 };
        DetailPanel.Children.Add(new Expander { Header = "Tag e collezioni", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = organization });
        organization.Children.Add(new TextBlock { Text = "Tag", FontWeight = FontWeight.Bold });
        var tags = new WrapPanel(); organization.Children.Add(tags);
        void RefreshTags()
        {
            tags.Children.Clear();
            foreach (var tag in CollectionDatabase.Instance.GetItem(item.Id)?.Tags ?? [])
            {
                var chip = new Button { Content = new TextBlock { Text = $"#{tag}  ×", TextWrapping = TextWrapping.Wrap }, Classes = { "mobile-tag-chip" }, MaxWidth = Math.Max(140, (DetailOverlay.Bounds.Width > 0 ? DetailOverlay.Bounds.Width : Bounds.Width) - 80), Margin = new(0, 0, 6, 6) };
                chip.Click += (_, _) => DetailAction(() => { _manager.RemoveTag(item.Id, tag); RefreshTags(); });
                tags.Children.Add(chip);
            }
        }
        RefreshTags();
        var tagBox = new TextBox { Watermark = "Nuovo tag" }; organization.Children.Add(tagBox);
        var addTag = new Button { Content = "Aggiungi tag" };
        addTag.Click += (_, _) => DetailAction(() =>
        {
            if (string.IsNullOrWhiteSpace(tagBox.Text)) return;
            _manager.AddTag(item.Id, tagBox.Text); tagBox.Text = ""; RefreshTags();
        });
        organization.Children.Add(addTag);
        organization.Children.Add(new TextBlock { Text = "Collezioni", FontWeight = FontWeight.Bold });
        var groups = new StackPanel(); organization.Children.Add(groups);
        void RefreshGroups()
        {
            groups.Children.Clear();
            var current = CollectionDatabase.Instance.GetItem(item.Id)!;
            foreach (var group in _manager.GetCollections())
            {
                var check = new CheckBox { Content = new TextBlock { Text = group.Name, TextWrapping = TextWrapping.Wrap }, IsChecked = current.CollectionIds.Contains(group.Id) };
                check.IsCheckedChanged += (_, _) => DetailAction(() => _manager.ToggleItemCollection(group.Id, item.Id, check.IsChecked == true));
                groups.Children.Add(check);
            }
        }
        RefreshGroups();
        var groupName = new TextBox { Watermark = "Nome della nuova collezione" }; organization.Children.Add(groupName);
        var create = new Button { Content = "Crea e aggiungi alla collezione" };
        create.Click += (_, _) => DetailAction(() =>
        {
            if (string.IsNullOrWhiteSpace(groupName.Text)) return;
            var group = _manager.CreateCollection(groupName.Text); _manager.ToggleItemCollection(group.Id, item.Id, true);
            groupName.Text = ""; RefreshGroups();
        });
        organization.Children.Add(create);
        var trash = new Button { Content = "Sposta nel cestino" }; var confirmTrash = false;
        trash.Click += (_, _) => DetailAction(() =>
        {
            if (!CanLeaveDetail()) return;
            if (!confirmTrash) { confirmTrash = true; trash.Content = "Conferma spostamento nel cestino"; return; }
            _manager.SetItemTrash(item.Id, true); CloseDetail(); StatusMessage.Text = "Opera nel cestino. Puoi ripristinarla dalla scheda Cestino.";
        });
        organization.Children.Add(trash);
        ArrangeMobile(); DetailScroll.ScrollToHome();
    }

    private void DetailAction(Action action)
    {
        try { action(); }
        catch (Exception ex) { DetailStatus.Text = ex.Message; }
    }
    private bool CanLeaveDetail()
    {
        if (!_detailDirty) return true;
        DetailStatus.Text = "Salva la scheda o scegli Scarta modifiche prima di chiuderla.";
        SetDetailEditing(true);
        DiscardDetailButton.IsVisible = true; return false;
    }
    private void CloseDetail(bool restoreFocus = true)
    {
        var selected = _detailId;
        _detailDirty = false;
        _detailId = null;
        _previewImage = null;
        DetailOverlay.IsVisible = false;
        ArrangeMobile();
        RefreshPendingCollection();
        if (!restoreFocus) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!GalleryPane.IsEffectivelyVisible) return;
            var card = MobileCardsPanel.Children.OfType<Border>().FirstOrDefault(c => (c.Tag as CollectionItem)?.Id == selected);
            if (card?.Child is Button button) { button.BringIntoView(); button.Focus(); }
        }, DispatcherPriority.Loaded);
    }
    private void OnCloseDetail(object? sender, RoutedEventArgs e) { if (CanLeaveDetail()) CloseDetail(); }
    internal bool HandleBack()
    {
        if (CollectionFilterOverlay.IsVisible) { CollectionFilterOverlay.IsVisible = false; return true; }
        if (!DetailOverlay.IsVisible) return false;
        if (CanLeaveDetail()) CloseDetail();
        return true;
    }
    private void OnDiscardDetail(object? sender, RoutedEventArgs e) => CloseDetail();
    private void OnSaveDetail(object? sender, RoutedEventArgs e) => DetailAction(() =>
    {
        if (_detailId is null) return;
        CollectionDatabase.Instance.UpdateDetails(_detailId, _detailTitle?.Text ?? "", _detailArtist?.Text ?? "", _detailNotes?.Text ?? "");
        _detailSnapshot = (_detailTitle?.Text ?? "", _detailArtist?.Text ?? "", _detailNotes?.Text ?? "");
        _detailDirty = false; DiscardDetailButton.IsVisible = false; DetailStatus.Text = "Scheda salvata.";
        if (_readTitle is not null) _readTitle.Text = _detailTitle?.Text;
        if (_readArtist is not null) _readArtist.Text = _detailArtist?.Text;
        if (_readNotes is not null) { _readNotes.Text = _detailNotes?.Text; _readNotes.IsVisible = !string.IsNullOrWhiteSpace(_readNotes.Text); }
        SetDetailEditing(false);
        _manager.NotifyCollectionChanged();
    });

    private void OnEditDetailClicked(object? sender, RoutedEventArgs e) { SetDetailEditing(true); _detailTitle?.BringIntoView(); _detailTitle?.Focus(); }
    private void SetDetailEditing(bool editing)
    {
        if (_detailFields is not null) _detailFields.IsVisible = editing;
        if (_detailSummary is not null) _detailSummary.IsVisible = !editing;
        SaveDetailButton.IsVisible = editing; EditDetailButton.IsVisible = !editing;
        AnnotateButton.IsVisible = ExpandImageButton.IsVisible = !editing;
    }
    private void OnToggleMobileFilters(object? sender, RoutedEventArgs e) => CollectionFilterOverlay.IsVisible = !CollectionFilterOverlay.IsVisible;

    private static void LoadLocalThumbnailAsync(string? filePath, Image targetImage) => CollectionThumbnails.Load(filePath, targetImage);

    private async Task ResolveDuplicateAsync(CollectionItem keep, CollectionItem discard)
    {
        if (_resolvingDuplicate) return;
        _resolvingDuplicate = true; StatusMessage.Text = "Verifica dei file in corso…";
        try
        {
            var providerCopy = discard.Assets.Any(asset => CollectionPaths.IsProviderPath(asset.FilePath));
            await Task.Run(() => _manager.ResolveDuplicate(keep, discard, deletePhysicalFile: !providerCopy));
            StatusMessage.Text = providerCopy
                ? "Copia nel cestino della Raccolta. Il documento nella cartella esterna è conservato."
                : "Copia scartata nel cestino. I file e la scheda restano recuperabili.";
            ReloadData();
        }
        catch (Exception ex) { StatusMessage.Text = ex.Message; }
        finally { _resolvingDuplicate = false; }
    }

    private void RunAction(Action action)
    {
        try { action(); }
        catch (Exception ex) { StatusMessage.Text = ex.Message; }
    }

    private Control Pager(int total)
    {
        var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new(8, 4) };
        var back = new Button { Classes = { "secondary" }, Content = "←", IsEnabled = _page > 0 };
        var next = new Button { Classes = { "secondary" }, Content = "→", IsEnabled = (_page + 1) * PageSize < total };
        Avalonia.Automation.AutomationProperties.SetName(back, "Pagina precedente");
        Avalonia.Automation.AutomationProperties.SetName(next, "Pagina successiva");
        back.Click += (_, _) => { _page--; ReloadData(); MobileScrollViewer.ScrollToHome(); };
        next.Click += (_, _) => { _page++; ReloadData(); MobileScrollViewer.ScrollToHome(); };
        var label = new TextBlock { Text = $"{_page + 1} / {Math.Max(1, (total + PageSize - 1) / PageSize)} · {total} opere", FontSize = 13, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(label, 1); Grid.SetColumn(next, 2);
        panel.Children.Add(back); panel.Children.Add(label); panel.Children.Add(next); return panel;
    }

    private void OnMobileSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_isInitialized) return;
        _searchTimer.Stop(); _searchTimer.Start();
    }

    private void OnMobileTabAllClicked(object? sender, RoutedEventArgs e)
    {
        _currentTab = CollectionSectionTab.AllItems;
        UpdateTabStyles();
        ReloadData();
    }

    private void OnMobileTabDuplicatesClicked(object? sender, RoutedEventArgs e)
    {
        _currentTab = CollectionSectionTab.Duplicates;
        UpdateTabStyles();
        ReloadData();
    }

    private void OnMobileTabTrashClicked(object? sender, RoutedEventArgs e)
    {
        _currentTab = CollectionSectionTab.Trash;
        UpdateTabStyles();
        ReloadData();
    }

    private void UpdateTabStyles()
    {
        SetChipState(MobileTabAll, _currentTab == CollectionSectionTab.AllItems);
        SetChipState(MobileTabDuplicates, _currentTab == CollectionSectionTab.Duplicates);
        SetChipState(MobileTabTrash, _currentTab == CollectionSectionTab.Trash);
    }

    private void OnMobileSizeChipClicked(object? sender, RoutedEventArgs e)
    {
        var requested = sender == MobileChipLarge ? 1 : 3;
        MobileSizeFilter.SelectedIndex = _sizeFilterMode == requested ? 0 : requested;
    }

    private void OnMobileAdvancedFilterChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        _sizeFilterMode = Math.Max(0, MobileSizeFilter.SelectedIndex);
        SetChipState(MobileChipLarge, _sizeFilterMode == 1);
        SetChipState(MobileChipSmall, _sizeFilterMode == 3);
        ReloadData();
        MobileScrollViewer.ScrollToHome();
    }

    private static void SetChipState(Button chip, bool isActive)
    {
        chip.Classes.Clear();
        chip.Classes.Add(isActive ? "chip-active" : "chip-inactive");
    }

    private async void OnMobileAddArchiveClicked(object? sender, RoutedEventArgs e)
    {
        if (!AddArchiveButton.IsEnabled) return;
        AddArchiveButton.IsEnabled = false;
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider is { CanPickFolder: true } storageProvider)
            {
                var folders = await storageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Seleziona cartella per la Raccolta",
                    AllowMultiple = false
                });

                if (folders.Count > 0)
                {
                    var path = await MappedStorage.RememberAsync(folders[0]);
                    var archive = _manager.AddArchive(folders[0].Name, path);
                    StatusMessage.Text = "Scansione della cartella selezionata…";
                    await _manager.ScanSingleArchiveAsync(archive);
                    StatusMessage.Text = _manager.LastError;
                    ReloadOrganization();
                    ReloadData();
                }
            }
            else StatusMessage.Text = "La selezione di cartelle non è disponibile su questo dispositivo.";

        }
        catch (Exception ex) { StatusMessage.Text = ex.Message; }
        finally { AddArchiveButton.IsEnabled = true; }
    }

    private async void OnMobileScanClicked(object? sender, RoutedEventArgs e)
    {
        if (!ScanButton.IsEnabled) return;
        ScanButton.IsEnabled = false; StatusMessage.Text = "Aggiornamento della raccolta…";
        try
        {
            await _manager.ScanAllArchivesAsync();
            StatusMessage.Text = string.IsNullOrEmpty(_manager.LastError) ? "Raccolta aggiornata." : _manager.LastError;
            ReloadData();

        }
        catch (Exception ex) { StatusMessage.Text = ex.Message; }
        finally { ScanButton.IsEnabled = true; }
    }
}
