using AtelierIndexDesktop.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Button = Avalonia.Controls.Button;
using CheckBox = Avalonia.Controls.CheckBox;

namespace AtelierIndexDesktop.Controls;

public sealed class BackupPanelControl : UserControl
{
    private readonly Button _export = new() { Content = "Esporta backup ZIP", Classes = { "secondary" } };
    private readonly Button _restore = new() { Content = "Seleziona backup da ripristinare", Classes = { "secondary" }, IsEnabled = false };
    private readonly CheckBox _confirm = new() { Content = new TextBlock { Text = "Confermo: al prossimo avvio il backup sostituirà raccolta, note e preferenze. I dati attuali saranno conservati in una cartella di recupero.", TextWrapping = TextWrapping.Wrap } };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap };
    private bool _busy;
    public BackupPanelControl()
    {
        HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch;
        var open = new Button { Content = "Apri cartella dei dati locali", Classes = { "secondary" } };
        open.Click += (_, _) => PlatformLauncher.OpenDirectory(ApplicationDataPaths.DirectoryPath);
        _export.Click += Export;
        _restore.Click += Restore;
        _confirm.IsCheckedChanged += (_, _) => _restore.IsEnabled = !_busy && _confirm.IsChecked == true;
        _status.Text = BackupService.LastStartupMessage;
        if (new BackupService().HasPendingRestore) _status.Text = "Ripristino programmato. Chiudi tutte le istanze e riapri ArtUro per applicarlo.";
        Content = new StackPanel { Spacing = 10, Children = {
            new TextBlock { Text = "Il backup salva catalogo, note, tag, preferenze e immagini registrate disponibili. Le chiavi API e i permessi del dispositivo restano esclusi. Il file ZIP non è cifrato: custodiscilo come i tuoi documenti personali.", TextWrapping = TextWrapping.Wrap },
            _export, _confirm, _restore, open, _status
        } };
    }
    private void SetBusy(bool busy)
    {
        _busy = busy; _export.IsEnabled = !busy; _confirm.IsEnabled = !busy;
        _restore.IsEnabled = !busy && _confirm.IsChecked == true;
    }
    private async void Export(object? sender, RoutedEventArgs e)
    {
        if (_busy || TopLevel.GetTopLevel(this) is not { } top) return;
        SetBusy(true);
        var temporary = Path.Combine(ApplicationDataPaths.DirectoryPath, ".backup-export-" + Guid.NewGuid().ToString("N") + ".zip");
        var paused = DownloadQueueManager.IsPaused;
        var pausedHere = false;
        try
        {
            var target = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions { Title = "Esporta backup ArtUro", SuggestedFileName = $"ArtUro-backup-{DateTime.Now:yyyyMMdd-HHmmss}.zip", DefaultExtension = "zip", FileTypeChoices = [new FilePickerFileType("Backup ZIP") { Patterns = ["*.zip"] }] });
            if (target is null) return;
            DownloadQueueManager.Pause();
            pausedHere = true;
            await DownloadQueueManager.WaitForWorkerAsync();
            var result = await new BackupService().ExportAsync(temporary, progress: new Progress<BackupProgress>(p => _status.Text = $"{p.Message} {p.Completed}/{p.Total}"));
            _status.Text = "Scrittura del backup nella destinazione scelta…";
            await using (var input = File.OpenRead(temporary))
            await using (var output = await target.OpenWriteAsync())
            {
                if (output.CanSeek) output.SetLength(0);
                await input.CopyToAsync(output);
            }
            _status.Text = $"Backup esportato: {result.IncludedFiles} immagini incluse, {result.MissingFiles} non disponibili. Note, tag e catalogo sono salvati.";
        }
        catch (Exception ex) { _status.Text = "Backup non completato: " + ex.Message; }
        finally
        {
            try { File.Delete(temporary); } catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            if (pausedHere && !paused && !new BackupService().HasPendingRestore) DownloadQueueManager.Resume();
            SetBusy(false);
        }
    }
    private async void Restore(object? sender, RoutedEventArgs e)
    {
        if (_busy || _confirm.IsChecked != true || TopLevel.GetTopLevel(this) is not { } top) return;
        SetBusy(true);
        try
        {
            var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions { Title = "Seleziona backup ArtUro", AllowMultiple = false, FileTypeFilter = [new FilePickerFileType("Backup ZIP") { Patterns = ["*.zip"] }] });
            if (files.Count == 0) return;
            _status.Text = "Verifica dell'integrità del backup…";
            await using var input = await files[0].OpenReadAsync();
            var summary = await new BackupService().StageRestoreAsync(input);
            DownloadQueueManager.Pause();
            _status.Text = $"Backup verificato ({summary.CreatedAtUtc.ToLocalTime():g}, {summary.IncludedFiles} immagini, {summary.MissingFiles} non incluse). Chiudi e riapri ArtUro per applicarlo. Le immagini originali non saranno eliminate; cronologia download e permessi esterni non verranno ripristinati.";
            _confirm.IsChecked = false;
        }
        catch (Exception ex) { _status.Text = "Ripristino non programmato: " + ex.Message; }
        finally { SetBusy(false); }
    }
}
