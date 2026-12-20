using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Reports;

namespace Accounting.Desktop.Views;

/// <summary>Day Book (section 16): every voucher posted, with filters and drill-down.</summary>
public partial class DayBookPage : UserControl, IRefreshablePage, IPrintablePage
{
    private bool _loading = true;

    public DayBookPage()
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
        FromDate.SelectedDate = today.AddDays(-7).ToDateTime(TimeOnly.MinValue);
        ToDate.SelectedDate = today.ToDateTime(TimeOnly.MinValue);

        // Summary first, so it is the default. A day book is normally read one
        // line per voucher; the posting-level detail is there when it is wanted.
        ViewMode.Items.Add("Summary");
        ViewMode.Items.Add("Detailed (Dr/Cr)");
        ViewMode.SelectedIndex = 0;

        TypeFilter.Items.Add("All Types");
        foreach (var type in Enum.GetValues<VoucherType>()) TypeFilter.Items.Add(type.ToString());
        TypeFilter.SelectedIndex = 0;

        var parties = new List<object> { new { Id = (string?)null, Name = "All Parties" } };
        parties.AddRange(Session.Store.GetParties().Select(p => new { Id = (string?)p.Id, Name = p.Name }));
        PartyFilter.ItemsSource = parties;
        PartyFilter.SelectedIndex = 0;

        _loading = false;
    }

    public void Refresh()
    {
        if (!AppSession.IsOpen || _loading) return;

        var from = DateOnly.FromDateTime(FromDate.SelectedDate ?? DateTime.Today);
        var to = DateOnly.FromDateTime(ToDate.SelectedDate ?? DateTime.Today);
        if (to < from) (from, to) = (to, from);

        VoucherType? type = TypeFilter.SelectedIndex > 0
            && Enum.TryParse<VoucherType>(TypeFilter.SelectedItem?.ToString(), out var parsed)
            ? parsed : null;

        var partyId = PartyFilter.SelectedValue as string;
        var search = SearchBox.Text?.Trim();

        var detailed = ViewMode.SelectedIndex == 1;

        // Summary gives one line per voucher with a single Amount column;
        // detailed gives one line per posting with Debit and Credit.
        DebitColumn.Header = detailed ? "Debit" : "Amount";
        CreditColumn.Visibility = detailed ? Visibility.Visible : Visibility.Collapsed;

        var lines = detailed
            ? Session.Reporting.GetDayBook(Session.ActiveCompanyId, from, to, type, partyId, search)
            : Session.Reporting.GetDayBookSummary(Session.ActiveCompanyId, from, to, type, partyId, search);

        ResultGrid.ItemsSource = lines.Select(l => new
        {
            l.VoucherId,
            DateText = l.Date.ToString("dd-MM-yyyy"),
            l.VoucherNo,
            Type = l.Type.ToString(),
            l.CompanyName,
            l.Particulars,
            l.PartyName,
            l.Mode,
            DebitText = l.Debit > 0m ? Money.Format(l.Debit) : "",
            CreditText = l.Credit > 0m ? Money.Format(l.Credit) : "",
            l.Narration
        }).ToList();

        SubtitleText.Text = (Session.ActiveCompany?.Name ?? "All companies") +
                            $"  ·  {from:dd-MM-yyyy} to {to:dd-MM-yyyy}";

        var debit = lines.Sum(l => l.Debit);
        var credit = lines.Sum(l => l.Credit);
        var vouchers = lines.Select(l => l.VoucherId).Distinct().Count();

        TotalsText.Text = detailed
            ? $"{vouchers} vouchers, {lines.Count} postings     " +
              $"Debit {Money.Format(debit)}     Credit {Money.Format(credit)}" +
              (Money.Round(debit) == Money.Round(credit)
                  ? "     Balanced"
                  : $"     OUT OF BALANCE by {Money.Format(Math.Abs(debit - credit))}")
            : $"{vouchers} vouchers     Total {Money.Format(debit)}";
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => Refresh();
    private void OnFilterChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void OnToday(object sender, RoutedEventArgs e) =>
        FromDate.SelectedDate = ToDate.SelectedDate = Session.Today.ToDateTime(TimeOnly.MinValue);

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
        var from = DateOnly.FromDateTime(FromDate.SelectedDate ?? DateTime.Today);
        var to = DateOnly.FromDateTime(ToDate.SelectedDate ?? DateTime.Today);
        VoucherType? type = TypeFilter.SelectedIndex > 0
            && Enum.TryParse<VoucherType>(TypeFilter.SelectedItem?.ToString(), out var parsed)
            ? parsed : null;

        return Session.Reports.DayBook(Session.ActiveCompanyId, from, to, type,
                                       PartyFilter.SelectedValue as string,
                                       detailed: ViewMode.SelectedIndex == 1);
    }

    private void OnExportExcel(object sender, RoutedEventArgs e) => ExportHelper.Excel(this, BuildReport);
    private void OnExportPdf(object sender, RoutedEventArgs e) => ExportHelper.Pdf(this, BuildReport);
    public void Print() => ExportHelper.Pdf(this, BuildReport);
}
