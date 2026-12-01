using System.Text.Json;

namespace AtelierIndexDesktop.Themes;

public static class CustomThemeStore
{
    private static readonly object SyncLock = new();
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static event Action? ThemesChanged;

    private static string GetFilePath() =>
        Path.Combine(UiPreferencesStore.PreferencesDirectory, "custom-themes.json");

    public static IReadOnlyList<CustomTheme> GetAll()
    {
        lock (SyncLock)
        {
            try
            {
                var path = GetFilePath();
                if (!File.Exists(path)) return [];
                var json = File.ReadAllText(path);
                return JsonSerializer.Deserialize<List<CustomTheme>>(json, JsonOptions) ?? [];
            }
            catch
            {
                return [];
            }
        }
    }

    public static CustomTheme? GetById(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        return GetAll().FirstOrDefault(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    public static void Save(CustomTheme theme)
    {
        lock (SyncLock)
        {
            var list = GetAll().ToList();
            var existingIndex = list.FindIndex(t => string.Equals(t.Id, theme.Id, StringComparison.OrdinalIgnoreCase));
            if (existingIndex >= 0)
            {
                list[existingIndex] = theme;
            }
            else
            {
                list.Add(theme);
            }

            var dir = UiPreferencesStore.PreferencesDirectory;
            Directory.CreateDirectory(dir);
            var path = GetFilePath();
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(list, JsonOptions));
            File.Move(tmp, path, true);
        }
        ThemesChanged?.Invoke();
    }

    public static bool Delete(string id)
    {
        bool removed = false;
        lock (SyncLock)
        {
            var list = GetAll().ToList();
            var count = list.RemoveAll(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase));
            if (count > 0)
            {
                removed = true;
                var dir = UiPreferencesStore.PreferencesDirectory;
                Directory.CreateDirectory(dir);
                var path = GetFilePath();
                var tmp = path + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(list, JsonOptions));
                File.Move(tmp, path, true);
            }
        }
        if (removed) ThemesChanged?.Invoke();
        return removed;
    }
}
