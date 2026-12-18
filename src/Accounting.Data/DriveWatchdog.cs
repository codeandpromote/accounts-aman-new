using Accounting.Core.Domain;
using Accounting.Security;

namespace Accounting.Data;

/// <summary>
/// Detects the pendrive being pulled out (section 4.5).
///
/// The honest position: a USB drive CAN be removed in the middle of a write, and
/// no amount of polling prevents that. What this class does is narrow the window
/// and make the aftermath survivable:
///
///   * It polls for presence, and the moment the drive goes the application is put
///     into a locked state that refuses new entries.
///   * The real protection is in the database settings, not here: journal mode
///     DELETE with synchronous FULL means SQLite has either committed a transaction
///     to the drive or it has not, with no third state. A voucher interrupted
///     halfway rolls back when the database is next opened.
///   * On reconnection the database is re-opened and integrity-checked before the
///     books are shown again.
/// </summary>
public sealed class DriveWatchdog : IDisposable
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    private readonly PendriveLayout _layout;
    private readonly IDeviceIdentityProvider _identity;
    private readonly string _expectedFingerprint;
    private Timer? _timer;
    private bool _wasPresent = true;

    public DriveWatchdog(PendriveLayout layout, IDeviceIdentityProvider identity,
                         string expectedFingerprint)
    {
        _layout = layout;
        _identity = identity;
        _expectedFingerprint = expectedFingerprint;
    }

    /// <summary>True while the authorised drive is connected and writable.</summary>
    public bool IsPresent { get; private set; } = true;

    /// <summary>Raised when the drive disappears. The UI must lock immediately.</summary>
    public event EventHandler? DriveLost;

    /// <summary>Raised when the authorised drive comes back.</summary>
    public event EventHandler? DriveRestored;

    /// <summary>Raised when a DIFFERENT drive appears in the same place.</summary>
    public event EventHandler? WrongDriveDetected;

    public void Start()
    {
        _timer ??= new Timer(_ => Poll(), null, PollInterval, PollInterval);
    }

    public void Stop()
    {
        _timer?.Dispose();
        _timer = null;
    }

    private void Poll()
    {
        bool present;
        try
        {
            present = _identity.IsPresent(_layout.Root) && Directory.Exists(_layout.DatabaseFolder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            present = false;
        }

        if (present && _wasPresent) return;

        if (!present)
        {
            IsPresent = false;
            if (_wasPresent)
            {
                _wasPresent = false;
                DriveLost?.Invoke(this, EventArgs.Empty);
            }
            return;
        }

        // The drive is back. Confirm it is the same one before unlocking: a
        // different stick in the same slot must not be allowed to pass as ours.
        var fingerprint = _identity.GetFingerprint(_layout.Root);
        if (!string.Equals(fingerprint, _expectedFingerprint, StringComparison.Ordinal))
        {
            WrongDriveDetected?.Invoke(this, EventArgs.Empty);
            return;
        }

        _wasPresent = true;
        IsPresent = true;
        DriveRestored?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose() => Stop();
}

/// <summary>
/// The application's run state. Every screen checks this before saving, so a
/// missing drive can only ever cost the entry being typed, never the books.
/// </summary>
public sealed class ApplicationGate
{
    private readonly object _gate = new();
    private bool _writable = true;
    private string _reason = "";

    public bool CanWrite
    {
        get { lock (_gate) return _writable; }
    }

    public string BlockReason
    {
        get { lock (_gate) return _reason; }
    }

    public event EventHandler? StateChanged;

    public void Block(string reason)
    {
        lock (_gate)
        {
            if (!_writable && _reason == reason) return;
            _writable = false;
            _reason = reason;
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Allow()
    {
        lock (_gate)
        {
            if (_writable) return;
            _writable = true;
            _reason = "";
        }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Called at the top of every save path.</summary>
    public void ThrowIfBlocked()
    {
        lock (_gate)
        {
            if (!_writable)
                throw new InvalidOperationException(_reason);
        }
    }
}
