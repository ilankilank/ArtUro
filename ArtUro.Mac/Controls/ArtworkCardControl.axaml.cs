using Avalonia.VisualTree;
using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using Avalonia.Threading;
using AtelierIndexDesktop.Services;

namespace AtelierIndexDesktop.Controls;

public partial class ArtworkCardControl : UserControl
{
    private readonly Artwork _artwork;
    private readonly Func<string> _getDownloadFolder;
    private readonly Action<string> _updateStatus;
    private readonly CancellationTokenSource _imageCts = new();
    private readonly bool _isComicAlbum;

    internal Artwork Artwork => _artwork;

    public ArtworkCardControl()
    {
        InitializeComponent();
        _artwork = new Artwork(0, "Esempio", "Autore", "", "", "", 0, 0, 0, "", "", 90);
        _getDownloadFolder = () => "";
        _updateStatus = _ => { };
    }

    internal ArtworkCardControl(Artwork artwork, Func<string> getDownloadFolder, Action<string> updateStatus)
    {
        InitializeComponent();
        _artwork = artwork;
        _getDownloadFolder = getDownloadFolder;
        _updateStatus = updateStatus;

        TitleText.Text = string.IsNullOrWhiteSpace(artwork.Title) ? "Senza titolo" : artwork.Title;
        ToolTip.SetTip(TitleText, artwork.Title);

        ArtistText.Text = string.IsNullOrWhiteSpace(artwork.Artist) ? "Autore non specificato" : artwork.Artist;
        ProviderBadge.Text = artwork.Provider;

        LicenseBadge.Text = string.IsNullOrWhiteSpace(artwork.License) ? artwork.AccessLabel : artwork.License;
        ToolTip.SetTip(LicenseBadge, $"{artwork.License} — {artwork.RightsNote}");

        _isComicAlbum = artwork.Kind == "Albo" || artwork.Provider.Contains("Archive.org");

        if (_isComicAlbum)
        {
            if (artwork.Width > 0 && artwork.Height > 0)
            {
                ResolutionBadge.Text = $"{artwork.Width:N0} × {artwork.Height:N0} · Copertina HD";
            }
            else
            {
                ResolutionBadge.Text = "Copertina HD · Albo";
            }

            OpenSourceButtonText.Text = "Leggi albo ↗";
            ToolTip.SetTip(OpenSourceButton, "Leggi o sfoglia l'albo completo su Internet Archive");
        }
        else
        {
            if (artwork.Width > 0 && artwork.Height > 0)
            {
                ResolutionBadge.Text = $"{artwork.Width:N0} × {artwork.Height:N0} ({artwork.Megapixels:0.0} MP)";
            }
            else
            {
                ResolutionBadge.Text = "Risoluzione non nota";
            }
        }

        if (!_artwork.CanDownload)
        {
            DownloadButton.IsEnabled = false;
            DownloadButton.Opacity = 0.55;
            DownloadButtonLabel.Text = _artwork.AccessLabel;
            if (_isComicAlbum)
            {
                DownloadButton.IsEnabled = true;
                DownloadButton.Opacity = 1.0;
                DownloadButtonLabel.Text = "Sfoglia albo ↗";
                DownloadButton.Click += (_, _) => OpenSourceUrl();
            }
        }
        else
        {
            DownloadButton.Click += (_, _) => OnDownloadButtonClicked();
        }

        OpenSourceButton.Click += (_, _) => OpenSourceUrl();

        Loaded += (_, _) =>
        {
            LoadThumbnail();
            UpdateDownloadButtonState();
            UpdateRepertoryStatus();
            UpdateCurationBadge();
            DownloadQueueManager.QueueChanged += OnQueueChanged;
        };

        Unloaded += (_, _) =>
        {
            DownloadQueueManager.QueueChanged -= OnQueueChanged;
            _imageCts.Cancel();
        };
    }

    private void OnQueueChanged(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() =>
        {
            UpdateDownloadButtonState();
            UpdateRepertoryStatus();
        });
    }

    public void UpdateRepertoryStatus()
    {
        if (RepertorySyncManager.Instance.TryGetItemStatus(_artwork, out var category, out var reason))
        {
            if (category == SyncItemCategory.AlreadyPresent)
            {
                CollectionStatusBorder.IsVisible = true;
                CollectionStatusBadge.Text = "✓ In Raccolta";
                if (this.TryFindResource("TextMutedBrush", out var mutedBrush) && mutedBrush is Avalonia.Media.IBrush mb)
                    CollectionStatusBadge.Foreground = mb;
                if (this.TryFindResource("SageBrush", out var sageBrush) && sageBrush is Avalonia.Media.IBrush sb)
                    CollectionStatusBorder.Background = sb;
                ToolTip.SetTip(CollectionStatusBorder, reason);
            }
            else if (category == SyncItemCategory.UpgradeHd)
            {
                CollectionStatusBorder.IsVisible = true;
                CollectionStatusBadge.Text = "⬆️ Upgrade HD";
                if (this.TryFindResource("VermilionBrush", out var vermilionBrush) && vermilionBrush is Avalonia.Media.IBrush vb)
                    CollectionStatusBadge.Foreground = vb;
                if (this.TryFindResource("PrimarySubtleBrush", out var subtleBrush) && subtleBrush is Avalonia.Media.IBrush psb)
                    CollectionStatusBorder.Background = psb;
                ToolTip.SetTip(CollectionStatusBorder, reason);
            }
            else
            {
                CollectionStatusBorder.IsVisible = false;
            }
        }
        else
        {
            CollectionStatusBorder.IsVisible = false;
        }
    }

    public void UpdateCurationBadge()
    {
        var category = ArtworkCurationClassifier.Classify(_artwork.Title, _artwork.Provider);
        if (category == ArtworkCurationCategory.StudyOrSketch)
        {
            CurationStatusBorder.IsVisible = true;
            CurationStatusBadge.Text = "✏️ Studio/Schizzo";
            if (this.TryFindResource("TextMutedBrush", out var mb) && mb is Avalonia.Media.IBrush b)
                CurationStatusBadge.Foreground = b;
            ToolTip.SetTip(CurationStatusBorder, "Studio preparatorio, schizzo o bozzetto dell'artista");
        }
        else if (category == ArtworkCurationCategory.DocumentaryPhoto)
        {
            CurationStatusBorder.IsVisible = true;
            CurationStatusBadge.Text = "📷 Da vagliare";
            if (this.TryFindResource("VermilionBrush", out var vb) && vb is Avalonia.Media.IBrush b)
                CurationStatusBadge.Foreground = b;
            ToolTip.SetTip(CurationStatusBorder, "Fotografia documentaria, ritratto dell'autore o materiale d'archivio");
        }
        else
        {
            CurationStatusBorder.IsVisible = false;
        }
    }

    private void UpdateDownloadButtonState()
    {
        if (!_artwork.CanDownload) return;

        var snapshot = DownloadQueueManager.Snapshot();
        var item = snapshot.FirstOrDefault(i =>
            !string.IsNullOrWhiteSpace(i.OriginalUrl) &&
            string.Equals(i.OriginalUrl, _artwork.OriginalUrl, StringComparison.OrdinalIgnoreCase));

        if (item is null)
        {
            DownloadButton.IsEnabled = true;
            DownloadButton.Opacity = 1.0;
            DownloadButtonLabel.Text = _isComicAlbum ? "Scarica copertina HD" : "Scarica originale";
            ToolTip.SetTip(DownloadButton, "Scarica l'immagine master sul disco locale");
            return;
        }

        switch (item.Status)
        {
            case DownloadQueueStatus.Completed:
                DownloadButton.IsEnabled = true;
                DownloadButton.Opacity = 1.0;
                DownloadButtonLabel.Text = "Completato ✓";
                ToolTip.SetTip(DownloadButton, $"Download completato.\nFile: {item.Destination}\nClicca per aprire nella Raccolta, con zoom e trascinamento.");
                break;

            case DownloadQueueStatus.Downloading:
                DownloadButton.IsEnabled = false;
                DownloadButton.Opacity = 0.7;
                var pct = item.ProgressPercent;
                DownloadButtonLabel.Text = pct.HasValue ? $"In download {pct}%…" : "In download…";
                ToolTip.SetTip(DownloadButton, "Download in corso…");
                break;

            case DownloadQueueStatus.Pending:
                DownloadButton.IsEnabled = false;
                DownloadButton.Opacity = 0.7;
                DownloadButtonLabel.Text = "In coda…";
                ToolTip.SetTip(DownloadButton, "In attesa nella coda di download…");
                break;

            case DownloadQueueStatus.Failed:
                DownloadButton.IsEnabled = true;
                DownloadButton.Opacity = 1.0;
                DownloadButtonLabel.Text = "Riprova scaricamento";
                ToolTip.SetTip(DownloadButton, $"Scaricamento non riuscito: {item.Error}\nClicca per riprovare.");
                break;

            case DownloadQueueStatus.Paused:
                DownloadButton.IsEnabled = false;
                DownloadButton.Opacity = 0.7;
                DownloadButtonLabel.Text = "In pausa";
                ToolTip.SetTip(DownloadButton, "Download temporaneamente in pausa.");
                break;
        }
    }

    private async void OnDownloadButtonClicked()
    {
        if (!_artwork.CanDownload) return;

        var snapshot = DownloadQueueManager.Snapshot();
        var item = snapshot.FirstOrDefault(i =>
            !string.IsNullOrWhiteSpace(i.OriginalUrl) &&
            string.Equals(i.OriginalUrl, _artwork.OriginalUrl, StringComparison.OrdinalIgnoreCase));

        if (item is { Status: DownloadQueueStatus.Completed })
        {
            try
            {
                if (this.GetVisualAncestors().OfType<MobileContainerControl>().FirstOrDefault() is { } mobile)
                    await mobile.OpenCompletedDownloadAsync(item, this);
#if !ANDROID && !IOS
                else if (TopLevel.GetTopLevel(this) is MainWindow mainWindow)
                    await mainWindow.OpenCompletedDownloadAsync(item);
#endif
                else
                {
                    _updateStatus("Apri la Raccolta per visualizzare l’immagine scaricata.");
                    return;
                }
                _updateStatus($"Immagine aperta nella Raccolta: {item.Title}");
            }
            catch (Exception ex)
            {
                _updateStatus($"Impossibile aprire l’immagine nella Raccolta: {ex.Message}");
            }
            return;
        }

        var destinationDir = _getDownloadFolder();
        if (string.IsNullOrWhiteSpace(destinationDir))
        {
            destinationDir = SettingsStore.ResolveDefaultDownloadFolder();
        }

        try
        {
            if (!Collection.Services.CollectionPaths.IsProviderPath(destinationDir)) Directory.CreateDirectory(destinationDir);
            DownloadQueueManager.Enqueue(_artwork, destinationDir);
            _updateStatus($"Aggiunta alla coda di download: {_artwork.Title}");
            UpdateDownloadButtonState();
        }
        catch (Exception ex)
        {
            _updateStatus($"Errore avvio download: {ex.Message}");
        }
    }

    private void OpenSourceUrl()
    {
        if (_isComicAlbum)
        {
            try
            {
                var dialog = new ComicReaderDialog(_artwork);
                if (this.GetVisualAncestors().OfType<MobileContainerControl>().FirstOrDefault() is { } mobile)
                    mobile.ShowOverlay(dialog);
                else if (VisualRoot is Window parentWindow)
                {
                    var window = new Window
                    {
                        Title = "Lettore Albo — ArtUro",
                        Width = 960,
                        Height = 800,
                        MinWidth = 360,
                        MinHeight = 480,
                        Content = dialog,
                        WindowStartupLocation = WindowStartupLocation.CenterOwner
                    };
                    dialog.CloseRequested += window.Close;
                    window.Show(parentWindow);
                }
                else { PlatformLauncher.OpenUrl(_artwork.SourceUrl); }
                return;
            }
            catch { }
        }

        var target = !string.IsNullOrWhiteSpace(_artwork.SourceUrl) ? _artwork.SourceUrl : _artwork.OriginalUrl;
        if (string.IsNullOrWhiteSpace(target)) return;
        PlatformLauncher.OpenUrl(target);
    }

    private async void LoadThumbnail()
    {
        var url = !string.IsNullOrWhiteSpace(_artwork.PreviewUrl) ? _artwork.PreviewUrl : _artwork.OriginalUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            PlaceholderText.Text = "Nessuna anteprima";
            return;
        }

        try
        {
            var bitmap = await ImageLoaderService.LoadImageAsync(url, _imageCts.Token);
            if (bitmap is not null && !_imageCts.IsCancellationRequested)
            {
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    ThumbnailImage.Source = bitmap;
                    PlaceholderText.IsVisible = false;
                });
            }
            else
            {
                PlaceholderText.Text = "Anteprima non disponibile";
            }
        }
        catch
        {
            PlaceholderText.Text = "Errore anteprima";
        }
    }
}
