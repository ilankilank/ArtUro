using AtelierIndexDesktop.Collection.Models;

namespace AtelierIndexDesktop.Notebook.Models;

public enum NoteLinkedType
{
    None = 0,
    Item = 1,
    Essay = 2
}

public sealed class NotebookNote
{
    internal static NotebookNote CreateDraft(CollectionItem? artwork) => artwork is null ? new() : new()
    {
        LinkedType = NoteLinkedType.Item,
        LinkedId = artwork.Id,
        LinkedTitle = artwork.DisplayTitle,
        ItemTitle = artwork.DisplayTitle,
        ItemArtist = artwork.Artist,
        ThumbnailPath = artwork.PreferredAssetPath
    };

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public NoteLinkedType LinkedType { get; set; } = NoteLinkedType.None;
    public string? LinkedId { get; set; }
    public string? LinkedTitle { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// Indica se la nota proviene direttamente dal campo Notes della scheda di un'opera della Raccolta.
    /// </summary>
    public bool IsFromItemDetail { get; set; }

    /// <summary>
    /// Miniatura o percorso file associato (se collegata a un'opera).
    /// </summary>
    public string? ThumbnailPath { get; set; }

    /// <summary>
    /// Autore dell'opera (se collegata a un'opera).
    /// </summary>
    public string? ItemArtist { get; set; }

    /// <summary>
    /// Titolo specifico dell'opera o del saggio (se collegata).
    /// </summary>
    public string? ItemTitle { get; set; }
}
