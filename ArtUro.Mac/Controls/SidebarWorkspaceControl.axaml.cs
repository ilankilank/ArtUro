using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Button = Avalonia.Controls.Button;

namespace AtelierIndexDesktop.Controls;

public partial class SidebarWorkspaceControl : UserControl
{
    public enum SidebarTab { Paths, Related, Library }

    public event Action<string>? ArtistSelected;
    public event Action<string>? MobileGuideRequested;

    public void ConfigureForMobile()
    {
        if (PathsTabButton.Parent?.Parent is Control header) header.IsVisible = false;
        LibraryControl.ConfigureForMobile();
    }
    public event Action<string, string>? TransferRequested;
    public event Action<string>? ViewInCollectionRequested;
    public event Action<SidebarTab>? TabChanged;

    public SidebarTab CurrentTab => _currentTab;

    internal sealed record PathCardViewModel(
        string Id,
        string Title,
        string Description,
        IBrush ColorBrush,
        string GuidePath,
        IReadOnlyList<CuratedArtist> Artists);

    private SidebarTab _currentTab = SidebarTab.Paths;
    private string _currentArtist = string.Empty;

    public SidebarWorkspaceControl()
    {
        InitializeComponent();

        LibraryControl.TransferRequested += (artist, work) => TransferRequested?.Invoke(artist, work);
        LibraryControl.ViewInCollectionRequested += artist => ViewInCollectionRequested?.Invoke(artist);

        PopulatePaths();
    }

    public void SelectTab(SidebarTab tab)
    {
        if (tab == SidebarTab.Related) tab = SidebarTab.Paths;
        _currentTab = tab;

        PathsTabButton.Classes.Set("mode-active", tab == SidebarTab.Paths);
        PathsTabButton.Classes.Set("mode-inactive", tab != SidebarTab.Paths);
        LibraryTabButton.Classes.Set("mode-active", tab == SidebarTab.Library);
        LibraryTabButton.Classes.Set("mode-inactive", tab != SidebarTab.Library);

        PathsSection.IsVisible = tab == SidebarTab.Paths;
        LibrarySection.IsVisible = tab == SidebarTab.Library;

        TabChanged?.Invoke(_currentTab);
    }

    private void OnPathsTabClicked(object? sender, RoutedEventArgs e) => SelectTab(SidebarTab.Paths);
    // private void OnRelatedTabClicked(object? sender, RoutedEventArgs e) => SelectTab(SidebarTab.Related);
    private void OnLibraryTabClicked(object? sender, RoutedEventArgs e) => SelectTab(SidebarTab.Library);

    public void SetCurrentArtist(string artist)
    {
        _currentArtist = artist?.Trim() ?? string.Empty;
    }

    public void OpenDocumentByPath(string guidePath)
    {
        SelectTab(SidebarTab.Library);
        LibraryControl.OpenDocumentByPath(guidePath);
    }

    public void OpenExternalDocument(string filePath)
    {
        SelectTab(SidebarTab.Library);
        LibraryControl.OpenExternalDocument(filePath);
    }

    private void PopulatePaths()
    {
        var vms = ArtistPathCatalog.Paths.Select(p =>
            new PathCardViewModel(
                p.Id,
                p.Title,
                p.Description,
                new SolidColorBrush(p.Color),
                p.GuidePath,
                p.Artists.ToList()
            )).ToList();

        PathsItemsControl.ItemsSource = vms;
    }

    private void OnOpenGuideClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string guidePath })
        {
            if (MobileGuideRequested is not null) MobileGuideRequested(guidePath);
            else OpenDocumentByPath(guidePath);
        }
    }

    private void OnArtistChipClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string artistName })
        {
            ArtistSelected?.Invoke(artistName);
        }
    }

    /*
    // Temporaneamente disattivato su richiesta: scheda 'Affini'
    private void UpdateRelatedView()
    {
        RelatedPathsContainer.Children.Clear();

        if (string.IsNullOrWhiteSpace(_currentArtist))
        {
            RelatedHeaderLabel.Text = "Cerca un artista per esplorare gli autori affini";
            RelatedEmptyState.IsVisible = true;
            return;
        }

        RelatedHeaderLabel.Text = $"Percorsi condivisi con: «{_currentArtist}»";

        var matchingPaths = ArtistPathCatalog.FindPaths(_currentArtist);
        if (matchingPaths.Count == 0)
        {
            RelatedEmptyState.IsVisible = true;
            return;
        }

        RelatedEmptyState.IsVisible = false;

        foreach (var path in matchingPaths)
        {
            var card = new Border
            {
                Background = AvaloniaThemeManager.Brush("CardBrush"),
                BorderBrush = AvaloniaThemeManager.Brush("BorderSubtleBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12)
            };

            var stack = new StackPanel { Spacing = 6 };

            // Titolo percorso
            var titleGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            header.Children.Add(new Border
            {
                Width = 4, Height = 14, CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(path.Color),
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
            header.Children.Add(new TextBlock
            {
                Text = path.Title,
                FontFamily = new FontFamily("Georgia"),
                FontSize = 12.5,
                FontWeight = FontWeight.Bold,
                Foreground = AvaloniaThemeManager.Brush("InkBrush")
            });
            titleGrid.Children.Add(header);

            var guideBtn = new Button
            {
                Content = "Leggi saggio ↗",
                Classes = { "secondary" },
                FontSize = 10.5,
                Padding = new Thickness(7, 2),
                Tag = path.GuidePath
            };
            guideBtn.Click += (_, _) => OpenDocumentByPath(path.GuidePath);
            Grid.SetColumn(guideBtn, 1);
            titleGrid.Children.Add(guideBtn);
            stack.Children.Add(titleGrid);

            // Altri artisti nel movimento
            var chips = new WrapPanel { Orientation = Orientation.Horizontal };
            foreach (var artist in path.Artists)
            {
                var isCurrent = ArtistPathCatalog.Matches(artist, _currentArtist);
                var btn = new Button
                {
                    Content = artist.Name,
                    Classes = { isCurrent ? "ink" : "secondary" },
                    FontSize = 11,
                    FontWeight = FontWeight.SemiBold,
                    Padding = new Thickness(8, 4),
                    Margin = new Thickness(0, 0, 6, 6)
                };
                btn.Click += (_, _) => ArtistSelected?.Invoke(artist.Name);
                chips.Children.Add(btn);
            }
            stack.Children.Add(chips);

            card.Child = stack;
            RelatedPathsContainer.Children.Add(card);
        }
    }
    */
}
