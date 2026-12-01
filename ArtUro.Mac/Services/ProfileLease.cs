namespace AtelierIndexDesktop.Services;

internal sealed class ProfileLease : IDisposable
{
    private readonly FileStream _stream;
    private ProfileLease(FileStream stream) => _stream = stream;
    internal static ProfileLease Acquire(string directory)
    {
        Directory.CreateDirectory(directory);
        try { return new(new FileStream(Path.Combine(directory, ".profile.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)); }
        catch (IOException ex) { throw new IOException("Questo profilo ArtUro è già aperto. Chiudi l'altra istanza prima di avviare il programma o applicare un ripristino.", ex); }
    }
    public void Dispose() => _stream.Dispose();
}
