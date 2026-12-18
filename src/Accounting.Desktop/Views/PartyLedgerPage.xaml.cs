using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Reports;

namespace Accounting.Desktop.Views;

/// <summary>
/// Party ledger (section 18). With a single company selected it shows that
/// company's book; with the group selected it shows the party across every
/// company, keeping the originating company on each row.
/// </summary>
public partial class PartyLedgerPage : UserControl, IRefreshablePage, IPrintablePage
{
    private bool _loading = true;

    public PartyLedgerPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_loading) Initialise();
            Refresh();
        };
    }

    private AppSession Session => AppSession.Current;

    private void Initialise()
    {
        var today = Session.Today;
        FromDate.SelectedDate = new DateOnly(today.Year, 4, 1) > today
            ? new DateOnly(today.Year - 1, 4, 1).ToDateTime(TimeOnly.MinValue)
            : new DateOnly(today.Year, 4, 1).ToDateTime(TimeOnly.MinValue);
        ToDate.SelectedDate = today.ToDateTime(TimeOnly.MinValue);

        PartyBox.ItemsSource = Session.Store.GetParties().OrderBy(p => p.Name).ToList();
        _loading = false;
    }

    public void Refresh()
    {
        if (!AppSession.IsOpen || _loading) return;

        GroupNotice.Visibility = Session.ActiveCompanyId is null
            ? Visibility.Visible : Visibility.Collapsed;

        if (PartyBox.SelectedValue is not string partyId)
        {
            SubtitleText.Text = "Choose a party to see their account.";
            ResultGrid.ItemsSource = BillGrid.ItemsSource = null;
            OpeningText.Text = DebitText.Text = CreditText.Text = ClosingText.Text = "-";
            return;
        }

        var from = DateOnly.FromDateTime(FromDate.SelectedDate ?? DateTime.Today);
        var to = DateOnly.FromDateTime(ToDate.SelectedDate ?? DateTime.Today);
        if (to < from) (from, to) = (to, from);

        var ledger = Session.Reporting.GetPartyLedger(partyId, Session.ActiveCompanyId, from, to);

        ResultGrid.ItemsSource = ledger.Lines.Select(l => new
        {
            l.VoucherId,
            DateText = l.Date.ToString("dd-MM-yyyy"),
            l.VoucherNo,
            Type = l.Type.ToString(),
            l.CompanyName,
            l.Particulars,
            DebitText = l.Debit > 0m ? Money.Format(l.Debit) : "",
            CreditText = l.Credit > 0m ? Money.Format(l.Credit) : "",
            BalanceText = Money.FormatDrCr(l.Balance),
            l.Narration
        }).ToList();

        BillGrid.ItemsSource = ledger.PendingBills.Select(b => new
        {
            BillDateText = b.Bill.BillDate.ToString("dd-MM-yyyy"),
            b.Bill.BillNo,
            AmountText = Money.Format(b.Bill.Amount),
            SettledText = b.Settled > 0m ? Money.Format(b.Settled) : "-",
            DiscountText = b.DiscountGiven > 0m ? Money.Format(b.DiscountGiven) : "-",
            OutstandingText = Money.Format(b.Outstanding),
            b.DaysPending,
            StatusText = b.Status == BillStatus.PartiallyPaid ? "Partly Paid" : "Unpaid"
        }).ToList();

        SubtitleText.Text = $"{ledger.Party?.Name}  ·  " +
                            (Session.ActiveCompany?.Name ?? "all companies") +
                            $"  ·  {from:dd-MM-yyyy} to {to:dd-MM-yyyy}";

        OpeningText.Text = Money.FormatDrCr(ledger.Opening);
        DebitText.Text = Money.Format(ledger.TotalDebit);
        CreditText.Text = Money.Format(ledger.TotalCredit);
        ClosingText.Text = Money.FormatDrCr(ledger.Closing);
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => Refresh();

    private void OnFullYear(object sender, RoutedEventArgs e)
    {
        var today = Session.Today;
        var start = today.Month >= 4 ? new DateOnly(today.Year, 4, 1) : new DateOnly(today.Year - 1, 4, 1);
        FromDate.SelectedDate = start.ToDateTime(TimeOnly.MinValue);
        ToDate.SelectedDate = start.AddYears(1).AddDays(-1).ToDateTime(TimeOnly.MinValue);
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

    private ReportTable BuildReport()
    {
        if (PartyBox.SelectedValue is not string partyId)
            throw new InvalidOperationException("Choose a party first.");

        return Session.Reports.PartyLedger(
            partyId, Session.ActiveCompanyId,
            DateOnly.FromDateTime(FromDate.SelectedDate ?? DateTime.Today),
            DateOnly.FromDateTime(ToDate.SelectedDate ?? DateTime.Today));
    }

    private void OnExportExcel(object sender, RoutedEventArgs e) => ExportHelper.Excel(this, BuildReport);
    private void OnExportPdf(object sender, RoutedEventArgs e) => ExportHelper.Pdf(this, BuildReport);
    public void Print() => ExportHelper.Pdf(this, BuildReport);
}
