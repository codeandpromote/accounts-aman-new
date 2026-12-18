using System.Windows;
using System.Windows.Controls;
using Accounting.Core.Engine;
using Accounting.Reports;

namespace Accounting.Desktop.Views;

/// <summary>
/// The traditional daily cash sheet (section 19). Two sides, opening carried in,
/// closing carried out. Only cash postings appear here: a bank entry must never
/// show up in the rokad, which is the mistake the old spreadsheets made.
/// </summary>
public partial class RokadPage : UserControl, IRefreshablePage, IPrintablePage
{
    private bool _loading = true;

    public RokadPage()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            if (_loading)
            {
                DayPicker.SelectedDate = AppSession.Current.Today.ToDateTime(TimeOnly.MinValue);
                _loading = false;
            }
            Refresh();
        };
    }

    private AppSession Session => AppSession.Current;

    public void Refresh()
    {
        if (!AppSession.IsOpen || _loading) return;

        var companyId = Session.ActiveCompanyId;
        if (companyId is null)
        {
            SubtitleText.Text = "Select a single company: the rokad is a per-company cash sheet.";
            JamaGrid.ItemsSource = NaamGrid.ItemsSource = null;
            OpeningText.Text = JamaText.Text = NaamText.Text = ClosingText.Text = "-";
            return;
        }

        var date = DateOnly.FromDateTime(DayPicker.SelectedDate ?? DateTime.Today);
        var rokad = Session.Reporting.GetRokad(companyId, date);

        JamaGrid.ItemsSource = rokad.Jama.Select(l => new
        {
            l.Particulars, l.VoucherNo, AmountText = Money.Format(l.Receipt)
        }).ToList();

        NaamGrid.ItemsSource = rokad.Naam.Select(l => new
        {
            l.Particulars, l.VoucherNo, AmountText = Money.Format(l.Payment)
        }).ToList();

        SubtitleText.Text = $"{Session.ActiveCompany?.Name}  ·  {date:dddd, dd MMMM yyyy}" +
                            (Session.DayEnd.IsClosed(date) ? "  ·  DAY CLOSED" : "");

        OpeningText.Text = Money.Format(rokad.Opening);
        JamaText.Text = Money.Format(rokad.TotalJama);
        NaamText.Text = Money.Format(rokad.TotalNaam);
        ClosingText.Text = Money.Format(rokad.Closing);
    }

    private void OnFilterChanged(object sender, SelectionChangedEventArgs e) => Refresh();

    private void OnPreviousDay(object sender, RoutedEventArgs e) => Shift(-1);
    private void OnNextDay(object sender, RoutedEventArgs e) => Shift(1);

    private void Shift(int days)
    {
        var current = DayPicker.SelectedDate ?? DateTime.Today;
        DayPicker.SelectedDate = current.AddDays(days);
    }

    private void OnToday(object sender, RoutedEventArgs e) =>
        DayPicker.SelectedDate = Session.Today.ToDateTime(TimeOnly.MinValue);

    private ReportTable BuildReport()
    {
        var companyId = Session.ActiveCompanyId
            ?? throw new InvalidOperationException("Select a company first.");
        return Session.Reports.DailyRokad(
            companyId, DateOnly.FromDateTime(DayPicker.SelectedDate ?? DateTime.Today));
    }

    private void OnExportExcel(object sender, RoutedEventArgs e) => ExportHelper.Excel(this, BuildReport);
    private void OnExportPdf(object sender, RoutedEventArgs e) => ExportHelper.Pdf(this, BuildReport);
    public void Print() => ExportHelper.Pdf(this, BuildReport);
}
