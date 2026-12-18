using Accounting.Core.Domain;

namespace Accounting.Core.Services;

public sealed class BookLine
{
    public DateOnly Date { get; init; }
    public string VoucherId { get; init; } = "";
    public string VoucherNo { get; init; } = "";
    public VoucherType Type { get; init; }
    public string Particulars { get; init; } = "";
    public string PartyName { get; init; } = "";
    public string LedgerName { get; init; } = "";
    public decimal Receipt { get; init; }
    public decimal Payment { get; init; }
    public string Narration { get; init; } = "";
    public decimal Balance { get; init; }
}

public sealed class BookResult
{
    public decimal Opening { get; init; }
    public IReadOnlyList<BookLine> Lines { get; init; } = Array.Empty<BookLine>();
    public decimal TotalReceipts { get; init; }
    public decimal TotalPayments { get; init; }
    public decimal Closing { get; init; }
}

public sealed class RokadResult
{
    public DateOnly Date { get; init; }
    public decimal Opening { get; init; }
    public IReadOnlyList<BookLine> Jama { get; init; } = Array.Empty<BookLine>();
    public IReadOnlyList<BookLine> Naam { get; init; } = Array.Empty<BookLine>();
    public decimal TotalJama { get; init; }
    public decimal TotalNaam { get; init; }
    public decimal Closing { get; init; }

    /// <summary>Opening plus receipts, the figure printed at the foot of the JAMA side.</summary>
    public decimal JamaSideTotal => Opening + TotalJama;
}

public sealed class DayBookLine
{
    public DateOnly Date { get; init; }
    public string VoucherId { get; init; } = "";
    public string VoucherNo { get; init; } = "";
    public VoucherType Type { get; init; }
    public string CompanyId { get; init; } = "";
    public string CompanyName { get; init; } = "";
    public string Particulars { get; init; } = "";
    public string PartyName { get; init; } = "";
    public string Mode { get; init; } = "";
    public decimal Debit { get; init; }
    public decimal Credit { get; init; }
    public string Narration { get; init; } = "";
}

public sealed class PartyLedgerLine
{
    public DateOnly Date { get; init; }
    public string VoucherId { get; init; } = "";
    public string VoucherNo { get; init; } = "";
    public VoucherType Type { get; init; }
    public string CompanyId { get; init; } = "";
    public string CompanyName { get; init; } = "";
    public string Particulars { get; init; } = "";
    public decimal Debit { get; init; }
    public decimal Credit { get; init; }
    public string Narration { get; init; } = "";
    public decimal Balance { get; init; }
}

public sealed class PartyLedgerResult
{
    public Party? Party { get; init; }
    public decimal Opening { get; init; }
    public IReadOnlyList<PartyLedgerLine> Lines { get; init; } = Array.Empty<PartyLedgerLine>();
    public decimal TotalDebit { get; init; }
    public decimal TotalCredit { get; init; }
    public decimal Closing { get; init; }
    public IReadOnlyList<BillOutstanding> PendingBills { get; init; } = Array.Empty<BillOutstanding>();
}

public sealed class OutstandingRow
{
    public string PartyId { get; init; } = "";
    public string PartyName { get; init; } = "";
    public string CompanyId { get; init; } = "";
    public string CompanyName { get; init; } = "";
    public decimal Opening { get; init; }
    public decimal TotalBilled { get; init; }
    public decimal TotalSettled { get; init; }
    public decimal DiscountAllowed { get; init; }
    public decimal Closing { get; init; }
    public int PendingBillCount { get; init; }
    public int OldestDaysPending { get; init; }
}

public sealed class TrendPoint
{
    public DateOnly Date { get; init; }
    public decimal Inflow { get; init; }
    public decimal Outflow { get; init; }
    public decimal Sales { get; init; }
    public decimal MoneyReceived { get; init; }
}

public sealed class DashboardSnapshot
{
    public DateOnly AsOn { get; init; }
    public decimal CashInHand { get; init; }
    public decimal BankBalance { get; init; }
    public decimal TotalLiquidity { get; init; }
    public decimal TodayInflow { get; init; }
    public decimal TodayOutflow { get; init; }
    public decimal TodayNet { get; init; }
    public decimal TodaySales { get; init; }
    public decimal TodayMoneyReceived { get; init; }
    public decimal SundryDebtors { get; init; }
    public decimal SundryCreditors { get; init; }
    public decimal DiscountAllowed { get; init; }
    public IReadOnlyList<TrendPoint> LastSevenDays { get; init; } = Array.Empty<TrendPoint>();
}

public sealed class CompanySummaryRow
{
    public string CompanyId { get; init; } = "";
    public string CompanyName { get; init; } = "";
    public string CompanyCode { get; init; } = "";
    public decimal Cash { get; init; }
    public decimal Bank { get; init; }
    public decimal Sales { get; init; }
    public decimal Purchases { get; init; }
    public decimal Debtors { get; init; }
    public decimal Creditors { get; init; }
    public decimal DiscountAllowed { get; init; }
    public decimal DiscountReceived { get; init; }

    public decimal Liquidity => Cash + Bank;
}

public sealed class TrialBalanceLine
{
    public string LedgerId { get; init; } = "";
    public string LedgerName { get; init; } = "";
    public LedgerGroup Group { get; init; }
    public decimal Debit { get; init; }
    public decimal Credit { get; init; }
}

public sealed class TrialBalanceResult
{
    public DateOnly AsOn { get; init; }
    public IReadOnlyList<TrialBalanceLine> Lines { get; init; } = Array.Empty<TrialBalanceLine>();
    public decimal TotalDebit { get; init; }
    public decimal TotalCredit { get; init; }

    /// <summary>If this is ever false the books are broken and release is blocked.</summary>
    public bool IsBalanced => TotalDebit == TotalCredit;
    public decimal Difference => Math.Abs(TotalDebit - TotalCredit);
}
