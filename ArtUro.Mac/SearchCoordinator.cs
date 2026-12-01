using System.Text.RegularExpressions;
using AtelierIndexDesktop.Controls;
using Avalonia.Controls;

namespace AtelierIndexDesktop;

internal static class SearchCoordinator
{
    internal static async Task PreviewLocalResultsAsync(
        string artist, string work, bool wikimedia, bool openverse, bool extended, MuseumSources museums,
        IProgress<SearchProgress> progress, CancellationToken token)
    {
        try
        {
            await Task.Run(async () =>
            {
                var label = HybridCommonsClient.ToTitleCase(artist);
                var identity = new ArtistIdentity(string.Empty, label, string.Empty, []);
                var cached = new List<Artwork>();
                if (wikimedia) cached.AddRange(LocalCache.ReadWikimediaPreview(identity, HybridCommonsClient.CacheQuery(artist, work), extended));
                if (openverse) cached.AddRange(LocalCache.ReadOpenversePreview(identity, OpenverseClient.CacheQuery(artist, work)));
                if (museums != MuseumSources.None && !museums.HasFlag(MuseumSources.Harvard))
                    cached.AddRange(LocalCache.ReadMuseumPreview(MuseumClient.SearchCacheKey(museums, work), identity, artist));
                Report("Cache locale", cached);

                if (artist.Length < 2) return;
                var previews = new List<Task>();
                if (museums.HasFlag(MuseumSources.NgaWashington))
                    previews.Add(ReadCatalogAsync("NGA", () => NgaCatalog.SearchAsync(identity, artist, 1, null, token, localOnly: true)));
                if (museums.HasFlag(MuseumSources.Moma))
                    previews.Add(ReadCatalogAsync("MoMA", () => MomaCatalog.SearchAsync(identity, artist, 1, null, token, localOnly: true)));
                await Task.WhenAll(previews);
            }, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }

        async Task ReadCatalogAsync(string source, Func<Task<MuseumSourcePage>> search)
        {
            try
            {
                var result = await search();
                Report(source, result.Artworks);
            }
            catch (Exception ex) when (ex is IOException or FormatException or Microsoft.VisualBasic.FileIO.MalformedLineException)
            {
                // The authoritative museum search will surface the catalog error.
            }
        }

        void Report(string source, List<Artwork> works)
        {
            if (works.Count > 0 && !token.IsCancellationRequested)
                progress.Report(new SearchProgress($"{source}: {works.Count:N0} schede disponibili", works.Count, works.Count, works));
        }
    }

    internal static bool MatchesPreviewQuery(string typedArtist, string typedWork, string artist, string work, ArtistIdentity identity) =>
        string.Equals(typedArtist, artist, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(typedWork, work, StringComparison.OrdinalIgnoreCase) &&
        (string.IsNullOrEmpty(identity.Qid) || HybridCommonsClient.IsExactIdentityMatch(typedArtist, identity));

    internal static async Task<T?> ResolveWithDeadlineAsync<T>(
        Func<CancellationToken, Task<T>> resolve, TimeSpan budget, CancellationToken token)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(budget);
        var lookup = resolve(deadline.Token);
        try { return await lookup.WaitAsync(deadline.Token); }
        catch (OperationCanceledException)
        {
            // Some HTTP implementations can take additional time to cancel I/O.
            _ = lookup.ContinueWith(task => _ = task.Exception, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            token.ThrowIfCancellationRequested();
            return default;
        }
    }

    internal static void UpdateResultCards(Panel container, List<Artwork> visible, Func<Artwork, ArtworkCardControl> createCard)
    {
        var index = MatchingCards(container, visible);
        while (container.Children.Count > index)
            container.Children.RemoveAt(container.Children.Count - 1);
        for (; index < visible.Count; index++)
            container.Children.Add(createCard(visible[index]));
    }

    internal static bool WouldMoveDisplayedCards(Panel container, List<Artwork> ranked, double offset) =>
        offset > 24 && MatchingCards(container, ranked) < container.Children.Count;

    private static int MatchingCards(Panel container, List<Artwork> ranked)
    {
        var index = 0;
        while (index < container.Children.Count && index < ranked.Count &&
            container.Children[index] is ArtworkCardControl card && card.Artwork == ranked[index])
            index++;
        return index;
    }

    internal sealed class IndexPreparation
    {
        private CancellationTokenSource? _operation;

        public void UpdateButton(Button button, MuseumSources sources) =>
            button.IsVisible = _operation is not null || MuseumClient.MissingLocalIndexes(sources) != MuseumSources.None;

        public async Task ToggleAsync(Button button, MuseumSources sources, Action<string> status)
        {
            if (_operation is not null)
            {
                _operation.Cancel();
                return;
            }
            var missing = MuseumClient.MissingLocalIndexes(sources);
            if (missing == MuseumSources.None)
            {
                button.IsVisible = false;
                return;
            }

            var initialLabel = button.Content;
            using var operation = new CancellationTokenSource();
            _operation = operation;
            button.Content = "Interrompi preparazione";
            try
            {
                var progress = new Progress<SearchProgress>(update =>
                {
                    if (ReferenceEquals(_operation, operation) && !operation.IsCancellationRequested)
                        status(update.Stage);
                });
                await Task.Run(() => MuseumClient.PrepareLocalIndexesAsync(missing, progress, operation.Token));
                status("Indici locali pronti. Avvia la ricerca per consultarli.");
            }
            catch (OperationCanceledException) when (operation.IsCancellationRequested)
            {
                status("Preparazione degli indici interrotta.");
            }
            catch (Exception exception)
            {
                status($"Preparazione degli indici non riuscita. {exception.Message}");
            }
            finally
            {
                _operation = null;
                button.Content = initialLabel;
                UpdateButton(button, sources);
            }
        }
    }

    internal static List<Artwork> MergeSourceArtworks(IEnumerable<Artwork> existing, IEnumerable<Artwork> additional) =>
        existing
            .Concat(additional)
            .GroupBy(MergeKey, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var items = group.ToList();
                var chosen = items
                    .OrderByDescending(item => item.CanDownload)
                    .ThenByDescending(item => item.OriginalStatus.StartsWith("Originale", StringComparison.OrdinalIgnoreCase))
                    .ThenByDescending(item => item.Confidence)
                    .ThenByDescending(item => item.Width * (long)item.Height)
                    .First();
                var strongest = items.OrderByDescending(item => item.Confidence).First();
                if (!ReferenceEquals(chosen, strongest) &&
                    chosen.Provider == "Wikimedia Commons" &&
                    strongest.Provider == "Flickr via Openverse")
                {
                    chosen = chosen with
                    {
                        Confidence = Math.Max(chosen.Confidence, strongest.Confidence),
                        AttributionEvidence = $"{chosen.AttributionEvidence}; stessa foto Flickr confermata da Openverse",
                        DiscoverySources = $"{chosen.DiscoverySources} | {strongest.DiscoverySources}"
                    };
                }
                return chosen;
            })
            .OrderByDescending(item => item.Confidence)
            .ThenByDescending(item => item.Width * (long)item.Height)
            .ToList();

    internal static string MergeKey(Artwork artwork)
    {
        var marker = Regex.Match(artwork.DiscoverySources, @"flickr-photo:(?<id>\d+)", RegexOptions.IgnoreCase);
        if (marker.Success) return $"flickr:{marker.Groups["id"].Value}";
        if (!string.IsNullOrWhiteSpace(artwork.SourceSha1)) return $"sha1:{artwork.SourceSha1}";

        var url = artwork.CanDownload && !string.IsNullOrWhiteSpace(artwork.OriginalUrl)
            ? artwork.OriginalUrl
            : (string.IsNullOrWhiteSpace(artwork.SourceUrl) ? artwork.OriginalUrl : artwork.SourceUrl);
        return $"url:{url}";
    }
}
