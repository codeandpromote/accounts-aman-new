using System.Security.Cryptography;
using System.Text;

namespace Accounting.Security;

/// <summary>
/// Password storage. PBKDF2-HMAC-SHA256 with a per-user random salt and a high
/// iteration count. Passwords are never stored, never logged and never recoverable
/// from what is on the drive (section 4.4).
/// </summary>
public static class PasswordHasher
{
    /// <summary>
    /// Raised over time as hardware improves. Stored per user so that existing
    /// passwords keep verifying against the count they were created with.
    /// </summary>
    public const int CurrentIterations = 210_000;

    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public static (string Hash, string Salt, int Iterations) Create(string password)
    {
        if (string.IsNullOrEmpty(password))
            throw new ArgumentException("Password cannot be empty.", nameof(password));

        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Derive(password, salt, CurrentIterations);
        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt), CurrentIterations);
    }

    public static bool Verify(string password, string storedHash, string storedSalt, int iterations)
    {
        if (string.IsNullOrEmpty(password) ||
            string.IsNullOrEmpty(storedHash) ||
            string.IsNullOrEmpty(storedSalt)) return false;

        try
        {
            var salt = Convert.FromBase64String(storedSalt);
            var expected = Convert.FromBase64String(storedHash);
            var actual = Derive(password, salt, iterations <= 0 ? CurrentIterations : iterations);
            // Fixed-time comparison: a timing difference would leak the hash prefix.
            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>True when a stored password should be re-hashed at the current cost.</summary>
    public static bool NeedsUpgrade(int iterations) => iterations < CurrentIterations;

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password), salt, iterations,
            HashAlgorithmName.SHA256, HashBytes);

    /// <summary>
    /// Rejects passwords that would make the rest of this pointless. Deliberately
    /// modest: an accounts operator who is forced into an unmemorable password will
    /// write it on the pendrive.
    /// </summary>
    public static string? Validate(string password)
    {
        if (string.IsNullOrWhiteSpace(password)) return "Enter a password.";
        if (password.Length < 8) return "Use at least 8 characters.";
        if (password.All(char.IsDigit)) return "Use letters as well as digits.";

        var weak = new[] { "password", "12345678", "admin123", "accounts", "qwerty" };
        if (weak.Any(w => password.Equals(w, StringComparison.OrdinalIgnoreCase)))
            return "That password is too easy to guess.";
        return null;
    }
}
