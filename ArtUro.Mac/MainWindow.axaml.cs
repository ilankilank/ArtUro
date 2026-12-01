using AtelierIndexDesktop.Notebook.UI;
using AtelierIndexDesktop.Themes;
using System.Diagnostics;
using AtelierIndexDesktop.Controls;
using AtelierIndexDesktop.Dialogs;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AtelierIndexDesktop.Services;
using AtelierIndexDesktop.Collection.Services;
using AtelierIndexDesktop.Collection.UI;

namespace AtelierIndexDesktop;

public partial class MainWindow : Window
{
    private enum WorkspaceViewMode { SearchOnly, Split, ReadingOnly, MobileSwipe }

    private WorkspaceViewMode _currentMode = WorkspaceViewMode.Split;
    private readonly SidebarWorkspaceControl _sidebarControl = new();

    private MuseumSources _selectedMuseumSources = MuseumSourceCatalog.Available;
    private MuseumSources _searchedMuseumSources;
    private readonly SearchCoordinator.IndexPreparation _searchIndexPreparation = new();
    private List<Artwork> _rawArtworks = [];
    private List<Artwork> _filteredArtworks = [];
    private int _displayLimit = 24;
    private CancellationTokenSource? _searchCancellation;
    private bool _isBusy;
    private string _currentArtistQuery = string.Empty;
    private ArtistIdentity? _currentIdentity;
    private RepertoryProgressState? _lastRepertoryState;

    private readonly List<Artwork> _allDiscoveredArtworks = [];
    private readonly List<List<Artwork>> _onlinePagesHistory = [];
    private int _currentOnlinePageIndex = 0;

    // Token di continuazione per la ricerca online continua (esattamente come nell'app padre)
    private WikimediaSearchContinuation? _continuation;
    private int? _flickrCommonsPage;
    private int? _flickrPublicPage;
    private int? _museumPage;
    private int? _auctionPage;

    private bool HasOnlineContinuation =>
        _currentOnlinePageIndex + 1 < _onlinePagesHistory.Count ||
        _continuation is not null || _flickrCommonsPage.HasValue || _flickrPublicPage.HasValue || _museumPage.HasValue || _auctionPage.HasValue;

    public MainWindow()
    {
        InitializeComponent();
        PlatformLauncher.Configure(this);

        var settings = SettingsStore.Load();
        var downloadFolder = !string.IsNullOrWhiteSpace(settings.DownloadFolder)
            ? settings.DownloadFolder
            : SettingsStore.ResolveDefaultDownloadFolder();
        FolderTextBox.Text = downloadFolder;

        _sidebarControl.ArtistSelected += OnSidebarArtistSelected;
        _sidebarControl.TransferRequested += OnSidebarTransferRequested;
        _sidebarControl.TabChanged += _ => UpdateModeButtonStates();
        _sidebarControl.ViewInCollectionRequested += OnViewInCollectionRequested;
        CollectionWorkspaceHost.OpenMonographRequested += OnOpenMonographRequested;
        _sidebarControl.ViewInCollectionRequested += OnViewInCollectionRequested;
        CollectionWorkspaceHost.OpenMonographRequested += OnOpenMonographRequested;

        MinimumBox.SelectionChanged += (_, _) => ApplyFiltersAndRender();
        SortBox.SelectionChanged += (_, _) => ApplyFiltersAndRender();
        AccessBox.SelectionChanged += (_, _) => ApplyFiltersAndRender();

        if (settings.MuseumSources > 0)
        {
            _selectedMuseumSources = (MuseumSources)settings.MuseumSources & MuseumSourceCatalog.Available;
            if (!_selectedMuseumSources.HasFlag(MuseumSources.ArchiveOrg))
            {
                _selectedMuseumSources |= MuseumSources.ArchiveOrg;
            }
        }
        else
        {
            _selectedMuseumSources = MuseumSourceCatalog.Available;
        }

        UpdateMuseumButtonLabel();
        UpdateIdentityBadge();
        SetWorkspaceMode(WorkspaceViewMode.Split);

        // Timer per aggiornare il badge della coda download
        var queueTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        queueTimer.Tick += (_, _) => UpdateQueueButtonBadge();
        queueTimer.Start();

        // Caricamento e applicazione del tema visivo (Default: Luce d'Atelier / Amaranto)
        var savedTheme = UiPreferencesStore.Load().Theme;
        if (savedTheme.StartsWith("custom:", StringComparison.OrdinalIgnoreCase))
        {
            var customId = savedTheme.Substring("custom:".Length).Trim();
            var customTheme = CustomThemeStore.GetById(customId);
            if (customTheme is not null)
                ApplyCustomTheme(customTheme, persist: false);
            else
                SetApplicationTheme(AppThemeMode.Amaranto, persist: false);
        }
        else if (string.Equals(savedTheme, "Ottanio", StringComparison.OrdinalIgnoreCase))
        {
            SetApplicationTheme(AppThemeMode.Ottanio, persist: false);
        }
        else
        {
            SetApplicationTheme(AppThemeMode.Amaranto, persist: false);
        }

        RepertorySyncManager.Instance.ProgressChanged += OnRepertoryProgressChanged;
        LeftNotebookHost.OpenItemRequested += OnNotebookOpenItemRequested;
        LeftNotebookHost.OpenEssayRequested += OnNotebookOpenEssayRequested;
        RightNotebookHost.OpenItemRequested += OnNotebookOpenItemRequested;
        RightNotebookHost.OpenEssayRequested += OnNotebookOpenEssayRequested;
        RightNotebookHost.GetAdjacentArtwork = () => _currentMode == WorkspaceViewMode.Split
            ? CollectionWorkspaceHost.VisibleArtwork
            : null;
        CollectionWorkspaceHost.OpenNotebookRequested += OnDetailNotebookRequested;
        LeftNotebookHost.NoteSaved += OnNotebookNoteSaved;
        RightNotebookHost.NoteSaved += OnNotebookNoteSaved;
        CollectionWorkspaceHost.ApplyCustomThemeRequested += OnApplyCustomThemeRequested;

        // Benvenuto / Glow invito alla guida
        var prefs = UiPreferencesStore.Load();
        if (!prefs.HasOpenedGuide)
        {
            HeaderLogoGlow.IsVisible = true;
            if (!HeaderLogoGlow.Classes.Contains("pulsing"))
                HeaderLogoGlow.Classes.Add("pulsing");
        }
        else
        {
            HeaderLogoGlow.IsVisible = false;
            HeaderLogoGlow.Classes.Remove("pulsing");
        }
        AvaloniaThemeManager.ThemeChanged += OnGlobalThemeChanged;
        Closed += (_, _) => AvaloniaThemeManager.ThemeChanged -= OnGlobalThemeChanged;
    }

    private void OnThemeAmarantoClicked(object? sender, RoutedEventArgs e)
    {
        SetApplicationTheme(AppThemeMode.Amaranto, persist: true);
    }

    private void OnThemeOttanioClicked(object? sender, RoutedEventArgs e)
    {
        SetApplicationTheme(AppThemeMode.Ottanio, persist: true);
    }

    private void SetApplicationTheme(AppThemeMode mode, bool persist = true)
    {
        AvaloniaThemeManager.ApplyTheme(mode);

        // Aggiorna anelli indicatori sui pallini (BorderThickness fisso a 2 per evitare qualsiasi micro-spostamento dell'icona 🎨)
        if (ThemeAmarantoIndicator is not null)
        {
            ThemeAmarantoIndicator.BorderBrush = mode == AppThemeMode.Amaranto 
                ? new SolidColorBrush(Colors.White) 
                : new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));
            ThemeAmarantoIndicator.BorderThickness = new Thickness(2);
        }

        if (ThemeOttanioIndicator is not null)
        {
            ThemeOttanioIndicator.BorderBrush = mode == AppThemeMode.Ottanio 
                ? new SolidColorBrush(Colors.White) 
                : new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));
            ThemeOttanioIndicator.BorderThickness = new Thickness(2);
        }

        if (ThemeCustomIndicator is not null)
        {
            ThemeCustomIndicator.BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));
            ThemeCustomIndicator.BorderThickness = new Thickness(2);
        }

        // Aggiorna logo header nitido attraverso la pipeline multi-step di BrandLogoImage
        HeaderLogoImage?.RefreshLogo();

        // Aggiorna icona finestra e barra applicazioni
        if (Application.Current?.Resources["ApplicationIcon"] is WindowIcon icon)
        {
            this.Icon = icon;
        }

        // Aggiorna sfondo e testo principale finestra
        if (Application.Current?.Resources["PaperBrush"] is IBrush paperBrush)
            this.Background = paperBrush;
        if (Application.Current?.Resources["InkBrush"] is IBrush inkBrush)
            this.Foreground = inkBrush;

        if (persist)
        {
            try
            {
                var pref = UiPreferencesStore.Load();
                UiPreferencesStore.Save(pref with { Theme = mode == AppThemeMode.Amaranto ? "Amaranto" : "Ottanio" });
            }
            catch { }
        }
    }

    public void ApplyCustomTheme(CustomTheme theme, bool persist = true)
    {
        AvaloniaThemeManager.ApplyCustomTheme(theme);

        // Aggiorna anelli indicatori sui pallini (BorderThickness fisso a 2)
        if (ThemeAmarantoIndicator is not null)
        {
            ThemeAmarantoIndicator.BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));
            ThemeAmarantoIndicator.BorderThickness = new Thickness(2);
        }

        if (ThemeOttanioIndicator is not null)
        {
            ThemeOttanioIndicator.BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));
            ThemeOttanioIndicator.BorderThickness = new Thickness(2);
        }

        if (ThemeCustomIndicator is not null)
        {
            try
            {
                ThemeCustomIndicator.Background = new SolidColorBrush(Color.Parse(theme.AccentColor));
            }
            catch { }
            ThemeCustomIndicator.BorderBrush = new SolidColorBrush(Colors.White);
            ThemeCustomIndicator.BorderThickness = new Thickness(2);
        }

        // Aggiorna logo header nitido attraverso la pipeline multi-step di BrandLogoImage
        HeaderLogoImage?.RefreshLogo();

        // Aggiorna icona finestra e barra applicazioni
        if (Application.Current?.Resources["ApplicationIcon"] is WindowIcon icon)
        {
            this.Icon = icon;
        }

        // Aggiorna sfondo e testo principale finestra
        if (Application.Current?.Resources["PaperBrush"] is IBrush paperBrush)
            this.Background = paperBrush;
        if (Application.Current?.Resources["InkBrush"] is IBrush inkBrush)
            this.Foreground = inkBrush;

        if (persist)
        {
            try
            {
                var pref = UiPreferencesStore.Load();
                UiPreferencesStore.Save(pref with { Theme = $"custom:{theme.Id}" });
            }
            catch { }
        }
    }

    private void OnApplyCustomThemeRequested(CustomTheme theme)
    {
        ApplyCustomTheme(theme, persist: true);
    }

    private void OnThemeCustomClicked(object? sender, RoutedEventArgs e)
    {
        var flyout = new MenuFlyout();
        var themes = CustomThemeStore.GetAll();

        var titleItem = new MenuItem
        {
            Header = "🎨 Stili d'Autore Personalizzati",
            FontWeight = FontWeight.Bold,
            IsEnabled = false
        };
        flyout.Items.Add(titleItem);
        flyout.Items.Add(new Separator());

        if (themes.Count == 0)
        {
            var emptyItem = new MenuItem
            {
                Header = "Nessuno stile salvato finora",
                IsEnabled = false
            };
            var hintItem = new MenuItem
            {
                Header = "💡 Apri un'opera nella Raccolta e seleziona «Salva come stile»",
                IsEnabled = false
            };
            flyout.Items.Add(emptyItem);
            flyout.Items.Add(hintItem);
        }
        else
        {
            foreach (var t in themes)
            {
                var isActive = AvaloniaThemeManager.CurrentMode == AppThemeMode.Custom &&
                               AvaloniaThemeManager.CurrentCustomTheme?.Id == t.Id;

                var panel = new StackPanel
                {
                    Orientation = Avalonia.Layout.Orientation.Horizontal,
                    Spacing = 8,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                };

                if (t.ExtractedPalette != null && t.ExtractedPalette.Count > 0)
                {
                    var paletteBar = new StackPanel
                    {
                        Orientation = Avalonia.Layout.Orientation.Horizontal,
                        Spacing = 2.5,
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                    };
                    foreach (var hex in t.ExtractedPalette)
                    {
                        if (Color.TryParse(hex, out var c))
                        {
                            bool isAccent = string.Equals(hex, t.AccentColor, StringComparison.OrdinalIgnoreCase);
                            paletteBar.Children.Add(new Border
                            {
                                Width = isAccent ? 12 : 9,
                                Height = isAccent ? 12 : 9,
                                CornerRadius = new CornerRadius(isAccent ? 6 : 4.5),
                                Background = new SolidColorBrush(c),
                                BorderBrush = isAccent ? Brushes.White : null,
                                BorderThickness = new Thickness(isAccent ? 1 : 0),
                                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                            });
                        }
                    }
                    panel.Children.Add(paletteBar);
                }
                else
                {
                    var swatch = new Border
                    {
                        Width = 14,
                        Height = 14,
                        CornerRadius = new CornerRadius(7),
                        Background = new SolidColorBrush(Color.Parse(t.AccentColor)),
                        BorderBrush = new SolidColorBrush(Color.Parse(t.PaperColor)),
                        BorderThickness = new Thickness(1.5),
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                    };
                    panel.Children.Add(swatch);
                }

                var titleText = new TextBlock
                {
                    Text = isActive ? $"✓  {t.Name}" : t.Name,
                    FontWeight = isActive ? FontWeight.Bold : FontWeight.Normal,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                };
                panel.Children.Add(titleText);

                if (!string.IsNullOrWhiteSpace(t.SourceArtworkTitle))
                {
                    var sourceText = new TextBlock
                    {
                        Text = $"— {t.SourceArtworkTitle}",
                        Opacity = 0.6,
                        FontSize = 11,
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
                    };
                    panel.Children.Add(sourceText);
                }

                var item = new MenuItem
                {
                    Header = panel,
                    Cursor = new Cursor(StandardCursorType.Hand)
                };
                var targetTheme = t;
                item.Click += (_, _) => ApplyCustomTheme(targetTheme, persist: true);
                flyout.Items.Add(item);
            }

            flyout.Items.Add(new Separator());

            var deleteMenu = new MenuItem
            {
                Header = "🗑️ Elimina uno stile salvato..."
            };
            foreach (var t in themes)
            {
                var targetTheme = t;
                var delItem = new MenuItem
                {
                    Header = $"Elimina «{targetTheme.Name}»"
                };
                delItem.Click += (_, _) =>
                {
                    CustomThemeStore.Delete(targetTheme.Id);
                    if (AvaloniaThemeManager.CurrentMode == AppThemeMode.Custom &&
                        AvaloniaThemeManager.CurrentCustomTheme?.Id == targetTheme.Id)
                    {
                        SetApplicationTheme(AppThemeMode.Amaranto, persist: true);
                    }
                };
                deleteMenu.Items.Add(delItem);
            }
            flyout.Items.Add(deleteMenu);
        }

        flyout.Items.Add(new Separator());
        var defaultAmaranto = new MenuItem { Header = "Ripristina: Avorio e borgogna" };
        defaultAmaranto.Click += (_, _) => SetApplicationTheme(AppThemeMode.Amaranto, persist: true);
        var defaultOttanio = new MenuItem { Header = "Ripristina: Pietra e petrolio" };
        defaultOttanio.Click += (_, _) => SetApplicationTheme(AppThemeMode.Ottanio, persist: true);
        flyout.Items.Add(defaultAmaranto);
        flyout.Items.Add(defaultOttanio);

        flyout.ShowAt(ThemeCustomButton);
    }

    private void OnGlobalThemeChanged(AppThemeMode mode)
    {
        if (Application.Current?.Resources["ApplicationIcon"] is WindowIcon icon)
        {
            this.Icon = icon;
        }

        if (HeaderLogoGlow?.Background is RadialGradientBrush rgb && rgb.GradientStops.Count >= 2)
        {
            Color glowColor;
            if (mode == AppThemeMode.Custom && AvaloniaThemeManager.CurrentCustomTheme is not null)
            {
                glowColor = Color.Parse(AvaloniaThemeManager.CurrentCustomTheme.GuideGlowColor);
            }
            else
            {
                glowColor = Color.Parse(mode == AppThemeMode.Amaranto ? "#FFE0B5" : "#BCEEF0");
            }
            rgb.GradientStops[0].Color = glowColor;
            rgb.GradientStops[1].Color = glowColor;
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);

        // Garantisce che la finestra non copra la barra delle applicazioni di Windows
        if (Screens.ScreenFromVisual(this) is { } screen)
        {
            var workArea = screen.WorkingArea;
            var scale = screen.Scaling;
            var maxAllowedH = (workArea.Height / scale) - 36;
            var maxAllowedW = (workArea.Width / scale) - 36;

            if (Height > maxAllowedH) Height = Math.Max(480, maxAllowedH);
            if (Width > maxAllowedW) Width = Math.Max(760, maxAllowedW);

            Position = new PixelPoint(
                (int)(workArea.X + (workArea.Width - Width * scale) / 2),
                (int)(workArea.Y + (workArea.Height - Height * scale) / 2));
        }
    }

    private void UpdateQueueButtonBadge()
    {
        var count = DownloadQueueManager.Snapshot().Count(item =>
            item.Status == DownloadQueueStatus.Pending ||
            item.Status == DownloadQueueStatus.Downloading);

        if (QueueCountText is not null)
        {
            QueueCountText.Text = count.ToString();
        }
    }

    
    private void UpdateSourcesButtonLabel()
    {
        var activeCount = 0;
        if (WikimediaCheck?.IsChecked == true) activeCount++;
        if (MuseumsCheck?.IsChecked == true && _selectedMuseumSources != MuseumSources.None) activeCount++;
        if (FlickrCommonsCheck?.IsChecked == true) activeCount++;
        if (AuctionClient.IsEnabled && AuctionsCheck?.IsChecked == true) activeCount++;
        if (FlickrPublicCheck?.IsChecked == true) activeCount++;

        if (SourcesButtonLabel is not null)
        {
            SourcesButtonLabel.Text = $"Fonti ({activeCount})";
        }
    }

    private void OnSourceCheckChanged(object? sender, RoutedEventArgs e)
    {
        UpdateSourcesButtonLabel();
    }

    private void OnSelectAllSourcesClicked(object? sender, RoutedEventArgs e)
    {
        WikimediaCheck.IsChecked = true;
        MuseumsCheck.IsChecked = true;
        _selectedMuseumSources = MuseumSourceCatalog.Available;
        FlickrCommonsCheck.IsChecked = true;
        AuctionsCheck.IsChecked = AuctionClient.IsEnabled;
        FlickrPublicCheck.IsChecked = true;
        UpdateMuseumButtonLabel();
    }

    private void OnResetDefaultSourcesClicked(object? sender, RoutedEventArgs e)
    {
        WikimediaCheck.IsChecked = true;
        MuseumsCheck.IsChecked = true;
        _selectedMuseumSources = MuseumSourceCatalog.Available;
        FlickrCommonsCheck.IsChecked = true;
        AuctionsCheck.IsChecked = AuctionClient.IsEnabled;
        FlickrPublicCheck.IsChecked = false;
        UpdateMuseumButtonLabel();
    }

    private void OnBrandClicked(object? sender, PointerPressedEventArgs e)
    {
        e.Handled = true;
        OnAboutClicked(sender, new RoutedEventArgs());
    }

    private void UpdateMuseumButtonLabel()
    {
        var count = MuseumSourceCatalog.Count(_selectedMuseumSources);
        MuseumSourcesButton.Content = $"Personalizza singoli musei ({count}) →";
        UpdateSourcesButtonLabel();
    }

    private void OnSearchViewClicked(object? sender, RoutedEventArgs e) => SetWorkspaceMode(WorkspaceViewMode.SearchOnly);
    private void OnSplitViewClicked(object? sender, RoutedEventArgs e) => SetWorkspaceMode(WorkspaceViewMode.Split);
    private void OnReadingViewClicked(object? sender, RoutedEventArgs e) => SetWorkspaceMode(WorkspaceViewMode.ReadingOnly);
    private void OnMobilePreviewClicked(object? sender, RoutedEventArgs e) => SetWorkspaceMode(WorkspaceViewMode.MobileSwipe);

    private bool _mobileWorkspaceReady;
    private void InitializeMobileWorkspace()
    {
        if (_mobileWorkspaceReady) return;
        _mobileWorkspaceReady = true;
        var searchControl = new MobileSearchControl();
        var pathsControl = new MobilePathsControl();
        var libraryControl = new LibraryPanelControl(deferCatalog: true);
        MobileWorkspaceContainer.SetCollectionContent(new MobileCollectionControl());
        MobileWorkspaceContainer.SetSearchContent(searchControl);
        MobileWorkspaceContainer.SetPathsContent(pathsControl);
        MobileWorkspaceContainer.SetLibraryContent(libraryControl);
        MobileWorkspaceContainer.RestorePair();
    }

    public enum LeftPaneView { Search, Collection, Notebook }
    private LeftPaneView _currentLeftPane = LeftPaneView.Search;
    private LeftPaneView _previousLeftPane = LeftPaneView.Search;

    public enum RightPaneView { Sidebar, Notebook }
    private RightPaneView _currentRightPane = RightPaneView.Sidebar;

    private GridLength _savedSearchColumnWidth = new(7.0, GridUnitType.Star);
    private GridLength _savedSidebarColumnWidth = new(3.0, GridUnitType.Star);

    private void SaveSplitProportions()
    {
        if (_currentMode == WorkspaceViewMode.Split && WorkspaceGrid.ColumnDefinitions.Count >= 3)
        {
            var c0 = WorkspaceGrid.ColumnDefinitions[0].Width;
            var c2 = WorkspaceGrid.ColumnDefinitions[2].Width;
            if (c0.Value > 0 && c2.Value > 0)
            {
                _savedSearchColumnWidth = c0;
                _savedSidebarColumnWidth = c2;
            }
        }
    }

    #region Workspace Mode Switching

    // --- Sezione 1: Contenuto Pannello Sinistro (Ricerca vs Raccolta) ---
    private void OnLeftSearchClicked(object? sender, RoutedEventArgs e)
    {
        _currentLeftPane = LeftPaneView.Search;
        _previousLeftPane = LeftPaneView.Search;
        if (_currentMode == WorkspaceViewMode.ReadingOnly)
        {
            _currentMode = WorkspaceViewMode.Split;
        }
        ApplyWorkspaceLayout();
    }

    private void OnLeftCollectionClicked(object? sender, RoutedEventArgs e)
    {
        _currentLeftPane = LeftPaneView.Collection;
        _previousLeftPane = LeftPaneView.Collection;
        if (_currentMode == WorkspaceViewMode.ReadingOnly)
        {
            _currentMode = WorkspaceViewMode.Split;
        }
        ApplyWorkspaceLayout();
        CollectionWorkspaceHost.Refresh();
    }

    private void OnLeftNotebookClicked(object? sender, RoutedEventArgs e)
    {
        if (_currentLeftPane == LeftPaneView.Notebook)
        {
            _currentLeftPane = _previousLeftPane == LeftPaneView.Notebook ? LeftPaneView.Search : _previousLeftPane;
        }
        else
        {
            // Esclusività reciproca: se il blocco note è aperto a destra, chiudilo a destra
            if (_currentRightPane == RightPaneView.Notebook)
            {
                _currentRightPane = RightPaneView.Sidebar;
            }

            _previousLeftPane = _currentLeftPane;
            _currentLeftPane = LeftPaneView.Notebook;
            if (_currentMode == WorkspaceViewMode.ReadingOnly)
            {
                _currentMode = WorkspaceViewMode.Split;
            }
            LeftNotebookHost.Refresh();
        }
        ApplyWorkspaceLayout();
    }

    private void OnRightNotebookClicked(object? sender, RoutedEventArgs e)
    {
        if (_currentRightPane == RightPaneView.Notebook)
        {
            _currentRightPane = RightPaneView.Sidebar;
        }
        else
        {
            // Esclusività reciproca: se il blocco note è aperto a sinistra, chiudilo a sinistra
            if (_currentLeftPane == LeftPaneView.Notebook)
            {
                _currentLeftPane = _previousLeftPane == LeftPaneView.Notebook ? LeftPaneView.Search : _previousLeftPane;
            }

            _currentRightPane = RightPaneView.Notebook;
            if (_currentMode == WorkspaceViewMode.SearchOnly)
            {
                _currentMode = WorkspaceViewMode.Split;
            }
            RightNotebookHost.Refresh();
        }
        ApplyWorkspaceLayout();
    }

    private void OnNotebookOpenItemRequested(string itemId)
    {
        if (_currentMode == WorkspaceViewMode.ReadingOnly)
        {
            SetWorkspaceMode(WorkspaceViewMode.Split);
        }
        _currentLeftPane = LeftPaneView.Collection;
        _previousLeftPane = LeftPaneView.Collection;
        ApplyWorkspaceLayout();
        CollectionWorkspaceHost.OpenItemById(itemId);
    }

    private void OnDetailNotebookRequested(string itemId, string notes)
    {
        var item = Collection.Persistence.CollectionDatabase.Instance.GetItem(itemId);
        if (item is null) return;
        _currentLeftPane = LeftPaneView.Collection;
        _previousLeftPane = LeftPaneView.Collection;
        _currentRightPane = RightPaneView.Notebook;
        if (_currentMode is WorkspaceViewMode.SearchOnly or WorkspaceViewMode.ReadingOnly) _currentMode = WorkspaceViewMode.Split;
        ApplyWorkspaceLayout();
        RightNotebookHost.OpenItemNote(item, notes);
    }

    private void OnNotebookNoteSaved(Notebook.Models.NotebookNote note)
    {
        if (note.IsFromItemDetail && note.LinkedId is { } id) CollectionWorkspaceHost.SynchronizeNotebookNote(id, note.Content);
    }

    private void OnNotebookOpenEssayRequested(string relPath)
    {
        if (_currentMode == WorkspaceViewMode.SearchOnly)
        {
            SetWorkspaceMode(WorkspaceViewMode.Split);
        }
        _currentRightPane = RightPaneView.Sidebar;
        _sidebarControl.OpenDocumentByPath(relPath);
        ApplyWorkspaceLayout();
        UpdateModeButtonStates();
    }

    internal Task OpenCompletedDownloadAsync(DownloadQueueItem download)
    {
        _currentLeftPane = LeftPaneView.Collection;
        if (_currentMode is WorkspaceViewMode.ReadingOnly or WorkspaceViewMode.MobileSwipe)
            _currentMode = WorkspaceViewMode.Split;
        ApplyWorkspaceLayout();
        return CollectionWorkspaceHost.OpenImageAsync(Collection.Models.CollectionItem.FromDownload(download));
    }

    // --- Sezione 2: Layout delle Viste (Sinistra intera | Divisa | Destra intera) ---
    private void OnViewLeftOnlyClicked(object? sender, RoutedEventArgs e)
    {
        SetWorkspaceMode(WorkspaceViewMode.SearchOnly);
    }

    private void OnViewSplitClicked(object? sender, RoutedEventArgs e)
    {
        SetWorkspaceMode(WorkspaceViewMode.Split);
    }

    private void OnViewRightOnlyClicked(object? sender, RoutedEventArgs e)
    {
        SetWorkspaceMode(WorkspaceViewMode.ReadingOnly);
    }

    // --- Sezione 3: Contenuto Pannello Destro (Percorsi vs Biblioteca) ---
    private void OnRightPathsClicked(object? sender, RoutedEventArgs e)
    {
        _currentRightPane = RightPaneView.Sidebar;
        _sidebarControl.SelectTab(SidebarWorkspaceControl.SidebarTab.Paths);
        SetWorkspaceMode(_currentMode == WorkspaceViewMode.SearchOnly ? WorkspaceViewMode.Split : _currentMode);
    }

    private void OnRightLibraryClicked(object? sender, RoutedEventArgs e)
    {
        _currentRightPane = RightPaneView.Sidebar;
        _sidebarControl.SelectTab(SidebarWorkspaceControl.SidebarTab.Library);
        SetWorkspaceMode(_currentMode == WorkspaceViewMode.SearchOnly ? WorkspaceViewMode.Split : _currentMode);
    }

    private void SetWorkspaceMode(WorkspaceViewMode mode)
    {
        if (_currentMode == WorkspaceViewMode.Split)
        {
            SaveSplitProportions();
        }

        _currentMode = mode;
        ApplyWorkspaceLayout();
    }

    private void ApplyWorkspaceLayout()
    {
        var isMobile = _currentMode == WorkspaceViewMode.MobileSwipe;
        if (isMobile) InitializeMobileWorkspace();
        MobileWorkspaceContainer.IsVisible = isMobile;
        MobileWorkspaceContainer.SetAppActive(isMobile);
        BottomStatusBar.IsVisible = !isMobile;

        if (isMobile)
        {
            SearchResultsView.IsVisible = false;
            CollectionWorkspaceHost.IsVisible = false;
            SplitDivider.IsVisible = false;
            SidebarHost.IsVisible = false;
            UpdateModeButtonStates();
            return;
        }

        // Visibilità pannello sinistro: ricerca vs raccolta
        bool showLeftPane = _currentMode != WorkspaceViewMode.ReadingOnly;
        SearchResultsView.IsVisible = showLeftPane && _currentLeftPane == LeftPaneView.Search;
        CollectionWorkspaceHost.IsVisible = showLeftPane && _currentLeftPane == LeftPaneView.Collection;
        LeftNotebookHost.IsVisible = showLeftPane && _currentLeftPane == LeftPaneView.Notebook;

        switch (_currentMode)
        {
            case WorkspaceViewMode.SearchOnly:
                WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
                WorkspaceGrid.ColumnDefinitions[0].MinWidth = 0;
                WorkspaceGrid.ColumnDefinitions[1].Width = new GridLength(0, GridUnitType.Pixel);
                WorkspaceGrid.ColumnDefinitions[2].Width = new GridLength(0, GridUnitType.Pixel);
                WorkspaceGrid.ColumnDefinitions[2].MinWidth = 0;

                SplitDivider.IsVisible = false;
                SidebarHost.IsVisible = false;
                RightNotebookHost.IsVisible = false;
                SidebarHost.Content = null;
                break;

            case WorkspaceViewMode.Split:
                WorkspaceGrid.ColumnDefinitions[0].Width = _savedSearchColumnWidth;
                WorkspaceGrid.ColumnDefinitions[0].MinWidth = 260;
                WorkspaceGrid.ColumnDefinitions[1].Width = new GridLength(6, GridUnitType.Pixel);
                WorkspaceGrid.ColumnDefinitions[2].Width = _savedSidebarColumnWidth;
                WorkspaceGrid.ColumnDefinitions[2].MinWidth = 260;

                SplitDivider.IsVisible = true;
                SidebarHost.IsVisible = _currentRightPane == RightPaneView.Sidebar;
                RightNotebookHost.IsVisible = _currentRightPane == RightPaneView.Notebook;
                SidebarHost.Width = double.NaN;
                SidebarHost.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
                SidebarHost.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
                Grid.SetColumn(SidebarHost, 2);
                Grid.SetColumnSpan(SidebarHost, 1);
                SidebarHost.Content = _sidebarControl;
                break;

            case WorkspaceViewMode.ReadingOnly:
                WorkspaceGrid.ColumnDefinitions[0].Width = new GridLength(0, GridUnitType.Pixel);
                WorkspaceGrid.ColumnDefinitions[0].MinWidth = 0;
                WorkspaceGrid.ColumnDefinitions[1].Width = new GridLength(0, GridUnitType.Pixel);
                WorkspaceGrid.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
                WorkspaceGrid.ColumnDefinitions[2].MinWidth = 0;

                SplitDivider.IsVisible = false;
                SidebarHost.IsVisible = _currentRightPane == RightPaneView.Sidebar;
                RightNotebookHost.IsVisible = _currentRightPane == RightPaneView.Notebook;
                SidebarHost.Width = double.NaN;
                SidebarHost.HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
                SidebarHost.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
                Grid.SetColumn(SidebarHost, 2);
                Grid.SetColumnSpan(SidebarHost, 1);
                SidebarHost.Content = _sidebarControl;
                break;
        }

        UpdateModeButtonStates();
    }

    private void UpdateModeButtonStates()
    {
        // 1. Sezione Sinistra (Ricerca vs Raccolta vs Blocco Note)
        bool leftVisible = _currentMode != WorkspaceViewMode.ReadingOnly;
        LeftSearchButton.Classes.Set("header-mode-active", leftVisible && _currentLeftPane == LeftPaneView.Search);
        LeftSearchButton.Classes.Set("header-mode-inactive", !(leftVisible && _currentLeftPane == LeftPaneView.Search));

        LeftCollectionButton.Classes.Set("header-mode-active", leftVisible && _currentLeftPane == LeftPaneView.Collection);
        LeftCollectionButton.Classes.Set("header-mode-inactive", !(leftVisible && _currentLeftPane == LeftPaneView.Collection));

        LeftNotebookButton.Classes.Set("header-mode-active", leftVisible && _currentLeftPane == LeftPaneView.Notebook);
        LeftNotebookButton.Classes.Set("header-mode-inactive", !(leftVisible && _currentLeftPane == LeftPaneView.Notebook));

        // 2. Sezione Centro (Layout 3 Viste)
        ViewLeftOnlyButton.Classes.Set("header-mode-active", _currentMode == WorkspaceViewMode.SearchOnly);
        ViewLeftOnlyButton.Classes.Set("header-mode-inactive", _currentMode != WorkspaceViewMode.SearchOnly);

        ViewSplitButton.Classes.Set("header-mode-active", _currentMode == WorkspaceViewMode.Split);
        ViewSplitButton.Classes.Set("header-mode-inactive", _currentMode != WorkspaceViewMode.Split);

        ViewRightOnlyButton.Classes.Set("header-mode-active", _currentMode == WorkspaceViewMode.ReadingOnly);
        ViewRightOnlyButton.Classes.Set("header-mode-inactive", _currentMode != WorkspaceViewMode.ReadingOnly);

        // 3. Sezione Destra (Percorsi vs Biblioteca vs Blocco Note)
        bool rightVisible = _currentMode != WorkspaceViewMode.SearchOnly;
        var rightTab = _sidebarControl.CurrentTab;
        RightPathsButton.Classes.Set("header-mode-active", rightVisible && _currentRightPane == RightPaneView.Sidebar && rightTab == SidebarWorkspaceControl.SidebarTab.Paths);
        RightPathsButton.Classes.Set("header-mode-inactive", !(rightVisible && _currentRightPane == RightPaneView.Sidebar && rightTab == SidebarWorkspaceControl.SidebarTab.Paths));

        RightLibraryButton.Classes.Set("header-mode-active", rightVisible && _currentRightPane == RightPaneView.Sidebar && rightTab == SidebarWorkspaceControl.SidebarTab.Library);
        RightLibraryButton.Classes.Set("header-mode-inactive", !(rightVisible && _currentRightPane == RightPaneView.Sidebar && rightTab == SidebarWorkspaceControl.SidebarTab.Library));

        RightNotebookButton.Classes.Set("header-mode-active", rightVisible && _currentRightPane == RightPaneView.Notebook);
        RightNotebookButton.Classes.Set("header-mode-inactive", !(rightVisible && _currentRightPane == RightPaneView.Notebook));
    }

    private void OnSidebarArtistSelected(string artist)
    {
        ArtistTextBox.Text = MarkdownLibraryParser.ToTitleCase(artist);
        WorkTextBox.Text = string.Empty;

        if (_currentMode == WorkspaceViewMode.ReadingOnly)
        {
            SetWorkspaceMode(WorkspaceViewMode.Split);
        }
        if (_currentLeftPane != LeftPaneView.Search)
        {
            _currentLeftPane = LeftPaneView.Search;
            ApplyWorkspaceLayout();
        }

        StartSearch(false);
    }

    private void OnSidebarTransferRequested(string artist, string work)
    {
        ArtistTextBox.Text = MarkdownLibraryParser.ToTitleCase(artist);
        WorkTextBox.Text = work;

        if (_currentMode == WorkspaceViewMode.ReadingOnly)
        {
            SetWorkspaceMode(WorkspaceViewMode.Split);
        }
        if (_currentLeftPane != LeftPaneView.Search)
        {
            _currentLeftPane = LeftPaneView.Search;
            ApplyWorkspaceLayout();
        }

        StartSearch(false);
    }

    private void OnViewInCollectionRequested(string artist)
    {
        if (_currentMode == WorkspaceViewMode.ReadingOnly)
        {
            SetWorkspaceMode(WorkspaceViewMode.Split);
        }
        if (_currentLeftPane != LeftPaneView.Collection)
        {
            _currentLeftPane = LeftPaneView.Collection;
            ApplyWorkspaceLayout();
        }

        CollectionWorkspaceHost.SearchArtistInCollection(artist);
        UpdateModeButtonStates();
    }

    private void OnOpenMonographRequested(string relPath)
    {
        if (_currentMode == WorkspaceViewMode.SearchOnly)
        {
            SetWorkspaceMode(WorkspaceViewMode.Split);
        }
        _sidebarControl.OpenDocumentByPath(relPath);
        ApplyWorkspaceLayout();
        UpdateModeButtonStates();
    }

    #endregion

    #region Search Execution

    private void OnSearchClicked(object? sender, RoutedEventArgs e) => StartSearch(false);
    private void OnInventoryClicked(object? sender, RoutedEventArgs e)
    {
        if (RepertorySyncManager.Instance.IsRunning)
        {
            RepertorySyncBanner.IsVisible = true;
            return;
        }
        StartSearch(true);
    }

    private void OnSearchTextBoxKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Return)
        {
            e.Handled = true;
            StartSearch(false);
        }
    }

    private async Task<(ArtistIdentity Identity, bool Cancelled)> ResolveOrChooseArtistIdentityAsync(string artist, List<ArtistIdentity> identities)
    {
        var exact = identities.Where(c => HybridCommonsClient.IsExactIdentityMatch(artist, c)).ToList();
        if (exact.Count == 1) return (exact[0], false);
        if (exact.Count > 1)
        {
            var exactArtists = exact.Where(c => HybridCommonsClient.IsArtDescription(c.Description)).ToList();
            if (exactArtists.Count == 1) return (exactArtists[0], false);
            var dlg = new ArtistChoiceDialog(artist, exactArtists.Count > 0 ? exactArtists : exact);
            var chosen = await dlg.ShowDialog<ArtistIdentity?>(this);
            return chosen is null ? (null!, true) : (chosen, false);
        }
        if (identities.Count == 1) return (identities[0], false);
        if (identities.Count > 1)
        {
            var artistMatches = identities.Where(c => HybridCommonsClient.IsArtDescription(c.Description)).ToList();
            if (artistMatches.Count == 1) return (artistMatches[0], false);
            var dlg = new ArtistChoiceDialog(artist, artistMatches.Count > 0 ? artistMatches : identities);
            var chosen = await dlg.ShowDialog<ArtistIdentity?>(this);
            return chosen is null ? (null!, true) : (chosen, false);
        }
        return (new ArtistIdentity(string.Empty, MarkdownLibraryParser.ToTitleCase(artist), "identità Wikidata non trovata", []), false);
    }

    private async void StartSearch(bool completeInventory)
    {
        var artist = ArtistTextBox.Text?.Trim() ?? string.Empty;
        var work = WorkTextBox.Text?.Trim() ?? string.Empty;

        if (artist.Contains(','))
        {
            artist = HybridCommonsClient.InvertCommaName(artist);
        }
        artist = HybridCommonsClient.ToTitleCase(artist);
        ArtistTextBox.Text = artist;

        if (artist.Length < 2 && work.Length < 2)
        {
            SetStatus("Inserisci almeno 2 caratteri per l'autore o per l'opera.");
            return;
        }

        if (_isBusy)
        {
            _searchCancellation?.Cancel();
            SetBusy(false, "Ricerca precedente interrotta.");
            return;
        }

        var operation = new CancellationTokenSource();
        _searchCancellation = operation;
        var token = operation.Token;
        using var preview = CancellationTokenSource.CreateLinkedTokenSource(token);
        var typedArtist = artist;
        var typedWork = work;
        var extended = ExtendedCheck.IsChecked == true;
        var museums = MuseumsCheck.IsChecked == true ? _selectedMuseumSources : MuseumSources.None;
        var missingIndexes = completeInventory ? MuseumSources.None : MuseumClient.MissingLocalIndexes(museums);
        _searchedMuseumSources = museums & ~missingIndexes;
        _searchIndexPreparation.UpdateButton(PrepareSearchIndexesButton, museums);

        var initialQueryDisplay = !string.IsNullOrWhiteSpace(artist)
            ? (!string.IsNullOrWhiteSpace(work) ? $"«{artist} - {work}»" : $"«{artist}»")
            : $"«{work}»";
        SetBusy(true, completeInventory
            ? $"Download completo di {initialQueryDisplay} in corso in background…"
            : $"Ricerca in corso per {initialQueryDisplay}…");
        DiagnosticsStore.BeginSearch(initialQueryDisplay, completeInventory);

        if (!completeInventory)
        {
            _rawArtworks.Clear();
            _filteredArtworks.Clear();
            _displayLimit = 24;
            _currentArtistQuery = artist;
            ResultsScrollViewer.Offset = default;
            CardsWrapPanel.Children.Clear();
            EmptyStateBorder.IsVisible = false;
            LoadMoreButton.IsVisible = LoadOnlineButton.IsVisible = PrevOnlineButton.IsVisible = false;
            RefreshSearchOrderButton.IsVisible = false;
        }

        if (completeInventory && !string.IsNullOrWhiteSpace(artist))
        {
            var baseFolder = FolderTextBox.Text?.Trim() ?? "";
            RepertorySyncManager.Instance.StartPhase1(artist, baseFolder);
            RepertorySyncBanner.IsVisible = true;
        }

        // Reset dei token di continuazione online
        _continuation = null;
        _flickrCommonsPage = null;
        _flickrPublicPage = null;
        _museumPage = null;
        _auctionPage = null;
        _onlinePagesHistory.Clear();
        _allDiscoveredArtworks.Clear();
        _currentOnlinePageIndex = 0;

        var acceptingResults = true;
        var discoveredRepertoryArtworks = new List<Artwork>();
        var searchProgress = new Progress<SearchProgress>(update =>
        {
            if (!acceptingResults || token.IsCancellationRequested || !ReferenceEquals(_searchCancellation, operation)) return;
            SetStatus(update.Stage);
            if (update.Snapshot is not { Count: > 0 } snapshot) return;
            if (completeInventory)
            {
                discoveredRepertoryArtworks = SearchCoordinator.MergeSourceArtworks(discoveredRepertoryArtworks, snapshot);
                RepertorySyncManager.Instance.ReportPhase1Progress(discoveredRepertoryArtworks.Count);
            }
            else PresentSearchResults(SearchCoordinator.MergeSourceArtworks(_rawArtworks, snapshot));
        });

        try
        {
            var settings = SettingsStore.Load();
            MuseumClient.Configure(settings);
            FlickrClient.Configure(settings.FlickrApiKey, settings.ContactEmail);
            HybridCommonsClient.SetContactEmail(settings.ContactEmail);
            if (!completeInventory)
            {
                var previewProgress = new Progress<SearchProgress>(update =>
                {
                    if (!acceptingResults || preview.IsCancellationRequested || !ReferenceEquals(_searchCancellation, operation)) return;
                    SetStatus(update.Stage);
                    if (update.Snapshot is { Count: > 0 } snapshot)
                        PresentSearchResults(SearchCoordinator.MergeSourceArtworks(_rawArtworks, snapshot));
                });
                _ = SearchCoordinator.PreviewLocalResultsAsync(artist, work, WikimediaCheck.IsChecked == true,
                    FlickrCommonsCheck.IsChecked == true, extended, _searchedMuseumSources, previewProgress, preview.Token);
            }

            ArtistIdentity identity;

            if (artist.Length < 2 && work.Length >= 2)
            {
                // Ricerca solo per titolo dell'opera
                SetStatus($"Identificazione dell'opera «{work}» tramite Wikidata…");
                ArtworkResolution? resolvedWork = null;
                try
                {
                    resolvedWork = await SearchCoordinator.ResolveWithDeadlineAsync(
                        ct => HybridCommonsClient.ResolveWorkEntityAsync(work, ct), TimeSpan.FromSeconds(6), token);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                catch (Exception) { }

                if (resolvedWork is not null && resolvedWork.Creator is not null)
                {
                    artist = resolvedWork.Creator.Label;
                    ArtistTextBox.Text = artist;
                    work = resolvedWork.WorkTitle;
                    WorkTextBox.Text = work;
                    identity = resolvedWork.Creator;
                    SetStatus($"Identificata opera «{work}» di {artist}.");
                }
                else
                {
                    identity = new ArtistIdentity(string.Empty, string.Empty, "Opera: " + work, []);
                    SetStatus($"Ricerca per opera «{work}»…");
                }
            }
            else if (artist.Length >= 2 && work.Length < 2)
            {
                // Autore inserito, o opera inserita nel campo autore per errore
                SetStatus($"Identificazione dell'autore «{artist}» tramite Wikidata…");
                List<ArtistIdentity> identities = [];
                try
                {
                    identities = await SearchCoordinator.ResolveWithDeadlineAsync(
                        ct => HybridCommonsClient.ResolveArtistsAsync(artist, ct), TimeSpan.FromSeconds(6), token) ?? [];
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                catch (Exception) { }

                if (identities.Count == 0)
                {
                    ArtworkResolution? resolvedWork = null;
                    try
                    {
                        resolvedWork = await SearchCoordinator.ResolveWithDeadlineAsync(
                            ct => HybridCommonsClient.ResolveWorkEntityAsync(artist, ct), TimeSpan.FromSeconds(6), token);
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                    catch (Exception) { }

                    if (resolvedWork is not null && resolvedWork.Creator is not null)
                    {
                        work = resolvedWork.WorkTitle;
                        WorkTextBox.Text = work;
                        artist = resolvedWork.Creator.Label;
                        ArtistTextBox.Text = artist;
                        identity = resolvedWork.Creator;
                        SetStatus($"Identificata opera «{work}» di {artist}.");
                    }
                    else
                    {
                        identity = new ArtistIdentity(string.Empty, MarkdownLibraryParser.ToTitleCase(artist), "identità Wikidata non trovata", []);
                    }
                }
                else
                {
                    var (chosen, cancelled) = await ResolveOrChooseArtistIdentityAsync(artist, identities);
                    if (cancelled)
                    {
                        SetBusy(false, "Ricerca annullata: autore non selezionato.");
                        return;
                    }
                    identity = chosen;
                }
            }
            else
            {
                // Sia autore che opera inseriti
                SetStatus($"Identificazione dell'autore «{artist}» tramite Wikidata…");
                List<ArtistIdentity> identities = [];
                try
                {
                    identities = await SearchCoordinator.ResolveWithDeadlineAsync(
                        ct => HybridCommonsClient.ResolveArtistsAsync(artist, ct), TimeSpan.FromSeconds(6), token) ?? [];
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                catch (Exception) { }

                if (identities.Count == 0)
                {
                    identity = new ArtistIdentity(string.Empty, MarkdownLibraryParser.ToTitleCase(artist), "identità Wikidata non trovata", []);
                }
                else
                {
                    var (chosen, cancelled) = await ResolveOrChooseArtistIdentityAsync(artist, identities);
                    if (cancelled)
                    {
                        SetBusy(false, "Ricerca annullata: autore non selezionato.");
                        return;
                    }
                    identity = chosen;
                }
            }

            token.ThrowIfCancellationRequested();
            if (!completeInventory && !SearchCoordinator.MatchesPreviewQuery(typedArtist, typedWork, artist, work, identity))
            {
                preview.Cancel();
                _rawArtworks.Clear();
                ApplyFiltersAndRender();
            }
            _currentIdentity = identity;
            _currentArtistQuery = artist;
            _sidebarControl.SetCurrentArtist(!string.IsNullOrWhiteSpace(identity.Label) ? identity.Label : work);

            HybridSearchOutcome? wikimediaOutcome = null;
            OpenverseSearchOutcome? openverseOutcome = null;
            FlickrSearchOutcome? flickrProOutcome = null;
            MuseumSearchOutcome? museumOutcome = null;
            AuctionSearchOutcome? auctionOutcome = null;
            var errors = new System.Collections.Concurrent.ConcurrentBag<string>();
            var jobs = new List<Task>();

            // 2. Query parallela su tutte le sorgenti attive con diagnostica e tracciamento errori
            if (WikimediaCheck.IsChecked == true)
            {
                jobs.Add(RunSourceAsync("Wikimedia Commons", async () =>
                {
                    wikimediaOutcome = await HybridCommonsClient.SearchAsync(
                        identity, artist, extended, 0,
                        completeInventory, work, DiagnosticsStore.WrapProgress("Wikimedia Commons", searchProgress), token);
                }, () => new SourceRunSummary(
                    wikimediaOutcome?.Artworks.Count ?? 0,
                    wikimediaOutcome?.Continuation is not null,
                    wikimediaOutcome?.FromCache ?? false), errors));
            }

            if (FlickrCommonsCheck.IsChecked == true)
            {
                jobs.Add(RunSourceAsync("Openverse", async () =>
                {
                    openverseOutcome = await OpenverseClient.SearchAsync(
                        _currentIdentity, artist, completeInventory, work,
                        DiagnosticsStore.WrapProgress("Openverse", searchProgress), token);
                }, () => new SourceRunSummary(
                    openverseOutcome?.Artworks.Count ?? 0,
                    openverseOutcome?.NextPage is not null,
                    openverseOutcome?.FromCache ?? false), errors));
            }

            if (FlickrPublicCheck.IsChecked == true && FlickrClient.HasApiKey)
            {
                jobs.Add(RunSourceAsync("Flickr API diretta", async () =>
                {
                    flickrProOutcome = await FlickrClient.SearchAsync(
                        _currentIdentity, artist, false, completeInventory, work,
                        DiagnosticsStore.WrapProgress("Flickr API diretta", searchProgress), token);
                }, () => new SourceRunSummary(
                    flickrProOutcome?.Artworks.Count ?? 0,
                    flickrProOutcome?.NextPage is not null,
                    flickrProOutcome?.FromCache ?? false), errors));
            }

            if (_searchedMuseumSources != MuseumSources.None)
            {
                jobs.Add(RunSourceAsync("Musei open access", async () =>
                {
                    museumOutcome = await MuseumClient.SearchAsync(
                        identity, artist, completeInventory, _searchedMuseumSources,
                        DiagnosticsStore.WrapProgress("Musei open access", searchProgress), token, work,
                        localCatalogsOnly: !completeInventory);
                }, () => new SourceRunSummary(
                    museumOutcome?.Artworks.Count ?? 0,
                    museumOutcome?.NextPage is not null,
                    museumOutcome?.FromCache ?? false), errors));
            }

            if (AuctionClient.IsEnabled && AuctionsCheck.IsChecked == true)
            {
                jobs.Add(RunSourceAsync("Case d’asta", async () =>
                {
                    auctionOutcome = await AuctionClient.SearchAsync(
                        _currentIdentity, artist, completeInventory, work,
                        DiagnosticsStore.WrapProgress("Case d’asta", searchProgress), token);
                }, () => new SourceRunSummary(
                    auctionOutcome?.Artworks.Count ?? 0,
                    auctionOutcome?.NextPage is not null,
                    auctionOutcome?.FromCache ?? false), errors));
            }

            await Task.WhenAll(jobs);
            token.ThrowIfCancellationRequested();
            acceptingResults = false;

            // 3. Raccoglie i risultati e memorizza i token di continuazione per caricamenti successivi
            var combined = new List<Artwork>();
            if (wikimediaOutcome is not null)
            {
                combined.AddRange(wikimediaOutcome.Artworks);
                _continuation = wikimediaOutcome.Continuation;
            }
            if (openverseOutcome is not null)
            {
                combined.AddRange(openverseOutcome.Artworks);
                _flickrCommonsPage = openverseOutcome.NextPage;
            }
            if (flickrProOutcome is not null)
            {
                combined.AddRange(flickrProOutcome.Artworks);
                _flickrPublicPage = flickrProOutcome.NextPage;
            }
            if (museumOutcome is not null)
            {
                combined.AddRange(museumOutcome.Artworks);
                _museumPage = museumOutcome.NextPage;
            }
            if (auctionOutcome is not null)
            {
                combined.AddRange(auctionOutcome.Artworks);
                _auctionPage = auctionOutcome.NextPage;
            }

            if (completeInventory)
            {
                var combinedList = SearchCoordinator.MergeSourceArtworks([], combined);
                DiagnosticsStore.FinishSearch();
                if (combinedList.Count > 0 && !string.IsNullOrWhiteSpace(artist))
                {
                    var baseFolder = FolderTextBox.Text?.Trim() ?? "";
                    RepertorySyncManager.Instance.StartPhase2(artist, baseFolder, combinedList);
                }
                var warningRep = errors.IsEmpty ? string.Empty : $" Fonti non disponibili: {string.Join("; ", errors)}.";
                SetBusy(false, $"Download completo di «{artist}» avviato — {combinedList.Count:N0} opere individuate. I file vengono scaricati in background e archiviati nella Raccolta.{warningRep}");
                return;
            }

            PresentSearchResults(SearchCoordinator.MergeSourceArtworks([], combined), finished: true);
            DiagnosticsStore.FinishSearch();

            _allDiscoveredArtworks.Clear();
            _allDiscoveredArtworks.AddRange(_rawArtworks);
            _onlinePagesHistory.Clear();
            if (_rawArtworks.Count > 0)
            {
                _onlinePagesHistory.Add(new List<Artwork>(_rawArtworks));
            }
            _currentOnlinePageIndex = 0;

            var mode = work.Length > 0
                ? (completeInventory ? "Ricerca approfondita dell’opera" : "Ricerca dell’opera")
                : (completeInventory ? "Inventario completo" : "Ricerca");
            var summarizedArtworks = work.Length > 0
                ? _rawArtworks.Where(item => WorkTitleMatchScore(item.Title, work) >= 400).ToList()
                : _rawArtworks;
            var sourceCounts = summarizedArtworks
                .GroupBy(item => item.Provider)
                .Select(group => $"{group.Key}: {group.Count():N0}");
            var warning = errors.IsEmpty ? string.Empty : $" Fonti non disponibili: {string.Join("; ", errors)}.";
            if (missingIndexes != MuseumSources.None) warning += " Alcuni cataloghi richiedono la preparazione dell’indice locale.";
            var summary = summarizedArtworks.Count == 0
                ? (work.Length > 0 ? "nessuna corrispondenza affidabile per il titolo" : "nessuna opera trovata")
                : string.Join("; ", sourceCounts);
            var countLabel = work.Length > 0
                ? $"{summarizedArtworks.Count:N0} opere corrispondenti"
                : $"{_rawArtworks.Count:N0} opere";
            SetBusy(false, $"{mode} completata — {countLabel} ({summary}).{warning}");
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_searchCancellation, operation)) SetBusy(false, "Ricerca annullata.");
        }
        catch (Exception ex)
        {
            if (ReferenceEquals(_searchCancellation, operation)) SetBusy(false, $"Errore durante la ricerca: {ex.Message}");
        }
        finally
        {
            acceptingResults = false;
            preview.Cancel();
        }
    }

    private static async Task RunSourceAsync(
        string source,
        Func<Task> operation,
        Func<SourceRunSummary> summarize,
        System.Collections.Concurrent.ConcurrentBag<string> errors)
    {
        DiagnosticsStore.BeginSource(source);
        try
        {
            await operation();
            DiagnosticsStore.CompleteSource(source, summarize());
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            DiagnosticsStore.FailSource(source, exception);
            errors.Add($"{source}: {exception.Message}");
        }
    }

    private async Task LoadMoreOnlineAsync()
    {
        if (_isBusy) return;
        if (_currentOnlinePageIndex + 1 < _onlinePagesHistory.Count)
        {
            _currentOnlinePageIndex++;
            _rawArtworks = new List<Artwork>(_onlinePagesHistory[_currentOnlinePageIndex]);
            _displayLimit = 24;
            ApplyFiltersAndRender();
            return;
        }

        if (!HasOnlineContinuation || _searchCancellation is null || _currentIdentity is null) return;
        var artist = ArtistTextBox.Text?.Trim() ?? "";
        var work = WorkTextBox.Text?.Trim() ?? "";
        var token = _searchCancellation.Token;

        SetBusy(true, "Ricerca di ulteriori risultati online nelle fonti selezionate…");
        try
        {
            var searchProgress = new Progress<SearchProgress>(update => SetStatus(update.Stage));
            HybridSearchOutcome? wikimediaOutcome = null;
            OpenverseSearchOutcome? openverseOutcome = null;
            FlickrSearchOutcome? flickrProOutcome = null;
            MuseumSearchOutcome? museumOutcome = null;
            AuctionSearchOutcome? auctionOutcome = null;
            var errors = new System.Collections.Concurrent.ConcurrentBag<string>();
            var jobs = new List<Task>();

            if (_continuation is { } continuation)
            {
                jobs.Add(RunSourceAsync("Wikimedia Commons", async () =>
                {
                    wikimediaOutcome = await HybridCommonsClient.LoadMoreAsync(
                        _currentIdentity, artist, continuation,
                        _allDiscoveredArtworks.Where(item => item.Provider == "Wikimedia Commons").ToList(),
                        work, DiagnosticsStore.WrapProgress("Wikimedia Commons", searchProgress), token);
                }, () => new SourceRunSummary(
                    wikimediaOutcome?.Artworks.Count ?? 0,
                    wikimediaOutcome?.Continuation is not null,
                    false), errors));
            }

            if (_flickrCommonsPage.HasValue)
            {
                var page = _flickrCommonsPage.Value;
                jobs.Add(RunSourceAsync("Openverse", async () =>
                {
                    openverseOutcome = await OpenverseClient.LoadMoreAsync(
                        _currentIdentity, artist, page,
                        _allDiscoveredArtworks.Where(item => item.Provider == OpenverseClient.Provider).ToList(),
                        work, DiagnosticsStore.WrapProgress("Openverse", searchProgress), token);
                }, () => new SourceRunSummary(
                    openverseOutcome?.Artworks.Count ?? 0,
                    openverseOutcome?.NextPage is not null,
                    false), errors));
            }

            if (_flickrPublicPage.HasValue && FlickrClient.HasApiKey)
            {
                var page = _flickrPublicPage.Value;
                jobs.Add(RunSourceAsync("Flickr API diretta", async () =>
                {
                    flickrProOutcome = await FlickrClient.LoadMoreAsync(
                        _currentIdentity, artist, false, page,
                        _allDiscoveredArtworks.Where(item => item.Provider == "Flickr API diretta").ToList(),
                        work, DiagnosticsStore.WrapProgress("Flickr API diretta", searchProgress), token);
                }, () => new SourceRunSummary(
                    flickrProOutcome?.Artworks.Count ?? 0,
                    flickrProOutcome?.NextPage is not null,
                    false), errors));
            }

            if (_museumPage.HasValue)
            {
                var page = _museumPage.Value;
                jobs.Add(RunSourceAsync("Musei open access", async () =>
                {
                    museumOutcome = await MuseumClient.LoadMoreAsync(
                        _currentIdentity, artist, page,
                        _allDiscoveredArtworks.Where(item => item.Provider.StartsWith("Museo ·", StringComparison.OrdinalIgnoreCase)).ToList(),
                        _searchedMuseumSources,
                        DiagnosticsStore.WrapProgress("Musei open access", searchProgress), token, work, localCatalogsOnly: true);
                }, () => new SourceRunSummary(
                    museumOutcome?.Artworks.Count ?? 0,
                    museumOutcome?.NextPage is not null,
                    false), errors));
            }

            if (AuctionClient.IsEnabled && _auctionPage.HasValue)
            {
                var page = _auctionPage.Value;
                jobs.Add(RunSourceAsync("Case d’asta", async () =>
                {
                    auctionOutcome = await AuctionClient.LoadMoreAsync(
                        _currentIdentity, artist, page,
                        _allDiscoveredArtworks.Where(item => item.Provider.StartsWith("Asta ·", StringComparison.OrdinalIgnoreCase)).ToList(),
                        work, DiagnosticsStore.WrapProgress("Case d’asta", searchProgress), token);
                }, () => new SourceRunSummary(
                    auctionOutcome?.Artworks.Count ?? 0,
                    auctionOutcome?.NextPage is not null,
                    false), errors));
            }

            await Task.WhenAll(jobs);
            token.ThrowIfCancellationRequested();

            var incomingArtworks = new List<Artwork>();
            if (wikimediaOutcome is not null)
            {
                incomingArtworks.AddRange(wikimediaOutcome.Artworks);
                _continuation = wikimediaOutcome.Continuation;
            }
            if (openverseOutcome is not null)
            {
                incomingArtworks.AddRange(openverseOutcome.Artworks);
                _flickrCommonsPage = openverseOutcome.NextPage;
            }
            if (flickrProOutcome is not null)
            {
                incomingArtworks.AddRange(flickrProOutcome.Artworks);
                _flickrPublicPage = flickrProOutcome.NextPage;
            }
            if (museumOutcome is not null)
            {
                incomingArtworks.AddRange(museumOutcome.Artworks);
                _museumPage = museumOutcome.NextPage;
            }
            if (auctionOutcome is not null)
            {
                incomingArtworks.AddRange(auctionOutcome.Artworks);
                _auctionPage = auctionOutcome.NextPage;
            }

            var mergedBatch = SearchCoordinator.MergeSourceArtworks([], incomingArtworks);
            var seenKeys = new HashSet<string>(_allDiscoveredArtworks.Select(SearchCoordinator.MergeKey), StringComparer.OrdinalIgnoreCase);
            var freshArtworks = new List<Artwork>();
            foreach (var art in mergedBatch)
            {
                if (seenKeys.Add(SearchCoordinator.MergeKey(art)))
                {
                    freshArtworks.Add(art);
                }
            }

            if (freshArtworks.Count > 0)
            {
                _allDiscoveredArtworks.AddRange(freshArtworks);
                _onlinePagesHistory.Add(new List<Artwork>(freshArtworks));
                _currentOnlinePageIndex = _onlinePagesHistory.Count - 1;
                _rawArtworks = freshArtworks;
                _displayLimit = 24;
                ApplyFiltersAndRender();
                SetBusy(false, $"✓ Pagina online {_currentOnlinePageIndex + 1}: trovate {freshArtworks.Count:N0} nuove opere.");
            }
            else
            {
                _displayLimit += 24;
                ApplyFiltersAndRender();
                SetBusy(false, HasOnlineContinuation
                    ? "Nessuna nuova opera inedita in questa pagina. Puoi provare a caricare la successiva."
                    : "Nessuna ulteriore nuova opera disponibile nelle fonti.");
            }
        }
        catch (Exception ex)
        {
            SetBusy(false, $"Errore nel caricamento online: {ex.Message}");
        }
    }

    private void OnPrevOnlineClicked(object? sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        if (_currentOnlinePageIndex > 0 && _onlinePagesHistory.Count > _currentOnlinePageIndex - 1)
        {
            _currentOnlinePageIndex--;
            _rawArtworks = new List<Artwork>(_onlinePagesHistory[_currentOnlinePageIndex]);
            _displayLimit = 24;
            ApplyFiltersAndRender();
            SetStatus($"Ripristinata pagina online {_currentOnlinePageIndex + 1} ({_rawArtworks.Count:N0} opere).");
        }
    }

    private void ApplyFiltersAndRender(bool preserveScrolledOrder = false)
    {
        if (preserveScrolledOrder && RefreshSearchOrderButton.IsVisible)
        {
            LoadOnlineButton.IsVisible = HasOnlineContinuation;
            return;
        }
        RefreshSearchOrderButton.IsVisible = false;
        if (_rawArtworks.Count == 0)
        {
            if (preserveScrolledOrder && DeferSearchOrder([])) return;
            _filteredArtworks.Clear();
            CardsWrapPanel.Children.Clear();
            EmptyStateBorder.IsVisible = true;
            LoadMoreButton.IsVisible = false;
            LoadOnlineButton.IsVisible = false;
            PrevOnlineButton.IsVisible = _currentOnlinePageIndex > 0;
            if (_currentOnlinePageIndex > 0)
            {
                PrevOnlineButton.Content = $"← Pagina precedente online ({_currentOnlinePageIndex})";
            }
            var displayLabel = !string.IsNullOrWhiteSpace(_currentArtistQuery)
                ? _currentArtistQuery
                : (!string.IsNullOrWhiteSpace(WorkTextBox.Text) ? WorkTextBox.Text.Trim() : "");
            ResultsHeaderLabel.Text = string.IsNullOrWhiteSpace(displayLabel)
                ? "Inserisci un artista o un'opera e premi «Cerca opere»"
                : $"Nessun risultato trovato per «{displayLabel}».";
            ResultsStatsLabel.Text = "";
            return;
        }

        EmptyStateBorder.IsVisible = false;

        var minPx = MinimumBox.SelectedIndex switch
        {
            1 => 1200,
            2 => 1600,
            3 => 2500,
            4 => 4000,
            _ => 0
        };

        IEnumerable<Artwork> filtered = _rawArtworks.Where(a => !a.CanDownload || Math.Max(a.Width, a.Height) >= minPx);

        if (AccessBox.SelectedIndex == 1) filtered = filtered.Where(a => a.CanDownload);
        else if (AccessBox.SelectedIndex == 2) filtered = filtered.Where(a => !a.CanDownload);

        var workFilter = WorkTextBox.Text?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(workFilter))
        {
            filtered = filtered
                .Select(a => (Artwork: a, Score: WorkTitleMatchScore(a.Title, workFilter)))
                .Where(t => t.Score >= 400)
                .OrderByDescending(t => t.Score)
                .ThenByDescending(t => t.Artwork.Confidence)
                .Select(t => t.Artwork);
        }
        else
        {
            filtered = SortBox.SelectedIndex switch
            {
                1 => filtered.OrderByDescending(a => a.Confidence).ThenByDescending(a => a.Width * (long)a.Height),
                2 => filtered.OrderBy(a => a.Title, StringComparer.CurrentCultureIgnoreCase),
                _ => filtered.OrderByDescending(a => a.CanDownload).ThenByDescending(a => a.Width * (long)a.Height)
            };
        }

        var ranked = filtered.ToList();
        if (preserveScrolledOrder && DeferSearchOrder(ranked)) return;
        _filteredArtworks = ranked;
        RenderFilteredResults();
    }

    private void RenderFilteredResults()
    {
        var visible = _filteredArtworks.Take(_displayLimit).ToList();

        SearchCoordinator.UpdateResultCards(CardsWrapPanel, visible,
            art => new ArtworkCardControl(art, () => FolderTextBox.Text?.Trim() ?? "", SetStatus));

        var remainingLocal = _filteredArtworks.Count - visible.Count;
        LoadMoreButton.IsVisible = remainingLocal > 0;
        if (remainingLocal > 0)
        {
            LoadMoreButton.Content = $"Mostra altre {Math.Min(24, remainingLocal)} opere caricate ({remainingLocal:N0} rimanenti) ↓";
        }

        LoadOnlineButton.IsVisible = HasOnlineContinuation;
        PrevOnlineButton.IsVisible = _currentOnlinePageIndex > 0;
        if (_currentOnlinePageIndex > 0)
        {
            PrevOnlineButton.Content = $"← Pagina precedente online ({_currentOnlinePageIndex})";
        }

        var headerName = !string.IsNullOrWhiteSpace(_currentArtistQuery)
            ? $"Opere di «{_currentArtistQuery}»"
            : $"Risultati per «{WorkTextBox.Text?.Trim()}»";
        ResultsHeaderLabel.Text = $"{headerName}: {visible.Count} di {_filteredArtworks.Count:N0}";
        ResultsStatsLabel.Text = $"{_filteredArtworks.Count(a => a.CanDownload):N0} scaricabili · {_filteredArtworks.Count(a => !a.CanDownload):N0} schede (totale grezzo: {_rawArtworks.Count:N0})";
    }

    private void OnLoadMoreClicked(object? sender, RoutedEventArgs e)
    {
        _displayLimit += 24;
        RenderFilteredResults();
    }

    private void PresentSearchResults(List<Artwork> results, bool finished = false)
    {
        var changed = !_rawArtworks.SequenceEqual(results);
        _rawArtworks = results;
        if (changed || finished) ApplyFiltersAndRender(preserveScrolledOrder: true);
    }

    private bool DeferSearchOrder(List<Artwork> ranked)
    {
        if (!SearchCoordinator.WouldMoveDisplayedCards(CardsWrapPanel, ranked, ResultsScrollViewer.Offset.Y)) return false;
        RefreshSearchOrderButton.IsVisible = true;
        LoadOnlineButton.IsVisible = HasOnlineContinuation;
        return true;
    }

    private void OnRefreshSearchOrderClicked(object? sender, RoutedEventArgs e)
    {
        ApplyFiltersAndRender();
        ResultsScrollViewer.Offset = default;
    }

    private async void OnPrepareSearchIndexesClicked(object? sender, RoutedEventArgs e) =>
        await _searchIndexPreparation.ToggleAsync(PrepareSearchIndexesButton, _selectedMuseumSources,
            message => { if (!_isBusy) SetStatus(message); });

    private async void OnLoadOnlineClicked(object? sender, RoutedEventArgs e)
    {
        await LoadMoreOnlineAsync();
    }

    private static int WorkTitleMatchScore(string candidateTitle, string requestedTitle)
    {
        var candidate = MarkdownLibraryParser.Normalize(candidateTitle);
        var requested = MarkdownLibraryParser.Normalize(requestedTitle);
        if (candidate.Length == 0 || requested.Length == 0) return 0;
        if (candidate.Equals(requested, StringComparison.Ordinal)) return 1000;
        if (candidate.Contains(requested, StringComparison.Ordinal)) return 900;
        if (requested.Length >= 8 && requested.Contains(candidate, StringComparison.Ordinal)) return 760;

        var ignored = new HashSet<string>(StringComparer.Ordinal)
        {
            "a", "al", "alla", "and", "con", "da", "de", "del", "della", "di", "e", "in", "la", "le", "of", "the", "un", "una"
        };
        var terms = requested.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(term => term.Length >= 2 && !ignored.Contains(term))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (terms.Count == 0) return 0;
        var matched = terms.Count(term => candidate.Contains(term, StringComparison.Ordinal));
        var coverage = matched / (double)terms.Count;
        if (coverage >= 0.999) return 720 + Math.Min(80, matched * 10);
        if (terms.Count >= 3 && coverage >= 0.67) return 480 + (int)(coverage * 100);
        return 0;
    }

    private void SetBusy(bool busy, string message)
    {
        _isBusy = busy;
        SearchButton.Content = busy ? "Interrompi" : "Cerca opere";
        SearchProgressBar.IsVisible = busy;
        SetStatus(message);
    }

    private void SetStatus(string message)
    {
        Dispatcher.UIThread.Post(() => StatusLabel.Text = message);
    }

    #endregion

    #region Action Buttons and Dialogs

    private void OnQueueClicked(object? sender, RoutedEventArgs e)
    {
        var dlg = new DownloadQueueDialog(() => FolderTextBox.Text?.Trim() ?? "");
        dlg.ShowDialog(this);
    }

    private async void OnExportClicked(object? sender, RoutedEventArgs e)
    {
        if (_filteredArtworks.Count == 0)
        {
            SetStatus("Nessuna opera da esportare.");
            return;
        }

        var exportName = !string.IsNullOrWhiteSpace(_currentArtistQuery) ? _currentArtistQuery : (WorkTextBox.Text?.Trim() ?? "Ricerca");
        var saveFile = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Esporta opere trovate",
            DefaultExtension = "csv",
            SuggestedFileName = $"ArtUro_{exportName.Replace(" ", "_")}.csv",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("CSV (*.csv)") { Patterns = new[] { "*.csv" } },
                new FilePickerFileType("JSON (*.json)") { Patterns = new[] { "*.json" } }
            }
        });

        if (saveFile is not null)
        {
            var path = saveFile.Path.LocalPath;
            await ResultExporter.ExportAsync(path, exportName, _currentIdentity, _filteredArtworks);
            SetStatus($"Opere esportate con successo in {Path.GetFileName(path)}.");
        }
    }

    private void UpdateIdentityBadge()
    {
        var settings = SettingsStore.Load();
        var identified = SettingsStore.IsValidContactEmail(settings.ContactEmail);
        IdentityBadgeText.Text = identified ? "👍" : "👎";
        IdentityBadgeBorder.Background = new Avalonia.Media.SolidColorBrush(
            identified ? Avalonia.Media.Color.Parse("#507D5B") : Avalonia.Media.Color.Parse("#BE4328"));
        ToolTip.SetTip(IdentityBadgeBorder, identified
            ? "Email di contatto Wikimedia configurata. Clicca per modificarla."
            : "Email facoltativa. Clicca per aggiungere un recapito per Wikimedia.");

        HybridCommonsClient.SetContactEmail(settings.ContactEmail);
        CommonsClient.SetContactEmail(settings.ContactEmail);
        FlickrClient.Configure(settings.FlickrApiKey, settings.ContactEmail);
        MuseumClient.Configure(settings);
    }

    private void OnIdentityBadgeClicked(object? sender, Avalonia.Input.PointerPressedEventArgs e)
    {
        e.Handled = true;
        OnSettingsClicked(sender, new RoutedEventArgs());
    }

    private async void OnSettingsClicked(object? sender, RoutedEventArgs e)
    {
        var dlg = new SettingsDialog();
        await dlg.ShowDialog(this);
        UpdateIdentityBadge();
    }

    private void OnAboutClicked(object? sender, RoutedEventArgs e)
    {
        if (OwnedWindows.OfType<AboutDialog>().FirstOrDefault() is { } existing)
        {
            existing.Activate();
            return;
        }

        HeaderLogoGlow.IsVisible = false;
        HeaderLogoGlow.Classes.Remove("pulsing");
        AboutGuideControl.RememberOpened();

        var dlg = new AboutDialog();
        dlg.ContactEmailSaved += UpdateIdentityBadge;
        dlg.Show(this);
    }

    private async void OnMuseumSourcesClicked(object? sender, RoutedEventArgs e)
    {
        var dlg = new MuseumSourcesDialog(_selectedMuseumSources);
        await dlg.ShowDialog(this);
        UpdateIdentityBadge();
        UpdateMuseumButtonLabel();
        if (!dlg.SelectionConfirmed) return;
        try
        {
            var updated = SettingsStore.Load() with { MuseumSources = (int)dlg.SelectedSources };
            SettingsStore.Save(updated);
            _selectedMuseumSources = dlg.SelectedSources;
            UpdateMuseumButtonLabel();
        }
        catch (Exception exception) { SetStatus($"Impossibile salvare le fonti museali: {exception.Message}"); }
    }

    private void OnDiagnosticsClicked(object? sender, RoutedEventArgs e)
    {
        var dlg = new DiagnosticsDialog();
        dlg.ShowDialog(this);
    }

    private async void OnBrowseFolderClicked(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Seleziona cartella per i salvataggi"
        });

        if (folders.Count > 0)
        {
            var chosen = folders[0].Path.LocalPath;
            FolderTextBox.Text = chosen;
            var settings = SettingsStore.Load();
            SettingsStore.Save(settings with { DownloadFolder = chosen });
            try { CollectionManager.Instance.EnsureDefaultDownloadArchive(); } catch { }
        }
    }

    private void OnFolderTextBoxLostFocus(object? sender, RoutedEventArgs e)
    {
        var path = FolderTextBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(path))
        {
            var settings = SettingsStore.Load();
            if (!string.Equals(settings.DownloadFolder, path, StringComparison.OrdinalIgnoreCase))
            {
                SettingsStore.Save(settings with { DownloadFolder = path });
                try { CollectionManager.Instance.EnsureDefaultDownloadArchive(); } catch { }
            }
        }
    }

    private void OnOpenFolderClicked(object? sender, RoutedEventArgs e)
    {
        var path = FolderTextBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(path))
        {
            path = SettingsStore.ResolveDefaultDownloadFolder();
            FolderTextBox.Text = path;
        }
        PlatformLauncher.OpenDirectory(path);
    }

    #endregion

    #region Repertory Sync Banner and Actions

    private void OnRepertoryPauseClicked(object? sender, RoutedEventArgs e)
    {
        if (RepertorySyncManager.Instance.IsPaused)
            RepertorySyncManager.Instance.Resume();
        else
            RepertorySyncManager.Instance.Pause();
    }

    private void OnRepertoryCancelClicked(object? sender, RoutedEventArgs e)
    {
        RepertorySyncManager.Instance.Cancel();
    }

    private void OnRepertoryOpenFolderClicked(object? sender, RoutedEventArgs e)
    {
        var folder = _lastRepertoryState?.TargetFolder;
        if (string.IsNullOrWhiteSpace(folder))
        {
            folder = FolderTextBox.Text?.Trim();
        }
        if (string.IsNullOrWhiteSpace(folder))
        {
            folder = SettingsStore.ResolveDefaultDownloadFolder();
        }
        PlatformLauncher.OpenDirectory(folder);
    }

    private void OnRepertoryCatalogClicked(object? sender, RoutedEventArgs e)
    {
        var catalogPath = _lastRepertoryState?.CatalogPath;
        if (string.IsNullOrWhiteSpace(catalogPath) || !File.Exists(catalogPath))
        {
            var targetFolder = _lastRepertoryState?.TargetFolder;
            if (string.IsNullOrWhiteSpace(targetFolder) || !Directory.Exists(targetFolder))
            {
                var baseFolder = FolderTextBox.Text?.Trim();
                var artist = ArtistTextBox.Text?.Trim();
                if (!string.IsNullOrWhiteSpace(artist))
                {
                    targetFolder = RepertorySyncManager.ResolveArtistDirectory(baseFolder ?? "", artist);
                }
            }

            if (!string.IsNullOrWhiteSpace(targetFolder) && Directory.Exists(targetFolder))
            {
                var catalogs = Directory.GetFiles(targetFolder, "Catalogo_*.md");
                if (catalogs.Length > 0)
                {
                    catalogPath = catalogs[0];
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(catalogPath) && File.Exists(catalogPath))
        {
            OpenCatalogDocument(catalogPath);
        }
        else
        {
            SetStatus("Nessun catalogo monografico trovato per l'autore selezionato.");
        }
    }

    private void OnRepertoryCloseBannerClicked(object? sender, RoutedEventArgs e)
    {
        RepertorySyncBanner.IsVisible = false;
    }

    public void OpenCatalogDocument(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath)) return;
        if (_savedSidebarColumnWidth.Value < 280)
        {
            _savedSidebarColumnWidth = new GridLength(420, GridUnitType.Pixel);
        }
        if (_currentMode == WorkspaceViewMode.SearchOnly)
        {
            SetWorkspaceMode(WorkspaceViewMode.Split);
        }
        else
        {
            ApplyWorkspaceLayout();
        }

        _sidebarControl.OpenExternalDocument(filePath);
        UpdateModeButtonStates();
    }

    private void OnRepertoryProgressChanged(object? sender, RepertoryProgressState state)
    {
        Dispatcher.UIThread.Post(() =>
        {
            _lastRepertoryState = state;
            RepertorySyncBanner.IsVisible = state.Phase != RepertorySyncPhase.Idle;
            RepertoryBannerTitle.Text = $"📥 Download Completo: {state.ArtistName}";
            RepertoryBannerStatus.Text = state.StatusMessage;

            switch (state.Phase)
            {
                case RepertorySyncPhase.Phase1Fetching:
                    RepertoryBannerBadge.Text = "Fase 1/2 · Scansione fonti";
                    if (this.TryFindResource("VermilionBrush", out var vb1) && vb1 is IBrush b1) RepertoryBannerBadge.Foreground = b1;
                    RepertoryProgressBar.IsIndeterminate = true;
                    RepertoryPauseButton.IsVisible = false;
                    RepertoryCancelButton.IsVisible = true;
                    RepertoryOpenFolderButton.IsVisible = false;
                    RepertoryCatalogButton.IsVisible = false;
                    break;

                case RepertorySyncPhase.Phase2Downloading:
                    RepertoryBannerBadge.Text = "Fase 2/2 · Download in corso";
                    if (this.TryFindResource("VermilionBrush", out var vb2) && vb2 is IBrush b2) RepertoryBannerBadge.Foreground = b2;
                    RepertoryProgressBar.IsIndeterminate = false;
                    RepertoryProgressBar.Value = state.ProgressPercent;
                    RepertoryPauseButton.IsVisible = true;
                    RepertoryPauseButton.Content = RepertorySyncManager.Instance.IsPaused ? "▶️ Riprendi" : "⏸️ Pausa";
                    RepertoryCancelButton.IsVisible = true;
                    RepertoryOpenFolderButton.IsVisible = !string.IsNullOrWhiteSpace(state.TargetFolder) && Directory.Exists(state.TargetFolder);
                    RepertoryCatalogButton.IsVisible = !string.IsNullOrWhiteSpace(state.CatalogPath) && File.Exists(state.CatalogPath);
                    break;

                case RepertorySyncPhase.Completed:
                    RepertoryBannerBadge.Text = "✓ Completato";
                    if (this.TryFindResource("TextMutedBrush", out var mb1) && mb1 is IBrush b3) RepertoryBannerBadge.Foreground = b3;
                    RepertoryProgressBar.IsIndeterminate = false;
                    RepertoryProgressBar.Value = 100;
                    RepertoryPauseButton.IsVisible = false;
                    RepertoryCancelButton.IsVisible = false;
                    RepertoryOpenFolderButton.IsVisible = !string.IsNullOrWhiteSpace(state.TargetFolder) && Directory.Exists(state.TargetFolder);
                    RepertoryCatalogButton.IsVisible = !string.IsNullOrWhiteSpace(state.CatalogPath) && File.Exists(state.CatalogPath);
                    break;

                case RepertorySyncPhase.Cancelled:
                    RepertoryBannerBadge.Text = "Interrotto";
                    if (this.TryFindResource("TextMutedBrush", out var mb2) && mb2 is IBrush b4) RepertoryBannerBadge.Foreground = b4;
                    RepertoryProgressBar.IsIndeterminate = false;
                    RepertoryPauseButton.IsVisible = false;
                    RepertoryCancelButton.IsVisible = false;
                    RepertoryOpenFolderButton.IsVisible = !string.IsNullOrWhiteSpace(state.TargetFolder) && Directory.Exists(state.TargetFolder);
                    RepertoryCatalogButton.IsVisible = !string.IsNullOrWhiteSpace(state.CatalogPath) && File.Exists(state.CatalogPath);
                    break;

                case RepertorySyncPhase.Failed:
                    RepertoryBannerBadge.Text = "Errore";
                    if (this.TryFindResource("VermilionBrush", out var vb3) && vb3 is IBrush b5) RepertoryBannerBadge.Foreground = b5;
                    RepertoryProgressBar.IsIndeterminate = false;
                    RepertoryPauseButton.IsVisible = false;
                    RepertoryCancelButton.IsVisible = false;
                    RepertoryOpenFolderButton.IsVisible = !string.IsNullOrWhiteSpace(state.TargetFolder) && Directory.Exists(state.TargetFolder);
                    RepertoryCatalogButton.IsVisible = !string.IsNullOrWhiteSpace(state.CatalogPath) && File.Exists(state.CatalogPath);
                    break;
            }

            foreach (var child in CardsWrapPanel.Children)
            {
                if (child is ArtworkCardControl card)
                {
                    card.UpdateRepertoryStatus();
                }
            }
        });
    }

    #endregion
}
