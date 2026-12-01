namespace AtelierIndexDesktop.Themes;

public sealed class CustomTheme
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string SourceArtworkTitle { get; set; } = string.Empty;
    public string SourceArtworkArtist { get; set; } = string.Empty;
    public string SourceImagePath { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public List<string> ExtractedPalette { get; set; } = [];
    public bool IsDarkTheme { get; set; }
    public string AtmosphereName { get; set; } = "Luminoso";

    // Palette cromatica principale
    public string AccentColor { get; set; } = "#8C3E52";
    public string AccentHoverColor { get; set; } = "#A34A60";
    public string PaperColor { get; set; } = "#F6F2EC";
    public string CardColor { get; set; } = "#FFFDF9";
    public string InkColor { get; set; } = "#30282A";
    public string InkHoverColor { get; set; } = "#43383B";
    public string SageColor { get; set; } = "#EDE1E5";
    public string BorderSubtleColor { get; set; } = "#E5DDD4";
    public string TextMutedColor { get; set; } = "#706265";

    // Controlli secondari & interattivi
    public string ControlHoverColor { get; set; } = "#F6EFF2";
    public string SecondaryHoverColor { get; set; } = "#F6EFF2";
    public string ButtonSecondaryBorderColor { get; set; } = "#D8CAD0";
    public string ButtonSecondaryHoverBorderColor { get; set; } = "#8C3E52";

    // Barra superiore / Header
    public string HeaderBgColor { get; set; } = "#30282A";
    public string HeaderBorderColor { get; set; } = "#221C1E";
    public string HeaderTextColor { get; set; } = "#FFFDF9";
    public string HeaderSubtextColor { get; set; } = "#EDE1E5";
    public string HeaderActionColor { get; set; } = "#42373A";
    public string HeaderActionBorderColor { get; set; } = "#5A4B50";
    public string HeaderActionHoverColor { get; set; } = "#54464A";
    public string HeaderActionHoverBorderColor { get; set; } = "#8C3E52";
    public string HeaderModeActiveColor { get; set; } = "#8C3E52";
    public string HeaderModeActiveHoverColor { get; set; } = "#A34A60";
    public string HeaderModeInactiveColor { get; set; } = "#231D1E";
    public string HeaderModeInactiveTextColor { get; set; } = "#EDE1E5";
    public string HeaderModeInactiveBorderColor { get; set; } = "#42373A";
    public string HeaderModeInactiveHoverColor { get; set; } = "#3D3235";
    public string HeaderModeInactiveHoverBorderColor { get; set; } = "#8C3E52";
    public string HeaderDividerColor { get; set; } = "#4A3C40";

    // Alone luminoso di benvenuto
    public string GuideGlowColor { get; set; } = "#FFE0B5";

    public void CopyFrom(CustomTheme other)
    {
        ExtractedPalette = new List<string>(other.ExtractedPalette);
        IsDarkTheme = other.IsDarkTheme;
        AtmosphereName = other.AtmosphereName;
        AccentColor = other.AccentColor;
        AccentHoverColor = other.AccentHoverColor;
        PaperColor = other.PaperColor;
        CardColor = other.CardColor;
        InkColor = other.InkColor;
        InkHoverColor = other.InkHoverColor;
        SageColor = other.SageColor;
        BorderSubtleColor = other.BorderSubtleColor;
        TextMutedColor = other.TextMutedColor;
        ControlHoverColor = other.ControlHoverColor;
        SecondaryHoverColor = other.SecondaryHoverColor;
        ButtonSecondaryBorderColor = other.ButtonSecondaryBorderColor;
        ButtonSecondaryHoverBorderColor = other.ButtonSecondaryHoverBorderColor;
        HeaderBgColor = other.HeaderBgColor;
        HeaderBorderColor = other.HeaderBorderColor;
        HeaderTextColor = other.HeaderTextColor;
        HeaderSubtextColor = other.HeaderSubtextColor;
        HeaderActionColor = other.HeaderActionColor;
        HeaderActionBorderColor = other.HeaderActionBorderColor;
        HeaderActionHoverColor = other.HeaderActionHoverColor;
        HeaderActionHoverBorderColor = other.HeaderActionHoverBorderColor;
        HeaderModeActiveColor = other.HeaderModeActiveColor;
        HeaderModeActiveHoverColor = other.HeaderModeActiveHoverColor;
        HeaderModeInactiveColor = other.HeaderModeInactiveColor;
        HeaderModeInactiveTextColor = other.HeaderModeInactiveTextColor;
        HeaderModeInactiveBorderColor = other.HeaderModeInactiveBorderColor;
        HeaderModeInactiveHoverColor = other.HeaderModeInactiveHoverColor;
        HeaderModeInactiveHoverBorderColor = other.HeaderModeInactiveHoverBorderColor;
        HeaderDividerColor = other.HeaderDividerColor;
        GuideGlowColor = other.GuideGlowColor;
    }
}
