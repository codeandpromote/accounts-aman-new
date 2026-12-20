using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Reports;

namespace Accounting.Desktop.Views;

/// <summary>
/// Cash Book and Bank Book (sections 12 and 13). One screen serves both: the
/// arithmetic and the layout are identical, only the ledger group and the column
/// wording differ, and keeping them together means they cannot drift apart.
/// </summary>
public partial class BookPage : UserControl, IRefreshablePage, IPrintablePage
{
    public enum BookMode { Cash, Bank }

    private readonly BookMode _mode;
    private bool _loading = true;

    /// <summary>
    /// Stops Refresh re-entering itself. Rebuilding a filter control raises its
    /// own SelectionChanged, which calls Refresh again; without this guard that
    /// recursion overflows the stack, and a StackOverflowException cannot be
    /// caught - the process simply dies with no error.
    /// </summary>
    private bool _refreshing;

    /// <summary>The company the bank list was last built for.</summary>
    private string? _banksLoadedFor;

    public BookPage(BookMode mode)
    {
        _mode = mode;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_loading) Initialise();
            Refresh();
        };
    }

    private AppSession Session => AppSession.Current;
    private LedgerGroup Group => _mode == BookMode.Cash ? LedgerGroup.Cash : LedgerGroup.Bank;

    private void Initialise()
    {
        TitleText.Text = _mode == BookMode.Cash ? "Cash Book" : "Bank Book";

        if (_mode == BookMode.Bank)
        {
            ReceiptsLabel.Text = "TOTAL DEPOSITS";
            PaymentsLabel.Text = "TOTAL WITHDRAWALS";
            AccountFilterGroup.Visibility = Visibility.Visible;
        }

        var today = Session.Today;
        FromDate.SelectedDate = new DateOnly(today.Year, today.Month, 1).ToDateTime(TimeOnly.MinValue);
        ToDate.SelectedDate = today.ToDateTime(TimeOnly.MinValue);
        _loading = false;
    }

    public void Refresh()
    {
        if (!AppSession.IsOpen || _loading || _refreshing) return;

        _refreshing = true;
        try
        {
            RefreshCore();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RefreshCore()
    {
        var companyId = Session.ActiveCompanyId;
        if (companyId is null)
        {
            SubtitleText.Text =
                "Select a single company at the top of the screen. " +
                "A cash book is kept per company, so a combined one would mix separate books.";
            ResultGrid.ItemsSource = null;
            ClearTotals();
            return;
        }

        if (_mode == BookMode.Bank) LoadBankAccounts(companyId);

        var from = DateOnly.FromDateTime(FromDate.SelectedDate ?? DateTime.Today);
        var to = DateOnly.FromDateTime(ToDate.SelectedDate ?? DateTime.Today);
        if (to < from) (from, to) = (to, from);

        var bankLedgerId = _mode == BookMode.Bank ? AccountFilter.SelectedValue as string : null;
        if (string.IsNullOrEmpty(bankLedgerId)) bankLedgerId = null;

        var book = Session.Reporting.GetBook(companyId, Group, bankLedgerId, from, to);

        var search = SearchBox.Text?.Trim();
        var lines = book.Lines.AsEnumerable();
        if (!string.IsNullOrEmpty(search))
            lines = lines.Where(l =>
                l.Particulars.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                l.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                l.VoucherNo.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                l.Narration.Contains(search, StringComparison.OrdinalIgnoreCase));

        ResultGrid.ItemsSource = lines.Select(l => new
        {
            l.VoucherId,
            DateText = l.Date.ToString("dd-MM-yyyy"),
            l.VoucherNo,
            Type = l.Type.ToString(),
            l.Particulars,
            l.PartyName,
            ReceiptText = l.Receipt > 0m ? Money.Format(l.Receipt) : "",
            PaymentText = l.Payment > 0m ? Money.Format(l.Payment) : "",
            BalanceText = Money.Format(l.Balance),
            l.Narration
        }).ToList();

        SubtitleText.Text = $"{Session.ActiveCompany?.Name}  ·  " +
                            $"{from:dd-MM-yyyy} to {to:dd-MM-yyyy}  ·  {book.Lines.Count} entries";

        OpeningText.Text = Money.Format(book.Opening);
        ReceiptsText.Text = Money.Format(book.TotalReceipts);
        PaymentsText.Text = Money.Format(book.TotalPayments);
        ClosingText.Text = Money.Format(book.Closing);
    }

    private void LoadBankAccounts(string companyId)
    {
        // Rebuilding this resets the user's selection and raises SelectionChanged,
        // so do it only when the company has actually changed.
        if (_banksLoadedFor == companyId) return;
        _banksLoadedFor = companyId;

        var current = AccountFilter.SelectedValue as string;
        var items = new List<Ledger> { new() { Id = "", Name = "All Bank Accounts" } };
        items.AddRange(Session.Store.GetLedgers(companyId).Where(l => l.Group == LedgerGroup.Bank));

        AccountFilter.ItemsSource = items;
        AccountFilter.SelectedValue = current ?? "";
        if (AccountFilter.SelectedItem is null) AccountFilter.SelectedIndex = 0;
    }

    private void ClearTotals()
    {
        OpeningText.Text = ReceiptsText.Text = PaymentsText.Text = ClosingText.Text = "-";
    }

    // --- filters ---
    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => Refresh();
    private void OnFilterChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void OnThisMonth(object sender, RoutedEventArgs e)
    {
        var today = Session.Today;
        FromDate.SelectedDate = new DateOnly(today.Year, today.Month, 1).ToDateTime(TimeOnly.MinValue);
        ToDate.SelectedDate = today.ToDateTime(TimeOnly.MinValue);
    }

    private void OnToday(object sender, RoutedEventArgs e)
    {
        FromDate.SelectedDate = ToDate.SelectedDate = Session.Today.ToDateTime(TimeOnly.MinValue);
    }

    private void OnOpenVoucher(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ResultGrid.SelectedItem is null) return;
        var voucherId = ResultGrid.SelectedItem.GetType().GetProperty("VoucherId")?
            .GetValue(ResultGrid.SelectedItem) as string;
        if (voucherId is null) return;

        var voucher = Session.Store.GetVoucher(voucherId);
        if (voucher is not null && Window.GetWindow(this) is MainWindow main)
            main.OpenVoucher(voucher.Type, voucher.Id);
    }

    // --- export ---
    private ReportTable BuildReport()
    {
        var companyId = Session.ActiveCompanyId
            ?? throw new InvalidOperationException("Select a company first.");
        var from = DateOnly.FromDateTime(FromDate.SelectedDate ?? DateTime.Today);
        var to = DateOnly.FromDateTime(ToDate.SelectedDate ?? DateTime.Today);
        var bankLedgerId = _mode == BookMode.Bank ? AccountFilter.SelectedValue as string : null;
        if (string.IsNullOrEmpty(bankLedgerId)) bankLedgerId = null;

        return _mode == BookMode.Cash
            ? Session.Reports.CashBook(companyId, from, to)
            : Session.Reports.BankBook(companyId, from, to, bankLedgerId);
    }

    private void OnExportExcel(object sender, RoutedEventArgs e) =>
        ExportHelper.Excel(this, BuildReport);

    private void OnExportPdf(object sender, RoutedEventArgs e) =>
        ExportHelper.Pdf(this, BuildReport);

    public void Print() => ExportHelper.Pdf(this, BuildReport, openAfter: true);
}
