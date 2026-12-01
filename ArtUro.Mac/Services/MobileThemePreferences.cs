using AtelierIndexDesktop.Themes;

namespace AtelierIndexDesktop.Services;

internal static class MobileThemePreferences
{
    public static void Restore()
    {
        var key = UiPreferencesStore.Load().Theme;
        if (key.StartsWith("custom:", StringComparison.OrdinalIgnoreCase) && CustomThemeStore.GetById(key[7..]) is { } custom)
            AvaloniaThemeManager.ApplyCustomTheme(custom);
        else
            AvaloniaThemeManager.ApplyTheme(string.Equals(key, "Ottanio", StringComparison.OrdinalIgnoreCase) ? AppThemeMode.Ottanio : AppThemeMode.Amaranto);
    }

    public static void Apply(string key)
    {
        // Persist only a valid choice; a removed custom theme falls back to Amaranto.
        if (key.StartsWith("custom:") && CustomThemeStore.GetById(key[7..]) is null) key = "Amaranto";
        UiPreferencesStore.Save(UiPreferencesStore.Load() with { Theme = key });
        Restore();
    }
}
