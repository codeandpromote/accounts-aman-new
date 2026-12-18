using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Accounting.Security;

/// <summary>
/// Authorised-pendrive validation (section 4.3).
///
/// WHAT THIS DOES: on first run the drive is registered. Its identity is recorded
/// and signed with a key derived from the administrator password, and the signature
/// is stored on the drive itself. On every later launch the application recomputes
/// the drive identity, recomputes the signature and refuses to open the books if
/// either has changed.
///
/// WHAT THIS DOES NOT DO, stated plainly because section 4.3 requires it:
///
///   * A USB volume serial number can be changed by reformatting, and the hardware
///     serial reported over WMI can be altered with freely available tools or
///     emulated outright by a programmable USB device. Treat it as a control that
///     stops casual copying, not as one that stops a determined attacker.
///   * Copying the whole folder to another drive produces a device-identity
///     mismatch and is refused, but someone who can also forge the device identity
///     defeats that check.
///   * The real protection for the business data is the encryption of the database
///     (see DatabaseKeyProvider). Device binding is a convenience lock on top of it.
///     If the encryption passphrase is known, device binding buys nothing.
///
/// Do not describe this to the client as copy-proof. It is not.
/// </summary>
public sealed class DeviceBinding
{
    public const string RegistrationFileName = "device.registration";

    private readonly IDeviceIdentityProvider _identity;

    public DeviceBinding(IDeviceIdentityProvider identity) => _identity = identity;

    public sealed record Registration(
        string DeviceFingerprint,
        string VolumeLabel,
        string Signature,
        DateTime RegisteredUtc,
        string RegisteredBy,
        int Version);

    public sealed record ValidationResult(
        bool IsAuthorised,
        string Reason,
        string? DeviceFingerprint = null)
    {
        public static ValidationResult Ok(string fingerprint) =>
            new(true, "Authorised device.", fingerprint);
    }

    /// <summary>
    /// Registers the drive this application is running from. Called once, during
    /// first-time administrator setup.
    /// </summary>
    public Registration Register(string applicationRoot, string adminPassword, string userName)
    {
        var fingerprint = _identity.GetFingerprint(applicationRoot);
        if (string.IsNullOrWhiteSpace(fingerprint))
            throw new InvalidOperationException(
                "The drive this application is running from could not be identified, so it cannot be registered.");

        var registration = new Registration(
            fingerprint,
            _identity.GetVolumeLabel(applicationRoot),
            Sign(fingerprint, adminPassword),
            DateTime.UtcNow,
            userName,
            Version: 1);

        var path = Path.Combine(applicationRoot, RegistrationFileName);
        File.WriteAllText(path,
            JsonSerializer.Serialize(registration, new JsonSerializerOptions { WriteIndented = true }));
        return registration;
    }

    /// <summary>
    /// Checks the drive before the database is opened. The password is needed
    /// because the signature is keyed to it; an attacker who copies the folder but
    /// does not know the password cannot produce a valid registration.
    /// </summary>
    public ValidationResult Validate(string applicationRoot, string adminPassword)
    {
        var path = Path.Combine(applicationRoot, RegistrationFileName);
        if (!File.Exists(path))
            return new ValidationResult(false,
                "This drive has not been set up yet. Run first-time setup to register it.");

        Registration? registration;
        try
        {
            registration = JsonSerializer.Deserialize<Registration>(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            return new ValidationResult(false,
                "The device registration file is damaged. Restore it from a backup or re-register the drive.");
        }

        if (registration is null)
            return new ValidationResult(false, "The device registration file is empty.");

        var current = _identity.GetFingerprint(applicationRoot);
        if (string.IsNullOrWhiteSpace(current))
            return new ValidationResult(false,
                "This drive could not be identified. Reconnect it and try again.");

        if (!FixedTimeEquals(current, registration.DeviceFingerprint))
            return new ValidationResult(false,
                "This is not the authorised pendrive. The application data appears to have been copied " +
                "to a different drive. Connect the original pendrive, or re-register this one using the " +
                "administrator password and the recovery key.");

        var expected = Sign(registration.DeviceFingerprint, adminPassword);
        if (!FixedTimeEquals(expected, registration.Signature))
            return new ValidationResult(false,
                "The device registration does not match the administrator password for this drive.");

        return ValidationResult.Ok(current);
    }

    /// <summary>
    /// HMAC over the device identity, keyed by a value derived from the admin
    /// password. Storing a bare hash would let anyone recompute it from the
    /// fingerprint, which is readable from the drive itself.
    /// </summary>
    private static string Sign(string fingerprint, string adminPassword)
    {
        var key = Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(adminPassword),
            Encoding.UTF8.GetBytes("device-binding-v1"),
            100_000, HashAlgorithmName.SHA256, 32);

        using var hmac = new HMACSHA256(key);
        return Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(fingerprint)));
    }

    private static bool FixedTimeEquals(string a, string b)
    {
        var x = Encoding.UTF8.GetBytes(a);
        var y = Encoding.UTF8.GetBytes(b);
        return x.Length == y.Length && CryptographicOperations.FixedTimeEquals(x, y);
    }
}

/// <summary>
/// Reads the identity of the drive a path sits on. Separated behind an interface so
/// the engine and its tests do not need Windows, and so the Windows-specific WMI
/// code lives in exactly one place.
/// </summary>
public interface IDeviceIdentityProvider
{
    /// <summary>
    /// A stable identifier for the physical drive. Never the drive letter: Windows
    /// hands out a different letter on a different machine (section 4.3).
    /// </summary>
    string GetFingerprint(string path);

    string GetVolumeLabel(string path);

    /// <summary>True while the drive backing this path is still present.</summary>
    bool IsPresent(string path);
}
