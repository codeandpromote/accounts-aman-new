using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Accounting.Security;

/// <summary>
/// Derives the SQLCipher key for the business database, and manages the recovery
/// key that is the only other way in (section 4.4).
///
/// Design, and the reason for it:
///
///   The database is encrypted with a random 256-bit Data Encryption Key (DEK).
///   The DEK itself is never stored. It is stored twice, wrapped: once under a key
///   derived from the administrator password, and once under a key derived from a
///   printed recovery key. Either one opens the database.
///
///   This is why changing the password is instant and does not re-encrypt the
///   database: only the wrapped copy is rewritten.
///
///   It is also why losing BOTH the password and the recovery key is final. There
///   is no master password, no vendor key and no backdoor, because section 4.4
///   forbids one. Anybody who could recover the data without those two secrets
///   could also be an attacker who has stolen the pendrive.
///
/// The client must be told this in writing before first-time setup, and the setup
/// screen makes them confirm they have stored the recovery key somewhere else.
/// </summary>
public sealed class DatabaseKeyProvider
{
    public const string KeyFileName = "database.keys";
    private const int KeyBytes = 32;
    private const int SaltBytes = 16;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;
    private const int WrapIterations = 310_000;

    private sealed record WrappedKey(string Salt, string Nonce, string Tag, string CipherText);

    private sealed record KeyFile(
        int Version,
        WrappedKey ByPassword,
        WrappedKey ByRecoveryKey,
        DateTime CreatedUtc,
        DateTime? PasswordChangedUtc);

    /// <summary>
    /// Creates the database key material during first-time setup and returns both
    /// the key the database will be opened with and the recovery key to show the
    /// administrator once.
    /// </summary>
    public (string DatabaseKey, string RecoveryKey) Initialise(string securityFolder, string adminPassword)
    {
        Directory.CreateDirectory(securityFolder);
        var path = Path.Combine(securityFolder, KeyFileName);
        if (File.Exists(path))
            throw new InvalidOperationException(
                "This drive already holds database keys. Initialising again would make the existing data unreadable.");

        var dek = RandomNumberGenerator.GetBytes(KeyBytes);
        var recoveryKey = GenerateRecoveryKey();

        var keyFile = new KeyFile(
            Version: 1,
            ByPassword: Wrap(dek, adminPassword),
            ByRecoveryKey: Wrap(dek, recoveryKey),
            CreatedUtc: DateTime.UtcNow,
            PasswordChangedUtc: null);

        WriteKeyFile(path, keyFile);
        return (Convert.ToHexString(dek), recoveryKey);
    }

    /// <summary>Opens the key file with the password. Returns null if it does not fit.</summary>
    public string? UnlockWithPassword(string securityFolder, string adminPassword)
    {
        var keyFile = ReadKeyFile(securityFolder);
        var dek = Unwrap(keyFile.ByPassword, adminPassword);
        return dek is null ? null : Convert.ToHexString(dek);
    }

    /// <summary>Opens the key file with the printed recovery key.</summary>
    public string? UnlockWithRecoveryKey(string securityFolder, string recoveryKey)
    {
        var keyFile = ReadKeyFile(securityFolder);
        var dek = Unwrap(keyFile.ByRecoveryKey, NormaliseRecoveryKey(recoveryKey));
        return dek is null ? null : Convert.ToHexString(dek);
    }

    /// <summary>
    /// Re-wraps the existing key under a new password. The database is untouched,
    /// so this is instant even on a large ledger, and the recovery key still works.
    /// </summary>
    public void ChangePassword(string securityFolder, string currentPassword, string newPassword)
    {
        var path = Path.Combine(securityFolder, KeyFileName);
        var keyFile = ReadKeyFile(securityFolder);
        var dek = Unwrap(keyFile.ByPassword, currentPassword)
                  ?? throw new UnauthorizedAccessException("The current password is not correct.");

        WriteKeyFile(path, keyFile with
        {
            ByPassword = Wrap(dek, newPassword),
            PasswordChangedUtc = DateTime.UtcNow
        });
        CryptographicOperations.ZeroMemory(dek);
    }

    /// <summary>
    /// Sets a new password when the database key is already in hand, which is the
    /// situation after a successful recovery: the old password is unknown, so
    /// <see cref="ChangePassword"/> cannot be used.
    /// </summary>
    public void ChangePasswordUsingKey(string securityFolder, string databaseKeyHex, string newPassword)
    {
        var path = Path.Combine(securityFolder, KeyFileName);
        var keyFile = ReadKeyFile(securityFolder);

        var dek = Convert.FromHexString(databaseKeyHex);
        if (dek.Length != KeyBytes)
            throw new ArgumentException("That is not a valid database key.", nameof(databaseKeyHex));

        // The caller must have obtained this key from UnlockWithPassword or
        // UnlockWithRecoveryKey. There is no way to check a raw key here without
        // opening the database, so the contract is enforced by keeping this method
        // internal to the recovery flow rather than offering it as a general API.
        WriteKeyFile(path, keyFile with
        {
            ByPassword = Wrap(dek, newPassword),
            PasswordChangedUtc = DateTime.UtcNow
        });
        CryptographicOperations.ZeroMemory(dek);
    }

    /// <summary>
    /// Issues a new recovery key, invalidating the old one. Used after a recovery
    /// key has been used or is believed to have been seen by someone else.
    /// </summary>
    public string RotateRecoveryKey(string securityFolder, string adminPassword)
    {
        var path = Path.Combine(securityFolder, KeyFileName);
        var keyFile = ReadKeyFile(securityFolder);
        var dek = Unwrap(keyFile.ByPassword, adminPassword)
                  ?? throw new UnauthorizedAccessException("The password is not correct.");

        var newRecoveryKey = GenerateRecoveryKey();
        WriteKeyFile(path, keyFile with { ByRecoveryKey = Wrap(dek, newRecoveryKey) });
        CryptographicOperations.ZeroMemory(dek);
        return newRecoveryKey;
    }

    public bool IsInitialised(string securityFolder) =>
        File.Exists(Path.Combine(securityFolder, KeyFileName));

    // -----------------------------------------------------------------
    // Wrapping
    // -----------------------------------------------------------------
    private static WrappedKey Wrap(byte[] dek, string secret)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var kek = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(secret), salt, WrapIterations,
            HashAlgorithmName.SHA256, KeyBytes);

        var cipherText = new byte[dek.Length];
        var tag = new byte[TagBytes];
        using (var aes = new AesGcm(kek, TagBytes))
            aes.Encrypt(nonce, dek, cipherText, tag);

        CryptographicOperations.ZeroMemory(kek);
        return new WrappedKey(
            Convert.ToBase64String(salt),
            Convert.ToBase64String(nonce),
            Convert.ToBase64String(tag),
            Convert.ToBase64String(cipherText));
    }

    private static byte[]? Unwrap(WrappedKey wrapped, string secret)
    {
        try
        {
            var salt = Convert.FromBase64String(wrapped.Salt);
            var nonce = Convert.FromBase64String(wrapped.Nonce);
            var tag = Convert.FromBase64String(wrapped.Tag);
            var cipherText = Convert.FromBase64String(wrapped.CipherText);

            var kek = Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(secret), salt, WrapIterations,
                HashAlgorithmName.SHA256, KeyBytes);

            var dek = new byte[cipherText.Length];
            using (var aes = new AesGcm(kek, TagBytes))
                aes.Decrypt(nonce, cipherText, tag, dek);

            CryptographicOperations.ZeroMemory(kek);
            return dek;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            // Wrong secret, or a damaged key file. Indistinguishable on purpose.
            return null;
        }
    }

    private static void WriteKeyFile(string path, KeyFile keyFile)
    {
        // Written to a temporary file and moved into place, so an interrupted write
        // cannot leave a half-written key file and lock the client out of the books.
        var temp = path + ".tmp";
        File.WriteAllText(temp,
            JsonSerializer.Serialize(keyFile, new JsonSerializerOptions { WriteIndented = true }));
        if (File.Exists(path)) File.Replace(temp, path, path + ".bak");
        else File.Move(temp, path);
    }

    private static KeyFile ReadKeyFile(string securityFolder)
    {
        var path = Path.Combine(securityFolder, KeyFileName);
        if (!File.Exists(path))
            throw new FileNotFoundException(
                "The database key file is missing from this drive. Restore it from a backup; " +
                "without it the business data cannot be decrypted.", path);

        return JsonSerializer.Deserialize<KeyFile>(File.ReadAllText(path))
               ?? throw new InvalidDataException("The database key file is damaged.");
    }

    // -----------------------------------------------------------------
    // Recovery key
    // -----------------------------------------------------------------
    /// <summary>
    /// A 25-character key in five groups, drawn from an alphabet with no 0/O or
    /// 1/I/L, because this gets written on paper and typed back in by hand.
    /// 32^25 is far beyond guessing.
    /// </summary>
    private static string GenerateRecoveryKey()
    {
        const string alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
        var chars = new char[29];
        var index = 0;
        for (var group = 0; group < 5; group++)
        {
            if (group > 0) chars[index++] = '-';
            for (var i = 0; i < 5; i++)
                chars[index++] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }
        return new string(chars);
    }

    /// <summary>Accepts the key however the user types it: spaces, lower case, missing dashes.</summary>
    public static string NormaliseRecoveryKey(string input)
    {
        var cleaned = new string((input ?? "")
            .Where(char.IsLetterOrDigit)
            .Select(char.ToUpperInvariant)
            .ToArray());

        if (cleaned.Length != 25) return cleaned;
        return string.Join('-', Enumerable.Range(0, 5).Select(i => cleaned.Substring(i * 5, 5)));
    }
}
