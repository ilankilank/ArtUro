using Avalonia.Controls;
using Avalonia.Interactivity;
using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Services;

namespace AtelierIndexDesktop.Collection.UI;

public partial class CollectionWorkspaceControl
{
    private bool _organizingTagFolder;
    private bool _fillingDownloadTags;

    private async void OnOrganizeTagFolderClicked(object? sender, RoutedEventArgs e)
    {
        if (_selectedTags.Count == 0) return;
        await OrganizeTagFolderAsync(_selectedTags.ToArray());
    }

    private void RememberOrganizationArchive()
    {
        if (string.IsNullOrWhiteSpace(_selectedArchivePrefix)) return;
        _tagOrganizationArchiveId = _manager.GetArchives().Where(archive => CollectionPaths.Equal(_selectedArchivePrefix, archive.Path) ||
            CollectionPaths.IsWithin(_selectedArchivePrefix, archive.Path)).OrderByDescending(archive => archive.Path.Length).FirstOrDefault()?.Id;
    }

    private void ToggleTagSelection(string key)
    {
        RememberOrganizationArchive();
        if (_currentTab != CollectionSectionTab.Tag) _selectedTags.Clear();
        if (!_selectedTags.Add(key)) _selectedTags.Remove(key);
        _currentTab = _selectedTags.Count > 0 ? CollectionSectionTab.Tag : string.IsNullOrWhiteSpace(_selectedArchivePrefix) ? CollectionSectionTab.AllItems : CollectionSectionTab.Archive;
        _selectedCollectionId = null;
        if (string.IsNullOrWhiteSpace(_selectedArchivePrefix)) ClearSidebarFolderSelection();
        UpdateNavStyles(); ReloadData();
    }

    private void OnClearSelectedTagsClicked(object? sender, RoutedEventArgs e)
    {
        _selectedTags.Clear(); _currentTab = string.IsNullOrWhiteSpace(_selectedArchivePrefix) ? CollectionSectionTab.AllItems : CollectionSectionTab.Archive;
        UpdateNavStyles(); ReloadData();
    }

    private string[] SelectedTagNames() => _selectedTags.Order(StringComparer.CurrentCultureIgnoreCase)
        .Select(key => _tagDisplayNames.GetValueOrDefault(key, key)).ToArray();

    private string SelectedTagTitle()
    {
        var names = SelectedTagNames();
        var summary = string.Join(" · ", names.Select(name => "#" + name));
        return summary.Length <= 60 ? $"Tag: {summary}" : $"{names.Length} tag selezionati";
    }

    private async Task OrganizeTagFolderAsync(IReadOnlyCollection<string> keys)
    {
        if (_organizingTagFolder || TopLevel.GetTopLevel(this) is not Window owner) return;
        _organizingTagFolder = true;
        OrganizeTagFolderButton.IsEnabled = false;
        try
        {
            RememberOrganizationArchive();
            var archives = _manager.GetArchives().Where(archive => !CollectionPaths.IsProviderPath(archive.Path) && Directory.Exists(archive.Path)).ToList();
            if (archives.Count == 0) throw new IOException("Aggiungi un archivio locale disponibile alla Raccolta.");
            var names = keys.Select(key => _tagDisplayNames.GetValueOrDefault(key, key)).ToArray();
            var sourceFolder = _selectedArchivePrefix;
            var includeSubfolders = IncludeArchiveSubfolders;
            var dialog = new TagFolderDialog(_manager, archives, names, _manager.CountTagOrganizationImages(keys, sourceFolder, includeSubfolders), _tagOrganizationArchiveId);
            var location = await dialog.ShowDialog<TagFolderLocation?>(owner);
            if (location is null) return;
            _tagOrganizationArchiveId = location.ArchiveId;
            StatusMessage.Text = "Riunisco le immagini dei tag selezionati…";
            var progress = new Progress<(int Current, int Total)>(value =>
                StatusMessage.Text = $"Riunisco: {value.Current} / {value.Total} immagini…");
            var result = await Task.Run(() => _manager.OrganizeTagsInArchiveAsync(keys, location.ArchiveId, location.FolderName, progress, sourceFolder: sourceFolder, includeSubfolders: includeSubfolders));
            if (_selectedItem is not null)
            {
                _selectedItem = Persistence.CollectionDatabase.Instance.GetItem(_selectedItem.Id);
                DetailPathText.Text = $"Percorso: {_selectedItem?.PreferredAssetPath ?? "non disponibile"}";
            }
            Refresh();
            StatusMessage.Text = $"{result.Moved} spostate · {result.Copied} copiate · {result.AlreadyPresent} già presenti — {location.Destination}" +
                (result.Errors.Count > 0 ? $" · {result.Errors.Count} errori: {result.Errors[0]}" : "");
        }
        catch (Exception ex) { StatusMessage.Text = $"Impossibile riunire le immagini: {ex.Message}"; }
        finally { _organizingTagFolder = false; OrganizeTagFolderButton.IsEnabled = true; }
    }

    internal static string SafeTagFolderName(string tag)
    {
        var clean = new string(tag.Select(c => Path.GetInvalidFileNameChars().Contains(c) || "<>:\"/\\|?*".Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
        if (clean.Length > 80) clean = clean[..80].Trim(' ', '.');
        if (string.IsNullOrWhiteSpace(clean)) clean = "Immagini con tag";
        var reserved = clean.Split('.')[0].ToUpperInvariant();
        if (new[] { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" }.Contains(reserved)) clean = "_" + clean;
        return clean;
    }

    private async void OnFillDownloadTagsClicked(object? sender, RoutedEventArgs e)
    {
        if (_fillingDownloadTags) return;
        _fillingDownloadTags = true;
        FillDownloadTagsButton.IsEnabled = false;
        StatusMessage.Text = "Assegno i tag mancanti nella cartella download…";
        try
        {
            var result = await Task.Run(() => _manager.FillMissingDownloadTagsAsync());
            Refresh();
            StatusMessage.Text = $"Tag assegnati a {result.Tagged} opere · {result.AlreadyTagged} già con tag · {result.NeedsAuthor} con autore da identificare" +
                (result.Errors.Count > 0 ? $" · {result.Errors.Count} errori: {result.Errors[0]}" : "");
        }
        catch (Exception ex) { StatusMessage.Text = $"Impossibile assegnare i tag: {ex.Message}"; }
        finally { _fillingDownloadTags = false; FillDownloadTagsButton.IsEnabled = true; }
    }
}
