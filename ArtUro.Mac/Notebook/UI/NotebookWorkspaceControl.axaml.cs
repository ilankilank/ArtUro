using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.UI;
using AtelierIndexDesktop.Notebook.Models;
using AtelierIndexDesktop.Notebook.Services;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace AtelierIndexDesktop.Notebook.UI;

public partial class NotebookWorkspaceControl : UserControl
{
    private readonly NotebookService _service = NotebookService.Instance;
    private readonly Dictionary<string, NotebookNote> _drafts = [];
    private readonly Dictionary<string, NotebookNote> _originals = [];
    private readonly HashSet<string> _newNotes = [];
    private NotebookNote? _editingNote;
    private List<NotebookNote> _currentNotes = [];
    private bool _ready, _loadingEditor, _showEditor, _confirmDelete;
    private string? _previousNoteId;
    private sealed record LinkChoice(string Id, string Title, string? Artist = null, string? Thumbnail = null)
    {
        public override string ToString() => string.IsNullOrWhiteSpace(Artist) ? Title : $"{Title} — {Artist}";
    }
    public event Action<string>? OpenItemRequested;
    public event Action<string>? OpenEssayRequested;
    public event Action<NotebookNote>? NoteSaved;
    internal Func<CollectionItem?>? GetAdjacentArtwork { get; set; }
    public IReadOnlyList<NotebookNote> CurrentNotes => _currentNotes;

    public NotebookWorkspaceControl()
    {
        InitializeComponent();
        foreach (var box in new[] { SearchTextBox, EditTitleBox, EditContentBox })
            box.Resources["TextControlBorderBrushFocused"] = AvaloniaThemeManager.Brush("VermilionBrush");
        NotesContainer.Bind(WidthProperty, new Binding("Bounds.Width")
        {
            Source = NotesScrollViewer, Converter = new FuncValueConverter<double, double>(width => Math.Max(0, width - 4))
        });
        _ready = true;
        EditContentBox.Resources["TextControlBorderThemeThicknessFocused"] = new Thickness(0, 0, 0, 1);
        SizeChanged += (_, _) => { EnsureWideEditor(); ArrangePanes(); };
        AttachedToVisualTree += (_, _) => { _service.NotesChanged += OnNotesChanged; Refresh(); };
        DetachedFromVisualTree += (_, _) => { CaptureDraft(); _service.NotesChanged -= OnNotesChanged; };
    }

    private void OnNotesChanged() => Dispatcher.UIThread.Post(Refresh);
    public void Refresh()
    {
        if (!_ready) return;
        CaptureDraft();
        LoadNotes();
        // Refresh a clean editor after changes elsewhere, while retaining every local draft.
        if (_editingNote is not null && !_drafts.ContainsKey(_editingNote.Id))
        {
            var fresh = _service.GetAllNotes().FirstOrDefault(note => note.Id == _editingNote.Id);
            if (fresh is not null) LoadEditor(fresh);
            else { _editingNote = null; _showEditor = false; }
        }
        EnsureWideEditor(); ArrangePanes();
    }

    private void LoadNotes()
    {
        var saved = _service.GetAllNotes();
        var all = saved.Select(note => _drafts.GetValueOrDefault(note.Id, note)).Concat(_drafts.Values.Where(note => _newNotes.Contains(note.Id))).DistinctBy(note => note.Id).ToList();
        var query = SearchTextBox.Text?.Trim() ?? "";
        var filtered = all.Where(note => (FilterNotesComboBox.SelectedIndex <= 0 || note.LinkedType == (FilterNotesComboBox.SelectedIndex == 1 ? NoteLinkedType.Item : FilterNotesComboBox.SelectedIndex == 2 ? NoteLinkedType.Essay : NoteLinkedType.None)) &&
            (query.Length == 0 || new[] { note.Title, note.Content, note.LinkedTitle, note.ItemArtist }.Any(text => text?.Contains(query, StringComparison.CurrentCultureIgnoreCase) == true)));
        filtered = SortNotesComboBox.SelectedIndex switch
        {
            1 => filtered.OrderBy(note => string.IsNullOrWhiteSpace(note.ItemArtist) ? 1 : 0).ThenBy(note => note.ItemArtist, StringComparer.CurrentCultureIgnoreCase).ThenBy(note => note.Title),
            2 => filtered.OrderBy(note => string.IsNullOrWhiteSpace(note.ItemTitle) ? 1 : 0).ThenBy(note => note.ItemTitle, StringComparer.CurrentCultureIgnoreCase).ThenBy(note => note.Title),
            _ => filtered.OrderByDescending(note => note.UpdatedAt)
        };
        _currentNotes = filtered.ToList();
        NotesCountLabel.Text = $"{_currentNotes.Count} di {all.Count} note";
        NotesContainer.Children.Clear();
        foreach (var note in _currentNotes) NotesContainer.Children.Add(CreateNoteRow(note));
        EmptyStateBorder.IsVisible = _currentNotes.Count == 0;
        EmptyNotesText.Text = all.Count == 0 ? "Le tue osservazioni, le idee e gli appunti sulle opere. Scegli Nuova nota per iniziare." : "Nessuna nota corrispondente. Prova a cambiare ricerca o filtro.";
    }

    private Border CreateNoteRow(NotebookNote note)
    {
        var kind = note.LinkedType == NoteLinkedType.Item ? "Opera" : note.LinkedType == NoteLinkedType.Essay ? "Saggio" : "Nota libera";
        if (!string.IsNullOrWhiteSpace(note.ItemArtist)) kind += " · " + note.ItemArtist;
        if (_drafts.ContainsKey(note.Id)) kind += " · bozza";
        var text = new StackPanel { Spacing = 6 };
        text.Children.Add(new TextBlock { Text = kind, FontSize = 11, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"), TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(note.Title) ? "Nuova nota" : note.Title, FontFamily = "Georgia", FontSize = 16, TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = note.Content, FontSize = 12, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush"), TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = note.UpdatedAt.ToLocalTime().ToString("dd/MM/yyyy HH:mm"), FontSize = 11, Foreground = AvaloniaThemeManager.Brush("TextMutedBrush") });
        var button = new Button { Content = text, Tag = note.Id, Classes = { "editorial-note-row" } };
        button.Classes.Set("selected", note.Id == _editingNote?.Id);
        AutomationProperties.SetName(button, string.IsNullOrWhiteSpace(note.Title) ? "Nuova nota" : note.Title);
        ToolTip.SetTip(button, note.Title);
        button.Click += (_, _) => StartEditNote(note);
        return new Border { Child = button, Tag = note };
    }

    private void EnsureWideEditor()
    {
        if (_ready && Bounds.Width >= 560 && _editingNote is null && _currentNotes.Count > 0) LoadEditor(_currentNotes[0]);
    }

    private void ArrangePanes()
    {
        if (!_ready) return;
        var wide = Bounds.Width >= 560;
        NotebookColumns.ColumnDefinitions[0].Width = new GridLength(wide ? 220 : 0);
        Grid.SetColumn(NotesListPane, wide ? 0 : 1);
        NotesListPane.IsVisible = wide || !_showEditor;
        NotebookEditorHost.IsVisible = wide || _showEditor;
        EditorBorder.IsVisible = _editingNote is not null;
        ChooseNoteHint.IsVisible = _editingNote is null;
        BackToNotesButton.IsVisible = !wide;
    }

    private void StartEditNote(NotebookNote note)
    {
        CaptureDraft();
        LoadEditor(_drafts.GetValueOrDefault(note.Id, note));
        _showEditor = true; ArrangePanes(); LoadNotes();
        EditContentBox.Focus();
    }

    private void LoadEditor(NotebookNote note)
    {
        _loadingEditor = true;
        _editingNote = Clone(note);
        if (!_drafts.ContainsKey(note.Id) || !_originals.ContainsKey(note.Id)) _originals[note.Id] = Clone(note);
        EditTitleBox.Text = note.Title; EditContentBox.Text = note.Content;
        EditTitleBox.IsReadOnly = note.IsFromItemDetail;
        EditLinkTypeCombo.IsEnabled = !note.IsFromItemDetail;
        NoteLinkExpander.IsEnabled = !note.IsFromItemDetail;
        NoteLinkExpander.IsVisible = !note.IsFromItemDetail;
        NoteLinkExpander.IsExpanded = false;
        EditLinkTypeCombo.SelectedIndex = note.LinkedType == NoteLinkedType.Item ? 1 : note.LinkedType == NoteLinkedType.Essay ? 2 : 0;
        PopulateLinkingSelectors(note);
        ItemSelectorPanel.IsVisible = EditLinkTypeCombo.SelectedIndex == 1;
        EssaySelectorPanel.IsVisible = EditLinkTypeCombo.SelectedIndex == 2;
        _confirmDelete = false; DeleteNoteButton.Content = "Elimina nota";
        _loadingEditor = false;
        UpdateEditorLink(); UpdateEditorState(); ArrangePanes();
    }

    private void PopulateLinkingSelectors(NotebookNote note)
    {
        var artworks = _service.GetAvailableArtworks().Select(item => new LinkChoice(item.Id, item.Title, item.Artist, item.PreferredAssetPath)).ToList();
        var essays = _service.GetAvailableEssays().Select(essay => new LinkChoice(essay.RelativePath, essay.Title)).ToList();
        if (!string.IsNullOrEmpty(note.LinkedId))
        {
            var choices = note.LinkedType == NoteLinkedType.Item ? artworks : essays;
            if (note.LinkedType != NoteLinkedType.None && choices.All(choice => choice.Id != note.LinkedId)) choices.Add(new LinkChoice(note.LinkedId, note.LinkedTitle ?? note.ItemTitle ?? note.Title, note.ItemArtist, note.ThumbnailPath));
        }
        ItemSelectorCombo.ItemsSource = artworks; EssaySelectorCombo.ItemsSource = essays;
        ItemSelectorCombo.SelectedItem = artworks.FirstOrDefault(choice => note.LinkedType == NoteLinkedType.Item && choice.Id == note.LinkedId);
        EssaySelectorCombo.SelectedItem = essays.FirstOrDefault(choice => note.LinkedType == NoteLinkedType.Essay && choice.Id == note.LinkedId);
    }

    private void CaptureDraft()
    {
        if (!_ready || _loadingEditor || _editingNote is null) return;
        var note = Clone(_editingNote);
        note.Title = EditTitleBox.Text ?? ""; note.Content = EditContentBox.Text ?? "";
        if (!note.IsFromItemDetail)
        {
            var type = EditLinkTypeCombo.SelectedIndex == 1 ? NoteLinkedType.Item : EditLinkTypeCombo.SelectedIndex == 2 ? NoteLinkedType.Essay : NoteLinkedType.None;
            var choice = type == NoteLinkedType.Item ? ItemSelectorCombo.SelectedItem as LinkChoice : type == NoteLinkedType.Essay ? EssaySelectorCombo.SelectedItem as LinkChoice : null;
            if (type != note.LinkedType || choice?.Id != note.LinkedId)
            {
                note.LinkedType = type; note.LinkedId = choice?.Id; note.LinkedTitle = choice?.Title;
                note.ItemTitle = choice?.Title; note.ItemArtist = choice?.Artist; note.ThumbnailPath = choice?.Thumbnail;
            }
        }
        _editingNote = note;
        if (_newNotes.Contains(note.Id) || !SameContent(note, _originals.GetValueOrDefault(note.Id))) _drafts[note.Id] = Clone(note);
        else _drafts.Remove(note.Id);
    }

    private void OnEditorTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_ready || _loadingEditor) return;
        _confirmDelete = false; DeleteNoteButton.Content = "Elimina nota";
        CaptureDraft(); UpdateEditorState();
    }
    private void OnEditLinkTypeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _loadingEditor) return;
        ItemSelectorPanel.IsVisible = EditLinkTypeCombo.SelectedIndex == 1;
        EssaySelectorPanel.IsVisible = EditLinkTypeCombo.SelectedIndex == 2;
        CaptureDraft(); UpdateEditorLink(); UpdateEditorState();
    }
    private void OnLinkSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _loadingEditor) return;
        CaptureDraft(); UpdateEditorLink(); UpdateEditorState();
    }
    private void UpdateEditorState()
    {
        var dirty = _editingNote is not null && _drafts.ContainsKey(_editingNote.Id);
        SaveNoteButton.IsEnabled = dirty;
        CancelNoteButton.IsEnabled = dirty;
        EditorStatusText.Text = dirty ? "Modifiche da salvare" : "Tutte le modifiche salvate";
        if (_editingNote?.IsFromItemDetail == true && !dirty) EditorStatusText.Text = "Appunti della scheda dell’opera";
    }
    private void UpdateEditorLink()
    {
        if (_editingNote is null) return;
        var note = _editingNote;
        EditorTitleLabel.Text = note.LinkedType == NoteLinkedType.Item ? "Da un’opera" : note.LinkedType == NoteLinkedType.Essay ? "Da un saggio" : "Nota libera";
        OpenNoteLinkButton.IsVisible = !string.IsNullOrWhiteSpace(note.LinkedId) && note.LinkedType != NoteLinkedType.None;
        NoteLinkKindText.Text = note.LinkedType == NoteLinkedType.Item ? "Opera nella Raccolta" : "Saggio nella Biblioteca";
        NoteLinkTitleText.Text = note.ItemTitle ?? note.LinkedTitle;
        ToolTip.SetTip(OpenNoteLinkButton, note.LinkedTitle);
        NoteLinkAuthorText.Text = note.ItemArtist;
        NoteLinkAuthorText.IsVisible = !string.IsNullOrWhiteSpace(note.ItemArtist);
        NoteLinkThumbnailBorder.IsVisible = note.LinkedType == NoteLinkedType.Item;
        NoteLinkThumbnail.Source = null;
        if (note.LinkedType == NoteLinkedType.Item && !string.IsNullOrWhiteSpace(note.ThumbnailPath)) CollectionThumbnails.Load(note.ThumbnailPath, NoteLinkThumbnail, 100);
    }

    private void OnNewNoteClicked(object? sender, RoutedEventArgs e)
    {
        CaptureDraft(); _previousNoteId = _editingNote?.Id;
        var note = NotebookNote.CreateDraft(GetAdjacentArtwork?.Invoke());
        _newNotes.Add(note.Id); _drafts[note.Id] = Clone(note);
        LoadEditor(note); _showEditor = true; ArrangePanes(); LoadNotes(); EditTitleBox.Focus();
    }
    private void OnBackToNotesClicked(object? sender, RoutedEventArgs e)
    {
        CaptureDraft(); _showEditor = false; LoadNotes(); ArrangePanes();
        NotesContainer.Children.OfType<Border>().Select(border => border.Child).OfType<Button>().FirstOrDefault()?.Focus();
    }
    private void OnCancelEditClicked(object? sender, RoutedEventArgs e)
    {
        if (_editingNote is null) return;
        var id = _editingNote.Id; var wasNew = _newNotes.Remove(id); _drafts.Remove(id); _originals.Remove(id);
        var saved = _service.GetAllNotes();
        var replacement = saved.FirstOrDefault(note => note.Id == (wasNew ? _previousNoteId : id));
        _editingNote = null;
        if (replacement is not null) LoadEditor(_drafts.GetValueOrDefault(replacement.Id, replacement));
        else _showEditor = false;
        LoadNotes(); EnsureWideEditor(); ArrangePanes();
    }
    private void OnSaveNoteClicked(object? sender, RoutedEventArgs e)
    {
        CaptureDraft(); if (_editingNote is null) return;
        var note = Clone(_editingNote);
        if (string.IsNullOrWhiteSpace(note.Title) && string.IsNullOrWhiteSpace(note.Content)) { EditorStatusText.Text = "Scrivi un titolo o un appunto prima di salvare."; return; }
        if (note.LinkedType != NoteLinkedType.None && string.IsNullOrWhiteSpace(note.LinkedId)) { EditorStatusText.Text = "Seleziona un’opera o un saggio, oppure scegli Nota libera."; return; }
        if (string.IsNullOrWhiteSpace(note.Title)) note.Title = note.Content.Length > 40 ? note.Content[..40] + "…" : note.Content;
        try
        {
            _service.SaveNote(note); _drafts.Remove(note.Id); _newNotes.Remove(note.Id); _originals[note.Id] = Clone(note);
            LoadEditor(note); LoadNotes(); NoteSaved?.Invoke(Clone(note));
        }
        catch (Exception ex) { EditorStatusText.Text = "Salvataggio non riuscito: " + ex.Message; }
    }
    private void OnDeleteNoteClicked(object? sender, RoutedEventArgs e)
    {
        if (_editingNote is null) return;
        if (!_confirmDelete) { _confirmDelete = true; DeleteNoteButton.Content = "Conferma eliminazione"; EditorStatusText.Text = "Premi di nuovo Elimina per confermare."; return; }
        try
        {
            var note = _editingNote;
            if (!_newNotes.Contains(note.Id)) _service.DeleteNote(note);
            _drafts.Remove(note.Id); _newNotes.Remove(note.Id); _originals.Remove(note.Id); _editingNote = null; _showEditor = false;
            NoteActionsButton.Flyout?.Hide(); LoadNotes(); EnsureWideEditor(); ArrangePanes();
        }
        catch (Exception ex) { EditorStatusText.Text = "Eliminazione non riuscita: " + ex.Message; }
    }
    private void OnOpenNoteLinkClicked(object? sender, RoutedEventArgs e)
    {
        CaptureDraft(); if (_editingNote?.LinkedId is not { } id) return;
        if (_editingNote.LinkedType == NoteLinkedType.Item) OpenItemRequested?.Invoke(id);
        else if (_editingNote.LinkedType == NoteLinkedType.Essay) OpenEssayRequested?.Invoke(id);
    }
    public void OpenItemNote(CollectionItem item, string? content = null)
    {
        var note = _service.GetAllNotes().FirstOrDefault(value => value.Id == "item_detail_" + item.Id) ?? new NotebookNote
        {
            Id = "item_detail_" + item.Id, Title = item.Title, Content = item.Notes, IsFromItemDetail = true,
            LinkedType = NoteLinkedType.Item, LinkedId = item.Id, LinkedTitle = item.Title, ItemTitle = item.Title,
            ItemArtist = item.Artist, ThumbnailPath = item.PreferredAssetPath
        };
        StartEditNote(note);
        if (content is not null) EditContentBox.Text = content;
    }
    private void OnSearchTextChanged(object? sender, TextChangedEventArgs e) { if (_ready) { CaptureDraft(); LoadNotes(); } }
    private void OnFilterChanged(object? sender, SelectionChangedEventArgs e) { if (_ready) { CaptureDraft(); LoadNotes(); } }
    private void OnSortChanged(object? sender, SelectionChangedEventArgs e) { if (_ready) { CaptureDraft(); LoadNotes(); } }
    private void OnToggleSortClicked(object? sender, RoutedEventArgs e) => SortNotesPanel.IsVisible = !SortNotesPanel.IsVisible;

    private static bool SameContent(NotebookNote a, NotebookNote? b) => b is not null && a.Title == b.Title && a.Content == b.Content && a.LinkedType == b.LinkedType && a.LinkedId == b.LinkedId;
    private static NotebookNote Clone(NotebookNote note) => new()
    {
        Id = note.Id, Title = note.Title, Content = note.Content, LinkedType = note.LinkedType, LinkedId = note.LinkedId,
        LinkedTitle = note.LinkedTitle, CreatedAt = note.CreatedAt, UpdatedAt = note.UpdatedAt, IsFromItemDetail = note.IsFromItemDetail,
        ThumbnailPath = note.ThumbnailPath, ItemArtist = note.ItemArtist, ItemTitle = note.ItemTitle
    };
}
