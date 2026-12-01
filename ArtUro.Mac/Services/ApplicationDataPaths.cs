namespace AtelierIndexDesktop.Services;

internal static class ApplicationDataPaths
{
    internal static string DirectoryPath
    {
        get
        {
            var isolated = Environment.GetEnvironmentVariable("ARTURO_TEST_DATA_DIRECTORY");
            return !string.IsNullOrWhiteSpace(isolated) ? Path.GetFullPath(isolated)
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AtelierIndex");
        }
    }
}
