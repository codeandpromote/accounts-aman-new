using System.IO;
using System.Windows;
using Accounting.Core.Domain;
using Accounting.Data;
using Accounting.Security;

namespace Accounting.Desktop.Views;

/// <summary>
/// Sign-in, first-time setup and recovery (sections 4.3 and 4.4).
///
/// The order of checks matters. The device is validated BEFORE the database is
/// opened, and the password is needed to validate the device, so a copied folder
/// on another drive is refused without ever decrypting anything.
/// </summary>
public partial class LoginWindow : Window
{
    private readonly PendriveLayout _layout;
    private readonly DatabaseKeyProvider _keys = new();
    private readonly IDeviceIdentityProvider _identity;
    private readonly DeviceBinding _binding;

    private string? _pendingRecoveryKey;
    private string? _pendingDatabaseKey;
    private AppUser? _pendingUser;

    /// <summary>Slows down repeated wrong passwords without locking anyone out for good.</summary>
    private int _failedAttempts;

    public LoginWindow()
    {
        InitializeComponent();

        _layout = PendriveLayout.ForRunningApplication();
        _identity = OperatingSystem.IsWindows()
            ? new WindowsDeviceIdentityProvider()
            : new UnsupportedDeviceIdentityProvider();
        _binding = new DeviceBinding(_identity);

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        DriveInfoText.Text =
            $"Drive: {_layout.Root}\n" +
            $"Free space: {_layout.GetFreeBytes() / (1024 * 1024):N0} MB";

        if (!_layout.IsOnRemovableDrive())
            DeviceWarningPanel.Visibility = Visibility.Visible;

        var isFirstRun = !_keys.IsInitialised(_layout.SecurityFolder);
        LoginPanel.Visibility = isFirstRun ? Visibility.Collapsed : Visibility.Visible;
        SetupPanel.Visibility = isFirstRun ? Visibility.Visible : Visibility.Collapsed;

        if (isFirstRun) SetupPasswordBox.Focus();
        else PasswordBox.Focus();
    }

    // =====================================================================
    // Sign in
    // =====================================================================
    private void OnSignIn(object sender, RoutedEventArgs e)
    {
        HideError(LoginErrorBanner);
        var userName = UserNameBox.Text.Trim();
        var password = PasswordBox.Password;

        if (string.IsNullOrWhiteSpace(password))
        {
            ShowError(LoginErrorBanner, LoginErrorText, "Enter your password.");
            return;
        }

        try
        {
            // 1. The authorised pendrive, before anything is decrypted.
            var validation = _binding.Validate(_layout.Root, password);
            if (!validation.IsAuthorised)
            {
                // A wrong password and a wrong drive produce the same signature
                // mismatch, so the message has to cover both without saying which.
                ShowError(LoginErrorBanner, LoginErrorText, validation.Reason);
                Delay();
                return;
            }

            // 2. The password must unwrap the database key.
            var databaseKey = _keys.UnlockWithPassword(_layout.SecurityFolder, password);
            if (databaseKey is null)
            {
                ShowError(LoginErrorBanner, LoginErrorText, "That password is not correct.");
                Delay();
                return;
            }

            // 3. Only now is the database opened.
            using var probe = new SqliteAccountingStore(_layout.DatabaseFile, databaseKey);
            probe.Open();

            var user = probe.GetUser(userName);
            if (user is null || user.Status != RecordStatus.Active)
            {
                ShowError(LoginErrorBanner, LoginErrorText, "That user name is not recognised.");
                Delay();
                return;
            }

            if (user.LockedUntilUtc is { } lockedUntil && lockedUntil > DateTime.UtcNow)
            {
                ShowError(LoginErrorBanner, LoginErrorText,
                    $"This account is locked until {lockedUntil.ToLocalTime():HH:mm}.");
                return;
            }

            if (!PasswordHasher.Verify(password, user.PasswordHash, user.PasswordSalt, user.Iterations))
            {
                user.FailedAttempts++;
                if (user.FailedAttempts >= 5)
                {
                    user.LockedUntilUtc = DateTime.UtcNow.AddMinutes(5);
                    user.FailedAttempts = 0;
                }
                probe.SaveUser(user);
                probe.WriteAudit(new AuditEntry
                {
                    UserName = userName, Action = AuditAction.LoginFailed,
                    EntityType = "Session", Summary = "Failed sign-in attempt"
                });
                ShowError(LoginErrorBanner, LoginErrorText, "That password is not correct.");
                Delay();
                return;
            }

            // Re-hash quietly if the stored cost has fallen behind.
            if (PasswordHasher.NeedsUpgrade(user.Iterations))
            {
                var (hash, salt, iterations) = PasswordHasher.Create(password);
                user.PasswordHash = hash;
                user.PasswordSalt = salt;
                user.Iterations = iterations;
            }

            user.FailedAttempts = 0;
            user.LastLoginUtc = DateTime.UtcNow;
            probe.SaveUser(user);
            probe.Dispose();

            AppSession.SetCurrent(AppSession.Start(
                _layout, databaseKey, user, validation.DeviceFingerprint!, _identity));

            DialogResult = true;
            Close();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidOperationException or FileNotFoundException)
        {
            ShowError(LoginErrorBanner, LoginErrorText, ex.Message);
        }
    }

    // =====================================================================
    // First-time setup
    // =====================================================================
    private void OnCreateAdmin(object sender, RoutedEventArgs e)
    {
        HideError(SetupErrorBanner);

        var userName = SetupUserBox.Text.Trim();
        var password = SetupPasswordBox.Password;

        if (string.IsNullOrWhiteSpace(userName))
        {
            ShowError(SetupErrorBanner, SetupErrorText, "Enter a user name.");
            return;
        }

        var problem = PasswordHasher.Validate(password);
        if (problem is not null)
        {
            ShowError(SetupErrorBanner, SetupErrorText, problem);
            return;
        }

        if (password != SetupConfirmBox.Password)
        {
            ShowError(SetupErrorBanner, SetupErrorText, "The two passwords do not match.");
            return;
        }

        try
        {
            _layout.EnsureCreated();

            var (databaseKey, recoveryKey) = _keys.Initialise(_layout.SecurityFolder, password);
            _binding.Register(_layout.Root, password, userName);

            using (var store = new SqliteAccountingStore(_layout.DatabaseFile, databaseKey))
            {
                store.Open();
                var (hash, salt, iterations) = PasswordHasher.Create(password);
                var admin = new AppUser
                {
                    UserName = userName,
                    PasswordHash = hash,
                    PasswordSalt = salt,
                    Iterations = iterations,
                    Role = UserRole.Administrator
                };
                store.SaveUser(admin);
                store.WriteAudit(new AuditEntry
                {
                    UserName = userName, Action = AuditAction.DeviceRegistered,
                    EntityType = "Device", EntityId = _layout.Root,
                    Summary = "Pendrive registered and administrator created"
                });
                _pendingUser = admin;
            }

            _pendingDatabaseKey = databaseKey;
            _pendingRecoveryKey = recoveryKey;

            RecoveryKeyText.Text = recoveryKey;
            SetupPanel.Visibility = Visibility.Collapsed;
            RecoveryPanel.Visibility = Visibility.Visible;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidOperationException)
        {
            ShowError(SetupErrorBanner, SetupErrorText, ex.Message);
        }
    }

    private void OnCopyRecoveryKey(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(RecoveryKeyText.Text);
            MessageBox.Show(
                "Copied. Paste it somewhere safe that is NOT this pendrive — " +
                "a password manager, or a note kept elsewhere.",
                "Recovery key", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            MessageBox.Show("The clipboard is not available. Please write the key down by hand.",
                "Recovery key", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnRecoveryAcknowledged(object sender, RoutedEventArgs e)
    {
        if (RecoveryConfirmCheck.IsChecked != true)
        {
            MessageBox.Show(
                "Please confirm you have stored the recovery key. Without it, a lost password " +
                "means the data cannot be opened by anyone.",
                "Recovery key", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (_pendingDatabaseKey is null || _pendingUser is null) return;

        var fingerprint = _identity.GetFingerprint(_layout.Root);
        AppSession.SetCurrent(AppSession.Start(
            _layout, _pendingDatabaseKey, _pendingUser, fingerprint, _identity));

        DialogResult = true;
        Close();
    }

    // =====================================================================
    // Recovery
    // =====================================================================
    private void OnUseRecoveryKey(object sender, RoutedEventArgs e)
    {
        LoginPanel.Visibility = Visibility.Collapsed;
        RecoveryEntryPanel.Visibility = Visibility.Visible;
        RecoveryEntryBox.Focus();
    }

    private void OnBackToLogin(object sender, RoutedEventArgs e)
    {
        RecoveryEntryPanel.Visibility = Visibility.Collapsed;
        LoginPanel.Visibility = Visibility.Visible;
    }

    private void OnUnlockWithRecoveryKey(object sender, RoutedEventArgs e)
    {
        HideError(RecoveryErrorBanner);

        var key = DatabaseKeyProvider.NormaliseRecoveryKey(RecoveryEntryBox.Text);
        var newPassword = RecoveryNewPasswordBox.Password;

        var problem = PasswordHasher.Validate(newPassword);
        if (problem is not null)
        {
            ShowError(RecoveryErrorBanner, RecoveryErrorText, problem);
            return;
        }

        try
        {
            var databaseKey = _keys.UnlockWithRecoveryKey(_layout.SecurityFolder, key);
            if (databaseKey is null)
            {
                ShowError(RecoveryErrorBanner, RecoveryErrorText,
                    "That recovery key is not correct for this pendrive.");
                Delay();
                return;
            }

            // The recovery key is spent: set the new password, re-register the
            // device against it, and issue a fresh recovery key.
            _keys.ChangePasswordUsingKey(_layout.SecurityFolder, databaseKey, newPassword);
            _binding.Register(_layout.Root, newPassword, "recovery");
            var replacement = _keys.RotateRecoveryKey(_layout.SecurityFolder, newPassword);

            using (var store = new SqliteAccountingStore(_layout.DatabaseFile, databaseKey))
            {
                store.Open();
                foreach (var user in store.GetUsers().Where(u => u.Role == UserRole.Administrator))
                {
                    var (hash, salt, iterations) = PasswordHasher.Create(newPassword);
                    user.PasswordHash = hash;
                    user.PasswordSalt = salt;
                    user.Iterations = iterations;
                    user.FailedAttempts = 0;
                    user.LockedUntilUtc = null;
                    store.SaveUser(user);
                }
                store.WriteAudit(new AuditEntry
                {
                    UserName = "recovery", Action = AuditAction.PasswordChange,
                    EntityType = "Security",
                    Summary = "Administrator password reset using the recovery key"
                });
            }

            RecoveryKeyText.Text = replacement;
            RecoveryEntryPanel.Visibility = Visibility.Collapsed;
            RecoveryPanel.Visibility = Visibility.Visible;

            _pendingDatabaseKey = databaseKey;
            using var reopened = new SqliteAccountingStore(_layout.DatabaseFile, databaseKey);
            reopened.Open();
            _pendingUser = reopened.GetUsers().First(u => u.Role == UserRole.Administrator);

            MessageBox.Show(
                "Password reset. A NEW recovery key has been issued and the old one no longer works. " +
                "Write the new key down before continuing.",
                "Recovery complete", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or InvalidOperationException or FileNotFoundException)
        {
            ShowError(RecoveryErrorBanner, RecoveryErrorText, ex.Message);
        }
    }

    // =====================================================================
    // Helpers
    // =====================================================================
    private static void ShowError(System.Windows.Controls.Border banner,
                                  System.Windows.Controls.TextBlock text, string message)
    {
        text.Text = message;
        banner.Visibility = Visibility.Visible;
    }

    private static void HideError(System.Windows.Controls.Border banner) =>
        banner.Visibility = Visibility.Collapsed;

    /// <summary>
    /// A deliberate pause after a failure, growing with each one. Enough to make
    /// scripted guessing impractical, short enough that a mistyped password is
    /// not infuriating.
    /// </summary>
    private void Delay()
    {
        _failedAttempts++;
        var milliseconds = Math.Min(2000, 250 * _failedAttempts);
        System.Threading.Thread.Sleep(milliseconds);
    }
}

/// <summary>
/// Stands in on a platform where device binding cannot work. It refuses rather
/// than returning a fake identity, so the security model never silently degrades
/// into "any drive will do".
/// </summary>
public sealed class UnsupportedDeviceIdentityProvider : IDeviceIdentityProvider
{
    public string GetFingerprint(string path) => "";
    public string GetVolumeLabel(string path) => "";
    public bool IsPresent(string path) => Directory.Exists(path);
}
