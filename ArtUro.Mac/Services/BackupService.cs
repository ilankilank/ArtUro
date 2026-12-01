using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using AtelierIndexDesktop.Collection.Persistence;
using AtelierIndexDesktop.Collection.Services;
using Microsoft.Data.Sqlite;

namespace AtelierIndexDesktop.Services;

internal sealed record BackupRoot(string OriginalPath, string RelativePath);
internal sealed record BackupMedia(string OriginalPath, string RelativePath, string Entry, long Length, string Sha256);
internal sealed record BackupState(string Name, string Sha256);
internal sealed record BackupManifest(int FormatVersion, string ProductVersion, DateTimeOffset CreatedAtUtc,
    string DatabaseSha256, List<BackupRoot> Roots, List<BackupMedia> Media, List<BackupState> State,
    int MuseumSources, string DownloadFolder);
internal sealed record BackupProgress(int Completed, int Total, string Message);
internal sealed record BackupSummary(int IncludedFiles, int MissingFiles, DateTimeOffset CreatedAtUtc);

// Only a coherent SQLite snapshot and explicitly allowed, non-secret state enter an export.
// Restore is prepared while the app runs and applied before its database/queue are opened.
internal sealed class BackupService
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    private static readonly string[] StateNames = ["ui-preferences.json", "custom-themes.json"];
    private static readonly string[] ProfileNames = ["arturo-collection.db", "settings.json", "ui-preferences.json", "custom-themes.json", "download-queue.json", "storage-bookmarks.json"];
    private const long MaxExpandedBytes = 500L * 1024 * 1024 * 1024;
    private readonly string _directory;
    internal static string LastStartupMessage { get; private set; } = "";
    internal BackupService(string? directory = null) => _directory = Path.GetFullPath(directory ?? ApplicationDataPaths.DirectoryPath);
    private string Pending => Path.Combine(_directory, "pending-restore.txt");
    private string Journal => Path.Combine(_directory, "restore-transaction.json");
    internal bool HasPendingRestore => File.Exists(Pending);

    private static SqliteConnection Connect(string path, bool readOnly = false)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite, Pooling = false }.ToString());
        db.Open();
        return db;
    }

    internal async Task<BackupSummary> ExportAsync(string destination, bool includeImages = true,
        IProgress<BackupProgress>? progress = null, CancellationToken token = default)
    {
        Directory.CreateDirectory(_directory);
        var snapshot = Path.Combine(_directory, ".snapshot-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            await Task.Run(() => new CollectionDatabase(Path.Combine(_directory, "arturo-collection.db")).BackupTo(snapshot), token);
            var roots = new List<BackupRoot>();
            var paths = new List<string>();
            var providerRoots = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var db = Connect(snapshot, true))
            {
                using var query = db.CreateCommand();
                query.CommandText = "SELECT path FROM archive_roots ORDER BY length(path), path";
                using (var reader = query.ExecuteReader())
                    while (reader.Read())
                    {
                        var path = reader.GetString(0);
                        var parent = roots.Where(r => !CollectionPaths.IsProviderPath(path) && !CollectionPaths.IsProviderPath(r.OriginalPath) && CollectionPaths.IsWithin(path, r.OriginalPath)).OrderByDescending(r => r.OriginalPath.Length).FirstOrDefault();
                        var relative = parent is null ? $"archives/{roots.Count:D4}" : parent.RelativePath + "/" + SafeRelative(Path.GetRelativePath(parent.OriginalPath, path));
                        roots.Add(new(path, relative));
                    }
                query.CommandText = "SELECT file_path FROM assets UNION SELECT trash_path FROM trash_files";
                using var files = query.ExecuteReader();
                while (files.Read()) if (!files.IsDBNull(0) && !string.IsNullOrWhiteSpace(files.GetString(0))) paths.Add(files.GetString(0));
                files.Close();
                query.CommandText = "SELECT f.path, r.path FROM archive_files f JOIN archive_roots r ON r.id=f.archive_id ORDER BY length(r.path) DESC";
                using var memberships = query.ExecuteReader();
                while (memberships.Read()) providerRoots.TryAdd(memberships.GetString(0), memberships.GetString(1));
            }
            var settingsPath = Path.Combine(_directory, "settings.json");
            var settings = File.Exists(settingsPath) ? SettingsStore.Deserialize(await File.ReadAllTextAsync(settingsPath, token), out _, _directory) : AppSettings.Empty;
            var manifest = new BackupManifest(1, typeof(BackupService).Assembly.GetName().Version?.ToString() ?? "", DateTimeOffset.UtcNow,
                await HashFile(snapshot, token), roots, [], [], settings.MuseumSources, settings.DownloadFolder);
            using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var zip = new ZipArchive(output, ZipArchiveMode.Create, false);
            await AddFile(zip, "state/arturo-collection.db", snapshot, token);
            foreach (var name in StateNames)
            {
                var file = Path.Combine(_directory, name);
                if (!File.Exists(file)) continue;
                var bytes = await File.ReadAllBytesAsync(file, token);
                using var parsed = JsonDocument.Parse(bytes);
                manifest.State.Add(new(name, Hash(bytes)));
                await using var stateStream = zip.CreateEntry("state/" + name, CompressionLevel.Fastest).Open();
                await stateStream.WriteAsync(bytes, token);
            }
            var destinations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in paths.Distinct(StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                var root = roots.Where(r => !CollectionPaths.IsProviderPath(path) && !CollectionPaths.IsProviderPath(r.OriginalPath) && CollectionPaths.IsWithin(path, r.OriginalPath)).OrderByDescending(r => r.OriginalPath.Length).FirstOrDefault();
                if (root is null && providerRoots.TryGetValue(path, out var providerRoot)) root = roots.FirstOrDefault(r => r.OriginalPath == providerRoot);
                var relative = root is null ? $"unassigned/{manifest.Media.Count:D6}/{SafeName(Path.GetFileName(path))}"
                    : CollectionPaths.IsProviderPath(path) ? root.RelativePath + $"/{manifest.Media.Count:D6}-" + SafeName(Path.GetFileName(path))
                    : root.RelativePath + "/" + SafeRelative(Path.GetRelativePath(root.OriginalPath, path));
                if (!destinations.Add(relative)) { relative = relative[..(relative.LastIndexOf('/') + 1)] + $"{manifest.Media.Count:D6}-" + relative[(relative.LastIndexOf('/') + 1)..]; destinations.Add(relative); }
                progress?.Report(new(manifest.Media.Count, paths.Count, "Salvataggio delle immagini…"));
                if (!includeImages) { manifest.Media.Add(new(path, relative, "", 0, "")); continue; }
                Stream input;
                try { input = await MappedStorage.OpenReadAsync(path, token); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { manifest.Media.Add(new(path, relative, "", 0, "")); continue; }
                await using (input)
                {
                    var entry = $"media/{manifest.Media.Count:D6}";
                    await using var target = zip.CreateEntry(entry, CompressionLevel.Fastest).Open();
                    var (length, hash) = await CopyAndHash(input, target, token);
                    manifest.Media.Add(new(path, relative, entry, length, hash));
                }
            }
            await using (var metadata = zip.CreateEntry("manifest.json", CompressionLevel.Fastest).Open())
                await JsonSerializer.SerializeAsync(metadata, manifest, Json, token);
            return Summary(manifest);
        }
        finally { if (File.Exists(snapshot)) File.Delete(snapshot); }
    }

    internal async Task<BackupSummary> StageRestoreAsync(Stream source, CancellationToken token = default)
    {
        Directory.CreateDirectory(_directory);
        var name = ".pending-restore-" + Guid.NewGuid().ToString("N") + ".zip";
        var path = Path.Combine(_directory, name);
        var accepted = false;
        try
        {
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)) await source.CopyToAsync(output, token);
            using var zip = ZipFile.OpenRead(path);
            var manifest = await ValidateAsync(zip, token);
            var validation = Path.Combine(_directory, ".validation-" + Guid.NewGuid().ToString("N") + ".db");
            try { Extract(zip.GetEntry("state/arturo-collection.db")!, validation); ValidateDatabase(validation, manifest); }
            finally { if (File.Exists(validation)) File.Delete(validation); }
            var old = File.Exists(Pending) ? File.ReadAllText(Pending).Trim() : "";
            AtomicText(Pending, name);
            accepted = true;
            if (IsPendingName(old) && old != name)
                try { File.Delete(Path.Combine(_directory, old)); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return Summary(manifest);
        }
        finally { if (!accepted && File.Exists(path)) File.Delete(path); }
    }

    internal void ApplyPendingRestore()
    {
        Directory.CreateDirectory(_directory);
        RecoverInterruptedRestore();
        if (!File.Exists(Pending)) return;
        var name = File.ReadAllText(Pending).Trim();
        if (!IsPendingName(name)) throw new InvalidDataException("Il ripristino in attesa non è valido.");
        var archivePath = Path.Combine(_directory, name);
        var operation = Guid.NewGuid().ToString("N");
        var prepared = Path.Combine(_directory, ".restore-" + operation);
        var mediaRoot = Path.Combine(_directory, "Restored", operation);
        var recovery = Path.Combine(_directory, "Recovery", operation);
        try
        {
            using var zip = ZipFile.OpenRead(archivePath);
            var manifest = ValidateAsync(zip, default).GetAwaiter().GetResult();
            Directory.CreateDirectory(prepared);
            Directory.CreateDirectory(mediaRoot);
            Extract(zip.GetEntry("state/arturo-collection.db")!, Path.Combine(prepared, "arturo-collection.db"));
            foreach (var media in manifest.Media.Where(m => m.Entry.Length > 0)) Extract(zip.GetEntry(media.Entry)!, Under(mediaRoot, media.RelativePath));
            foreach (var root in manifest.Roots) Directory.CreateDirectory(Under(mediaRoot, root.RelativePath));
            string Map(string value)
            {
                if (string.IsNullOrWhiteSpace(value) || !IsAbsoluteFilePath(value)) return value;
                var file = manifest.Media.FirstOrDefault(m => string.Equals(m.OriginalPath, value, StringComparison.Ordinal))
                    ?? manifest.Media.FirstOrDefault(m => CollectionPaths.Equal(m.OriginalPath, value));
                if (file is not null) return Under(mediaRoot, file.RelativePath);
                var root = manifest.Roots.OrderByDescending(r => r.OriginalPath.Length).FirstOrDefault(r => CollectionPaths.Equal(r.OriginalPath, value) || (!CollectionPaths.IsProviderPath(value) && !CollectionPaths.IsProviderPath(r.OriginalPath) && CollectionPaths.IsWithin(value, r.OriginalPath)));
                if (root is null)
                {
                    return Under(mediaRoot, "unassigned-missing/" + Hash(System.Text.Encoding.UTF8.GetBytes(value))[..16] + "/" + SafeName(Path.GetFileName(value)));
                }
                return CollectionPaths.Equal(root.OriginalPath, value) ? Under(mediaRoot, root.RelativePath) : Under(mediaRoot, root.RelativePath + "/" + SafeRelative(Path.GetRelativePath(root.OriginalPath, value)));
            }
            RebaseDatabase(Path.Combine(prepared, "arturo-collection.db"), Map, manifest);
            foreach (var state in manifest.State)
            {
                using var reader = new StreamReader(zip.GetEntry("state/" + state.Name)!.Open());
                var json = JsonNode.Parse(reader.ReadToEnd());
                RemapJson(json, Map);
                File.WriteAllText(Path.Combine(prepared, state.Name), json?.ToJsonString(Json) ?? "{}");
            }
            var currentPath = Path.Combine(_directory, "settings.json");
            var current = File.Exists(currentPath) ? SettingsStore.Deserialize(File.ReadAllText(currentPath), out _, _directory) : AppSettings.Empty;
            var restored = current with { MuseumSources = manifest.MuseumSources, DownloadFolder = Map(manifest.DownloadFolder) };
            if (string.IsNullOrWhiteSpace(restored.DownloadFolder) || !CollectionPaths.IsWithin(restored.DownloadFolder, mediaRoot)) restored = restored with { DownloadFolder = Path.Combine(mediaRoot, "Downloads") };
            Directory.CreateDirectory(restored.DownloadFolder);
            File.WriteAllText(Path.Combine(prepared, "settings.json"), SettingsStore.SerializeProtected(restored, _directory));
            // A restore must never resume network operations or reuse device-specific permissions.
            File.WriteAllText(Path.Combine(prepared, "download-queue.json"), "{\"schemaVersion\":1,\"paused\":true,\"items\":[]}");
            File.WriteAllText(Path.Combine(prepared, "storage-bookmarks.json"), "{}");
            Directory.CreateDirectory(recovery);
            var existed = ProfileNames.Where(n => File.Exists(Path.Combine(_directory, n))).ToArray();
            foreach (var stateName in existed)
            {
                if (stateName == "arturo-collection.db")
                {
                    using var db = Connect(Path.Combine(_directory, stateName));
                    using var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(recovery, stateName), Pooling = false }.ToString());
                    copy.Open(); db.BackupDatabase(copy);
                }
                else File.Copy(Path.Combine(_directory, stateName), Path.Combine(recovery, stateName));
            }
            AtomicText(Journal, JsonSerializer.Serialize(new RestoreJournal(operation, existed), Json));
            foreach (var suffix in new[] { "-wal", "-shm" }) File.Delete(Path.Combine(_directory, "arturo-collection.db" + suffix));
            foreach (var stateName in ProfileNames)
            {
                var file = Path.Combine(prepared, stateName);
                if (File.Exists(file)) File.Move(file, Path.Combine(_directory, stateName), true);
                else File.Delete(Path.Combine(_directory, stateName));
            }
            AtomicText(Journal, JsonSerializer.Serialize(new RestoreJournal(operation, existed, true), Json));
            File.Delete(Pending);
            File.Delete(Journal);
            try { File.Delete(archivePath); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { /* Cleanup does not invalidate a committed restore. */ }
            LastStartupMessage = $"Ripristino completato: {Summary(manifest).IncludedFiles} immagini recuperate, {Summary(manifest).MissingFiles} non incluse. Copia dei dati precedenti: {recovery}";
        }
        catch (Exception ex)
        {
            var committed = File.Exists(Journal) && JsonSerializer.Deserialize<RestoreJournal>(File.ReadAllText(Journal), Json)?.Committed == true;
            RecoverInterruptedRestore();
            if (File.Exists(Pending)) File.Move(Pending, Pending + ".failed", true);
            LastStartupMessage = committed ? "Ripristino applicato. Non è stato possibile completare la pulizia dei file temporanei. " + ex.Message
                : "Il ripristino non è stato applicato; i dati precedenti sono stati conservati. " + ex.Message;
        }
    }

    private sealed record RestoreJournal(string Operation, string[] Existed, bool Committed = false);
    private void RecoverInterruptedRestore()
    {
        if (!File.Exists(Journal)) return;
        var journal = JsonSerializer.Deserialize<RestoreJournal>(File.ReadAllText(Journal), Json) ?? throw new InvalidDataException("Registro di ripristino non leggibile.");
        if (!Guid.TryParseExact(journal.Operation, "N", out _) || journal.Existed.Any(n => !ProfileNames.Contains(n))) throw new InvalidDataException("Registro di ripristino non valido.");
        if (journal.Committed) { File.Delete(Pending); File.Delete(Journal); return; }
        var recovery = Path.Combine(_directory, "Recovery", journal.Operation);
        if (journal.Existed.Any(n => !File.Exists(Path.Combine(recovery, n)))) throw new IOException("La copia di recupero non è completa. Conservare la cartella dati prima di riprovare.");
        foreach (var suffix in new[] { "-wal", "-shm" }) File.Delete(Path.Combine(_directory, "arturo-collection.db" + suffix));
        foreach (var name in ProfileNames)
        {
            var target = Path.Combine(_directory, name);
            if (journal.Existed.Contains(name)) File.Copy(Path.Combine(recovery, name), target, true);
            else File.Delete(target);
        }
        File.Delete(Journal);
    }

    private static async Task<BackupManifest> ValidateAsync(ZipArchive zip, CancellationToken token)
    {
        if (zip.Entries.Count > 100_000 || zip.Entries.Sum(e => e.Length) > MaxExpandedBytes) throw new InvalidDataException("Il backup supera i limiti del formato (100.000 elementi o 500 GB).");
        var entries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries) if (!entries.Add(entry.FullName) || entry.FullName.Contains('\\') || SafeRelative(entry.FullName) != entry.FullName) throw new InvalidDataException("Il backup contiene percorsi non validi o duplicati.");
        var metadata = zip.GetEntry("manifest.json") ?? throw new InvalidDataException("Non è un backup ArtUro.");
        if (metadata.Length > 16 * 1024 * 1024) throw new InvalidDataException("Il manifesto del backup è troppo grande.");
        await using var manifestStream = metadata.Open();
        var manifest = await JsonSerializer.DeserializeAsync<BackupManifest>(manifestStream, Json, token) ?? throw new InvalidDataException("Manifesto non leggibile.");
        if (manifest.FormatVersion != 1 || manifest.Roots is null || manifest.Media is null || manifest.State is null) throw new InvalidDataException("Versione del backup non supportata.");
        var relativePaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var mediaEntries = new HashSet<string>(StringComparer.Ordinal);
        if (manifest.Media.Count > 90_000 || manifest.Media.Sum(m => m.Length) > MaxExpandedBytes || manifest.Media.Any(m => m.Length < 0)) throw new InvalidDataException("Il manifesto supera i limiti del formato.");
        foreach (var media in manifest.Media)
        {
            if (string.IsNullOrWhiteSpace(media.OriginalPath) || string.IsNullOrWhiteSpace(media.RelativePath) || media.Entry is null || SafeRelative(media.RelativePath) != media.RelativePath || !relativePaths.Add(media.RelativePath)) throw new InvalidDataException("Percorso immagine non valido.");
            if (media.Entry.Length == 0) continue;
            if (!mediaEntries.Add(media.Entry) || !media.Entry.StartsWith("media/", StringComparison.Ordinal) || zip.GetEntry(media.Entry)?.Length != media.Length) throw new InvalidDataException("Immagine mancante o dimensioni errate.");
            await VerifyHash(zip.GetEntry(media.Entry)!, media.Sha256, token);
        }
        foreach (var root in manifest.Roots) if (SafeRelative(root.RelativePath) != root.RelativePath || !root.RelativePath.StartsWith("archives/", StringComparison.Ordinal)) throw new InvalidDataException("Archivio non valido.");
        foreach (var state in manifest.State)
        {
            if (!StateNames.Contains(state.Name) || zip.GetEntry("state/" + state.Name)?.Length > 16 * 1024 * 1024) throw new InvalidDataException("Impostazioni non valide nel backup.");
            await VerifyHash(zip.GetEntry("state/" + state.Name) ?? throw new InvalidDataException("Impostazioni mancanti."), state.Sha256, token);
        }
        await VerifyHash(zip.GetEntry("state/arturo-collection.db") ?? throw new InvalidDataException("Catalogo mancante."), manifest.DatabaseSha256, token);
        return manifest;
    }

    private static void RebaseDatabase(string path, Func<string, string> map, BackupManifest manifest)
    {
        using var db = Connect(path);
        using var check = db.CreateCommand();
        check.CommandText = "PRAGMA quick_check";
        if (!string.Equals(check.ExecuteScalar()?.ToString(), "ok", StringComparison.Ordinal)) throw new InvalidDataException("Il catalogo del backup è danneggiato.");
        check.CommandText = "PRAGMA user_version";
        if (Convert.ToInt32(check.ExecuteScalar()) > 1) throw new InvalidDataException("Il backup richiede una versione più recente di ArtUro.");
        using var transaction = db.BeginTransaction();
        foreach (var (table, column) in new[] { ("archive_roots", "path"), ("assets", "file_path"), ("archive_files", "path"), ("excluded_files", "path"), ("trash_files", "original_path"), ("trash_files", "trash_path"), ("collections", "cover_asset_path"), ("removed_item_receipts", "item_json"), ("removed_item_receipts", "recovery_json") })
        {
            using var query = db.CreateCommand(); query.Transaction = transaction;
            query.CommandText = $"SELECT rowid, {column} FROM {table} WHERE {column} IS NOT NULL";
            var rows = new List<(long Id, string Value)>();
            using (var reader = query.ExecuteReader()) while (reader.Read()) rows.Add((reader.GetInt64(0), reader.GetString(1)));
            foreach (var (id, value) in rows)
            {
                string updated;
                if (column.EndsWith("_json", StringComparison.Ordinal)) { var json = JsonNode.Parse(value); RemapJson(json, map); updated = json?.ToJsonString() ?? value; }
                else updated = map(value);
                if (updated == value) continue;
                query.CommandText = $"UPDATE {table} SET {column}=$value WHERE rowid=$id";
                query.Parameters.Clear(); query.Parameters.AddWithValue("$value", updated); query.Parameters.AddWithValue("$id", id); query.ExecuteNonQuery();
            }
        }
        using var missing = db.CreateCommand(); missing.Transaction = transaction;
        foreach (var media in manifest.Media.Where(m => m.Entry.Length == 0)) { missing.CommandText = "UPDATE assets SET status='Missing' WHERE file_path=$path"; missing.Parameters.Clear(); missing.Parameters.AddWithValue("$path", map(media.OriginalPath)); missing.ExecuteNonQuery(); }
        transaction.Commit();
        check.CommandText = "PRAGMA foreign_key_check";
        using var foreign = check.ExecuteReader();
        if (foreign.Read()) throw new InvalidDataException("Il catalogo contiene riferimenti non validi.");
    }

    private static void ValidateDatabase(string path, BackupManifest manifest)
    {
        using var db = Connect(path, true);
        using var query = db.CreateCommand();
        query.CommandText = "PRAGMA quick_check";
        if (!string.Equals(query.ExecuteScalar()?.ToString(), "ok", StringComparison.Ordinal)) throw new InvalidDataException("Il catalogo del backup è danneggiato.");
        query.CommandText = "PRAGMA user_version";
        if (Convert.ToInt32(query.ExecuteScalar()) > 1) throw new InvalidDataException("Il backup richiede una versione più recente di ArtUro.");
        query.CommandText = "SELECT name FROM sqlite_master WHERE type IN ('trigger','view')";
        using (var objects = query.ExecuteReader()) if (objects.Read()) throw new InvalidDataException("Il backup contiene oggetti di database non previsti dal formato.");
        var mediaPaths = manifest.Media.Select(m => m.OriginalPath).ToHashSet(StringComparer.Ordinal);
        query.CommandText = "SELECT file_path FROM assets UNION SELECT trash_path FROM trash_files";
        using (var paths = query.ExecuteReader()) while (paths.Read()) if (!paths.IsDBNull(0) && !mediaPaths.Contains(paths.GetString(0))) throw new InvalidDataException("Il manifesto non descrive tutti i file del catalogo.");
        var roots = manifest.Roots.Select(r => r.OriginalPath).ToHashSet(StringComparer.Ordinal);
        query.CommandText = "SELECT path FROM archive_roots";
        using (var paths = query.ExecuteReader()) while (paths.Read()) if (!roots.Contains(paths.GetString(0))) throw new InvalidDataException("Il manifesto non descrive tutti gli archivi.");
    }

    private static void RemapJson(JsonNode? node, Func<string, string> map)
    {
        if (node is JsonObject obj) foreach (var key in obj.Select(p => p.Key).ToArray()) { if (obj[key] is JsonValue value && value.TryGetValue<string>(out var text)) obj[key] = map(text); else RemapJson(obj[key], map); }
        else if (node is JsonArray array) for (var index = 0; index < array.Count; index++) { if (array[index] is JsonValue value && value.TryGetValue<string>(out var text)) array[index] = map(text); else RemapJson(array[index], map); }
    }

    private static string SafeName(string name)
    {
        var result = new string(name.Select(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c) ? '_' : c).ToArray()).TrimEnd(' ', '.');
        if (string.IsNullOrWhiteSpace(result) || result is "." or "..") return "file";
        if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(Path.GetFileNameWithoutExtension(result), StringComparer.OrdinalIgnoreCase)) result = "_" + result;
        return result;
    }
    private static string SafeRelative(string path)
    {
        var parts = path.Replace('\\', '/').Split('/');
        if (parts.Any(p => p.Length == 0 || p is "." or "..")) throw new InvalidDataException("Percorso relativo non valido nel backup.");
        return string.Join('/', parts.Select(SafeName));
    }
    private static string Under(string directory, string relative)
    {
        var result = Path.GetFullPath(Path.Combine(directory, SafeRelative(relative)));
        if (!result.StartsWith(Path.GetFullPath(directory) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Percorso esterno alla cartella di ripristino.");
        return result;
    }
    private static bool IsPendingName(string name) => name.StartsWith(".pending-restore-", StringComparison.Ordinal) && name.EndsWith(".zip", StringComparison.Ordinal) && Guid.TryParseExact(name[17..^4], "N", out _);
    private static bool IsAbsoluteFilePath(string value) => Path.IsPathRooted(value) || (value.Length > 2 && char.IsLetter(value[0]) && value[1] == ':' && value[2] is '\\' or '/') || value.StartsWith("content://", StringComparison.OrdinalIgnoreCase) || value.StartsWith("file://", StringComparison.OrdinalIgnoreCase);
    private static BackupSummary Summary(BackupManifest manifest) => new(manifest.Media.Count(m => m.Entry.Length > 0), manifest.Media.Count(m => m.Entry.Length == 0), manifest.CreatedAtUtc);
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static async Task<string> HashFile(string file, CancellationToken token) { await using var stream = File.OpenRead(file); return Convert.ToHexString(await SHA256.HashDataAsync(stream, token)); }
    private static async Task<(long Length, string Hash)> CopyAndHash(Stream source, Stream target, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var buffer = new byte[81920]; long length = 0;
        int count; while ((count = await source.ReadAsync(buffer, token)) > 0) { await target.WriteAsync(buffer.AsMemory(0, count), token); hash.AppendData(buffer, 0, count); length += count; if (length > MaxExpandedBytes) throw new InvalidDataException("File troppo grande per il formato di backup."); }
        return (length, Convert.ToHexString(hash.GetHashAndReset()));
    }
    private static async Task VerifyHash(ZipArchiveEntry entry, string expected, CancellationToken token) { await using var stream = entry.Open(); var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, token)); if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Il controllo di integrità del backup non è riuscito: " + entry.FullName); }
    private static async Task AddFile(ZipArchive zip, string name, string path, CancellationToken token) { await using var source = File.OpenRead(path); await using var output = zip.CreateEntry(name, CompressionLevel.Fastest).Open(); await source.CopyToAsync(output, token); }
    private static void Extract(ZipArchiveEntry entry, string path) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); using var source = entry.Open(); using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); source.CopyTo(target); target.Flush(true); }
    private static void AtomicText(string path, string text) { var temp = path + ".new"; using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None)) { var bytes = System.Text.Encoding.UTF8.GetBytes(text); stream.Write(bytes); stream.Flush(true); } File.Move(temp, path, true); }
}
