using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Services;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace AtelierIndexDesktop.Collection.UI;

internal sealed record TagFolderLocation(string ArchiveId, string FolderName, string Destination);

public partial class TagFolderDialog : Window
{
    private readonly CollectionManager _manager;
    private readonly int _availableImages;
    private TagFolderLocation? _location;

    public TagFolderDialog() : this(CollectionManager.Instance, [], [], 0) { }

    public TagFolderDialog(CollectionManager manager, List<ArchiveRoot> archives, IReadOnlyCollection<string> tagNames, int availableImages, string? preferredArchiveId = null)
    {
        _manager = manager;
        _availableImages = availableImages;
        InitializeComponent();
        SelectedImagesText.Text = availableImages == 1 ? "1 immagine disponibile" : $"{availableImages} immagini disponibili";
        TagSummaryText.Text = string.Join(" · ", tagNames.Select(name => "#" + name));
        FolderNameBox.Text = tagNames.Count == 1 ? CollectionWorkspaceControl.SafeTagFolderName(tagNames.First()) : "Opere selezionate";
        var choices = archives.Select(archive => new ArchiveChoice(archive)).ToArray();
        ArchiveCombo.ItemsSource = choices;
        ArchiveCombo.SelectedItem = choices.FirstOrDefault(choice => choice.Archive.Id == preferredArchiveId)
            ?? choices.FirstOrDefault(choice => choice.Archive.IsDefaultDownload) ?? choices.FirstOrDefault();
        ArchiveCombo.IsEnabled = choices.Length > 1;
        UpdateLocation();
        Opened += (_, _) => { FolderNameBox.Focus(); FolderNameBox.SelectAll(); };
    }

    private void OnArchiveChanged(object? sender, SelectionChangedEventArgs e) => UpdateLocation();
    private void OnFolderNameChanged(object? sender, TextChangedEventArgs e) => UpdateLocation();

    private void UpdateLocation()
    {
        if (ConfirmFolderButton is null) return;
        _location = null;
        try
        {
            if (ArchiveCombo.SelectedItem is not ArchiveChoice choice) throw new ArgumentException("Seleziona un archivio.");
            if (_availableImages == 0) throw new ArgumentException("Non ci sono immagini disponibili per questi tag.");
            var name = FolderNameBox.Text?.Trim() ?? "";
            var destination = _manager.ResolveTagArchiveFolder(choice.Archive.Id, name);
            _location = new(choice.Archive.Id, name, destination);
            DestinationPreview.Text = destination;
            ValidationText.IsVisible = false;
        }
        catch (Exception ex)
        {
            DestinationPreview.Text = "";
            ValidationText.Text = ex.Message;
            ValidationText.IsVisible = true;
        }
        ConfirmFolderButton.IsEnabled = _location is not null;
    }

    private void OnConfirmClicked(object? sender, RoutedEventArgs e) { UpdateLocation(); if (_location is not null) Close(_location); }
    private void OnCancelClicked(object? sender, RoutedEventArgs e) => Close(null);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled) return;
        if (e.Key == Key.Escape) { e.Handled = true; Close(null); }
        else if (e.Key == Key.Enter && _location is not null) { e.Handled = true; Close(_location); }
    }

    private sealed record ArchiveChoice(ArchiveRoot Archive) { public override string ToString() => Archive.Name; }
}
