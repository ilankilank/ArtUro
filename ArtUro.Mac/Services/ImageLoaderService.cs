using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;

namespace AtelierIndexDesktop;

internal static class ImageLoaderService
{
    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        AutomaticDecompression = System.Net.DecompressionMethods.All
    })
    {
        Timeout = TimeSpan.FromSeconds(20)
    };

    private const int TargetThumbnailWidth = 480;
    private const int MaxMemoryCacheEntries = 48;
    private static readonly object CacheLock = new();
    private static readonly Dictionary<string, LinkedListNode<CacheEntry>> CacheMap = new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<CacheEntry> CacheOrder = new();
    private static readonly SemaphoreSlim DownloadThrottle = new(6, 6);

    private sealed record CacheEntry(string Url, Bitmap Bitmap);

    static ImageLoaderService()
    {
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("ArtUro/2.6.0 (Mac Desktop; +https://github.com)");
    }

    // Caller owns the result. Reader pages must not reuse the 480px thumbnail cache.
    public static async Task<Bitmap?> LoadReaderPageAsync(string url, CancellationToken ct)
    {
        url = IiifClient.NormalizeLegacyArticImageUrl(url);
        await DownloadThrottle.WaitAsync(ct);
        try
        {
            using var response = await GetImageAsync(url, ct);
            if (!response.IsSuccessStatusCode) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory, ct);
            ct.ThrowIfCancellationRequested(); memory.Position = 0;
            return await Task.Run(() => Bitmap.DecodeToWidth(memory, 1800, BitmapInterpolationMode.MediumQuality), ct);
        }
        finally { DownloadThrottle.Release(); }
    }

    public static Bitmap? GetFromMemoryCache(string url)
    {
        lock (CacheLock)
        {
            if (CacheMap.TryGetValue(url, out var node))
            {
                CacheOrder.Remove(node);
                CacheOrder.AddFirst(node);
                return node.Value.Bitmap;
            }
            return null;
        }
    }

    public static void SetCache(string url, Bitmap bitmap)
    {
        lock (CacheLock)
        {
            if (CacheMap.TryGetValue(url, out var existingNode))
            {
                CacheOrder.Remove(existingNode);
                CacheOrder.AddFirst(existingNode);
                return;
            }

            while (CacheOrder.Count >= MaxMemoryCacheEntries)
            {
                var oldest = CacheOrder.Last;
                if (oldest is null) break;
                CacheOrder.RemoveLast();
                CacheMap.Remove(oldest.Value.Url);
            }

            var newNode = new LinkedListNode<CacheEntry>(new CacheEntry(url, bitmap));
            CacheOrder.AddFirst(newNode);
            CacheMap[url] = newNode;
        }
    }

    public static void ClearMemoryCache()
    {
        lock (CacheLock)
        {
            CacheMap.Clear();
            CacheOrder.Clear();
        }
    }

    public static async Task<Bitmap?> LoadImageAsync(string? url, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url) || !ArtworkRights.IsWebUrl(url)) return null;
        url = IiifClient.NormalizeLegacyArticImageUrl(url);

        var cached = GetFromMemoryCache(url);
        if (cached is not null) return cached;

        var localPath = GetDiskCachePath(url);
        if (File.Exists(localPath))
        {
            try
            {
                var bitmap = await Task.Run(() =>
                {
                    using var fileStream = File.OpenRead(localPath);
                    return Bitmap.DecodeToWidth(fileStream, TargetThumbnailWidth, BitmapInterpolationMode.MediumQuality);
                }, cancellationToken);

                if (bitmap is not null)
                {
                    SetCache(url, bitmap);
                    return bitmap;
                }
            }
            catch
            {
                // File danneggiato o parziale: verrà riscaricato
                try { File.Delete(localPath); } catch { }
            }
        }

        await DownloadThrottle.WaitAsync(cancellationToken);
        try
        {
            using var response = await GetImageAsync(url, cancellationToken);
            if (!response.IsSuccessStatusCode) return null;

            var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            if (bytes.Length < 16) return null;

            // Salva su disco per riuso immediato
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(localPath)!);
                await File.WriteAllBytesAsync(localPath, bytes, cancellationToken);
            }
            catch { }

            var decoded = await Task.Run(() =>
            {
                using var mem = new MemoryStream(bytes);
                return Bitmap.DecodeToWidth(mem, TargetThumbnailWidth, BitmapInterpolationMode.MediumQuality);
            }, cancellationToken);

            if (decoded is not null)
            {
                SetCache(url, decoded);
            }
            return decoded;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            DownloadThrottle.Release();
        }
    }

    private static async Task<HttpResponseMessage> GetImageAsync(string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && OpenAccessRequestPolicies.IsArticUrl(uri))
        {
            await OpenAccessRequestPolicies.Artic.WaitAsync(cancellationToken);
            request.Headers.TryAddWithoutValidation("AIC-User-Agent", $"ArtUro/{ProductInfo.Version}");
        }
        return await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
    }

    private static string GetDiskCachePath(string url)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant();
        var cacheRoot = Path.Combine(
            Environment.GetEnvironmentVariable("ARTURO_TEST_DATA_DIRECTORY") ??
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtelierIndex"),
            "cache-v14", "thumbnails");
        return Path.Combine(cacheRoot, hash[..2], hash + ".img");
    }
}
