using System.Diagnostics;
using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Persistence;
using AtelierIndexDesktop.Collection.Services;
using AtelierIndexDesktop.Themes;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace AtelierIndexDesktop.Collection.UI;

public partial class CollectionWorkspaceControl : UserControl
{
    private readonly CollectionManager _manager = CollectionManager.Instance;
    public event Action<string>? OpenMonographRequested;
    public event Action<CustomTheme>? ApplyCustomThemeRequested;

    private CollectionSectionTab _currentTab = CollectionSectionTab.AllItems;
    private string? _selectedArchivePrefix;
    private string? _selectedCollectionId;
    private readonly HashSet<string> _selectedTags = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _tagDisplayNames = new(StringComparer.OrdinalIgnoreCase);
    private string? _tagOrganizationArchiveId;
    private string? _selectedTag
    {
        get => _selectedTags.Count == 1 ? _selectedTags.First() : null;
        set { _selectedTags.Clear(); if (!string.IsNullOrWhiteSpace(value)) _selectedTags.Add(value); }
    }
    private int _sizeFilterMode = 0; // 0=All, 1=>2000, 2=1000-2000, 3=<1000
    private int _smartFilterMode = 0; // 0=All, 1=NoAuthor, 2=UltraHD, 3=Recent30d, 4=HeavyFiles, 5=DaVagliare, 6=SoloOpereMaestre
    private int _sortMode = 0;
    private int _cardSizeMode = 1; // 0=Compatta, 1=Media, 2=Grande
    private bool _isMultiSelectMode;
    private readonly HashSet<string> _selectedItemIds = new(StringComparer.Ordinal);
    private CollectionItem? _selectedItem;
    private bool _isInitialized;
    private const int PageSize = 48;
    private int _page;
    private bool _resolvingDuplicate;
    private string _queryKey = "";
    private DispatcherTimer? _searchDebounceTimer;
    private DispatcherTimer? _cardDetailTimer;
    private Avalonia.Vector _galleryOffset;
    private Control? _viewerOrigin;
    private bool _refreshPending;
    private readonly HashSet<string> _expandedArchivePaths = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private readonly Dictionary<string, List<ArchiveFolderNode>> _archiveFolderTreeCache = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
    private List<CollectionItem> _currentItems = [];
    private int _galleryItemCount;
    private string? _gallerySearch;

    public CollectionWorkspaceControl()
    {
        InitializeComponent();
        SidebarScrollContent.Bind(WidthProperty, new Binding("Bounds.Width")
        {
            Source = CollectionSidebar,
            Converter = new FuncValueConverter<double, double>(width => Math.Max(40, width - 34))
        });
        TagSearchBox.Resources["TextControlBorderBrushFocused"] = AvaloniaThemeManager.Brush("VermilionBrush");
        SetSidebarVisible(UiPreferencesStore.Load().CollectionSidebarVisible);
        ImageViewer.CloseRequested += CloseImageViewer;
        ImageViewer.PreviousRequested += () => MoveViewer(-1);
        ImageViewer.NextRequested += () => MoveViewer(1);
        ImageViewer.NoteContentProvider = GetViewerNoteContent;
        ImageViewer.NoteSaved += SynchronizeNotebookNote;
        _isInitialized = true;
        SortComboBox.SelectionChanged += OnSortChanged;
        CardSizeComboBox.SelectionChanged += OnCardSizeChanged;
        SmartFilterComboBox.SelectionChanged += OnSmartFilterChanged;
        InitializeEditorialDetail();
        DetailArtistBox.LostFocus += (_, _) => UpdateMonographButtonForCurrentDetail();
        UpdateSizeFilterUi();

        _manager.Initialize();

        AttachedToVisualTree += (_, _) =>
        {
            _manager.CollectionChanged += OnCollectionChanged;
            _manager.ArchivesChanged += OnCollectionChanged;
            Refresh();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _cardDetailTimer?.Stop();
            _manager.CollectionChanged -= OnCollectionChanged;
            _manager.ArchivesChanged -= OnCollectionChanged;
            CloseImageViewer();
        };
    }

    private void OnCollectionChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (TopLevel.GetTopLevel(this) is null) return;
        Refresh();
    });

    public void Refresh()
    {
        _archiveFolderTreeCache.Clear();
        if (ImageViewer.IsVisible) { _refreshPending = true; return; }
        _refreshPending = false;
        ReloadSidebar();
        ReloadData();
        if (DetailDrawer.IsVisible && _selectedItem is not null) LoadEditorialDetail(_selectedItem);
    }

    public void OpenItemById(string itemId)
    {
        var item = CollectionDatabase.Instance.GetItem(itemId);
        if (item is not null)
        {
            OpenDetailDrawer(item);
        }
    }

    private double _savedSidebarWidth = 320;

    private void SetSidebarVisible(bool visible)
    {
        if (!visible && CollectionColumns.ColumnDefinitions[0].ActualWidth > 50)
        {
            _savedSidebarWidth = CollectionColumns.ColumnDefinitions[0].ActualWidth;
        }

        CollectionSidebar.IsVisible = SidebarDivider.IsVisible = visible;
        CollectionColumns.ColumnDefinitions[0].MinWidth = visible ? 220 : 0;
        CollectionColumns.ColumnDefinitions[0].MaxWidth = 480;
        CollectionColumns.ColumnDefinitions[0].Width = new GridLength(visible ? _savedSidebarWidth : 0);
        CollectionColumns.ColumnDefinitions[1].Width = new GridLength(visible ? 4 : 0);
        SidebarDrawerArrow.Data = (Geometry)Resources[visible ? "SidebarChevronLeftIcon" : "SidebarChevronRightIcon"]!;
        ToolTip.SetTip(SidebarDrawerTabButton, visible ? "Nascondi pannello laterale (Ctrl+B)" : "Mostra pannello laterale (Ctrl+B)");
        if (_isInitialized) ArrangeDetailLayout();
    }

    private void OnToggleSidebarClicked(object? sender, RoutedEventArgs e)
    {
        SetSidebarVisible(!CollectionSidebar.IsVisible);
        try
        {
            UiPreferencesStore.Save(UiPreferencesStore.Load() with { CollectionSidebarVisible = CollectionSidebar.IsVisible });
        }
        catch (Exception ex) { StatusMessage.Text = $"Impossibile salvare la preferenza del pannello: {ex.Message}"; }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.B && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            OnToggleSidebarClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
    }


    private async void OnExpandDetailImageClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedItem is not null) await OpenImageAsync(_selectedItem, ExpandDetailImageButton);
    }

    private void ReloadSidebar()
    {
        // 1. Archivi
        ArchivesContainer.Children.Clear();
        var archives = _manager.GetArchives();
        NormalizeSelectedArchiveFolder(archives);

        // Se un percorso archivio o sottocartella è selezionato, espandiamo i suoi antenati
        if (!string.IsNullOrEmpty(_selectedArchivePrefix))
        {
            var cur = _selectedArchivePrefix;
            while (!string.IsNullOrEmpty(cur))
            {
                _expandedArchivePaths.Add(cur);
                var parent = Path.GetDirectoryName(cur);
                if (string.IsNullOrEmpty(parent) || CollectionPaths.Equal(cur, parent)) break;
                cur = parent;
            }
        }

        foreach (var arch in archives)
        {
            if (!_archiveFolderTreeCache.TryGetValue(arch.Path, out var subTree))
            {
                subTree = _manager.GetArchiveFolderTree(arch.Path);
                _archiveFolderTreeCache[arch.Path] = subTree;
            }
            var hasSubfolders = subTree.Count > 0;
            var isSelected = (_currentTab == CollectionSectionTab.Archive || _currentTab == CollectionSectionTab.Duplicates || _currentTab == CollectionSectionTab.Tag) && CollectionPaths.Equal(_selectedArchivePrefix, arch.Path);
            var isExpanded = _expandedArchivePaths.Contains(arch.Path);

            var archPanel = new StackPanel { Spacing = 1, Margin = new Avalonia.Thickness(0, 1) };

            var rowGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            Control expanderWidget;
            if (hasSubfolders)
            {
                var expandBtn = CreateSidebarExpandButton(isExpanded, isExpanded ? "Comprimi sottocartelle" : "Espandi sottocartelle");
                ToolTip.SetTip(expandBtn, isExpanded ? "Comprimi sottocartelle" : "Espandi sottocartelle");
                expandBtn.Click += (_, e) =>
                {
                    e.Handled = true;
                    if (isExpanded) _expandedArchivePaths.Remove(arch.Path);
                    else _expandedArchivePaths.Add(arch.Path);
                    _archiveFolderTreeCache.Remove(arch.Path);
                    ReloadSidebar();
                };
                expanderWidget = expandBtn;
            }
            else
            {
                expanderWidget = new Border { Width = 0 };
            }

            Grid.SetColumn(expanderWidget, 0);
            rowGrid.Children.Add(expanderWidget);

            var btn = CreateSidebarRowButton(isSelected, arch.Name, arch.Path);
            ToolTip.SetTip(btn, arch.Path);

            var labelGrid = CreateSidebarLabel(arch.Name, CollectionDatabase.Instance.CountItems(archivePath: arch.Path), "Folder", archive: true);

            var menuBtn = CreateSidebarMenuButton("Opzioni archivio");
            ToolTip.SetTip(menuBtn, "Opzioni archivio");

            var flyout = new MenuFlyout();
            var mScan = new MenuItem { Header = "Scansiona archivio" };
            mScan.Click += (_, _) => StartScanSingle(arch);
            var mOpen = new MenuItem { Header = "Apri cartella" };
            mOpen.Click += (_, _) => OpenFolderInFileManager(arch.Path);
            flyout.Items.Add(mScan);
            flyout.Items.Add(mOpen);

            if (!arch.IsDefaultDownload)
            {
                var mRemove = new MenuItem { Header = "Rimuovi archivio" };
                mRemove.Click += (_, _) =>
                {
                    _manager.RemoveArchive(arch.Id);
                    if (CollectionPaths.Equal(_selectedArchivePrefix, arch.Path) ||
                        (!string.IsNullOrEmpty(_selectedArchivePrefix) && CollectionPaths.IsWithin(_selectedArchivePrefix, arch.Path)))
                    {
                        _selectedArchivePrefix = null;
                        _currentTab = CollectionSectionTab.AllItems;
                        _selectedTag = null;
                        UpdateNavStyles();
                    }
                    Refresh();
                };
                flyout.Items.Add(new Separator());
                flyout.Items.Add(mRemove);
            }
            menuBtn.Flyout = flyout;
            menuBtn.Click += (_, e) =>
            {
                e.Handled = true;
                if (!flyout.IsOpen) flyout.ShowAt(menuBtn);
            };

            var ctxMenu = new ContextMenu();
            var cmScan = new MenuItem { Header = "Scansiona archivio" };
            cmScan.Click += (_, _) => StartScanSingle(arch);
            var cmOpen = new MenuItem { Header = "Apri cartella" };
            cmOpen.Click += (_, _) => OpenFolderInFileManager(arch.Path);
            ctxMenu.Items.Add(cmScan);
            ctxMenu.Items.Add(cmOpen);
            if (!arch.IsDefaultDownload)
            {
                var cmRemove = new MenuItem { Header = "Rimuovi archivio" };
                cmRemove.Click += (_, _) =>
                {
                    _manager.RemoveArchive(arch.Id);
                    if (CollectionPaths.Equal(_selectedArchivePrefix, arch.Path) ||
                        (!string.IsNullOrEmpty(_selectedArchivePrefix) && CollectionPaths.IsWithin(_selectedArchivePrefix, arch.Path)))
                    {
                        _selectedArchivePrefix = null;
                        _currentTab = CollectionSectionTab.AllItems;
                        _selectedTag = null;
                        UpdateNavStyles();
                    }
                    Refresh();
                };
                ctxMenu.Items.Add(new Separator());
                ctxMenu.Items.Add(cmRemove);
            }
            btn.ContextMenu = ctxMenu;

            btn.Content = labelGrid;

            btn.Click += (_, _) =>
            {
                if (_currentTab != CollectionSectionTab.Duplicates)
                {
                    _currentTab = CollectionSectionTab.Archive;
                }
                _selectedArchivePrefix = arch.Path;
                _selectedCollectionId = null;
                _selectedTag = null;
                if (hasSubfolders) _expandedArchivePaths.Add(arch.Path);
                UpdateNavStyles();
                ReloadSidebar();
                ReloadData();
            };

            Grid.SetColumn(btn, 1);
            Grid.SetColumn(menuBtn, 2);
            rowGrid.Children.AddRange([btn, menuBtn]);
            archPanel.Children.Add(rowGrid);

            if (hasSubfolders && isExpanded)
            {
                RenderSubfolderTree(arch, subTree, 1, archPanel);
            }

            ArchivesContainer.Children.Add(archPanel);
        }

        // 2. Collezioni
        CollectionsContainer.Children.Clear();
        var collections = _manager.GetCollections();
        EmptyCollectionsText.IsVisible = collections.Count == 0;
        InitializeCollectionSection(collections.Count > 0);
        foreach (var col in collections)
        {
            var isSelected = _currentTab == CollectionSectionTab.Collection && _selectedCollectionId == col.Id;
            var rowGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Avalonia.Thickness(0, 1)
            };

            var btn = CreateSidebarRowButton(isSelected, col.Name, col.Id);

            var labelGrid = CreateSidebarLabel(col.Name, col.ItemCount, "Collection");

            var menuBtn = CreateSidebarMenuButton("Opzioni collezione");
            ToolTip.SetTip(menuBtn, "Opzioni collezione");
            btn.Content = labelGrid;

            var flyout = new MenuFlyout();
            var mRename = new MenuItem { Header = "Rinomina collezione" };
            mRename.Click += async (_, _) =>
            {
                if (VisualRoot is Window window)
                {
                    var newName = await TextInputDialog.PromptAsync(window, "Rinomina Collezione", "Nuovo nome della collezione:", col.Name);
                    if (!string.IsNullOrWhiteSpace(newName) && newName != col.Name)
                    {
                        _manager.RenameCollection(col.Id, newName);
                        ReloadSidebar();
                        ReloadData();
                    }
                }
            };
            var mDelete = new MenuItem { Header = "Elimina collezione" };
            mDelete.Click += (_, _) =>
            {
                _manager.DeleteCollection(col.Id);
                if (_selectedCollectionId == col.Id)
                {
                    _selectedCollectionId = null;
                    _currentTab = CollectionSectionTab.AllItems;
                    UpdateNavStyles();
                }
                ReloadSidebar();
                ReloadData();
            };
            flyout.Items.Add(mRename);
            flyout.Items.Add(new Separator());
            flyout.Items.Add(mDelete);
            menuBtn.Flyout = flyout;
            menuBtn.Click += (_, e) =>
            {
                e.Handled = true;
                if (!flyout.IsOpen) flyout.ShowAt(menuBtn);
            };

            var ctxMenu = new ContextMenu();
            var cmRename = new MenuItem { Header = "Rinomina collezione" };
            cmRename.Click += async (_, _) =>
            {
                if (VisualRoot is Window window)
                {
                    var newName = await TextInputDialog.PromptAsync(window, "Rinomina Collezione", "Nuovo nome della collezione:", col.Name);
                    if (!string.IsNullOrWhiteSpace(newName) && newName != col.Name)
                    {
                        _manager.RenameCollection(col.Id, newName);
                        ReloadSidebar();
                        ReloadData();
                    }
                }
            };
            var cmDelete = new MenuItem { Header = "Elimina collezione" };
            cmDelete.Click += (_, _) =>
            {
                _manager.DeleteCollection(col.Id);
                if (_selectedCollectionId == col.Id)
                {
                    _selectedCollectionId = null;
                    _currentTab = CollectionSectionTab.AllItems;
                    UpdateNavStyles();
                }
                ReloadSidebar();
                ReloadData();
            };
            ctxMenu.Items.Add(cmRename);
            ctxMenu.Items.Add(new Separator());
            ctxMenu.Items.Add(cmDelete);
            btn.ContextMenu = ctxMenu;

            btn.Click += (_, _) =>
            {
                _currentTab = CollectionSectionTab.Collection;
                _selectedCollectionId = col.Id;
                _selectedArchivePrefix = null;
                _selectedTag = null;
                UpdateNavStyles();
                ReloadSidebar();
                ReloadData();
            };

            Grid.SetColumn(btn, 0);
            Grid.SetColumn(menuBtn, 1);
            rowGrid.Children.AddRange([btn, menuBtn]);
            CollectionsContainer.Children.Add(rowGrid);
        }

        ReloadScopedSidebarTags();

        // Conteggio duplicati e cestino
        var duplicatesCount = _manager.CountDuplicates(_selectedArchivePrefix);
        DuplicatesCountBadge.Text = duplicatesCount.ToString();
        DuplicatesBadgeBorder.IsVisible = duplicatesCount > 0;
        ToolTip.SetTip(BtnDuplicates, string.IsNullOrEmpty(_selectedArchivePrefix)
            ? "Duplicati rilevati in tutta la raccolta"
            : $"Duplicati rilevati in «{ResolveArchiveDisplayName(_selectedArchivePrefix)}»");

        TrashCountBadge.Text = CollectionDatabase.Instance.CountItems(isTrash: true).ToString();
    }

    private void RenderSubfolderTree(ArchiveRoot arch, List<ArchiveFolderNode> nodes, int level, StackPanel targetContainer)
    {
        foreach (var node in nodes)
        {
            var isSelected = (_currentTab == CollectionSectionTab.Archive || _currentTab == CollectionSectionTab.Duplicates || _currentTab == CollectionSectionTab.Tag) && CollectionPaths.Equal(_selectedArchivePrefix, node.FullPath);
            var hasSub = node.Subfolders.Count > 0;
            var isExpanded = _expandedArchivePaths.Contains(node.FullPath);
            var indent = Math.Min(level * 12, 60);

            var rowGrid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Avalonia.Thickness(indent, 1, 0, 0)
            };

            Control expanderWidget;
            if (hasSub)
            {
                var expandBtn = CreateSidebarExpandButton(isExpanded, isExpanded ? "Comprimi sottocartelle" : "Espandi sottocartelle");
                ToolTip.SetTip(expandBtn, isExpanded ? "Comprimi" : "Espandi");
                expandBtn.Click += (_, e) =>
                {
                    e.Handled = true;
                    if (isExpanded) _expandedArchivePaths.Remove(node.FullPath);
                    else _expandedArchivePaths.Add(node.FullPath);
                    _archiveFolderTreeCache.Remove(arch.Path);
                    ReloadSidebar();
                };
                expanderWidget = expandBtn;
            }
            else
            {
                expanderWidget = new Border { Width = 22 };
            }

            Grid.SetColumn(expanderWidget, 0);
            rowGrid.Children.Add(expanderWidget);

            var btn = CreateSidebarRowButton(isSelected, node.Name, node.FullPath);
            ToolTip.SetTip(btn, node.FullPath);

            var innerGrid = CreateSidebarLabel(node.Name, node.ItemCount, "Folder");

            var menuBtn = CreateSidebarMenuButton("Opzioni cartella");
            ToolTip.SetTip(menuBtn, "Opzioni cartella");

            var flyout = new MenuFlyout();
            var mOpen = new MenuItem { Header = "Apri cartella" };
            mOpen.Click += (_, _) => OpenFolderInFileManager(node.FullPath);
            var mScan = new MenuItem { Header = "Scansiona archivio" };
            mScan.Click += (_, _) => StartScanSingle(arch);
            flyout.Items.Add(mOpen);
            flyout.Items.Add(mScan);
            menuBtn.Flyout = flyout;
            menuBtn.Click += (_, e) =>
            {
                e.Handled = true;
                if (!flyout.IsOpen) flyout.ShowAt(menuBtn);
            };

            var ctxMenu = new ContextMenu();
            var cmOpen = new MenuItem { Header = "Apri cartella" };
            cmOpen.Click += (_, _) => OpenFolderInFileManager(node.FullPath);
            var cmScan = new MenuItem { Header = "Scansiona archivio" };
            cmScan.Click += (_, _) => StartScanSingle(arch);
            ctxMenu.Items.Add(cmOpen);
            ctxMenu.Items.Add(cmScan);
            btn.ContextMenu = ctxMenu;

            btn.Content = innerGrid;

            btn.Click += (_, _) =>
            {
                if (_currentTab != CollectionSectionTab.Duplicates)
                {
                    _currentTab = CollectionSectionTab.Archive;
                }
                _selectedArchivePrefix = node.FullPath;
                _selectedCollectionId = null;
                _selectedTag = null;
                if (hasSub) _expandedArchivePaths.Add(node.FullPath);
                UpdateNavStyles();
                ReloadSidebar();
                ReloadData();
            };

            Grid.SetColumn(btn, 1);
            Grid.SetColumn(menuBtn, 2);
            rowGrid.Children.AddRange([btn, menuBtn]);

            targetContainer.Children.Add(rowGrid);

            if (hasSub && isExpanded)
            {
                RenderSubfolderTree(arch, node.Subfolders, level + 1, targetContainer);
            }
        }
    }

    private static void OpenFolderInFileManager(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                PlatformLauncher.ShowInFolder(path);
            }
            else if (Directory.Exists(path))
            {
                PlatformLauncher.OpenDirectory(path);
            }
            else if (Path.GetDirectoryName(path) is { } dir && Directory.Exists(dir))
            {
                PlatformLauncher.OpenDirectory(dir);
            }
        }
        catch { }
    }

    private void UpdateNavStyles()
    {
        SetButtonState(BtnAllItems, _currentTab == CollectionSectionTab.AllItems);
        SetButtonState(BtnDuplicates, _currentTab == CollectionSectionTab.Duplicates);
        SetButtonState(BtnTrash, _currentTab == CollectionSectionTab.Trash);
        EmptyTrashButton.IsVisible = _currentTab == CollectionSectionTab.Trash;
        OrganizeTagFolderButton.IsVisible = TagSelectionStatus.IsVisible = _currentTab == CollectionSectionTab.Tag && _selectedTags.Count > 0;
        OrganizeTagFolderButton.Content = _selectedTags.Count > 1 ? $"Riunisci {_selectedTags.Count} tag in cartella…" : "Riunisci in cartella…";
        SelectedTagCountText.Text = _selectedTags.Count == 1 ? "1 tag selezionato" : $"{_selectedTags.Count} tag selezionati";
        UpdateSidebarTagSelection();
    }

    private static void SetButtonState(Button btn, bool isActive)
    {
        btn.Classes.Set("collection-selected", isActive);
    }

    private void ReloadData()
    {
        _cardDetailTimer?.Stop();
        if (!_isInitialized || CardsContainer is null) return;
        if (ImageViewer.IsVisible) { _refreshPending = true; return; }

        try
        {
            var isTrash = _currentTab == CollectionSectionTab.Trash;
            var isDuplicates = _currentTab == CollectionSectionTab.Duplicates;

            if (isDuplicates)
            {
                TopPaginationPanel.IsVisible = false;
                PaginationBottomBar.IsVisible = false;
                RenderDuplicates();
                return;
            }

            DuplicatesContainer.IsVisible = false;
            CardsContainer.IsVisible = true;
            CardsContainer.Children.Clear();

            var query = SearchBox.Text?.Trim();
            var tagKey = string.Join("\u001f", _selectedTags.Order(StringComparer.Ordinal));
            var key = $"{query}|{_selectedArchivePrefix}|{IncludeArchiveSubfolders}|{_selectedCollectionId}|{tagKey}|{_sizeFilterMode}|{_smartFilterMode}|{_sortMode}|{isTrash}";
            if (key != _queryKey) { _page = 0; _queryKey = key; }

            var total = CollectionDatabase.Instance.CountItems(query, _selectedArchivePrefix, _selectedCollectionId, _selectedTag, _sizeFilterMode, isTrash, _smartFilterMode, _selectedTags, IncludeArchiveSubfolders);
            var totalPages = Math.Max(1, (total + PageSize - 1) / PageSize);
            _page = Math.Min(_page, Math.Max(0, (total - 1) / PageSize));

            var items = _manager.GetItems(
                searchText: query,
                archivePath: _selectedArchivePrefix,
                collectionId: _selectedCollectionId,
                tag: _selectedTag,
                sizeFilterMode: _sizeFilterMode,
                isTrash: isTrash, limit: PageSize, offset: _page * PageSize, sortMode: _sortMode,
                smartFilterMode: _smartFilterMode, anyTags: _selectedTags, includeSubfolders: IncludeArchiveSubfolders
            );
            _currentItems = items;
            _gallerySearch = query;
            _galleryItemCount = total;
            UpdateBatchActionBar();

            AllItemsCountBadge.Text = CollectionDatabase.Instance.CountItems().ToString();

            var titlePrefix = _currentTab switch
            {
                CollectionSectionTab.Trash => "🗑️ Cestino",
                CollectionSectionTab.Archive => $"Cartella: {ResolveArchiveDisplayName(_selectedArchivePrefix)}",
                CollectionSectionTab.Collection => "Collezione selezionata",
                CollectionSectionTab.Tag => SelectedTagTitle(),
                _ => "Tutte le opere"
            };

            ResultsHeaderLabel.Text = $"{titlePrefix}: {total:N0} opere";
            ToolTip.SetTip(ResultsHeaderLabel, string.Join(" · ", SelectedTagNames()));

            // Aggiorna paginatore superiore compatto
            TopPaginationPanel.IsVisible = totalPages > 1;
            TopPaginationText.Text = $"{_page + 1} / {totalPages}";
            BtnTopPrevPage.IsEnabled = _page > 0;
            BtnTopNextPage.IsEnabled = (_page + 1) < totalPages;

            // Aggiorna barra paginazione fissa inferiore
            PaginationBottomBar.IsVisible = total > 0;
            var startItem = total == 0 ? 0 : (_page * PageSize + 1);
            var endItem = Math.Min(total, (_page + 1) * PageSize);
            PaginationSummaryText.Text = $"Visualizzate {startItem:N0}–{endItem:N0} di {total:N0} opere";
            PaginationPageIndicator.Text = $"Pagina {_page + 1} di {totalPages}";
            BtnFirstPage.IsEnabled = _page > 0;
            BtnPrevPage.IsEnabled = _page > 0;
            BtnNextPage.IsEnabled = (_page + 1) < totalPages;
            BtnLastPage.IsEnabled = (_page + 1) < totalPages;
            if (CurrentPageBox != null)
            {
                CurrentPageBox.Text = $"{_page + 1}";
                CurrentPageBox.IsEnabled = totalPages > 1;
            }
            if (TotalPagesIndicator != null)
            {
                TotalPagesIndicator.Text = $"di {totalPages}";
            }

            if (items.Count == 0)
            {
                EmptyStateBorder.IsVisible = true;
                EmptyStateTitle.Text = isTrash ? "🗑️ Cestino vuoto" : "🖼️ Nessuna opera trovata";
                EmptyStateDescription.Text = isTrash
                    ? "Nessun elemento presente nel cestino."
                    : "Nessuna opera corrisponde ai filtri impostati o nessun archivio è stato ancora scansionato.";
                return;
            }

            EmptyStateBorder.IsVisible = false;
            foreach (var item in items)
            {
                CardsContainer.Children.Add(CreateItemCard(item, isTrash));
            }
        }
        catch (Exception ex)
        {
            StatusMessage.Text = $"Errore durante il caricamento della raccolta: {ex.Message}";
        }
    }

    private Control CreateItemCard(CollectionItem item, bool isTrash)
    {
        bool isDetailSelected = _selectedItem != null && _selectedItem.Id == item.Id && DetailDrawer.IsVisible;
        bool isBatchSelected = _isMultiSelectMode && _selectedItemIds.Contains(item.Id);
        bool isSelected = isDetailSelected || isBatchSelected;

        double cardWidth = _cardSizeMode switch { 0 => 160, 2 => 270, _ => 210 };
        double cardHeight = _cardSizeMode switch { 0 => 220, 2 => 350, _ => 275 };
        double imgHeight = _cardSizeMode switch { 0 => 115, 2 => 210, _ => 150 };
        double titleFontSize = _cardSizeMode switch { 0 => 10, 2 => 12.5, _ => 11 };
        double artistFontSize = _cardSizeMode switch { 0 => 8.5, 2 => 10.5, _ => 9.5 };
        double resBadgeFontSize = _cardSizeMode switch { 0 => 7.5, 2 => 9, _ => 8.5 };
        double expandFontSize = _cardSizeMode switch { 0 => 9, 2 => 10.5, _ => 10 };
        var expandPadding = _cardSizeMode switch { 0 => new Avalonia.Thickness(4, 2), 2 => new Avalonia.Thickness(7, 3), _ => new Avalonia.Thickness(6, 3) };

        var border = new Border
        {
            Width = cardWidth,
            Height = cardHeight,
            Background = AvaloniaThemeManager.Brush("CardBrush"),
            Focusable = true,
            Classes = { "gallery-card" },
            CornerRadius = new Avalonia.CornerRadius(6),
            Margin = new Avalonia.Thickness(6),
            Cursor = new Cursor(StandardCursorType.Hand),
            ClipToBounds = true,
            Tag = item.Id
        };
        border.Classes.Set("highlighted", isSelected);
        Avalonia.Automation.AutomationProperties.SetName(border, $"{item.DisplayTitle} — {item.DisplayArtist}");
        border.KeyDown += OnGalleryCardKeyDown;

        var grid = new Grid { RowDefinitions = new RowDefinitions($"{imgHeight},Auto,*") };

        // 1. Immagine anteprima
        var imgBorder = new Border
        {
            Background = AvaloniaThemeManager.Brush("BorderSubtleBrush"),
            ClipToBounds = true
        };
        var img = new Image
        {
            Stretch = Stretch.UniformToFill,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        imgBorder.Child = img;
        Grid.SetRow(imgBorder, 0);

        // Carica bitmap locale asincronamente
        LoadLocalThumbnailAsync(item.PreferredAssetPath, img);

        // Badge Risoluzione sovrimpressa
        var bgBrush = AvaloniaThemeManager.Brush("HeaderBackgroundBrush") as ISolidColorBrush;
        var badgeColor = bgBrush != null ? Color.FromArgb(210, bgBrush.Color.R, bgBrush.Color.G, bgBrush.Color.B) : Color.FromArgb(210, 48, 40, 42);
        var resBadge = new Border
        {
            Background = new SolidColorBrush(badgeColor),
            CornerRadius = new Avalonia.CornerRadius(3),
            Padding = new Avalonia.Thickness(4, 1),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Avalonia.Thickness(4)
        };
        resBadge.Child = new TextBlock
        {
            Text = item.ResolutionString,
            FontSize = resBadgeFontSize,
            FontWeight = FontWeight.Bold,
            Foreground = Brushes.White
        };
        var imgOverlay = new Panel();
        var expandButton = new Button
        {
            Content = "⛶ Ingrandisci",
            Classes = { "secondary" },
            FontSize = expandFontSize,
            Padding = expandPadding,
            Margin = new Avalonia.Thickness(5),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top
        };
        ToolTip.SetTip(expandButton, "Ingrandisci immagine (Invio sulla miniatura)");
        expandButton.Click += async (_, e) =>
        {
            e.Handled = true;
            await OpenImageAsync(item, expandButton);
        };

        var selectCheck = new CheckBox
        {
            IsChecked = _selectedItemIds.Contains(item.Id),
            Margin = new Avalonia.Thickness(6, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsVisible = _isMultiSelectMode
        };
        selectCheck.IsCheckedChanged += (_, _) =>
        {
            if (selectCheck.IsChecked == true)
                _selectedItemIds.Add(item.Id);
            else
                _selectedItemIds.Remove(item.Id);
            UpdateBatchActionBar();
            bool isHighlighted = (_isMultiSelectMode && _selectedItemIds.Contains(item.Id)) || (_selectedItem != null && DetailDrawer.IsVisible && _selectedItem.Id == item.Id);
            border.Classes.Set("highlighted", isHighlighted);
        };

        imgOverlay.Children.AddRange([imgBorder, resBadge, expandButton, selectCheck]);
        Grid.SetRow(imgOverlay, 0);

        // 2. Titolo e Autore
        var textStack = new StackPanel
        {
            Margin = new Avalonia.Thickness(8, 6, 8, 4),
            Spacing = 1
        };
        textStack.Children.Add(new TextBlock
        {
            Text = item.DisplayTitle,
            FontSize = titleFontSize,
            FontWeight = FontWeight.Bold,
            Foreground = AvaloniaThemeManager.Brush("InkBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        textStack.Children.Add(new TextBlock
        {
            Text = item.DisplayArtist,
            FontSize = artistFontSize,
            Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetRow(textStack, 1);

        // 3. Tag e Azioni veloci
        var bottomGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Avalonia.Thickness(8, 0, 8, 8)
        };
        var tagSummary = item.Tags.Count > 0 ? string.Join(", ", item.Tags.Take(2)) : item.FileSizeString;
        var tagBlock = new TextBlock
        {
            Text = tagSummary,
            FontSize = 9,
            Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(tagBlock, 0);

        var actionBtn = new Button
        {
            Content = isTrash ? "Ripristina" : "⋯",
            Classes = { "secondary" },
            Padding = new Avalonia.Thickness(6, 2),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            FontSize = 9,
            Height = 22
        };
        Grid.SetColumn(actionBtn, 1);

        if (isTrash)
        {
            actionBtn.Click += (s, e) =>
            {
                e.Handled = true;
                RunAction(() => _manager.SetItemTrash(item.Id, false));
            };
        }
        else
        {
            actionBtn.Click += (s, e) =>
            {
                e.Handled = true;
                OpenDetailDrawer(item);
            };
        }

        bottomGrid.Children.AddRange([tagBlock, actionBtn]);
        Grid.SetRow(bottomGrid, 2);

        grid.Children.AddRange([imgOverlay, textStack, bottomGrid]);
        border.Child = grid;

        // Menu contestuale al tasto destro sulla card
        var cardMenu = new ContextMenu();
        var mZoom = new MenuItem { Header = "⛶ Ingrandisci immagine" };
        mZoom.Click += async (_, _) => await OpenImageAsync(item, border);
        cardMenu.Items.Add(mZoom);

        var mDetail = new MenuItem { Header = "📋 Scheda dettagli" };
        mDetail.Click += (_, _) => OpenDetailDrawer(item);
        cardMenu.Items.Add(mDetail);

        // Monografia in Biblioteca (se esiste)
        var mono = AtelierIndexDesktop.Services.LibraryMonographLookup.FindMonograph(item.Artist);
        if (mono != null)
        {
            var mMono = new MenuItem { Header = $"📚 Saggio su {mono.ArtistName} (Biblioteca)" };
            mMono.Click += (_, _) => OpenMonographRequested?.Invoke(mono.RelativePath);
            cardMenu.Items.Add(mMono);
        }

        cardMenu.Items.Add(new Separator());

        var mOpenFolder = new MenuItem { Header = "📂 Mostra nel File Manager" };
        mOpenFolder.Click += (_, _) =>
        {
            var path = item.PreferredAssetPath;
            if (!string.IsNullOrEmpty(path))
            {
                PlatformLauncher.ShowInFolder(path);
            }
        };
        cardMenu.Items.Add(mOpenFolder);

        var mOpenFile = new MenuItem { Header = "🖼️ Apri con programma predefinito" };
        mOpenFile.Click += (_, _) =>
        {
            var path = item.PreferredAssetPath;
            if (!string.IsNullOrEmpty(path)) OpenFolderInFileManager(path);
        };
        cardMenu.Items.Add(mOpenFile);

        var mCopyPath = new MenuItem { Header = "📋 Copia percorso file" };
        mCopyPath.Click += async (_, _) =>
        {
            var path = item.PreferredAssetPath;
            if (!string.IsNullOrEmpty(path) && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(path);
                StatusMessage.Text = "Percorso copiato negli appunti.";
            }
        };
        cardMenu.Items.Add(mCopyPath);

        var collections = _manager.GetCollections();
        if (collections.Count > 0)
        {
            cardMenu.Items.Add(new Separator());
            var mCollections = new MenuItem { Header = "🏷️ Aggiungi alla Collezione" };
            foreach (var col in collections)
            {
                var isInCol = item.CollectionIds.Contains(col.Id);
                var colItem = new MenuItem { Header = (isInCol ? "✓ " : "   ") + col.Name };
                colItem.Click += (_, _) =>
                {
                    _manager.ToggleItemCollection(col.Id, item.Id, !isInCol);
                    ReloadSidebar();
                    ReloadData();
                };
                mCollections.Items.Add(colItem);
            }
            cardMenu.Items.Add(mCollections);
        }

        cardMenu.Items.Add(new Separator());

        if (isTrash)
        {
            var mRestore = new MenuItem { Header = "♻️ Ripristina dal cestino" };
            mRestore.Click += (_, _) => RunAction(() => _manager.SetItemTrash(item.Id, false));
            cardMenu.Items.Add(mRestore);

            var mDeletePerm = new MenuItem { Header = "❌ Elimina definitivamente" };
            mDeletePerm.Click += (_, _) =>
            {
                RunAction(() => _manager.DeletePermanently(item.Id, deletePhysicalFile: true));
                if (_selectedItem?.Id == item.Id) DetailDrawer.IsVisible = false;
                ReloadSidebar();
                ReloadData();
            };
            cardMenu.Items.Add(mDeletePerm);
        }
        else
        {
            var mTrash = new MenuItem { Header = "🗑️ Sposta nel Cestino" };
            mTrash.Click += (_, _) => RunAction(() => _manager.SetItemTrash(item.Id, true));
            cardMenu.Items.Add(mTrash);
        }
        border.ContextMenu = cardMenu;

        // Gestione clic (singolo per dettagli o selezione multipla, doppio per ingrandire)
        border.PointerPressed += async (_, e) =>
        {
            if (e.Source is Avalonia.Visual source &&
                source.GetSelfAndVisualAncestors().OfType<Button>().Any()) return;
            if (e.Source is Avalonia.Visual sourceCheck &&
                sourceCheck.GetSelfAndVisualAncestors().OfType<CheckBox>().Any()) return;

            if (e.GetCurrentPoint(border).Properties.IsLeftButtonPressed)
            {
                if (_isMultiSelectMode)
                {
                    selectCheck.IsChecked = !(selectCheck.IsChecked ?? false);
                    return;
                }

                if (e.ClickCount == 2)
                {
                    e.Handled = true;
                    await OpenImageAsync(item, border);
                }
                else
                {
                    // Opening the drawer changes the gallery layout. Wait for the
                    // system double-click interval so the second click hits this image.
                    _cardDetailTimer?.Stop();
                    var delay = TopLevel.GetTopLevel(this)?.PlatformSettings?.GetDoubleTapTime(e.Pointer.Type)
                        ?? TimeSpan.FromMilliseconds(500);
                    _cardDetailTimer = new DispatcherTimer { Interval = delay + TimeSpan.FromMilliseconds(20) };
                    _cardDetailTimer.Tick += (_, _) =>
                    {
                        _cardDetailTimer?.Stop();
                        if (!ImageViewer.IsVisible && border.IsEffectivelyVisible && TopLevel.GetTopLevel(border) is not null)
                            OpenDetailDrawer(item);
                    };
                    _cardDetailTimer.Start();
                }
            }
        };

        return border;
    }

    private static void LoadLocalThumbnailAsync(string? filePath, Image targetImage) => CollectionThumbnails.Load(filePath, targetImage);

    private async Task ResolveDuplicateAsync(CollectionItem keep, CollectionItem discard)
    {
        if (_resolvingDuplicate) return;
        _resolvingDuplicate = true; StatusMessage.Text = "Verifica dei file in corso…";
        try
        {
            await Task.Run(() => _manager.ResolveDuplicate(keep, discard, deletePhysicalFile: true));
            StatusMessage.Text = "Copia scartata nel cestino. I file e la scheda restano recuperabili.";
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

    private string ResolveArchiveDisplayName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "Archivio";
        var roots = _manager.GetArchives();
        var match = roots.FirstOrDefault(a => CollectionPaths.Equal(a.Path, path));
        if (match != null && !string.IsNullOrWhiteSpace(match.Name))
            return match.Name;
        var parentRoot = roots.FirstOrDefault(a => CollectionPaths.IsWithin(path, a.Path));
        if (parentRoot != null)
        {
            var rel = Path.GetRelativePath(parentRoot.Path, path).Replace('\\', '/');
            return $"{parentRoot.Name} / {rel}";
        }
        try
        {
            var name = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            return string.IsNullOrWhiteSpace(name) ? path : name;
        }
        catch
        {
            return path;
        }
    }

    private void OnFirstPageClicked(object? sender, RoutedEventArgs e)
    {
        if (_page == 0) return;
        _page = 0;
        ReloadData();
        ContentScrollViewer?.ScrollToHome();
    }

    private void OnPrevPageClicked(object? sender, RoutedEventArgs e)
    {
        if (_page <= 0) return;
        _page--;
        ReloadData();
        ContentScrollViewer?.ScrollToHome();
    }

    private void OnNextPageClicked(object? sender, RoutedEventArgs e)
    {
        _page++;
        ReloadData();
        ContentScrollViewer?.ScrollToHome();
    }

    private void OnLastPageClicked(object? sender, RoutedEventArgs e)
    {
        var query = SearchBox.Text?.Trim();
        var isTrash = _currentTab == CollectionSectionTab.Trash;
        var total = CollectionDatabase.Instance.CountItems(query, _selectedArchivePrefix, _selectedCollectionId, _selectedTag, _sizeFilterMode, isTrash, _smartFilterMode, _selectedTags, IncludeArchiveSubfolders);
        var totalPages = Math.Max(1, (total + PageSize - 1) / PageSize);
        if (_page == totalPages - 1) return;
        _page = totalPages - 1;
        ReloadData();
        ContentScrollViewer?.ScrollToHome();
    }

    private void OnCurrentPageGotFocus(object? sender, GotFocusEventArgs e)
    {
        Dispatcher.UIThread.Post(() => CurrentPageBox?.SelectAll());
    }

    private void OnCurrentPageKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            ExecuteJumpPage();
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            if (CurrentPageBox != null)
            {
                CurrentPageBox.Text = $"{_page + 1}";
            }
            TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus();
        }
    }

    private void OnCurrentPageLostFocus(object? sender, RoutedEventArgs e)
    {
        ExecuteJumpPage();
    }

    private void OnJumpPageClicked(object? sender, RoutedEventArgs e)
    {
        ExecuteJumpPage();
    }

    private void ExecuteJumpPage()
    {
        var rawText = CurrentPageBox?.Text?.Trim();
        var query = SearchBox.Text?.Trim();
        var isTrash = _currentTab == CollectionSectionTab.Trash;
        var total = CollectionDatabase.Instance.CountItems(query, _selectedArchivePrefix, _selectedCollectionId, _selectedTag, _sizeFilterMode, isTrash, _smartFilterMode, _selectedTags, IncludeArchiveSubfolders);
        var totalPages = Math.Max(1, (total + PageSize - 1) / PageSize);

        if (int.TryParse(rawText, out var targetPage))
        {
            var clamped = Math.Clamp(targetPage, 1, totalPages);
            var targetIndex = clamped - 1;
            if (targetIndex != _page)
            {
                _page = targetIndex;
                ReloadData();
                ContentScrollViewer?.ScrollToHome();
                return;
            }
        }

        if (CurrentPageBox != null)
        {
            CurrentPageBox.Text = $"{_page + 1}";
        }
    }

    private void RenderDuplicates()
    {
        CardsContainer.IsVisible = false;
        DuplicatesContainer.IsVisible = true;
        DuplicatesContainer.Children.Clear();

        var duplicates = _manager.GetDuplicates(_selectedArchivePrefix);
        _currentItems = duplicates.SelectMany(d => new[] { d.ItemA, d.ItemB }).DistinctBy(i => i.Id).ToList();

        if (!string.IsNullOrEmpty(_selectedArchivePrefix))
        {
            ResultsHeaderLabel.Text = $"Duplicati in «{ResolveArchiveDisplayName(_selectedArchivePrefix)}»: {duplicates.Count} coppie";
        }
        else
        {
            ResultsHeaderLabel.Text = $"Duplicati rilevati (Tutte le opere): {duplicates.Count} coppie";
        }

        if (duplicates.Count == 0)
        {
            EmptyStateBorder.IsVisible = true;
            EmptyStateTitle.Text = "✨ Nessun duplicato trovato";
            EmptyStateDescription.Text = !string.IsNullOrEmpty(_selectedArchivePrefix)
                ? $"Nessuna coppia duplicata trovata nella cartella «{ResolveArchiveDisplayName(_selectedArchivePrefix)}»."
                : "Nessuna coppia da esaminare nelle impronte indicizzate. Esegui una scansione per aggiornare i file.";
            return;
        }

        EmptyStateBorder.IsVisible = false;
        foreach (var dup in duplicates)
        {
            DuplicatesContainer.Children.Add(CreateDuplicateCard(dup));
        }
    }

    private Control CreateDuplicateItemColumn(CollectionItem item, string label, string reason, bool isRecommended, bool isInferior)
    {
        var colGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            VerticalAlignment = VerticalAlignment.Center
        };

        // Riquadro miniatura con click per ingrandire
        var thumbBorder = new Border
        {
            Tag = item.Id,
            Focusable = true,
            Width = 84,
            Height = 84,
            CornerRadius = new Avalonia.CornerRadius(4),
            ClipToBounds = true,
            Background = AvaloniaThemeManager.Brush("BorderSubtleBrush"),
            BorderBrush = isRecommended ? AvaloniaThemeManager.Brush("VermilionBrush") : AvaloniaThemeManager.Brush("BorderSubtleBrush"),
            BorderThickness = new Avalonia.Thickness(isRecommended ? 2 : 1),
            Margin = new Avalonia.Thickness(0, 0, 10, 0),
            Cursor = new Cursor(StandardCursorType.Hand)
        };
        ToolTip.SetTip(thumbBorder, "Ingrandisci immagine (Invio)");
        thumbBorder.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None) return;
            e.Handled = true;
            await OpenImageAsync(item, thumbBorder);
        };

        var img = new Image
        {
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        thumbBorder.Child = img;
        thumbBorder.PointerPressed += async (_, e) =>
        {
            if (e.GetCurrentPoint(thumbBorder).Properties.IsLeftButtonPressed)
            {
                await OpenImageAsync(item, thumbBorder);
            }
        };

        LoadLocalThumbnailAsync(item.PreferredAssetPath, img);
        Grid.SetColumn(thumbBorder, 0);

        // Informazioni testuali e badge raccomandazione
        var infoStack = new StackPanel
        {
            Spacing = 2.5,
            VerticalAlignment = VerticalAlignment.Center
        };

        var titleBlock = new TextBlock
        {
            Text = $"{label}: {item.DisplayTitle}",
            FontWeight = FontWeight.Bold,
            FontSize = 11,
            Foreground = AvaloniaThemeManager.Brush("InkBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        infoStack.Children.Add(titleBlock);

        if (isRecommended)
        {
            var badge = new Border
            {
                Background = AvaloniaThemeManager.Brush("HeaderBackgroundBrush"),
                CornerRadius = new Avalonia.CornerRadius(3),
                Padding = new Avalonia.Thickness(6, 1.5),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Avalonia.Thickness(0, 1, 0, 1)
            };
            badge.Child = new TextBlock
            {
                Text = reason,
                FontSize = 9,
                FontWeight = FontWeight.Bold,
                Foreground = Brushes.White
            };
            infoStack.Children.Add(badge);
        }
        else if (isInferior)
        {
            var badge = new Border
            {
                Background = AvaloniaThemeManager.Brush("BorderSubtleBrush"),
                CornerRadius = new Avalonia.CornerRadius(3),
                Padding = new Avalonia.Thickness(5, 1),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Avalonia.Thickness(0, 1, 0, 1)
            };
            badge.Child = new TextBlock
            {
                Text = reason,
                FontSize = 8.5,
                Foreground = AvaloniaThemeManager.Brush("TextMutedBrush")
            };
            infoStack.Children.Add(badge);
        }
        else
        {
            var badge = new TextBlock
            {
                Text = reason,
                FontSize = 8.5,
                Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"),
                Margin = new Avalonia.Thickness(0, 1)
            };
            infoStack.Children.Add(badge);
        }

        var specsBlock = new TextBlock
        {
            Text = $"{item.ResolutionString} · {item.FileSizeString}",
            FontSize = 10,
            FontWeight = isRecommended ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = isRecommended ? AvaloniaThemeManager.Brush("VermilionBrush") : AvaloniaThemeManager.Brush("TextMutedBrush")
        };
        infoStack.Children.Add(specsBlock);

        var pathBlock = new TextBlock
        {
            Text = item.PreferredAssetPath ?? "",
            FontSize = 9,
            Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"),
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        if (!string.IsNullOrEmpty(item.PreferredAssetPath))
        {
            ToolTip.SetTip(pathBlock, item.PreferredAssetPath);
        }
        infoStack.Children.Add(pathBlock);

        Grid.SetColumn(infoStack, 1);
        colGrid.Children.AddRange([thumbBorder, infoStack]);

        return colGrid;
    }

    private Control CreateDuplicateCard(DuplicateCandidate dup)
    {
        var card = new Border
        {
            Background = AvaloniaThemeManager.Brush("CardBrush"),
            BorderBrush = AvaloniaThemeManager.Brush("VermilionBrush"),
            BorderThickness = new Avalonia.Thickness(1),
            CornerRadius = new Avalonia.CornerRadius(6),
            Padding = new Avalonia.Thickness(12, 10),
            Margin = new Avalonia.Thickness(0, 0, 0, 8)
        };

        var stack = new StackPanel { Spacing = 6 };

        // Intestazione con motivo
        var headerGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        headerGrid.Children.Add(new TextBlock
        {
            Text = $"⚠️ {dup.Reason}",
            FontWeight = FontWeight.Bold,
            FontSize = 11.5,
            Foreground = AvaloniaThemeManager.Brush("VermilionBrush"),
            VerticalAlignment = VerticalAlignment.Center
        });

        var btnCompare = new Button
        {
            Content = "Confronta dettagliatamente →",
            Classes = { "vermilion" },
            Padding = new Avalonia.Thickness(10, 4),
            FontSize = 10.5
        };
        Grid.SetColumn(btnCompare, 1);
        btnCompare.Click += async (_, _) =>
        {
            if (VisualRoot is Window window)
            {
                var dialog = new DuplicateComparisonDialog(dup);
                await dialog.ShowDialog(window);
                ReloadData();
            }
        };
        headerGrid.Children.Add(btnCompare);
        stack.Children.Add(headerGrid);

        // Riepilogo comparativo A vs B con miniature affiancate e indicatore migliore
        var rec = dup.Recommendation;
        var summaryGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,1,*"), Margin = new Avalonia.Thickness(0, 4, 0, 4) };

        var colA = CreateDuplicateItemColumn(
            dup.ItemA, "Copia A", rec.ReasonA,
            isRecommended: rec.Preferred == DuplicatePreference.ItemA,
            isInferior: rec.Preferred == DuplicatePreference.ItemB);
        colA.Margin = new Avalonia.Thickness(0, 0, 8, 0);
        Grid.SetColumn(colA, 0);

        var divider = new Border { Background = AvaloniaThemeManager.Brush("BorderSubtleBrush"), Width = 1, Margin = new Avalonia.Thickness(4, 0) };
        Grid.SetColumn(divider, 1);

        var colB = CreateDuplicateItemColumn(
            dup.ItemB, "Copia B", rec.ReasonB,
            isRecommended: rec.Preferred == DuplicatePreference.ItemB,
            isInferior: rec.Preferred == DuplicatePreference.ItemA);
        colB.Margin = new Avalonia.Thickness(8, 0, 0, 0);
        Grid.SetColumn(colB, 2);

        summaryGrid.Children.AddRange([colA, divider, colB]);
        stack.Children.Add(summaryGrid);

        // Azioni rapide con pulsante consigliato in risalto
        var actionsRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Avalonia.Thickness(0, 4, 0, 0) };
        var btnKeepA = new Button
        {
            Content = "Conserva A (B nel cestino)",
            Classes = { rec.Preferred == DuplicatePreference.ItemA ? "vermilion" : "secondary" },
            Padding = new Avalonia.Thickness(8, 3),
            FontSize = 9.5
        };
        btnKeepA.Click += async (_, _) =>
        {
            await ResolveDuplicateAsync(dup.ItemA, dup.ItemB);
            ReloadData();
        };

        var btnKeepB = new Button
        {
            Content = "Conserva B (A nel cestino)",
            Classes = { rec.Preferred == DuplicatePreference.ItemB ? "vermilion" : "secondary" },
            Padding = new Avalonia.Thickness(8, 3),
            FontSize = 9.5
        };
        btnKeepB.Click += async (_, _) =>
        {
            await ResolveDuplicateAsync(dup.ItemB, dup.ItemA);
            ReloadData();
        };

        var btnKeepBoth = new Button
        {
            Content = "Conserva entrambe",
            Classes = { "secondary" },
            Padding = new Avalonia.Thickness(8, 3),
            FontSize = 9.5
        };
        btnKeepBoth.Click += (_, _) =>
        {
            CollectionDatabase.Instance.SaveDuplicateDecision(dup.ItemA.Id, dup.ItemB.Id, "KeepBoth");
            ReloadData();
        };

        actionsRow.Children.AddRange([btnKeepA, btnKeepB, btnKeepBoth]);
        stack.Children.Add(actionsRow);

        card.Child = stack;
        return card;
    }

    // ----------------------------------------------------
    // PANNELLO DETTAGLIO RICHIUDIBILE
    // ----------------------------------------------------

    private void UpdateCardSelectionHighlights()
    {
        if (CardsContainer == null) return;
        foreach (var control in CardsContainer.Children)
        {
            if (control is Border card && card.Tag is string itemId)
            {
                bool isDetailSelected = _selectedItem != null && DetailDrawer.IsVisible && itemId == _selectedItem.Id;
                bool isBatchSelected = _isMultiSelectMode && _selectedItemIds.Contains(itemId);
                bool isHighlighted = isDetailSelected || isBatchSelected;
                card.Classes.Set("highlighted", isHighlighted);

                if (card.Child is Grid g && g.Children.OfType<Panel>().FirstOrDefault() is { } overlay)
                {
                    if (overlay.Children.OfType<CheckBox>().FirstOrDefault() is { } chk)
                    {
                        chk.IsVisible = _isMultiSelectMode;
                        chk.IsChecked = _selectedItemIds.Contains(itemId);
                    }
                }
            }
        }
    }

    private void OpenDetailDrawer(CollectionItem item) => LoadEditorialDetail(item);

    private async void OnCopyDetailPathClicked(object? sender, RoutedEventArgs e)
    {
        var path = _selectedItem?.PreferredAssetPath;
        if (!string.IsNullOrEmpty(path) && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(path);
            StatusMessage.Text = "Percorso copiato negli appunti.";
        }
    }

    private void OnCloseDetailClicked(object? sender, RoutedEventArgs e)
    {
        RememberDetailDraft();
        DetailDrawer.IsVisible = false;
        _selectedItem = null;
        UpdateCardSelectionHighlights();
    }

    private DispatcherTimer? _saveSuccessTimer;

    private void OnSaveDetailClicked(object? sender, RoutedEventArgs e) => SaveEditorialDetail();

    private void OnAddTagClicked(object? sender, RoutedEventArgs e)
    {
        AddTagFromInput();
    }

    private void OnNewTagKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddTagFromInput();
        }
    }

    private void RefreshDetailTags(CollectionItem item) => LoadEditorialDetail(item);

    private void AddTagFromInput()
    {
        if (_selectedItem is null) return;
        var tag = NewTagBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(tag))
        {
            _manager.AddTag(_selectedItem.Id, tag);
            NewTagBox.Text = string.Empty;
            RefreshDetailTags(_selectedItem);
        }
    }

    private async void OnSaveAsThemeClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedItem?.PreferredAssetPath is not { } path || !File.Exists(path))
        {
            StatusMessage.Text = "Impossibile ricavare lo stile: file dell'immagine non trovato.";
            return;
        }

        var theme = ArtworkPaletteExtractor.ExtractThemeFromImage(path, _selectedItem.Title, _selectedItem.Artist);
        if (theme is null)
        {
            StatusMessage.Text = "Impossibile estrarre la palette cromatica da questo formato di immagine.";
            return;
        }

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is Window parentWindow)
        {
            var dialog = new Dialogs.SaveCustomThemeDialog(theme);
            await dialog.ShowDialog(parentWindow);
            if (dialog.Confirmed)
            {
                CustomThemeStore.Save(dialog.ResultTheme);
                StatusMessage.Text = $"Stile '{dialog.ResultTheme.Name}' salvato con successo.";
                if (dialog.ApplyImmediately)
                {
                    ApplyCustomThemeRequested?.Invoke(dialog.ResultTheme);
                }
            }
        }
        else
        {
            CustomThemeStore.Save(theme);
            StatusMessage.Text = $"Stile '{theme.Name}' salvato con successo.";
            ApplyCustomThemeRequested?.Invoke(theme);
        }
    }

    private void OnOpenFolderClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedItem?.PreferredAssetPath is { } path)
            PlatformLauncher.ShowInFolder(path);
    }

    private void OnOpenFileClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedItem?.PreferredAssetPath is { } path) PlatformLauncher.OpenFile(path);
    }

    private void OnTrashItemClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        RunAction(() => _manager.SetItemTrash(_selectedItem.Id, !_selectedItem.IsTrash));
        DetailDrawer.IsVisible = false;
        _selectedItem = null;
        ReloadData();
    }

    private void OnDeletePermanentlyClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedItem is null) return;
        var itemId = _selectedItem.Id;
        RunAction(() => _manager.DeletePermanently(itemId, deletePhysicalFile: true));
        DetailDrawer.IsVisible = false;
        _selectedItem = null;
        StatusMessage.Text = "Opera eliminata definitivamente dal catalogo e dal cestino.";
        ReloadSidebar();
        ReloadData();
    }

    // ----------------------------------------------------
    // AZIONI TOOLBAR E VISTE
    // ----------------------------------------------------

    private void OnAllItemsClicked(object? sender, RoutedEventArgs e)
    {
        _currentTab = CollectionSectionTab.AllItems;
        _selectedArchivePrefix = null;
        _selectedCollectionId = null;
        _selectedTag = null;
        UpdateNavStyles();
        ReloadSidebar();
        ReloadData();
    }

    private void OnDuplicatesClicked(object? sender, RoutedEventArgs e)
    {
        // Se si è già nella vista duplicati con un archivio selezionato,
        // un ulteriore click su Duplicati deseleziona l'archivio per mostrare tutti i duplicati globali
        if (_currentTab == CollectionSectionTab.Duplicates && _selectedArchivePrefix != null)
        {
            _selectedArchivePrefix = null;
        }
        _currentTab = CollectionSectionTab.Duplicates;
        _selectedCollectionId = null;
        _selectedTag = null;
        UpdateNavStyles();
        ReloadSidebar();
        ReloadData();
    }

    private void OnTrashClicked(object? sender, RoutedEventArgs e)
    {
        _currentTab = CollectionSectionTab.Trash;
        _selectedArchivePrefix = null;
        _selectedCollectionId = null;
        _selectedTag = null;
        UpdateNavStyles();
        ReloadSidebar();
        ReloadData();
    }

    private async void OnAddArchiveClicked(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (VisualRoot is Window window && window.StorageProvider.CanPickFolder)
            {
                var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Seleziona cartella da aggiungere alla Raccolta di ArtUro",
                    AllowMultiple = false
                });

                if (folders.Count > 0)
                {
                    var folderPath = await MappedStorage.RememberAsync(folders[0]);
                    var folderName = folders[0].Name;
                    var archive = _manager.AddArchive(folderName, folderPath);

                    // Avvia scansione asincrona
                    StartScanSingle(archive);
                }
            }

        }
        catch (Exception ex) { StatusMessage.Text = ex.Message; }
    }

    private void OnScanAllClicked(object? sender, RoutedEventArgs e)
    {
        if (_manager.IsScanning) return;

        ScanProgressBorder.IsVisible = true;
        ScanProgressBar.IsIndeterminate = true;
        ScanStatusText.Text = "Avvio scansione archivi...";

        var progress = new Progress<(int current, int total, string file)>(p =>
        {
            ScanProgressBar.IsIndeterminate = false;
            ScanProgressBar.Maximum = p.total;
            ScanProgressBar.Value = p.current;
            ScanStatusText.Text = $"Scansione: {p.file}";
            ScanCountText.Text = $"{p.current} / {p.total}";
        });

        Task.Run(async () =>
        {
            try
            {
                await _manager.ScanAllArchivesAsync(progress);
            }
            catch (Exception ex) { Dispatcher.UIThread.Post(() => StatusMessage.Text = ex.Message); }
            finally
            {
                Dispatcher.UIThread.Post(() =>
                {
                    ScanProgressBorder.IsVisible = false;
                    if (!string.IsNullOrWhiteSpace(_manager.LastError)) StatusMessage.Text = _manager.LastError;
                    Refresh();
                });
            }
        });
    }

    private void StartScanSingle(ArchiveRoot archive)
    {
        ScanProgressBorder.IsVisible = true;
        ScanProgressBar.IsIndeterminate = true;
        ScanStatusText.Text = $"Scansione di «{archive.Name}»...";

        var progress = new Progress<(int current, int total, string file)>(p =>
        {
            ScanProgressBar.IsIndeterminate = false;
            ScanProgressBar.Maximum = p.total;
            ScanProgressBar.Value = p.current;
            ScanStatusText.Text = $"{p.file}";
            ScanCountText.Text = $"{p.current} / {p.total}";
        });

        Task.Run(async () =>
        {
            try
            {
                await _manager.ScanSingleArchiveAsync(archive, progress);
            }
            catch (Exception ex) { Dispatcher.UIThread.Post(() => StatusMessage.Text = ex.Message); }
            finally
            {
                Dispatcher.UIThread.Post(() =>
                {
                    ScanProgressBorder.IsVisible = false;
                    if (!string.IsNullOrWhiteSpace(_manager.LastError)) StatusMessage.Text = _manager.LastError;
                    Refresh();
                });
            }
        });
    }

    private async void OnNewCollectionClicked(object? sender, RoutedEventArgs e)
    {
        var existing = _manager.GetCollections();
        var defaultName = $"Collezione #{existing.Count + 1}";
        if (VisualRoot is Window window)
        {
            var name = await TextInputDialog.PromptAsync(window, "Nuova Collezione", "Nome della nuova collezione:", defaultName);
            if (!string.IsNullOrWhiteSpace(name))
            {
                var created = _manager.CreateCollection(name);
                CollectionsSectionToggle.IsChecked = true;
                OnToggleCollectionSectionClicked(this, new RoutedEventArgs());
                _currentTab = CollectionSectionTab.Collection;
                _selectedCollectionId = created.Id;
                _selectedArchivePrefix = null;
                _selectedTag = null;
                UpdateNavStyles();
                ReloadSidebar();
                ReloadData();
            }
        }
        else
        {
            _manager.CreateCollection(defaultName);
            ReloadSidebar();
        }
    }

    private async void OnEmptyTrashClicked(object? sender, RoutedEventArgs e)
    {
        EmptyTrashButton.IsEnabled = false;
        try { await _manager.EmptyCatalogTrashAsync(); ReloadSidebar(); ReloadData(); }
        catch (Exception ex) { StatusMessage.Text = ex.Message; }
        finally { EmptyTrashButton.IsEnabled = true; }
    }

    private void OnSearchBoxKeyUp(object? sender, KeyEventArgs e)
    {
        // Moving the caret or tabbing out must not rebuild a grid that just received focus.
        if (SearchBox.Text?.Trim() == _gallerySearch)
        {
            _searchDebounceTimer?.Stop();
            return;
        }
        if (e.Key == Key.Enter)
        {
            _searchDebounceTimer?.Stop();
            ReloadData();
            return;
        }

        if (_searchDebounceTimer == null)
        {
            _searchDebounceTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _searchDebounceTimer.Tick += (_, _) =>
            {
                _searchDebounceTimer.Stop();
                ReloadData();
            };
        }

        _searchDebounceTimer.Stop();
        _searchDebounceTimer.Start();
    }

    private void OnSortChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        _sortMode = (sender as ComboBox)?.SelectedIndex ?? SortComboBox?.SelectedIndex ?? 0;
        ReloadData();
    }

    private void OnCardSizeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        _cardSizeMode = (sender as ComboBox)?.SelectedIndex ?? CardSizeComboBox?.SelectedIndex ?? 1;
        ReloadData();
    }

    private void OnSizeMenuItemClicked(object? sender, RoutedEventArgs e)
    {
        _sizeFilterMode = sender == FilterSizeLarge ? 1
            : sender == FilterSizeMedium ? 2
            : sender == FilterSizeSmall ? 3
            : 0;

        UpdateSizeFilterUi();
        ReloadData();
    }

    private void OnClearSizeFilterClicked(object? sender, RoutedEventArgs e)
    {
        _sizeFilterMode = 0;
        UpdateSizeFilterUi();
        ReloadData();
    }

    private void OnSizeChipClicked(object? sender, RoutedEventArgs e) => OnSizeMenuItemClicked(sender, e);

    private void UpdateSizeFilterUi()
    {
        if (FilterSizeAll is not null)
            FilterSizeAll.Header = _sizeFilterMode == 0 ? "✓ Tutte le dimensioni" : "   Tutte le dimensioni";
        if (FilterSizeLarge is not null)
            FilterSizeLarge.Header = _sizeFilterMode == 1 ? "✓ 🖨️ Grandi (> 2.000 px)" : "   🖨️ Grandi (> 2.000 px)";
        if (FilterSizeMedium is not null)
            FilterSizeMedium.Header = _sizeFilterMode == 2 ? "✓ 🖼️ Medie (1.000–2.000 px)" : "   🖼️ Medie (1.000–2.000 px)";
        if (FilterSizeSmall is not null)
            FilterSizeSmall.Header = _sizeFilterMode == 3 ? "✓ 📋 Piccole (< 1.000 px)" : "   📋 Piccole (< 1.000 px)";

        if (SizeFilterLabel is not null)
        {
            SizeFilterLabel.Text = _sizeFilterMode switch
            {
                1 => "🖨️ > 2.000 px",
                2 => "🖼️ 1.000–2.000 px",
                3 => "📋 < 1.000 px",
                _ => "Dimensioni: Tutte"
            };
        }

        if (BtnClearSizeFilter is not null)
        {
            BtnClearSizeFilter.IsVisible = _sizeFilterMode != 0;
        }

        if (BtnSizeFilter is not null)
        {
            if (_sizeFilterMode != 0)
            {
                BtnSizeFilter.Classes.Remove("secondary");
                if (!BtnSizeFilter.Classes.Contains("mode-active"))
                    BtnSizeFilter.Classes.Add("mode-active");
            }
            else
            {
                BtnSizeFilter.Classes.Remove("mode-active");
                if (!BtnSizeFilter.Classes.Contains("secondary"))
                    BtnSizeFilter.Classes.Add("secondary");
            }
        }
    }

    private void OnSmartFilterChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        _smartFilterMode = (sender as ComboBox)?.SelectedIndex ?? SmartFilterComboBox?.SelectedIndex ?? 0;
        ReloadData();
    }

    private void OnToggleMultiSelectClicked(object? sender, RoutedEventArgs e)
    {
        _isMultiSelectMode = !_isMultiSelectMode;
        if (!_isMultiSelectMode)
        {
            _selectedItemIds.Clear();
            ToggleMultiSelectButton.Content = "☑️ Seleziona";
        }
        else
        {
            ToggleMultiSelectButton.Content = "✓ Fine Selezione";
        }
        UpdateBatchActionBar();
        UpdateCardSelectionHighlights();
    }

    private void UpdateBatchActionBar()
    {
        BatchActionBar.IsVisible = _isMultiSelectMode;
        var count = _selectedItemIds.Count;
        BatchCountText.Text = $"{count} {(count == 1 ? "opera selezionata" : "opere selezionate")}";
        bool hasSelection = count > 0;
        bool isTrash = _currentTab == CollectionSectionTab.Trash;
        BtnBatchTag.IsEnabled = hasSelection && !isTrash;
        BtnBatchCollection.IsEnabled = hasSelection && !isTrash;
        BtnBatchTrash.IsEnabled = hasSelection;
        BtnBatchTrash.IsVisible = !isTrash;
        BtnBatchRestore.IsEnabled = hasSelection;
        BtnBatchRestore.IsVisible = isTrash;
        BtnBatchDeletePerm.IsEnabled = hasSelection;
        BtnBatchDeletePerm.IsVisible = isTrash;
    }

    private void OnBatchSelectAllClicked(object? sender, RoutedEventArgs e)
    {
        foreach (var item in _currentItems)
        {
            _selectedItemIds.Add(item.Id);
        }
        UpdateBatchActionBar();
        UpdateCardSelectionHighlights();
    }

    private void OnBatchDeselectAllClicked(object? sender, RoutedEventArgs e)
    {
        _selectedItemIds.Clear();
        UpdateBatchActionBar();
        UpdateCardSelectionHighlights();
    }

    private void OnCloseBatchBarClicked(object? sender, RoutedEventArgs e)
    {
        _isMultiSelectMode = false;
        _selectedItemIds.Clear();
        ToggleMultiSelectButton.Content = "☑️ Seleziona";
        UpdateBatchActionBar();
        UpdateCardSelectionHighlights();
    }

    private void OnBatchTagClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedItemIds.Count == 0) return;
        var window = TopLevel.GetTopLevel(this) as Window;

        var allTags = _manager.GetTags();
        var menu = new ContextMenu();

        if (allTags.Count > 0)
        {
            var header = new MenuItem { Header = "🏷️ Assegna tag esistente:", IsEnabled = false };
            menu.Items.Add(header);
            foreach (var tag in allTags)
            {
                var tagName = tag.Name;
                var tItem = new MenuItem { Header = $"#{tagName} ({tag.ItemCount})" };
                tItem.Click += (_, _) =>
                {
                    _manager.AddTagToItems(_selectedItemIds, tagName);
                    StatusMessage.Text = $"Tag #{tagName} assegnato a {_selectedItemIds.Count} opere.";
                    ReloadSidebar();
                    ReloadData();
                };
                menu.Items.Add(tItem);
            }
            menu.Items.Add(new Separator());
        }

        var newTagItem = new MenuItem { Header = "➕ Nuovo tag personalizzato…" };
        newTagItem.Click += async (_, _) =>
        {
            if (window == null) return;
            var tag = await TextInputDialog.PromptAsync(window, "Aggiungi Tag Multiplo", "Inserisci il tag da assegnare a tutte le opere selezionate:");
            if (!string.IsNullOrWhiteSpace(tag))
            {
                _manager.AddTagToItems(_selectedItemIds, tag.Trim());
                StatusMessage.Text = $"Tag #{tag.Trim()} assegnato a {_selectedItemIds.Count} opere.";
                ReloadSidebar();
                ReloadData();
            }
        };
        menu.Items.Add(newTagItem);
        menu.Open(BtnBatchTag);
    }

    private void OnBatchCollectionClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedItemIds.Count == 0) return;
        var collections = _manager.GetCollections();
        var menu = new ContextMenu();

        if (collections.Count > 0)
        {
            var header = new MenuItem { Header = "📁 Aggiungi a collezione:", IsEnabled = false };
            menu.Items.Add(header);
            foreach (var col in collections)
            {
                var c = col;
                var mItem = new MenuItem { Header = c.Name };
                mItem.Click += (_, _) =>
                {
                    _manager.AddItemsToCollection(c.Id, _selectedItemIds);
                    StatusMessage.Text = $"{_selectedItemIds.Count} opere aggiunte a \"{c.Name}\".";
                    ReloadSidebar();
                    ReloadData();
                };
                menu.Items.Add(mItem);
            }
            menu.Items.Add(new Separator());
        }

        var newColItem = new MenuItem { Header = "➕ Nuova collezione…" };
        newColItem.Click += (_, eArgs) =>
        {
            OnNewCollectionClicked(sender, eArgs);
        };
        menu.Items.Add(newColItem);
        menu.Open(BtnBatchCollection);
    }

    private void OnBatchTrashClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedItemIds.Count == 0) return;
        var count = _selectedItemIds.Count;
        _manager.SetItemsTrash(_selectedItemIds, true);
        _selectedItemIds.Clear();
        UpdateBatchActionBar();
        StatusMessage.Text = $"{count} opere spostate nel cestino.";
        ReloadSidebar();
        ReloadData();
    }

    private void OnBatchRestoreClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedItemIds.Count == 0) return;
        var count = _selectedItemIds.Count;
        _manager.SetItemsTrash(_selectedItemIds, false);
        _selectedItemIds.Clear();
        UpdateBatchActionBar();
        StatusMessage.Text = $"{count} opere ripristinate dal cestino.";
        ReloadSidebar();
        ReloadData();
    }

    private void OnBatchDeletePermClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedItemIds.Count == 0) return;
        var count = _selectedItemIds.Count;
        _manager.DeletePermanentlyMultiple(_selectedItemIds, deletePhysicalFiles: true);
        _selectedItemIds.Clear();
        UpdateBatchActionBar();
        StatusMessage.Text = $"{count} opere eliminate definitivamente.";
        ReloadSidebar();
        ReloadData();
    }

    public void SearchArtistInCollection(string artist)
    {
        _currentTab = CollectionSectionTab.AllItems;
        _selectedArchivePrefix = null;
        _selectedCollectionId = null;
        _selectedTag = null;
        _sizeFilterMode = 0;
        _smartFilterMode = 0;
        SearchBox.Text = artist;
        SmartFilterComboBox.SelectedIndex = 0;
        UpdateNavStyles();
        ReloadSidebar();
        ReloadData();
    }

    private void UpdateMonographButtonForCurrentDetail()
    {
        var artist = DetailArtistBox?.Text;
        var mono = AtelierIndexDesktop.Services.LibraryMonographLookup.FindMonograph(artist);
        if (mono != null)
        {
            BtnOpenMonograph.Content = $"📚 Saggio su {mono.ArtistName} →";
            BtnOpenMonograph.Tag = mono.RelativePath;
            BtnOpenMonograph.IsVisible = true;
        }
        else
        {
            BtnOpenMonograph.IsVisible = false;
            BtnOpenMonograph.Tag = null;
        }
    }

    private void OnOpenMonographClicked(object? sender, RoutedEventArgs e)
    {
        if (BtnOpenMonograph.Tag is string relPath)
        {
            OpenMonographRequested?.Invoke(relPath);
        }
    }

    private static void SetChipState(Button chip, bool isActive)
    {
        chip.Classes.Set("chip-active", isActive);
        chip.Classes.Set("chip-inactive", !isActive);
    }
}
