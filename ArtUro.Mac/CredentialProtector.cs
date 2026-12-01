using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace AtelierIndexDesktop;

internal static class CredentialProtector
{
    private const int CryptProtectUiForbidden = 0x1;
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ArtUro.Settings.v2|CrossPlatform");
    private const string NonWindowsPrefix = "aes-gcm-v1:";

    public static string Protect(string plaintext, string? profileDirectory = null)
    {
        if (OperatingSystem.IsWindows())
        {
            return ProtectWindows(plaintext);
        }

        return ProtectAesGcm(plaintext, profileDirectory);
    }

    public static string Unprotect(string protectedBase64, string? profileDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(protectedBase64)) return string.Empty;

        if (protectedBase64.StartsWith(NonWindowsPrefix, StringComparison.Ordinal))
        {
            return UnprotectAesGcm(protectedBase64, profileDirectory);
        }

        if (OperatingSystem.IsWindows())
        {
            return UnprotectWindows(protectedBase64);
        }

        throw new CryptographicException("Il formato delle credenziali non è supportato su questo dispositivo.");
    }

    private static string ProtectWindows(string plaintext)
    {
        var clearBytes = Encoding.UTF8.GetBytes(plaintext);
        var input = Allocate(clearBytes);
        var entropy = Allocate(Entropy);
        DataBlob output = default;
        try
        {
            if (!CryptProtectData(
                    ref input,
                    "Credenziali ArtUro",
                    ref entropy,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out output))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows non ha potuto cifrare le credenziali ArtUro.");
            return Convert.ToBase64String(Copy(output));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(clearBytes);
            FreeAllocated(input);
            FreeAllocated(entropy);
            FreeProtected(output);
        }
    }

    private static string UnprotectWindows(string protectedBase64)
    {
        var protectedBytes = Convert.FromBase64String(protectedBase64);
        var input = Allocate(protectedBytes);
        var entropy = Allocate(Entropy);
        DataBlob output = default;
        IntPtr description = IntPtr.Zero;
        byte[]? clearBytes = null;
        try
        {
            if (!CryptUnprotectData(
                    ref input,
                    out description,
                    ref entropy,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out output))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Le credenziali ArtUro non possono essere decifrate da questo account.");
            clearBytes = Copy(output);
            return Encoding.UTF8.GetString(clearBytes);
        }
        finally
        {
            if (clearBytes is not null) CryptographicOperations.ZeroMemory(clearBytes);
            FreeAllocated(input);
            FreeAllocated(entropy);
            FreeProtected(output);
            if (description != IntPtr.Zero) LocalFree(description);
        }
    }

    internal static string ProtectAesGcm(string plaintext, string? profileDirectory = null)
    {
        var key = GetUserKey(true, profileDirectory);
        var nonce = new byte[12];
        RandomNumberGenerator.Fill(nonce);

        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var tag = new byte[16];
        var cipher = new byte[plainBytes.Length];

        using (var aes = new AesGcm(key, 16))
        {
            aes.Encrypt(nonce, plainBytes, cipher, tag, Entropy);
        }

        CryptographicOperations.ZeroMemory(plainBytes);

        var combined = new byte[12 + 16 + cipher.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, 12);
        Buffer.BlockCopy(tag, 0, combined, 12, 16);
        Buffer.BlockCopy(cipher, 0, combined, 28, cipher.Length);

        return NonWindowsPrefix + Convert.ToBase64String(combined);
    }

    internal static string UnprotectAesGcm(string payload, string? profileDirectory = null)
    {
        if (payload.StartsWith(NonWindowsPrefix, StringComparison.Ordinal))
            payload = payload[NonWindowsPrefix.Length..];

        var key = GetUserKey(false, profileDirectory);
        var combined = Convert.FromBase64String(payload);
        if (combined.Length < 28) throw new InvalidDataException("Dati cifrati corrotti o troppo brevi.");

        var nonce = new byte[12];
        var tag = new byte[16];
        var cipher = new byte[combined.Length - 28];

        Buffer.BlockCopy(combined, 0, nonce, 0, 12);
        Buffer.BlockCopy(combined, 12, tag, 0, 16);
        Buffer.BlockCopy(combined, 28, cipher, 0, cipher.Length);

        var plain = new byte[cipher.Length];
        using (var aes = new AesGcm(key, 16))
        {
            aes.Decrypt(nonce, cipher, tag, plain, Entropy);
        }

        var result = Encoding.UTF8.GetString(plain);
        CryptographicOperations.ZeroMemory(plain);
        return result;
    }

    private static readonly object KeyGate = new();

    private static byte[] GetUserKey(bool create, string? profileDirectory)
    {
        lock (KeyGate)
        {
            var dir = profileDirectory ?? Services.ApplicationDataPaths.DirectoryPath;
            var keyFile = Path.Combine(dir, ".protect_key");
            if (File.Exists(keyFile))
            {
                var stored = Convert.FromBase64String(File.ReadAllText(keyFile).Trim());
                if (stored.Length == 32) return stored;
                throw new CryptographicException("La chiave locale delle credenziali è danneggiata. Non viene sostituita automaticamente.");
            }
            if (!create) throw new CryptographicException("La chiave locale delle credenziali non è disponibile. Inserisci nuovamente le chiavi API.");
            Directory.CreateDirectory(dir);
            var newKey = RandomNumberGenerator.GetBytes(32);
            var temporary = keyFile + "." + Guid.NewGuid().ToString("N");
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None, Options = FileOptions.WriteThrough };
                if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
                using (var stream = new FileStream(temporary, options))
                {
                    var encoded = Encoding.ASCII.GetBytes(Convert.ToBase64String(newKey));
                    stream.Write(encoded);
                    stream.Flush(true);
                }
                try { File.Move(temporary, keyFile, false); }
                catch (IOException) when (File.Exists(keyFile))
                {
                    CryptographicOperations.ZeroMemory(newKey);
                    return GetUserKey(false, dir);
                }
                return newKey;
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    private static DataBlob Allocate(byte[] bytes)
    {
        var ptr = Marshal.AllocHGlobal(bytes.Length);
        Marshal.Copy(bytes, 0, ptr, bytes.Length);
        return new DataBlob { cbData = bytes.Length, pbData = ptr };
    }

    private static byte[] Copy(DataBlob blob)
    {
        var bytes = new byte[blob.cbData];
        if (blob.cbData > 0 && blob.pbData != IntPtr.Zero)
            Marshal.Copy(blob.pbData, bytes, 0, blob.cbData);
        return bytes;
    }

    private static void FreeAllocated(DataBlob blob)
    {
        if (blob.pbData == IntPtr.Zero) return;
        Marshal.FreeHGlobal(blob.pbData);
    }

    private static void FreeProtected(DataBlob blob)
    {
        if (blob.pbData == IntPtr.Zero) return;
        LocalFree(blob.pbData);
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string szDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        out IntPtr ppszDataDescr,
        ref DataBlob pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);
}
