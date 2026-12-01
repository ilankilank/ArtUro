using AtelierIndexDesktop.Notebook.Models;
using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Notebook.Services;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Button = Avalonia.Controls.Button;

namespace AtelierIndexDesktop.Notebook.UI;

public partial class MobileNotebookControl : UserControl
{
    private readonly NotebookService _service = NotebookService.Instance;
    private NotebookNote? _editing;
    private bool _ready, _loading, _dirty, _confirmDelete;
    private sealed record LinkChoice(string Id, string Title) { public override string ToString() => Title; }
    private List<LinkChoice> _links = [];
    private LinkChoice? _selectedLink;

    public event Action<string>? OpenItemRequested;
    public event Action<string>? OpenEssayRequested;

    public MobileNotebookControl()
    {
        InitializeComponent();
        _ready = true;
        ListStatus.IsVisible = false;
        ListStatus.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) ListStatus.IsVisible = !string.IsNullOrWhiteSpace(ListStatus.Text); };
        SizeChanged += (_, _) => ArrangePanes();
        AttachedToVisualTree += (_, _) => { _service.NotesChanged += OnNotesChanged; Refresh(); };
        DetachedFromVisualTree += (_, _) => _service.NotesChanged -= OnNotesChanged;
    }

    private void OnNotesChanged() => Dispatcher.UIThread.Post(Refresh);
    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        Refresh();
    }
    private void OnFilterChanged(object? sender, SelectionChangedEventArgs e) { if (_ready) Refresh(); }

    public void Refresh()
    {
        if (!_ready) return;
        try
        {
            var notes = _service.GetAllNotes();
            var query = SearchBox.Text?.Trim() ?? "";
            var filtered = notes.Where(n => (FilterBox.SelectedIndex <= 0 || (int)n.LinkedType == (FilterBox.SelectedIndex == 3 ? 0 : FilterBox.SelectedIndex)) &&
                (query.Length == 0 || new[] { n.Title, n.Content, n.LinkedTitle, n.ItemArtist }.Any(t => t?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true)));
            filtered = SortBox.SelectedIndex switch
            {
                1 => filtered.OrderBy(n => n.ItemArtist, StringComparer.CurrentCultureIgnoreCase).ThenBy(n => n.Title),
                2 => filtered.OrderBy(n => n.Title, StringComparer.CurrentCultureIgnoreCase),
                _ => filtered.OrderByDescending(n => n.UpdatedAt)
            };
            var visible = filtered.ToList();
            CountText.Text = $"{visible.Count} di {notes.Count} note";
            EmptyText.IsVisible = visible.Count == 0;
            EmptyText.Text = notes.Count == 0 ? "Le tue idee, sempre a portata di mano. Tocca + Nuova per iniziare. Qui trovi anche gli appunti delle opere." : "Nessuna nota corrisponde. Prova a cambiare ricerca o filtro.";
            NotesPanel.Children.Clear();
            foreach (var note in visible)
            {
                var content = new StackPanel { Spacing = 6 };
                content.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(note.Title) ? "Senza titolo" : note.Title, FontFamily = AvaloniaThemeManager.EditorialSerif, FontSize = 18, TextWrapping = TextWrapping.Wrap });
                content.Children.Add(new TextBlock { Text = note.Content, FontSize = 14, TextWrapping = TextWrapping.Wrap, MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis });
                content.Children.Add(new TextBlock { Text = $"{(note.LinkedType == NoteLinkedType.Item ? "Opera" : note.LinkedType == NoteLinkedType.Essay ? "Saggio" : "Appunto libero")} · {note.UpdatedAt.ToLocalTime():dd/MM/yyyy}", FontSize = 12 });
                var button = new Button { Content = content, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch, Classes = { "mobile-row" }, Tag = note.Id };
                button.Click += (_, _) => { if (CanReplaceDraft()) Edit(note); };
                NotesPanel.Children.Add(button);
            }
        }
        catch (Exception ex) { ListStatus.Text = $"Impossibile caricare le note: {ex.Message}"; }
    }

    private void ArrangePanes()
    {
        var compact = Bounds.Height > 0 && Bounds.Height < 440;
        ToggleLinkButton.IsVisible = !compact && _editing?.IsFromItemDetail != true;
        if (!ToggleLinkButton.IsVisible) LinkDetailsScroll.IsVisible = false;
        ListPane.IsVisible = !EditorPane.IsVisible;
    }

    private void OnToggleLinkClicked(object? sender, RoutedEventArgs e) => LinkDetailsScroll.IsVisible = !LinkDetailsScroll.IsVisible;

    private bool CanReplaceDraft()
    {
        if (!_dirty) return true;
        EditorStatus.Text = "Hai modifiche da salvare. Salvale o scegli Scarta modifiche.";
        DiscardButton.IsVisible = true;
        return false;
    }

    internal Func<CollectionItem?>? GetAdjacentArtwork { get; set; }

    private void OnNewNote(object? sender, RoutedEventArgs e)
    {
        if (CanReplaceDraft()) Edit(NotebookNote.CreateDraft(GetAdjacentArtwork?.Invoke()));
    }

    internal event Action? ItemEditorClosed;
    private bool _fromArtwork;
    private CollectionItem? _pendingArtwork;

    internal void OpenItemNote(CollectionItem item)
    {
        var id = "item_detail_" + item.Id;
        if (_editing?.Id != id)
        {
            if (!CanReplaceDraft())
            {
                _pendingArtwork = item;
                EditorStatus.Text = $"Salva o scarta la bozza aperta per annotare «{item.DisplayTitle}».";
                return;
            }
            Edit(_service.GetAllNotes().FirstOrDefault(note => note.Id == id) ?? new NotebookNote
            {
                Id = id, Title = item.DisplayTitle, Content = item.Notes,
                IsFromItemDetail = true, LinkedType = NoteLinkedType.Item, LinkedId = item.Id,
                LinkedTitle = item.DisplayTitle, ItemTitle = item.Title, ItemArtist = item.Artist
            });
        }
        _pendingArtwork = null;
        _fromArtwork = true;
        ContentBox.Focus();
    }

    private void Edit(NotebookNote note)
    {
        _loading = true;
        _fromArtwork = false;
        _editing = note;
        _selectedLink = note.LinkedId is null ? null : new(note.LinkedId, note.LinkedTitle ?? note.ItemTitle ?? "Collegamento salvato");
        TitleBox.Text = note.Title; ContentBox.Text = note.Content;
        TitleBox.IsReadOnly = note.IsFromItemDetail;
        LinkTypeBox.IsEnabled = !note.IsFromItemDetail;
        LinkTypeBox.SelectedIndex = (int)note.LinkedType;
        LinkSearchBox.Text = "";
        PopulateLinks();
        SourceHint.Text = note.IsFromItemDetail ? "Questi appunti appartengono alla scheda dell’opera. Salvandoli, aggiorni anche la raccolta." : "";
        SourceHint.IsVisible = note.IsFromItemDetail;
        DeleteButton.IsVisible = _service.GetAllNotes().Any(n => n.Id == note.Id);
        DeleteButton.Content = "Elimina nota";
        EditorHeading.Text = note.IsFromItemDetail ? "Appunto sull’opera" : DeleteButton.IsVisible ? "Modifica nota" : "Nuova nota";
        UpdateLinkSummary();
        EditorStatus.Text = ""; DiscardButton.IsVisible = false;
        _dirty = _confirmDelete = false;
        _loading = false;
        EditorPane.IsVisible = true; ArrangePanes();
    }

    private void PopulateLinks()
    {
        var type = LinkTypeBox.SelectedIndex;
        LinkSearchBox.IsVisible = LinkBox.IsVisible = type > 0;
        LinkBox.IsEnabled = LinkSearchBox.IsEnabled = _editing?.IsFromItemDetail != true;
        _links = type switch
        {
            1 => _service.GetAvailableArtworks().Select(i => new LinkChoice(i.Id, $"{i.DisplayTitle} — {i.DisplayArtist}")).ToList(),
            2 => _service.GetAvailableEssays().Select(i => new LinkChoice(i.RelativePath, i.Title)).ToList(),
            _ => []
        };
        if (_selectedLink is not null && !_links.Any(l => l.Id == _selectedLink.Id)) _links.Insert(0, _selectedLink);
        FilterLinks();
    }

    private void FilterLinks()
    {
        var wasLoading = _loading; _loading = true;
        var query = LinkSearchBox.Text?.Trim() ?? "";
        var choices = _links.Where(l => l.Id == _selectedLink?.Id || l.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        LinkBox.ItemsSource = choices;
        LinkBox.SelectedItem = choices.FirstOrDefault(l => l.Id == _selectedLink?.Id);
        _loading = wasLoading;
    }

    private void OnLinkSearchChanged(object? sender, TextChangedEventArgs e) { if (_ready && !_loading) FilterLinks(); }
    private void OnLinkTypeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _loading) return;
        _selectedLink = null; PopulateLinks(); UpdateLinkSummary(); MarkDirty();
    }
    private void OnLinkChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _loading) return;
        _selectedLink = LinkBox.SelectedItem as LinkChoice; UpdateLinkSummary(); MarkDirty();
    }

    private void UpdateLinkSummary()
    {
        OpenLinkButton.IsVisible = _selectedLink is not null;
        var artwork = _editing?.IsFromItemDetail != true && LinkTypeBox.SelectedIndex == (int)NoteLinkedType.Item
            ? _selectedLink?.Title
            : null;
        LinkedArtworkHint.IsVisible = artwork is not null;
        LinkedArtworkHint.Text = artwork is null ? null : $"Opera collegata · {artwork}";
    }

    private void OnDraftChanged(object? sender, TextChangedEventArgs e) { if (_ready && !_loading) MarkDirty(); }
    private void MarkDirty()
    {
        if (_editing is null) return;
        // TextChanged is queued by Avalonia, so compare values rather than treating
        // delayed events from loading an existing note as user edits.
        _dirty = (TitleBox.Text ?? "") != _editing.Title || (ContentBox.Text ?? "") != _editing.Content
            || LinkTypeBox.SelectedIndex != (int)_editing.LinkedType || _selectedLink?.Id != _editing.LinkedId;
        _confirmDelete = false; DeleteButton.Content = "Elimina nota";
        EditorStatus.Text = _dirty ? "Modifiche da salvare" : "";
    }
    private void OnCloseEditor(object? sender, RoutedEventArgs e) { if (CanReplaceDraft()) CloseEditor(); }
    internal bool HandleBack()
    {
        if (!EditorPane.IsVisible) return false;
        if (LinkDetailsScroll.IsVisible) { LinkDetailsScroll.IsVisible = false; return true; }
        if (CanReplaceDraft()) CloseEditor();
        return true;
    }
    private void OnDiscard(object? sender, RoutedEventArgs e) => CloseEditor();
    private void CloseEditor()
    {
        _dirty = false;
        _editing = null;
        EditorPane.IsVisible = false;
        ArrangePanes();
        if (_pendingArtwork is { } pending)
        {
            _pendingArtwork = null;
            OpenItemNote(pending);
        }
        else if (_fromArtwork) { _fromArtwork = false; ItemEditorClosed?.Invoke(); }
    }

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        if (_editing is null) return;
        if (string.IsNullOrWhiteSpace(TitleBox.Text) && string.IsNullOrWhiteSpace(ContentBox.Text)) { EditorStatus.Text = "Scrivi un titolo o un appunto prima di salvare."; return; }
        if (LinkTypeBox.SelectedIndex > 0 && _selectedLink is null) { EditorStatus.Text = "Seleziona un’opera o un saggio, oppure scegli Appunto libero."; return; }
        try
        {
            // Keep the persisted model unchanged until validation has succeeded.
            var note = new NotebookNote
            {
                Id = _editing.Id, CreatedAt = _editing.CreatedAt, IsFromItemDetail = _editing.IsFromItemDetail,
                Title = TitleBox.Text?.Trim() ?? "", Content = ContentBox.Text ?? "",
                LinkedType = (NoteLinkedType)LinkTypeBox.SelectedIndex,
                LinkedId = _selectedLink?.Id, LinkedTitle = _selectedLink?.Title
            };
            _service.SaveNote(note);
            ListStatus.Text = "Nota salvata."; CloseEditor(); Refresh();
        }
        catch (Exception ex) { EditorStatus.Text = $"Salvataggio non riuscito: {ex.Message}"; }
    }

    private void OnDelete(object? sender, RoutedEventArgs e)
    {
        if (_editing is null) return;
        if (!_confirmDelete) { _confirmDelete = true; DeleteButton.Content = "Conferma eliminazione"; EditorStatus.Text = "Tocca di nuovo per eliminare questa nota."; return; }
        try { _service.DeleteNote(_editing); CloseEditor(); ListStatus.Text = "Nota eliminata."; Refresh(); }
        catch (Exception ex) { EditorStatus.Text = ex.Message; }
    }

    private void OnOpenLink(object? sender, RoutedEventArgs e)
    {
        if (_selectedLink is null || !CanReplaceDraft()) return;
        if (LinkTypeBox.SelectedIndex == 1) OpenItemRequested?.Invoke(_selectedLink.Id);
        if (LinkTypeBox.SelectedIndex == 2) OpenEssayRequested?.Invoke(_selectedLink.Id);
    }
}
