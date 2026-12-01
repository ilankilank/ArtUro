using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Button = Avalonia.Controls.Button;

namespace AtelierIndexDesktop.Controls;

public partial class MobilePathsControl : UserControl
{
    public event Action<string>? ArtistSelected;
    public event Action<string>? MobileGuideRequested;
    private bool _ready;
    private string? _expandedId;
    public MobilePathsControl()
    {
        InitializeComponent();
        PathCategoryBox.ItemsSource = new[] { "Tutti i percorsi" }.Concat(ArtistPathCatalog.Paths.Select(Category).Distinct().OrderBy(value => value)).ToList();
        PathCategoryBox.SelectedIndex = 0; _ready = true; RenderPaths();
    }
    private static string Category(ArtisticPath path)
    {
        var folder = path.GuidePath.Replace('\\', '/').Split('/').ElementAtOrDefault(1) ?? "Altri percorsi";
        return System.Text.RegularExpressions.Regex.Replace(folder, @"^\d+_", "").Replace('_', ' ');
    }
    private void OnPathSearchChanged(object? sender, TextChangedEventArgs e) { if (_ready) RenderPaths(); }
    private void OnPathCategoryChanged(object? sender, SelectionChangedEventArgs e) { if (_ready) RenderPaths(); }
    private void RenderPaths()
    {
        var query = PathSearchBox.Text?.Trim() ?? "";
        var category = PathCategoryBox.SelectedItem as string;
        var visible = ArtistPathCatalog.Paths.Where(path => query.Length > 0
            ? query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(term => (path.Title + " " + path.Description + " " + string.Join(" ", path.Artists.SelectMany(artist => artist.Aliases.Prepend(artist.Name)))).Contains(term, StringComparison.CurrentCultureIgnoreCase))
            : PathCategoryBox.SelectedIndex <= 0 || Category(path) == category).ToList();
        PathCountText.Text = $"{visible.Count} percorsi" + (query.Length > 0 ? " · ricerca in tutte le categorie" : " · scegli un tema da esplorare");
        NoPathsText.IsVisible = visible.Count == 0; PathCardsPanel.Children.Clear();
        foreach (var path in visible)
        {
            var summary = new StackPanel { Spacing = 6 };
            summary.Children.Add(new TextBlock { Text = path.Title, FontFamily = AvaloniaThemeManager.EditorialSerif, FontSize = 18, TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush("InkBrush") });
            summary.Children.Add(new TextBlock { Text = path.Description, FontSize = 14, TextWrapping = TextWrapping.Wrap, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush") });
            summary.Children.Add(new TextBlock { Text = $"{path.Artists.Count} autori · " + (_expandedId == path.Id ? "Chiudi dettagli" : "Esplora percorso"), FontSize = 13, Foreground = AvaloniaThemeManager.Brush("VermilionBrush") });
            var header = new Button { Content = summary, Classes = { "mobile-row" }, Tag = path.Id };
            Avalonia.Automation.AutomationProperties.SetName(header, path.Title + ", " + path.Artists.Count + " autori");
            header.Click += (_, _) => { _expandedId = _expandedId == path.Id ? null : path.Id; RenderPaths(); };
            var block = new StackPanel(); block.Children.Add(header);
            if (_expandedId == path.Id)
            {
                var read = new Button { Content = "Leggi il saggio", Classes = { "editorial-primary" }, Margin = new(0, 8, 0, 8), Tag = path.GuidePath };
                read.Click += (_, _) => MobileGuideRequested?.Invoke(path.GuidePath); block.Children.Add(read);
                var authors = new WrapPanel();
                foreach (var artist in path.Artists)
                {
                    var button = new Button { Content = new TextBlock { Text = artist.Name, TextWrapping = TextWrapping.Wrap }, Classes = { "editorial-secondary" }, Margin = new(0, 0, 6, 6), Tag = artist.Name };
                    button.Click += (_, _) => ArtistSelected?.Invoke(artist.Name); authors.Children.Add(button);
                }
                block.Children.Add(authors);
            }
            PathCardsPanel.Children.Add(block);
        }
    }
}
