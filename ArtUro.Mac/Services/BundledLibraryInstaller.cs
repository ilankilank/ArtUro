using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace AtelierIndexDesktop;

internal static class BundledLibraryInstaller
{
    internal sealed record Entry(string RelativePath, Func<Stream> Open);
    private static readonly object CacheGate = new();
    private sealed record PackageEdition(string Revision, string Directory);

    public static string InstallCached(string libraryRoot, string packageRevision, Func<IEnumerable<Entry>> entries)
    {
        lock (CacheGate)
        {
            libraryRoot = Path.GetFullPath(libraryRoot);
            var pointer = Path.Combine(libraryRoot, ".current-package.json");
            try
            {
                if (File.Exists(pointer) && JsonSerializer.Deserialize<PackageEdition>(File.ReadAllText(pointer)) is { } saved && saved.Revision == packageRevision)
                {
                    var directory = Path.GetFullPath(saved.Directory);
                    if (directory.StartsWith(libraryRoot + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(Path.Combine(directory, ".complete.json")))
                        return directory;
                }
            }
            catch (Exception error) when (error is IOException or JsonException or ArgumentException)
            { System.Diagnostics.Trace.WriteLine($"Biblioteca: cache edizione non disponibile: {error.Message}"); }

            // The package revision changes on Android updates. Hash and unpack
            // only then; repeated cold starts need not read every bundled essay.
            var destination = Install(libraryRoot, entries());
            File.WriteAllText(pointer + ".new", JsonSerializer.Serialize(new PackageEdition(packageRevision, destination)));
            File.Move(pointer + ".new", pointer, true);
            return destination;
        }
    }

    public static string Install(string libraryRoot, IEnumerable<Entry> entries)
    {
        libraryRoot = Path.GetFullPath(libraryRoot);
        Directory.CreateDirectory(libraryRoot);
        var contents = entries.OrderBy(e => e.RelativePath, StringComparer.Ordinal).ToList();
        if (contents.Count == 0) throw new IOException("La Biblioteca inclusa nell'app è vuota.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var entry in contents)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(entry.RelativePath + "\0"));
            using var source = entry.Open(); hash.AppendData(SHA256.HashData(source));
        }
        var version = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        var destination = Path.Combine(libraryRoot, version);
        var completeMarker = Path.Combine(destination, ".complete.json");
        if (!File.Exists(completeMarker))
        {
            Directory.CreateDirectory(destination);
            foreach (var entry in contents)
            {
                var target = Path.GetFullPath(Path.Combine(destination, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(destination + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                    throw new IOException("Percorso della Biblioteca non valido.");
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                using (var source = entry.Open())
                using (var output = File.Create(target + ".new")) source.CopyTo(output);
                File.Move(target + ".new", target, true);
            }
            File.WriteAllText(completeMarker + ".new", JsonSerializer.Serialize(new { version, files = contents.Count }));
            File.Move(completeMarker + ".new", completeMarker, true);
        }
        // Previous complete editions remain readable if installation is interrupted.
        return destination;
    }
}
