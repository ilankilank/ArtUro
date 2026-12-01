using System.Data;
using AtelierIndexDesktop.Collection.Services;
using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Notebook.Models;
using Microsoft.Data.Sqlite;

namespace AtelierIndexDesktop.Collection.Persistence;

public sealed class CollectionDatabase
{
    private static readonly Lazy<CollectionDatabase> _instance = new(() => new CollectionDatabase());
    public static CollectionDatabase Instance => _instance.Value;

    public string DatabasePath => _databasePath;

    private readonly object _gate = new();
    private readonly string _databasePath;
    private readonly string _connectionString;
    private bool _initialized;
    public event Action? ItemDetailsChanged;

    public CollectionDatabase(string? customDbPath = null)
    {
        _databasePath = customDbPath ?? ResolveDatabasePath();
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Shared,
            ForeignKeys = true
        }.ToString();
    }

    private SqliteConnection OpenConnection()
    {
        var conn = new SqliteConnection(_connectionString);
        conn.Open();
        conn.CreateFunction<string?, string?, bool>("path_equal", CollectionPaths.Equal);
        conn.CreateFunction<string?, string?, bool>("path_within", CollectionPaths.IsWithin);
        conn.CreateFunction<string?, string?, bool, bool>("path_in_folder", CollectionPaths.IsInFolder);
        return conn;
    }

    private static string ResolveDatabasePath()
    {
        var testDir = Environment.GetEnvironmentVariable("ARTURO_TEST_DATA_DIRECTORY");
        var baseDir = !string.IsNullOrWhiteSpace(testDir)
            ? Path.GetFullPath(testDir)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtelierIndex");

        Directory.CreateDirectory(baseDir);
        return Path.Combine(baseDir, "arturo-collection.db");
    }

    public void Initialize()
    {
        lock (_gate)
        {
            if (_initialized) return;

            Directory.CreateDirectory(Path.GetDirectoryName(_databasePath)!);

            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA user_version";
            var version = Convert.ToInt32(cmd.ExecuteScalar());
            if (version > 1) throw new InvalidDataException("Il catalogo proviene da una versione più recente di ArtUro. Aggiorna il programma prima di aprirlo.");
            cmd.CommandText = @"
                PRAGMA foreign_keys = ON;
                PRAGMA journal_mode = WAL;

                CREATE TABLE IF NOT EXISTS archive_roots (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    path TEXT NOT NULL UNIQUE,
                    is_default_download INTEGER NOT NULL DEFAULT 0,
                    is_recursive INTEGER NOT NULL DEFAULT 1,
                    status TEXT NOT NULL DEFAULT 'Available',
                    item_count INTEGER NOT NULL DEFAULT 0,
                    last_scanned_at TEXT
                );

                CREATE TABLE IF NOT EXISTS collection_items (
                    id TEXT PRIMARY KEY,
                    title TEXT NOT NULL,
                    artist TEXT NOT NULL,
                    description TEXT,
                    notes TEXT,
                    external_id TEXT,
                    source_name TEXT,
                    source_url TEXT,
                    license TEXT,
                    acquired_at TEXT NOT NULL,
                    is_trash INTEGER NOT NULL DEFAULT 0,
                    trash_at TEXT
                );

                CREATE TABLE IF NOT EXISTS assets (
                    id TEXT PRIMARY KEY,
                    item_id TEXT NOT NULL,
                    file_path TEXT NOT NULL UNIQUE,
                    mime_type TEXT,
                    width INTEGER NOT NULL DEFAULT 0,
                    height INTEGER NOT NULL DEFAULT 0,
                    file_size INTEGER NOT NULL DEFAULT 0,
                    sha256 TEXT NOT NULL,
                    perceptual_hash TEXT,
                    is_preferred INTEGER NOT NULL DEFAULT 1,
                    role TEXT NOT NULL DEFAULT 'Original',
                    status TEXT NOT NULL DEFAULT 'Available',
                    added_at TEXT NOT NULL,
                    FOREIGN KEY (item_id) REFERENCES collection_items (id) ON DELETE CASCADE
                );

                CREATE INDEX IF NOT EXISTS idx_assets_sha256 ON assets(sha256);
                CREATE INDEX IF NOT EXISTS idx_assets_item_id ON assets(item_id);

                CREATE TABLE IF NOT EXISTS tags (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    normalized_key TEXT NOT NULL UNIQUE
                );

                CREATE TABLE IF NOT EXISTS item_tags (
                    item_id TEXT NOT NULL,
                    tag_id TEXT NOT NULL,
                    PRIMARY KEY (item_id, tag_id),
                    FOREIGN KEY (item_id) REFERENCES collection_items (id) ON DELETE CASCADE,
                    FOREIGN KEY (tag_id) REFERENCES tags (id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS collections (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    description TEXT,
                    cover_asset_path TEXT,
                    sort_order INTEGER NOT NULL DEFAULT 0,
                    created_at TEXT NOT NULL
                );

                CREATE TABLE IF NOT EXISTS collection_memberships (
                    collection_id TEXT NOT NULL,
                    item_id TEXT NOT NULL,
                    PRIMARY KEY (collection_id, item_id),
                    FOREIGN KEY (collection_id) REFERENCES collections (id) ON DELETE CASCADE,
                    FOREIGN KEY (item_id) REFERENCES collection_items (id) ON DELETE CASCADE
                );

                CREATE TABLE IF NOT EXISTS removed_item_receipts (item_id TEXT PRIMARY KEY, item_json TEXT NOT NULL, recovery_json TEXT NOT NULL, removed_at TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS excluded_files (path TEXT PRIMARY KEY, sha256 TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS archive_files (archive_id TEXT NOT NULL, path TEXT NOT NULL,
                    PRIMARY KEY(archive_id, path), FOREIGN KEY(archive_id) REFERENCES archive_roots(id) ON DELETE CASCADE);
                CREATE TABLE IF NOT EXISTS duplicate_decision_versions (item_id_a TEXT NOT NULL, item_id_b TEXT NOT NULL,
                    fingerprint_a TEXT NOT NULL, fingerprint_b TEXT NOT NULL, PRIMARY KEY(item_id_a, item_id_b));
                CREATE TABLE IF NOT EXISTS trash_files (asset_id TEXT PRIMARY KEY, item_id TEXT NOT NULL,
                    original_path TEXT NOT NULL, trash_path TEXT NOT NULL, sha256 TEXT NOT NULL,
                    FOREIGN KEY(item_id) REFERENCES collection_items(id) ON DELETE CASCADE);
                CREATE INDEX IF NOT EXISTS ix_assets_item ON assets(item_id);
                CREATE INDEX IF NOT EXISTS ix_assets_hash ON assets(sha256);
                CREATE TABLE IF NOT EXISTS duplicate_decisions (
                    item_id_a TEXT NOT NULL,
                    item_id_b TEXT NOT NULL,
                    decision TEXT NOT NULL,
                    decided_at TEXT NOT NULL,
                    PRIMARY KEY (item_id_a, item_id_b)
                );
                CREATE TABLE IF NOT EXISTS notebook_notes (
                    id TEXT PRIMARY KEY,
                    title TEXT NOT NULL,
                    content TEXT NOT NULL,
                    linked_type TEXT NOT NULL,
                    linked_id TEXT,
                    linked_title TEXT,
                    created_at TEXT NOT NULL,
                    updated_at TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_notebook_notes_linked ON notebook_notes(linked_type, linked_id);
            ";
            cmd.ExecuteNonQuery();
            cmd.CommandText = "PRAGMA user_version = 1";
            cmd.ExecuteNonQuery();
            _initialized = true;
        }
    }

    // ----------------------------------------------------
    // ARCHIVI MAPPATI
    // ----------------------------------------------------

    public List<ArchiveRoot> GetArchiveRoots()
    {
        Initialize();
        lock (_gate)
        {
            var list = new List<ArchiveRoot>();
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, name, path, is_default_download, is_recursive, status, item_count, last_scanned_at FROM archive_roots ORDER BY is_default_download DESC, name ASC";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new ArchiveRoot
                {
                    Id = reader.GetString(0),
                    Name = reader.GetString(1),
                    Path = reader.GetString(2),
                    IsDefaultDownload = reader.GetInt32(3) == 1,
                    IsRecursive = reader.GetInt32(4) == 1,
                    Status = reader.GetString(5),
                    ItemCount = reader.GetInt32(6),
                    LastScannedAtUtc = reader.IsDBNull(7) ? null : reader.GetString(7)
                });
            }
            return list;
        }
    }

    public void UpsertArchiveRoot(ArchiveRoot archive)
    {
        Initialize();
        lock (_gate)
        {
            archive.Path = CollectionPaths.Canonical(archive.Path);
            var existing = GetArchiveRoots().FirstOrDefault(a => CollectionPaths.Equal(a.Path, archive.Path));
            if (existing is not null) archive.Id = existing.Id;
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO archive_roots (id, name, path, is_default_download, is_recursive, status, item_count, last_scanned_at)
                VALUES ($id, $name, $path, $def, $rec, $status, $count, $scan)
                ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name,
                    path = excluded.path,
                    is_default_download = excluded.is_default_download,
                    is_recursive = excluded.is_recursive,
                    status = excluded.status,
                    item_count = excluded.item_count,
                    last_scanned_at = excluded.last_scanned_at;
            ";
            cmd.Parameters.AddWithValue("$id", archive.Id);
            cmd.Parameters.AddWithValue("$name", archive.Name);
            cmd.Parameters.AddWithValue("$path", archive.Path);
            cmd.Parameters.AddWithValue("$def", archive.IsDefaultDownload ? 1 : 0);
            cmd.Parameters.AddWithValue("$rec", archive.IsRecursive ? 1 : 0);
            cmd.Parameters.AddWithValue("$status", archive.Status);
            cmd.Parameters.AddWithValue("$count", archive.ItemCount);
            cmd.Parameters.AddWithValue("$scan", (object?)archive.LastScannedAtUtc ?? DBNull.Value);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteArchiveRoot(string archiveId)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM archive_roots WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", archiveId);
            cmd.ExecuteNonQuery();
        }
    }

    public List<ArchiveFolderNode> GetArchiveFolderTree(string archivePath)
    {
        Initialize();
        var normRoot = CollectionPaths.Normalize(archivePath);
        if (string.IsNullOrWhiteSpace(normRoot)) return [];
        var local = !CollectionPaths.IsProviderPath(normRoot);
        if (local && !Directory.Exists(normRoot)) return [];

        var dirCounts = new Dictionary<string, int>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var directoryItems = new Dictionary<string, HashSet<string>>(dirCounts.Comparer);
        var directoryExists = new Dictionary<string, bool>(dirCounts.Comparer);

        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT DISTINCT a.file_path, a.item_id
                FROM assets a
                JOIN collection_items ci ON ci.id = a.item_id
                WHERE ci.is_trash = 0 AND a.status = 'Available' AND a.file_path IS NOT NULL AND (
                    path_within(a.file_path, $root) OR EXISTS (
                        SELECT 1 FROM archive_files af 
                        JOIN archive_roots ar ON ar.id = af.archive_id 
                        WHERE path_equal(ar.path, $root) AND path_equal(af.path, a.file_path)
                    )
                )
            ";
            cmd.Parameters.AddWithValue("$root", normRoot);

            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var filePath = reader.GetString(0);
                var itemId = reader.GetString(1);
                var dir = Path.GetDirectoryName(filePath);
                if (string.IsNullOrWhiteSpace(dir)) continue;
                dir = CollectionPaths.Normalize(dir);
                if (local)
                {
                    if (!directoryExists.TryGetValue(dir, out var exists))
                        directoryExists[dir] = exists = Directory.Exists(dir);
                    if (!exists) continue;
                }

                var cur = dir;
                while (!string.IsNullOrEmpty(cur) && CollectionPaths.IsWithin(cur, normRoot))
                {
                    if (!directoryItems.TryGetValue(cur, out var items)) directoryItems[cur] = items = [];
                    items.Add(itemId);
                    cur = Path.GetDirectoryName(cur);
                    if (cur is not null) cur = CollectionPaths.Normalize(cur);
                }
            }
        }

        foreach (var (path, items) in directoryItems) dirCounts[path] = items.Count;
        return BuildFolderTree(normRoot, normRoot, dirCounts);
    }

    private static List<ArchiveFolderNode> BuildFolderTree(string currentParent, string rootPath, Dictionary<string, int> dirCounts)
    {
        var directChildren = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        foreach (var path in dirCounts.Keys)
        {
            var parent = Path.GetDirectoryName(path);
            if (parent is not null && CollectionPaths.Equal(parent, currentParent))
            {
                directChildren.Add(path);
            }
        }

        var sortedChildren = directChildren
            .OrderBy(p => Path.GetFileName(p), StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var result = new List<ArchiveFolderNode>();
        foreach (var childPath in sortedChildren)
        {
            var node = new ArchiveFolderNode
            {
                Name = Path.GetFileName(childPath),
                FullPath = childPath,
                RelativePath = Path.GetRelativePath(rootPath, childPath),
                ItemCount = dirCounts.GetValueOrDefault(childPath, 0)
            };
            node.Subfolders.AddRange(BuildFolderTree(childPath, rootPath, dirCounts));
            result.Add(node);
        }

        return result;
    }

    // ----------------------------------------------------
    // OPERE E ASSET
    // ----------------------------------------------------

    public void UpsertItem(CollectionItem item)
    {
        Initialize();
        lock (_gate)
        {
            foreach (var asset in item.Assets)
            {
                asset.FilePath = CollectionPaths.Canonical(asset.FilePath);
                var owner = GetItemByFilePath(asset.FilePath);
                if (owner is not null && owner.Id != item.Id)
                    throw new InvalidOperationException("Il file è già associato a un'altra opera. Aggiornare la Raccolta.");
            }
            using var conn = OpenConnection();
            using var trans = conn.BeginTransaction();

            using (var cmd = conn.CreateCommand())
            {
                cmd.Transaction = trans;
                cmd.CommandText = @"
                    INSERT INTO collection_items (id, title, artist, description, notes, external_id, source_name, source_url, license, acquired_at, is_trash, trash_at)
                    VALUES ($id, $title, $artist, $desc, $notes, $extId, $src, $srcUrl, $lic, $acq, $trash, $trashAt)
                    ON CONFLICT(id) DO UPDATE SET
                        title = excluded.title,
                        artist = excluded.artist,
                        description = excluded.description,
                        notes = excluded.notes,
                        external_id = excluded.external_id,
                        source_name = excluded.source_name,
                        source_url = excluded.source_url,
                        license = excluded.license,
                        is_trash = excluded.is_trash,
                        trash_at = excluded.trash_at;
                ";
                cmd.Parameters.AddWithValue("$id", item.Id);
                cmd.Parameters.AddWithValue("$title", item.Title);
                cmd.Parameters.AddWithValue("$artist", item.Artist);
                cmd.Parameters.AddWithValue("$desc", item.Description);
                cmd.Parameters.AddWithValue("$notes", item.Notes);
                cmd.Parameters.AddWithValue("$extId", item.ExternalId);
                cmd.Parameters.AddWithValue("$src", item.SourceName);
                cmd.Parameters.AddWithValue("$srcUrl", item.SourceUrl);
                cmd.Parameters.AddWithValue("$lic", item.License);
                cmd.Parameters.AddWithValue("$acq", item.AcquiredAtUtc);
                cmd.Parameters.AddWithValue("$trash", item.IsTrash ? 1 : 0);
                cmd.Parameters.AddWithValue("$trashAt", (object?)item.TrashAtUtc ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            }

            // Inserisci / aggiorna asset
            foreach (var asset in item.Assets)
            {
                using var cmd = conn.CreateCommand();
                cmd.Transaction = trans;
                cmd.CommandText = @"
                    INSERT INTO assets (id, item_id, file_path, mime_type, width, height, file_size, sha256, perceptual_hash, is_preferred, role, status, added_at)
                    VALUES ($id, $itemId, $path, $mime, $w, $h, $size, $sha, $phash, $pref, $role, $status, $added)
                    ON CONFLICT(id) DO UPDATE SET
                        file_path = excluded.file_path,
                        mime_type = excluded.mime_type,
                        width = excluded.width,
                        height = excluded.height,
                        file_size = excluded.file_size,
                        sha256 = excluded.sha256,
                        perceptual_hash = excluded.perceptual_hash,
                        is_preferred = excluded.is_preferred,
                        status = excluded.status;
                ";
                cmd.Parameters.AddWithValue("$id", asset.Id);
                cmd.Parameters.AddWithValue("$itemId", item.Id);
                cmd.Parameters.AddWithValue("$path", asset.FilePath);
                cmd.Parameters.AddWithValue("$mime", asset.MimeType);
                cmd.Parameters.AddWithValue("$w", asset.Width);
                cmd.Parameters.AddWithValue("$h", asset.Height);
                cmd.Parameters.AddWithValue("$size", asset.FileSizeBytes);
                cmd.Parameters.AddWithValue("$sha", asset.Sha256);
                cmd.Parameters.AddWithValue("$phash", (object?)asset.PerceptualHash ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$pref", asset.IsPreferred ? 1 : 0);
                cmd.Parameters.AddWithValue("$role", asset.Role);
                cmd.Parameters.AddWithValue("$status", asset.Status);
                cmd.Parameters.AddWithValue("$added", asset.AddedAtUtc);
                cmd.ExecuteNonQuery();
            }

            trans.Commit();
        }
    }

    public void UpdateAsset(CollectionAsset asset)
    {
        Initialize(); lock (_gate)
        {
            using var conn = OpenConnection(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE assets SET file_path=$path, sha256=$hash, file_size=$size, width=$w, height=$h, status=$status WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", asset.Id); cmd.Parameters.AddWithValue("$path", CollectionPaths.Canonical(asset.FilePath));
            cmd.Parameters.AddWithValue("$hash", asset.Sha256); cmd.Parameters.AddWithValue("$size", asset.FileSizeBytes);
            cmd.Parameters.AddWithValue("$w", asset.Width); cmd.Parameters.AddWithValue("$h", asset.Height);
            cmd.Parameters.AddWithValue("$status", asset.Status); cmd.ExecuteNonQuery();
        }
    }

    public void RelocateAsset(string assetId, string originalPath, string destination)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var transaction = conn.BeginTransaction();
            using var update = conn.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = "UPDATE assets SET file_path=$destination, status='Available' WHERE id=$id AND path_equal(file_path,$original)";
            update.Parameters.AddWithValue("$id", assetId);
            update.Parameters.AddWithValue("$original", originalPath);
            update.Parameters.AddWithValue("$destination", CollectionPaths.Canonical(destination));
            if (update.ExecuteNonQuery() != 1) throw new IOException("Il percorso dell'immagine è cambiato durante l'operazione.");
            using var membership = conn.CreateCommand();
            membership.Transaction = transaction;
            membership.CommandText = "DELETE FROM archive_files WHERE path_equal(path,$original)";
            membership.Parameters.AddWithValue("$original", originalPath);
            membership.ExecuteNonQuery();
            transaction.Commit();
        }
    }

    public void BackupTo(string destination)
    {
        Initialize();
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(destination))!);
            if (File.Exists(destination)) throw new IOException("Il backup esiste già.");
            using var source = OpenConnection();
            using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destination, Pooling = false }.ToString());
            target.Open();
            source.BackupDatabase(target);
        }
    }

    public void UpdateDetails(string id, string title, string artist, string notes)
    {
        Initialize(); lock (_gate)
        {
            using var conn = OpenConnection(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE collection_items SET title=$t,artist=$a,notes=$n WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", id); cmd.Parameters.AddWithValue("$t", title);
            cmd.Parameters.AddWithValue("$a", artist); cmd.Parameters.AddWithValue("$n", notes); cmd.ExecuteNonQuery();
        }
        ItemDetailsChanged?.Invoke();
    }

    public CollectionItem? GetItemByFilePath(string filePath)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT item_id FROM assets WHERE path_equal(file_path, $path) LIMIT 1";
            cmd.Parameters.AddWithValue("$path", CollectionPaths.Canonical(filePath));
            var itemId = cmd.ExecuteScalar() as string;
            if (string.IsNullOrEmpty(itemId)) return null;

            return GetItem(itemId);
        }
    }

    public CollectionItem? GetItem(string id, string? archivePathPrefix = null, bool includeSubfolders = true)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();

            CollectionItem? item = null;
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT id, title, artist, description, notes, external_id, source_name, source_url, license, acquired_at, is_trash, trash_at FROM collection_items WHERE id = $id";
                cmd.Parameters.AddWithValue("$id", id);
                using var reader = cmd.ExecuteReader();
                if (reader.Read())
                {
                    item = new CollectionItem
                    {
                        Id = reader.GetString(0),
                        Title = reader.GetString(1),
                        Artist = reader.GetString(2),
                        Description = reader.IsDBNull(3) ? "" : reader.GetString(3),
                        Notes = reader.IsDBNull(4) ? "" : reader.GetString(4),
                        ExternalId = reader.IsDBNull(5) ? "" : reader.GetString(5),
                        SourceName = reader.IsDBNull(6) ? "" : reader.GetString(6),
                        SourceUrl = reader.IsDBNull(7) ? "" : reader.GetString(7),
                        License = reader.IsDBNull(8) ? "" : reader.GetString(8),
                        AcquiredAtUtc = reader.GetString(9),
                        IsTrash = reader.GetInt32(10) == 1,
                        TrashAtUtc = reader.IsDBNull(11) ? null : reader.GetString(11)
                    };
                }
            }

            if (item is null) return null;

            // Carica asset
            LoadItemAssets(conn, item, archivePathPrefix, includeSubfolders);
            item.Tags = LoadTagsForItem(conn, item.Id);
            item.CollectionIds = LoadCollectionsForItem(conn, item.Id);

            return item;
        }
    }

    public List<CollectionItem> GetItemsByArtistNormalized(string artist)
    {
        if (string.IsNullOrWhiteSpace(artist)) return [];
        return QueryItems(searchText: artist.Trim());
    }

    public List<CollectionItem> QueryItems(
        string? searchText = null,
        string? archivePathPrefix = null,
        string? collectionId = null,
        string? tagNormalized = null,
        int sizeFilterMode = 0, // 0=All, 1=>2000, 2=1000-2000, 3=<1000, 4=>=4000
        bool isTrash = false,
        int limit = -1, int offset = 0, int sortMode = 0,
        int smartFilterMode = 0, IReadOnlyCollection<string>? anyTags = null, bool includeSubfolders = true) =>
        QueryItemsCore(searchText, archivePathPrefix, collectionId, tagNormalized, sizeFilterMode, isTrash, limit, offset, sortMode, false, smartFilterMode, anyTags, includeSubfolders).Items;

    internal List<string> QueryItemIds(string? searchText, string? archivePathPrefix, string? collectionId,
        string? tagNormalized, int sizeFilterMode, bool isTrash, int sortMode, int smartFilterMode,
        IReadOnlyCollection<string> anyTags, bool includeSubfolders)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            ConfigureItemQuery(cmd, searchText, archivePathPrefix, collectionId, tagNormalized, sizeFilterMode,
                isTrash, -1, 0, sortMode, smartFilterMode, anyTags, includeSubfolders, ItemProjection.Ids);
            using var reader = cmd.ExecuteReader();
            var ids = new List<string>();
            while (reader.Read()) ids.Add(reader.GetString(0));
            return ids;
        }
    }

    private enum ItemProjection { Full, Count, Ids }

    private static void ConfigureItemQuery(SqliteCommand cmd, string? searchText, string? archivePathPrefix,
        string? collectionId, string? tagNormalized, int sizeFilterMode, bool isTrash, int limit, int offset,
        int sortMode, int smartFilterMode, IReadOnlyCollection<string>? anyTags, bool includeSubfolders, ItemProjection projection)
    {
        var tagKeys = (anyTags ?? []).Concat(string.IsNullOrWhiteSpace(tagNormalized) ? [] : new[] { tagNormalized })
            .Where(tag => !string.IsNullOrWhiteSpace(tag)).Select(tag => tag.Trim().ToLowerInvariant()).Distinct().ToArray();

        var columns = projection == ItemProjection.Full
            ? "ci.id, ci.title, ci.artist, ci.description, ci.notes, ci.external_id, ci.source_name, ci.source_url, ci.license, ci.acquired_at, ci.is_trash, ci.trash_at"
            : "ci.id";
        var query = $@"
            SELECT DISTINCT {columns}
            FROM collection_items ci
            LEFT JOIN assets a ON a.item_id = ci.id
            LEFT JOIN item_tags it ON it.item_id = ci.id
            LEFT JOIN tags t ON t.id = it.tag_id
            LEFT JOIN collection_memberships cm ON cm.item_id = ci.id
            WHERE ci.is_trash = $trash
        ";

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            query += " AND (ci.title LIKE $search OR ci.artist LIKE $search OR ci.notes LIKE $search)";
        }

        if (!string.IsNullOrWhiteSpace(archivePathPrefix))
        {
            query += " AND " + ArchiveAssetFilter;
        }

        if (!string.IsNullOrWhiteSpace(collectionId))
        {
            query += " AND cm.collection_id = $collId";
        }

        if (tagKeys.Length > 0)
        {
            query += " AND t.normalized_key IN (" + string.Join(",", tagKeys.Select((_, index) => "$tag" + index)) + ")";
        }

        switch (sizeFilterMode)
        {
            case 1:
                query += " AND MAX(COALESCE(a.width, 0), COALESCE(a.height, 0)) >= 2000";
                break;
            case 2:
                query += " AND MAX(COALESCE(a.width, 0), COALESCE(a.height, 0)) >= 1000 AND MAX(COALESCE(a.width, 0), COALESCE(a.height, 0)) < 2000";
                break;
            case 3:
                query += " AND (MAX(COALESCE(a.width, 0), COALESCE(a.height, 0)) < 1000 OR a.width IS NULL OR a.width = 0)";
                break;
            case 4:
                query += " AND MAX(COALESCE(a.width, 0), COALESCE(a.height, 0)) >= 4000";
                break;
        }

        switch (smartFilterMode)
        {
            case 1:
                query += " AND (ci.artist IS NULL OR TRIM(ci.artist) = '' OR LOWER(TRIM(ci.artist)) IN ('sconosciuto', 'anonimo', 'unknown', 'autore sconosciuto', 'artista sconosciuto', 'test'))";
                break;
            case 2:
                query += " AND MAX(COALESCE(a.width, 0), COALESCE(a.height, 0)) >= 4000";
                break;
            case 3:
                query += " AND ci.acquired_at >= datetime('now', '-30 days')";
                break;
            case 4:
                query += " AND a.file_size >= 20971520";
                break;
            case 5:
                query += @" AND (
                    ci.title LIKE '%photo%' OR ci.title LIKE '%foto%' OR ci.title LIKE '%fotograf%' OR ci.title LIKE '%atelier%' OR
                    ci.title LIKE '%studio per%' OR ci.title LIKE '%studio di%' OR ci.title LIKE '%study for%' OR ci.title LIKE '%study of%' OR ci.title LIKE '%studie%' OR
                    ci.title LIKE '%sketch%' OR ci.title LIKE '%schizzo%' OR ci.title LIKE '%bozzetto%' OR ci.title LIKE '%skizze%' OR ci.title LIKE '%croquis%' OR ci.title LIKE '%esquisse%' OR
                    ci.title LIKE '%drawing%' OR ci.title LIKE '%disegno%' OR ci.title LIKE '%dessin%' OR ci.title LIKE '%zeichnung%' OR ci.title LIKE '%entwurf%' OR
                    ci.title LIKE '%tomb%' OR ci.title LIKE '%tomba%' OR ci.title LIKE '%grave%' OR ci.title LIKE '%monument%' OR ci.title LIKE '%monumento%' OR
                    ci.title LIKE '%signature%' OR ci.title LIKE '%firma%' OR ci.title LIKE '%maschera mortuaria%' OR ci.title LIKE '%death mask%' OR
                    ci.title LIKE '%cimitero%' OR ci.title LIKE '%cemetery%' OR ci.title LIKE '%targa%'
                )";
                break;
            case 6:
                query += @" AND NOT (
                    ci.title LIKE '%photo%' OR ci.title LIKE '%foto%' OR ci.title LIKE '%fotograf%' OR ci.title LIKE '%atelier%' OR
                    ci.title LIKE '%studio per%' OR ci.title LIKE '%studio di%' OR ci.title LIKE '%study for%' OR ci.title LIKE '%study of%' OR ci.title LIKE '%studie%' OR
                    ci.title LIKE '%sketch%' OR ci.title LIKE '%schizzo%' OR ci.title LIKE '%bozzetto%' OR ci.title LIKE '%skizze%' OR ci.title LIKE '%croquis%' OR ci.title LIKE '%esquisse%' OR
                    ci.title LIKE '%drawing%' OR ci.title LIKE '%disegno%' OR ci.title LIKE '%dessin%' OR ci.title LIKE '%zeichnung%' OR ci.title LIKE '%entwurf%' OR
                    ci.title LIKE '%tomb%' OR ci.title LIKE '%tomba%' OR ci.title LIKE '%grave%' OR ci.title LIKE '%monument%' OR ci.title LIKE '%monumento%' OR
                    ci.title LIKE '%signature%' OR ci.title LIKE '%firma%' OR ci.title LIKE '%maschera mortuaria%' OR ci.title LIKE '%death mask%' OR
                    ci.title LIKE '%cimitero%' OR ci.title LIKE '%cemetery%' OR ci.title LIKE '%targa%'
                )";
                break;
        }

        if (projection == ItemProjection.Count) query = "SELECT COUNT(*) FROM (" + query + ")";
        else query += (sortMode switch
        {
            1 => " ORDER BY ci.title COLLATE NOCASE, ci.id",
            2 => " ORDER BY ci.artist COLLATE NOCASE, ci.title COLLATE NOCASE, ci.id",
            3 => " ORDER BY (SELECT MAX(CAST(width AS INTEGER)*height) FROM assets WHERE item_id=ci.id) DESC, ci.id",
            4 => " ORDER BY ci.acquired_at ASC, ci.id",
            5 => " ORDER BY ci.title COLLATE NOCASE DESC, ci.id",
            6 => " ORDER BY ci.artist COLLATE NOCASE DESC, ci.title COLLATE NOCASE DESC, ci.id",
            7 => " ORDER BY (SELECT MIN(CAST(width AS INTEGER)*height) FROM assets WHERE item_id=ci.id) ASC, ci.id",
            8 => " ORDER BY (SELECT MAX(file_size) FROM assets WHERE item_id=ci.id) DESC, ci.id",
            9 => " ORDER BY (SELECT MIN(file_size) FROM assets WHERE item_id=ci.id) ASC, ci.id",
            _ => " ORDER BY ci.acquired_at DESC, ci.id"
        }) + " LIMIT $limit OFFSET $offset";

        cmd.CommandText = query;
        cmd.Parameters.AddWithValue("$trash", isTrash ? 1 : 0);
        cmd.Parameters.AddWithValue("$limit", limit);
        cmd.Parameters.AddWithValue("$offset", Math.Max(0, offset));

        if (!string.IsNullOrWhiteSpace(searchText))
            cmd.Parameters.AddWithValue("$search", $"%{searchText.Trim()}%");

        if (!string.IsNullOrWhiteSpace(archivePathPrefix))
        {
            cmd.Parameters.AddWithValue("$archivePath", CollectionPaths.Normalize(archivePathPrefix));
            cmd.Parameters.AddWithValue("$includeSubfolders", includeSubfolders);
        }

        if (!string.IsNullOrWhiteSpace(collectionId))
            cmd.Parameters.AddWithValue("$collId", collectionId);

        for (var index = 0; index < tagKeys.Length; index++)
            cmd.Parameters.AddWithValue("$tag" + index, tagKeys[index]);
    }

    private (List<CollectionItem> Items, int Total) QueryItemsCore(string? searchText, string? archivePathPrefix,
        string? collectionId, string? tagNormalized, int sizeFilterMode, bool isTrash, int limit, int offset, int sortMode, bool countOnly,
        int smartFilterMode = 0, IReadOnlyCollection<string>? anyTags = null, bool includeSubfolders = true)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();
            var items = new List<CollectionItem>();
            using (var cmd = conn.CreateCommand())
            {
                ConfigureItemQuery(cmd, searchText, archivePathPrefix, collectionId, tagNormalized, sizeFilterMode,
                    isTrash, limit, offset, sortMode, smartFilterMode, anyTags, includeSubfolders,
                    countOnly ? ItemProjection.Count : ItemProjection.Full);

                if (countOnly) return ([], Convert.ToInt32(cmd.ExecuteScalar()));
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    items.Add(new CollectionItem
                    {
                        Id = reader.GetString(0),
                        Title = reader.GetString(1),
                        Artist = reader.GetString(2),
                        Description = reader.IsDBNull(3) ? "" : reader.GetString(3),
                        Notes = reader.IsDBNull(4) ? "" : reader.GetString(4),
                        ExternalId = reader.IsDBNull(5) ? "" : reader.GetString(5),
                        SourceName = reader.IsDBNull(6) ? "" : reader.GetString(6),
                        SourceUrl = reader.IsDBNull(7) ? "" : reader.GetString(7),
                        License = reader.IsDBNull(8) ? "" : reader.GetString(8),
                        AcquiredAtUtc = reader.GetString(9),
                        IsTrash = reader.GetInt32(10) == 1,
                        TrashAtUtc = reader.IsDBNull(11) ? null : reader.GetString(11)
                    });
                }
            }

            // Riempie asset e tag per ogni item
            foreach (var item in items)
            {
                LoadItemAssets(conn, item, archivePathPrefix, includeSubfolders);
                item.Tags = LoadTagsForItem(conn, item.Id);
                item.CollectionIds = LoadCollectionsForItem(conn, item.Id);
            }

            return (items, items.Count);
        }
    }

    private static void LoadItemAssets(SqliteConnection conn, CollectionItem item, string? archivePath, bool includeSubfolders)
    {
        item.Assets = LoadAssetsForItem(conn, item.Id);
        if (string.IsNullOrWhiteSpace(archivePath) || CollectionPaths.IsProviderPath(archivePath)) return;
        var matching = item.Assets.FirstOrDefault(asset => asset.Status == "Available" &&
            CollectionPaths.IsInFolder(asset.FilePath, archivePath, includeSubfolders));
        if (matching is not null)
            foreach (var asset in item.Assets) asset.IsPreferred = asset.Id == matching.Id;
    }

    private static List<CollectionAsset> LoadAssetsForItem(SqliteConnection conn, string itemId)
    {
        var list = new List<CollectionAsset>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, item_id, file_path, mime_type, width, height, file_size, sha256, perceptual_hash, is_preferred, role, status, added_at FROM assets WHERE item_id = $id ORDER BY is_preferred DESC";
        cmd.Parameters.AddWithValue("$id", itemId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new CollectionAsset
            {
                Id = reader.GetString(0),
                ItemId = reader.GetString(1),
                FilePath = reader.GetString(2),
                MimeType = reader.IsDBNull(3) ? "image/jpeg" : reader.GetString(3),
                Width = reader.GetInt32(4),
                Height = reader.GetInt32(5),
                FileSizeBytes = reader.GetInt64(6),
                Sha256 = reader.GetString(7),
                PerceptualHash = reader.IsDBNull(8) ? null : reader.GetString(8),
                IsPreferred = reader.GetInt32(9) == 1,
                Role = reader.GetString(10),
                Status = reader.GetString(11),
                AddedAtUtc = reader.GetString(12)
            });
        }
        return list;
    }

    private static List<string> LoadTagsForItem(SqliteConnection conn, string itemId)
    {
        var list = new List<string>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT t.name FROM tags t INNER JOIN item_tags it ON it.tag_id = t.id WHERE it.item_id = $id ORDER BY t.name ASC";
        cmd.Parameters.AddWithValue("$id", itemId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(reader.GetString(0));
        }
        return list;
    }

    private static List<string> LoadCollectionsForItem(SqliteConnection conn, string itemId)
    {
        var list = new List<string>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT collection_id FROM collection_memberships WHERE item_id = $id";
        cmd.Parameters.AddWithValue("$id", itemId);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(reader.GetString(0));
        }
        return list;
    }

    public void SetItemTrash(string itemId, bool isTrash)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE collection_items SET is_trash = $trash, trash_at = $at WHERE id = $id";
            cmd.Parameters.AddWithValue("$trash", isTrash ? 1 : 0);
            cmd.Parameters.AddWithValue("$at", isTrash ? DateTimeOffset.UtcNow.ToString("o") : (object)DBNull.Value);
            cmd.Parameters.AddWithValue("$id", itemId);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteItemPermanently(string itemId)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM collection_items WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", itemId);
            cmd.ExecuteNonQuery();
        }
    }

    // ----------------------------------------------------
    // DUPLICATI
    // ----------------------------------------------------

    public int CountDuplicates(string? archivePathPrefix = null)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();
            var normPrefix = string.IsNullOrWhiteSpace(archivePathPrefix) ? null : CollectionPaths.Normalize(archivePathPrefix);
            using var cmd = conn.CreateCommand();
            if (normPrefix is not null)
            {
                cmd.CommandText = @"
                    SELECT COUNT(*) FROM (
                        SELECT a.sha256, COUNT(DISTINCT a.item_id) as c
                        FROM assets a
                        INNER JOIN collection_items ci ON ci.id = a.item_id
                        WHERE ci.is_trash = 0 AND a.status = 'Available' AND LENGTH(a.sha256) > 0
                          AND (path_within(a.file_path, $root) OR EXISTS (
                              SELECT 1 FROM archive_files af JOIN archive_roots ar ON ar.id = af.archive_id
                              WHERE path_equal(ar.path, $root) AND path_equal(af.path, a.file_path)
                          ))
                        GROUP BY a.sha256
                        HAVING c > 1
                    );
                ";
                cmd.Parameters.AddWithValue("$root", normPrefix);
            }
            else
            {
                cmd.CommandText = @"
                    SELECT COUNT(*) FROM (
                        SELECT a.sha256, COUNT(DISTINCT a.item_id) as c
                        FROM assets a
                        INNER JOIN collection_items ci ON ci.id = a.item_id
                        WHERE ci.is_trash = 0 AND a.status = 'Available' AND LENGTH(a.sha256) > 0
                        GROUP BY a.sha256
                        HAVING c > 1
                    );
                ";
            }
            var result = cmd.ExecuteScalar();
            return result is long l ? (int)l : 0;
        }
    }

    public List<(string Id, string Title, string SourceName, bool HasDaVagliare, bool HasStudio)> GetItemCurationSummaries()
    {
        Initialize();
        lock (_gate)
        {
            var list = new List<(string Id, string Title, string SourceName, bool HasDaVagliare, bool HasStudio)>();
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT ci.id, ci.title, ci.source_name,
                       MAX(CASE WHEN t.normalized_key = 'da-vagliare' THEN 1 ELSE 0 END) as has_vagliare,
                       MAX(CASE WHEN t.normalized_key = 'studio' THEN 1 ELSE 0 END) as has_studio
                FROM collection_items ci
                LEFT JOIN item_tags it ON it.item_id = ci.id
                LEFT JOIN tags t ON t.id = it.tag_id
                WHERE ci.is_trash = 0
                GROUP BY ci.id, ci.title, ci.source_name;
            ";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add((
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? "" : reader.GetString(2),
                    reader.GetInt32(3) == 1,
                    reader.GetInt32(4) == 1
                ));
            }
            return list;
        }
    }

    public List<DuplicateCandidate> FindExactDuplicates(string? archivePathPrefix = null)
    {
        Initialize();
        lock (_gate)
        {
            var results = new List<DuplicateCandidate>();
            using var conn = OpenConnection();

            var normPrefix = string.IsNullOrWhiteSpace(archivePathPrefix) ? null : CollectionPaths.Normalize(archivePathPrefix);

            // Raggruppa per sha256 tra gli item non nel cestino
            using var cmd = conn.CreateCommand();
            if (normPrefix is not null)
            {
                cmd.CommandText = @"
                    SELECT a.sha256, COUNT(DISTINCT a.item_id) as c
                    FROM assets a
                    INNER JOIN collection_items ci ON ci.id = a.item_id
                    WHERE ci.is_trash = 0 AND a.status = 'Available' AND LENGTH(a.sha256) > 0
                      AND (path_within(a.file_path, $root) OR EXISTS (
                          SELECT 1 FROM archive_files af JOIN archive_roots ar ON ar.id = af.archive_id
                          WHERE path_equal(ar.path, $root) AND path_equal(af.path, a.file_path)
                      ))
                    GROUP BY a.sha256
                    HAVING c > 1;
                ";
                cmd.Parameters.AddWithValue("$root", normPrefix);
            }
            else
            {
                cmd.CommandText = @"
                    SELECT a.sha256, COUNT(DISTINCT a.item_id) as c
                    FROM assets a
                    INNER JOIN collection_items ci ON ci.id = a.item_id
                    WHERE ci.is_trash = 0 AND a.status = 'Available' AND LENGTH(a.sha256) > 0
                    GROUP BY a.sha256
                    HAVING c > 1;
                ";
            }

            var duplicateHashes = new List<string>();
            using (var reader = cmd.ExecuteReader())
            {
                while (reader.Read())
                {
                    duplicateHashes.Add(reader.GetString(0));
                }
            }

            foreach (var sha in duplicateHashes)
            {
                var itemsForSha = new List<string>();
                using (var subCmd = conn.CreateCommand())
                {
                    if (normPrefix is not null)
                    {
                        subCmd.CommandText = @"
                            SELECT DISTINCT a.item_id
                            FROM assets a
                            INNER JOIN collection_items ci ON ci.id = a.item_id
                            WHERE a.sha256 = $sha AND ci.is_trash = 0 AND a.status = 'Available'
                              AND (path_within(a.file_path, $root) OR EXISTS (
                                  SELECT 1 FROM archive_files af JOIN archive_roots ar ON ar.id = af.archive_id
                                  WHERE path_equal(ar.path, $root) AND path_equal(af.path, a.file_path)
                              ))
                            ORDER BY a.item_id;
                        ";
                        subCmd.Parameters.AddWithValue("$sha", sha);
                        subCmd.Parameters.AddWithValue("$root", normPrefix);
                    }
                    else
                    {
                        subCmd.CommandText = @"
                            SELECT DISTINCT a.item_id
                            FROM assets a
                            INNER JOIN collection_items ci ON ci.id = a.item_id
                            WHERE a.sha256 = $sha AND ci.is_trash = 0 AND a.status = 'Available'
                            ORDER BY a.item_id;
                        ";
                        subCmd.Parameters.AddWithValue("$sha", sha);
                    }
                    using var subReader = subCmd.ExecuteReader();
                    while (subReader.Read())
                    {
                        itemsForSha.Add(subReader.GetString(0));
                    }
                }

                if (itemsForSha.Count >= 2)
                {
                    for (int i = 0; i < itemsForSha.Count - 1; i++)
                    {
                        var itemA = GetItem(itemsForSha[i]);
                        var itemB = GetItem(itemsForSha[i + 1]);
                        if (itemA is not null && itemB is not null && !ShouldKeepBoth(itemA, itemB))
                        {
                            results.Add(new DuplicateCandidate
                            {
                                ItemA = itemA,
                                ItemB = itemB,
                                Reason = "Stessa impronta SHA-256 (da verificare sui file attuali)",
                                SimilarityScore = 1.0,
                                IsExactByteMatch = true
                            });
                        }
                    }
                }
            }

            return results;
        }
    }

    public void SaveDuplicateDecision(string itemIdA, string itemIdB, string decision)
    {
        Initialize();
        lock (_gate)
        {
            if (string.CompareOrdinal(itemIdA, itemIdB) > 0) (itemIdA, itemIdB) = (itemIdB, itemIdA);
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO duplicate_decisions (item_id_a, item_id_b, decision, decided_at)
                VALUES ($a, $b, $dec, $at)
                ON CONFLICT(item_id_a, item_id_b) DO UPDATE SET
                    decision = excluded.decision,
                    decided_at = excluded.decided_at;
            ";
            cmd.Parameters.AddWithValue("$a", itemIdA);
            cmd.Parameters.AddWithValue("$b", itemIdB);
            cmd.Parameters.AddWithValue("$dec", decision);
            cmd.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("o"));
            cmd.ExecuteNonQuery();
            using var version = conn.CreateCommand();
            version.CommandText = "INSERT OR REPLACE INTO duplicate_decision_versions VALUES ($a,$b,$fa,$fb)";
            version.Parameters.AddWithValue("$a", itemIdA);
            version.Parameters.AddWithValue("$b", itemIdB);
            version.Parameters.AddWithValue("$fa", Fingerprint(GetItem(itemIdA)));
            version.Parameters.AddWithValue("$fb", Fingerprint(GetItem(itemIdB)));
            version.ExecuteNonQuery();
        }
    }

    // ----------------------------------------------------
    // TAG
    // ----------------------------------------------------

    public int CountItems(string? searchText = null, string? archivePath = null, string? collectionId = null,
        string? tag = null, int sizeFilterMode = 0, bool isTrash = false, int smartFilterMode = 0, IReadOnlyCollection<string>? anyTags = null, bool includeSubfolders = true) =>
        QueryItemsCore(searchText, archivePath, collectionId, tag, sizeFilterMode, isTrash, -1, 0, 0, true, smartFilterMode, anyTags, includeSubfolders).Total;

    public void AddAssetCopy(string sourceAssetId, string destination, string sha256, long size)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"INSERT INTO assets
                (id,item_id,file_path,mime_type,width,height,file_size,sha256,perceptual_hash,is_preferred,role,status,added_at)
                SELECT $id,item_id,$path,mime_type,width,height,$size,$hash,perceptual_hash,0,'Copy','Available',$added
                FROM assets WHERE id=$source";
            cmd.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
            cmd.Parameters.AddWithValue("$path", CollectionPaths.Canonical(destination));
            cmd.Parameters.AddWithValue("$size", size);
            cmd.Parameters.AddWithValue("$hash", sha256.ToLowerInvariant());
            cmd.Parameters.AddWithValue("$added", DateTimeOffset.UtcNow.ToString("o"));
            cmd.Parameters.AddWithValue("$source", sourceAssetId);
            if (cmd.ExecuteNonQuery() != 1) throw new IOException("L'opera originale non è più presente nel catalogo.");
        }
    }

    private static string Fingerprint(CollectionItem? item) => item is null ? "" : string.Join("|",
        item.Assets.OrderBy(a => a.Id).Select(a => $"{a.Id}:{a.Sha256}:{a.Status}:{a.FileSizeBytes}"));

    private bool ShouldKeepBoth(CollectionItem a, CollectionItem b)
    {
        if (string.CompareOrdinal(a.Id, b.Id) > 0) (a, b) = (b, a);
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM duplicate_decisions d JOIN duplicate_decision_versions v USING(item_id_a,item_id_b) WHERE d.item_id_a=$a AND d.item_id_b=$b AND d.decision='KeepBoth' AND v.fingerprint_a=$fa AND v.fingerprint_b=$fb";
        cmd.Parameters.AddWithValue("$a", a.Id); cmd.Parameters.AddWithValue("$b", b.Id);
        cmd.Parameters.AddWithValue("$fa", Fingerprint(a)); cmd.Parameters.AddWithValue("$fb", Fingerprint(b));
        return cmd.ExecuteScalar() is not null;
    }

    public bool IsExcluded(string path, string hash)
    {
        Initialize(); lock (_gate)
        {
            using var conn = OpenConnection(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM excluded_files WHERE path_equal(path,$p) AND sha256=$h";
            cmd.Parameters.AddWithValue("$p", path); cmd.Parameters.AddWithValue("$h", hash);
            return cmd.ExecuteScalar() is not null;
        }
    }

    public bool HasOtherReference(string path, string itemId)
    {
        Initialize(); lock (_gate)
        {
            using var conn = OpenConnection(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM assets WHERE item_id<>$id AND path_equal(file_path,$path) LIMIT 1";
            cmd.Parameters.AddWithValue("$id", itemId); cmd.Parameters.AddWithValue("$path", path);
            return cmd.ExecuteScalar() is not null;
        }
    }

    public void RemoveFromCatalog(CollectionItem item)
    {
        Initialize(); lock (_gate)
        {
            using var conn = OpenConnection(); using var tx = conn.BeginTransaction();
            using (var receipt = conn.CreateCommand())
            {
                receipt.Transaction = tx;
                receipt.CommandText = "INSERT OR REPLACE INTO removed_item_receipts VALUES($id,$item,$recovery,$at)";
                receipt.Parameters.AddWithValue("$id", item.Id);
                receipt.Parameters.AddWithValue("$item", System.Text.Json.JsonSerializer.Serialize(item));
                receipt.Parameters.AddWithValue("$recovery", System.Text.Json.JsonSerializer.Serialize(GetTrashFiles(item.Id)));
                receipt.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToString("o")); receipt.ExecuteNonQuery();
            }
            foreach (var asset in item.Assets)
            {
                using var cmd = conn.CreateCommand(); cmd.Transaction = tx;
                cmd.CommandText = "INSERT OR REPLACE INTO excluded_files VALUES ($p,$h)";
                cmd.Parameters.AddWithValue("$p", asset.FilePath); cmd.Parameters.AddWithValue("$h", asset.Sha256); cmd.ExecuteNonQuery();
            }
            using var delete = conn.CreateCommand(); delete.Transaction = tx;
            delete.CommandText = "DELETE FROM collection_items WHERE id=$id"; delete.Parameters.AddWithValue("$id", item.Id); delete.ExecuteNonQuery();
            tx.Commit();
        }
    }

    public sealed record TrashFile(string AssetId, string OriginalPath, string TrashPath);
    public List<TrashFile> GetTrashFiles(string itemId)
    {
        Initialize(); lock (_gate)
        {
            using var conn = OpenConnection(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT asset_id,original_path,trash_path FROM trash_files WHERE item_id=$id";
            cmd.Parameters.AddWithValue("$id", itemId); using var r = cmd.ExecuteReader(); var result = new List<TrashFile>();
            while (r.Read()) result.Add(new(r.GetString(0), r.GetString(1), r.GetString(2)));
            return result;
        }
    }
    public void RecordTrashFile(string assetId, string itemId, string original, string destination, string hash)
    {
        Initialize(); lock (_gate)
        {
            using var conn = OpenConnection(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT OR REPLACE INTO trash_files VALUES($a,$i,$o,$d,$h)";
            cmd.Parameters.AddWithValue("$a", assetId); cmd.Parameters.AddWithValue("$i", itemId);
            cmd.Parameters.AddWithValue("$o", original); cmd.Parameters.AddWithValue("$d", destination); cmd.Parameters.AddWithValue("$h", hash); cmd.ExecuteNonQuery();
        }
    }
    public void ClearTrashFile(string assetId)
    {
        Initialize(); lock (_gate)
        {
            using var conn = OpenConnection(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM trash_files WHERE asset_id=$id"; cmd.Parameters.AddWithValue("$id", assetId); cmd.ExecuteNonQuery();
        }
    }

    public void RecordArchiveFile(string archiveId, string path)
    {
        Initialize(); lock (_gate)
        {
            using var conn = OpenConnection(); using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT OR IGNORE INTO archive_files VALUES ($id,$p)";
            cmd.Parameters.AddWithValue("$id", archiveId); cmd.Parameters.AddWithValue("$p", path); cmd.ExecuteNonQuery();
        }
    }

    // Scan reconciliation must include missing and trashed assets, without gallery paging.
    public List<CollectionAsset> GetArchiveAssets(string archivePath)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"SELECT a.id, a.item_id, a.file_path, a.status FROM assets a
                WHERE path_within(a.file_path,$root) OR EXISTS (
                    SELECT 1 FROM archive_files af JOIN archive_roots ar ON ar.id=af.archive_id
                    WHERE path_equal(ar.path,$root) AND path_equal(af.path,a.file_path))";
            cmd.Parameters.AddWithValue("$root", CollectionPaths.Normalize(archivePath));
            using var reader = cmd.ExecuteReader();
            var result = new List<CollectionAsset>();
            while (reader.Read()) result.Add(new CollectionAsset
            {
                Id = reader.GetString(0), ItemId = reader.GetString(1), FilePath = reader.GetString(2),
                Status = reader.IsDBNull(3) ? "Available" : reader.GetString(3)
            });
            return result;
        }
    }

    public void MarkAssetMissing(string assetId)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "UPDATE assets SET status='Missing' WHERE id=$id";
            cmd.Parameters.AddWithValue("$id", assetId);
            cmd.ExecuteNonQuery();
        }
    }

    public void ReplaceArchiveFiles(string archiveId, IEnumerable<string> paths)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var transaction = conn.BeginTransaction();
            using var clear = conn.CreateCommand();
            clear.Transaction = transaction;
            clear.CommandText = "DELETE FROM archive_files WHERE archive_id=$id";
            clear.Parameters.AddWithValue("$id", archiveId);
            clear.ExecuteNonQuery();
            using var insert = conn.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = "INSERT OR IGNORE INTO archive_files VALUES ($id,$path)";
            insert.Parameters.AddWithValue("$id", archiveId);
            var pathParameter = insert.Parameters.Add("$path", SqliteType.Text);
            foreach (var path in paths) { pathParameter.Value = path; insert.ExecuteNonQuery(); }
            transaction.Commit();
        }
    }

    private const string ArchiveAssetFilter = "a.status = 'Available' AND a.file_path IS NOT NULL AND (path_in_folder(a.file_path,$archivePath,$includeSubfolders) OR ($includeSubfolders=1 AND EXISTS (SELECT 1 FROM archive_files af JOIN archive_roots ar ON ar.id=af.archive_id WHERE path_equal(ar.path,$archivePath) AND path_equal(af.path,a.file_path))))";

    public List<CollectionTag> GetAllTags(string? archivePath = null, bool includeSubfolders = true)
    {
        Initialize();
        lock (_gate)
        {
            var list = new List<CollectionTag>();
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT t.id, t.name, t.normalized_key, COUNT(it.item_id) as count
                FROM tags t
                LEFT JOIN item_tags it ON it.tag_id = t.id
                GROUP BY t.id, t.name, t.normalized_key
                ORDER BY t.name ASC;
            ";
            if (!string.IsNullOrWhiteSpace(archivePath))
            {
                cmd.CommandText = @"SELECT t.id, t.name, t.normalized_key, COUNT(DISTINCT ci.id)
                    FROM tags t JOIN item_tags it ON it.tag_id=t.id
                    JOIN collection_items ci ON ci.id=it.item_id JOIN assets a ON a.item_id=ci.id
                    WHERE ci.is_trash=0 AND " + ArchiveAssetFilter + @"
                    GROUP BY t.id,t.name,t.normalized_key ORDER BY t.name ASC";
                cmd.Parameters.AddWithValue("$archivePath", CollectionPaths.Normalize(archivePath));
                cmd.Parameters.AddWithValue("$includeSubfolders", includeSubfolders);
            }
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new CollectionTag
                {
                    Id = reader.GetString(0),
                    Name = reader.GetString(1),
                    NormalizedKey = reader.GetString(2),
                    ItemCount = reader.GetInt32(3)
                });
            }
            return list;
        }
    }

    public void AddTagToItem(string itemId, string tagName)
    {
        if (string.IsNullOrWhiteSpace(tagName)) return;
        var clean = tagName.Trim();
        var norm = clean.ToLowerInvariant();

        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();

            // Crea o prendi tag
            string tagId;
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT id FROM tags WHERE normalized_key = $norm LIMIT 1";
                cmd.Parameters.AddWithValue("$norm", norm);
                var existing = cmd.ExecuteScalar() as string;
                if (!string.IsNullOrEmpty(existing))
                {
                    tagId = existing;
                }
                else
                {
                    tagId = Guid.NewGuid().ToString();
                    using var insertCmd = conn.CreateCommand();
                    insertCmd.CommandText = "INSERT INTO tags (id, name, normalized_key) VALUES ($id, $name, $norm)";
                    insertCmd.Parameters.AddWithValue("$id", tagId);
                    insertCmd.Parameters.AddWithValue("$name", clean);
                    insertCmd.Parameters.AddWithValue("$norm", norm);
                    insertCmd.ExecuteNonQuery();
                }
            }

            // Associa tag all'item
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = "INSERT OR IGNORE INTO item_tags (item_id, tag_id) VALUES ($item, $tag)";
                cmd.Parameters.AddWithValue("$item", itemId);
                cmd.Parameters.AddWithValue("$tag", tagId);
                cmd.ExecuteNonQuery();
            }
        }
    }

    public void RemoveTagFromItem(string itemId, string tagName)
    {
        if (string.IsNullOrWhiteSpace(tagName)) return;
        var norm = tagName.Trim().ToLowerInvariant();

        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                DELETE FROM item_tags
                WHERE item_id = $item AND tag_id IN (SELECT id FROM tags WHERE normalized_key = $norm);
            ";
            cmd.Parameters.AddWithValue("$item", itemId);
            cmd.Parameters.AddWithValue("$norm", norm);
            cmd.ExecuteNonQuery();
        }
    }

    // ----------------------------------------------------
    // COLLEZIONI
    // ----------------------------------------------------

    public List<CollectionGroup> GetAllCollections()
    {
        Initialize();
        lock (_gate)
        {
            var list = new List<CollectionGroup>();
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT c.id, c.name, c.description, c.cover_asset_path, c.sort_order, c.created_at, COUNT(cm.item_id) as count
                FROM collections c
                LEFT JOIN collection_memberships cm ON cm.collection_id = c.id
                GROUP BY c.id, c.name, c.description, c.cover_asset_path, c.sort_order, c.created_at
                ORDER BY c.sort_order ASC, c.name ASC;
            ";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                list.Add(new CollectionGroup
                {
                    Id = reader.GetString(0),
                    Name = reader.GetString(1),
                    Description = reader.IsDBNull(2) ? "" : reader.GetString(2),
                    CoverAssetPath = reader.IsDBNull(3) ? null : reader.GetString(3),
                    SortOrder = reader.GetInt32(4),
                    CreatedAtUtc = reader.GetString(5),
                    ItemCount = reader.GetInt32(6)
                });
            }
            return list;
        }
    }

    public void UpsertCollection(CollectionGroup group)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO collections (id, name, description, cover_asset_path, sort_order, created_at)
                VALUES ($id, $name, $desc, $cover, $order, $at)
                ON CONFLICT(id) DO UPDATE SET
                    name = excluded.name,
                    description = excluded.description,
                    cover_asset_path = excluded.cover_asset_path,
                    sort_order = excluded.sort_order;
            ";
            cmd.Parameters.AddWithValue("$id", group.Id);
            cmd.Parameters.AddWithValue("$name", group.Name);
            cmd.Parameters.AddWithValue("$desc", group.Description);
            cmd.Parameters.AddWithValue("$cover", (object?)group.CoverAssetPath ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$order", group.SortOrder);
            cmd.Parameters.AddWithValue("$at", group.CreatedAtUtc);
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteCollection(string collectionId)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM collections WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", collectionId);
            cmd.ExecuteNonQuery();
        }
    }

    public void AddItemToCollection(string collectionId, string itemId)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT OR IGNORE INTO collection_memberships (collection_id, item_id) VALUES ($c, $i)";
            cmd.Parameters.AddWithValue("$c", collectionId);
            cmd.Parameters.AddWithValue("$i", itemId);
            cmd.ExecuteNonQuery();
        }
    }

    public void RemoveItemFromCollection(string collectionId, string itemId)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();

            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM collection_memberships WHERE collection_id = $c AND item_id = $i";
            cmd.Parameters.AddWithValue("$c", collectionId);
            cmd.Parameters.AddWithValue("$i", itemId);
            cmd.ExecuteNonQuery();
        }
    }

    // ----------------------------------------------------
    // BLOCCO NOTE
    // ----------------------------------------------------

    public List<NotebookNote> GetNotebookNotes()
    {
        Initialize();
        lock (_gate)
        {
            var list = new List<NotebookNote>();
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT id, title, content, linked_type, linked_id, linked_title, created_at, updated_at FROM notebook_notes ORDER BY updated_at DESC";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var ltypeStr = reader.GetString(3);
                Enum.TryParse<NoteLinkedType>(ltypeStr, true, out var ltype);
                list.Add(new NotebookNote
                {
                    Id = reader.GetString(0),
                    Title = reader.GetString(1),
                    Content = reader.GetString(2),
                    LinkedType = ltype,
                    LinkedId = reader.IsDBNull(4) ? null : reader.GetString(4),
                    LinkedTitle = reader.IsDBNull(5) ? null : reader.GetString(5),
                    CreatedAt = DateTime.TryParse(reader.GetString(6), out var ca) ? ca : DateTime.UtcNow,
                    UpdatedAt = DateTime.TryParse(reader.GetString(7), out var ua) ? ua : DateTime.UtcNow
                });
            }
            return list;
        }
    }

    public void UpsertNotebookNote(NotebookNote note)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO notebook_notes (id, title, content, linked_type, linked_id, linked_title, created_at, updated_at)
                VALUES ($id, $title, $content, $ltype, $lid, $ltitle, $ca, $ua)
                ON CONFLICT(id) DO UPDATE SET
                    title = excluded.title,
                    content = excluded.content,
                    linked_type = excluded.linked_type,
                    linked_id = excluded.linked_id,
                    linked_title = excluded.linked_title,
                    updated_at = excluded.updated_at;
            ";
            cmd.Parameters.AddWithValue("$id", note.Id);
            cmd.Parameters.AddWithValue("$title", note.Title ?? string.Empty);
            cmd.Parameters.AddWithValue("$content", note.Content ?? string.Empty);
            cmd.Parameters.AddWithValue("$ltype", note.LinkedType.ToString());
            cmd.Parameters.AddWithValue("$lid", (object?)note.LinkedId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ltitle", (object?)note.LinkedTitle ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$ca", note.CreatedAt.ToString("o"));
            cmd.Parameters.AddWithValue("$ua", note.UpdatedAt.ToString("o"));
            cmd.ExecuteNonQuery();
        }
    }

    public void DeleteNotebookNote(string id)
    {
        Initialize();
        lock (_gate)
        {
            using var conn = OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM notebook_notes WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }
}
