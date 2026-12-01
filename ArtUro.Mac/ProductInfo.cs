using System.Reflection;

namespace AtelierIndexDesktop;

public static class ProductInfo
{
    public static string Version { get; } = typeof(ProductInfo).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(ProductInfo).Assembly.GetName().Version?.ToString(3) ?? "—";

    public static string VersionBadge => "v" + Version;
    public static string DesktopTitle => $"ArtUro {Version} — Archivio Visivo d'Arte";
    public static string DesktopCaption => $"ArtUro {Version} · Edizione Desktop";
}
