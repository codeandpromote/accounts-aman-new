using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Core.Services;

namespace Accounting.Desktop.Views;

public partial class DashboardPage : UserControl, IRefreshablePage
{
    public DashboardPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    private AppSession Session => AppSession.Current;

    public void Refresh()
    {
        if (!AppSession.IsOpen) return;

        var today = Session.Today;
        var snapshot = Session.Reporting.GetDashboard(Session.ActiveCompanyId, today);

        SubtitleText.Text =
            (Session.ActiveCompany?.Name ?? "All companies, consolidated") +
            "  ·  as on " + today.ToString("dd MMMM yyyy");

        BuildCards(snapshot);
        DrawTrend(snapshot.LastSevenDays);
        LoadCompanyGrid(today);
        LoadRecent(today);
    }

    // =====================================================================
    // Summary cards
    // =====================================================================
    private void BuildCards(DashboardSnapshot snapshot)
    {
        CardPanel.Children.Clear();

        AddCard("Total Cash in Hand", snapshot.CashInHand, Positive);
        AddCard("Total Bank Balance", snapshot.BankBalance, Positive);
        AddCard("Total Liquidity", snapshot.TotalLiquidity, Navy, emphasise: true);
        AddCard("Today's Cash Inflow", snapshot.TodayInflow, Positive);
        AddCard("Today's Cash Outflow", snapshot.TodayOutflow, Negative);
        AddCard("Today's Sales", snapshot.TodaySales, Navy);
        AddCard("Today's Money Received", snapshot.TodayMoneyReceived, Positive);
        AddCard("Total Sundry Debtors", snapshot.SundryDebtors, Navy);
        AddCard("Total Sundry Creditors", snapshot.SundryCreditors, Negative);
        AddCard("Total Discount Allowed", snapshot.DiscountAllowed, Warning);
    }

    private Brush Positive => (Brush)FindResource("Positive");
    private Brush Negative => (Brush)FindResource("Negative");
    private Brush Navy => (Brush)FindResource("Navy");
    private Brush Warning => (Brush)FindResource("Warning");

    private void AddCard(string label, decimal value, Brush accent, bool emphasise = false)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock
        {
            Text = label.ToUpperInvariant(),
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)FindResource("TextMuted"),
            TextWrapping = TextWrapping.Wrap
        });
        panel.Children.Add(new TextBlock
        {
            Text = Money.FormatWithRupee(value),
            FontFamily = new FontFamily("Consolas"),
            FontSize = emphasise ? 19 : 16,
            FontWeight = FontWeights.Bold,
            Foreground = accent,
            Margin = new Thickness(0, 5, 0, 0)
        });

        var card = new Border
        {
            Style = (Style)FindResource("StatCard"),
            Child = panel
        };
        if (emphasise)
        {
            card.BorderBrush = accent;
            card.BorderThickness = new Thickness(1.5);
        }
        CardPanel.Children.Add(card);
    }

    // =====================================================================
    // Seven-day chart, drawn directly so the application carries no chart library
    // =====================================================================
    private void DrawTrend(IReadOnlyList<TrendPoint> points)
    {
        TrendCanvas.Children.Clear();
        if (points.Count == 0) return;

        var width = Math.Max(TrendCanvas.ActualWidth, 420);
        const double height = 180;
        const double axisHeight = 22;
        var plotHeight = height - axisHeight;

        var peak = points.Max(p => Math.Max(p.Inflow, p.Outflow));
        if (peak <= 0m) peak = 1m;

        var slotWidth = width / points.Count;
        var barWidth = Math.Max(7, slotWidth / 3.4);

        // Baseline
        TrendCanvas.Children.Add(new Line
        {
            X1 = 0, Y1 = plotHeight, X2 = width, Y2 = plotHeight,
            Stroke = (Brush)FindResource("Border"), StrokeThickness = 1
        });

        for (var i = 0; i < points.Count; i++)
        {
            var point = points[i];
            var centre = i * slotWidth + slotWidth / 2;

            AddBar(centre - barWidth - 1, point.Inflow, peak, plotHeight, barWidth, Positive);
            AddBar(centre + 1, point.Outflow, peak, plotHeight, barWidth, Negative);

            var label = new TextBlock
            {
                Text = point.Date.ToString("dd/MM"),
                FontSize = 9.5,
                Foreground = (Brush)FindResource("TextMuted")
            };
            Canvas.SetLeft(label, centre - 15);
            Canvas.SetTop(label, plotHeight + 5);
            TrendCanvas.Children.Add(label);
        }
    }

    private void AddBar(double x, decimal value, decimal peak, double plotHeight,
                        double barWidth, Brush fill)
    {
        if (value <= 0m) return;

        var barHeight = (double)(value / peak) * (plotHeight - 10);
        var rectangle = new Rectangle
        {
            Width = barWidth,
            Height = Math.Max(2, barHeight),
            Fill = fill,
            RadiusX = 2,
            RadiusY = 2,
            ToolTip = Money.FormatWithRupee(value)
        };
        Canvas.SetLeft(rectangle, x);
        Canvas.SetTop(rectangle, plotHeight - rectangle.Height);
        TrendCanvas.Children.Add(rectangle);
    }

    // =====================================================================
    // Grids
    // =====================================================================
    private void LoadCompanyGrid(DateOnly today)
    {
        var start = new DateOnly(today.Year, today.Month, 1);
        CompanyGrid.ItemsSource = Session.Reporting
            .GetCompanySummary(start, today)
            .Select(row => new
            {
                row.CompanyName,
                DebtorsText = Money.Format(row.Debtors),
                CreditorsText = Money.Format(row.Creditors),
                LiquidityText = Money.Format(row.Liquidity)
            })
            .ToList();
    }

    private void LoadRecent(DateOnly today)
    {
        var vouchers = Session.Store.GetVouchers(new Core.Abstractions.VoucherQuery
        {
            CompanyId = Session.ActiveCompanyId,
            From = today.AddDays(-30),
            To = today,
            Limit = 60
        });

        RecentGrid.ItemsSource = vouchers
            .OrderByDescending(v => v.Date).ThenByDescending(v => v.VoucherNo)
            .Select(v => new RecentRow
            {
                VoucherId = v.Id,
                DateText = v.Date.ToString("dd-MM-yyyy"),
                VoucherNo = v.VoucherNo,
                Type = v.Type.ToString(),
                CompanyName = Session.Store.GetCompany(v.CompanyId)?.Name ?? "",
                PartyName = v.PartyId is null ? "" : Session.Store.GetParty(v.PartyId)?.Name ?? "",
                Mode = v.Postings
                    .Select(p => Session.Store.GetLedger(p.LedgerId))
                    .FirstOrDefault(l => l is not null && l.IsCashOrBank)?.Name ?? "Credit",
                AmountText = Money.Format(v.TotalDebit)
            })
            .ToList();
    }

    private void OnRecentOpen(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (RecentGrid.SelectedItem is not RecentRow row) return;
        var voucher = Session.Store.GetVoucher(row.VoucherId);
        if (voucher is null) return;

        if (Window.GetWindow(this) is MainWindow main)
            main.OpenVoucher(voucher.Type, voucher.Id);
    }

    private void OnQuickVoucher(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        if (!Enum.TryParse<VoucherType>(tag, out var type)) return;
        if (Window.GetWindow(this) is MainWindow main) main.OpenVoucher(type);
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();

    private sealed class RecentRow
    {
        public string VoucherId { get; init; } = "";
        public string DateText { get; init; } = "";
        public string VoucherNo { get; init; } = "";
        public string Type { get; init; } = "";
        public string CompanyName { get; init; } = "";
        public string PartyName { get; init; } = "";
        public string Mode { get; init; } = "";
        public string AmountText { get; init; } = "";
    }
}
