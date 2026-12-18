using System.IO;
using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Domain;
using Accounting.Data;
using Accounting.Security;

namespace Accounting.Desktop.Views;

/// <summary>
/// Security settings, the audit trail, and the administrator data controls
/// required by section 27.
/// </summary>
public partial class SettingsPage : UserControl, IRefreshablePage
{
    private readonly DatabaseKeyProvider _keys = new();

    public SettingsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    private AppSession Session => AppSession.Current;

    public void Refresh()
    {
        if (!AppSession.IsOpen) return;

        var layout = Session.Layout;
        DeviceInfoText.Text =
            $"Drive              {layout.Root}\n" +
            $"Removable media    {(layout.IsOnRemovableDrive() ? "yes" : "NO - running from a fixed disk")}\n" +
            $"Free space         {layout.GetFreeBytes() / (1024 * 1024):N0} MB\n" +
            $"Device fingerprint {Session.DeviceFingerprint}\n" +
            $"Database           {layout.DatabaseFile}\n" +
            $"Integrity check    {Session.Store.CheckIntegrity()}\n" +
            $"Signed in as       {Session.User.UserName} ({Session.User.Role})";

        if (OperatingSystem.IsWindows())
        {
            var provider = new WindowsDeviceIdentityProvider();
            WeakIdentityBanner.Visibility = provider.IsUsingWeakIdentityOnly(layout.Root)
                ? Visibility.Visible : Visibility.Collapsed;
        }

        AuditGrid.ItemsSource = Session.Store.GetAudit(limit: 400).Select(a => new
        {
            WhenText = a.TimestampUtc.ToLocalTime().ToString("dd-MM-yyyy HH:mm:ss"),
            a.UserName,
            Action = a.Action.ToString(),
            a.Summary,
            a.Detail
        }).ToList();
    }

    // =====================================================================
    // Password and recovery
    // =====================================================================
    private void OnChangePassword(object sender, RoutedEventArgs e)
    {
        var current = CurrentPassword.Password;
        var fresh = NewPassword.Password;

        var problem = PasswordHasher.Validate(fresh);
        if (problem is not null)
        {
            MessageBox.Show(problem, "Change password", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (fresh != ConfirmPassword.Password)
        {
            MessageBox.Show("The two new passwords do not match.", "Change password",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var user = Session.Store.GetUser(Session.User.UserName);
        if (user is null ||
            !PasswordHasher.Verify(current, user.PasswordHash, user.PasswordSalt, user.Iterations))
        {
            MessageBox.Show("The current password is not correct.", "Change password",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        try
        {
            // Re-wrap the key, re-register the device against the new password,
            // then store the new password hash. All three must agree or the next
            // sign-in fails.
            _keys.ChangePassword(Session.Layout.SecurityFolder, current, fresh);

            var identity = OperatingSystem.IsWindows()
                ? (IDeviceIdentityProvider)new WindowsDeviceIdentityProvider()
                : new UnsupportedDeviceIdentityProvider();
            new DeviceBinding(identity).Register(Session.Layout.Root, fresh, Session.User.UserName);

            var (hash, salt, iterations) = PasswordHasher.Create(fresh);
            user.PasswordHash = hash;
            user.PasswordSalt = salt;
            user.Iterations = iterations;
            Session.Store.SaveUser(user);

            Session.Store.WriteAudit(new AuditEntry
            {
                UserName = Session.User.UserName,
                Action = AuditAction.PasswordChange,
                EntityType = "Security",
                Summary = "Password changed"
            });

            CurrentPassword.Clear();
            NewPassword.Clear();
            ConfirmPassword.Clear();

            MessageBox.Show(
                "Password changed. Your existing recovery key still works.",
                "Change password", MessageBoxButton.OK, MessageBoxImage.Information);
            Refresh();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException
                                      or InvalidOperationException)
        {
            MessageBox.Show(ex.Message, "Change password",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnRotateRecoveryKey(object sender, RoutedEventArgs e)
    {
        if (!Session.IsAdministrator)
        {
            MessageBox.Show("Only an administrator can issue a recovery key.", "Recovery key",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var password = PromptDialog.Ask(Window.GetWindow(this), "Confirm password",
            "Enter your password to issue a new recovery key.");
        if (string.IsNullOrEmpty(password)) return;

        try
        {
            var replacement = _keys.RotateRecoveryKey(Session.Layout.SecurityFolder, password);

            Session.Store.WriteAudit(new AuditEntry
            {
                UserName = Session.User.UserName,
                Action = AuditAction.SettingChanged,
                EntityType = "Security",
                Summary = "A new recovery key was issued; the previous one no longer works"
            });

            var window = new Window
            {
                Title = "New recovery key",
                Width = 520,
                SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = Window.GetWindow(this),
                ResizeMode = ResizeMode.NoResize
            };

            var panel = new StackPanel { Margin = new Thickness(22) };
            panel.Children.Add(new TextBlock
            {
                Text = "Write this down now. It is shown once, and the old key no longer works.",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 14)
            });
            panel.Children.Add(new TextBlock
            {
                Text = replacement,
                FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                FontSize = 20,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 16)
            });

            var close = new Button { Content = "I have written it down", Width = 220 };
            if (Application.Current?.Resources["PrimaryButton"] is Style style) close.Style = style;
            close.Click += (_, _) => window.Close();
            panel.Children.Add(close);

            window.Content = panel;
            window.ShowDialog();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException
                                      or InvalidOperationException)
        {
            MessageBox.Show(ex.Message, "Recovery key", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // =====================================================================
    // Section 27 data controls
    // =====================================================================
    private void OnResetCompany(object sender, RoutedEventArgs e)
    {
        if (!RequireAdministrator()) return;

        var company = Session.ActiveCompany;
        if (company is null)
        {
            MessageBox.Show(
                "Select the company to reset at the top of the screen first.",
                "Reset company", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var confirmed = PromptDialog.ConfirmByTyping(
            Window.GetWindow(this), "Reset company data",
            $"This will cancel every voucher belonging to {company.Name}. Masters, parties and " +
            "ledger heads are kept, and the audit trail is kept. Other companies are not touched.\n\n" +
            "A backup is taken first.",
            "RESET");

        if (!confirmed) return;

        try
        {
            Session.Backups.Create(BackupKind.Manual,
                $"Taken automatically before resetting {company.Name}", Session.User.UserName);

            var vouchers = Session.Store.GetVouchers(new Core.Abstractions.VoucherQuery
            {
                CompanyId = company.Id
            });

            // Cancelled rather than deleted: section 23 forbids silently erasing
            // accounting history, so the vouchers stay and simply stop counting.
            var cancelled = 0;
            foreach (var voucher in vouchers)
            {
                try
                {
                    Session.Store.CancelVoucher(voucher.Id, Session.User.UserName,
                        "Company data reset by administrator");
                    cancelled++;
                }
                catch (InvalidOperationException)
                {
                    // A part-settled bill blocks its own cancellation; its
                    // receipts are cancelled on a later pass through the list.
                }
            }

            MessageBox.Show(
                $"{cancelled} of {vouchers.Count} vouchers were cancelled for {company.Name}.\n\n" +
                (cancelled < vouchers.Count
                    ? "Some could not be cancelled because bills raised by them have been part-settled. " +
                      "Run the reset again to clear the rest."
                    : "The company's books are now empty."),
                "Reset company", MessageBoxButton.OK, MessageBoxImage.Information);

            Refresh();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            MessageBox.Show(ex.Message, "Reset company", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnWipeAll(object sender, RoutedEventArgs e)
    {
        if (!RequireAdministrator()) return;

        // Two gates, deliberately. Section 27 requires a second confirmation for
        // an irreversible deletion, and this is the most destructive action here.
        var first = MessageBox.Show(
            "This erases ALL business data for ALL companies on this pendrive: every voucher, " +
            "party, ledger and bill.\n\n" +
            "Backups already on the drive are NOT deleted, so the data can still be restored " +
            "from them.\n\nContinue?",
            "Erase all business data", MessageBoxButton.YesNo, MessageBoxImage.Warning);

        if (first != MessageBoxResult.Yes) return;

        var password = PromptDialog.Ask(Window.GetWindow(this), "Confirm password",
            "Enter your administrator password to continue.");
        if (string.IsNullOrEmpty(password)) return;

        var user = Session.Store.GetUser(Session.User.UserName);
        if (user is null ||
            !PasswordHasher.Verify(password, user.PasswordHash, user.PasswordSalt, user.Iterations))
        {
            MessageBox.Show("That password is not correct. Nothing has been erased.",
                "Erase all business data", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var confirmed = PromptDialog.ConfirmByTyping(
            Window.GetWindow(this), "Final confirmation",
            "This is the last chance to stop. Every transaction on this pendrive will be erased.",
            "ERASE EVERYTHING");

        if (!confirmed) return;

        try
        {
            var backup = Session.Backups.Create(BackupKind.Manual,
                "Taken automatically before erasing all business data", Session.User.UserName);

            if (!backup.Succeeded)
            {
                MessageBox.Show(
                    "The safety backup could not be taken, so nothing has been erased.\n\n" +
                    backup.Error,
                    "Erase all business data", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            Session.Store.WriteAudit(new AuditEntry
            {
                UserName = Session.User.UserName,
                Action = AuditAction.DataWipe,
                EntityType = "Database",
                Summary = "All business data erased by administrator",
                Detail = $"Safety backup: {Path.GetFileName(backup.Path)}"
            });

            var databasePath = Session.Layout.DatabaseFile;
            Session.Store.Dispose();
            File.Delete(databasePath);

            MessageBox.Show(
                "All business data has been erased.\n\n" +
                $"A backup of the previous data was saved as:\n{Path.GetFileName(backup.Path)}\n\n" +
                "The application will now close. When you start it again it will open with " +
                "empty books. Your password and recovery key are unchanged.",
                "Erased", MessageBoxButton.OK, MessageBoxImage.Information);

            Application.Current.Shutdown();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("The data could not be erased.\n\n" + ex.Message,
                "Erase all business data", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private bool RequireAdministrator()
    {
        if (Session.IsAdministrator) return true;
        MessageBox.Show("Only an administrator can use these controls.", "Not permitted",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        return false;
    }
}
