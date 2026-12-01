using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace AtelierIndexDesktop.Dialogs;

public partial class ArtistDiscoveryDialog : Window
{
    public event Action<string>? ArtistSelected;
    public event Action<string>? GuideSelected;

    internal sealed record PathViewModel(
        string Id,
        string Title,
        string Description,
        IBrush ColorBrush,
        string GuidePath,
        IReadOnlyList<CuratedArtist> Artists);

    public ArtistDiscoveryDialog()
    {
        InitializeComponent();

        var vms = ArtistPathCatalog.Paths.Select(p => new PathViewModel(
            p.Id,
            p.Title,
            p.Description,
            new SolidColorBrush(p.Color),
            p.GuidePath,
            p.Artists)).ToList();

        PathsItemsControl.ItemsSource = vms;
    }

    private void OnOpenGuideClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string guidePath })
        {
            GuideSelected?.Invoke(guidePath);
            Close();
        }
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);

        foreach (var container in PathsItemsControl.GetRealizedContainers())
        {
            if (container is Control c &&
                c.DataContext is PathViewModel vm &&
                c.FindControl<WrapPanel>("ArtistsWrapPanel") is WrapPanel wrap)
            {
                wrap.Children.Clear();
                foreach (var artist in vm.Artists)
                {
                    var btn = new Button
                    {
                        Content = artist.Name,
                        Classes = { "secondary" },
                        FontSize = 11,
                        Padding = new Avalonia.Thickness(8, 4),
                        Margin = new Avalonia.Thickness(0, 0, 6, 6)
                    };
                    btn.Click += (_, _) =>
                    {
                        ArtistSelected?.Invoke(artist.Name);
                        Close();
                    };
                    wrap.Children.Add(btn);
                }
            }
        }
    }
}
