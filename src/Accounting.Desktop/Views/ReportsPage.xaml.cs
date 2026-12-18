using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Domain;
using Accounting.Reports;

namespace Accounting.Desktop.Views;

/// <summary>
/// The report centre (section 21). Each of the fourteen required reports is
/// listed here with the same three actions, so there is one place to go and one
/// way to use it.
/// </summary>
public partial class ReportsPage : UserControl, IRefreshablePage
{
    private sealed record ReportCard(string Key, string Name, string Description);

    private static readonly ReportCard[] Catalogue =
    {
        new("cashbook", "Cash Book",
            "Every cash receipt and payment with a running balance, for the selected period."),
        new("bankbook", "Bank Book",
            "Deposits, withdrawals and transfers across the company's bank accounts."),
        new("daybook", "Day Book",
            "Every voucher posted in the period, with debit and credit for each line."),
        new("sales", "Sales Register",
            "All sales invoices raised in the period, cash and credit."),
        new("purchase", "Purchase Register",
            "All purchase invoices recorded in the period."),
        new("receipts", "Money Received Register",
            "All receipts, showing which account the money came into."),
        new("payments", "Payment Register",
            "All payments made, to parties and to expense heads."),
        new("partyledger", "Party Ledger",
            "One party's full account with a running balance. Choose the party above."),
        new("outstanding", "Bill-Wise Outstanding",
            "Every unsettled bill with amount received, discount allowed and days pending."),
        new("debtors", "Sundry Debtors",
            "Party-wise receivable summary with bill counts and ageing."),
        new("creditors", "Sundry Creditors",
            "Party-wise payable summary, kept separate from receivables."),
        new("discount", "Discount Allowed",
            "Every discount given, by party and voucher, kept apart from cash received."),
        new("company", "Company Summary",
            "Each company's cash, bank, sales, debtors and creditors side by side."),
        new("group", "Combined Group Summary",
            "Consolidated totals for the whole group, with the per-company breakdown."),
        new("rokad", "Daily Rokad",
            "The traditional two-sided Jama / Naam cash sheet for a single day."),
        new("closing", "Daily Closing Report",
            "The full day-end position for every company, with a trial balance check."),
        new("trial", "Trial Balance",
            "Every ledger balance, proving total debits equal total credits.")
    };

    public ReportsPage()
    {
        InitializeComponent();
        ReportList.ItemsSource = Catalogue;
        Loaded += (_, _) => Refresh();
    }

    private AppSession Session => AppSession.Current;

    public void Refresh()
    {
        if (!AppSession.IsOpen) return;

        if (FromDate.SelectedDate is null)
        {
            var today = Session.Today;
            FromDate.SelectedDate = new DateOnly(today.Year, today.Month, 1).ToDateTime(TimeOnly.MinValue);
            ToDate.SelectedDate = today.ToDateTime(TimeOnly.MinValue);
        }

        PartyBox.ItemsSource = Session.Store.GetParties().OrderBy(p => p.Name).ToList();
    }

    private DateOnly From => DateOnly.FromDateTime(FromDate.SelectedDate ?? DateTime.Today);
    private DateOnly To => DateOnly.FromDateTime(ToDate.SelectedDate ?? DateTime.Today);

    private string RequireCompany() =>
        Session.ActiveCompanyId
        ?? throw new InvalidOperationException(
            "This report is produced per company. Select a company at the top of the screen.");

    private ReportTable Build(string key) => key switch
    {
        "cashbook" => Session.Reports.CashBook(RequireCompany(), From, To),
        "bankbook" => Session.Reports.BankBook(RequireCompany(), From, To),
        "daybook" => Session.Reports.DayBook(Session.ActiveCompanyId, From, To),
        "sales" => Session.Reports.SalesRegister(Session.ActiveCompanyId, From, To),
        "purchase" => Session.Reports.PurchaseRegister(Session.ActiveCompanyId, From, To),
        "receipts" => Session.Reports.ReceiptRegister(Session.ActiveCompanyId, From, To),
        "payments" => Session.Reports.PaymentRegister(Session.ActiveCompanyId, From, To),
        "partyledger" => Session.Reports.PartyLedger(
            PartyBox.SelectedValue as string
            ?? throw new InvalidOperationException("Choose a party for the party ledger."),
            Session.ActiveCompanyId, From, To),
        "outstanding" => Session.Reports.BillWiseOutstanding(
            RequireCompany(), To, BillKind.Receivable, PartyBox.SelectedValue as string),
        "debtors" => Session.Reports.SundryLedgerSummary(
            Session.ActiveCompanyId, BillKind.Receivable, To),
        "creditors" => Session.Reports.SundryLedgerSummary(
            Session.ActiveCompanyId, BillKind.Payable, To),
        "discount" => Session.Reports.DiscountAllowed(Session.ActiveCompanyId, From, To),
        "company" => Session.Reports.CompanySummary(From, To),
        "group" => Session.Reports.GroupSummary(From, To),
        "rokad" => Session.Reports.DailyRokad(RequireCompany(), To),
        "closing" => Session.Reports.DailyClosing(To),
        "trial" => Session.Reports.TrialBalance(RequireCompany(), To),
        _ => throw new InvalidOperationException("Unknown report.")
    };

    private static string? KeyOf(object sender) => (sender as Button)?.Tag as string;

    private void OnView(object sender, RoutedEventArgs e)
    {
        var key = KeyOf(sender);
        if (key is null) return;

        try
        {
            var table = Build(key);
            new ReportViewerWindow(table) { Owner = Window.GetWindow(this) }.ShowDialog();
        }
        catch (InvalidOperationException ex)
        {
            MessageBox.Show(ex.Message, "Report", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void OnExcel(object sender, RoutedEventArgs e)
    {
        var key = KeyOf(sender);
        if (key is not null) ExportHelper.Excel(this, () => Build(key));
    }

    private void OnPdf(object sender, RoutedEventArgs e)
    {
        var key = KeyOf(sender);
        if (key is not null) ExportHelper.Pdf(this, () => Build(key));
    }

    /// <summary>
    /// Every report the current selection can produce, in one workbook. Reports
    /// that need a company or a party are skipped rather than failing the batch.
    /// </summary>
    private void OnExportAll(object sender, RoutedEventArgs e)
    {
        var tables = new List<ReportTable>();
        var skipped = new List<string>();

        foreach (var card in Catalogue)
        {
            try
            {
                tables.Add(Build(card.Key));
            }
            catch (InvalidOperationException)
            {
                skipped.Add(card.Name);
            }
        }

        if (tables.Count == 0)
        {
            MessageBox.Show("Nothing could be produced with the current selection.",
                "Export", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        ExportHelper.ExcelWorkbook(tables, "All_Reports");

        if (skipped.Count > 0)
            MessageBox.Show(
                "These reports were left out because they need a single company or a party " +
                "selected:\n\n" + string.Join("\n", skipped),
                "Export", MessageBoxButton.OK, MessageBoxImage.Information);
    }
}
