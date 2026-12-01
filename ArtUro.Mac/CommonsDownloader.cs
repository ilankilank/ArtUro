using System.Net;
using System.Text.RegularExpressions;

namespace AtelierIndexDesktop;

internal static class CommonsClient
{
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly RequestPacer WikimediaPacer = new(TimeSpan.FromMilliseconds(300));
    private static string _contactEmail = string.Empty;

    public static void SetContactEmail(string email)
    {
        var clean = email?.Trim() ?? string.Empty;
        Volatile.Write(ref _contactEmail, clean);
        var hasValidEmail = SettingsStore.IsValidContactEmail(clean);
        if (hasValidEmail)
        {
            WikimediaPacer.SetInterval(TimeSpan.FromMilliseconds(120));
        }
        else
        {
            WikimediaPacer.SetInterval(TimeSpan.FromMilliseconds(350));
        }
    }

    public static async Task<byte[]> DownloadBytesAsync(
        string url,
        string? referer = null,
        CancellationToken cancellationToken = default)
    {
        url = IiifClient.NormalizeLegacyArticImageUrl(url);
        var cached = await LocalCache.TryReadThumbnailAsync(url);
        if (cached is not null) return cached;

        using var response = await GetWithRetryAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken, referer);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        await LocalCache.WriteThumbnailAsync(url, bytes);
        return bytes;
    }

    public static async Task DownloadFileAsync(
        string url,
        string destination,
        string? referer = null,
        CancellationToken cancellationToken = default,
        IProgress<DownloadTransferProgress>? progress = null,
        string? persistentTemporaryPath = null)
    {
        var requestedUrl = url;
        url = IiifClient.NormalizeLegacyArticImageUrl(url);
        var temporary = persistentTemporaryPath ?? destination + $".arturo-part-{Guid.NewGuid():N}";
        var preservePartial = !string.IsNullOrWhiteSpace(persistentTemporaryPath);
        var completed = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            // A legacy full-size URL now selects a different representation;
            // never append its bytes to a partial file from the old URL.
            var existing = url == requestedUrl && File.Exists(temporary) ? new FileInfo(temporary).Length : 0L;
            var response = await GetWithRetryAsync(
                url,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken,
                referer,
                existing > 0 ? existing : null);

            if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existing > 0)
            {
                response.Dispose();
                File.Delete(temporary);
                existing = 0;
                response = await GetWithRetryAsync(
                    url,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken,
                    referer);
            }

            if (!response.IsSuccessStatusCode && (response.StatusCode == HttpStatusCode.NotFound || response.StatusCode == HttpStatusCode.Forbidden))
            {
                string? fallbackUrl = null;
                if (url.Contains("_original", StringComparison.OrdinalIgnoreCase))
                {
                    fallbackUrl = System.Text.RegularExpressions.Regex.Replace(
                        url, @"_original(\.[a-zA-Z0-9]+)$", "$1", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                }
                else if (url.Contains("archive.org/download/", StringComparison.OrdinalIgnoreCase))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(url, @"archive\.org/download/([^/]+)/", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (m.Success)
                    {
                        fallbackUrl = $"https://archive.org/services/img/{m.Groups[1].Value}";
                    }
                }

                if (!string.IsNullOrWhiteSpace(fallbackUrl) && !fallbackUrl.Equals(url, StringComparison.OrdinalIgnoreCase))
                {
                    response.Dispose();
                    if (File.Exists(temporary))
                    {
                        try { File.Delete(temporary); } catch { }
                    }
                    existing = 0;
                    response = await GetWithRetryAsync(
                        fallbackUrl,
                        HttpCompletionOption.ResponseHeadersRead,
                        cancellationToken,
                        referer,
                        null);
                }
            }

            using (response)
            {
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength == 0)
                    throw new InvalidDataException("La fonte ha restituito un file vuoto.");
                var mediaType = response.Content.Headers.ContentType?.MediaType ?? string.Empty;
                if (mediaType.StartsWith("text/", StringComparison.OrdinalIgnoreCase) ||
                    mediaType.Contains("json", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"La fonte ha restituito {mediaType} invece dell'immagine richiesta.");

                var append = existing > 0 && response.StatusCode == HttpStatusCode.PartialContent;
                if (!append) existing = 0;
                var total = response.Content.Headers.ContentRange?.Length ??
                    (response.Content.Headers.ContentLength.HasValue
                        ? response.Content.Headers.ContentLength.Value + existing
                        : (long?)null);

                await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
                await using (var target = new FileStream(
                    temporary,
                    append ? FileMode.Append : FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    131_072,
                    true))
                {
                    var buffer = new byte[131_072];
                    var written = existing;
                    progress?.Report(new DownloadTransferProgress(written, total));
                    while (true)
                    {
                        var read = await source.ReadAsync(buffer, cancellationToken);
                        if (read == 0) break;
                        await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        written += read;
                        progress?.Report(new DownloadTransferProgress(written, total));
                    }
                    await target.FlushAsync(cancellationToken);
                    if (target.Length == 0) throw new InvalidDataException("Il download è terminato senza dati.");
                }
                cancellationToken.ThrowIfCancellationRequested();
                File.Move(temporary, destination, true);
                completed = true;
            }
        }
        finally
        {
            if (!completed && !preservePartial && File.Exists(temporary))
            {
                try { File.Delete(temporary); }
                catch { }
            }
        }
    }

    private static async Task<HttpResponseMessage> GetWithRetryAsync(
        string url,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken,
        string? referer = null,
        long? rangeFrom = null)
    {
        const int maximumAttempts = 5;

        for (var attempt = 0; attempt < maximumAttempts; attempt++)
        {
            await WikimediaPacer.WaitAsync(cancellationToken);
            HttpResponseMessage? response = null;

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (rangeFrom > 0)
                    request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(rangeFrom, null);
                var isArtic = Uri.TryCreate(url, UriKind.Absolute, out var parsedUrl) && OpenAccessRequestPolicies.IsArticUrl(parsedUrl);
                if (string.IsNullOrWhiteSpace(referer))
                {
                    request.Headers.TryAddWithoutValidation("User-Agent", BuildUserAgent());
                }
                else
                {
                    request.Headers.TryAddWithoutValidation(
                        "User-Agent",
                        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) ArtUro/2.6.0");
                    request.Headers.Referrer = new Uri(referer);
                    request.Headers.TryAddWithoutValidation("Accept", "image/avif,image/webp,image/apng,image/*,*/*;q=0.8");
                }
                if (isArtic)
                {
                    await OpenAccessRequestPolicies.Artic.WaitAsync(cancellationToken);
                    request.Headers.TryAddWithoutValidation("AIC-User-Agent", BuildUserAgent());
                }
                response = await Http.SendAsync(request, completionOption, cancellationToken);
                if (response.StatusCode is not HttpStatusCode.TooManyRequests and not HttpStatusCode.ServiceUnavailable)
                    return response;

                var delay = RetryDelay(response, attempt);
                response.Dispose();
                WikimediaPacer.Postpone(delay);

                if (attempt == maximumAttempts - 1)
                    throw new HttpRequestException("La fonte sta limitando temporaneamente le richieste. Attendi qualche minuto e riprova.", null, HttpStatusCode.TooManyRequests);

                await Task.Delay(delay, cancellationToken);
            }
            catch (HttpRequestException) when (attempt < maximumAttempts - 1)
            {
                response?.Dispose();
                var delay = TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, attempt + 1)));
                WikimediaPacer.Postpone(delay);
                await Task.Delay(delay, cancellationToken);
            }
        }

        throw new HttpRequestException("La fonte non ha risposto dopo diversi tentativi.");
    }

    private static TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        TimeSpan? requested = retryAfter?.Delta;
        if (requested is null && retryAfter?.Date is not null)
            requested = retryAfter.Date.Value - DateTimeOffset.UtcNow;

        var fallbackSeconds = attempt switch
        {
            0 => 5,
            1 => 12,
            2 => 30,
            _ => 60
        };
        var delay = requested.GetValueOrDefault(TimeSpan.FromSeconds(fallbackSeconds));
        if (delay < TimeSpan.FromSeconds(2)) delay = TimeSpan.FromSeconds(2);
        if (delay > TimeSpan.FromSeconds(90)) delay = TimeSpan.FromSeconds(90);
        return delay + TimeSpan.FromMilliseconds(Random.Shared.Next(150, 650));
    }

    private static string BuildUserAgent()
    {
        var email = Volatile.Read(ref _contactEmail);
        return SettingsStore.IsValidContactEmail(email)
            ? $"ArtUro/2.6.0 (mailto:{email}; contact: {email}) Avalonia/11.2.5 .NET/9.0"
            : "ArtUro/2.6.0 (Avalonia/11.2.5)";
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All })
        {
            Timeout = TimeSpan.FromSeconds(90)
        };
        return client;
    }
}
