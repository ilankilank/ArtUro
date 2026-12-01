namespace AtelierIndexDesktop.Collection.Services;

public static class CollectionPaths
{
    public static bool IsProviderPath(string? path) =>
        !string.IsNullOrWhiteSpace(path) && Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile;

    public static string Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try
        {
            if (IsProviderPath(path)) return new Uri(path).AbsoluteUri.TrimEnd('/');
            if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile) path = uri.LocalPath;
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        }
        catch
        {
            return path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    public static string Canonical(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        try
        {
            path = Normalize(path);
            if (string.IsNullOrEmpty(path) || IsProviderPath(path)) return path;
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root)) return path;
            var current = root;
            foreach (var part in path[root.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                var actualPart = part;
                if (OperatingSystem.IsMacOS() && Directory.Exists(current))
                {
                    var names = Directory.EnumerateFileSystemEntries(current).Select(Path.GetFileName).ToArray();
                    if (!names.Contains(part, StringComparer.Ordinal))
                        actualPart = names.FirstOrDefault(n => string.Equals(n, part, StringComparison.OrdinalIgnoreCase)) ?? part;
                }
                current = Path.Combine(current, actualPart);
                FileSystemInfo entry = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
                if (entry.Exists && entry.LinkTarget is not null)
                    current = entry.ResolveLinkTarget(true)?.FullName ?? current;
            }
            return Normalize(current);
        }
        catch
        {
            return path;
        }
    }

    public static bool Equal(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) && string.IsNullOrWhiteSpace(b)) return true;
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            var normA = Normalize(a);
            var normB = Normalize(b);
            return string.Equals(normA, normB,
                OperatingSystem.IsWindows() && !IsProviderPath(a) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsWithin(string? path, string? root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root)) return false;
        try
        {
            var normPath = Normalize(path);
            var normRoot = Normalize(root);
            if (string.IsNullOrEmpty(normPath) || string.IsNullOrEmpty(normRoot)) return false;
            var separator = IsProviderPath(normRoot) ? '/' : Path.DirectorySeparatorChar;
            var prefix = normRoot.TrimEnd(separator) + separator;
            return normPath.StartsWith(prefix,
                OperatingSystem.IsWindows() && !IsProviderPath(normRoot) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    public static bool IsInFolder(string? path, string? folder, bool includeSubfolders = true)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(folder)) return false;
        if (includeSubfolders) return IsWithin(path, folder);
        try
        {
            var normalized = Normalize(path);
            if (!IsProviderPath(normalized)) return Equal(Path.GetDirectoryName(normalized), folder);
            var separator = normalized.LastIndexOf('/');
            return separator >= 0 && Equal(normalized[..separator], folder);
        }
        catch { return false; }
    }
}
