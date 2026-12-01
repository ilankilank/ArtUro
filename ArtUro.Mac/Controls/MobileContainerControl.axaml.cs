using AtelierIndexDesktop.Notebook.UI;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.UI;
using Button = Avalonia.Controls.Button;

namespace AtelierIndexDesktop.Controls;

public partial class MobileContainerControl : UserControl
{
    public int SelectedPage => _activePane.Page == Artwork ? CollectionPage : _activePane.Page;
    private TopLevel? _topLevel;
    private bool _appActive = true;
    private Control? _modal;
    private Action? _modalClosed;
    private Action? _modalBack;
    private CollectionImageViewer? _headerViewer;
    private bool _viewerHasTabletControls;

    internal void SetAppActive(bool active)
    {
        _appActive = active;
        foreach (var pane in new[] { _left, _right })
        {
            pane.Get<MobileSearchControl>(Search)?.SetMobilePageActive(active && pane.Host.IsVisible && pane.Page == Search);
            pane.Get<MobileCollectionControl>(CollectionPage)?.SetMobilePageActive(active && pane.Host.IsVisible && pane.Page == CollectionPage);
        }
    }

    public MobileContainerControl()
    {
        InitializeComponent();
        TopLevel.SetAutoSafeAreaPadding(this, true);
        InitializePanes();
        SetLargeToolbarButtons(UiPreferencesStore.Load().LargeMobileToolbarButtons);
        AttachedToVisualTree += (_, _) =>
        {
            _topLevel = TopLevel.GetTopLevel(this);
            if (_topLevel is not null) _topLevel.BackRequested += OnBackRequested;
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (_topLevel is not null) _topLevel.BackRequested -= OnBackRequested;
            _topLevel = null;
        };
        KeyDown += (_, e) => { if (e.Key == Key.Escape) e.Handled = HandleBack(); };
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e) => e.Handled = HandleBack();
    internal bool HandleBack() => HandleBack(_activePane);

    private bool HandleBack(Pane pane)
    {
        if (!_appActive) return true;
        if (_modal is not null)
        {
            if (_modalBack is not null) _modalBack();
            else DismissModal(_modal);
            return true;
        }
        if (pane.Page == Artwork && pane.Viewer is { } viewer) { DismissArtwork(pane, viewer); return true; }
        var handled = pane.Page switch
        {
            Search => pane.Get<MobileSearchControl>(Search)?.HandleBack() == true,
            Library => pane.Get<LibraryPanelControl>(Library)?.HandleMobileBack(returnToIndex: !pane.Links.TryPeek(out var link) || link.To != Library) == true,
            CollectionPage => pane.Get<MobileCollectionControl>(CollectionPage)?.HandleBack() == true,
            Notes => pane.Get<MobileNotebookControl>(Notes)?.HandleBack() == true,
            _ => false
        };
        if (handled || ReturnFromLink(pane)) return true;
        if (pane.Page == Search) return false;
        ShowPage(pane, Search);
        return true;
    }

    private void ArrangeOverlay()
    {
        var artworkOnly = !_split && _activePane.Page == Artwork;
        TopBar.IsVisible = !artworkOnly;
        ShellGuideSlot.IsVisible = ShellLayoutSlot.IsVisible = _room;
        PhoneBrand.IsVisible = !_room;
        OpenSettingsButton.Classes.Set("tablet", _room);
        PhoneNavigation.IsVisible = !_split && !artworkOnly;

        var viewer = artworkOnly ? _activePane.Viewer : null;
        var tabletControls = viewer is not null && _room;
        if (ReferenceEquals(_headerViewer, viewer) && _viewerHasTabletControls == tabletControls) return;
        if (_headerViewer is not null) _headerViewer.SetMobileHeaderControls(null, null, null);
        else
        {
            ShellGuideSlot.Content = null;
            ShellLayoutSlot.Content = null;
            ShellSettingsSlot.Content = null;
        }
        if (viewer is not null)
            viewer.SetMobileHeaderControls(tabletControls ? TabletGuideAction : null,
                tabletControls ? TabletLayoutButtons : null, OpenSettingsButton);
        else
        {
            ShellGuideSlot.Content = TabletGuideAction;
            ShellLayoutSlot.Content = TabletLayoutButtons;
            ShellSettingsSlot.Content = OpenSettingsButton;
        }
        _headerViewer = viewer;
        _viewerHasTabletControls = tabletControls;
    }

    internal void SetLargeToolbarButtons(bool enabled) => Classes.Set("large-toolbar", enabled);

    private void OnToolbarSettingsClicked(object? sender, RoutedEventArgs e)
    {
        if (_modal is not null) return;
        EnsurePage(_activePane, Search);
        _activePane.Get<MobileSearchControl>(Search)?.OpenPreferences(this);
    }

    internal void ShowPreferences(Control control, Action restore, Action back) =>
        ShowOverlay(control, () => { restore(); OpenSettingsButton.Focus(); }, back);

    private void SetGuideInvitation(bool show)
    {
        TabletGuideGlow.IsVisible = show;
        TabletGuideGlow.Classes.Set("pulsing", show);
    }

    private void OnTabletGuideClicked(object? sender, RoutedEventArgs e)
    {
        if (!_room || _modal is not null) return;
        var guide = new AboutGuideControl { MaxWidth = 780, MaxHeight = 710 };
        guide.ConfigureForTablet();
        var overlay = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(128, 0, 0, 0)),
            Padding = new Thickness(12),
            Child = guide
        };
        guide.CloseRequested += () => DismissModal(overlay);
        guide.ContactEmailSaved += email =>
        {
            _left.Get<MobileSearchControl>(Search)?.UpdateSavedContactEmail(email);
            _right.Get<MobileSearchControl>(Search)?.UpdateSavedContactEmail(email);
        };
        ShowOverlay(overlay, () => TabletGuideButton.Focus());
        guide.FocusCloseButton();
        AboutGuideControl.RememberOpened(tablet: true);
        SetGuideInvitation(false);
    }

    private void DismissArtwork(Pane pane, CollectionImageViewer viewer)
    {
        if (!ReferenceEquals(pane.Viewer, viewer)) return;
        var closed = pane.ViewerClosed;
        pane.ViewerClosed = null;
        pane.Pages[Artwork] = null;
        pane.Host.Children.Remove(viewer);
        if (pane.Links.Any(link => link.From == Artwork || link.To == Artwork)) pane.Links.Clear();
        ShowPage(pane, CollectionPage);
        closed?.Invoke();
    }

    internal void DismissModal(Control control)
    {
        if (!ReferenceEquals(_modal, control)) return;
        var closed = _modalClosed;
        _modal = null;
        _modalClosed = null;
        _modalBack = null;
        RootGrid.Children.Remove(control);
        TopBar.IsEnabled = PagesHost.IsEnabled = PhoneNavigation.IsEnabled = true;
        closed?.Invoke();
    }

    internal void ShowArtwork(Control origin, CollectionImageViewer viewer, Action? closed = null) =>
        ShowArtwork(OriginPane(origin), viewer, closed);

    private void ShowArtwork(Pane pane, CollectionImageViewer viewer, Action? closed = null)
    {
        Activate(pane);
        if (pane.Links.Any(link => link.From == Artwork || link.To == Artwork)) pane.Links.Clear();
        pane.ViewerClosed = closed;
        viewer.CloseRequested += () => DismissArtwork(pane, viewer);
        SetPageContent(pane, Artwork, viewer);
        ShowPage(pane, Artwork);
    }

    public void ShowOverlay(Control control, Action? closed = null, Action? backRequested = null)
    {
        if (control is CollectionImageViewer viewer)
        {
            ShowArtwork(_activePane, viewer, closed);
            return;
        }
        if (_modal is not null) DismissModal(_modal);
        _modal = control;
        _modalClosed = closed;
        _modalBack = backRequested;
        control.ZIndex = 100;
        Grid.SetRowSpan(control, 3);
        RootGrid.Children.Add(control);
        TopBar.IsEnabled = PagesHost.IsEnabled = PhoneNavigation.IsEnabled = false;
        if (control is ComicReaderDialog reader) reader.CloseRequested += () => DismissModal(reader);
    }

    internal void Annotate(Control origin, CollectionItem item)
    {
        var pane = OriginPane(origin);
        var from = origin is CollectionImageViewer ? Artwork : CollectionPage;
        if (!pane.Links.TryPeek(out var link) || link.From != from || link.To != Notes)
            FollowLink(pane, from, Notes);
        pane.Get<MobileNotebookControl>(Notes)?.OpenItemNote(item);
    }

    internal Task OpenCompletedDownloadAsync(DownloadQueueItem download, Control origin)
    {
        var pane = OriginPane(origin);
        FollowLink(pane, Search, CollectionPage);
        var item = CollectionItem.FromDownload(download);
        if (pane.Get<MobileCollectionControl>(CollectionPage) is { } collection)
            return collection.OpenDownloadedImageAsync(item, this);
        var viewer = new CollectionImageViewer();
        ShowArtwork(pane, viewer);
        return viewer.OpenAsync(item);
    }

    internal void OpenCatalog(string path, Control origin)
    {
        var pane = OriginPane(origin);
        FollowLink(pane, Search, Library);
        pane.Get<LibraryPanelControl>(Library)?.OpenExternalDocument(path);
    }

    private void SearchFrom(Pane pane, int source, string artist, string work = "")
    {
        FollowLink(pane, source, Search);
        pane.Get<MobileSearchControl>(Search)?.SearchArtist(artist, work);
    }

    private void OpenGuide(Pane pane, string path)
    {
        FollowLink(pane, Paths, Library);
        pane.Get<LibraryPanelControl>(Library)?.OpenDocumentByPath(path);
    }

    private void EnsurePage(Pane pane, int page)
    {
        if (pane.Pages[page] is not null) return;
        var control = page switch
        {
            Search => (Control)new MobileSearchControl(),
            Paths => new MobilePathsControl(),
            Library => new LibraryPanelControl(deferCatalog: true),
            CollectionPage => new MobileCollectionControl(),
            Notes => new MobileNotebookControl(),
            _ => throw new InvalidOperationException("An artwork pane requires an open viewer.")
        };
        SetPageContent(pane, page, control);
    }

    private void SetPageContent(Pane pane, int page, Control control)
    {
        if (pane.Pages[page] is { } old) pane.Host.Children.Remove(old);
        pane.Pages[page] = control;
        switch (control)
        {
            case MobileSearchControl search:
                search.UseSharedToolbar();
                search.SetMobilePageActive(_appActive && pane.Host.IsVisible && pane.Page == page);
                break;
            case MobileCollectionControl collection:
                collection.SetMobilePageActive(_appActive && pane.Host.IsVisible && pane.Page == page);
                break;
            case MobilePathsControl paths:
                paths.ArtistSelected += artist => SearchFrom(pane, Paths, artist);
                paths.MobileGuideRequested += path => OpenGuide(pane, path);
                break;
            case SidebarWorkspaceControl sidebar:
                sidebar.ConfigureForMobile();
                sidebar.MobileGuideRequested += path => OpenGuide(pane, path);
                break;
            case LibraryPanelControl library:
                library.ConfigureForMobile(singlePane: true);
                library.TransferRequested += (artist, work) => SearchFrom(pane, Library, artist, work);
                library.ViewInCollectionRequested += artist =>
                {
                    FollowLink(pane, Library, CollectionPage);
                    pane.Get<MobileCollectionControl>(CollectionPage)?.SearchArtist(artist);
                };
                break;
            case MobileNotebookControl notebook:
                notebook.GetAdjacentArtwork = () => _split
                    ? (pane == _left ? _right : _left).Viewer?.VisibleArtwork
                    : null;
                notebook.ItemEditorClosed += () => { if (pane.Page == Notes) ReturnFromLink(pane); };
                notebook.OpenItemRequested += id =>
                {
                    FollowLink(pane, Notes, CollectionPage);
                    pane.Get<MobileCollectionControl>(CollectionPage)?.OpenItem(id);
                };
                notebook.OpenEssayRequested += path =>
                {
                    FollowLink(pane, Notes, Library);
                    pane.Get<LibraryPanelControl>(Library)?.OpenDocumentByPath(path);
                };
                break;
        }
        control.IsVisible = pane.Page == page;
        Grid.SetRow(control, 1);
        pane.Host.Children.Add(control);
    }

    public void SetSearchContent(Control control) => SetPageContent(_left, Search, control);
    public void SetPathsContent(Control control) => SetPageContent(_left, Paths, control);
    public void SetLibraryContent(Control control) => SetPageContent(_left, Library, control);
    public void SetCollectionContent(Control control) => SetPageContent(_left, CollectionPage, control);
    public void SetNotebookContent(MobileNotebookControl notebook) => SetPageContent(_left, Notes, notebook);

    public void SelectPage(int index)
    {
        _activePane.Links.Clear();
        ShowPage(_activePane, Math.Clamp(index, Search, Notes));
    }

    public void NextPage()
    {
        if (SelectedPage < Notes) SelectPage(SelectedPage + 1);
    }

    public void PreviousPage()
    {
        if (SelectedPage > Search) SelectPage(SelectedPage - 1);
    }

    private void UpdateTabButtons(int selectedIndex)
    {
        SetTabStyle(TabSearchButton, selectedIndex == Search);
        SetTabStyle(TabPathsButton, selectedIndex == Paths);
        SetTabStyle(TabLibraryButton, selectedIndex == Library);
        SetTabStyle(TabCollectionButton, selectedIndex == CollectionPage);
        SetTabStyle(TabNotebookButton, selectedIndex == Notes);
    }

    private static void SetTabStyle(Button button, bool isActive)
    {
        button.Classes.Clear();
        button.Classes.Add(isActive ? "mobile-nav-active" : "mobile-nav-inactive");
    }

    private void OnTabSearchClicked(object? sender, RoutedEventArgs e) => SelectPage(Search);
    private void OnTabPathsClicked(object? sender, RoutedEventArgs e) => SelectPage(Paths);
    private void OnTabLibraryClicked(object? sender, RoutedEventArgs e) => SelectPage(Library);
    private void OnTabCollectionClicked(object? sender, RoutedEventArgs e) => SelectPage(CollectionPage);
    private void OnTabNotebookClicked(object? sender, RoutedEventArgs e) => SelectPage(Notes);
}
