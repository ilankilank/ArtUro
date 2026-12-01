using AtelierIndexDesktop.Services;
using AtelierIndexDesktop.Themes;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Button = Avalonia.Controls.Button;

namespace AtelierIndexDesktop.Controls;

public partial class MobileSearchControl
{
    private TaskCompletionSource<ArtistIdentity>? _artistChoice;
    internal async Task<ArtistIdentity> ChooseArtistAsync(string artist, List<ArtistIdentity> identities, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var exact = identities.Where(c => HybridCommonsClient.IsExactIdentityMatch(artist, c)).ToList();
        if (exact.Count == 1) return exact[0];
        if (identities.Count <= 1) return identities.FirstOrDefault() ?? new ArtistIdentity(string.Empty, artist, "identità Wikidata non trovata", []);
        var choice = new TaskCompletionSource<ArtistIdentity>();
        _artistChoice = choice;
        ArtistChoicesPanel.Children.Clear();
        foreach (var identity in identities)
        {
            var button = new Button
            {
                Classes = { "secondary" },
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                Content = new TextBlock { Text = identity.Label + "\n" + identity.Description, TextWrapping = TextWrapping.Wrap }
            };
            button.Click += (_, _) => choice.TrySetResult(identity);
            ArtistChoicesPanel.Children.Add(button);
        }
        ArtistChoiceOverlay.IsVisible = true;
        using var registration = token.Register(() => Dispatcher.UIThread.Post(() => choice.TrySetCanceled(token)));
        try { return await choice.Task; }
        finally
        {
            if (ReferenceEquals(_artistChoice, choice)) { ArtistChoiceOverlay.IsVisible = false; _artistChoice = null; }
        }
    }
    private void OnCancelArtistChoiceClicked(object? sender, RoutedEventArgs e) => _artistChoice?.TrySetCanceled();
    private sealed record ThemeChoice(string Key, string Label)
    {
        public override string ToString() => Label;
    }
    private bool _refreshingThemes;
    private bool _mobileAttached;
    private volatile bool _mobilePageActive = true;
    private bool _completeSearch;
    private int _queueLimit = 30;
    private int _downloadRefreshQueued;

    internal void SetMobilePageActive(bool active)
    {
        _mobilePageActive = active;
        if (active && _mobileAttached) RefreshDownloads();
    }

    private void InitializeMobileFeatures()
    {
        RefreshThemes();
        SizeChanged += (_, _) => { if (DownloadsOverlay.IsVisible) RefreshDownloads(); };
        AttachedToVisualTree += (_, _) =>
        {
            _mobileAttached = true;
            CustomThemeStore.ThemesChanged += OnThemesChanged;
            AvaloniaThemeManager.ThemeChanged += OnAppearanceChanged;
            RepertorySyncManager.Instance.ProgressChanged += OnSyncProgressChanged;
            DownloadQueueManager.QueueChanged += OnQueueChanged;
            RefreshThemes(); RefreshDownloads();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _mobileAttached = false;
            CustomThemeStore.ThemesChanged -= OnThemesChanged;
            AvaloniaThemeManager.ThemeChanged -= OnAppearanceChanged;
            RepertorySyncManager.Instance.ProgressChanged -= OnSyncProgressChanged;
            DownloadQueueManager.QueueChanged -= OnQueueChanged;
        };
    }

    private void OnThemesChanged() => Dispatcher.UIThread.Post(() => { if (_mobileAttached) RefreshThemes(); });
    private void OnAppearanceChanged(AppThemeMode _) => RefreshThemes();
    private void RefreshThemes()
    {
        _refreshingThemes = true;
        try
        {
            var choices = new List<ThemeChoice> { new("Amaranto", "Amaranto"), new("Ottanio", "Ottanio") };
            choices.AddRange(CustomThemeStore.GetAll().Select(t => new ThemeChoice("custom:" + t.Id, t.Name)));
            var key = AvaloniaThemeManager.CurrentMode == AppThemeMode.Custom
                ? "custom:" + AvaloniaThemeManager.CurrentCustomTheme?.Id : AvaloniaThemeManager.CurrentMode.ToString();
            MobileThemeBox.ItemsSource = choices;
            MobileThemeBox.SelectedItem = choices.FirstOrDefault(t => t.Key == key) ?? choices[0];
            DeleteThemeButton.IsVisible = key.StartsWith("custom:");
            DeleteThemeButton.Content = "Elimina tema personalizzato";
        }
        finally { _refreshingThemes = false; }
    }
    private void OnMobileThemeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_refreshingThemes || MobileThemeBox?.SelectedItem is not ThemeChoice choice) return;
        try { MobileThemePreferences.Apply(choice.Key); ThemeStatusText.Text = "Tema applicato e salvato."; }
        catch (Exception ex) { ThemeStatusText.Text = "Impossibile salvare il tema: " + ex.Message; }
    }
    private void OnDeleteThemeClicked(object? sender, RoutedEventArgs e)
    {
        if (MobileThemeBox.SelectedItem is not ThemeChoice choice || !choice.Key.StartsWith("custom:")) return;
        if (DeleteThemeButton.Content as string != "Conferma eliminazione")
        { DeleteThemeButton.Content = "Conferma eliminazione"; return; }
        try
        {
            MobileThemePreferences.Apply("Amaranto");
            CustomThemeStore.Delete(choice.Key[7..]); RefreshThemes();
            ThemeStatusText.Text = "Tema eliminato. L’opera è conservata nella Raccolta.";
        }
        catch (Exception ex) { ThemeStatusText.Text = ex.Message; }
    }

    private void OnSyncProgressChanged(object? sender, RepertoryProgressState e) => ScheduleDownloadRefresh();
    private void OnQueueChanged(object? sender, EventArgs e) => ScheduleDownloadRefresh();
    private void ScheduleDownloadRefresh()
    {
        if (!_mobilePageActive) return;
        if (Interlocked.Exchange(ref _downloadRefreshQueued, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _downloadRefreshQueued, 0);
            if (_mobileAttached && _mobilePageActive) RefreshDownloads();
        });
    }

    private void OnOpenDownloadsClicked(object? sender, RoutedEventArgs e)
    { DownloadsOverlay.IsVisible = true; RefreshDownloads(); }
    private void OnCloseDownloadsClicked(object? sender, RoutedEventArgs e) => DownloadsOverlay.IsVisible = false;
    private void OnQueueFilterChanged(object? sender, SelectionChangedEventArgs e)
    { _queueLimit = 30; if (QueueItemsPanel is not null) RefreshDownloads(); }
    private void OnMoreDownloadsClicked(object? sender, RoutedEventArgs e) { _queueLimit += 30; RefreshDownloads(); }
    private void OnStopScanClicked(object? sender, RoutedEventArgs e)
    {
        if (_completeSearch) StopSearch();
        if (RepertorySyncManager.Instance.CurrentState?.Phase == RepertorySyncPhase.Phase1Fetching)
            RepertorySyncManager.Instance.Cancel();
        RefreshDownloads();
    }
    private void OnPauseDownloadsClicked(object? sender, RoutedEventArgs e)
    {
        if (DownloadQueueManager.IsPaused) RepertorySyncManager.Instance.Resume();
        else RepertorySyncManager.Instance.Pause();
        RefreshDownloads();
    }
    private void OnRetryDownloadsClicked(object? sender, RoutedEventArgs e)
    { DownloadManageButton.Flyout?.Hide(); DownloadQueueManager.RetryFailed(); RefreshDownloads(); }
    private void OnClearDownloadsClicked(object? sender, RoutedEventArgs e)
    {
        // The sync service uses completed queue entries to finish its count and catalog.
        if (RepertorySyncManager.Instance.CurrentState?.Phase == RepertorySyncPhase.Phase2Downloading) return;
        DownloadManageButton.Flyout?.Hide(); DownloadQueueManager.ClearCompleted(); RefreshDownloads();
    }
    private void OnOpenCatalogClicked(object? sender, RoutedEventArgs e)
    {
        var path = RepertorySyncManager.Instance.CurrentState?.CatalogPath;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        { DownloadsStatusText.Text = "Il catalogo non è ancora disponibile."; return; }
        if (this.GetVisualAncestors().OfType<MobileContainerControl>().FirstOrDefault() is { } shell)
        { DownloadsOverlay.IsVisible = false; shell.OpenCatalog(path, this); }
    }
}
