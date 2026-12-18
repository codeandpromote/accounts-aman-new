namespace Accounting.Data;

/// <summary>
/// The folder structure on the authorised pendrive (section 4.2). Every path the
/// application writes to is produced here, so there is exactly one place to audit
/// the rule that business data never lands on the computer's own disk.
/// </summary>
public sealed class PendriveLayout
{
    public PendriveLayout(string root)
    {
        Root = Path.GetFullPath(root);
    }

    /// <summary>The Accounting_USB folder, normally the drive root.</summary>
    public string Root { get; }

    public string Application => Path.Combine(Root, "Application");
    public string Configuration => Path.Combine(Application, "Configuration");

    public string DatabaseFolder => Path.Combine(Root, "Database");
    public string DatabaseFile => Path.Combine(DatabaseFolder, "Accounts.db");

    public string BackupsFolder => Path.Combine(Root, "Backups");
    public string AutomaticBackups => Path.Combine(BackupsFolder, "Automatic");
    public string ManualBackups => Path.Combine(BackupsFolder, "Manual");
    public string RestorePoints => Path.Combine(BackupsFolder, "RestorePoints");

    public string DailyClosing => Path.Combine(Root, "Daily_Closing");
    public string ReportsFolder => Path.Combine(Root, "Reports");
    public string ExcelReports => Path.Combine(ReportsFolder, "Excel");
    public string PdfReports => Path.Combine(ReportsFolder, "PDF");

    public string SecurityFolder => Path.Combine(Root, "Security");
    public string LogsFolder => Path.Combine(Root, "Logs");

    public string DayFolder(DateOnly date) =>
        Path.Combine(DailyClosing, date.ToString("yyyy-MM-dd"));

    /// <summary>Creates the whole tree. Safe to call on every launch.</summary>
    public void EnsureCreated()
    {
        foreach (var folder in new[]
                 {
                     Application, Configuration, DatabaseFolder, BackupsFolder,
                     AutomaticBackups, ManualBackups, RestorePoints, DailyClosing,
                     ReportsFolder, ExcelReports, PdfReports, SecurityFolder, LogsFolder
                 })
        {
            Directory.CreateDirectory(folder);
        }
    }

    /// <summary>
    /// Whether the drive still has room to work. Below this the application stops
    /// taking new entries rather than discovering the problem mid-backup.
    /// </summary>
    public const long MinimumFreeBytes = 50L * 1024 * 1024;

    public long GetFreeBytes()
    {
        try
        {
            var root = Path.GetPathRoot(Root);
            if (string.IsNullOrEmpty(root)) return 0;
            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace : 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or ArgumentException)
        {
            return 0;
        }
    }

    public bool HasWorkingSpace() => GetFreeBytes() >= MinimumFreeBytes;

    /// <summary>
    /// Confirms the layout sits on removable media. Running the books from a fixed
    /// disk is allowed for a test environment, but the user is told, because the
    /// client's model assumes the data travels with the pendrive.
    /// </summary>
    public bool IsOnRemovableDrive()
    {
        try
        {
            var root = Path.GetPathRoot(Root);
            if (string.IsNullOrEmpty(root)) return false;
            return new DriveInfo(root).DriveType == DriveType.Removable;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                      or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>The layout for the drive the running executable sits on.</summary>
    public static PendriveLayout ForRunningApplication()
    {
        var exeFolder = AppContext.BaseDirectory;
        // The exe lives in <root>\Application, so the root is one level up.
        var parent = Directory.GetParent(exeFolder.TrimEnd(Path.DirectorySeparatorChar));
        var root = parent?.FullName ?? exeFolder;
        return new PendriveLayout(root);
    }
}
