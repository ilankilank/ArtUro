using Avalonia.Controls;
using Avalonia.Interactivity;

namespace AtelierIndexDesktop.Controls;

public partial class AboutGuideControl : UserControl
{
    internal event Action? CloseRequested;
    internal event Action<string>? ContactEmailSaved;

    public AboutGuideControl()
    {
        InitializeComponent();
        VersionLabel.Text = ProductInfo.VersionBadge;
        GuideContactEmailBox.Text = SettingsStore.Load().ContactEmail;
        using var license = typeof(AboutGuideControl).Assembly.GetManifestResourceStream("ArtUro.Legal.GPLv3");
        if (license is not null)
        {
            using var reader = new StreamReader(license);
            GplLicenseText.Text = reader.ReadToEnd();
        }
    }

    internal void ConfigureForTablet()
    {
        Classes.Add("tablet-guide");
        CloseGuideButton.Content = "Chiudi";
        CloseGuideButton.MinHeight = 48;
        GuideIntroduction.Text = "Una prima visita in quattro passi. Puoi riaprire questa guida toccando l’uro nella barra in alto.";
        SaveLocationGuide.Text = "Nella Ricerca, apri il menu con i tre puntini e scegli Cartella download. Tocca l’ingranaggio in alto a destra per configurare le fonti e le eventuali chiavi API.";
        SearchGuide.Text = "Scrivi un autore, per esempio Odilon Redon. Aggiungi un titolo o una serie per restringere la ricerca e tocca Cerca. Usa Filtri per regolare la ricerca e Preferenze per scegliere le fonti.";
        DownloadGuide.Text = "Tocca Scarica originale sulla scheda e segui il trasferimento nella Coda. Tocca Completato ✓ per aprire l’immagine nella Raccolta, dove puoi ingrandirla e spostarla.";
        PaneGuide.Text = "Tocca il pulsante centrale per la Vista divisa e usa i due menu laterali per impostare ciascun riquadro. Puoi scegliere la stessa sezione da entrambi i lati, anche per confrontare due opere. Trascina il divisore per regolare lo spazio.";
        ToolsGuide.Text = "Percorsi propone itinerari e artisti. Biblioteca raccoglie saggi e monografie. Per cambiare tema, apri Preferenze e poi Aspetto dalla Ricerca.";
        CatalogGuide.Text = "ArtUro crea anche un Catalogo Monografico nella cartella dell’autore, con opere, fonti e riferimenti ai file. Tocca Apri catalogo nella barra di avanzamento quando è disponibile.";
        ArchiveGuide.Text = "I download entrano automaticamente nella Raccolta con il nome dell’autore come tag, quando disponibile. Tocca Cartella + per aggiungere un archivio locale e usa il pulsante di aggiornamento per rilevare i file.";
        GroupTagsGuide.Text = "Apri Filtri per consultare le opere di un archivio, di una collezione o con un tag specifico.";
        MissingTagsGuide.IsVisible = false;
        ManageArtworksGuide.Text = "Apri una scheda e tocca Modifica per aggiornare titolo, autore, note e tag. Duplicati confronta le copie. Nel Cestino puoi ripristinare le opere o rimuoverle dal disco.";
        OpenArtworkGuide.Text = "Tocca una miniatura e poi Ingrandisci. Il visualizzatore occupa il riquadro della Raccolta. Usa le frecce o scorri sull’immagine adattata per sfogliare le opere che corrispondono ai filtri.";
        ZoomArtworkGuide.Text = "Allarga due dita per ingrandire e trascina l’immagine per esplorare i dettagli. Usa Adatta per vedere tutta l’opera e 1:1 per vederla alle dimensioni originali.";
        AnnotateGuide.Text = "Tocca Annota per aprire la nota dell’opera nel riquadro corrente. Salva per tornare all’immagine. Per dedicarle l’intera area, tocca il pulsante Solo sinistra o Solo destra nella barra in alto.";
        EditionGuide.Text = "ArtUro unisce ricerca di immagini, organizzazione di archivi personali e lettura di saggi d’arte. L’app usa Avalonia UI e .NET, con SkiaSharp per le immagini e SQLite per la Raccolta locale.";
    }

    internal static void RememberOpened(bool tablet = false)
    {
        try
        {
            var preferences = UiPreferencesStore.Load();
            if (tablet ? preferences.HasOpenedTabletGuide : preferences.HasOpenedGuide) return;
            UiPreferencesStore.Save(tablet
                ? preferences with { HasOpenedTabletGuide = true }
                : preferences with { HasOpenedGuide = true });
        }
        catch { }
    }

    internal void FocusCloseButton() => CloseGuideButton.Focus();

    private void OnSaveContactEmailClicked(object? sender, RoutedEventArgs e)
    {
        var email = GuideContactEmailBox.Text?.Trim() ?? string.Empty;
        if (email.Length > 0 && !SettingsStore.IsValidContactEmail(email))
        {
            ShowContactEmailStatus("Indirizzo email non valido.");
            GuideContactEmailBox.Focus();
            return;
        }

        var settings = SettingsStore.Load();
        // A failed read returns defaults. Saving those would replace the user's other settings.
        if (SettingsStore.LastLoadError is { Length: > 0 } loadError)
        {
            ShowContactEmailStatus($"Impossibile leggere le impostazioni. {loadError}");
            return;
        }

        try
        {
            if (settings.ContactEmail != email)
                SettingsStore.Save(settings with { ContactEmail = email });
        }
        catch (Exception error)
        {
            ShowContactEmailStatus($"Impossibile salvare l’indirizzo. {error.Message}");
            return;
        }

        HybridCommonsClient.SetContactEmail(email);
        FlickrClient.Configure(settings.FlickrApiKey, email);
        GuideContactEmailBox.Text = email;
        ShowContactEmailStatus(email.Length == 0 ? "Email di contatto rimossa." : "Email di contatto salvata.");
        ContactEmailSaved?.Invoke(email);
    }

    private void ShowContactEmailStatus(string message)
    {
        GuideContactEmailStatus.Text = message;
        GuideContactEmailStatus.IsVisible = true;
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e) => CloseRequested?.Invoke();
}
