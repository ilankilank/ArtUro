using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using AtelierIndexDesktop.Services;
using Button = Avalonia.Controls.Button;
using Orientation = Avalonia.Layout.Orientation;

namespace AtelierIndexDesktop.Controls;

internal sealed class LibraryTreeItem : INotifyPropertyChanged
{
    private bool _isExpanded;
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; set; } = string.Empty;
    public string DisplayTitle { get; set; } = string.Empty;
    public string FullTitle => Document?.Title ?? DisplayTitle;
    public string RelativePath { get; set; } = string.Empty;
    public bool IsFolder { get; set; }
    public string Icon => IsFolder ? "📁" : "📜";
    public string FontFam => IsFolder ? "Segoe UI" : "Georgia";
    public FontWeight FontW => IsFolder ? FontWeight.SemiBold : FontWeight.Normal;
    public IBrush TextColor => IsFolder 
        ? AvaloniaThemeManager.Brush("VermilionBrush")
        : AvaloniaThemeManager.Brush("InkBrush");
    public int DocumentCount { get; set; }
    public string BadgeCount => IsFolder ? $"{DocumentCount}" : string.Empty;
    public MarkdownDocument? Document { get; set; }
    public ObservableCollection<LibraryTreeItem> Children { get; set; } = [];

    public bool IsExpanded
    {
        get => _isExpanded;
        set
        {
            if (_isExpanded != value)
            {
                _isExpanded = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
            }
        }
    }
}

public partial class LibraryPanelControl : UserControl
{
    public event Action<string, string>? TransferRequested;
    public event Action<string>? ViewInCollectionRequested;
    private bool _treeAllExpanded;
    private bool _forceFullCatalogRender;

    private void OnToggleTreeCollapseClicked(object? sender, RoutedEventArgs e)
    {
        _treeAllExpanded = !TreeItems(_treeRootItems).Any(item => item.IsFolder && item.IsExpanded);

        void SetExpandedRecursive(IEnumerable<LibraryTreeItem> items, bool expanded)
        {
            foreach (var item in items)
            {
                if (item.IsFolder)
                {
                    item.IsExpanded = expanded;
                    SetExpandedRecursive(item.Children, expanded);
                }
            }
        }

        SetExpandedRecursive(_treeRootItems, _treeAllExpanded);
        UpdateTreeCollapseButton();
    }

    private static readonly Regex InlinePattern = new(
        @"(?<fnlink>\[?\[\^(?<fnnum>\d+)\^?\]\((?<fntarget>[^)]+)\)\]?)|(?<fnref>\[\^(?<refnum>\d+)\^?\])|(?<link>\[(?<label>[^\]]+)\]\((?<target>[^)]+)\))|(?<bold>\*\*(?<boldtext>.+?)\*\*)|(?<code>`(?<codetext>[^`]+)`)|(?<italic>(?<!\*)\*(?<italictext>[^*]+)\*)",
        RegexOptions.Compiled);

    private static readonly Regex HeadingPattern = new(@"^(?<level>#{1,6})\s+(?<title>.+?)\s*#*\s*$", RegexOptions.Compiled);
    private static readonly Regex ListPattern = new(@"^(?<marker>[-+*]|\d+[.)])\s+(?<text>.+)$", RegexOptions.Compiled);

    private readonly MarkdownLibraryCatalog _catalog = new();
    private List<MarkdownDocument> _allDocuments = [];
    private readonly ObservableCollection<LibraryTreeItem> _treeRootItems = [];
    private MarkdownDocument? _currentDocument;
    private string _inferredArtist = string.Empty;
    private readonly List<(string Title, Control Element)> _outlineItems = [];
    private bool _explorerVisible = true;
    private int _currentFindIndex = -1;
    private readonly List<Control> _findMatchElements = [];

    private bool _mobile;
    private bool _singlePane;
    private bool _mobileOpenAfterArrange;
    private void RevealMobileDocument()
    {
        // Carousel pages can be opened before their first layout pass.
        if (Bounds.Width <= 0) { _mobileOpenAfterArrange = true; return; }
        if (IsNarrow) _explorerVisible = false;
        ApplyExplorerVisibility();
    }
    internal bool HandleMobileBack(bool returnToIndex = true)
    {
        if (OutlineButton.Flyout?.IsOpen == true) { OutlineButton.Flyout.Hide(); return true; }
        if (DocumentMenuButton.Flyout?.IsOpen == true) { DocumentMenuButton.Flyout.Hide(); return true; }
        if (ReaderAppearanceButton.Flyout?.IsOpen == true) { ReaderAppearanceButton.Flyout.Hide(); return true; }
        if (_mobile && LibraryFindBar.IsVisible) { OnCloseFindClicked(this, new RoutedEventArgs()); return true; }
        if (!returnToIndex || !_mobile || !IsNarrow || _explorerVisible) return false;
        _explorerVisible = true; ApplyExplorerVisibility(); return true;
    }
    private bool IsNarrow => _singlePane || (Bounds.Width > 0 && Bounds.Width < (_mobile ? 760 : 560));

    public void ConfigureForMobile(bool singlePane = false)
    {
        _singlePane = singlePane;
        if (_mobile) { ApplyExplorerVisibility(); return; }
        _mobile = true;
        SearchBox.Watermark = "Cerca nella biblioteca";
        Classes.Add("library-mobile");
        SearchBox.MinHeight = FindTextBox.MinHeight = 48;
        SearchBox.FontSize = FindTextBox.FontSize = 16;
        foreach (var button in new[] { ToggleExplorerButton, CloseExplorerButton, OutlineButton, DocumentMenuButton, ToggleFindButton, OpenExternalButton, FindNextButton, CloseFindButton, TransferButton, CollectionArtistButton }) button.MinHeight = 48;
        foreach (var button in new[] { CloseExplorerButton, ToggleFindButton, DocumentMenuButton, FindNextButton, CloseFindButton }) { button.Width = 48; button.Height = 48; }
        ReaderAppearanceButton.Width = ReaderAppearanceButton.Height = ReaderAppearanceButton.MinHeight = 48;
        ReaderFontSizeSlider.MinHeight = ReaderLineSpacingSlider.MinHeight = 48;
        ReaderScrollViewer.IsScrollInertiaEnabled = true;
        if (_readerDocumentRoots.Count > 0) PresentReaderDocument();
        ApplyExplorerVisibility();
    }

    public LibraryPanelControl() : this(deferCatalog: false) { }

    internal LibraryPanelControl(bool deferCatalog)
    {
        InitializeComponent();
        InitializeEditorialLibrary();
        InitializeReaderAppearance();

        SearchBox.TextChanged += (_, _) => FilterDocuments();
        DocumentListBox.SelectionChanged += OnDocumentSelectionChanged;
        DocumentTreeView.SelectionChanged += OnTreeSelectionChanged;

        SizeChanged += (_, _) =>
        {
            if (_mobileOpenAfterArrange && Bounds.Width > 0)
            {
                _mobileOpenAfterArrange = false;
                if (IsNarrow) _explorerVisible = false;
            }
            ApplyExplorerVisibility();
        };

        if (!deferCatalog) LoadCatalog();
    }

    public void EnsureLoaded()
    {
        if (_allDocuments.Count == 0)
        {
            LoadCatalog();
        }
    }

    public void LoadCatalog()
    {
        var prefs = UiPreferencesStore.Load();
        var libraryPath = UiPreferencesStore.ResolveLibraryPath(prefs);

        if (!string.IsNullOrWhiteSpace(libraryPath) && Directory.Exists(libraryPath))
        {
            _catalog.Load(libraryPath);
            _allDocuments = _catalog.Documents.ToList();
            DocumentListBox.ItemsSource = _allDocuments.Select(document => new LibraryDocumentEntry(document)).ToList();
            BuildTree();
            LibraryDocumentCountText.Text = $"{_allDocuments.Count} documenti";
            FilterDocuments();

            if (_allDocuments.Count > 0 && _currentDocument == null)
            {
                DisplayDocument(_allDocuments[0]);
            }
        }
    }

    private void BuildTree()
    {
        var expandedPaths = TreeItems(_treeRootItems).Where(item => item.IsFolder && item.IsExpanded).Select(item => item.RelativePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var hadTree = _treeRootItems.Count > 0;
        _treeRootItems.Clear();
        var folderMap = new Dictionary<string, LibraryTreeItem>(StringComparer.OrdinalIgnoreCase);

        var docs = _catalog.Documents
            .OrderBy(d => d.RelativePath, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var doc in docs)
        {
            var normalizedRel = doc.RelativePath.Replace('/', '\\');
            var parts = normalizedRel.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;

            LibraryTreeItem? parent = null;
            var currentPath = "";

            for (var i = 0; i < parts.Length - 1; i++)
            {
                var folderName = parts[i];
                currentPath = currentPath.Length == 0 ? folderName : currentPath + "\\" + folderName;

                if (!folderMap.TryGetValue(currentPath, out var folderItem))
                {
                    folderItem = new LibraryTreeItem
                    {
                        Name = folderName,
                        DisplayTitle = CleanFolderTitle(folderName),
                        RelativePath = currentPath,
                        IsFolder = true,
                        Document = null,
                        IsExpanded = hadTree ? expandedPaths.Contains(currentPath) : i == 0
                    };
                    folderItem.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(LibraryTreeItem.IsExpanded)) UpdateTreeCollapseButton(); };

                    folderMap[currentPath] = folderItem;

                    if (parent == null)
                        _treeRootItems.Add(folderItem);
                    else
                        parent.Children.Add(folderItem);
                }

                parent = folderItem;
            }

            var docItem = new LibraryTreeItem
            {
                Name = parts[^1],
                DisplayTitle = LibraryEditorialPresentation.NavigationTitle(doc),
                RelativePath = doc.RelativePath,
                IsFolder = false,
                Document = doc
            };

            if (parent != null)
                parent.Children.Add(docItem);
            else
                _treeRootItems.Add(docItem);
        }

        int CalculateCounts(LibraryTreeItem item)
        {
            if (!item.IsFolder) return 1;
            var count = 0;
            foreach (var child in item.Children)
            {
                count += CalculateCounts(child);
            }
            item.DocumentCount = count;
            return count;
        }

        foreach (var root in _treeRootItems)
        {
            CalculateCounts(root);
        }

        DocumentTreeView.ItemsSource = _treeRootItems;
        UpdateTreeCollapseButton();
        if (_currentDocument is not null) SynchronizeDocumentSelection(_currentDocument);
    }

    private static string CleanFolderTitle(string name)
    {
        var cleaned = Regex.Replace(name, @"^\d+_", "");
        cleaned = cleaned.Replace('_', ' ');
        return cleaned;
    }

    private void FilterDocuments()
    {
        var q = SearchBox.Text?.Trim() ?? string.Empty;
        if (q.Length == 0)
        {
            DocumentTreeView.IsVisible = true;
            DocumentListBox.IsVisible = false;
            ListHeaderLabel.Text = "Esplora la Biblioteca";
            CollapseAllButton.IsVisible = true;
            EmptyLibrarySearchText.IsVisible = false;
            return;
        }

        DocumentTreeView.IsVisible = false;
        DocumentListBox.IsVisible = true;
        var results = MarkdownLibraryParser.Search(_allDocuments, q);
        var docs = results.Select(r => r.Document).DistinctBy(d => d.Path).ToList();
        DocumentListBox.ItemsSource = docs.Select(document => new LibraryDocumentEntry(document)).ToList();
        ListHeaderLabel.Text = $"Risultati ricerca ({docs.Count})";
        CollapseAllButton.IsVisible = false;
        EmptyLibrarySearchText.IsVisible = docs.Count == 0;
        _explorerVisible = true;
        ApplyExplorerVisibility();
    }

    private void OnTreeItemTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: LibraryTreeItem item })
        {
            if (item.IsFolder)
            {
                // Toccando l'intera riga della cartella ne invertiamo comodamente l'espansione su touch
                item.IsExpanded = !item.IsExpanded;
            }
            else if (item.Document is not null)
            {
                DisplayDocument(item.Document);
                if (IsNarrow)
                {
                    _explorerVisible = false;
                    ApplyExplorerVisibility();
                }
            }
            e.Handled = true;
        }
    }

    private void OnListItemTapped(object? sender, TappedEventArgs e)
    {
        if (sender is Control { DataContext: LibraryDocumentEntry entry })
        {
            DisplayDocument(entry.Document);
            if (IsNarrow)
            {
                _explorerVisible = false;
                ApplyExplorerVisibility();
            }
            e.Handled = true;
        }
    }

    private void OnTreeSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_synchronizingDocumentSelection) return;
        // Su mobile (schermi stretti) la navigazione avviene esclusivamente al rilascio di un tap intenzionale
        // per impedire che il tocco iniziale per scorrere l'elenco chiuda l'alberatura o apra documenti per sbaglio.
        if (IsNarrow)
        {
            return;
        }

        if (DocumentTreeView.SelectedItem is LibraryTreeItem { IsFolder: false, Document: not null } item)
        {
            DisplayDocument(item.Document);
        }
    }

    private void OnDocumentSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_synchronizingDocumentSelection) return;
        if (IsNarrow)
        {
            return;
        }

        if (DocumentListBox.SelectedItem is LibraryDocumentEntry entry)
        {
            DisplayDocument(entry.Document);
        }
    }

    public void OpenDocumentByPath(string relativeOrFileName)
    {
        if (string.IsNullOrWhiteSpace(relativeOrFileName)) return;

        var normalizedTarget = relativeOrFileName.Replace('/', '\\').Trim();
        var doc = _allDocuments.FirstOrDefault(d =>
            d.Path.Equals(relativeOrFileName, StringComparison.OrdinalIgnoreCase) ||
            d.RelativePath.Equals(normalizedTarget, StringComparison.OrdinalIgnoreCase) ||
            d.RelativePath.EndsWith(normalizedTarget, StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(d.Path).Equals(Path.GetFileName(relativeOrFileName), StringComparison.OrdinalIgnoreCase));

        if (doc is not null)
        {
            DisplayDocument(doc);
            RevealMobileDocument();

            LibraryTreeItem? FindTreeItem(IEnumerable<LibraryTreeItem> items)
            {
                foreach (var item in items)
                {
                    if (!item.IsFolder && item.Document == doc) return item;
                    var found = FindTreeItem(item.Children);
                    if (found != null) return found;
                }
                return null;
            }

            var treeNode = FindTreeItem(_treeRootItems);
            if (treeNode != null)
            {
                DocumentTreeView.SelectedItem = treeNode;
            }
        }
    }

    public void OpenExternalDocument(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
        var dir = Path.GetDirectoryName(filePath) ?? "";
        var doc = MarkdownLibraryParser.ParseFile(dir, filePath);
        DisplayDocument(doc);
        RevealMobileDocument();
    }

    private void OnOpenExternalClicked(object? sender, RoutedEventArgs e)
    {
        DocumentActionsFlyout.Hide();
        ReaderAppearanceButton.Flyout?.Hide();
        if (_currentDocument is not null && !string.IsNullOrWhiteSpace(_currentDocument.Path) && File.Exists(_currentDocument.Path))
        {
            PlatformLauncher.OpenFile(_currentDocument.Path);
        }
    }

    internal void DisplayDocument(MarkdownDocument doc)
    {
        _currentDocument = doc;
        ClearFindDecoration();
        _inferredArtist = string.Empty;
        _outlineItems.Clear();
        _findMatchElements.Clear();
        _currentFindIndex = -1;

        ToggleFindButton.IsEnabled = DocumentMenuButton.IsEnabled = true;
        ReaderDocTitleText.Text = doc.Title;
        ToolTip.SetTip(ReaderDocTitleText, doc.Title);
        ReaderBreadcrumbText.Text = LibraryEditorialPresentation.Location(doc);
        ToolTip.SetTip(ReaderBreadcrumbText, ReaderBreadcrumbText.Text);
        OutlineFlyout.Hide();
        DocumentActionsFlyout.Hide();
        PlaceholderBorder.IsVisible = false;
        _forceFullCatalogRender = false;

        _inferredArtist = LibraryMarkdownLayout.DocumentArtist(doc);

        RenderMarkdown(doc.Markdown);

        TransferButton.IsVisible = !string.IsNullOrWhiteSpace(_inferredArtist);
        TransferButton.Content = "Cerca l’autore ↗";
        ToolTip.SetTip(TransferButton, $"Cerca opere di {_inferredArtist}");

        UpdateCollectionArtistButton();

        ReaderScrollViewer.ScrollToHome();
        SynchronizeDocumentSelection(doc);
        RefreshFindMatches(reset: true);
    }

    #region Rich Markdown Parsing & Rendering

    private Control CreateCatalogNoticeCard(int totalLines, string fullMarkdown)
    {
        var border = new Border
        {
            Background = AvaloniaThemeManager.Brush("SageBrush"),
            BorderBrush = AvaloniaThemeManager.Brush("VermilionBrush"),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(16, 14),
            Margin = new Thickness(0, 16, 0, 16),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        var stack = new StackPanel { Spacing = 8 };

        var titleBlock = new TextBlock
        {
            Text = "📚  Catalogo Monografico Completo",
            FontFamily = AvaloniaThemeManager.EditorialSerif,
            FontSize = 14,
            FontWeight = FontWeight.Bold,
            Foreground = AvaloniaThemeManager.Brush("VermilionBrush")
        };
        RegisterReaderText(titleBlock, ReaderTextRole.Heading, 3);
        stack.Children.Add(titleBlock);

        var infoBlock = new TextBlock
        {
            Text = $"Questo catalogo generale delle opere è particolarmente ricco ed esteso ({totalLines:N0} righe di schede d'archivio e immagini). " +
                   $"Per garantire la massima fluidità e reattività dell'applicazione, qui sono visualizzati il prospetto statistico e le prime 100 opere schedate.\n" +
                   $"Il documento monografico completo in formato Markdown è conservato nella cartella dell'artista sul tuo computer.",
            FontFamily = AvaloniaThemeManager.EditorialSerif,
            FontSize = 12,
            Foreground = AvaloniaThemeManager.Brush("InkBrush"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 18
        };
        RegisterReaderText(infoBlock);
        stack.Children.Add(infoBlock);

        var btnPanel = new StackPanel { Spacing = 10, Margin = new Thickness(0, 4, 0, 0) };

        var openSysBtn = new Button
        {
            Content = new TextBlock { Text = "Apri file completo nell’applicazione di sistema", TextWrapping = TextWrapping.Wrap },
            MinHeight = 44,
            Classes = { "vermilion" },
            FontSize = 13,
            Padding = new Thickness(12, 6)
        };
        openSysBtn.Click += (s, e) =>
        {
            if (_currentDocument is not null && !string.IsNullOrWhiteSpace(_currentDocument.Path) && File.Exists(_currentDocument.Path))
            {
                PlatformLauncher.OpenFile(_currentDocument.Path);
            }
        };
        btnPanel.Children.Add(openSysBtn);

        var loadAllBtn = new Button
        {
            Content = new TextBlock { Text = "Carica tutte le schede nell’app", TextWrapping = TextWrapping.Wrap },
            MinHeight = 44,
            Tag = "LibraryLoadAll",
            Classes = { "secondary" },
            FontSize = 13,
            Padding = new Thickness(10, 6)
        };
        loadAllBtn.Click += (s, e) =>
        {
            _forceFullCatalogRender = true;
            RenderMarkdown(fullMarkdown);
        };
        btnPanel.Children.Add(loadAllBtn);

        stack.Children.Add(btnPanel);
        border.Child = stack;
        RegisterReaderSurface(border, ReaderSurface.Panel);
        return border;
    }

    private Control? CreateImageBlock(string alt, string url)
    {
        try
        {
            var baseDir = _currentDocument is not null && !string.IsNullOrWhiteSpace(_currentDocument.Path)
                ? Path.GetDirectoryName(_currentDocument.Path) ?? ""
                : "";

            var localPath = url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? null
                : (Path.IsPathRooted(url) ? url : Path.Combine(baseDir, url.TrimStart('.', '/', '\\')));

            if (!string.IsNullOrWhiteSpace(localPath) && File.Exists(localPath))
            {
                var border = new Border
                {
                    Background = AvaloniaThemeManager.Brush("CardBrush"),
                    BorderBrush = AvaloniaThemeManager.Brush("BorderSubtleBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(4),
                    Margin = new Thickness(0, 4, 0, 10),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    MaxWidth = 640
                };

                var stack = new StackPanel { Spacing = 4 };

                using var stream = File.OpenRead(localPath);
                var bitmap = Bitmap.DecodeToWidth(stream, 720);
                var image = new Image
                {
                    Source = bitmap,
                    Stretch = Stretch.Uniform,
                    MaxHeight = 280,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                stack.Children.Add(image);

                if (!string.IsNullOrWhiteSpace(alt))
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = alt,
                        FontSize = 11,
                        FontStyle = FontStyle.Italic,
                        Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"),
                        Margin = new Thickness(4, 2, 4, 2),
                        TextTrimming = TextTrimming.CharacterEllipsis
                    });
                }

                border.Child = stack;
                return border;
            }
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"CreateImageBlock error: {ex.Message}");
        }
        return null;
    }

    private Control CreateHeadingControl(int level, string rawTitle, string plainTitle)
    {
        var tb = new SelectableTextBlock
        {
            FontFamily = AvaloniaThemeManager.EditorialSerif,
            FontWeight = FontWeight.Bold,
            TextWrapping = TextWrapping.Wrap,
            Tag = plainTitle
        };

        switch (level)
        {
            case 1:
                tb.FontSize = 26;
                tb.FontWeight = FontWeight.Normal;
                tb.Foreground = AvaloniaThemeManager.Brush("InkBrush");
                tb.Margin = new Thickness(0, 18, 0, 8);
                break;
            case 2:
                tb.FontSize = 16;
                tb.Foreground = AvaloniaThemeManager.Brush("InkBrush");
                tb.Margin = new Thickness(0, 14, 0, 6);
                break;
            case 3:
                tb.FontSize = 13.5;
                tb.Foreground = AvaloniaThemeManager.Brush("VermilionBrush"); // Vermilion
                tb.Margin = new Thickness(0, 10, 0, 4);
                break;
            default:
                tb.FontSize = 12;
                tb.Foreground = AvaloniaThemeManager.Brush("InkBrush");
                tb.FontStyle = FontStyle.Italic;
                tb.Margin = new Thickness(0, 8, 0, 3);
                break;
        }

        if (level == 1 && !string.IsNullOrWhiteSpace(_inferredArtist) && rawTitle.StartsWith(_inferredArtist, StringComparison.OrdinalIgnoreCase))
            rawTitle = _inferredArtist + rawTitle[_inferredArtist.Length..];
        RegisterReaderText(tb, ReaderTextRole.Heading, level);
        AppendInlines(tb, rawTitle);
        return tb;
    }

    private Control CreateBlockquote(string text)
    {
        var border = new Border
        {
            Background = AvaloniaThemeManager.Brush("SageBrush"),
            BorderBrush = AvaloniaThemeManager.Brush("VermilionBrush"),
            BorderThickness = new Thickness(4, 0, 0, 0),
            CornerRadius = new CornerRadius(0, 4, 4, 0),
            Padding = new Thickness(14, 10),
            Margin = new Thickness(0, 6, 0, 10)
        };

        var tb = new SelectableTextBlock
        {
            FontFamily = AvaloniaThemeManager.EditorialSerif,
            FontStyle = FontStyle.Italic,
            FontSize = 13,
            Foreground = AvaloniaThemeManager.Brush("InkBrush"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 20,
            Tag = text
        };

        // Virgolette in Vermilion nobile
        tb.Inlines?.Add(new Run { Text = "“ ", Foreground = AvaloniaThemeManager.Brush("VermilionBrush"), FontWeight = FontWeight.Bold });
        AppendInlines(tb, text);
        tb.Inlines?.Add(new Run { Text = " ”", Foreground = AvaloniaThemeManager.Brush("VermilionBrush"), FontWeight = FontWeight.Bold });

        border.Child = tb;
        return border;
    }

    private Control CreateListItem(string marker, string text)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            Margin = new Thickness(6, 2, 0, 2)
        };

        var markerBlock = new TextBlock
        {
            Text = marker + " ",
            FontWeight = FontWeight.Bold,
            Foreground = AvaloniaThemeManager.Brush("VermilionBrush"),
            VerticalAlignment = VerticalAlignment.Top
        };
        grid.Children.Add(markerBlock);

        var contentBlock = new SelectableTextBlock
        {
            FontFamily = AvaloniaThemeManager.EditorialSerif,
            FontSize = 13,
            LineHeight = 20,
            Foreground = AvaloniaThemeManager.Brush("InkBrush"),
            TextWrapping = TextWrapping.Wrap,
            Tag = text
        };
        AppendInlines(contentBlock, text);
        Grid.SetColumn(contentBlock, 1);
        grid.Children.Add(contentBlock);

        return grid;
    }

    private Control CreateCodeBlock(List<string> lines)
    {
        var border = new Border
        {
            Background = AvaloniaThemeManager.Brush("SageBrush"),
            BorderBrush = AvaloniaThemeManager.Brush("BorderSubtleBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10),
            Margin = new Thickness(0, 4, 0, 8)
        };

        var codeText = string.Join("\n", lines);
        var tb = new SelectableTextBlock
        {
            Text = codeText,
            FontFamily = new FontFamily("Consolas,Menlo,Courier New,monospace"),
            FontSize = 11.5,
            LineHeight = 18,
            Foreground = AvaloniaThemeManager.Brush("InkBrush"),
            TextWrapping = TextWrapping.NoWrap,
            Tag = codeText
        };

        RegisterReaderText(tb, ReaderTextRole.Code);
        RegisterReaderSurface(border, ReaderSurface.Code);
        border.Child = new ScrollViewer { Content = tb, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        return border;
    }

    private Control CreateParagraph(string text, bool listParagraph = false)
    {
        var tb = new SelectableTextBlock
        {
            FontFamily = AvaloniaThemeManager.EditorialSerif,
            FontSize = 13.5,
            LineHeight = 22,
            Foreground = AvaloniaThemeManager.Brush("InkBrush"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
            Tag = text
        };

        RegisterReaderText(tb, listParagraph ? ReaderTextRole.List : ReaderTextRole.Prose);
        AppendInlines(tb, text);
        return tb;
    }

    private void HandleLinkNavigation(string target, string label = "")
    {
        if (MarkdownLibraryParser.TryParseArturoLink(target, label, out var transfer))
        {
            TransferRequested?.Invoke(transfer.Artist, transfer.WorkTitle);
            return;
        }

        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            PlatformLauncher.OpenUrl(target);
            return;
        }

        if (target.StartsWith('#'))
        {
            var anchor = target.TrimStart('#').Replace('-', ' ').Trim();
            var match = _outlineItems.FirstOrDefault(o =>
                o.Title.Contains(anchor, StringComparison.OrdinalIgnoreCase) ||
                anchor.Contains(o.Title.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match.Element != null)
            {
                RevealReaderElement(match.Element);
                return;
            }
        }

        // Navigazione interna tra saggi Markdown della Biblioteca
        OpenDocumentByPath(target);
    }

    #endregion

    #region Reader Toolbar Actions

    private void OnToggleExplorerClicked(object? sender, RoutedEventArgs e)
    {
        OutlineFlyout.Hide();
        DocumentActionsFlyout.Hide();
        _explorerVisible = !_explorerVisible;
        ApplyExplorerVisibility();
        if (_explorerVisible) SearchBox.Focus(); else ToggleExplorerButton.Focus();
    }

    private void ApplyExplorerVisibility()
    {
        var isNarrow = IsNarrow;
        OutlineListBox.Width = Math.Clamp((Bounds.Width > 0 ? Bounds.Width : 320) - 48, 160, 300);
        DocumentActionsPanel.Width = Math.Clamp((Bounds.Width > 0 ? Bounds.Width : 320) - 48, 160, 260);
        ReaderAppearancePanel.Width = Math.Clamp((Bounds.Width > 0 ? Bounds.Width : 320) - 64, 160, 250);
        ExplorerToggleText.IsVisible = !(_mobile && Bounds.Width < 360);
        if (!_lastExplorerNarrow && ExplorerHost.IsVisible && ExplorerSplitter.IsVisible && MainContentGrid.ColumnDefinitions[0].ActualWidth >= 120)
            _savedExplorerWidth = MainContentGrid.ColumnDefinitions[0].ActualWidth;
        _lastExplorerNarrow = isNarrow;
        ReaderPane.IsVisible = !isNarrow || !_explorerVisible;
        ExplorerHost.IsVisible = _explorerVisible;
        ExplorerSplitter.IsVisible = _explorerVisible && !isNarrow;
        ExplorerToggleText.Text = _explorerVisible ? (isNarrow ? "Lettura" : "Indice") : "Indice";
        ExplorerToggleIcon.Data = (Geometry)Resources[_explorerVisible && isNarrow ? "LibraryBookIcon" : "LibraryPanelIcon"]!;
        ToolTip.SetTip(ToggleExplorerButton, _explorerVisible 
            ? "Vai alla lettura a tutto schermo" 
            : "Mostra l'elenco dei saggi e delle cartelle");

        if (_explorerVisible)
        {
            if (isNarrow)
            {
                MainContentGrid.ColumnDefinitions[0].MinWidth = 0;
                MainContentGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                MainContentGrid.ColumnDefinitions[1].Width = new GridLength(0, GridUnitType.Pixel);
                MainContentGrid.ColumnDefinitions[2].MinWidth = 0;
                MainContentGrid.ColumnDefinitions[2].Width = new GridLength(0, GridUnitType.Pixel);
            }
            else
            {
                MainContentGrid.ColumnDefinitions[0].MinWidth = 180;
                MainContentGrid.ColumnDefinitions[0].Width = new GridLength(Math.Min(_savedExplorerWidth, Math.Max(180, Bounds.Width - 264)), GridUnitType.Pixel);
                MainContentGrid.ColumnDefinitions[1].Width = new GridLength(4, GridUnitType.Pixel);
                MainContentGrid.ColumnDefinitions[2].MinWidth = 0;
                MainContentGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
            }
        }
        else
        {
            MainContentGrid.ColumnDefinitions[0].MinWidth = 0;
            MainContentGrid.ColumnDefinitions[0].Width = new GridLength(0, GridUnitType.Pixel);
            MainContentGrid.ColumnDefinitions[1].Width = new GridLength(0, GridUnitType.Pixel);
            MainContentGrid.ColumnDefinitions[2].MinWidth = 0;
            MainContentGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
        }
    }

    private void OnOutlineTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Control source && (source is ListBoxItem || source.GetVisualAncestors().OfType<ListBoxItem>().Any()))
        {
            NavigateToOutlineSelection();
            e.Handled = true;
        }
    }

    private void OnOutlineKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        NavigateToOutlineSelection();
        e.Handled = true;
    }

    private void NavigateToOutlineSelection()
    {
        if (OutlineListBox.SelectedIndex >= 0 && OutlineListBox.SelectedIndex < _outlineItems.Count)
        {
            var target = _outlineItems[OutlineListBox.SelectedIndex].Element;
            OutlineFlyout.Hide();
            OutlineListBox.SelectedIndex = -1;
            RevealReaderElement(target);
        }
    }

    private void OnFindKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            FindNextMatch();
            e.Handled = true;
        }
    }

    private void OnFindNextClicked(object? sender, RoutedEventArgs e) => FindNextMatch();

    private void FindNextMatch()
    {
        if (string.IsNullOrWhiteSpace(FindTextBox.Text)) return;
        LibraryFindBar.IsVisible = true;
        RefreshFindMatches(reset: false);
        if (_findMatchElements.Count == 0) return;
        _currentFindIndex = (_currentFindIndex + 1) % _findMatchElements.Count;
        ClearFindDecoration();
        _findMatchElements[_currentFindIndex].Classes.Add("library-find-current");
        RevealReaderElement(_findMatchElements[_currentFindIndex]);
        UpdateFindStatus();
    }

    private void OnTransferClicked(object? sender, RoutedEventArgs e)
    {
        DocumentActionsFlyout.Hide();
        if (!string.IsNullOrWhiteSpace(_inferredArtist))
        {
            TransferRequested?.Invoke(_inferredArtist, "");
        }
    }

    private void OnCollectionArtistClicked(object? sender, RoutedEventArgs e)
    {
        DocumentActionsFlyout.Hide();
        if (!string.IsNullOrWhiteSpace(_inferredArtist))
        {
            ViewInCollectionRequested?.Invoke(_inferredArtist);
        }
    }

    public void UpdateCollectionArtistButton()
    {
        if (CollectionArtistButton == null) return;
        if (string.IsNullOrWhiteSpace(_inferredArtist))
        {
            CollectionArtistButton.IsVisible = false;
            return;
        }

        try
        {
            var count = AtelierIndexDesktop.Collection.Persistence.CollectionDatabase.Instance.CountItems(searchText: _inferredArtist);
            if (count > 0)
            {
                CollectionArtistButton.Content = $"Nella Raccolta ({count})";
                CollectionArtistButton.IsVisible = true;
            }
            else
            {
                CollectionArtistButton.IsVisible = false;
            }
        }
        catch
        {
            CollectionArtistButton.IsVisible = false;
        }
    }

    #endregion
}
