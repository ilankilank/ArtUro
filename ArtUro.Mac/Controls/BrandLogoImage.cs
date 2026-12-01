using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace AtelierIndexDesktop.Controls;

/// <summary>Renders the original logo at the actual device-pixel size, including high-DPI displays.</summary>
public sealed class BrandLogoImage : Image
{
    private TopLevel? _topLevel;
    private Bitmap? _bitmap;
    private (AppThemeMode Mode, string CustomThemeId, int Pixels)? _rendered;

    public BrandLogoImage()
    {
        UseLayoutRounding = true;
        Stretch = Stretch.Uniform;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.HighQuality);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is not null) _topLevel.ScalingChanged += OnScalingChanged;
        AvaloniaThemeManager.ThemeChanged += OnThemeChanged;
        RefreshLogo();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        AvaloniaThemeManager.ThemeChanged -= OnThemeChanged;
        if (_topLevel is not null) _topLevel.ScalingChanged -= OnScalingChanged;
        _topLevel = null;
        Source = null;
        _bitmap?.Dispose();
        _bitmap = null;
        _rendered = null;
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BoundsProperty || change.Property == WidthProperty || change.Property == HeightProperty)
            RefreshLogo();
    }

    private void OnScalingChanged(object? sender, EventArgs e) => RefreshLogo();
    private void OnThemeChanged(AppThemeMode mode) => RefreshLogo();

    internal void RefreshLogo()
    {
        var width = Bounds.Width > 0 ? Bounds.Width : Width;
        var height = Bounds.Height > 0 ? Bounds.Height : Height;
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0) return;
        var pixels = Math.Clamp((int)Math.Round(Math.Min(width, height) * (_topLevel?.RenderScaling ?? 1)), 1, 1024);
        var key = (AvaloniaThemeManager.CurrentMode, AvaloniaThemeManager.CurrentCustomTheme?.Id ?? string.Empty, pixels);
        if (_rendered == key && Source is not null) return;

        var next = CreateLogo(key.Item1, pixels);
        var previous = _bitmap;
        _bitmap = next;
        _rendered = key;
        Source = next;
        previous?.Dispose();
    }

    internal static Bitmap CreateLogo(AppThemeMode mode, int pixels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pixels);
        var name = "amaranto";
        if (mode == AppThemeMode.Ottanio)
        {
            name = "ottanio";
        }
        else if (mode == AppThemeMode.Custom && AvaloniaThemeManager.CurrentCustomTheme is not null)
        {
            if (Color.TryParse(AvaloniaThemeManager.CurrentCustomTheme.AccentColor, out var accentColor))
            {
                var sk = new SkiaSharp.SKColor(accentColor.R, accentColor.G, accentColor.B);
                sk.ToHsl(out float h, out _, out _);
                if (h >= 130f && h <= 255f)
                    name = "ottanio";
            }
        }

        using var stream = AssetLoader.Open(new Uri($"avares://{typeof(BrandLogoImage).Assembly.GetName().Name}/Assets/ArtUro-logo-{name}.png"));
        var bitmap = new Bitmap(stream);
        try
        {
            // A single GPU draw from 512 px to 44 px samples too few source pixels, even
            // with cubic interpolation. Halving first preserves thin lines and alpha edges.
            while (bitmap.PixelSize.Width > pixels * 2)
            {
                var size = Math.Max(pixels, bitmap.PixelSize.Width / 2);
                var next = bitmap.CreateScaledBitmap(new PixelSize(size, size), BitmapInterpolationMode.HighQuality);
                bitmap.Dispose();
                bitmap = next;
            }
            if (bitmap.PixelSize.Width != pixels)
            {
                var next = bitmap.CreateScaledBitmap(new PixelSize(pixels, pixels), BitmapInterpolationMode.HighQuality);
                bitmap.Dispose();
                bitmap = next;
            }
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }
}
