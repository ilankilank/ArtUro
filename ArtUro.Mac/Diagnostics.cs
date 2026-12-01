using System.Text.Json;

namespace AtelierIndexDesktop;

internal sealed record SourceRunSummary(int Accepted, bool HasMore, bool FromCache);

internal sealed record SourceDiagnostic(
    string Source,
    string Status,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    long DurationMilliseconds,
    int Candidates,
    int MetadataProcessed,
    int Accepted,
    int RejectedEstimate,
    bool HasMore,
    bool FromCache,
    string LastStage,
    string Error);

internal sealed record SearchDiagnosticReport(
    string Artist,
    bool CompleteInventory,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? CompletedAtUtc,
    List<SourceDiagnostic> Sources);

internal static class DiagnosticsStore
{
    private static readonly object Sync = new();
    private static SearchDiagnosticReport _report = new(string.Empty, false, DateTimeOffset.UtcNow, null, []);

    public static void BeginSearch(string artist, bool completeInventory)
    {
        lock (Sync)
            _report = new SearchDiagnosticReport(artist, completeInventory, DateTimeOffset.UtcNow, null, []);
    }

    public static IProgress<SearchProgress> WrapProgress(string source, IProgress<SearchProgress>? downstream)
    {
        EnsureSource(source);
        return new Progress<SearchProgress>(update =>
        {
            downstream?.Report(update);
            lock (Sync)
            {
                var index = _report.Sources.FindIndex(item => item.Source == source);
                if (index < 0) return;
                var current = _report.Sources[index];
                _report.Sources[index] = current with
                {
                    Candidates = Math.Max(current.Candidates, update.Candidates),
                    MetadataProcessed = Math.Max(current.MetadataProcessed, update.MetadataProcessed),
                    LastStage = update.Stage
                };
            }
        });
    }

    public static void BeginSource(string source) => EnsureSource(source, reset: true);

    public static void CompleteSource(string source, SourceRunSummary summary)
    {
        lock (Sync)
        {
            var index = _report.Sources.FindIndex(item => item.Source == source);
            if (index < 0) return;
            var current = _report.Sources[index];
            var finished = DateTimeOffset.UtcNow;
            var examined = Math.Max(current.Candidates, current.MetadataProcessed);
            _report.Sources[index] = current with
            {
                Status = "Completata",
                CompletedAtUtc = finished,
                DurationMilliseconds = Math.Max(0, (long)(finished - current.StartedAtUtc).TotalMilliseconds),
                Accepted = summary.Accepted,
                RejectedEstimate = Math.Max(0, examined - summary.Accepted),
                HasMore = summary.HasMore,
                FromCache = summary.FromCache
            };
        }
    }

    public static void FailSource(string source, Exception exception)
    {
        lock (Sync)
        {
            var index = _report.Sources.FindIndex(item => item.Source == source);
            if (index < 0) return;
            var current = _report.Sources[index];
            var finished = DateTimeOffset.UtcNow;
            _report.Sources[index] = current with
            {
                Status = "Errore",
                CompletedAtUtc = finished,
                DurationMilliseconds = Math.Max(0, (long)(finished - current.StartedAtUtc).TotalMilliseconds),
                Error = Services.DiagnosticRedactor.Redact(exception.Message)
            };
        }
    }

    public static void FinishSearch()
    {
        lock (Sync) _report = _report with { CompletedAtUtc = DateTimeOffset.UtcNow };
        SaveLatest();
    }

    public static SearchDiagnosticReport Snapshot()
    {
        lock (Sync)
            return _report with { Sources = _report.Sources.Select(item => item with { }).ToList() };
    }

    public static string Export(string destination)
    {
        File.WriteAllText(destination, Services.DiagnosticRedactor.Redact(JsonSerializer.Serialize(Snapshot(), new JsonSerializerOptions { WriteIndented = true })));
        return destination;
    }

    private static void EnsureSource(string source, bool reset = false)
    {
        lock (Sync)
        {
            var index = _report.Sources.FindIndex(item => item.Source == source);
            if (index >= 0 && !reset) return;
            var diagnostic = new SourceDiagnostic(
                source, "In corso", DateTimeOffset.UtcNow, null, 0,
                0, 0, 0, 0, false, false, string.Empty, string.Empty);
            if (index >= 0) _report.Sources[index] = diagnostic;
            else _report.Sources.Add(diagnostic);
        }
    }

    private static void SaveLatest()
    {
        try
        {
            var directory = Path.Combine(Services.ApplicationDataPaths.DirectoryPath, "diagnostics");
            Directory.CreateDirectory(directory);
            Export(Path.Combine(directory, "latest-search.json"));
        }
        catch { }
    }
}
