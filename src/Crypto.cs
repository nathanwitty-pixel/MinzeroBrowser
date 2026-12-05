using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Minzero;

/// Sync files are locked with a passphrase before they leave this PC, so
/// OneDrive (or anyone who gets into it) sees only noise.
///
/// AES-256-GCM, which also proves the file wasn't changed; the key comes from
/// the passphrase through PBKDF2-SHA256 with 310,000 rounds and a random salt
/// per file. File: "MZS1", salt (16), nonce (12), tag (16), then the data.
public static class SyncCrypto
{
    static readonly byte[] Magic = "MZS1"u8.ToArray();
    const int Rounds = 310_000;
    static readonly Dictionary<string, byte[]> Keys = new(); // salt+passphrase → key, so a round isn't slowed by re-deriving

    static byte[] Key(string passphrase, byte[] salt)
    {
        var id = Convert.ToHexString(salt) + "|" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(passphrase)));
        if (Keys.TryGetValue(id, out var k)) return k;
        k = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(passphrase), salt, Rounds, HashAlgorithmName.SHA256, 32);
        if (Keys.Count > 64) Keys.Clear();
        return Keys[id] = k;
    }

    static byte[]? writeSalt;

    public static byte[] Lock(byte[] plain, string passphrase)
    {
        writeSalt ??= RandomNumberGenerator.GetBytes(16); // one salt per run: the key is derived once
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[plain.Length];
        using (var aes = new AesGcm(Key(passphrase, writeSalt), 16)) aes.Encrypt(nonce, plain, cipher, tag, Magic);
        return [.. Magic, .. writeSalt, .. nonce, .. tag, .. cipher];
    }

    /// The data, or null when the passphrase is wrong or the file was changed.
    public static byte[]? Unlock(byte[] file, string passphrase)
    {
        if (file.Length < 48 || !file.AsSpan(0, 4).SequenceEqual(Magic)) return null;
        var salt = file[4..20];
        var nonce = file[20..32];
        var tag = file[32..48];
        var cipher = file[48..];
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(Key(passphrase, salt), 16);
            aes.Decrypt(nonce, cipher, tag, plain, Magic);
            return plain;
        }
        catch (CryptographicException) { return null; }
    }
}

/// Small secrets kept on this PC, locked to your Windows account (DPAPI):
/// another user, or the file copied to another PC, can't open them.
public static class LocalSecret
{
    public static string Protect(string value) =>
        Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), "Minzero"u8.ToArray(), DataProtectionScope.CurrentUser));

    public static string? Unprotect(string? stored)
    {
        if (string.IsNullOrEmpty(stored)) return null;
        try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), "Minzero"u8.ToArray(), DataProtectionScope.CurrentUser)); }
        catch { return null; }
    }
}

/// Releases are signed with a key kept only on the PC that builds them
/// (%USERPROFILE%\.minzero\release-key.pem, never in the repo). The app knows
/// only the public half, and won't install an update the key didn't sign.
public static class ReleaseSigning
{
    /// The public half of the release key. Set when the key was made.
    public const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEWL43Ru358jJOK5UU69BsYuGqdfjMrriZqvFahvZ9/kbfIfIZDeSqg6GxCBUbJlJ4mevj1ZaKyZabrA92F7rNLg==";

    public static string KeyFile => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".minzero", "release-key.pem");

    /// Makes the key pair; prints the public half to put in PublicKey.
    public static string MakeKey()
    {
        if (File.Exists(KeyFile)) throw new InvalidOperationException("A release key already exists at " + KeyFile + "; not replacing it.");
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Directory.CreateDirectory(Path.GetDirectoryName(KeyFile)!);
        File.WriteAllText(KeyFile, ecdsa.ExportPkcs8PrivateKeyPem());
        return Convert.ToBase64String(ecdsa.ExportSubjectPublicKeyInfo());
    }

    /// Writes "<zip>.sig": the key's signature over the zip's SHA-256.
    public static void Sign(string zip)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(File.ReadAllText(KeyFile));
        var sig = ecdsa.SignData(File.ReadAllBytes(zip), HashAlgorithmName.SHA256);
        File.WriteAllText(zip + ".sig", Convert.ToBase64String(sig));
    }

    public static bool Verify(byte[] zip, string signatureBase64)
    {
        if (PublicKey.StartsWith("__")) return false; // no key built in: nothing can be trusted
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
            return ecdsa.VerifyData(zip, Convert.FromBase64String(signatureBase64.Trim()), HashAlgorithmName.SHA256);
        }
        catch { return false; }
    }
}
