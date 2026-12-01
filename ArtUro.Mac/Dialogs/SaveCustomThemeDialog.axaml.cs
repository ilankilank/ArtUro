using AtelierIndexDesktop.Themes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace AtelierIndexDesktop.Dialogs;

public partial class SaveCustomThemeDialog : Window
{
    private readonly CustomTheme _theme;
    private readonly List<(Border border, string hex)> _paletteItems = new();

    public bool Confirmed { get; private set; }
    public bool ApplyImmediately { get; private set; }
    public CustomTheme ResultTheme => _theme;

    public SaveCustomThemeDialog()
    {
        _theme = new CustomTheme();
        InitializeComponent();
    }

    public SaveCustomThemeDialog(CustomTheme theme)
    {
        _theme = theme;
        InitializeComponent();

        ArtworkSubtitleLabel.Text = string.IsNullOrWhiteSpace(theme.SourceArtworkArtist)
            ? theme.SourceArtworkTitle
            : $"{theme.SourceArtworkTitle} — {theme.SourceArtworkArtist}";

        ThemeNameBox.Text = theme.Name;

        BuildPaletteSection();
        UpdateSwatches();
    }

    private void BuildPaletteSection()
    {
        ExtractedPaletteContainer.Children.Clear();
        _paletteItems.Clear();

        if (_theme.ExtractedPalette is null || _theme.ExtractedPalette.Count == 0)
        {
            ExtractedPaletteContainer.Children.Add(new TextBlock
            {
                Text = "Nessuna palette estratta",
                FontSize = 11,
                Foreground = Brushes.Gray
            });
            return;
        }

        foreach (var hex in _theme.ExtractedPalette)
        {
            var swatch = new Border
            {
                Width = 56,
                Height = 36,
                CornerRadius = new CornerRadius(7),
                Background = BrushFromHex(hex),
                Cursor = new Cursor(StandardCursorType.Hand)
            };

            var hexLabel = new TextBlock
            {
                Text = hex.ToUpperInvariant(),
                FontSize = 9.5,
                FontWeight = FontWeight.Medium,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Foreground = BrushFromHex(_theme.TextMutedColor)
            };

            var col = new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            col.Children.Add(swatch);
            col.Children.Add(hexLabel);

            var capturedHex = hex;
            col.PointerPressed += (_, _) => OnPaletteColorSelected(capturedHex);

            _paletteItems.Add((swatch, hex));
            ExtractedPaletteContainer.Children.Add(col);
        }
    }

    private void OnPaletteColorSelected(string hex)
    {
        ArtworkPaletteExtractor.RecalibrateThemeWithAccent(_theme, hex);
        UpdateSwatches();
    }

    private void OnPaperSwatchPressed(object? sender, PointerPressedEventArgs e)
    {
        ArtworkPaletteExtractor.CyclePaperColor(_theme);
        UpdateSwatches();
    }

    private void OnCardSwatchPressed(object? sender, PointerPressedEventArgs e)
    {
        ArtworkPaletteExtractor.CycleCardColor(_theme);
        UpdateSwatches();
    }

    private void OnInkSwatchPressed(object? sender, PointerPressedEventArgs e)
    {
        ArtworkPaletteExtractor.CycleInkColor(_theme);
        UpdateSwatches();
    }

    private void OnHeaderSwatchPressed(object? sender, PointerPressedEventArgs e)
    {
        ArtworkPaletteExtractor.CycleHeaderColor(_theme);
        UpdateSwatches();
    }

    private void OnRerollClicked(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_theme.SourceImagePath) || !File.Exists(_theme.SourceImagePath))
        {
            return;
        }

        var newTheme = ArtworkPaletteExtractor.ExtractThemeFromImage(
            _theme.SourceImagePath,
            _theme.SourceArtworkTitle,
            _theme.SourceArtworkArtist);

        if (newTheme is null) return;

        _theme.CopyFrom(newTheme);

        BuildPaletteSection();
        UpdateSwatches();
    }

    private void UpdateSwatches()
    {
        // Color swatches preview
        PaperSwatch.Background = BrushFromHex(_theme.PaperColor);
        CardSwatch.Background = BrushFromHex(_theme.CardColor);
        AccentSwatch.Background = BrushFromHex(_theme.AccentColor);
        InkSwatch.Background = BrushFromHex(_theme.InkColor);
        HeaderSwatch.Background = BrushFromHex(_theme.HeaderBgColor);

        // Update atmosphere badge & label
        if (_theme.IsDarkTheme)
        {
            AtmosphereBadge.Background = new SolidColorBrush(Color.Parse("#2A2226"));
            AtmosphereLabel.Text = "🌙 Notturno (Testo Chiaro)";
            AtmosphereLabel.Foreground = new SolidColorBrush(Color.Parse("#FFFDF9"));
        }
        else if (_theme.AtmosphereName == "Carta d'Autore")
        {
            AtmosphereBadge.Background = new SolidColorBrush(Color.Parse("#EFE4D6"));
            AtmosphereLabel.Text = "📜 Carta d'Autore";
            AtmosphereLabel.Foreground = new SolidColorBrush(Color.Parse("#3D322B"));
        }
        else
        {
            AtmosphereBadge.Background = BrushFromHex(_theme.SageColor);
            AtmosphereLabel.Text = "☀️ Luminoso";
            AtmosphereLabel.Foreground = BrushFromHex(_theme.InkColor);
        }

        // Highlight selected accent in palette items
        foreach (var (border, hex) in _paletteItems)
        {
            bool isSelected = string.Equals(hex, _theme.AccentColor, StringComparison.OrdinalIgnoreCase);
            border.BorderThickness = new Thickness(isSelected ? 3 : 1);
            border.BorderBrush = isSelected
                ? new SolidColorBrush(Color.Parse("#D9480F"))
                : new SolidColorBrush(Color.FromArgb(90, 128, 128, 128));
        }
    }

    private static IBrush BrushFromHex(string hex) =>
        Color.TryParse(hex, out var c) ? new SolidColorBrush(c) : Brushes.Gray;

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        ThemeNameBox.Focus();
        ThemeNameBox.SelectAll();
    }

    private void OnNameKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            OnSaveAndApplyClicked(sender, e);
        }
        else if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e)
    {
        Confirmed = false;
        Close();
    }

    private void OnSaveOnlyClicked(object? sender, RoutedEventArgs e)
    {
        SaveAndClose(apply: false);
    }

    private void OnSaveAndApplyClicked(object? sender, RoutedEventArgs e)
    {
        SaveAndClose(apply: true);
    }

    private void SaveAndClose(bool apply)
    {
        var name = ThemeNameBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(name))
        {
            _theme.Name = name;
        }

        Confirmed = true;
        ApplyImmediately = apply;
        Close();
    }
}
