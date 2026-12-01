using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Persistence;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Button = Avalonia.Controls.Button;

namespace AtelierIndexDesktop.Collection.UI;

public partial class CollectionImageViewer : UserControl
{
    private static readonly SemaphoreSlim DecodeSlot = new(1, 1);
    private CancellationTokenSource? _loadCancellation;
    private Bitmap? _bitmap;
    private CollectionItem? _currentItem;
    internal Func<string, string?>? NoteContentProvider { get; set; }
    public event Action<string, string>? NoteSaved;
    internal CollectionImageNoteWindow? ActiveNoteWindow { get; private set; }
    public event Action? CloseRequested;
    public event Action? PreviousRequested;
    public event Action? NextRequested;
    internal Bitmap? LoadedImage => _bitmap;
    internal CollectionItem? VisibleArtwork => IsEffectivelyVisible && _bitmap is not null && _currentItem is { } item
        ? FindCollectionItem(item)
        : null;

    private bool _mobile, _annotating;
    private int _index = -1, _count;
    internal void SetAnnotating(bool value)
    {
        if (_annotating == value) return;
        _annotating = value;
        SetNavigation(_index, _count);
    }
    private Action? _annotate;

    internal void ConfigureMobile(Action? annotate)
    {
        _mobile = true;
        _annotate = annotate;
        NoteLabel.Text = "Annota";
        ViewerLayout.RowDefinitions[0].Height = GridLength.Auto;
        foreach (var button in ViewerToolbar.GetVisualDescendants().OfType<Button>())
        {
            button.Height = button.MinHeight = 48;
            button.MinWidth = 48;
            button.FontSize = 15;
        }
        var instructions = "Scorri per sfogliare. Allarga due dita per ingrandire, poi trascina il dettaglio.";
        ToolTip.SetTip(ImageViewport, instructions);
        Avalonia.Automation.AutomationProperties.SetName(ImageViewport, instructions);
        ImageViewport.SwipeRequested += direction =>
        {
            if (direction > 0 && BtnNextImage.IsEnabled) NextRequested?.Invoke();
            if (direction < 0 && BtnPrevImage.IsEnabled) PreviousRequested?.Invoke();
        };
        ArrangeToolbar();
    }

    public CollectionImageViewer()
    {
        InitializeComponent();
        SetNavigation(-1, 0);
        AddHandler(KeyDownEvent, OnViewerKeyDown, RoutingStrategies.Tunnel);
        ImageViewport.ViewChanged += UpdateZoomControls;
        SizeChanged += (_, _) => ArrangeToolbar();
        AttachedToVisualTree += (_, _) => NoteButton.IsVisible = _mobile ? _annotate is not null : TopLevel.GetTopLevel(this) is Window;
        DetachedFromVisualTree += (_, _) => Clear();
        UpdateZoomControls();
    }

    internal async Task OpenAsync(CollectionItem item)
    {
        Clear();
        _currentItem = item;
        NoteButton.IsEnabled = true;
        ImageTitle.Text = _mobile && !string.IsNullOrWhiteSpace(item.Artist) ? $"{item.DisplayTitle} · {item.Artist}" : item.DisplayTitle;
        ToolTip.SetTip(ImageTitle, $"{item.DisplayTitle} — {item.DisplayArtist}");
        LoadingPanel.IsVisible = true;
        LoadingBar.IsVisible = true;
        ImageStatus.Text = "Caricamento immagine…";
        CloseViewerButton.Focus();
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(_currentItem, item) && IsEffectivelyVisible && !IsKeyboardFocusWithin && ActiveNoteWindow is null)
                CloseViewerButton.Focus();
        }, DispatcherPriority.Loaded);
        var request = new CancellationTokenSource();
        _loadCancellation = request;
        var token = request.Token;
        try
        {
            var path = item.PreferredAssetPath;
            if (string.IsNullOrWhiteSpace(path)) throw new FileNotFoundException();
            // Load the original, not the gallery's 320-pixel thumbnail. Decode off the UI
            // thread and serialize decodes so rapid selection doesn't exhaust memory.
            var bitmap = await Task.Run(async () =>
            {
                await DecodeSlot.WaitAsync(token);
                try
                {
                    using var stream = await MappedStorage.OpenReadAsync(path, token);
                    token.ThrowIfCancellationRequested();
                    return new Bitmap(stream);
                }
                finally { DecodeSlot.Release(); }
            }, token);
            if (token.IsCancellationRequested || !ReferenceEquals(_loadCancellation, request))
            {
                bitmap.Dispose();
                return;
            }
            _bitmap = bitmap;
            ImageViewport.SetImage(bitmap);
            LoadingPanel.IsVisible = false;
            if (!_annotating && IsKeyboardFocusWithin) ImageViewport.Focus();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (!ReferenceEquals(_loadCancellation, request)) return;
            ImageStatus.Text = ex is OutOfMemoryException
                ? "Memoria insufficiente per aprire questa immagine."
                : "Immagine non disponibile: il file è mancante, non accessibile o in un formato non supportato.";
            LoadingBar.IsVisible = false;
        }
        finally
        {
            if (ReferenceEquals(_loadCancellation, request)) _loadCancellation = null;
            request.Dispose();
        }
    }

    internal void Clear()
    {
        _currentItem = null;
        NoteButton.IsEnabled = false;
        _loadCancellation?.Cancel();
        _loadCancellation = null;
        ImageViewport.SetImage(null);
        _bitmap?.Dispose();
        _bitmap = null;
        LoadingPanel.IsVisible = false;
        UpdateZoomControls();
    }

    private void UpdateZoomControls()
    {
        var ready = _bitmap is not null;
        ZoomLabel.Text = ready ? $"{ImageViewport.Zoom * 100:0.#}%" : "—";
        ZoomInButton.IsEnabled = ready && ImageViewport.Zoom < ImageViewport.MaximumZoom;
        ZoomOutButton.IsEnabled = ready && ImageViewport.Zoom > ImageViewport.MinimumZoom;
        FitButton.IsEnabled = ActualSizeButton.IsEnabled = ready;
        ZoomMenuButton.IsEnabled = ready;
    }

    internal void SetMobileHeaderControls(Control? guide, Control? layoutControls, Control? settings)
    {
        ViewerGuideSlot.Content = guide;
        ViewerGuideSlot.IsVisible = guide is not null;
        ViewerLayoutSlot.Content = layoutControls;
        ViewerLayoutSlot.IsVisible = layoutControls is not null;
        ViewerSettingsSlot.Content = settings;
        ViewerSettingsSlot.IsVisible = settings is not null;
        ArrangeToolbar();
    }

    private void ArrangeToolbar()
    {
        // Keep one row; the zoom menu retains all commands on narrow panes.
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        NoteLabel.IsVisible = !_mobile || Bounds.Width >= 360;
        var zoomWidth = _mobile ? (ViewerLayoutSlot.IsVisible ? 960 : 800) : 640;
        var inlineTitle = !_mobile || Bounds.Width >= zoomWidth;
        Grid.SetRow(ImageTitle, inlineTitle ? 0 : 1);
        Grid.SetColumn(ImageTitle, inlineTitle ? 1 : 0);
        Grid.SetColumnSpan(ImageTitle, inlineTitle ? 1 : 3);
        var moveFocus = Bounds.Width < zoomWidth && focused?.GetVisualAncestors().Contains(ZoomActions) == true;
        ZoomActions.IsVisible = Bounds.Width >= zoomWidth;
        ZoomMenuButton.IsVisible = !ZoomActions.IsVisible;
        ImageIndexText.IsVisible = _mobile
            ? !ViewerSettingsSlot.IsVisible || Bounds.Width >= 368
            : Bounds.Width >= 430;
        if (moveFocus) ImageViewport.Focus();
    }

    private void OnZoomMenuClicked(object? sender, RoutedEventArgs e) => ZoomMenuButton.ContextMenu?.Open(ZoomMenuButton);

    private static CollectionItem? FindCollectionItem(CollectionItem item) =>
        CollectionDatabase.Instance.GetItem(item.Id)
        ?? (item.PreferredAssetPath is { } path ? CollectionDatabase.Instance.GetItemByFilePath(path) : null);

    private async void OnNoteClicked(object? sender, RoutedEventArgs e)
    {
        if (_mobile) { _annotate?.Invoke(); return; }
        if (_currentItem is not { } item || ActiveNoteWindow is not null || TopLevel.GetTopLevel(this) is not Window owner) return;
        var linkedItem = FindCollectionItem(item) ?? item;
        var dialog = new CollectionImageNoteWindow(linkedItem, NoteContentProvider?.Invoke(linkedItem.Id));
        dialog.Width = Math.Max(300, Math.Min(560, owner.Bounds.Width - 32));
        dialog.Height = Math.Max(320, Math.Min(470, owner.Bounds.Height - 48));
        dialog.NoteSaved += (id, notes) => NoteSaved?.Invoke(id, notes);
        ActiveNoteWindow = dialog;
        try { await dialog.ShowDialog(owner); }
        finally
        {
            ActiveNoteWindow = null;
            if (_currentItem?.Id == item.Id) NoteButton.Focus();
        }
    }

    public void SetNavigation(int currentIndex, int totalCount)
    {
        _index = currentIndex;
        _count = totalCount;
        if (totalCount > 0 && currentIndex >= 0)
        {
            ImageIndexText.Text = _mobile ? $"{currentIndex + 1} di {totalCount}" : $"{currentIndex + 1} / {totalCount}";
            BtnPrevImage.IsEnabled = !_annotating && currentIndex > 0;
            BtnNextImage.IsEnabled = !_annotating && currentIndex < totalCount - 1;
        }
        else
        {
            ImageIndexText.Text = "—";
            BtnPrevImage.IsEnabled = false;
            BtnNextImage.IsEnabled = false;
        }
    }

    private void OnPrevImageClicked(object? sender, RoutedEventArgs e) => PreviousRequested?.Invoke();
    private void OnNextImageClicked(object? sender, RoutedEventArgs e) => NextRequested?.Invoke();

    private void OnCloseClicked(object? sender, RoutedEventArgs e) => CloseRequested?.Invoke();
    private void OnZoomInClicked(object? sender, RoutedEventArgs e) => ImageViewport.ZoomBy(1.2);
    private void OnZoomOutClicked(object? sender, RoutedEventArgs e) => ImageViewport.ZoomBy(1 / 1.2);
    private void OnFitClicked(object? sender, RoutedEventArgs e) => ImageViewport.Fit();
    private void OnActualSizeClicked(object? sender, RoutedEventArgs e) => ImageViewport.ActualSize();

    private void OnViewerKeyDown(object? sender, KeyEventArgs e)
    {
        if (ViewerLayoutSlot.IsKeyboardFocusWithin || ViewerGuideSlot.IsKeyboardFocusWithin || ViewerSettingsSlot.IsKeyboardFocusWithin) return;
        if (e.Key == Key.N && e.KeyModifiers == KeyModifiers.Control && NoteButton.IsEffectivelyVisible)
        {
            OnNoteClicked(this, new RoutedEventArgs());
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None)
        {
            CloseRequested?.Invoke();
            e.Handled = true;
        }
        else if ((e.Key == Key.PageUp && e.KeyModifiers == KeyModifiers.None) ||
                 (e.Key == Key.Left && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Alt))
        {
            e.Handled = true;
            if (BtnPrevImage.IsEnabled) PreviousRequested?.Invoke();
        }
        else if ((e.Key == Key.PageDown && e.KeyModifiers == KeyModifiers.None) ||
                 (e.Key == Key.Right && e.KeyModifiers is KeyModifiers.None or KeyModifiers.Alt))
        {
            e.Handled = true;
            if (BtnNextImage.IsEnabled) NextRequested?.Invoke();
        }
        else if (e.KeyModifiers is KeyModifiers.None or KeyModifiers.Shift && ImageViewport.HandleKey(e.Key))
            e.Handled = true;
    }
}
