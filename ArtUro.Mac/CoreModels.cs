namespace AtelierIndexDesktop;

internal sealed record SearchOutcome(List<Artwork> Artworks, bool FromCache, int? Continuation);

internal sealed record QueryBatch(List<CommonsPage> Pages, int? Continuation);

internal sealed record Artwork(
    int Id,
    string Title,
    string Artist,
    string OriginalUrl,
    string PreviewUrl,
    string SourceUrl,
    int Width,
    int Height,
    long Bytes,
    string Mime,
    string License,
    int Confidence,
    string AttributionEvidence = "",
    string DiscoverySources = "",
    string SourceSha1 = "",
    string Provider = "Wikimedia Commons",
    string OriginalStatus = "Originale esposto dalla fonte",
    string LicenseUrl = "",
    string DownloadReferer = "",
    ArtworkAccess Access = ArtworkAccess.Downloadable,
    string RightsNote = "",
    string Kind = "Opera")
{
    public double Megapixels => Width * (long)Height / 1_000_000d;
    public bool CanDownload => Access == ArtworkAccess.Downloadable && ArtworkRights.IsWebUrl(OriginalUrl);
    public string AccessLabel => CanDownload ? "Immagine scaricabile" :
        Access == ArtworkAccess.ViewOnly ? "Consultazione alla fonte" : "Scheda di catalogo";
}

internal sealed record CommonsPage(int Id, string Title, CommonsImageInfo Info);

internal sealed record CommonsImageInfo(
    string OriginalUrl,
    string PreviewUrl,
    string DescriptionUrl,
    int Width,
    int Height,
    long Size,
    string Mime,
    string Artist,
    string Description,
    string License);

internal sealed record ResolutionChoice(string Label, int Minimum)
{
    public override string ToString() => Label;
}

internal sealed class RequestPacer
{
    private TimeSpan _minimumInterval;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _sync = new();
    private DateTimeOffset _nextAllowed = DateTimeOffset.MinValue;

    public RequestPacer(TimeSpan minimumInterval) => _minimumInterval = minimumInterval;

    public void SetInterval(TimeSpan interval)
    {
        lock (_sync)
        {
            _minimumInterval = interval;
        }
    }

    public async Task WaitAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            TimeSpan delay;
            lock (_sync)
            {
                delay = _nextAllowed - DateTimeOffset.UtcNow;
            }

            if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellationToken);

            lock (_sync)
            {
                _nextAllowed = DateTimeOffset.UtcNow + _minimumInterval;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Postpone(TimeSpan delay)
    {
        lock (_sync)
        {
            var candidate = DateTimeOffset.UtcNow + delay;
            if (candidate > _nextAllowed) _nextAllowed = candidate;
        }
    }
}
