using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Accounting.Core.Domain;
using Accounting.Data;

namespace Accounting.Desktop.Views;

public partial class MainWindow : Window
{
    private readonly Dictionary<string, UserControl> _pages = new(StringComparer.Ordinal);
    private DispatcherTimerWrapper? _statusTimer;

    public MainWindow()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private AppSession Session => AppSession.Current;

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UserLabel.Text = $"{Session.User.UserName} ({Session.User.Role})";
        TodayLabel.Text = Session.Today.ToString("dddd, dd MMMM yyyy");

        LoadCompanies();
        UpdateGateBanner();

        Session.Gate.StateChanged += (_, _) => Dispatcher.Invoke(UpdateGateBanner);
        Session.Backups.BackupCompleted += (_, _) => Dispatcher.Invoke(UpdateBackupStatus);

        _statusTimer = new DispatcherTimerWrapper(TimeSpan.FromSeconds(20), UpdateBackupStatus);
        UpdateBackupStatus();

        Navigate("dashboard");

        if (Session.Store.GetCompanies().Count == 0)
        {
            MessageBox.Show(
                "No companies have been created yet. Open Masters to add your first company " +
                "before entering any transactions.",
                "Welcome", MessageBoxButton.OK, MessageBoxImage.Information);
            SelectNav("masters");
        }
    }

    private void LoadCompanies()
    {
        var companies = Session.Store.GetCompanies().ToList();
        var items = new List<CompanyChoice> { new(null, "All Companies (Group View)") };
        items.AddRange(companies.Select(c => new CompanyChoice(c.Id, c.Name)));

        CompanySelector.ItemsSource = items;
        CompanySelector.SelectedValue = Session.ActiveCompanyId;
        if (CompanySelector.SelectedItem is null) CompanySelector.SelectedIndex = 0;

        UpdateCompanyLabel();
    }

    private void UpdateCompanyLabel()
    {
        CompanyLabel.Text = Session.ActiveCompany?.Name ?? "All Companies";
    }

    private void OnCompanyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CompanySelector.SelectedItem is not CompanyChoice choice) return;
        Session.SetActiveCompany(choice.Id);
        UpdateCompanyLabel();

        // Pages read the active company when they refresh, so drop the cache and
        // rebuild: a stale screen showing another company's figures would be worse
        // than a moment's delay.
        _pages.Clear();
        if (_currentKey is not null) Navigate(_currentKey, force: true);
    }

    // =====================================================================
    // Navigation
    // =====================================================================
    private string? _currentKey;

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        if (sender is RadioButton { Tag: string key }) Navigate(key);
    }

    private void SelectNav(string key)
    {
        foreach (var child in NavPanel.Children)
            if (child is RadioButton button && (string?)button.Tag == key)
                button.IsChecked = true;
    }

    private void Navigate(string key, bool force = false)
    {
        _currentKey = key;

        if (force) _pages.Remove(key);
        if (!_pages.TryGetValue(key, out var page))
        {
            page = CreatePage(key);
            _pages[key] = page;
        }

        ContentHost.Content = page;
        if (page is IRefreshablePage refreshable) refreshable.Refresh();
    }

    private UserControl CreatePage(string key) => key switch
    {
        "dashboard" => new DashboardPage(),
        "voucher" => new VoucherEntryPage(),
        "daybook" => new DayBookPage(),
        "cashbook" => new BookPage(BookPage.BookMode.Cash),
        "bankbook" => new BookPage(BookPage.BookMode.Bank),
        "rokad" => new RokadPage(),
        "party" => new PartyLedgerPage(),
        "outstanding" => new OutstandingPage(BillKind.Receivable),
        "debtors" => new SundrySummaryPage(BillKind.Receivable),
        "creditors" => new SundrySummaryPage(BillKind.Payable),
        "reports" => new ReportsPage(),
        "masters" => new MastersPage(),
        "backup" => new BackupPage(),
        "dayend" => new DayEndPage(),
        "settings" => new SettingsPage(),
        _ => new DashboardPage()
    };

    /// <summary>Opens voucher entry on a given type, the way the F-keys do in Tally.</summary>
    public void OpenVoucher(VoucherType type, string? voucherId = null)
    {
        SelectNav("voucher");
        Navigate("voucher", force: true);
        if (ContentHost.Content is VoucherEntryPage page) page.Prepare(type, voucherId);
    }

    private void OnFKeyVoucher(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && Enum.TryParse<VoucherType>(tag, out var type))
            OpenVoucher(type);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Keyboard first (section 22.3): an operator entering a hundred vouchers
        // a day should never have to reach for the mouse to change voucher type.
        var type = e.Key switch
        {
            Key.F4 => VoucherType.Contra,
            Key.F5 => VoucherType.Payment,
            Key.F6 => VoucherType.Receipt,
            Key.F7 => VoucherType.Journal,
            Key.F8 => VoucherType.Sales,
            Key.F9 => VoucherType.Purchase,
            _ => (VoucherType?)null
        };

        if (type is not null)
        {
            OpenVoucher(type.Value);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.P && Keyboard.Modifiers == ModifierKeys.Control)
        {
            OnPrint(sender, e);
            e.Handled = true;
        }
    }

    // =====================================================================
    // Status
    // =====================================================================
    private void UpdateGateBanner()
    {
        if (Session.Gate.CanWrite)
        {
            GateBanner.Visibility = Visibility.Collapsed;
        }
        else
        {
            GateBannerText.Text = Session.Gate.BlockReason;
            GateBanner.Visibility = Visibility.Visible;
        }
    }

    private void UpdateBackupStatus()
    {
        var backups = Session.Backups;
        var last = backups.LastSuccessUtc is { } success
            ? success.ToLocalTime().ToString("HH:mm:ss")
            : "not yet";
        var next = backups.NextScheduledUtc is { } scheduled
            ? scheduled.ToLocalTime().ToString("HH:mm")
            : "-";

        BackupStatusText.Text = backups.LastError is null
            ? $"Backup: last {last}, next {next}"
            : $"BACKUP FAILED: {backups.LastError}";

        BackupStatusText.Foreground = backups.LastError is null
            ? System.Windows.Media.Brushes.LightSteelBlue
            : System.Windows.Media.Brushes.Gold;
    }

    private void OnBackupNow(object sender, RoutedEventArgs e)
    {
        var result = Session.Backups.Create(BackupKind.Manual, "Requested from the toolbar",
                                            Session.User.UserName);
        UpdateBackupStatus();

        MessageBox.Show(
            result.Succeeded
                ? $"Backup saved.\n\n{result.Path}\n\n{BackupService.SameDriveWarning}"
                : $"The backup did not complete.\n\n{result.Error}",
            "Backup", MessageBoxButton.OK,
            result.Succeeded ? MessageBoxImage.Information : MessageBoxImage.Warning);
    }

    private void OnPrint(object sender, RoutedEventArgs e)
    {
        if (ContentHost.Content is IPrintablePage printable) printable.Print();
        else MessageBox.Show("This screen has nothing to print. Open a report first.",
                             "Print", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void OnLock(object sender, RoutedEventArgs e)
    {
        Hide();
        AppSession.Close();

        var login = new LoginWindow();
        if (login.ShowDialog() == true && AppSession.IsOpen)
        {
            _pages.Clear();
            Show();
            LoadCompanies();
            Navigate(_currentKey ?? "dashboard", force: true);
        }
        else
        {
            Application.Current.Shutdown();
        }
    }

    private void OnExit(object sender, RoutedEventArgs e) => Close();

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        var confirm = MessageBox.Show(
            "Close the application? A final backup will be taken before the database is closed.",
            "Exit", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        // Section 4.3: a clean exit closes the database properly rather than
        // leaving it to be torn down when the process dies.
        _statusTimer?.Stop();
        Session.Backups.Create(BackupKind.Automatic, "Backup on exit", Session.User.UserName);
        AppSession.Close();
        Application.Current.Shutdown();
    }

    private sealed record CompanyChoice(string? Id, string Name);
}

/// <summary>A page that reloads itself when it becomes visible.</summary>
public interface IRefreshablePage
{
    void Refresh();
}

/// <summary>A page that can send its current view to the printer.</summary>
public interface IPrintablePage
{
    void Print();
}

/// <summary>Small wrapper so pages do not each have to manage a DispatcherTimer.</summary>
public sealed class DispatcherTimerWrapper
{
    private readonly System.Windows.Threading.DispatcherTimer _timer;

    public DispatcherTimerWrapper(TimeSpan interval, Action tick)
    {
        _timer = new System.Windows.Threading.DispatcherTimer { Interval = interval };
        _timer.Tick += (_, _) => tick();
        _timer.Start();
    }

    public void Stop() => _timer.Stop();
}
