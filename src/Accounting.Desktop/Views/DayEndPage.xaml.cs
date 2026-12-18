using System.IO;
using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Engine;
using Accounting.Reports;

namespace Accounting.Desktop.Views;

/// <summary>Day-end closing and the dated archive (section 5.2).</summary>
public partial class DayEndPage : UserControl, IRefreshablePage
{
    private bool _loading = true;

    public DayEndPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_loading)
            {
                CloseDate.SelectedDate = AppSession.Current.Today.ToDateTime(TimeOnly.MinValue);
                _loading = false;
            }
            Refresh();
        };
    }

    private AppSession Session => AppSession.Current;

    public void Refresh()
    {
        if (!AppSession.IsOpen || _loading) return;

        var date = DateOnly.FromDateTime(CloseDate.SelectedDate ?? DateTime.Today);
        var isClosed = Session.DayEnd.IsClosed(date);

        CloseButton.IsEnabled = !isClosed;
        ReopenButton.IsEnabled = isClosed;
        CloseButton.Content = isClosed ? "Already Closed" : "Close This Day";

        PreviewGrid.ItemsSource = Session.Store.GetCompanies().Select(company =>
        {
            var cash = Session.Reporting.GetCashBook(company.Id, date, date);
            var bank = Session.Reporting.GetBankBook(company.Id, date, date);
            var trial = Session.Reporting.GetTrialBalance(company.Id, date);

            return new
            {
                company.Name,
                CompanyName = company.Name,
                OpeningText = Money.Format(cash.Opening),
                ReceiptsText = Money.Format(cash.TotalReceipts),
                PaymentsText = Money.Format(cash.TotalPayments),
                ClosingText = Money.Format(cash.Closing),
                BankText = Money.Format(bank.Closing),
                TrialText = trial.IsBalanced
                    ? "Balanced"
                    : "OUT BY " + Money.Format(trial.Difference)
            };
        }).ToList();

        HistoryGrid.ItemsSource = Session.Store.GetDayClosings().Select(c => new
        {
            DateText = c.Date.ToString("dd-MM-yyyy"),
            CompanyName = c.CompanyId is null
                ? "All Companies"
                : Session.Store.GetCompany(c.CompanyId)?.Name ?? "",
            c.ClosedBy,
            ClosedAtText = c.ClosedUtc.ToLocalTime().ToString("dd-MM-yyyy HH:mm"),
            CashText = Money.Format(c.ClosingCash),
            BankText = Money.Format(c.ClosingBank),
            StatusText = c.Reopened ? "Reopened: " + c.ReopenReason : "Closed"
        }).ToList();
    }

    private void OnDateChanged(object sender, SelectionChangedEventArgs e) => Refresh();

    private void OnCloseDay(object sender, RoutedEventArgs e)
    {
        var date = DateOnly.FromDateTime(CloseDate.SelectedDate ?? DateTime.Today);

        // A day that does not balance must not be archived as if it did.
        var unbalanced = Session.Store.GetCompanies()
            .Select(c => (c.Name, Trial: Session.Reporting.GetTrialBalance(c.Id, date)))
            .Where(x => !x.Trial.IsBalanced)
            .ToList();

        if (unbalanced.Count > 0)
        {
            var detail = string.Join("\n", unbalanced.Select(
                x => $"  {x.Name}: out by {Money.Format(x.Trial.Difference)}"));
            var proceed = MessageBox.Show(
                "These companies do not balance as at this date:\n\n" + detail +
                "\n\nClosing the day will record the position as it stands. " +
                "It is better to find the problem first.\n\nClose the day anyway?",
                "Trial balance", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (proceed != MessageBoxResult.Yes) return;
        }

        var confirm = MessageBox.Show(
            $"Close {date:dd MMMM yyyy}?\n\n" +
            "A dated folder will be created with a database snapshot and the day's reports. " +
            "Entries for this date will be blocked until the day is reopened.",
            "Day-end closing", MessageBoxButton.YesNo, MessageBoxImage.Question);

        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            Session.Gate.ThrowIfBlocked();

            var result = Session.DayEnd.CloseDay(date, Session.User.UserName,
                (folder, companyId, day) =>
                {
                    foreach (var table in Session.Reports.DayEndSet(companyId, day))
                    {
                        ReportExporter.SaveExcel(table, Path.Combine(folder, table.FileStem() + ".xlsx"));
                        ReportExporter.SavePdf(table, Path.Combine(folder, table.FileStem() + ".pdf"));
                    }
                });

            MessageBox.Show(
                $"{date:dd MMMM yyyy} closed.\n\n" +
                $"Group closing cash: {Money.FormatWithRupee(result.GroupClosingCash)}\n" +
                $"Group closing bank: {Money.FormatWithRupee(result.GroupClosingBank)}\n\n" +
                $"Archive: {result.FolderPath}\n" +
                (result.SnapshotWritten
                    ? "Database snapshot written."
                    : "WARNING: the database snapshot could not be written. The reports were saved."),
                "Day closed", MessageBoxButton.OK, MessageBoxImage.Information);

            Refresh();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
            MessageBox.Show(ex.Message, "Day-end closing",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnReopenDay(object sender, RoutedEventArgs e)
    {
        var date = DateOnly.FromDateTime(CloseDate.SelectedDate ?? DateTime.Today);

        if (!Session.IsAdministrator)
        {
            MessageBox.Show("Only an administrator can reopen a closed day.", "Reopen",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        var reason = PromptDialog.Ask(Window.GetWindow(this), "Reopen day",
            $"Why does {date:dd MMMM yyyy} need to be reopened? " +
            "This is recorded in the audit trail and kept with the archived closing.");

        if (string.IsNullOrWhiteSpace(reason)) return;

        try
        {
            Session.DayEnd.ReopenDay(date, Session.User.UserName, reason);
            MessageBox.Show(
                "The day has been reopened. The original archive folder is unchanged, so the " +
                "position as first closed is still on record.",
                "Reopened", MessageBoxButton.OK, MessageBoxImage.Information);
            Refresh();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            MessageBox.Show(ex.Message, "Reopen", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        var date = DateOnly.FromDateTime(CloseDate.SelectedDate ?? DateTime.Today);
        var folder = Session.Layout.DayFolder(date);

        if (!Directory.Exists(folder))
        {
            MessageBox.Show($"No archive exists for {date:dd-MM-yyyy} yet.", "Archive",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        ExportHelper.OpenFile(folder);
    }
}
