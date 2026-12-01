using AtelierIndexDesktop.Collection.Models;
using AtelierIndexDesktop.Collection.Persistence;
using AtelierIndexDesktop.Collection.Services;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;

namespace AtelierIndexDesktop.Collection.UI;

public partial class DuplicateComparisonDialog : Window
{
    private readonly DuplicateCandidate _candidate;
    private bool _resolving;

    public DuplicateComparisonDialog()
    {
        InitializeComponent();
        _candidate = null!;
        Closing += (_, e) => { if (_resolving) e.Cancel = true; };
    }

    public DuplicateComparisonDialog(DuplicateCandidate candidate) : this()
    {
        _candidate = candidate;
        LoadData();
    }

    private void LoadData()
    {
        if (_candidate is null) return;

        SubtitleText.Text = $"Motivo segnalazione: {_candidate.Reason}";

        // Scheda A
        TitleA.Text = _candidate.ItemA.DisplayTitle;
        ArtistA.Text = _candidate.ItemA.DisplayArtist;
        ResolutionA.Text = $"Risoluzione: {_candidate.ItemA.ResolutionString}";
        FileSizeA.Text = $"Peso: {_candidate.ItemA.FileSizeString}";
        PathA.Text = _candidate.ItemA.PreferredAssetPath ?? "Percorso non disponibile";

        // Scheda B
        TitleB.Text = _candidate.ItemB.DisplayTitle;
        ArtistB.Text = _candidate.ItemB.DisplayArtist;
        ResolutionB.Text = $"Risoluzione: {_candidate.ItemB.ResolutionString}";
        FileSizeB.Text = $"Peso: {_candidate.ItemB.FileSizeString}";
        PathB.Text = _candidate.ItemB.PreferredAssetPath ?? "Percorso non disponibile";

        // Carica immagini asincronamente
        LoadImageAsync(_candidate.ItemA.PreferredAssetPath, ImageA);
        LoadImageAsync(_candidate.ItemB.PreferredAssetPath, ImageB);

        // Indicatore intelligente della versione migliore
        var rec = _candidate.Recommendation;
        if (rec.Preferred == DuplicatePreference.ItemA)
        {
            BadgeA.IsVisible = true;
            BadgeAText.Text = rec.ReasonA;
            KeepAButton.Classes.Set("vermilion", true);
            KeepAButton.Classes.Set("secondary", false);
            KeepBButton.Classes.Set("vermilion", false);
            KeepBButton.Classes.Set("secondary", true);
        }
        else if (rec.Preferred == DuplicatePreference.ItemB)
        {
            BadgeB.IsVisible = true;
            BadgeBText.Text = rec.ReasonB;
            KeepBButton.Classes.Set("vermilion", true);
            KeepBButton.Classes.Set("secondary", false);
            KeepAButton.Classes.Set("vermilion", false);
            KeepAButton.Classes.Set("secondary", true);
        }
        else
        {
            BadgeA.IsVisible = false;
            BadgeB.IsVisible = false;
            KeepAButton.Classes.Set("vermilion", false);
            KeepAButton.Classes.Set("secondary", true);
            KeepBButton.Classes.Set("vermilion", false);
            KeepBButton.Classes.Set("secondary", true);
        }
    }

    private static void LoadImageAsync(string? path, Image target) => CollectionThumbnails.Load(path, target, 640);

    private async void OnKeepAClicked(object? sender, RoutedEventArgs e) => await ResolveAsync(_candidate.ItemA, _candidate.ItemB);
    private async void OnKeepBClicked(object? sender, RoutedEventArgs e) => await ResolveAsync(_candidate.ItemB, _candidate.ItemA);

    private async Task ResolveAsync(CollectionItem keep, CollectionItem discard)
    {
        if (_resolving) return;
        _resolving = true;
        KeepAButton.IsEnabled = KeepBButton.IsEnabled = false;
        var moveFile = DeletePhysicalCheckBox.IsChecked == true;
        SubtitleText.Text = "Verifica dei file in corso…";
        try
        {
            await Task.Run(() => CollectionManager.Instance.ResolveDuplicate(keep, discard, moveFile));
            _resolving = false;
            Close(true);
        }
        catch (Exception ex) { SubtitleText.Text = ex.Message; }
        finally { _resolving = false; KeepAButton.IsEnabled = KeepBButton.IsEnabled = true; }
    }

    private void OnKeepBothClicked(object? sender, RoutedEventArgs e)
    {
        if (_resolving) return;
        CollectionDatabase.Instance.SaveDuplicateDecision(_candidate.ItemA.Id, _candidate.ItemB.Id, "KeepBoth");
        CollectionManager.Instance.NotifyCollectionChanged();
        Close(false);
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        Close(false);
    }
}
