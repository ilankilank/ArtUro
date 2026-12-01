namespace AtelierIndexDesktop;

internal enum ArtworkAccess
{
    Downloadable,
    ViewOnly,
    MetadataOnly
}

internal static class ArtworkRights
{
    // La licenza della scheda non autorizza automaticamente l'uso dell'immagine.
    internal static string? OpenImageLicense(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("https" or "http") ||
            !uri.Host.Equals("creativecommons.org", StringComparison.OrdinalIgnoreCase)) return null;
        var path = uri.AbsolutePath.TrimEnd('/').ToLowerInvariant();
        if (path == "/publicdomain/zero/1.0") return "CC0";
        if (path == "/publicdomain/mark/1.0") return "Public Domain Mark";
        foreach (var code in new[] { "by", "by-sa" })
            foreach (var version in new[] { "1.0", "2.0", "2.5", "3.0", "4.0" })
                if (path == $"/licenses/{code}/{version}") return $"CC {code.ToUpperInvariant()} {version}";
        return null;
    }

    internal static bool IsWebUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http";
}
