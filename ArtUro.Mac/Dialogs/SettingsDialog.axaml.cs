using Avalonia.Controls;

namespace AtelierIndexDesktop.Dialogs;

public partial class SettingsDialog : Window
{
    private AppSettings _currentSettings;

    public SettingsDialog()
    {
        InitializeComponent();
        using var privacy = typeof(SettingsDialog).Assembly.GetManifestResourceStream("ArtUro.Legal.Privacy");
        if (privacy is not null) { using var reader = new StreamReader(privacy); PrivacyText.Text = reader.ReadToEnd(); }
        _currentSettings = SettingsStore.Load();
        SaveErrorText.Text = SettingsStore.LastLoadError;

        ContactEmailBox.Text = _currentSettings.ContactEmail;
        FlickrApiKeyBox.Text = _currentSettings.FlickrApiKey;
        SmithsonianApiKeyBox.Text = _currentSettings.SmithsonianApiKey;
        EuropeanaApiKeyBox.Text = _currentSettings.EuropeanaApiKey;
        HarvardApiKeyBox.Text = _currentSettings.HarvardApiKey;

        CancelButton.Click += (_, _) => Close();
        SaveButton.Click += (_, _) => Save();
    }

    private void Save()
    {
        var email = ContactEmailBox.Text?.Trim() ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(email) && !SettingsStore.IsValidContactEmail(email))
        {
            SaveErrorText.Text = "Indirizzo email non valido.";
            return;
        }

        var saved = SettingsStore.Load();
        var updated = new AppSettings(
            email == _currentSettings.ContactEmail ? saved.ContactEmail : email,
            FlickrApiKeyBox.Text?.Trim() ?? string.Empty,
            SmithsonianApiKeyBox.Text?.Trim() ?? string.Empty,
            EuropeanaApiKeyBox.Text?.Trim() ?? string.Empty,
            HarvardApiKeyBox.Text?.Trim() ?? string.Empty,
            _currentSettings.MuseumSources,
            saved.DownloadFolder);

        try
        {
            SettingsStore.Save(updated);
            Close();
        }
        catch (Exception ex)
        {
            SaveErrorText.Text = $"Errore salvataggio: {ex.Message}";
        }
    }
}
