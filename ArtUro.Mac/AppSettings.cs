using System.Net.Mail;
using System.Text.Json;

namespace AtelierIndexDesktop;

internal sealed record AppSettings(
    string ContactEmail,
    string FlickrApiKey = "",
    string SmithsonianApiKey = "",
    string EuropeanaApiKey = "",
    string HarvardApiKey = "",
    int MuseumSources = -1,
    string DownloadFolder = "")
{
    public static AppSettings Empty { get; } = new(string.Empty);
}

internal static class SettingsStore
{
    private const int CurrentSchemaVersion = 3;
    private static readonly string SettingsDirectory = ResolveSettingsDirectory();

    private static readonly string SettingsPath = Path.Combine(SettingsDirectory, "settings.json");
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public static string LastLoadError { get; private set; } = string.Empty;

    private static string ResolveSettingsDirectory()
    {
        var testDirectory = Environment.GetEnvironmentVariable("ARTURO_TEST_DATA_DIRECTORY");
        return string.IsNullOrWhiteSpace(testDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtelierIndex")
            : Path.GetFullPath(testDirectory);
    }

    public static AppSettings Load()
    {
        LastLoadError = string.Empty;
        try
        {
            if (!File.Exists(SettingsPath)) return AppSettings.Empty;
            var settings = Deserialize(File.ReadAllText(SettingsPath), out var legacyPlaintext);
            if (legacyPlaintext)
            {
                try { Save(settings); }
                catch (Exception exception) { LastLoadError = $"Migrazione delle credenziali non completata: {exception.Message}"; }
            }
            return settings;
        }
        catch (Exception exception)
        {
            LastLoadError = exception.Message;
            return AppSettings.Empty;
        }
    }

    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(SettingsDirectory);
        var temporaryPath = SettingsPath + ".new";
        File.WriteAllText(temporaryPath, SerializeProtected(settings));
        File.Move(temporaryPath, SettingsPath, true);
    }

    internal static string SerializeProtected(AppSettings settings, string? profileDirectory = null)
    {
        var secrets = new ApiKeyBundle(
            settings.FlickrApiKey,
            settings.SmithsonianApiKey,
            settings.EuropeanaApiKey,
            settings.HarvardApiKey);
        var protectedSecrets = CredentialProtector.Protect(JsonSerializer.Serialize(secrets, JsonOptions), profileDirectory);
        var envelope = new ProtectedSettingsEnvelope(
            CurrentSchemaVersion,
            "CrossPlatform DPAPI/AES-GCM",
            settings.ContactEmail,
            protectedSecrets,
            settings.MuseumSources,
            settings.DownloadFolder);
        return JsonSerializer.Serialize(envelope, JsonOptions);
    }

    internal static AppSettings Deserialize(string json, out bool legacyPlaintext, string? profileDirectory = null)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Il file delle impostazioni non è riconoscibile.");

        if (TryGetProperty(document.RootElement, "schemaVersion", out var schemaElement))
        {
            if (!schemaElement.TryGetInt32(out var schemaVersion) || schemaVersion is not (2 or CurrentSchemaVersion))
                throw new InvalidDataException($"Versione delle impostazioni non supportata: {schemaElement.GetRawText()}.");

            var protectedEnvelope = JsonSerializer.Deserialize<ProtectedSettingsEnvelope>(json, JsonOptions);
            if (protectedEnvelope is null || string.IsNullOrWhiteSpace(protectedEnvelope.ProtectedSecrets))
                throw new InvalidDataException("Il contenitore protetto delle credenziali è incompleto.");

            legacyPlaintext = false;
            var protectedSecretsJson = CredentialProtector.Unprotect(protectedEnvelope.ProtectedSecrets, profileDirectory);
            var protectedSecrets = JsonSerializer.Deserialize<ApiKeyBundle>(protectedSecretsJson, JsonOptions) ?? new ApiKeyBundle();
            return new AppSettings(
                protectedEnvelope.ContactEmail,
                protectedSecrets.FlickrApiKey,
                protectedSecrets.SmithsonianApiKey,
                protectedSecrets.EuropeanaApiKey,
                protectedSecrets.HarvardApiKey,
                schemaVersion == 2 && protectedEnvelope.MuseumSources == 0 ? -1 : protectedEnvelope.MuseumSources,
                protectedEnvelope.DownloadFolder ?? string.Empty);
        }

        var legacy = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
        if (legacy is null) throw new InvalidDataException("Il file delle impostazioni non è riconoscibile.");
        legacyPlaintext = true;
        return legacy.MuseumSources == 0 ? legacy with { MuseumSources = -1 } : legacy;
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (!property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
            value = property.Value;
            return true;
        }
        value = default;
        return false;
    }

    public static string ResolveDefaultDownloadFolder()
    {
        var testRoot = Environment.GetEnvironmentVariable("ARTURO_TEST_DATA_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(testRoot)) return Path.Combine(Path.GetFullPath(testRoot), "Downloads");
        if (OperatingSystem.IsAndroid() || OperatingSystem.IsIOS())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtelierIndex", "Downloads");
        try
        {
            var myPics = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            if (!string.IsNullOrWhiteSpace(myPics))
            {
                return Path.Combine(myPics, "ArtUro");
            }
        }
        catch { }

        try
        {
            var personal = Environment.GetFolderPath(Environment.SpecialFolder.Personal);
            if (!string.IsNullOrWhiteSpace(personal))
            {
                return Path.Combine(personal, "ArtUro");
            }
        }
        catch { }

        return Path.Combine(AppContext.BaseDirectory, "Downloads");
    }

    public static bool IsValidContactEmail(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        return MailAddress.TryCreate(value.Trim(), out var address) &&
               string.Equals(address.Address, value.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}

internal sealed record ProtectedSettingsEnvelope(
    int SchemaVersion,
    string Protection,
    string ContactEmail,
    string ProtectedSecrets,
    int MuseumSources,
    string DownloadFolder = "");

internal sealed record ApiKeyBundle(
    string FlickrApiKey = "",
    string SmithsonianApiKey = "",
    string EuropeanaApiKey = "",
    string HarvardApiKey = "");
