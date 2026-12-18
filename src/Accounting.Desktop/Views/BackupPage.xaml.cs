using System.IO;
using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Domain;
using Accounting.Data;

namespace Accounting.Desktop.Views;

/// <summary>
/// Backup and restore (section 5). The same-drive limitation is stated on the
/// screen, not buried in a manual, because it is the single thing most likely to
/// cost this client their data.
/// </summary>
public partial class BackupPage : UserControl, IRefreshablePage
{
    public BackupPage()
    {
        InitializeComponent();
        SameDriveWarningText.Text = BackupService.SameDriveWarning;
        Loaded += (_, _) => Refresh();
    }

    private AppSession Session => AppSession.Current;

    public void Refresh()
    {
        if (!AppSession.IsOpen) return;

        var backups = Session.Backups;
        var last = backups.LastSuccessUtc is { } success
            ? success.ToLocalTime().ToString("dd-MM-yyyy HH:mm:ss") : "none yet";
        var next = backups.NextScheduledUtc is { } scheduled
            ? scheduled.ToLocalTime().ToString("HH:mm:ss") : "-";

        StatusText.Text =
            $"Automatic backup every {BackupService.AutomaticInterval.TotalMinutes:N0} minutes  ·  " +
            $"last successful {last}  ·  next due {next}" +
            (backups.LastError is null ? "" : $"  ·  LAST ERROR: {backups.LastError}");

        LoadList();
    }

    private void LoadList()
    {
        ResultGrid.ItemsSource = Session.Backups.List().Select(b => new
        {
            Backup = b,
            CreatedText = b.CreatedLocal.ToString("dd-MM-yyyy HH:mm:ss"),
            Kind = b.Kind.ToString(),
            b.FileName,
            b.SizeDisplay,
            ChecksumShort = b.Sha256 is null ? "(not recorded)" : b.Sha256[..16] + "..."
        }).ToList();
    }

    private BackupFile? Selected()
    {
        if (ResultGrid.SelectedItem is null) return null;
        return ResultGrid.SelectedItem.GetType().GetProperty("Backup")?
            .GetValue(ResultGrid.SelectedItem) as BackupFile;
    }

    private void OnManualBackup(object sender, RoutedEventArgs e)
    {
        var result = Session.Backups.Create(BackupKind.Manual, "Manual backup from the Backup screen",
                                            Session.User.UserName);
        MessageBox.Show(
            result.Succeeded ? $"Backup saved.\n\n{result.Path}" : $"Backup failed.\n\n{result.Error}",
            "Backup", MessageBoxButton.OK,
            result.Succeeded ? MessageBoxImage.Information : MessageBoxImage.Warning);
        Refresh();
    }

    private void OnVerify(object sender, RoutedEventArgs e)
    {
        var backup = Selected();
        if (backup is null)
        {
            MessageBox.Show("Select a backup to verify.", "Verify",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var ok = Session.Backups.Verify(backup);
        MessageBox.Show(
            ok ? "This backup matches its recorded checksum and can be restored."
               : "This backup does NOT match its checksum, or no checksum was recorded. " +
                 "Do not rely on it. Use a different backup.",
            "Verify", MessageBoxButton.OK,
            ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void OnRestore(object sender, RoutedEventArgs e)
    {
        var backup = Selected();
        if (backup is null)
        {
            MessageBox.Show("Select a backup to restore.", "Restore",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!Session.IsAdministrator)
        {
            MessageBox.Show("Only an administrator can restore a backup.", "Restore",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        if (!Session.Backups.Verify(backup))
        {
            var proceed = MessageBox.Show(
                "This backup does not match its checksum. Restoring it may bring in damaged data.\n\n" +
                "Restore it anyway?",
                "Restore", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (proceed != MessageBoxResult.Yes) return;
        }

        var confirmed = PromptDialog.ConfirmByTyping(
            Window.GetWindow(this), "Restore backup",
            $"Restoring {backup.FileName} from {backup.CreatedLocal:dd-MM-yyyy HH:mm} will replace " +
            "ALL current data. Everything entered since that backup was taken will be lost.\n\n" +
            "A restore point of the current data is taken first, so this can be undone.",
            "RESTORE");

        if (!confirmed) return;

        try
        {
            // The current state is preserved first, so a restore is never a one-way door.
            Session.Backups.Create(BackupKind.RestorePoint,
                $"Taken automatically before restoring {backup.FileName}", Session.User.UserName);

            Session.Store.WriteAudit(new AuditEntry
            {
                UserName = Session.User.UserName,
                Action = AuditAction.Restore,
                EntityType = "Backup",
                EntityId = backup.FileName,
                Summary = $"Restored backup taken {backup.CreatedLocal:dd-MM-yyyy HH:mm}"
            });

            var databasePath = Session.Layout.DatabaseFile;
            Session.Store.Dispose();
            File.Copy(backup.FullPath, databasePath, overwrite: true);

            MessageBox.Show(
                "The backup has been restored. The application will now close.\n\n" +
                "Start it again to work with the restored data.",
                "Restore complete", MessageBoxButton.OK, MessageBoxImage.Information);

            Application.Current.Shutdown();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("The restore could not be completed.\n\n" + ex.Message,
                "Restore", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnExportElsewhere(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export a backup to another location",
            FileName = $"Accounts_Backup_{DateTime.Now:yyyy-MM-dd_HHmmss}.db",
            Filter = "Database backup (*.db)|*.db"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            Session.Store.BackupTo(dialog.FileName);
            MessageBox.Show(
                $"A backup has been written to\n\n{dialog.FileName}\n\n" +
                "It is encrypted with the same key as the pendrive, so the password or the " +
                "recovery key is still needed to open it.",
                "Export", MessageBoxButton.OK, MessageBoxImage.Information);

            Session.Store.WriteAudit(new AuditEntry
            {
                UserName = Session.User.UserName,
                Action = AuditAction.BackupCreated,
                EntityType = "Backup",
                EntityId = Path.GetFileName(dialog.FileName),
                Summary = "Backup exported off the pendrive"
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show("The backup could not be written there.\n\n" + ex.Message,
                "Export", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnRefreshList(object sender, RoutedEventArgs e) => Refresh();
}
