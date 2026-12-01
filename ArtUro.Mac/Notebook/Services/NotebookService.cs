using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Persistence;
using AtelierIndexDesktop.Notebook.Models;

namespace AtelierIndexDesktop.Notebook.Services;

public sealed class NotebookService
{
    private static readonly Lazy<NotebookService> _instance = new(() => new NotebookService());
    public static NotebookService Instance => _instance.Value;

    public event Action? NotesChanged;

    private NotebookService()
    {
        CollectionDatabase.Instance.ItemDetailsChanged += () => NotesChanged?.Invoke();
    }

    public sealed record EssayItem(string Title, string RelativePath, string Category);

    public List<NotebookNote> GetAllNotes()
    {
        var result = new List<NotebookNote>();
        var db = CollectionDatabase.Instance;

        // 1. Note salvate esplicitamente nella tabella notebook_notes
        var explicitNotes = db.GetNotebookNotes();
        result.AddRange(explicitNotes);

        // 2. Note scritte nelle schede delle immagini (collection_items.notes)
        var allItems = db.QueryItems(isTrash: false);

        foreach (var item in allItems)
        {
            if (string.IsNullOrWhiteSpace(item.Notes)) continue;

            // Se non c'è già una nota esplicita con lo stesso identico ID o derivata
            var noteId = "item_detail_" + item.Id;
            if (explicitNotes.Any(n => n.Id == noteId)) continue;

            var title = string.IsNullOrWhiteSpace(item.Title) ? "Nota su opera" : item.Title;
            var assetPath = item.PreferredAsset?.FilePath ?? item.Assets.FirstOrDefault()?.FilePath;

            result.Add(new NotebookNote
            {
                Id = noteId,
                Title = title,
                Content = item.Notes,
                LinkedType = NoteLinkedType.Item,
                LinkedId = item.Id,
                LinkedTitle = string.IsNullOrWhiteSpace(item.Artist) ? item.Title : $"{item.Title} — {item.Artist}",
                ThumbnailPath = assetPath,
                ItemArtist = item.Artist,
                ItemTitle = item.Title,
                IsFromItemDetail = true,
                CreatedAt = DateTime.TryParse(item.AcquiredAtUtc, out var ca) ? ca : DateTime.UtcNow,
                UpdatedAt = DateTime.TryParse(item.AcquiredAtUtc, out var ua) ? ua : DateTime.UtcNow
            });
        }

        // Per le note esplicite che sono collegate a un'opera, arricchiamo thumbnail e artista se mancanti
        var itemsById = allItems.ToDictionary(i => i.Id, StringComparer.Ordinal);
        foreach (var note in result)
        {
            if (note.LinkedType == NoteLinkedType.Item && !string.IsNullOrEmpty(note.LinkedId) && itemsById.TryGetValue(note.LinkedId, out var item))
            {
                if (string.IsNullOrEmpty(note.ThumbnailPath))
                    note.ThumbnailPath = item.PreferredAsset?.FilePath ?? item.Assets.FirstOrDefault()?.FilePath;
                if (string.IsNullOrEmpty(note.ItemArtist))
                    note.ItemArtist = item.Artist;
                if (string.IsNullOrEmpty(note.ItemTitle))
                    note.ItemTitle = item.Title;
                if (string.IsNullOrEmpty(note.LinkedTitle))
                    note.LinkedTitle = string.IsNullOrWhiteSpace(item.Artist) ? item.Title : $"{item.Title} — {item.Artist}";
            }
            else if (note.LinkedType == NoteLinkedType.Essay && !string.IsNullOrEmpty(note.LinkedTitle))
            {
                if (string.IsNullOrEmpty(note.ItemTitle))
                    note.ItemTitle = note.LinkedTitle;
            }
        }

        return result.OrderByDescending(n => n.UpdatedAt).ToList();
    }

    public void NotifyNotesChanged()
    {
        NotesChanged?.Invoke();
    }

    public void SaveNote(NotebookNote note)
    {
        var db = CollectionDatabase.Instance;
        note.UpdatedAt = DateTime.UtcNow;

        if (note.IsFromItemDetail || note.Id.StartsWith("item_detail_"))
        {
            // Aggiorna direttamente la scheda dell'opera
            if (!string.IsNullOrEmpty(note.LinkedId))
            {
                var item = db.GetItem(note.LinkedId);
                if (item != null)
                {
                    db.UpdateDetails(item.Id, item.Title, item.Artist, note.Content ?? string.Empty);
                }
            }
        }
        else
        {
            db.UpsertNotebookNote(note);
        }

        NotesChanged?.Invoke();
    }

    public void DeleteNote(NotebookNote note)
    {
        var db = CollectionDatabase.Instance;

        if (note.IsFromItemDetail || note.Id.StartsWith("item_detail_"))
        {
            // Svuota la nota della scheda opera
            if (!string.IsNullOrEmpty(note.LinkedId))
            {
                var item = db.GetItem(note.LinkedId);
                if (item != null)
                {
                    db.UpdateDetails(item.Id, item.Title, item.Artist, string.Empty);
                }
            }
        }
        else
        {
            db.DeleteNotebookNote(note.Id);
        }

        NotesChanged?.Invoke();
    }

    public List<CollectionItem> GetAvailableArtworks()
    {
        return CollectionDatabase.Instance.QueryItems(isTrash: false)
            .OrderBy(i => i.Artist)
            .ThenBy(i => i.Title)
            .ToList();
    }

    public List<EssayItem> GetAvailableEssays()
    {
        var list = new List<EssayItem>();
        var prefs = UiPreferencesStore.Load();
        var libraryPath = UiPreferencesStore.ResolveLibraryPath(prefs);

        if (!string.IsNullOrWhiteSpace(libraryPath) && Directory.Exists(libraryPath))
        {
            foreach (var file in Directory.EnumerateFiles(libraryPath, "*.md", SearchOption.AllDirectories))
            {
                var fileName = Path.GetFileNameWithoutExtension(file);
                if (fileName.StartsWith('.')) continue;

                var rel = Path.GetRelativePath(libraryPath, file).Replace('\\', '/');
                var category = Path.GetDirectoryName(rel)?.Replace('\\', '/') ?? "Biblioteca";
                if (category.Contains('/'))
                {
                    var parts = category.Split('/');
                    category = parts.Length > 1 ? parts[1].Replace('_', ' ') : parts[0].Replace('_', ' ');
                }
                else
                {
                    category = category.Replace('_', ' ');
                }

                string title = string.Empty;
                try
                {
                    var firstLine = File.ReadLines(file).FirstOrDefault(l => l.StartsWith('#'));
                    if (!string.IsNullOrWhiteSpace(firstLine))
                    {
                        title = firstLine.TrimStart('#', ' ').Trim();
                    }
                }
                catch { }

                if (string.IsNullOrWhiteSpace(title))
                {
                    title = fileName.Replace('_', ' ');
                    title = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(title);
                }

                list.Add(new EssayItem(title, rel, category));
            }
        }

        return list.OrderBy(e => e.Category).ThenBy(e => e.Title).ToList();
    }
}
