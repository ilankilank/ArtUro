using AtelierIndexDesktop.Themes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Application = Avalonia.Application;

namespace AtelierIndexDesktop;

public enum AppThemeMode
{
    Amaranto, // Avorio e borgogna (default)
    Ottanio,  // Pietra e petrolio
    Custom    // Stile personalizzato ricavato da opera
}

public static class AvaloniaThemeManager
{
    public static FontFamily EditorialSerif { get; } = new(OperatingSystem.IsAndroid() ? "Noto Serif, serif, Georgia" : "Georgia");
    public static AppThemeMode CurrentMode { get; private set; } = AppThemeMode.Amaranto;
    public static CustomTheme? CurrentCustomTheme { get; private set; }

    public static event Action<AppThemeMode>? ThemeChanged;

    private static readonly Dictionary<AppThemeMode, WindowIcon> Icons = [];

    public static SolidColorBrush Brush(string key) =>
        Application.Current?.Resources[key] as SolidColorBrush
        ?? throw new InvalidOperationException($"Theme brush '{key}' is not initialized.");

    public static void ApplyTheme(AppThemeMode mode)
    {
        CurrentMode = mode;
        if (mode != AppThemeMode.Custom) CurrentCustomTheme = null;
        var res = Application.Current?.Resources;
        if (res is null) return;
        res["GuideGlowColor"] = Color.Parse(mode == AppThemeMode.Amaranto ? "#FFE0B5" : "#BCEEF0");

        void SetBrush(string key, string color)
        {
            // Keep the brush object alive: programmatically created reader content and
            // existing bindings must update too, without rebuilding their controls.
            if (res.TryGetValue(key, out var existing) && existing is SolidColorBrush brush)
                brush.Color = Color.Parse(color);
            else
                res[key] = new SolidColorBrush(Color.Parse(color));
        }

        if (mode == AppThemeMode.Amaranto)
        {
            // Avorio e borgogna
            SetBrush("InkBrush", "#30282A");
            SetBrush("InkHoverBrush", "#43383B");
            SetBrush("PaperBrush", "#F6F2EC");
            SetBrush("CardBrush", "#FFFDF9");
            SetBrush("SageBrush", "#EDE1E5");
            SetBrush("VermilionBrush", "#8C3E52");
            SetBrush("VermilionHoverBrush", "#A34A60");
            SetBrush("BorderSubtleBrush", "#E5DDD4");
            SetBrush("TextMutedBrush", "#706265");

            // Secondary & Interactive Controls
            SetBrush("ControlHoverBrush", "#F6EFF2");
            SetBrush("SecondaryHoverBrush", "#F6EFF2");
            SetBrush("ButtonSecondaryBorderBrush", "#D8CAD0");
            SetBrush("ButtonSecondaryHoverBorderBrush", "#8C3E52");

            // Header Elements & Buttons
            SetBrush("HeaderBackgroundBrush", "#30282A");
            SetBrush("HeaderBorderBrush", "#221C1E");
            SetBrush("HeaderForegroundBrush", "#FFFDF9");
            SetBrush("HeaderSubtextBrush", "#EDE1E5");

            SetBrush("HeaderActionBrush", "#42373A");
            SetBrush("HeaderActionBorderBrush", "#5A4B50");
            SetBrush("HeaderActionHoverBrush", "#54464A");
            SetBrush("HeaderActionHoverBorderBrush", "#8C3E52");

            SetBrush("HeaderModeActiveBrush", "#8C3E52");
            SetBrush("HeaderModeActiveHoverBrush", "#A34A60");
            SetBrush("HeaderModeInactiveBrush", "#231D1E");
            SetBrush("HeaderModeInactiveTextBrush", "#EDE1E5");
            SetBrush("HeaderModeInactiveBorderBrush", "#42373A");
            SetBrush("HeaderModeInactiveHoverBrush", "#3D3235");
            SetBrush("HeaderModeInactiveHoverBorderBrush", "#8C3E52");

            SetBrush("HeaderDividerBrush", "#4A3C40");
        }
        else
        {
            // Pietra e petrolio (Petrolio, Ottanio, Ghiaccio, Azzurro pastello)
            SetBrush("InkBrush", "#203438");
            SetBrush("InkHoverBrush", "#2E484D");
            SetBrush("PaperBrush", "#F0F3F2");
            SetBrush("CardBrush", "#FCFEFD");
            SetBrush("SageBrush", "#DCEBEC");
            SetBrush("VermilionBrush", "#176B72");
            SetBrush("VermilionHoverBrush", "#1E838B");
            SetBrush("BorderSubtleBrush", "#D3DFDE");
            SetBrush("TextMutedBrush", "#50686C");

            // Secondary & Interactive Controls
            SetBrush("ControlHoverBrush", "#E8F3F4");
            SetBrush("SecondaryHoverBrush", "#E8F3F4");
            SetBrush("ButtonSecondaryBorderBrush", "#B5CED0");
            SetBrush("ButtonSecondaryHoverBorderBrush", "#176B72");

            // Header Elements & Buttons
            SetBrush("HeaderBackgroundBrush", "#203438");
            SetBrush("HeaderBorderBrush", "#142225");
            SetBrush("HeaderForegroundBrush", "#FCFEFD");
            SetBrush("HeaderSubtextBrush", "#DCEBEC");

            SetBrush("HeaderActionBrush", "#2B454A");
            SetBrush("HeaderActionBorderBrush", "#3A5C63");
            SetBrush("HeaderActionHoverBrush", "#3B5E65");
            SetBrush("HeaderActionHoverBorderBrush", "#176B72");

            SetBrush("HeaderModeActiveBrush", "#176B72");
            SetBrush("HeaderModeActiveHoverBrush", "#1E838B");
            SetBrush("HeaderModeInactiveBrush", "#162427");
            SetBrush("HeaderModeInactiveTextBrush", "#DCEBEC");
            SetBrush("HeaderModeInactiveBorderBrush", "#2B454A");
            SetBrush("HeaderModeInactiveHoverBrush", "#2E494E");
            SetBrush("HeaderModeInactiveHoverBorderBrush", "#176B72");

            SetBrush("HeaderDividerBrush", "#2F4D53");
        }

#if !ANDROID && !IOS
        if (!Icons.TryGetValue(mode, out var icon))
        {
            var name = mode == AppThemeMode.Ottanio ? "ottanio" : "amaranto";
            using var stream = AssetLoader.Open(new Uri($"avares://ArtUro/Assets/ArtUro-{name}.ico"));
            Icons[mode] = icon = new WindowIcon(stream);
        }
        res["ApplicationIcon"] = icon;
#endif
        UpdateReaderColors();
        ThemeChanged?.Invoke(CurrentMode);
    }

    public static void ApplyCustomTheme(CustomTheme theme)
    {
        CurrentMode = AppThemeMode.Custom;
        CurrentCustomTheme = theme;
        var res = Application.Current?.Resources;
        if (res is null) return;

        res["GuideGlowColor"] = Color.Parse(theme.GuideGlowColor);

        void SetBrush(string key, string color)
        {
            if (res.TryGetValue(key, out var existing) && existing is SolidColorBrush brush)
                brush.Color = Color.Parse(color);
            else
                res[key] = new SolidColorBrush(Color.Parse(color));
        }

        SetBrush("InkBrush", theme.InkColor);
        SetBrush("InkHoverBrush", theme.InkHoverColor);
        SetBrush("PaperBrush", theme.PaperColor);
        SetBrush("CardBrush", theme.CardColor);
        SetBrush("SageBrush", theme.SageColor);
        SetBrush("VermilionBrush", theme.AccentColor);
        SetBrush("VermilionHoverBrush", theme.AccentHoverColor);
        SetBrush("BorderSubtleBrush", theme.BorderSubtleColor);
        SetBrush("TextMutedBrush", theme.TextMutedColor);

        SetBrush("ControlHoverBrush", theme.ControlHoverColor);
        SetBrush("SecondaryHoverBrush", theme.SecondaryHoverColor);
        SetBrush("ButtonSecondaryBorderBrush", theme.ButtonSecondaryBorderColor);
        SetBrush("ButtonSecondaryHoverBorderBrush", theme.ButtonSecondaryHoverBorderColor);

        SetBrush("HeaderBackgroundBrush", theme.HeaderBgColor);
        SetBrush("HeaderBorderBrush", theme.HeaderBorderColor);
        SetBrush("HeaderForegroundBrush", theme.HeaderTextColor);
        SetBrush("HeaderSubtextBrush", theme.HeaderSubtextColor);

        SetBrush("HeaderActionBrush", theme.HeaderActionColor);
        SetBrush("HeaderActionBorderBrush", theme.HeaderActionBorderColor);
        SetBrush("HeaderActionHoverBrush", theme.HeaderActionHoverColor);
        SetBrush("HeaderActionHoverBorderBrush", theme.HeaderActionHoverBorderColor);

        SetBrush("HeaderModeActiveBrush", theme.HeaderModeActiveColor);
        SetBrush("HeaderModeActiveHoverBrush", theme.HeaderModeActiveHoverColor);
        SetBrush("HeaderModeInactiveBrush", theme.HeaderModeInactiveColor);
        SetBrush("HeaderModeInactiveTextBrush", theme.HeaderModeInactiveTextColor);
        SetBrush("HeaderModeInactiveBorderBrush", theme.HeaderModeInactiveBorderColor);
        SetBrush("HeaderModeInactiveHoverBrush", theme.HeaderModeInactiveHoverColor);
        SetBrush("HeaderModeInactiveHoverBorderBrush", theme.HeaderModeInactiveHoverBorderColor);

        SetBrush("HeaderDividerBrush", theme.HeaderDividerColor);

#if !ANDROID && !IOS
        if (!Icons.TryGetValue(AppThemeMode.Amaranto, out var icon))
        {
            using var stream = AssetLoader.Open(new Uri("avares://ArtUro/Assets/ArtUro-amaranto.ico"));
            Icons[AppThemeMode.Amaranto] = icon = new WindowIcon(stream);
        }
        res["ApplicationIcon"] = icon;
#endif
        UpdateReaderColors();
        ThemeChanged?.Invoke(CurrentMode);
    }

    private static void UpdateReaderColors()
    {
        var resources = Application.Current!.Resources;
        var ink = Brush("InkBrush").Color;
        var accent = Brush("VermilionBrush").Color;
        var backgrounds = new[] { Brush("CardBrush").Color, Brush("PaperBrush").Color, Brush("SageBrush").Color };
        Set("ReaderHeadingBrush", ReadableReaderColor(accent, ink, backgrounds));
        Set("ReaderEmphasisBrush", ReadableReaderColor(MixReaderColor(accent, ink, .35), ink, backgrounds));
        Set("ReaderPanelBrush", MixReaderColor(Brush("SageBrush").Color, Brush("CardBrush").Color, .6));

        void Set(string key, Color color)
        {
            if (resources.TryGetValue(key, out var value) && value is SolidColorBrush brush) brush.Color = color;
            else resources[key] = new SolidColorBrush(color);
        }
    }

    internal static Color ReadableReaderColor(Color candidate, Color ink, params Color[] backgrounds)
    {
        // Preserve the palette hue, then move toward its text color when the
        // artwork-derived accent is too pale for reading. Also supports dark themes.
        for (var step = 0; step <= 20; step++)
        {
            var color = MixReaderColor(candidate, ink, step / 20.0);
            if (backgrounds.All(background => ReaderContrast(color, background) >= 4.5)) return color;
        }
        return ink;
    }

    private static Color MixReaderColor(Color from, Color to, double amount) => Color.FromRgb(
        (byte)Math.Round(from.R + (to.R - from.R) * amount),
        (byte)Math.Round(from.G + (to.G - from.G) * amount),
        (byte)Math.Round(from.B + (to.B - from.B) * amount));

    internal static double ReaderContrast(Color foreground, Color background)
    {
        static double Linear(byte channel) { var value = channel / 255.0; return value <= .04045 ? value / 12.92 : Math.Pow((value + .055) / 1.055, 2.4); }
        static double Luminance(Color color) => .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        var first = Luminance(foreground); var second = Luminance(background);
        return (Math.Max(first, second) + .05) / (Math.Min(first, second) + .05);
    }
}
