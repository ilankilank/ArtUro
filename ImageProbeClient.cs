using System.Net;
using System.Net.Http.Headers;

namespace AtelierIndexDesktop;

internal static class ImageProbeClient
{
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly SemaphoreSlim Slots = new(4, 4);

    public static async Task<ImageProbe> ProbeAsync(
        string url,
        string? referer,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(url)) return ImageProbe.Empty;
        await Slots.WaitAsync(cancellationToken);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(0, 131_071);
            if (Uri.TryCreate(referer, UriKind.Absolute, out var referrer)) request.Headers.Referrer = referrer;
            request.Headers.TryAddWithoutValidation("Accept", "image/avif,image/webp,image/apng,image/*,*/*;q=0.8");
            using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if (!response.IsSuccessStatusCode) return ImageProbe.Empty;
            var bytes = response.Content.Headers.ContentRange?.Length ?? response.Content.Headers.ContentLength ?? 0;
            var mime = response.Content.Headers.ContentType?.MediaType ?? MimeFromUrl(url);
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var buffer = new MemoryStream();
            var block = new byte[16_384];
            while (buffer.Length < 131_072)
            {
                var wanted = (int)Math.Min(block.Length, 131_072 - buffer.Length);
                var read = await stream.ReadAsync(block.AsMemory(0, wanted), cancellationToken);
                if (read == 0) break;
                buffer.Write(block, 0, read);
            }
            var dimensions = ReadDimensions(buffer.ToArray());
            return new ImageProbe(dimensions.Width, dimensions.Height, bytes, mime);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return ImageProbe.Empty;
        }
        finally
        {
            Slots.Release();
        }
    }

    private static (int Width, int Height) ReadDimensions(byte[] data)
    {
        if (data.Length >= 24 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
            return (ReadBigEndian(data, 16), ReadBigEndian(data, 20));
        if (data.Length >= 10 && data[0] == 'G' && data[1] == 'I' && data[2] == 'F')
            return (data[6] | data[7] << 8, data[8] | data[9] << 8);
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return (0, 0);

        var offset = 2;
        while (offset + 8 < data.Length)
        {
            if (data[offset] != 0xFF) { offset++; continue; }
            var marker = data[offset + 1];
            offset += 2;
            if (marker is 0xD8 or 0xD9 || marker is >= 0xD0 and <= 0xD7) continue;
            if (offset + 2 > data.Length) break;
            var length = data[offset] << 8 | data[offset + 1];
            if (length < 2 || offset + length > data.Length) break;
            var frame = marker is >= 0xC0 and <= 0xC3 or >= 0xC5 and <= 0xC7
                or >= 0xC9 and <= 0xCB or >= 0xCD and <= 0xCF;
            if (frame && length >= 7)
                return (data[offset + 5] << 8 | data[offset + 6], data[offset + 3] << 8 | data[offset + 4]);
            offset += length;
        }
        return (0, 0);
    }

    private static int ReadBigEndian(byte[] data, int offset) =>
        data[offset] << 24 | data[offset + 1] << 16 | data[offset + 2] << 8 | data[offset + 3];

    private static string MimeFromUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "image/jpeg";
        return Path.GetExtension(uri.AbsolutePath).ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            ".tif" or ".tiff" => "image/tiff",
            _ => "image/jpeg"
        };
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(12),
            PooledConnectionLifetime = TimeSpan.FromMinutes(8)
        }) { Timeout = TimeSpan.FromSeconds(45) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 ArtUro/2.6.0");
        return client;
    }
}
