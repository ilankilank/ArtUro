using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace AtelierIndexDesktop.Controls;

public partial class ComicReaderDialog : UserControl
{
    public event Action? CloseRequested;
    private Avalonia.Media.Imaging.Bitmap? _pageBitmap;
    internal Func<string, CancellationToken, Task<Avalonia.Media.Imaging.Bitmap?>> PageLoader { get; set; } = ImageLoaderService.LoadReaderPageAsync;
    private readonly string _identifier;
    private readonly string _sourceUrl;
    private readonly string _albumTitle;
    private int _currentPage = 0;
    private int _totalPages = 48;
    private CancellationTokenSource? _pageCts;
    private Point? _touchStartPoint;
    private bool _isUpdatingSlider = false;

    public ComicReaderDialog()
    {
        InitializeComponent();
        _identifier = "";
        _sourceUrl = "";
        _albumTitle = "Lettore Albo";
    }

    internal ComicReaderDialog(Artwork artwork)
    {
        InitializeComponent();

        _albumTitle = artwork.Title;
        AlbumTitleText.Text = _albumTitle;
        _sourceUrl = !string.IsNullOrWhiteSpace(artwork.SourceUrl) ? artwork.SourceUrl : artwork.OriginalUrl;

        _identifier = ExtractIdentifier(artwork);

        // Configura controlli e gesture
        PageSlider.Minimum = 0;
        PageSlider.Maximum = _totalPages - 1;
        PageSlider.Value = 0;

        PageContainer.AddHandler(PointerPressedEvent, OnPagePointerPressed, handledEventsToo: true);
        PageContainer.AddHandler(PointerReleasedEvent, OnPagePointerReleased, handledEventsToo: true);
        KeyDown += OnWindowKeyDown;
        DetachedFromVisualTree += (_, _) => { _pageCts?.Cancel(); PageImage.Source = null; _pageBitmap?.Dispose(); _pageBitmap = null; };

        Loaded += async (_, _) =>
        {
            await FetchTotalPagesAsync();
            await LoadPageAsync(0);
        };
    }

    private static string ExtractIdentifier(Artwork artwork)
    {
        if (!string.IsNullOrWhiteSpace(artwork.DiscoverySources) && artwork.DiscoverySources.StartsWith("archive.org:"))
        {
            return artwork.DiscoverySources.Substring("archive.org:".Length).Trim();
        }

        if (!string.IsNullOrWhiteSpace(artwork.SourceUrl) && artwork.SourceUrl.Contains("archive.org/details/"))
        {
            var parts = artwork.SourceUrl.Split("/details/", StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1) return parts[1].Split('?')[0].Trim('/');
        }

        if (!string.IsNullOrWhiteSpace(artwork.OriginalUrl) && artwork.OriginalUrl.Contains("archive.org/download/"))
        {
            var parts = artwork.OriginalUrl.Split("/download/", StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length > 1) return parts[1].Split('/')[0].Trim();
        }

        return string.Empty;
    }

    private async Task FetchTotalPagesAsync()
    {
        if (string.IsNullOrWhiteSpace(_identifier)) return;

        try
        {
            using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("ArtUro-Reader/2.6.0");
            var json = await client.GetStringAsync($"https://archive.org/metadata/{Uri.EscapeDataString(_identifier)}/metadata/imagecount");
            if (int.TryParse(json?.Trim().Trim('"'), out var count) && count > 1)
            {
                _totalPages = Math.Min(300, count);
                Dispatcher.UIThread.Post(() =>
                {
                    _isUpdatingSlider = true;
                    PageSlider.Maximum = _totalPages - 1;
                    UpdateIndicator();
                    _isUpdatingSlider = false;
                });
            }
        }
        catch { }
    }

    private async Task LoadPageAsync(int pageIndex)
    {
        pageIndex = Math.Clamp(pageIndex, 0, _totalPages - 1);
        _currentPage = pageIndex;

        UpdateIndicator();

        _isUpdatingSlider = true;
        PageSlider.Value = pageIndex;
        _isUpdatingSlider = false;

        _pageCts?.Cancel();
        _pageCts = new CancellationTokenSource();
        var token = _pageCts.Token;

        LoadingProgressBar.IsVisible = true;

        var pageUrl = $"https://archive.org/download/{_identifier}/page/n{pageIndex}.jpg";

        PageImage.Source = null;
        _pageBitmap?.Dispose(); _pageBitmap = null;
        try
        {
            var bitmap = await PageLoader(pageUrl, token);
            if (token.IsCancellationRequested) { bitmap?.Dispose(); return; }
            if (bitmap is null) PageIndicatorText.Text = $"Tavola {pageIndex + 1}: immagine non disponibile. Riprovare o aprire Archive.org.";
            else { _pageBitmap = bitmap; PageImage.Source = bitmap; ImageScrollViewer.Offset = new Vector(0, 0); }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) PageIndicatorText.Text = $"Pagina non disponibile: {ex.Message}";
        }
        finally
        {
            if (!token.IsCancellationRequested) LoadingProgressBar.IsVisible = false;
        }
    }

    private void UpdateIndicator()
    {
        PageIndicatorText.Text = $"Tavola {_currentPage + 1} di {_totalPages}";
    }

    private async void OnPrevPageClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_currentPage > 0)
        {
            await LoadPageAsync(_currentPage - 1);
        }
    }

    private async void OnNextPageClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_currentPage < _totalPages - 1)
        {
            await LoadPageAsync(_currentPage + 1);
        }
    }

    private async void OnPageSliderValueChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_isUpdatingSlider) return;
        var targetPage = (int)Math.Round(e.NewValue);
        if (targetPage != _currentPage)
        {
            await LoadPageAsync(targetPage);
        }
    }

    private void OnPagePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(PageContainer);
        if (point.Properties.IsLeftButtonPressed)
        {
            _touchStartPoint = point.Position;
        }
    }

    private async void OnPagePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_touchStartPoint is null) return;

        var endPoint = e.GetPosition(PageContainer);
        var deltaX = endPoint.X - _touchStartPoint.Value.X;
        var deltaY = endPoint.Y - _touchStartPoint.Value.Y;
        _touchStartPoint = null;

        // Riconoscimento Swipe Orizzontale (minimo 50px e prevalenza orizzontale)
        if (Math.Abs(deltaX) > 50 && Math.Abs(deltaX) > Math.Abs(deltaY) * 1.3)
        {
            if (deltaX < 0)
            {
                // Swipe Sinistra: Pagina Successiva
                if (_currentPage < _totalPages - 1) await LoadPageAsync(_currentPage + 1);
            }
            else
            {
                // Swipe Destra: Pagina Precedente
                if (_currentPage > 0) await LoadPageAsync(_currentPage - 1);
            }
        }
    }

    private async void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left:
            case Key.PageUp:
                if (_currentPage > 0) await LoadPageAsync(_currentPage - 1);
                e.Handled = true;
                break;

            case Key.Right:
            case Key.PageDown:
            case Key.Space:
                if (_currentPage < _totalPages - 1) await LoadPageAsync(_currentPage + 1);
                e.Handled = true;
                break;

            case Key.Home:
                await LoadPageAsync(0);
                e.Handled = true;
                break;

            case Key.End:
                await LoadPageAsync(_totalPages - 1);
                e.Handled = true;
                break;

            case Key.Escape:
                CloseRequested?.Invoke();
                e.Handled = true;
                break;
        }
    }

    private void OnOpenArchiveClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_sourceUrl))
        {
            PlatformLauncher.OpenUrl(_sourceUrl);
        }
    }

    private void OnCloseClicked(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => CloseRequested?.Invoke();
}
