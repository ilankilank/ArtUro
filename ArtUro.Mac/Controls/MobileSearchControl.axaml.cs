using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using AtelierIndexDesktop.Services;
using Button = Avalonia.Controls.Button;
using CheckBox = Avalonia.Controls.CheckBox;

namespace AtelierIndexDesktop.Controls;

public partial class MobileSearchControl : UserControl
{
    private List<Artwork> _rawArtworks = [];
    private List<Artwork> _filteredArtworks = [];
    private int _displayLimit = 16;
    private CancellationTokenSource? _searchCts;
    private bool _isSearching = false;
    private bool _optionsExpanded = false;
    private string _currentDownloadFolder = string.Empty;
    private string _savedContactEmail = string.Empty;
    private readonly Dictionary<MuseumSources, CheckBox> _museumChecks = new();
    private MuseumSources _selectedMuseumSources;

    // Token di continuazione e storico pagine online
    private ArtistIdentity? _currentIdentity;
    private WikimediaSearchContinuation? _continuation;
    private int? _flickrCommonsPage;
    private int? _flickrPublicPage;
    private int? _museumPage;
    private int? _auctionPage;

    private readonly List<List<Artwork>> _onlinePagesHistory = [];
    private readonly List<Artwork> _allDiscoveredArtworks = [];
    private readonly HashSet<string> _seenKeys = new(StringComparer.OrdinalIgnoreCase);
    private int _currentOnlinePageIndex;

    private string _sessionArtist = "";
    private string _sessionWork = "";
    private List<string> _sessionWorkAliases = [];
    private bool _sessionExtended;
    private MuseumSources _sessionMuseums;
    private readonly SearchCoordinator.IndexPreparation _searchIndexPreparation = new();

    private bool HasOnlineContinuation =>
        _currentOnlinePageIndex + 1 < _onlinePagesHistory.Count ||
        _continuation is not null || _flickrCommonsPage.HasValue || _flickrPublicPage.HasValue || _museumPage.HasValue || _auctionPage.HasValue;

    public MobileSearchControl()
    {
        InitializeComponent();
        InitializeSettings();
        InitializeMobileFeatures();
        InitializeEditorialMobile();

        MinimumBox.SelectionChanged += (_, _) => ApplyFiltersAndRender();
        SortBox.SelectionChanged += (_, _) => ApplyFiltersAndRender();
        AccessBox.SelectionChanged += (_, _) => ApplyFiltersAndRender();
        MobileWorkBox.TextChanged += (_, _) => ApplyFiltersAndRender();
        SizeChanged += (_, _) => ResizeCards();
    }

    private double MobileCardWidth
    {
        get
        {
            var width = Math.Min(1100, Math.Max(240, Bounds.Width)) - 32;
            return Math.Floor(width / Math.Max(1, (int)(width / 300))) - 12;
        }
    }
    private void ResizeCards()
    {
        foreach (var card in CardsContainer.Children.OfType<ArtworkCardControl>()) card.Width = MobileCardWidth;
    }
    private void OnClearCacheClicked(object? sender, RoutedEventArgs e)
    {
        try
        {
            var bytes = LocalCache.GetCacheSizeBytes(); LocalCache.Clear(); ImageLoaderService.ClearMemoryCache();
            CacheStatusText.Text = $"Cache svuotata: liberati {LocalCache.FormatBytes(bytes)}.";
        }
        catch (Exception ex) { CacheStatusText.Text = $"Impossibile svuotare la cache: {ex.Message}"; }
    }
    internal bool HandleBack()
    {
        if (ArtistChoiceOverlay.IsVisible) { _artistChoice?.TrySetCanceled(); return true; }
        if (SearchMenuButton.Flyout?.IsOpen == true) { SearchMenuButton.Flyout.Hide(); return true; }
        if (DownloadManageButton.Flyout?.IsOpen == true) { DownloadManageButton.Flyout.Hide(); return true; }
        if (DownloadsOverlay.IsVisible) { DownloadsOverlay.IsVisible = false; return true; }
        if (OptionsContentPanel.IsVisible) { OnToggleOptionsClicked(this, new RoutedEventArgs()); return true; }
        if (!SettingsOverlay.IsVisible) return false;
        BackFromPreferences();
        return true;
    }

    private void InitializeSettings()
    {
        var settings = SettingsStore.Load();
        HybridCommonsClient.SetContactEmail(settings.ContactEmail);
        MuseumClient.Configure(settings);
        FlickrClient.Configure(settings.FlickrApiKey, settings.ContactEmail);
        if (settings.MuseumSources >= 0)
        {
            _selectedMuseumSources = MuseumClient.WithoutSuspendedSources((MuseumSources)settings.MuseumSources);
        }
        else
        {
            _selectedMuseumSources = MuseumSourceCatalog.Available;
        }

        BuildMobileSourceCatalogue();

        WikimediaCheck.IsChecked = true;
        MuseumsCheck.IsChecked = true;
        OpenverseCheck.IsChecked = true;

        ContactEmailBox.Text = _savedContactEmail = settings.ContactEmail;
        FlickrApiKeyBox.Text = settings.FlickrApiKey;
        SmithsonianApiKeyBox.Text = settings.SmithsonianApiKey;
        EuropeanaApiKeyBox.Text = settings.EuropeanaApiKey;
        HarvardApiKeyBox.Text = settings.HarvardApiKey;

        _currentDownloadFolder = !string.IsNullOrWhiteSpace(settings.DownloadFolder)
            ? settings.DownloadFolder
            : SettingsStore.ResolveDefaultDownloadFolder();
        DownloadFolderBox.Text = _currentDownloadFolder;
        UpdateQuickFolderLabel(_currentDownloadFolder);

        ArchiveOrgCheck.IsChecked = _selectedMuseumSources.HasFlag(MuseumSources.ArchiveOrg);
        FlickrPublicCheck.IsChecked = !string.IsNullOrWhiteSpace(settings.FlickrApiKey);
    }

    private void UpdateQuickFolderLabel(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            QuickFolderText.Text = "Cartella Download";
            ToolTip.SetTip(QuickFolderButton, "Imposta la cartella di download");
            return;
        }
        var folderName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(folderName)) folderName = path;
        QuickFolderText.Text = folderName;
        ToolTip.SetTip(QuickFolderButton, $"Salva i download in: {path}");
    }

    public void SearchArtist(string artistName, string work = "")
    {
        MobileArtistBox.Text = artistName;
        MobileWorkBox.Text = work;
        StartSearch(completeInventory: false);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Return)
        {
            e.Handled = true;
            if (_isSearching) return;
            StartSearch(completeInventory: false);
        }
    }

    private void OnToggleOptionsClicked(object? sender, RoutedEventArgs e)
    {
        _optionsExpanded = !_optionsExpanded;
        OptionsContentPanel.IsVisible = _optionsExpanded;
        Avalonia.Automation.AutomationProperties.SetName(ToggleOptionsButton, _optionsExpanded ? "Chiudi filtri" : "Filtri di ricerca");
    }

    private void OnQuickFolderClicked(object? sender, RoutedEventArgs e)
    {
        SearchMenuButton.Flyout?.Hide();
        OpenPreferences(this.GetVisualAncestors().OfType<MobileContainerControl>().FirstOrDefault(), "Folders");
    }

    private void OnSearchClicked(object? sender, RoutedEventArgs e)
    {
        if (_isSearching)
        {
            StopSearch();
            return;
        }
        StartSearch(completeInventory: false);
    }

    private void OnInventoryClicked(object? sender, RoutedEventArgs e)
    {
        SearchMenuButton.Flyout?.Hide();
        if (RepertorySyncManager.Instance.IsRunning)
        { OnOpenDownloadsClicked(sender, e); return; }
        if (_isSearching)
        {
            StatusText.Text = "Interrompi la ricerca corrente prima di avviare un Download Completo.";
            return;
        }
        StartSearch(completeInventory: true);
    }

    private async void StartSearch(bool completeInventory = false)
    {
        if (_isSearching) return;
        if (completeInventory && RepertorySyncManager.Instance.IsRunning)
        { OnOpenDownloadsClicked(this, new RoutedEventArgs()); return; }
        var artist = MobileArtistBox.Text?.Trim() ?? "";
        var work = MobileWorkBox.Text?.Trim() ?? "";
        if (completeInventory)
        {
            if (artist.Length < 2) { StatusText.Text = "Inserisci l’autore di cui scaricare tutte le opere."; return; }
            // A complete author download must not be narrowed by the artwork title.
            work = "";
        }

        if (artist.Contains(','))
        {
            artist = HybridCommonsClient.InvertCommaName(artist);
        }
        artist = HybridCommonsClient.ToTitleCase(artist);
        MobileArtistBox.Text = artist;

        if (artist.Length < 2 && work.Length < 2)
        {
            StatusText.Text = "Inserisci almeno 2 caratteri per l'autore o per l'opera.";
            CountBadgeText.Text = "";
            return;
        }

        _searchCts?.Cancel();
        _searchCts = new CancellationTokenSource();
        var operation = _searchCts;
        var token = operation.Token;
        var sourceErrors = new System.Collections.Concurrent.ConcurrentBag<string>();
        _currentIdentity = null;
        _continuation = null;
        _flickrCommonsPage = _flickrPublicPage = _museumPage = _auctionPage = null;
        _onlinePagesHistory.Clear(); _allDiscoveredArtworks.Clear(); _seenKeys.Clear(); _currentOnlinePageIndex = 0;
        _sessionExtended = ExtendedCheck.IsChecked == true;
        _sessionMuseums = _selectedMuseumSources;
        if (ArchiveOrgCheck.IsChecked == true) _sessionMuseums |= MuseumSources.ArchiveOrg;
        else _sessionMuseums &= ~MuseumSources.ArchiveOrg;
        if (MuseumsCheck.IsChecked != true) _sessionMuseums = MuseumSources.None;
        _searchIndexPreparation.UpdateButton(PrepareSearchIndexesButton, _sessionMuseums);
        var missingIndexes = completeInventory ? MuseumSources.None : MuseumClient.MissingLocalIndexes(_sessionMuseums);
        _sessionMuseums &= ~missingIndexes;
        var typedArtist = artist;
        var typedWork = work;
        _sessionWorkAliases = [];
        using var preview = CancellationTokenSource.CreateLinkedTokenSource(token);
        var acceptingResults = true;


        _isSearching = true;
        _completeSearch = completeInventory;
        SearchButton.IsEnabled = true;
        SearchButton.Content = "Interrompi";
        InventoryButton.IsEnabled = true;
        InventoryButton.Content = "Download Completo";
        SearchProgressBar.IsVisible = true;
        StatusText.Text = "Avvio ricerca…";
        CountBadgeText.Text = "avvio…";
        if (!completeInventory)
        {
            EmptyStateBorder.IsVisible = false;
            CardsContainer.Children.Clear();
            _rawArtworks.Clear();
            _filteredArtworks.Clear();
            _displayLimit = 16;
            ResultsScrollViewer.Offset = default;
            LoadMoreButton.IsVisible = LoadOnlineButton.IsVisible = PrevOnlineButton.IsVisible = false;
            RefreshSearchOrderButton.IsVisible = false;
        }

        try
        {
            // 1. Configurazione client con le impostazioni salvate
            var settings = SettingsStore.Load();
            HybridCommonsClient.SetContactEmail(settings.ContactEmail);
            MuseumClient.Configure(settings);
            FlickrClient.Configure(settings.FlickrApiKey, settings.ContactEmail);
            if (!completeInventory)
            {
                var previewProgress = new Progress<SearchProgress>(update =>
                {
                    if (!acceptingResults || preview.IsCancellationRequested || !ReferenceEquals(_searchCts, operation)) return;
                    StatusText.Text = update.Stage;
                    if (update.Snapshot is { Count: > 0 } snapshot)
                        PresentSearchResults(SearchCoordinator.MergeSourceArtworks(_rawArtworks, snapshot));
                });
                _ = SearchCoordinator.PreviewLocalResultsAsync(artist, work, WikimediaCheck.IsChecked == true,
                    OpenverseCheck.IsChecked == true, _sessionExtended, _sessionMuseums, previewProgress, preview.Token);
            }
            var syncFolder = settings.DownloadFolder;
            if (Collection.Services.CollectionPaths.IsProviderPath(syncFolder))
                syncFolder = SettingsStore.ResolveDefaultDownloadFolder();
            if (completeInventory)
            {
                RepertorySyncManager.Instance.StartPhase1(artist, syncFolder);
                OnOpenDownloadsClicked(this, new RoutedEventArgs());
                DownloadsStatusText.Text = Collection.Services.CollectionPaths.IsProviderPath(settings.DownloadFolder)
                    ? "Il Download Completo crea l’archivio e il catalogo nella memoria dell’app. La cartella esterna resta attiva per i download singoli."
                    : "Puoi continuare a consultare ArtUro. Mantieni l’app aperta durante il download.";
            }

            // 2. Risoluzione identità autore tramite Wikidata
            ArtistIdentity identity;

            if (artist.Length < 2 && work.Length >= 2)
            {
                // Ricerca solo per titolo dell'opera
                StatusText.Text = $"Identificazione dell'opera «{work}» tramite Wikidata…";
                ArtworkResolution? resolvedWork = null;
                try
                {
                    resolvedWork = await SearchCoordinator.ResolveWithDeadlineAsync(
                        ct => HybridCommonsClient.ResolveWorkEntityAsync(work, ct), TimeSpan.FromSeconds(6), token);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                catch (Exception) { }
                token.ThrowIfCancellationRequested();

                if (resolvedWork is not null && resolvedWork.Creator is not null)
                {
                    artist = resolvedWork.Creator.Label;
                    MobileArtistBox.Text = artist;
                    work = resolvedWork.WorkTitle;
                    MobileWorkBox.Text = work;
                    identity = resolvedWork.Creator;
                    _sessionWorkAliases = resolvedWork.Aliases ?? [];
                    StatusText.Text = $"Identificata opera «{work}» di {artist}.";
                }
                else
                {
                    _sessionWorkAliases = [];
                    artist = string.Empty;
                    identity = new ArtistIdentity(string.Empty, string.Empty, "Opera: " + work, []);
                    StatusText.Text = $"Ricerca per opera «{work}»…";
                }
            }
            else if (artist.Length >= 2 && work.Length < 2)
            {
                // Autore inserito, o opera inserita nel campo autore per errore
                StatusText.Text = $"Identificazione dell'autore «{artist}» tramite Wikidata…";
                List<ArtistIdentity> identities = [];
                try
                {
                    identities = await SearchCoordinator.ResolveWithDeadlineAsync(
                        ct => HybridCommonsClient.ResolveArtistsAsync(artist, ct), TimeSpan.FromSeconds(6), token) ?? [];
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                catch (Exception) { }
                token.ThrowIfCancellationRequested();

                if (identities.Count == 0 && !completeInventory)
                {
                    ArtworkResolution? resolvedWork = null;
                    try
                    {
                        resolvedWork = await SearchCoordinator.ResolveWithDeadlineAsync(
                            ct => HybridCommonsClient.ResolveWorkEntityAsync(artist, ct), TimeSpan.FromSeconds(6), token);
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                    catch (Exception) { }
                    token.ThrowIfCancellationRequested();

                    if (resolvedWork is not null && resolvedWork.Creator is not null)
                    {
                        work = resolvedWork.WorkTitle;
                        MobileWorkBox.Text = work;
                        artist = resolvedWork.Creator.Label;
                        MobileArtistBox.Text = artist;
                        identity = resolvedWork.Creator;
                        _sessionWorkAliases = resolvedWork.Aliases ?? [];
                        StatusText.Text = $"Identificata opera «{work}» di {artist}.";
                    }
                    else
                    {
                        _sessionWorkAliases = [];
                        identity = new ArtistIdentity(string.Empty, MarkdownLibraryParser.ToTitleCase(artist), "identità Wikidata non trovata", []);
                    }
                }
                else
                {
                    _sessionWorkAliases = [];
                    identity = await ChooseArtistAsync(artist, identities, token);
                }
            }
            else
            {
                // Entrambi inseriti
                _sessionWorkAliases = [];
                try
                {
                    var resolved = await SearchCoordinator.ResolveWithDeadlineAsync(
                        ct => HybridCommonsClient.ResolveWorkEntityAsync(work, ct), TimeSpan.FromSeconds(5), token);
                    token.ThrowIfCancellationRequested();
                    if (resolved is { Aliases.Count: > 0 })
                    {
                        _sessionWorkAliases = resolved.Aliases;
                    }
                }
                catch { }

                token.ThrowIfCancellationRequested();
                StatusText.Text = $"Identificazione dell'autore «{artist}» tramite Wikidata…";
                List<ArtistIdentity> identities = [];
                try
                {
                    identities = await SearchCoordinator.ResolveWithDeadlineAsync(
                        ct => HybridCommonsClient.ResolveArtistsAsync(artist, ct), TimeSpan.FromSeconds(6), token) ?? [];
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
                catch (Exception) { }
                token.ThrowIfCancellationRequested();

                identity = await ChooseArtistAsync(artist, identities, token);
            }

            token.ThrowIfCancellationRequested();
            if (!completeInventory && !SearchCoordinator.MatchesPreviewQuery(typedArtist, typedWork, artist, work, identity))
            {
                preview.Cancel();
                _rawArtworks.Clear();
                ApplyFiltersAndRender();
            }
            var displayTarget = !string.IsNullOrWhiteSpace(identity.Label) ? identity.Label : work;
            if (completeInventory && !string.IsNullOrEmpty(identity.Label))
            {
                artist = identity.Label;
                MobileArtistBox.Text = artist;
                RepertorySyncManager.Instance.StartPhase1(artist, syncFolder);
            }
            StatusText.Text = completeInventory
                ? $"Download completo di «{displayTarget}» in corso in background…"
                : $"Ricerca di «{displayTarget}» nelle fonti selezionate…";

            var discoveredRepertoryArtworks = new List<Artwork>();
            // 3. Progress reporter in tempo reale: riceve gli aggiornamenti di stato e inserisce le opere in streaming
            var searchProgress = new Progress<SearchProgress>(update =>
            {
                if (!acceptingResults || token.IsCancellationRequested || !ReferenceEquals(_searchCts, operation)) return;
                StatusText.Text = update.Stage;
                if (update.Snapshot is { Count: > 0 })
                {
                    if (completeInventory)
                    {
                        discoveredRepertoryArtworks = SearchCoordinator.MergeSourceArtworks(discoveredRepertoryArtworks, update.Snapshot);
                        RepertorySyncManager.Instance.ReportPhase1Progress(discoveredRepertoryArtworks.Count);
                    }
                    else
                    {
                        PresentSearchResults(SearchCoordinator.MergeSourceArtworks(_rawArtworks, update.Snapshot));
                    }
                }
            });

            // 4. Esecuzione query in parallelo su tutte le fonti attivate
            token.ThrowIfCancellationRequested();
            _sessionArtist = artist; _sessionWork = work;
            var jobs = new List<Task>();
            HybridSearchOutcome? wikimediaOutcome = null;
            MuseumSearchOutcome? museumOutcome = null;
            OpenverseSearchOutcome? openverseOutcome = null;
            FlickrSearchOutcome? flickrOutcome = null;
            AuctionSearchOutcome? auctionOutcome = null;
            var isExtended = _sessionExtended;

            // Fonte 1: Wikimedia Commons (milioni di opere ad alta risoluzione)
            if (WikimediaCheck.IsChecked == true)
            {
                jobs.Add(Task.Run(async () =>
                {
                    try
                    {
                        wikimediaOutcome = await HybridCommonsClient.SearchAsync(
                            identity, artist, isExtended, 0,
                            completeInventory, work,
                            searchProgress, token);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { sourceErrors.Add(ex.Message); }
                }, token));
            }

            // Fonte 2: Musei Open Access e Internet Archive (Fumetti & BD)
            var museumSourcesToQuery = _sessionMuseums;

            if (MuseumsCheck.IsChecked == true && museumSourcesToQuery != MuseumSources.None)
            {
                jobs.Add(Task.Run(async () =>
                {
                    try
                    {
                        museumOutcome = await MuseumClient.SearchAsync(
                            identity, artist, completeInventory,
                            museumSourcesToQuery,
                            searchProgress, token,
                            work, localCatalogsOnly: !completeInventory);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { sourceErrors.Add(ex.Message); }
                }, token));
            }

            // Fonte 3: Openverse
            if (OpenverseCheck.IsChecked == true)
            {
                jobs.Add(Task.Run(async () =>
                {
                    try
                    {
                        openverseOutcome = await OpenverseClient.SearchAsync(
                            identity, artist, completeInventory: completeInventory, workTitle: work,
                            progress: searchProgress, cancellationToken: token);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { sourceErrors.Add(ex.Message); }
                }, token));
            }

            // Fonte 4: Flickr API diretta
            if (FlickrPublicCheck.IsChecked == true && FlickrClient.HasApiKey)
            {
                jobs.Add(Task.Run(async () =>
                {
                    try
                    {
                        flickrOutcome = await FlickrClient.SearchAsync(
                            identity, artist, institutional: false, completeInventory: completeInventory, workTitle: work,
                            searchProgress, token);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { sourceErrors.Add(ex.Message); }
                }, token));
            }

            // Fonte 5: Case d'Asta storiche
            if (AuctionClient.IsEnabled && AuctionsCheck.IsChecked == true)
            {
                jobs.Add(Task.Run(async () =>
                {
                    try
                    {
                        auctionOutcome = await AuctionClient.SearchAsync(
                            identity, artist, completeInventory: completeInventory, workTitle: work,
                            progress: searchProgress, cancellationToken: token);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { sourceErrors.Add(ex.Message); }
                }, token));
            }

            await Task.WhenAll(jobs);
            token.ThrowIfCancellationRequested();
            acceptingResults = false;

            // 5. Unione finale e consolidamento duplicati
            var combined = new List<Artwork>();
            if (wikimediaOutcome is not null)
            {
                combined.AddRange(wikimediaOutcome.Artworks);
                _continuation = wikimediaOutcome.Continuation;
            }
            if (museumOutcome is not null)
            {
                combined.AddRange(museumOutcome.Artworks);
                _museumPage = museumOutcome.NextPage;
            }
            if (openverseOutcome is not null)
            {
                combined.AddRange(openverseOutcome.Artworks);
                _flickrCommonsPage = openverseOutcome.NextPage;
            }
            if (flickrOutcome is not null)
            {
                combined.AddRange(flickrOutcome.Artworks);
                _flickrPublicPage = flickrOutcome.NextPage;
            }
            if (auctionOutcome is not null)
            {
                combined.AddRange(auctionOutcome.Artworks);
                _auctionPage = auctionOutcome.NextPage;
            }

            _currentIdentity = identity;
            _onlinePagesHistory.Clear();
            _allDiscoveredArtworks.Clear();
            _seenKeys.Clear();
            _currentOnlinePageIndex = 0;
            _displayLimit = 16;

            if (completeInventory)
            {
                var combinedList = SearchCoordinator.MergeSourceArtworks([], combined);
                if (combinedList.Count > 0)
                {
                    RepertorySyncManager.Instance.StartPhase2(artist, syncFolder, combinedList);
                }
                else RepertorySyncManager.Instance.Cancel();
                StatusText.Text = combinedList.Count > 0
                    ? $"✓ Download completo di «{artist}» avviato: {combinedList.Count:N0} opere individuate in background."
                    : $"Nessuna opera individuata per «{artist}».";
                CountBadgeText.Text = $"{combinedList.Count:N0} opere";
                if (combinedList.Count == 0) DownloadsStatusText.Text = StatusText.Text;
                RefreshDownloads();
                return;
            }

            PresentSearchResults(SearchCoordinator.MergeSourceArtworks([], combined), finished: true);
            foreach (var a in _rawArtworks) _seenKeys.Add(SearchCoordinator.MergeKey(a));
            _allDiscoveredArtworks.AddRange(_rawArtworks);
            _onlinePagesHistory.Add(new List<Artwork>(_rawArtworks));

            StatusText.Text = _rawArtworks.Count > 0
                ? $"✓ Trovate {_rawArtworks.Count:N0} opere per «{artist}» nelle fonti selezionate."
                : $"Nessuna opera individuata per «{artist}». Prova a verificare l'ortografia o ad attivare più fonti in Impostazioni.";
            if (missingIndexes != MuseumSources.None)
                StatusText.Text += " Alcuni cataloghi richiedono la preparazione dell’indice locale.";
        }
        catch (OperationCanceledException)
        {
            if (!ReferenceEquals(_searchCts, operation)) return;
            if (completeInventory) RepertorySyncManager.Instance.Cancel();
            StatusText.Text = "Ricerca interrotta dall'utente.";
            CountBadgeText.Text = $"{_filteredArtworks.Count:N0} di {_rawArtworks.Count:N0}";
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(_searchCts, operation)) return;
            if (completeInventory) { RepertorySyncManager.Instance.Cancel(); DownloadsStatusText.Text = ex.Message; }
            StatusText.Text = $"Errore durante la ricerca: {ex.Message}";
            CountBadgeText.Text = "errore";
        }
        finally
        {
            acceptingResults = false;
            preview.Cancel();
            if (ReferenceEquals(_searchCts, operation))
            {
                if (!sourceErrors.IsEmpty)
                {
                    var errors = " Fonti non disponibili: " + string.Join("; ", sourceErrors.Distinct());
                    StatusText.Text += errors;
                    if (completeInventory) DownloadsStatusText.Text += errors;
                }
                RefreshDownloads();
            }
            FinishSearch(operation);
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
            CardsContainer.Children.Clear();
            EmptyStateBorder.IsVisible = true;
            LoadMoreButton.IsVisible = false;
            LoadOnlineButton.IsVisible = HasOnlineContinuation;
            ActiveFiltersBadge.Text = "";
            UpdateMobileSizeChips(MinimumBox.SelectedIndex);
            return;
        }

        UpdateMobileSizeChips(MinimumBox.SelectedIndex);

        var sizeFilterMode = MinimumBox.SelectedIndex;
        IEnumerable<Artwork> filtered = _rawArtworks.Where(a =>
        {
            var maxSide = Math.Max(a.Width, a.Height);
            return sizeFilterMode switch
            {
                1 => a.CanDownload && maxSide >= 2000,
                2 => a.CanDownload && maxSide >= 1000 && maxSide < 2000,
                3 => !a.CanDownload || maxSide < 1000 || maxSide == 0,
                4 => a.CanDownload && maxSide >= 4000,
                _ => true
            };
        });

        if (AccessBox.SelectedIndex == 1) filtered = filtered.Where(a => a.CanDownload);
        else if (AccessBox.SelectedIndex == 2) filtered = filtered.Where(a => !a.CanDownload);

        var workFilter = MobileWorkBox.Text?.Trim() ?? string.Empty;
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

        var isFiltered = _filteredArtworks.Count != _rawArtworks.Count;
        ActiveFiltersBadge.Text = isFiltered ? $"({_filteredArtworks.Count}/{_rawArtworks.Count})" : "";
        CountBadgeText.Text = isFiltered ? $"{_filteredArtworks.Count:N0} di {_rawArtworks.Count:N0}" : $"{_rawArtworks.Count:N0} opere";

        RenderCards();
    }

    private void OnMobileSizeChipClicked(object? sender, RoutedEventArgs e)
    {
        var targetIndex = sender == MobileChipPrintLarge ? 1
            : sender == MobileChipPrintSmall ? 2
            : sender == MobileChipCatalogOnly ? 3
            : sender == MobileChipArchiveHd ? 4
            : 0;

        if (MinimumBox.SelectedIndex == targetIndex)
        {
            ApplyFiltersAndRender();
        }
        else
        {
            MinimumBox.SelectedIndex = targetIndex;
        }
    }

    private void UpdateMobileSizeChips(int selectedIndex)
    {
        SetChipState(MobileChipAll, selectedIndex == 0);
        SetChipState(MobileChipPrintLarge, selectedIndex == 1);
        SetChipState(MobileChipPrintSmall, selectedIndex == 2);
        SetChipState(MobileChipCatalogOnly, selectedIndex == 3);
        SetChipState(MobileChipArchiveHd, selectedIndex == 4);
    }

    private static void SetChipState(Button? chip, bool isActive)
    {
        if (chip is null) return;
        chip.Classes.Clear();
        chip.Classes.Add(isActive ? "chip-active" : "chip-inactive");
    }

    private int WorkTitleMatchScore(string candidate, string requested)
    {
        return MultilingualArtTitle.MatchScore(candidate, requested, _sessionWorkAliases);
    }

    private string GetDownloadDirectory()
    {
        var path = !string.IsNullOrWhiteSpace(_currentDownloadFolder)
            ? _currentDownloadFolder
            : SettingsStore.ResolveDefaultDownloadFolder();
        try { if (!Collection.Services.CollectionPaths.IsProviderPath(path)) Directory.CreateDirectory(path); } catch (Exception ex) { StatusText.Text = ex.Message; }
        return path;
    }

    private void RenderCards()
    {
        if (_filteredArtworks.Count == 0)
        {
            CardsContainer.Children.Clear();
            EmptyStateBorder.IsVisible = true;
            LoadMoreButton.IsVisible = false;
            LoadOnlineButton.IsVisible = false;
            PrevOnlineButton.IsVisible = _currentOnlinePageIndex > 0;
            return;
        }

        EmptyStateBorder.IsVisible = false;
        var visible = _filteredArtworks.Take(_displayLimit).ToList();

        SearchCoordinator.UpdateResultCards(CardsContainer, visible,
            art => new ArtworkCardControl(art, GetDownloadDirectory, msg => StatusText.Text = msg) { Width = MobileCardWidth, Margin = new Thickness(6) });

        var remaining = _filteredArtworks.Count - visible.Count;
        LoadMoreButton.IsVisible = remaining > 0;
        if (remaining > 0)
        {
            LoadMoreButton.Content = $"Mostra altre opere ({remaining:N0}) ↓";
        }

        LoadOnlineButton.IsVisible = HasOnlineContinuation;
        PrevOnlineButton.IsVisible = _currentOnlinePageIndex > 0;
        if (_currentOnlinePageIndex > 0)
        {
            PrevOnlineButton.Content = $"← Pagina precedente online ({_currentOnlinePageIndex})";
        }
    }

    private void OnLoadMoreClicked(object? sender, RoutedEventArgs e)
    {
        _displayLimit += 16;
        RenderCards();
    }

    private void PresentSearchResults(List<Artwork> results, bool finished = false)
    {
        var changed = !_rawArtworks.SequenceEqual(results);
        _rawArtworks = results;
        if (changed || finished) ApplyFiltersAndRender(preserveScrolledOrder: true);
    }

    private bool DeferSearchOrder(List<Artwork> ranked)
    {
        if (!SearchCoordinator.WouldMoveDisplayedCards(CardsContainer, ranked, ResultsScrollViewer.Offset.Y)) return false;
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
            message => { if (!_isSearching) StatusText.Text = message; });

    private async void OnLoadOnlineClicked(object? sender, RoutedEventArgs e)
    {
        await LoadMoreOnlineAsync();
    }

    private void OnPrevOnlineClicked(object? sender, RoutedEventArgs e)
    {
        if (_isSearching) return;
        if (_currentOnlinePageIndex > 0 && _onlinePagesHistory.Count > _currentOnlinePageIndex - 1)
        {
            _currentOnlinePageIndex--;
            _rawArtworks = new List<Artwork>(_onlinePagesHistory[_currentOnlinePageIndex]);
            _displayLimit = 16;
            ApplyFiltersAndRender();
            StatusText.Text = $"Ripristinata pagina online {_currentOnlinePageIndex + 1} ({_rawArtworks.Count:N0} opere).";
        }
    }

    private async Task LoadMoreOnlineAsync()
    {
        if (_isSearching) return;
        if (_currentOnlinePageIndex + 1 < _onlinePagesHistory.Count)
        {
            _currentOnlinePageIndex++;
            _rawArtworks = new List<Artwork>(_onlinePagesHistory[_currentOnlinePageIndex]);
            _displayLimit = 16;
            ApplyFiltersAndRender();
            return;
        }

        if (!HasOnlineContinuation || _currentIdentity is null || _isSearching) return;

        var identity = _currentIdentity;
        var artist = _sessionArtist;
        var work = _sessionWork;

        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var operation = _searchCts;
        var token = operation.Token;
        var sourceErrors = new System.Collections.Concurrent.ConcurrentBag<string>();

        _isSearching = true;
        SearchButton.IsEnabled = true;
        SearchButton.Content = "Interrompi";
        InventoryButton.IsEnabled = false;
        LoadOnlineButton.IsEnabled = false;
        SearchProgressBar.IsVisible = true;

        // Pulizia immediata della griglia touch per isolare le nuove opere della pagina
        CardsContainer.Children.Clear();
        _rawArtworks = [];
        _filteredArtworks = [];
        _displayLimit = 16;
        EmptyStateBorder.IsVisible = false;
        LoadMoreButton.IsVisible = false;

        var originalOnlineText = LoadOnlineButton.Content;
        _onlinePageLoading = true;
        _onlineButtonBeforeSearch = originalOnlineText;
        LoadOnlineButton.Content = "⏳ Ricerca nuova pagina online…";
        StatusText.Text = $"Ricerca pagina online {_currentOnlinePageIndex + 2}: recupero nuove opere nelle fonti…";
        CountBadgeText.Text = "caricamento…";

        try
        {
            var searchProgress = new Progress<SearchProgress>(update =>
            {
                if (token.IsCancellationRequested || !ReferenceEquals(_searchCts, operation)) return;
                StatusText.Text = update.Stage;
                if (update.Snapshot is { Count: > 0 })
                {
                    var fresh = update.Snapshot.Where(item => !_seenKeys.Contains(SearchCoordinator.MergeKey(item))).ToList();
                    if (fresh.Count > 0)
                    {
                        _rawArtworks = SearchCoordinator.MergeSourceArtworks(_rawArtworks, fresh);
                        _displayLimit = Math.Max(_displayLimit, _rawArtworks.Count);
                        ApplyFiltersAndRender();
                    }
                }
            });

            HybridSearchOutcome? wikimediaOutcome = null;
            MuseumSearchOutcome? museumOutcome = null;
            OpenverseSearchOutcome? openverseOutcome = null;
            FlickrSearchOutcome? flickrOutcome = null;
            AuctionSearchOutcome? auctionOutcome = null;
            var jobs = new List<Task>();

            if (_continuation is { } continuation)
            {
                jobs.Add(Task.Run(async () =>
                {
                    try
                    {
                        wikimediaOutcome = await HybridCommonsClient.LoadMoreAsync(
                            identity, artist, continuation,
                            _allDiscoveredArtworks.Where(item => item.Provider == "Wikimedia Commons").ToList(),
                            work, searchProgress, token);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { sourceErrors.Add(ex.Message); }
                }, token));
            }

            if (_museumPage.HasValue)
            {
                var page = _museumPage.Value;
                var museumSourcesToQuery = _sessionMuseums;


                if (museumSourcesToQuery != MuseumSources.None)
                {
                    jobs.Add(Task.Run(async () =>
                    {
                        try
                        {
                            museumOutcome = await MuseumClient.LoadMoreAsync(
                                identity, artist, page,
                                _allDiscoveredArtworks.Where(item => item.Provider.StartsWith("Museo ·", StringComparison.OrdinalIgnoreCase)).ToList(),
                                museumSourcesToQuery,
                                searchProgress, token, work, localCatalogsOnly: true);
                        }
                        catch (OperationCanceledException) { throw; }
                        catch (Exception ex) { sourceErrors.Add(ex.Message); }
                    }, token));
                }
            }

            if (_flickrCommonsPage.HasValue)
            {
                var page = _flickrCommonsPage.Value;
                jobs.Add(Task.Run(async () =>
                {
                    try
                    {
                        openverseOutcome = await OpenverseClient.LoadMoreAsync(
                            identity, artist, page,
                            _allDiscoveredArtworks.Where(item => item.Provider == OpenverseClient.Provider).ToList(),
                            work, searchProgress, token);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { sourceErrors.Add(ex.Message); }
                }, token));
            }

            if (_flickrPublicPage.HasValue && FlickrClient.HasApiKey)
            {
                var page = _flickrPublicPage.Value;
                jobs.Add(Task.Run(async () =>
                {
                    try
                    {
                        flickrOutcome = await FlickrClient.LoadMoreAsync(
                            identity, artist, false, page,
                            _allDiscoveredArtworks.Where(item => item.Provider == "Flickr API diretta").ToList(),
                            work, searchProgress, token);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { sourceErrors.Add(ex.Message); }
                }, token));
            }

            if (AuctionClient.IsEnabled && _auctionPage.HasValue)
            {
                var page = _auctionPage.Value;
                jobs.Add(Task.Run(async () =>
                {
                    try
                    {
                        auctionOutcome = await AuctionClient.LoadMoreAsync(
                            identity, artist, page,
                            _allDiscoveredArtworks.Where(item => item.Provider.StartsWith("Asta ·", StringComparison.OrdinalIgnoreCase)).ToList(),
                            work, searchProgress, token);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { sourceErrors.Add(ex.Message); }
                }, token));
            }

            await Task.WhenAll(jobs);
            token.ThrowIfCancellationRequested();

            var allIncoming = new List<Artwork>();
            if (wikimediaOutcome is not null)
            {
                allIncoming.AddRange(wikimediaOutcome.Artworks);
                _continuation = wikimediaOutcome.Continuation;
            }
            if (museumOutcome is not null)
            {
                allIncoming.AddRange(museumOutcome.Artworks);
                _museumPage = museumOutcome.NextPage;
            }
            if (openverseOutcome is not null)
            {
                allIncoming.AddRange(openverseOutcome.Artworks);
                _flickrCommonsPage = openverseOutcome.NextPage;
            }
            if (flickrOutcome is not null)
            {
                allIncoming.AddRange(flickrOutcome.Artworks);
                _flickrPublicPage = flickrOutcome.NextPage;
            }
            if (auctionOutcome is not null)
            {
                allIncoming.AddRange(auctionOutcome.Artworks);
                _auctionPage = auctionOutcome.NextPage;
            }

            var mergedIncoming = SearchCoordinator.MergeSourceArtworks([], allIncoming);
            var newArtworks = new List<Artwork>();
            foreach (var art in mergedIncoming)
            {
                var key = SearchCoordinator.MergeKey(art);
                if (_seenKeys.Add(key))
                {
                    newArtworks.Add(art);
                }
            }

            if (newArtworks.Count > 0)
            {
                _allDiscoveredArtworks.AddRange(newArtworks);
                _onlinePagesHistory.Add(new List<Artwork>(newArtworks));
                _currentOnlinePageIndex = _onlinePagesHistory.Count - 1;
                _rawArtworks = newArtworks;
                _displayLimit = 16;
                ApplyFiltersAndRender();
                StatusText.Text = $"✓ Pagina online {_currentOnlinePageIndex + 1}: trovate {newArtworks.Count:N0} nuove opere.";
            }
            else
            {
                if (_onlinePagesHistory.Count > _currentOnlinePageIndex)
                {
                    _rawArtworks = new List<Artwork>(_onlinePagesHistory[_currentOnlinePageIndex]);
                    _displayLimit = 16;
                    ApplyFiltersAndRender();
                }
                StatusText.Text = HasOnlineContinuation
                    ? "Nessuna nuova opera inedita in questa pagina. Puoi provare con la successiva."
                    : "Nessuna ulteriore opera disponibile nelle fonti.";
            }
        }
        catch (OperationCanceledException)
        {
            if (!ReferenceEquals(_searchCts, operation)) return;
            if (_onlinePagesHistory.Count > _currentOnlinePageIndex)
            {
                _rawArtworks = new List<Artwork>(_onlinePagesHistory[_currentOnlinePageIndex]);
                _displayLimit = 16;
                ApplyFiltersAndRender();
            }
            StatusText.Text = "Ricerca online annullata.";
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(_searchCts, operation)) return;
            if (_onlinePagesHistory.Count > _currentOnlinePageIndex)
            {
                _rawArtworks = new List<Artwork>(_onlinePagesHistory[_currentOnlinePageIndex]);
                _displayLimit = 16;
                ApplyFiltersAndRender();
            }
            StatusText.Text = $"Errore durante il caricamento online: {ex.Message}";
        }
        finally
        {
            if (ReferenceEquals(_searchCts, operation))
            {
                if (!sourceErrors.IsEmpty) StatusText.Text += " Fonti non disponibili: " + string.Join("; ", sourceErrors.Distinct());
            }
            FinishSearch(operation);
        }
    }

    #region Gestione Overlay Impostazioni & Fonti

    private MobileContainerControl? _preferencesWorkspace;
    private int _settingsSession;

    internal void UseSharedToolbar()
    {
        SearchBrand.IsVisible = false;
        SearchSectionTitle.IsVisible = true;
    }

    internal void UpdateSavedContactEmail(string email)
    {
        if (!SettingsOverlay.IsVisible || (ContactEmailBox.Text?.Trim() ?? string.Empty) == _savedContactEmail)
            ContactEmailBox.Text = email;
        _savedContactEmail = email;
    }

    internal void OpenPreferences(MobileContainerControl? workspace = null, string page = "Home")
    {
        if (SettingsOverlay.IsVisible) return;
        _settingsSession++;
        _channelDraft = Channels().Select(channel => channel.IsChecked == true).ToArray();
        SetSettingsPage(page);
        SettingsStatusText.Text = string.Empty;
        LargeToolbarButtonsCheck.IsChecked = UiPreferencesStore.Load().LargeMobileToolbarButtons;
        var settings = SettingsStore.Load();

        ContactEmailBox.Text = _savedContactEmail = settings.ContactEmail;
        FlickrApiKeyBox.Text = settings.FlickrApiKey;
        SmithsonianApiKeyBox.Text = settings.SmithsonianApiKey;
        EuropeanaApiKeyBox.Text = settings.EuropeanaApiKey;
        HarvardApiKeyBox.Text = settings.HarvardApiKey;

        _currentDownloadFolder = !string.IsNullOrWhiteSpace(settings.DownloadFolder)
            ? settings.DownloadFolder
            : SettingsStore.ResolveDefaultDownloadFolder();
        DownloadFolderBox.Text = _currentDownloadFolder;
        UpdateQuickFolderLabel(_currentDownloadFolder);

        foreach (var (src, cb) in _museumChecks)
        {
            cb.IsChecked = (_selectedMuseumSources & src) != 0;
        }

        RefreshMobileSourceAvailability();
        SettingsOverlay.IsVisible = true;
        if (workspace is not null)
        {
            var originalHost = (Panel)SettingsOverlay.Parent!;
            originalHost.Children.Remove(SettingsOverlay);
            _preferencesWorkspace = workspace;
            workspace.ShowPreferences(SettingsOverlay, () =>
            {
                SettingsOverlay.IsVisible = false;
                _preferencesWorkspace = null;
                Grid.SetRowSpan(SettingsOverlay, 1);
                originalHost.Children.Add(SettingsOverlay);
            }, BackFromPreferences);
        }
        SettingsCloseButton.Focus();
    }

    private void BackFromPreferences()
    {
        if (_settingsPage != "Home") SetSettingsPage("Home");
        else CancelPreferences();
    }

    private void OnCloseSettingsClicked(object? sender, RoutedEventArgs e) => CancelPreferences();

    private void CancelPreferences()
    {
        var saved = SettingsStore.Load();
        _currentDownloadFolder = string.IsNullOrWhiteSpace(saved.DownloadFolder) ? SettingsStore.ResolveDefaultDownloadFolder() : saved.DownloadFolder;
        UpdateQuickFolderLabel(_currentDownloadFolder);
        var channels = Channels();
        for (var index = 0; index < _channelDraft.Length; index++) channels[index].IsChecked = _channelDraft[index];
        HidePreferences();
    }

    private void HidePreferences()
    {
        if (_preferencesWorkspace is { } workspace) workspace.DismissModal(SettingsOverlay);
        else SettingsOverlay.IsVisible = false;
    }

    private void OnLargeToolbarButtonsClicked(object? sender, RoutedEventArgs e)
    {
        var preferences = UiPreferencesStore.Load();
        var enabled = LargeToolbarButtonsCheck.IsChecked == true;
        try
        {
            UiPreferencesStore.Save(preferences with { LargeMobileToolbarButtons = enabled });
            _preferencesWorkspace?.SetLargeToolbarButtons(enabled);
            SettingsStatusText.Text = string.Empty;
        }
        catch (Exception error)
        {
            LargeToolbarButtonsCheck.IsChecked = preferences.LargeMobileToolbarButtons;
            SettingsStatusText.Text = $"Impossibile salvare la preferenza: {error.Message}";
        }
    }

    private async void OnBrowseFolderClicked(object? sender, RoutedEventArgs e)
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel?.StorageProvider != null)
            {
                var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Seleziona cartella per i download di ArtUro",
                    AllowMultiple = false
                });
                if (folders.Count > 0)
                {
                    var chosen = await MappedStorage.RememberAsync(folders[0]);
                    DownloadFolderBox.Text = chosen;
                    _currentDownloadFolder = chosen;
                    UpdateQuickFolderLabel(chosen);
                }
            }

        }
        catch (Exception ex) { SettingsStatusText.Text = ex.Message; }
    }

    private void OnDefaultFolderClicked(object? sender, RoutedEventArgs e)
    {
        var def = SettingsStore.ResolveDefaultDownloadFolder();
        DownloadFolderBox.Text = def;
        _currentDownloadFolder = def;
        UpdateQuickFolderLabel(def);
    }

    private void OnSelectAllMuseumsClicked(object? sender, RoutedEventArgs e)
    {
        foreach (var row in _sourceRows.Values.Where(row => row.Host.IsVisible && IsDraftSourceSelectable(row.Info))) row.Check.IsChecked = true;
    }

    private void OnDeselectAllMuseumsClicked(object? sender, RoutedEventArgs e)
    {
        foreach (var row in _sourceRows.Values.Where(row => row.Host.IsVisible)) row.Check.IsChecked = false;
    }

    private async void OnSaveSettingsClicked(object? sender, RoutedEventArgs e)
    {
        var session = _settingsSession;
        var email = ContactEmailBox.Text?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(email) && !SettingsStore.IsValidContactEmail(email))
        {
            SettingsStatusText.Foreground = AvaloniaThemeManager.Brush("VermilionBrush");
            SettingsStatusText.Text = "Formato email non valido.";
            return;
        }

        var known = MuseumSourceCatalog.Entries.Aggregate(MuseumSources.None, (mask, entry) => mask | entry.Value);
        var sources = _selectedMuseumSources & ~known;
        foreach (var (src, cb) in _museumChecks)
        {
            if (cb.IsChecked == true)
                sources |= src;
        }

        if (ArchiveOrgCheck.IsChecked == true)
        {
            sources |= MuseumSources.ArchiveOrg;
        }
        else
        {
            sources &= ~MuseumSources.ArchiveOrg;
        }

        _selectedMuseumSources = sources;

        var downloadFolder = DownloadFolderBox.Text?.Trim() ?? string.Empty;
        _currentDownloadFolder = !string.IsNullOrWhiteSpace(downloadFolder)
            ? downloadFolder
            : SettingsStore.ResolveDefaultDownloadFolder();
        UpdateQuickFolderLabel(_currentDownloadFolder);

        var updated = new AppSettings(
            email,
            FlickrApiKeyBox.Text?.Trim() ?? string.Empty,
            SmithsonianApiKeyBox.Text?.Trim() ?? string.Empty,
            EuropeanaApiKeyBox.Text?.Trim() ?? string.Empty,
            HarvardApiKeyBox.Text?.Trim() ?? string.Empty,
            (int)_selectedMuseumSources,
            _currentDownloadFolder);

        try
        {
            SettingsStore.Save(updated);
            _savedContactEmail = updated.ContactEmail;
            Collection.Services.CollectionManager.Instance.EnsureDefaultDownloadArchive();
            HybridCommonsClient.SetContactEmail(updated.ContactEmail);
            MuseumClient.Configure(updated);
            FlickrClient.Configure(updated.FlickrApiKey, updated.ContactEmail);

            SettingsStatusText.Foreground = AvaloniaThemeManager.Brush("VermilionBrush");
            SettingsStatusText.Text = "✓ Impostazioni salvate con successo!";

            await Task.Delay(700);
            if (session == _settingsSession) HidePreferences();
        }
        catch (Exception ex)
        {
            SettingsStatusText.Foreground = AvaloniaThemeManager.Brush("VermilionBrush");
            SettingsStatusText.Text = $"Errore: {ex.Message}";
        }
    }

    #endregion
}
