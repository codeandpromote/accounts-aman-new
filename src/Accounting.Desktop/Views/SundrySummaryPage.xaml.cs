using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Reports;

namespace Accounting.Desktop.Views;

/// <summary>
/// Sundry Debtors and Sundry Creditors (section 17). Receivables and payables are
/// shown on separate screens and never netted against one another.
/// </summary>
public partial class SundrySummaryPage : UserControl, IRefreshablePage, IPrintablePage
{
    private readonly BillKind _kind;
    private bool _loading = true;

    public SundrySummaryPage(BillKind kind)
    {
        _kind = kind;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_loading)
            {
                AsOnDate.SelectedDate = AppSession.Current.Today.ToDateTime(TimeOnly.MinValue);
                _loading = false;
            }
            Refresh();
        };
    }

    private AppSession Session => AppSession.Current;

    public void Refresh()
    {
        if (!AppSession.IsOpen || _loading) return;

        TitleText.Text = _kind == BillKind.Receivable ? "Sundry Debtors" : "Sundry Creditors";

        var asOn = DateOnly.FromDateTime(AsOnDate.SelectedDate ?? DateTime.Today);
        var rows = Session.Reporting.GetOutstandingSummary(Session.ActiveCompanyId, _kind, asOn);

        var search = SearchBox.Text?.Trim();
        if (!string.IsNullOrEmpty(search))
            rows = rows.Where(r => r.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase))
                       .ToList();

        ResultGrid.ItemsSource = rows.Select(r => new
        {
            r.PartyId,
            r.PartyName,
            r.CompanyName,
            OpeningText = Money.Format(r.Opening),
            BilledText = Money.Format(r.TotalBilled),
            SettledText = Money.Format(r.TotalSettled),
            DiscountText = r.DiscountAllowed > 0m ? Money.Format(r.DiscountAllowed) : "-",
            ClosingText = Money.Format(r.Closing),
            r.PendingBillCount,
            OldestText = r.OldestDaysPending > 0 ? r.OldestDaysPending + "d" : "-"
        }).ToList();

        SubtitleText.Text = (Session.ActiveCompany?.Name ?? "All companies") +
                            $"  ·  as on {asOn:dd-MM-yyyy}";

        var total = rows.Sum(r => r.Closing);
        TotalsText.Text =
            $"{rows.Count} parties     " +
            (_kind == BillKind.Receivable ? "Total Receivable " : "Total Payable ") +
            Money.FormatWithRupee(total) +
            $"     Bills pending {rows.Sum(r => r.PendingBillCount)}";
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => Refresh();
    private void OnFilterChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void OnOpenParty(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        // Drilling from the summary into the party's own ledger (section 17).
        if (ResultGrid.SelectedItem is null) return;
        var partyId = ResultGrid.SelectedItem.GetType().GetProperty("PartyId")?
            .GetValue(ResultGrid.SelectedItem) as string;
        if (partyId is null) return;

        MessageBox.Show(
            "Open Party Ledger from the menu and choose this party to see the full account.",
            "Party", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private ReportTable BuildReport() =>
        Session.Reports.SundryLedgerSummary(
            Session.ActiveCompanyId, _kind,
            DateOnly.FromDateTime(AsOnDate.SelectedDate ?? DateTime.Today));

    private void OnExportExcel(object sender, RoutedEventArgs e) => ExportHelper.Excel(this, BuildReport);
    private void OnExportPdf(object sender, RoutedEventArgs e) => ExportHelper.Pdf(this, BuildReport);
    public void Print() => ExportHelper.Pdf(this, BuildReport);
}
