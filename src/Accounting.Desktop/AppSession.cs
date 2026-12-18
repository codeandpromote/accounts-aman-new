using System.IO;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Core.Services;
using Accounting.Data;
using Accounting.Reports;
using Accounting.Security;

namespace Accounting.Desktop;

/// <summary>
/// Everything the running application holds: the open database, the services
/// built on it, the signed-in user and the state of the pendrive. One instance,
/// created after a successful login and disposed on exit.
/// </summary>
public sealed class AppSession : IDisposable
{
    private static AppSession? _current;

    public static AppSession Current =>
        _current ?? throw new InvalidOperationException("No session is open.");

    public static bool IsOpen => _current is not null;

    public static void SetCurrent(AppSession session)
    {
        _current?.Dispose();
        _current = session;
    }

    public static void Close()
    {
        _current?.Dispose();
        _current = null;
    }

    private AppSession(PendriveLayout layout, SqliteAccountingStore store, AppUser user,
                       string deviceFingerprint, IDeviceIdentityProvider identity)
    {
        Layout = layout;
        Store = store;
        User = user;
        DeviceFingerprint = deviceFingerprint;

        Engine = new AccountingEngine(store);
        Reporting = new ReportingService(store, Engine);
        Reports = new ReportBuilder(store, Reporting, Engine);
        Backups = new BackupService(store, layout);
        DayEnd = new DayEndService(store, Reporting, Backups, layout);
        Gate = new ApplicationGate();
        Watchdog = new DriveWatchdog(layout, identity, deviceFingerprint);

        // The moment the drive goes, the application stops accepting entries.
        // Everything already committed is safe; only the entry being typed is lost.
        Watchdog.DriveLost += (_, _) =>
            Gate.Block("The pendrive has been disconnected. Reconnect it to continue. "
                     + "Nothing already saved has been lost.");
        Watchdog.DriveRestored += (_, _) =>
        {
            if (store.IsHealthy()) Gate.Allow();
            else Gate.Block("The database failed its integrity check after the pendrive was "
                          + "reconnected. Restore the most recent backup before continuing.");
        };
        Watchdog.WrongDriveDetected += (_, _) =>
            Gate.Block("A different drive has been connected. Reconnect the authorised pendrive.");
    }

    public PendriveLayout Layout { get; }
    public SqliteAccountingStore Store { get; }
    public AppUser User { get; }
    public string DeviceFingerprint { get; }

    public AccountingEngine Engine { get; }
    public ReportingService Reporting { get; }
    public ReportBuilder Reports { get; }
    public BackupService Backups { get; }
    public DayEndService DayEnd { get; }
    public ApplicationGate Gate { get; }
    public DriveWatchdog Watchdog { get; }

    /// <summary>The company currently selected in the shell. Null means the whole group.</summary>
    public string? ActiveCompanyId { get; set; }

    public Company? ActiveCompany =>
        ActiveCompanyId is null ? null : Store.GetCompany(ActiveCompanyId);

    public bool IsAdministrator => User.Role == UserRole.Administrator;

    /// <summary>
    /// The working date. Deliberately a property rather than a constant: the
    /// prototypes hard-coded "today" and their figures went stale the next
    /// morning. Reading the clock each time is the only way a daily book stays
    /// correct tomorrow.
    /// </summary>
    public DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    public event EventHandler? ActiveCompanyChanged;

    public void SetActiveCompany(string? companyId)
    {
        ActiveCompanyId = companyId;
        ActiveCompanyChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Opens the books. Called only after the device has been validated and the
    /// password has unwrapped the database key.
    /// </summary>
    public static AppSession Start(PendriveLayout layout, string databaseKey, AppUser user,
                                   string deviceFingerprint, IDeviceIdentityProvider identity)
    {
        layout.EnsureCreated();

        var store = new SqliteAccountingStore(layout.DatabaseFile, databaseKey);
        store.Open();

        var integrity = store.CheckIntegrity();
        if (integrity != "ok")
        {
            store.Dispose();
            throw new InvalidOperationException(
                $"The database failed its integrity check ({integrity}). " +
                "Restore the most recent verified backup from the Backup screen before continuing.");
        }

        var session = new AppSession(layout, store, user, deviceFingerprint, identity);

        session.Backups.Start();
        session.Watchdog.Start();

        if (!layout.HasWorkingSpace())
            session.Gate.Block(
                $"The pendrive has less than {PendriveLayout.MinimumFreeBytes / (1024 * 1024)} MB free. " +
                "Delete old reports or backups before entering more transactions.");

        store.WriteAudit(new AuditEntry
        {
            UserName = user.UserName,
            Action = AuditAction.Login,
            EntityType = "Session",
            EntityId = deviceFingerprint,
            Summary = $"Signed in on drive {layout.Root}"
        });

        var companies = store.GetCompanies();
        session.ActiveCompanyId = companies.Count == 1 ? companies[0].Id : null;
        return session;
    }

    public void Dispose()
    {
        try
        {
            Store.WriteAudit(new AuditEntry
            {
                UserName = User.UserName,
                Action = AuditAction.Logout,
                EntityType = "Session",
                EntityId = DeviceFingerprint,
                Summary = "Signed out"
            });
        }
        catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            // The drive may already be gone. Nothing useful to do about it here.
        }

        Watchdog.Dispose();
        Backups.Dispose();
        Store.Dispose();
    }
}
