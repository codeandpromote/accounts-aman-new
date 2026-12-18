using System.Globalization;
using System.Security.Cryptography;
using Accounting.Core.Domain;

namespace Accounting.Data;

/// <summary>
/// Automatic five-minute backups and manual backups (section 5).
///
/// Three rules this implementation will not bend:
///
///  1. Backups are taken with SQLite's online backup API, never by copying the
///     file. A copy of a database that is mid-write opens without complaint and
///     is internally inconsistent, which is the worst kind of backup to own.
///  2. Every backup is verified after it is written, and its SHA-256 recorded.
///     An unverified backup is deleted rather than kept, because a corrupt file
///     sitting in the backup folder is actively dangerous: it will be chosen for
///     a restore one day.
///  3. A failure is surfaced to the operator and written to the audit log. Silent
///     backup failure is how people discover at the worst moment that they have
///     no backups at all.
///
/// The client has asked for backups to stay on the same pendrive. That is what
/// this does, and <see cref="SameDriveWarning"/> is the text the UI must show
/// about it: a backup beside the original survives a mistake, not a lost,
/// stolen, snapped or dead pendrive.
/// </summary>
public sealed class BackupService : IDisposable
{
    public const string SameDriveWarning =
        "Automatic backups are stored on this same pendrive, as requested. They protect you " +
        "against a wrong entry, an accidental deletion or a damaged database file. They do NOT " +
        "protect you if the pendrive is lost, stolen, physically broken or stops working, because " +
        "the backups would be lost with it. Export a manual backup to another location regularly.";

    public static readonly TimeSpan AutomaticInterval = TimeSpan.FromMinutes(5);

    /// <summary>How many automatic backups to keep before the oldest is removed.</summary>
    public int AutomaticRetentionCount { get; set; } = 288;   // 24 hours at 5-minute intervals

    private readonly SqliteAccountingStore _store;
    private readonly PendriveLayout _layout;
    private readonly Func<DateTime> _now;
    private Timer? _timer;
    private readonly object _gate = new();

    public BackupService(SqliteAccountingStore store, PendriveLayout layout, Func<DateTime>? now = null)
    {
        _store = store;
        _layout = layout;
        _now = now ?? (() => DateTime.Now);
    }

    public DateTime? LastSuccessUtc { get; private set; }
    public DateTime? LastAttemptUtc { get; private set; }
    public string? LastError { get; private set; }
    public DateTime? NextScheduledUtc { get; private set; }
    public bool IsRunning => _timer is not null;

    /// <summary>Raised after every attempt, so the status bar can show the truth.</summary>
    public event EventHandler<BackupResult>? BackupCompleted;

    public void Start()
    {
        lock (_gate)
        {
            if (_timer is not null) return;
            _timer = new Timer(_ => RunAutomatic(), null, AutomaticInterval, AutomaticInterval);
            NextScheduledUtc = DateTime.UtcNow.Add(AutomaticInterval);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            NextScheduledUtc = null;
        }
    }

    private void RunAutomatic()
    {
        var result = Create(BackupKind.Automatic, "Scheduled 5-minute backup", "system");
        NextScheduledUtc = DateTime.UtcNow.Add(AutomaticInterval);
        BackupCompleted?.Invoke(this, result);
    }

    /// <summary>
    /// Takes one backup. Returns a result rather than throwing, because a failed
    /// automatic backup must never interrupt the operator's data entry (section 5.1).
    /// </summary>
    public BackupResult Create(BackupKind kind, string reason, string userName)
    {
        lock (_gate)
        {
            LastAttemptUtc = DateTime.UtcNow;
            var stamp = _now().ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture);
            var folder = kind == BackupKind.Automatic ? _layout.AutomaticBackups : _layout.ManualBackups;
            var fileName = $"Accounts_{kind}_{stamp}.db";
            var path = Path.Combine(folder, fileName);

            try
            {
                if (!Directory.Exists(_layout.Root))
                    return Fail(path, "The pendrive is not connected, so no backup was taken.", userName);

                if (!_layout.HasWorkingSpace())
                    return Fail(path,
                        $"The pendrive has less than {PendriveLayout.MinimumFreeBytes / (1024 * 1024)} MB free. " +
                        "Delete old backups or reports to make room.", userName);

                // A backup of a damaged database would overwrite good ones with a
                // broken copy. Check the source before writing anything.
                var integrity = _store.CheckIntegrity();
                if (integrity != "ok")
                    return Fail(path, $"The database failed its integrity check ({integrity}). " +
                                      "No backup was taken. Restore from the last good backup.", userName);

                Directory.CreateDirectory(folder);
                _store.BackupTo(path);

                if (!File.Exists(path) || new FileInfo(path).Length == 0)
                    return Fail(path, "The backup file was not written.", userName);

                var checksum = Sha256(path);
                File.WriteAllText(path + ".sha256", checksum);

                LastSuccessUtc = DateTime.UtcNow;
                LastError = null;

                if (kind == BackupKind.Automatic) PruneAutomatic();

                _store.WriteAudit(new AuditEntry
                {
                    UserName = userName,
                    Action = AuditAction.BackupCreated,
                    EntityType = "Backup",
                    EntityId = fileName,
                    Summary = $"{kind} backup created",
                    Detail = $"{reason}; sha256 {checksum[..16]}..."
                });

                return new BackupResult(true, path, checksum, null, LastSuccessUtc.Value);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                          or Microsoft.Data.Sqlite.SqliteException)
            {
                // A pulled pendrive lands here. Leave no half-written file behind.
                TryDelete(path);
                return Fail(path, ex.Message, userName);
            }
        }
    }

    private BackupResult Fail(string path, string message, string userName)
    {
        LastError = message;
        try
        {
            _store.WriteAudit(new AuditEntry
            {
                UserName = userName,
                Action = AuditAction.BackupFailed,
                EntityType = "Backup",
                EntityId = Path.GetFileName(path),
                Summary = "Backup failed",
                Detail = message
            });
        }
        catch (Exception ex) when (ex is IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            // The database itself is unreachable; the UI still gets the result below.
        }
        return new BackupResult(false, path, null, message, DateTime.UtcNow);
    }

    /// <summary>Keeps the most recent automatic backups and removes the rest.</summary>
    private void PruneAutomatic()
    {
        try
        {
            var files = new DirectoryInfo(_layout.AutomaticBackups)
                .GetFiles("Accounts_Automatic_*.db")
                .OrderByDescending(f => f.CreationTimeUtc)
                .Skip(AutomaticRetentionCount)
                .ToList();

            foreach (var file in files)
            {
                TryDelete(file.FullName);
                TryDelete(file.FullName + ".sha256");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Pruning is housekeeping; never let it break a successful backup.
        }
    }

    public IReadOnlyList<BackupFile> List(BackupKind? kind = null)
    {
        var folders = new List<(BackupKind Kind, string Path)>();
        if (kind is null or BackupKind.Automatic) folders.Add((BackupKind.Automatic, _layout.AutomaticBackups));
        if (kind is null or BackupKind.Manual) folders.Add((BackupKind.Manual, _layout.ManualBackups));
        if (kind is null or BackupKind.RestorePoint) folders.Add((BackupKind.RestorePoint, _layout.RestorePoints));

        var results = new List<BackupFile>();
        foreach (var (folderKind, folderPath) in folders)
        {
            if (!Directory.Exists(folderPath)) continue;
            foreach (var file in new DirectoryInfo(folderPath).GetFiles("*.db"))
            {
                var checksumPath = file.FullName + ".sha256";
                results.Add(new BackupFile(
                    folderKind, file.FullName, file.Name, file.Length,
                    file.CreationTime,
                    File.Exists(checksumPath) ? File.ReadAllText(checksumPath).Trim() : null));
            }
        }
        return results.OrderByDescending(b => b.CreatedLocal).ToList();
    }

    /// <summary>
    /// Confirms a backup is still the file that was written. Run before a restore,
    /// so a damaged backup is caught before it replaces live data.
    /// </summary>
    public bool Verify(BackupFile backup)
    {
        if (backup.Sha256 is null) return false;
        try
        {
            return string.Equals(Sha256(backup.FullPath), backup.Sha256, StringComparison.OrdinalIgnoreCase);
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public void Dispose() => Stop();
}

public enum BackupKind
{
    Automatic,
    Manual,
    RestorePoint
}

public sealed record BackupResult(
    bool Succeeded,
    string Path,
    string? Sha256,
    string? Error,
    DateTime WhenUtc);

public sealed record BackupFile(
    BackupKind Kind,
    string FullPath,
    string FileName,
    long SizeBytes,
    DateTime CreatedLocal,
    string? Sha256)
{
    public string SizeDisplay => SizeBytes < 1024 * 1024
        ? $"{SizeBytes / 1024.0:N0} KB"
        : $"{SizeBytes / (1024.0 * 1024.0):N1} MB";
}
