using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Persistence;
using AtelierIndexDesktop.Notebook.Models;
using AtelierIndexDesktop.Notebook.Services;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtelierIndexDesktop.Collection.UI;

public partial class CollectionImageNoteWindow : Window
{
    private readonly CollectionItem _item = null!;
    private readonly string _original = "";
    private bool _discard;
    public event Action<string, string>? NoteSaved;

    public CollectionImageNoteWindow() => InitializeComponent();

    public CollectionImageNoteWindow(CollectionItem item, string? draft = null) : this()
    {
        _item = CollectionDatabase.Instance.GetItem(item.Id) ?? item;
        _original = _item.Notes ?? "";
        ArtworkTitle.Text = _item.DisplayTitle;
        ArtworkArtist.Text = _item.DisplayArtist;
        ToolTip.SetTip(ArtworkTitle, _item.DisplayTitle);
        NoteTextBox.Text = draft ?? _original;
        CollectionThumbnails.Load(_item.PreferredAssetPath, ArtworkThumbnail);
        Opened += (_, _) => NoteTextBox.Focus();
        AddHandler(KeyDownEvent, OnNoteKeyDown, RoutingStrategies.Tunnel);
        Closing += (_, e) =>
        {
            if (_discard || (NoteTextBox.Text ?? "") == _original) return;
            e.Cancel = true;
            NoteStatus.Text = "Ci sono modifiche da salvare. Salva la nota oppure scegli Scarta per chiudere.";
            DiscardNoteButton.IsVisible = true;
            NoteTextBox.Focus();
        };
    }

    private void OnSaveClicked(object? sender, RoutedEventArgs e)
    {
        try
        {
            // Share the catalogue's note with Notebook instead of creating a second copy.
            if (CollectionDatabase.Instance.GetItem(_item.Id) is null)
                throw new InvalidOperationException("L’opera non è più presente nella Raccolta. La nota rimane aperta per poterla copiare.");
            var content = NoteTextBox.Text ?? "";
            NotebookService.Instance.SaveNote(new NotebookNote
            {
                Id = "item_detail_" + _item.Id, Title = _item.Title, Content = content,
                LinkedType = NoteLinkedType.Item, LinkedId = _item.Id, IsFromItemDetail = true
            });
            NoteSaved?.Invoke(_item.Id, content);
            _discard = true;
            Close();
        }
        catch (Exception ex) { NoteStatus.Text = "Salvataggio non riuscito. " + ex.Message; }
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e) => Close();
    private void OnDiscardClicked(object? sender, RoutedEventArgs e) { _discard = true; Close(); }

    private void OnNoteKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        else if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
        { OnSaveClicked(this, new RoutedEventArgs()); e.Handled = true; }
    }
}
