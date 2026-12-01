using AtelierIndexDesktop.Dialogs;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using CheckBox = Avalonia.Controls.CheckBox;
using Button = Avalonia.Controls.Button;
using ToggleButton = Avalonia.Controls.Primitives.ToggleButton;

namespace AtelierIndexDesktop.Controls;

public partial class MobileSearchControl
{
    private sealed class MobileDownloadRow : System.ComponentModel.INotifyPropertyChanged
    {
        private DownloadQueueItem _item;
        internal MobileDownloadRow(DownloadQueueItem item) => _item = item;
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public Guid Id => _item.Id;
        public string Title => string.IsNullOrWhiteSpace(_item.Title) ? "Opera senza titolo" : _item.Title;
        public string Artist => string.Join(" · ", new[] { _item.Artist, _item.Provider }.Where(value => !string.IsNullOrWhiteSpace(value)));
        public bool CanRetry => _item.Status == DownloadQueueStatus.Failed;
        public bool CanOpen => _item.Status == DownloadQueueStatus.Completed;
        public bool HasProgress => _item.Status == DownloadQueueStatus.Downloading && _item.ProgressPercent.HasValue;
        public int Progress => _item.ProgressPercent ?? 0;
        public string Error => string.IsNullOrWhiteSpace(_item.Error) ? "Il download non è riuscito. Puoi riprovare." : _item.Error;
        public string StatusLabel => _item.Status switch
        {
            DownloadQueueStatus.Completed => "Completato", DownloadQueueStatus.Paused => "In pausa", DownloadQueueStatus.Failed => "Da riprovare",
            DownloadQueueStatus.Downloading => _item.ProgressPercent is int value ? $"In download · {value}%" : "In download · avanzamento non disponibile", _ => "In attesa"
        };
        internal void Update(DownloadQueueItem item)
        {
            var changed = _item.Title != item.Title || _item.Artist != item.Artist || _item.Provider != item.Provider || _item.Status != item.Status || _item.ProgressPercent != item.ProgressPercent || _item.Error != item.Error;
            _item = item;
            if (changed) PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(string.Empty));
        }
    }
    private readonly System.Collections.ObjectModel.ObservableCollection<MobileDownloadRow> _mobileQueueRows = [];
    private readonly Dictionary<Guid, MobileDownloadRow> _mobileQueueById = [];
    private sealed record SourceRow(MuseumSourceInfo Info, StackPanel Host, CheckBox Check, TextBlock State);
    private readonly Dictionary<MuseumSources, SourceRow> _sourceRows = [];
    private string _settingsPage = "Home";
    private bool[] _channelDraft = [];
    private bool _updatingMobileSources;

    private void InitializeEditorialMobile()
    {
        MobileVersionText.Text = "ArtUro " + ProductInfo.Version;
        using var privacy = typeof(MobileSearchControl).Assembly.GetManifestResourceStream("ArtUro.Legal.Privacy");
        if (privacy is not null) { using var reader = new StreamReader(privacy); MobilePrivacyText.Text = reader.ReadToEnd(); }
        using var license = typeof(MobileSearchControl).Assembly.GetManifestResourceStream("ArtUro.Legal.GPLv3");
        if (license is not null)
        {
            using var reader = new StreamReader(license);
            MobileGplLicenseText.Text = reader.ReadToEnd();
        }
        SettingsOverlay.SizeChanged += (_, e) => SettingsContentPanel.MaxWidth = Math.Min(700, Math.Max(0, e.NewSize.Width - 32));
        foreach (var box in new[] { SmithsonianApiKeyBox, EuropeanaApiKeyBox, HarvardApiKeyBox })
            box.TextChanged += (_, _) => RefreshMobileSourceAvailability();
        ArchiveOrgCheck.PropertyChanged += (_, e) =>
        {
            if (e.Property == ToggleButton.IsCheckedProperty && !_updatingMobileSources && _museumChecks.TryGetValue(MuseumSources.ArchiveOrg, out var check)) check.IsChecked = ArchiveOrgCheck.IsChecked;
        };
        RefreshMobileSourceAvailability();
        QueueItemsPanel.ItemsSource = _mobileQueueRows;
    }

    private void BuildMobileSourceCatalogue()
    {
        MuseumChecksPanel.Children.Clear(); _museumChecks.Clear(); _sourceRows.Clear();
        _updatingMobileSources = true;
        foreach (var info in MuseumSourceInfo.FromCatalog())
        {
            var content = new StackPanel { Spacing = 4 };
            content.Children.Add(new TextBlock { Text = info.Name, FontFamily = AvaloniaThemeManager.EditorialSerif, FontSize = 18, TextWrapping = TextWrapping.Wrap });
            content.Children.Add(new TextBlock { Text = info.Description, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush") });
            var state = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush("VermilionBrush") }; content.Children.Add(state);
            var check = new CheckBox { Content = content, IsChecked = _selectedMuseumSources.HasFlag(info.Source), HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, Margin = new(0, 8), Tag = info.Source };
            var host = new StackPanel(); host.Children.Add(check);
            if (info.NeedsKey)
            {
                var configure = new Button { Content = "Configura credenziali", Classes = { "editorial-link" }, Tag = info.Source, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
                configure.Click += (_, _) =>
                {
                    MobileCredentialsExpander.IsExpanded = true;
                    var field = info.Source switch { MuseumSources.Smithsonian => SmithsonianApiKeyBox, MuseumSources.Europeana => EuropeanaApiKeyBox, _ => HarvardApiKeyBox };
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => { field.BringIntoView(); field.Focus(); }, Avalonia.Threading.DispatcherPriority.Loaded);
                };
                host.Children.Add(configure);
            }
            check.PropertyChanged += (_, e) =>
            {
                if (e.Property != ToggleButton.IsCheckedProperty || _updatingMobileSources) return;
                if (info.Source == MuseumSources.ArchiveOrg) { _updatingMobileSources = true; ArchiveOrgCheck.IsChecked = check.IsChecked; _updatingMobileSources = false; }
                RefreshMobileSourceAvailability();
            };
            _museumChecks[info.Source] = check; _sourceRows[info.Source] = new(info, host, check, state); MuseumChecksPanel.Children.Add(host);
        }
        MobileSourceCategoryBox.ItemsSource = new[] { new MuseumSourceCategory(MuseumSourceGroup.All, "Tutte le fonti", _sourceRows.Count) }.Concat(
            new[] { (MuseumSourceGroup.Museums, "Musei"), (MuseumSourceGroup.Archives, "Archivi"), (MuseumSourceGroup.Catalogs, "Cataloghi"), (MuseumSourceGroup.Keys, "Con credenziali"), (MuseumSourceGroup.Inactive, "Non attive") }
            .Select(category => new MuseumSourceCategory(category.Item1, category.Item2, _sourceRows.Values.Count(row => row.Info.Group == category.Item1)))).ToList();
        MobileSourceCategoryBox.SelectedIndex = 0; _updatingMobileSources = false;
    }

    private bool IsDraftSourceSelectable(MuseumSourceInfo info) => info.CatalogAvailable && (info.Source switch
    {
        MuseumSources.Smithsonian => !string.IsNullOrWhiteSpace(SmithsonianApiKeyBox.Text),
        MuseumSources.Europeana => !string.IsNullOrWhiteSpace(EuropeanaApiKeyBox.Text),
        MuseumSources.Harvard => !string.IsNullOrWhiteSpace(HarvardApiKeyBox.Text),
        _ => true
    });
    private void RefreshMobileSourceAvailability()
    {
        foreach (var row in _sourceRows.Values)
        {
            var available = IsDraftSourceSelectable(row.Info);
            row.Check.IsEnabled = available || row.Check.IsChecked == true;
            row.State.Text = !row.Info.CatalogAvailable ? "Non attiva in ArtUro" : row.Info.NeedsKey ? (available ? "Credenziali inserite" : "Chiave da configurare") : row.Info.State;
        }
        FilterMobileSources();
    }
    private void OnMobileSourceSearchChanged(object? sender, TextChangedEventArgs e) => FilterMobileSources();
    private void OnMobileSourceCategoryChanged(object? sender, SelectionChangedEventArgs e) => FilterMobileSources();
    private void FilterMobileSources()
    {
        if (_sourceRows.Count == 0 || MobileSourceCategoryBox is null) return;
        var query = MobileSourceSearchBox.Text?.Trim() ?? "";
        var category = (MobileSourceCategoryBox.SelectedItem as MuseumSourceCategory)?.Group ?? MuseumSourceGroup.All;
        foreach (var row in _sourceRows.Values)
            row.Host.IsVisible = query.Length > 0 ? query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(term => (row.Info.Name + " " + row.Info.Description + " " + row.State.Text).Contains(term, StringComparison.CurrentCultureIgnoreCase)) : category == MuseumSourceGroup.All || row.Info.Group == category;
        var visible = _sourceRows.Values.Count(row => row.Host.IsVisible);
        MobileSourceCountText.Text = $"{_museumChecks.Values.Count(check => check.IsChecked == true)} selezionate · {visible} fonti visibili";
        NoMobileSourcesText.IsVisible = visible == 0;
        SelectAllMuseumsButton.IsEnabled = _sourceRows.Values.Any(row => row.Host.IsVisible && IsDraftSourceSelectable(row.Info));
        DeselectAllMuseumsButton.IsEnabled = _sourceRows.Values.Any(row => row.Host.IsVisible && row.Check.IsChecked == true);
    }
    private void OnSettingsPageClicked(object? sender, RoutedEventArgs e) { if (sender is Button { Tag: string page }) SetSettingsPage(page); }
    private void OnSettingsBackClicked(object? sender, RoutedEventArgs e) => SetSettingsPage("Home");
    private void SetSettingsPage(string page)
    {
        _settingsPage = page;
        SettingsHomePanel.IsVisible = page == "Home"; SettingsAppearancePanel.IsVisible = page == "Appearance";
        SettingsFoldersPanel.IsVisible = page == "Folders"; SettingsSourcesPanel.IsVisible = page == "Sources"; SettingsStoragePanel.IsVisible = page == "Storage";
        SettingsAccessibilityPanel.IsVisible = page == "Accessibility";
        SaveSettingsButton.IsVisible = page != "Accessibility";
        SettingsBackButton.IsVisible = page != "Home";
        SettingsPageTitle.Text = page switch
        {
            "Appearance" => "Aspetto", "Accessibility" => "Accessibilità", "Folders" => "Cartella download",
            "Sources" => "Fonti", "Storage" => "Spazio", _ => "Preferenze"
        };
        SettingsScrollViewer.ScrollToHome();
    }
    private void OnDownloadFolderTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (DownloadFolderSummary is null) return;
        var folder = DownloadFolderBox.Text?.Trim() ?? "";
        DownloadFolderSummary.Text = Collection.Services.CollectionPaths.IsProviderPath(folder) ? "Cartella esterna selezionata" : System.IO.Path.GetFileName(folder.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
    }
    private CheckBox[] Channels() => [WikimediaCheck, ArchiveOrgCheck, MuseumsCheck, OpenverseCheck, AuctionsCheck, FlickrPublicCheck];

    private void RefreshDownloads()
    {
        var state = Services.RepertorySyncManager.Instance.CurrentState;
        var items = DownloadQueueManager.Snapshot();
        var active = items.Count(item => item.Status is DownloadQueueStatus.Pending or DownloadQueueStatus.Downloading or DownloadQueueStatus.Paused);
        var scanning = state?.Phase == Services.RepertorySyncPhase.Phase1Fetching;
        DownloadsBadge.IsVisible = scanning || active > 0;
        DownloadsBadgeText.Text = scanning ? "…" : active > 99 ? "99+" : active.ToString();
        Avalonia.Automation.AutomationProperties.SetName(DownloadsButton, scanning ? "Coda dei download, scansione in corso" : active > 0 ? $"Coda dei download, {active} attivi" : "Coda dei download");
        if (!DownloadsOverlay.IsVisible) return;
        SyncPanel.IsVisible = state is not null;
        if (state is not null)
        {
            SyncStatusText.Text = state.StatusMessage;
            SyncFolderText.Text = "Archivio: " + System.IO.Path.GetFileName(state.TargetFolder.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
            SyncFolderText.IsVisible = Bounds.Height >= 500;
            SyncProgress.IsIndeterminate = state.Phase == Services.RepertorySyncPhase.Phase1Fetching; SyncProgress.Value = state.ProgressPercent;
            StopScanButton.IsVisible = state.Phase == Services.RepertorySyncPhase.Phase1Fetching;
            OpenCatalogButton.IsVisible = !string.IsNullOrEmpty(state.CatalogPath);
        }
        QueueSummaryText.Text = $"{active} attivi · {items.Count(item => item.Status == DownloadQueueStatus.Failed)} con errori · {items.Count(item => item.Status == DownloadQueueStatus.Completed)} completati";
        PauseDownloadsButton.Content = DownloadQueueManager.IsPaused ? "Riprendi" : "Pausa"; PauseDownloadsButton.IsEnabled = active > 0;
        RetryDownloadsButton.IsEnabled = items.Any(item => item.Status == DownloadQueueStatus.Failed);
        ClearCompletedDownloadsButton.IsEnabled = state?.Phase != Services.RepertorySyncPhase.Phase2Downloading && items.Any(item => item.Status == DownloadQueueStatus.Completed);
        var filtered = items.Where(item => QueueFilterBox.SelectedIndex switch { 1 => item.Status is DownloadQueueStatus.Pending or DownloadQueueStatus.Downloading or DownloadQueueStatus.Paused, 2 => item.Status == DownloadQueueStatus.Failed, 3 => item.Status == DownloadQueueStatus.Completed, _ => true }).ToList();
        var desired = new List<MobileDownloadRow>();
        foreach (var item in filtered.Take(_queueLimit))
        {
            if (!_mobileQueueById.TryGetValue(item.Id, out var row)) _mobileQueueById[item.Id] = row = new(item); else row.Update(item);
            desired.Add(row);
        }
        var existingIds = items.Select(item => item.Id).ToHashSet();
        foreach (var id in _mobileQueueById.Keys.Where(id => !existingIds.Contains(id)).ToArray()) _mobileQueueById.Remove(id);
        var desiredIds = desired.Select(row => row.Id).ToHashSet();
        for (var index = _mobileQueueRows.Count - 1; index >= 0; index--) if (!desiredIds.Contains(_mobileQueueRows[index].Id)) _mobileQueueRows.RemoveAt(index);
        for (var index = 0; index < desired.Count; index++)
        {
            if (index < _mobileQueueRows.Count && ReferenceEquals(_mobileQueueRows[index], desired[index])) continue;
            var old = _mobileQueueRows.IndexOf(desired[index]); if (old >= 0) _mobileQueueRows.Move(old, index); else _mobileQueueRows.Insert(index, desired[index]);
        }
        NoMobileDownloadsText.IsVisible = desired.Count == 0;
        MoreDownloadsButton.IsVisible = filtered.Count > _queueLimit;
        if (!string.IsNullOrEmpty(DownloadQueueManager.LastPersistenceError)) DownloadsStatusText.Text = DownloadQueueManager.LastPersistenceError;
    }
    private void OnMobileRetryItemClicked(object? sender, RoutedEventArgs e) { if (sender is Button { Tag: Guid id }) { DownloadQueueManager.RetryItem(id); RefreshDownloads(); } }
    private async void OnMobileOpenItemClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Guid id } || DownloadQueueManager.Get(id) is not { Status: DownloadQueueStatus.Completed } item) return;
        try
        {
            if (this.GetVisualAncestors().OfType<MobileContainerControl>().FirstOrDefault() is { } shell) { DownloadsOverlay.IsVisible = false; await shell.OpenCompletedDownloadAsync(item, this); }
        }
        catch (Exception ex) { DownloadsOverlay.IsVisible = true; DownloadsStatusText.Text = ex.Message; }
    }
}
