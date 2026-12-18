using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Reports;

namespace Accounting.Desktop.Views;

/// <summary>
/// Bill-wise outstanding (section 10.1). Every unsettled bill, with what has been
/// received against it, what discount was allowed, and how long it has been open.
/// </summary>
public partial class OutstandingPage : UserControl, IRefreshablePage, IPrintablePage
{
    private BillKind _kind;
    private bool _loading = true;

    public OutstandingPage(BillKind kind)
    {
        _kind = kind;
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
        AsOnDate.SelectedDate = Session.Today.ToDateTime(TimeOnly.MinValue);

        KindFilter.Items.Add("Receivable (Sales)");
        KindFilter.Items.Add("Payable (Purchase)");
        KindFilter.SelectedIndex = _kind == BillKind.Receivable ? 0 : 1;

        AgeFilter.Items.Add("All");
        AgeFilter.Items.Add("Over 30 days");
        AgeFilter.Items.Add("Over 60 days");
        AgeFilter.Items.Add("Over 90 days");
        AgeFilter.SelectedIndex = 0;

        var parties = new List<object> { new { Id = (string?)null, Name = "All Parties" } };
        parties.AddRange(Session.Store.GetParties().Select(p => new { Id = (string?)p.Id, Name = p.Name }));
        PartyFilter.ItemsSource = parties;
        PartyFilter.SelectedIndex = 0;

        _loading = false;
    }

    public void Refresh()
    {
        if (!AppSession.IsOpen || _loading) return;

        _kind = KindFilter.SelectedIndex == 1 ? BillKind.Payable : BillKind.Receivable;
        TitleText.Text = _kind == BillKind.Receivable
            ? "Outstanding Bills — Receivable" : "Outstanding Bills — Payable";

        var companyId = Session.ActiveCompanyId;
        var asOn = DateOnly.FromDateTime(AsOnDate.SelectedDate ?? DateTime.Today);
        var partyId = PartyFilter.SelectedValue as string;

        var minimumDays = AgeFilter.SelectedIndex switch
        {
            1 => 30, 2 => 60, 3 => 90, _ => 0
        };

        var companies = companyId is null
            ? Session.Store.GetCompanies().Select(c => c.Id).ToList()
            : new List<string> { companyId };

        var rows = new List<BillView>();
        foreach (var cid in companies)
        {
            var companyName = Session.Store.GetCompany(cid)?.Name ?? "";
            foreach (var link in Session.Store.GetPartyLinks(cid, partyId))
            {
                var party = Session.Store.GetParty(link.PartyId);
                if (party is null) continue;

                foreach (var bill in Session.Engine.GetPartyBills(cid, link.PartyId, _kind, asOn))
                {
                    if (bill.DaysPending < minimumDays) continue;
                    rows.Add(new BillView
                    {
                        VoucherId = bill.Bill.VoucherId,
                        PartyName = party.Name,
                        CompanyName = companyName,
                        BillDateText = bill.Bill.BillDate.ToString("dd-MM-yyyy"),
                        BillNo = bill.Bill.BillNo,
                        Amount = bill.Bill.Amount,
                        Settled = bill.Settled,
                        Discount = bill.DiscountGiven,
                        Outstanding = bill.Outstanding,
                        DaysPending = bill.DaysPending,
                        StatusText = bill.Status == BillStatus.PartiallyPaid ? "Partly Paid" : "Unpaid"
                    });
                }
            }
        }

        rows = rows.OrderByDescending(r => r.DaysPending).ToList();
        ResultGrid.ItemsSource = rows;

        SubtitleText.Text = (Session.ActiveCompany?.Name ?? "All companies") +
                            $"  ·  as on {asOn:dd-MM-yyyy}  ·  {rows.Count} bills";

        BilledText.Text = Money.Format(rows.Sum(r => r.Amount));
        ReceivedText.Text = Money.Format(rows.Sum(r => r.Settled));
        DiscountText.Text = Money.Format(rows.Sum(r => r.Discount));
        OutstandingText.Text = Money.Format(rows.Sum(r => r.Outstanding));
        CountText.Text = rows.Count.ToString();
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => Refresh();

    private void OnOpenBill(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (ResultGrid.SelectedItem is not BillView row) return;
        var voucher = Session.Store.GetVoucher(row.VoucherId);
        if (voucher is not null && Window.GetWindow(this) is MainWindow main)
            main.OpenVoucher(voucher.Type, voucher.Id);
    }

    private ReportTable BuildReport()
    {
        var companyId = Session.ActiveCompanyId
            ?? throw new InvalidOperationException(
                "Select a single company: bill-wise outstanding is reported per company.");

        return Session.Reports.BillWiseOutstanding(
            companyId, DateOnly.FromDateTime(AsOnDate.SelectedDate ?? DateTime.Today),
            _kind, PartyFilter.SelectedValue as string);
    }

    private void OnExportExcel(object sender, RoutedEventArgs e) => ExportHelper.Excel(this, BuildReport);
    private void OnExportPdf(object sender, RoutedEventArgs e) => ExportHelper.Pdf(this, BuildReport);
    public void Print() => ExportHelper.Pdf(this, BuildReport);

    private sealed class BillView
    {
        public string VoucherId { get; init; } = "";
        public string PartyName { get; init; } = "";
        public string CompanyName { get; init; } = "";
        public string BillDateText { get; init; } = "";
        public string BillNo { get; init; } = "";
        public decimal Amount { get; init; }
        public decimal Settled { get; init; }
        public decimal Discount { get; init; }
        public decimal Outstanding { get; init; }
        public int DaysPending { get; init; }
        public string StatusText { get; init; } = "";

        public string AmountText => Money.Format(Amount);
        public string SettledText => Settled > 0m ? Money.Format(Settled) : "-";
        public string DiscountText => Discount > 0m ? Money.Format(Discount) : "-";
        public string OutstandingText => Money.Format(Outstanding);
    }
}
