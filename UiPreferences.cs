using System.Text.Json;

namespace AtelierIndexDesktop;

internal sealed record UiPreferences(
    int SidebarWidth = 340,
    string LibraryPath = "",
    string LastLibraryDocument = "",
    bool SidebarExpanded = false,
    double ReaderWidthRatio = 0.5,
    string WorkspaceView = "Split",
    string Theme = "Amaranto",
    bool CollectionSidebarVisible = true,
    bool HasOpenedGuide = false,
    string LibraryReaderStyle = "Essenziale",
    double LibraryReaderFontSize = 17,
    double LibraryReaderLineSpacing = 1.7,
    int LibraryReaderLineLength = 66,
    int MobileLeftPage = 0,
    int MobileRightPage = 1,
    double MobilePaneRatio = 0.5,
    bool HasOpenedTabletGuide = false,
    bool LargeMobileToolbarButtons = false);

internal static class UiPreferencesStore
{
    internal static readonly string PreferencesDirectory = ResolvePreferencesDirectory();
    private static readonly string PreferencesPath = Path.Combine(PreferencesDirectory, "ui-preferences.json");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static UiPreferences Load()
    {
        try
        {
            if (!File.Exists(PreferencesPath)) return new UiPreferences();
            return JsonSerializer.Deserialize<UiPreferences>(File.ReadAllText(PreferencesPath), JsonOptions)
                ?? new UiPreferences();
        }
        catch
        {
            return new UiPreferences();
        }
    }

    public static void Save(UiPreferences preferences)
    {
        Directory.CreateDirectory(PreferencesDirectory);
        var temporaryPath = PreferencesPath + ".new";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(preferences, JsonOptions));
        File.Move(temporaryPath, PreferencesPath, true);
    }

    public static string? CustomLibraryPath { get; set; }

    public static string ResolveLibraryPath(UiPreferences preferences)
    {
        if (!string.IsNullOrWhiteSpace(CustomLibraryPath) && IsLibraryDirectory(CustomLibraryPath))
            return Path.GetFullPath(CustomLibraryPath);

        var testPath = Environment.GetEnvironmentVariable("ARTURO_LIBRARY_PATH");
        if (IsLibraryDirectory(testPath)) return Path.GetFullPath(testPath!);

        // 1. Cartella "Biblioteca" portabile nella stessa directory dell'eseguibile
        var portablePath = Path.Combine(AppContext.BaseDirectory, "Biblioteca");
        if (IsLibraryDirectory(portablePath)) return Path.GetFullPath(portablePath);

        var domainPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Biblioteca");
        if (IsLibraryDirectory(domainPath)) return Path.GetFullPath(domainPath);

        // macOS App Bundle Resources fallback
        var macResourcesPath = Path.Combine(AppContext.BaseDirectory, "..", "Resources", "Biblioteca");
        if (IsLibraryDirectory(macResourcesPath)) return Path.GetFullPath(macResourcesPath);

        // 2. Cartella "Biblioteca" nella working directory
        var currentDirBiblioteca = Path.Combine(Directory.GetCurrentDirectory(), "Biblioteca");
        if (IsLibraryDirectory(currentDirBiblioteca)) return Path.GetFullPath(currentDirBiblioteca);

        // 3. Documenti/Antigravity/Arte/Biblioteca
        var defaultArteBiblioteca = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Antigravity",
            "Arte",
            "Biblioteca");
        if (IsLibraryDirectory(defaultArteBiblioteca)) return Path.GetFullPath(defaultArteBiblioteca);

        // 4. LocalApplicationData e Personal (Android e storage isolato per app)
        var localAppDataPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Biblioteca");
        if (IsLibraryDirectory(localAppDataPath)) return Path.GetFullPath(localAppDataPath);

        var personalPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Personal),
            "Biblioteca");
        if (IsLibraryDirectory(personalPath)) return Path.GetFullPath(personalPath);

        // 5. Preferenza personalizzata salvata
        if (IsLibraryDirectory(preferences.LibraryPath)) return Path.GetFullPath(preferences.LibraryPath);

        // 6. Fallback su Arte
        var authoringPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Antigravity",
            "Arte");
        return Directory.Exists(authoringPath) ? Path.GetFullPath(authoringPath) : string.Empty;
    }

    private static bool IsLibraryDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        try 
        { 
            var fullPath = Path.GetFullPath(path);
            return Directory.Exists(fullPath) && Directory.EnumerateFiles(fullPath, "*.md", SearchOption.AllDirectories).Any(); 
        }
        catch { return false; }
    }

    private static string ResolvePreferencesDirectory()
    {
        var testDirectory = Environment.GetEnvironmentVariable("ARTURO_TEST_DATA_DIRECTORY");
        return string.IsNullOrWhiteSpace(testDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtelierIndex")
            : Path.GetFullPath(testDirectory);
    }
}
