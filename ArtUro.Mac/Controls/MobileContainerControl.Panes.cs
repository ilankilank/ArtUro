using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace AtelierIndexDesktop.Controls;

public partial class MobileContainerControl
{
    private const int Search = 0, Paths = 1, Library = 2, CollectionPage = 3, Notes = 4, Artwork = 5;
    private enum TabletLayout { Split, Left, Right }

    private sealed class Pane(Grid host, Button backButton, int page)
    {
        internal Grid Host { get; } = host;
        internal Button BackButton { get; } = backButton;
        internal int Page { get; set; } = page;
        internal Control?[] Pages { get; } = new Control?[SectionsWithArtwork.Length];
        internal Stack<(int From, int To)> Links { get; } = new();
        internal Collection.UI.CollectionImageViewer? Viewer => Get<Collection.UI.CollectionImageViewer>(Artwork);
        internal Action? ViewerClosed { get; set; }

        internal T? Get<T>(int section) where T : Control => Pages[section] as T;
    }

    private static readonly string[] Sections = ["Ricerca", "Percorsi", "Biblioteca", "Raccolta", "Note"];
    private static readonly string[] SectionsWithArtwork = [.. Sections, "Opera"];
    private Pane _left = null!, _right = null!, _activePane = null!;
    private TabletLayout? _chosenLayout;
    private int? _restoredLeftPage;
    private bool _split, _room, _landscape, _updating, _remember;
    private double _ratio = 0.5;

    private void InitializePanes()
    {
        _activePane = _left = new Pane(LeftPaneHost, ReturnToSource, Search);
        _right = new Pane(RightPaneHost, RightReturnToSource, Paths);
        LeftSelector.SelectionChanged += (_, _) => SelectPane(_left, LeftSelector.SelectedIndex);
        RightSelector.SelectionChanged += (_, _) => SelectPane(_right, RightSelector.SelectedIndex);
        TabletLeftOnlyButton.Click += (_, _) => SelectTabletLayout(TabletLayout.Left, TabletLeftOnlyButton);
        TabletSplitButton.Click += (_, _) => SelectTabletLayout(TabletLayout.Split, TabletSplitButton);
        TabletRightOnlyButton.Click += (_, _) => SelectTabletLayout(TabletLayout.Right, TabletRightOnlyButton);
        PaneDivider.DoubleTapped += OnBalancePanes;
        PaneDivider.KeyDown += (_, e) => { if (e.Key == Key.Enter) { BalancePanes(); e.Handled = true; } };
        PaneDivider.DragCompleted += (_, _) => { RememberRatio(); SavePair(); };
        PaneDivider.KeyUp += (_, _) => { RememberRatio(); SavePair(); };
        RootGrid.SizeChanged += (_, e) => ResizeWorkspace(e.PreviousSize, e.NewSize);
        foreach (var pane in new[] { _left, _right })
        {
            pane.BackButton.Click += (_, _) => HandleBack(pane);
            pane.Host.AddHandler(PointerPressedEvent, (_, _) => Activate(pane), RoutingStrategies.Tunnel, true);
            pane.Host.AddHandler(GotFocusEvent, (_, _) => Activate(pane), RoutingStrategies.Bubble, true);
        }
    }

    private Pane OriginPane(Control origin) =>
        origin.GetVisualAncestors().Contains(_right.Host) ? _right : _left;

    private void FollowLink(Pane pane, int from, int target)
    {
        if (from != target)
        {
            if (pane.Links.TryPeek(out var last) && last.From == target && last.To == from) pane.Links.Pop();
            else pane.Links.Push((from, target));
        }
        Activate(pane);
        ShowPage(pane, target);
    }

    private bool ReturnFromLink(Pane pane)
    {
        if (!pane.Links.TryPeek(out var last) || last.To != pane.Page) return false;
        pane.Links.Pop();
        ShowPage(pane, last.From);
        return true;
    }

    private void SelectPane(Pane pane, int choice)
    {
        if (_updating || choice < 0) return;
        _activePane = pane;
        pane.Links.Clear();
        ShowPage(pane, choice);
    }

    private void SelectTabletLayout(TabletLayout layout, RadioButton button)
    {
        var restoreFocus = button.IsFocused;
        _chosenLayout = layout;
        if (layout == TabletLayout.Left) _activePane = _left;
        if (layout == TabletLayout.Right) _activePane = _right;
        ApplyLayout();
        if (restoreFocus) button.Focus();
    }

    private void ShowPage(Pane pane, int page)
    {
        if (pane == _left) _restoredLeftPage = null;
        pane.Page = page;
        ApplyLayout();
        if (page == Notes) pane.Get<Notebook.UI.MobileNotebookControl>(Notes)?.Refresh();
        SavePair();
    }

    private void Activate(Pane pane)
    {
        if (!_split || !pane.Host.IsVisible || _activePane == pane) return;
        _activePane = pane;
        HighlightPane();
        UpdateTabButtons(SelectedPage);
    }

    private void HighlightPane()
    {
        LeftSelector.FontWeight = _activePane == _left ? FontWeight.Bold : FontWeight.Normal;
        RightSelector.FontWeight = _activePane == _right ? FontWeight.Bold : FontWeight.Normal;
    }

    internal void RestorePair()
    {
        var prefs = UiPreferencesStore.Load();
        _restoredLeftPage = prefs.MobileLeftPage is >= Search and <= Notes ? prefs.MobileLeftPage : Search;
        _right.Page = prefs.MobileRightPage is >= Search and <= Notes ? prefs.MobileRightPage : Paths;
        _ratio = double.IsFinite(prefs.MobilePaneRatio) ? Math.Clamp(prefs.MobilePaneRatio, 0.1, 0.9) : 0.5;
        _remember = true;
        if (RootGrid.Bounds.Width > 0) ApplyLayout();
    }

    private static int PersistentPage(Pane pane) => pane.Page == Artwork ? CollectionPage : pane.Page;

    private void SavePair()
    {
        if (!_remember) return;
        UiPreferencesStore.Save(UiPreferencesStore.Load() with
        {
            MobileLeftPage = _restoredLeftPage ?? PersistentPage(_left),
            MobileRightPage = PersistentPage(_right),
            MobilePaneRatio = _ratio
        });
    }

    private void OnBalancePanes(object? sender, RoutedEventArgs e) => BalancePanes();

    private void BalancePanes()
    {
        if (!_split) return;
        var columns = PagesHost.ColumnDefinitions;
        columns[0].Width = columns[2].Width = GridLength.Star;
        _ratio = 0.5;
        SavePair();
    }

    private void RememberRatio()
    {
        if (!_split) return;
        var cols = PagesHost.ColumnDefinitions;
        var total = cols[0].ActualWidth + cols[2].ActualWidth;
        if (total > 0) _ratio = cols[0].ActualWidth / total;
    }

    private void ResizeWorkspace(Size oldSize, Size size)
    {
        // On a software keyboard resize, only the editor needs to reflow.
        if (size.Width == oldSize.Width && _topLevel?.InputPane?.State == InputPaneState.Open) return;
        var room = size.Width >= 720 && size.Height >= 500;
        if (room != _room) SetGuideInvitation(room && !UiPreferencesStore.Load().HasOpenedTabletGuide);
        _room = room;
        _landscape = size.Width > size.Height;
        ApplyLayout();
    }

    private void ApplyLayout()
    {
        // Keep the phone startup on Search until the saved tablet layout can be shown.
        if (_room && _restoredLeftPage is { } restoredPage)
        {
            _left.Page = restoredPage;
            _restoredLeftPage = null;
        }
        var split = _room && (_chosenLayout == TabletLayout.Split || (_chosenLayout is null && _landscape));
        if (split != _split)
        {
            if (_split) RememberRatio();
            _split = split;
            PagesHost.ColumnDefinitions = split ? new ColumnDefinitions("*,12,*") : new ColumnDefinitions("*,0,0");
            if (split)
            {
                var cols = PagesHost.ColumnDefinitions;
                cols[0].Width = new GridLength(_ratio, GridUnitType.Star);
                cols[2].Width = new GridLength(1 - _ratio, GridUnitType.Star);
            }
        }
        if (_split)
        {
            var columns = PagesHost.ColumnDefinitions;
            columns[0].MinWidth = columns[2].MinWidth = Math.Min(380, (RootGrid.Bounds.Width - 12) / 2);
        }
        _updating = true;
        LeftSelector.ItemsSource = _left.Viewer is null ? Sections : SectionsWithArtwork;
        RightSelector.ItemsSource = _right.Viewer is null ? Sections : SectionsWithArtwork;
        LeftSelector.SelectedIndex = _left.Page;
        RightSelector.SelectedIndex = _right.Page;
        _updating = false;
        TabletLeftOnlyButton.IsChecked = !_split && _activePane == _left;
        TabletSplitButton.IsChecked = _split;
        TabletRightOnlyButton.IsChecked = !_split && _activePane == _right;
        LeftSelector.IsVisible = _room && (_split || _activePane == _left);
        RightSelector.IsVisible = _room && (_split || _activePane == _right);
        Grid.SetColumn(RightSelector, _split ? 3 : 1);
        Grid.SetColumn(_right.Host, _split ? 2 : 0);
        TopBar.ColumnDefinitions[3].Width = _split ? GridLength.Star : new GridLength(0);
        PaneDivider.IsVisible = _split;
        ApplyPane(_left);
        ApplyPane(_right);
        ArrangeOverlay();
        HighlightPane();
        UpdateTabButtons(SelectedPage);
        SetAppActive(_appActive);
    }

    private void ApplyPane(Pane pane)
    {
        pane.Host.IsVisible = _split || pane == _activePane;
        if (pane.Host.IsVisible) EnsurePage(pane, pane.Page);
        foreach (var page in pane.Pages)
            if (page is not null) page.IsVisible = page == pane.Pages[pane.Page];

        if (pane.Page != Artwork && pane.Links.TryPeek(out var link) && link.To == pane.Page)
        {
            pane.BackButton.Content = "← " + SectionsWithArtwork[link.From];
            pane.BackButton.IsVisible = true;
        }
        else pane.BackButton.IsVisible = false;

        pane.Viewer?.SetAnnotating(pane.Links.TryPeek(out var annotation) && annotation.From == Artwork && annotation.To == Notes);
        if (pane.Host.IsVisible && pane.Page == Library) pane.Get<LibraryPanelControl>(Library)?.EnsureLoaded();
    }
}
