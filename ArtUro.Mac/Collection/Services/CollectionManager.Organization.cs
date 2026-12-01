using System.Security.Cryptography;
using AtelierIndexDesktop.Collection.Models;

namespace AtelierIndexDesktop.Collection.Services;

public sealed record TagFolderResult(int Moved, int Copied, int AlreadyPresent, List<string> Errors);
public sealed record DownloadTagBackfillResult(string Folder, int Tagged, int AlreadyTagged, int NeedsAuthor, List<string> Errors);

public sealed partial class CollectionManager
{
    public Task<TagFolderResult> OrganizeTagFolderAsync(string tag, string destination,
        IProgress<(int Current, int Total)>? progress = null, CancellationToken ct = default) =>
        OrganizeTagFilesAsync([tag], destination, false, progress, ct);

    public Task<TagFolderResult> OrganizeTagsInArchiveAsync(IReadOnlyCollection<string> tags, string archiveId, string folderName,
        IProgress<(int Current, int Total)>? progress = null, CancellationToken ct = default,
        string? sourceFolder = null, bool includeSubfolders = true) =>
        OrganizeTagFilesAsync(tags, ResolveTagArchiveFolder(archiveId, folderName), true, progress, ct, sourceFolder, includeSubfolders);

    public string ResolveTagArchiveFolder(string archiveId, string folderName)
    {
        var archive = _db.GetArchiveRoots().FirstOrDefault(root => root.Id == archiveId)
            ?? throw new ArgumentException("Seleziona un archivio della Raccolta.");
        if (CollectionPaths.IsProviderPath(archive.Path)) throw new ArgumentException("Seleziona un archivio locale.");
        var root = CollectionPaths.Canonical(archive.Path);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("L'archivio selezionato non è disponibile.");
        folderName = folderName.Trim();
        if (string.IsNullOrWhiteSpace(folderName) || folderName is "." or ".." ||
            folderName.Length > 80 || folderName.EndsWith('.') || folderName.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)))
            throw new ArgumentException("Inserisci un nome di cartella valido, senza separatori di percorso (massimo 80 caratteri).");
        var reserved = folderName.Split('.')[0].ToUpperInvariant();
        if (reserved is "CON" or "PRN" or "AUX" or "NUL" ||
            reserved.Length == 4 && (reserved.StartsWith("COM") || reserved.StartsWith("LPT")) && reserved[3] is >= '1' and <= '9')
            throw new ArgumentException("Questo nome è riservato da Windows. Scegli un altro nome.");
        var target = CollectionPaths.Canonical(Path.Combine(root, folderName));
        if (!CollectionPaths.Equal(Path.GetDirectoryName(target), root))
            throw new ArgumentException("La cartella deve trovarsi direttamente nell'archivio selezionato.");
        return target;
    }

    internal int CountTagOrganizationImages(IReadOnlyCollection<string> tags, string? sourceFolder = null, bool includeSubfolders = true) => GetTagOrganizationAssets(tags, sourceFolder, includeSubfolders).Count;

    private List<CollectionAsset> GetTagOrganizationAssets(IReadOnlyCollection<string> tags, string? sourceFolder, bool includeSubfolders)
    {
        var membership = !string.IsNullOrWhiteSpace(sourceFolder) && CollectionPaths.IsProviderPath(sourceFolder) && includeSubfolders
            ? _db.GetArchiveAssets(sourceFolder).Select(asset => asset.Id).ToHashSet() : null;
        return _db.QueryItems(anyTags: tags, limit: -1, archivePathPrefix: sourceFolder, includeSubfolders: includeSubfolders).SelectMany(item =>
        {
            var available = item.Assets.Where(asset => asset.Status == "Available" &&
                (string.IsNullOrWhiteSpace(sourceFolder) || CollectionPaths.IsInFolder(asset.FilePath, sourceFolder, includeSubfolders) || membership?.Contains(asset.Id) == true)).ToList();
            return available.Any(asset => asset.Role != "Copy") ? available.Where(asset => asset.Role != "Copy") : available;
        }).DistinctBy(asset => CollectionPaths.Normalize(asset.FilePath), OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).ToList();
    }

    private async Task<TagFolderResult> OrganizeTagFilesAsync(IReadOnlyCollection<string> tags, string destination, bool indexCopies,
        IProgress<(int Current, int Total)>? progress, CancellationToken ct, string? sourceFolder = null, bool includeSubfolders = true)
    {
        var tagKeys = tags.Where(tag => !string.IsNullOrWhiteSpace(tag)).Select(tag => tag.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (tagKeys.Length == 0) throw new ArgumentException("Seleziona almeno un tag.", nameof(tags));
        if (string.IsNullOrWhiteSpace(destination) || CollectionPaths.IsProviderPath(destination))
            throw new ArgumentException("Scegli una cartella locale di destinazione.", nameof(destination));
        Initialize();
        destination = CollectionPaths.Canonical(destination);
        Directory.CreateDirectory(destination);
        var moved = 0; var copied = 0; var present = 0;
        var errors = new List<string>();
        await _imports.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var roots = _db.GetArchiveRoots();
            var assets = GetTagOrganizationAssets(tagKeys, sourceFolder, includeSubfolders);
            for (var index = 0; index < assets.Count; index++)
            {
                ct.ThrowIfCancellationRequested();
                var asset = assets[index];
                var source = CollectionPaths.Canonical(asset.FilePath);
                try
                {
                    var name = CollectionPaths.IsProviderPath(source)
                        ? Uri.UnescapeDataString(new Uri(source).Segments.Last()) : Path.GetFileName(source);
                    name = Path.GetFileName(name);
                    if (string.IsNullOrWhiteSpace(name)) throw new IOException("Nome del file non disponibile.");
                    var sourceParent = CollectionPaths.IsProviderPath(source) ? "" : Path.GetDirectoryName(source);
                    // Open the actual source before deciding whether a matching destination is a complete copy.
                    string sourceHash;
                    await using (var input = await MappedStorage.OpenReadAsync(source, ct).ConfigureAwait(false))
                        sourceHash = Convert.ToHexString(await SHA256.HashDataAsync(input, ct).ConfigureAwait(false));
                    if (CollectionPaths.Equal(sourceParent, destination)) { present++; continue; }
                    var target = Path.Combine(destination, name);
                    var stem = Path.GetFileNameWithoutExtension(name);
                    var extension = Path.GetExtension(name);
                    var suffix = 2;
                    while (File.Exists(target) || _db.GetItemByFilePath(target) is not null)
                    {
                        if (File.Exists(target))
                        {
                            await using var existing = File.OpenRead(target);
                            if (sourceHash == Convert.ToHexString(await SHA256.HashDataAsync(existing, ct).ConfigureAwait(false))) break;
                        }
                        target = Path.Combine(destination, $"{stem}_{suffix++}{extension}");
                    }
                    if (File.Exists(target))
                    {
                        if (indexCopies && _db.GetItemByFilePath(target) is null)
                            _db.AddAssetCopy(asset.Id, target, sourceHash, new FileInfo(target).Length);
                        present++; continue;
                    }
                    var owningRoot = roots.Where(root => CollectionPaths.IsWithin(source, CollectionPaths.Canonical(root.Path)))
                        .OrderByDescending(root => root.Path.Length).FirstOrDefault();
                    var move = owningRoot is not null && !CollectionPaths.IsProviderPath(source) &&
                        CollectionPaths.Equal(sourceParent, CollectionPaths.Canonical(owningRoot.Path));
                    if (move)
                    {
                        File.Move(source, target, false);
                        try { _db.RelocateAsset(asset.Id, source, target); }
                        catch
                        {
                            File.Move(target, source, false);
                            throw;
                        }
                        DownloadQueueManager.RelocateCompletedFile(source, target);
                        moved++;
                    }
                    else
                    {
                        var partial = target + ".arturo-part-" + Guid.NewGuid().ToString("N");
                        try
                        {
                            await using (var sourceStream = await MappedStorage.OpenReadAsync(source, ct).ConfigureAwait(false))
                            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                                await sourceStream.CopyToAsync(output, ct).ConfigureAwait(false);
                            File.Move(partial, target, false);
                            if (indexCopies)
                            {
                                try { _db.AddAssetCopy(asset.Id, target, sourceHash, new FileInfo(target).Length); }
                                catch { File.Delete(target); throw; }
                            }
                            copied++;
                        }
                        finally { if (File.Exists(partial)) File.Delete(partial); }
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { errors.Add($"{Path.GetFileName(source)}: {ex.Message}"); }
                finally { progress?.Report((index + 1, assets.Count)); }
            }
            foreach (var root in roots)
            {
                root.ItemCount = _db.CountItems(archivePath: root.Path);
                _db.UpsertArchiveRoot(root);
            }
        }
        finally { _imports.Release(); NotifyCollectionChanged(); }
        return new(moved, copied, present, errors);
    }

    public async Task<DownloadTagBackfillResult> FillMissingDownloadTagsAsync(CancellationToken ct = default)
    {
        // Do not initialize the queue here: this command must not resume network downloads.
        _db.Initialize();
        var folder = ResolveDefaultDownloadFolder();
        if (CollectionPaths.IsProviderPath(folder)) throw new NotSupportedException("Per questa operazione scegli una cartella download locale.");
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(folder);
        var errors = new List<string>();
        var tagged = 0; var already = 0; var needsAuthor = 0;
        var seen = new HashSet<string>();
        await _imports.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = false,
                AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden | FileAttributes.System };
            foreach (var path in Directory.EnumerateFiles(folder, "*", options).Where(path => IsImage(Path.GetFileName(path)) || Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase)))
            {
                ct.ThrowIfCancellationRequested();
                if (Path.GetFileName(path).StartsWith('.') || path.Contains(".arturo-part", StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var item = _db.GetItemByFilePath(path) ?? ImportFileInternal(path);
                    if (item is null || item.IsTrash || !seen.Add(item.Id)) continue;
                    // Re-read tags because importing a new file may also add a curation tag.
                    if (_db.GetItem(item.Id)!.Tags.Count > 0) { already++; continue; }
                    var author = item.Artist?.Trim() ?? "";
                    if (string.IsNullOrWhiteSpace(author) || new[] { "Autore locale", "Autore sconosciuto", "Artista sconosciuto", "Sconosciuto", "Unknown", "non compilato", "n/a" }.Contains(author, StringComparer.OrdinalIgnoreCase))
                    {
                        author = "Autore da identificare";
                        needsAuthor++;
                    }
                    _db.AddTagToItem(item.Id, author);
                    tagged++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { errors.Add($"{Path.GetFileName(path)}: {ex.Message}"); }
            }
        }
        finally { _imports.Release(); NotifyCollectionChanged(); }
        return new(folder, tagged, already, needsAuthor, errors);
    }
}
