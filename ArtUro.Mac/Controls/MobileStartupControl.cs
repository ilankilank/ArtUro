using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Button = Avalonia.Controls.Button;
using ProgressBar = Avalonia.Controls.ProgressBar;

namespace AtelierIndexDesktop.Controls;

public sealed class MobileStartupControl : UserControl
{
    private readonly ContentControl _workspaceHost = new();
    private readonly Border _loading;
    private readonly TextBlock _status;
    private readonly ProgressBar _progress;
    private readonly Button _retry;
    private readonly Func<Action<string>, Task<Control>> _build;
    private readonly Func<Task> _restore;
    private bool _initializing, _ready, _paused, _resuming, _resumeAgain;
    internal Control? Workspace => _workspaceHost.Content as Control;
    internal bool IsLoading => _loading.IsVisible;

    public MobileStartupControl() : this(Services.MobileWorkspaceBuilder.BuildAsync, null) { }
    internal MobileStartupControl(Func<Action<string>, Task<Control>> build, Func<Task>? restore)
    {
        _build = build;
        _restore = restore ?? (() => TopLevel.GetTopLevel(this) is { } top ? MappedStorage.InitializeAsync(top) : Task.CompletedTask);
        TopLevel.SetAutoSafeAreaPadding(this, true);
        Background = AvaloniaThemeManager.Brush("PaperBrush");
        _status = new TextBlock { Name = "MobileLoadingStatus", Text = "Avvio di ArtUro…", FontSize = 15, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush") };
        _progress = new ProgressBar { Name = "MobileLoadingProgress", IsIndeterminate = true, Height = 4, Foreground = AvaloniaThemeManager.Brush("VermilionBrush"), Background = AvaloniaThemeManager.Brush("BorderSubtleBrush"), Margin = new Thickness(0, 12) };
        _retry = new Button { Name = "MobileLoadingRetry", Content = "Riprova", IsVisible = false, MinHeight = 48, HorizontalAlignment = HorizontalAlignment.Center };
        _retry.Click += async (_, _) => { if (_ready) await ResumeAsync(); else await StartAsync(); };
        _loading = new Border
        {
            Name = "MobileLoadingScreen", Background = AvaloniaThemeManager.Brush("PaperBrush"), Padding = new Thickness(28),
            Child = new ScrollViewer { VerticalContentAlignment = VerticalAlignment.Center, Content = new StackPanel
            {
                MaxWidth = 280, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Spacing = 12,
                Children =
                {
                    new BrandLogoImage { Width = 84, Height = 84, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = "ArtUro", FontFamily = AvaloniaThemeManager.EditorialSerif, FontSize = 36, HorizontalAlignment = HorizontalAlignment.Center, Foreground = AvaloniaThemeManager.Brush("VermilionBrush") },
                    new TextBlock { Text = "Uno spazio per esplorare l’arte", FontSize = 14, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush("InkBrush") },
                    _progress, _status, _retry
                }
            } }
        };
        Content = new Grid { Children = { _workspaceHost, _loading } };
        AttachedToVisualTree += (_, _) => { _ = StartAsync(); };
    }

    internal Task StartAsync() => Dispatcher.UIThread.InvokeAsync(LoadCoreAsync);
    private async Task LoadCoreAsync()
    {
        if (_initializing || _ready) return;
        _initializing = true;
        ShowBusy("Avvio di ArtUro…");
        try
        {
            await NextFrameAsync();
            var workspace = await _build(Report);
            if (workspace is MobileContainerControl mobile) mobile.SetAppActive(false);
            _workspaceHost.Content = workspace;
            Report("Ripristino degli archivi…");
            await NextFrameAsync();
            await _restore();
            _ready = true;
            if (!_paused)
            {
                if (workspace is MobileContainerControl ready) ready.SetAppActive(true);
                await NextFrameAsync();
                if (!_paused) _loading.IsVisible = false;
            }
        }
        catch (Exception error)
        {
            _ready = false;
            _workspaceHost.Content = null;
            ShowError(error);
        }
        finally { _initializing = false; }
    }

    public void Suspend()
    {
        if (!Dispatcher.UIThread.CheckAccess()) { Dispatcher.UIThread.Post(Suspend); return; }
        _paused = true;
        if (Workspace is MobileContainerControl mobile) mobile.SetAppActive(false);
        if (_ready) ShowBusy("Ripristino di ArtUro…");
    }

    public Task ResumeAsync() => Dispatcher.UIThread.InvokeAsync(ResumeCoreAsync);
    private async Task ResumeCoreAsync()
    {
        _paused = false;
        if (!_ready) return;
        if (_resuming) { _resumeAgain = true; return; }
        _resuming = true;
        try
        {
            do
            {
                _resumeAgain = false;
                ShowBusy("Ripristino di ArtUro…");
                await NextFrameAsync();
                await _restore();
                if (!_paused && !_resumeAgain)
                {
                    if (Workspace is MobileContainerControl mobile) mobile.SetAppActive(true);
                    await NextFrameAsync();
                    if (!_paused && !_resumeAgain) _loading.IsVisible = false;
                }
            } while (_resumeAgain && !_paused);
        }
        catch (Exception error) { ShowError(error); }
        finally { _resuming = false; }
    }

    private static Task NextFrameAsync() => Task.Delay(20);
    private void Report(string status) => _status.Text = status;
    private void ShowBusy(string status) { Report(status); _retry.IsVisible = false; _progress.IsVisible = true; _loading.IsVisible = true; }
    private void ShowError(Exception error)
    {
        System.Diagnostics.Trace.WriteLine(error);
        Report("Impossibile completare il caricamento. Puoi riprovare.");
        _progress.IsVisible = false; _retry.IsVisible = true; _loading.IsVisible = true;
    }
}
