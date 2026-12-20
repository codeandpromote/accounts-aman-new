using Accounting.Core.Abstractions;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Core.Services;

namespace Accounting.Reports;

/// <summary>
/// Builds the fourteen reports listed in section 21. Each one reads from
/// <see cref="ReportingService"/>, so the printed report, the spreadsheet and
/// the screen all show the same figures from the same ledger.
/// </summary>
public sealed class ReportBuilder
{
    private readonly IAccountingStore _store;
    private readonly ReportingService _reporting;
    private readonly AccountingEngine _engine;

    public ReportBuilder(IAccountingStore store, ReportingService reporting, AccountingEngine engine)
    {
        _store = store;
        _reporting = reporting;
        _engine = engine;
    }

    private string CompanyName(string? companyId) =>
        companyId is null ? "All Companies (Group)" : _store.GetCompany(companyId)?.Name ?? "";

    private static string Period(DateOnly from, DateOnly to) =>
        from == to ? from.ToString("dd-MM-yyyy") : $"{from:dd-MM-yyyy} to {to:dd-MM-yyyy}";

    private static string M(decimal value) => Money.Format(value);
    private static string D(DateOnly date) => date.ToString("dd-MM-yyyy");

    // 1. Cash Book ---------------------------------------------------------
    public ReportTable CashBook(string companyId, DateOnly from, DateOnly to)
    {
        var book = _reporting.GetCashBook(companyId, from, to);
        var table = new ReportTable
        {
            Title = "Cash Book",
            CompanyName = CompanyName(companyId),
            Subtitle = Period(from, to),
            Landscape = true
        };

        table.Column("Date", 60).Column("Vch No", 60).Column("Type", 50)
             .Column("Particulars", 150).Column("Party", 120)
             .Column("Receipt", 70, ReportAlign.Right, money: true)
             .Column("Payment", 70, ReportAlign.Right, money: true)
             .Column("Balance", 75, ReportAlign.Right, money: true)
             .Column("Narration", 140);

        table.AddSummary("Opening Cash Balance", book.Opening);
        table.Row("", "", "", "Opening Balance b/f", "", "", "", M(book.Opening), "");

        foreach (var line in book.Lines)
            table.Row(D(line.Date), line.VoucherNo, line.Type.ToString(),
                      line.Particulars, line.PartyName,
                      line.Receipt > 0 ? M(line.Receipt) : "-",
                      line.Payment > 0 ? M(line.Payment) : "-",
                      M(line.Balance), line.Narration);

        table.TotalRow("", "", "", "Total", "",
                       M(book.TotalReceipts), M(book.TotalPayments), M(book.Closing), "");

        table.AddSummary("Total Receipts", book.TotalReceipts)
             .AddSummary("Total Payments", book.TotalPayments)
             .AddSummary("Closing Cash Balance", book.Closing);
        return table;
    }

    // 2. Bank Book ---------------------------------------------------------
    public ReportTable BankBook(string companyId, DateOnly from, DateOnly to, string? bankLedgerId = null)
    {
        var book = _reporting.GetBankBook(companyId, from, to, bankLedgerId);
        var bankName = bankLedgerId is null
            ? "All Bank Accounts"
            : _store.GetLedger(bankLedgerId)?.Name ?? "Bank";

        var table = new ReportTable
        {
            Title = "Bank Book",
            CompanyName = CompanyName(companyId),
            Subtitle = $"{bankName} | {Period(from, to)}",
            Landscape = true
        };

        table.Column("Date", 60).Column("Vch No", 60).Column("Type", 50)
             .Column("Particulars", 150).Column("Party", 120)
             .Column("Deposit", 70, ReportAlign.Right, money: true)
             .Column("Withdrawal", 70, ReportAlign.Right, money: true)
             .Column("Balance", 75, ReportAlign.Right, money: true)
             .Column("Narration", 140);

        table.AddSummary("Opening Bank Balance", book.Opening);
        table.Row("", "", "", "Opening Balance b/f", "", "", "", M(book.Opening), "");

        foreach (var line in book.Lines)
            table.Row(D(line.Date), line.VoucherNo, line.Type.ToString(),
                      line.Particulars, line.PartyName,
                      line.Receipt > 0 ? M(line.Receipt) : "-",
                      line.Payment > 0 ? M(line.Payment) : "-",
                      M(line.Balance), line.Narration);

        table.TotalRow("", "", "", "Total", "",
                       M(book.TotalReceipts), M(book.TotalPayments), M(book.Closing), "");

        table.AddSummary("Total Deposits", book.TotalReceipts)
             .AddSummary("Total Withdrawals", book.TotalPayments)
             .AddSummary("Closing Bank Balance", book.Closing);
        return table;
    }

    // 3. Day Book ----------------------------------------------------------
    public ReportTable DayBook(string? companyId, DateOnly from, DateOnly to,
                               VoucherType? type = null, string? partyId = null,
                               bool detailed = true)
    {
        // What is printed matches what the operator was looking at.
        var lines = detailed
            ? _reporting.GetDayBook(companyId, from, to, type, partyId)
            : _reporting.GetDayBookSummary(companyId, from, to, type, partyId);
        var table = new ReportTable
        {
            Title = "Day Book",
            CompanyName = CompanyName(companyId),
            Subtitle = Period(from, to) + (type is null ? "" : $" | {type} vouchers only")
                       + (detailed ? " | ledger-wise detail" : " | one line per voucher"),
            Landscape = true
        };

        table.Column("Date", 58).Column("Vch No", 58).Column("Type", 52)
             .Column("Company", 95).Column("Particulars", 130).Column("Party", 110)
             .Column("Mode", 60)
             .Column(detailed ? "Debit" : "Amount", 70, ReportAlign.Right, money: true);
        if (detailed) table.Column("Credit", 70, ReportAlign.Right, money: true);
        table.Column("Narration", 120);

        foreach (var line in lines)
        {
            var cells = new List<string>
            {
                D(line.Date), line.VoucherNo, line.Type.ToString(),
                line.CompanyName, line.Particulars, line.PartyName, line.Mode,
                line.Debit > 0 ? M(line.Debit) : "-"
            };
            if (detailed) cells.Add(line.Credit > 0 ? M(line.Credit) : "-");
            cells.Add(line.Narration);
            table.Rows.Add(new ReportRow { Cells = cells });
        }

        var totals = new List<string> { "", "", "", "", "Total", "", "",
                                        M(lines.Sum(l => l.Debit)) };
        if (detailed) totals.Add(M(lines.Sum(l => l.Credit)));
        totals.Add("");
        table.Rows.Add(new ReportRow { Cells = totals, IsTotal = true });

        table.AddSummary("Vouchers", lines.Select(l => l.VoucherId).Distinct().Count().ToString());
        return table;
    }

    // 4, 5, 6. Registers ---------------------------------------------------
    public ReportTable SalesRegister(string? companyId, DateOnly from, DateOnly to) =>
        VoucherRegister(companyId, from, to, VoucherType.Sales, "Sales Register");

    public ReportTable ReceiptRegister(string? companyId, DateOnly from, DateOnly to) =>
        VoucherRegister(companyId, from, to, VoucherType.Receipt, "Money Received Register");

    public ReportTable PaymentRegister(string? companyId, DateOnly from, DateOnly to) =>
        VoucherRegister(companyId, from, to, VoucherType.Payment, "Payment Register");

    public ReportTable PurchaseRegister(string? companyId, DateOnly from, DateOnly to) =>
        VoucherRegister(companyId, from, to, VoucherType.Purchase, "Purchase Register");

    private ReportTable VoucherRegister(string? companyId, DateOnly from, DateOnly to,
                                        VoucherType type, string title)
    {
        var vouchers = _store.GetVouchers(new VoucherQuery
        {
            CompanyId = companyId, From = from, To = to, Type = type
        });

        var table = new ReportTable
        {
            Title = title,
            CompanyName = CompanyName(companyId),
            Subtitle = Period(from, to),
            Landscape = true
        };

        table.Column("Date", 62).Column("Vch No", 70).Column("Company", 110)
             .Column("Party", 150).Column("Mode", 70)
             .Column("Amount", 85, ReportAlign.Right, money: true)
             .Column("Narration", 190);

        decimal total = 0m;
        foreach (var voucher in vouchers)
        {
            var amount = voucher.TotalDebit;
            total += amount;
            var party = voucher.PartyId is null ? "" : _store.GetParty(voucher.PartyId)?.Name ?? "";
            var mode = voucher.Postings
                .Select(p => _store.GetLedger(p.LedgerId))
                .FirstOrDefault(l => l is not null && l.IsCashOrBank)?.Name ?? "Credit";

            table.Row(D(voucher.Date), voucher.VoucherNo,
                      _store.GetCompany(voucher.CompanyId)?.Name ?? "",
                      party, mode, M(amount), voucher.Narration);
        }

        table.TotalRow("", "", "", $"{vouchers.Count} vouchers", "Total", M(total), "");
        table.AddSummary("Total " + type, total);
        return table;
    }

    // 7. Party Ledger ------------------------------------------------------
    public ReportTable PartyLedger(string partyId, string? companyId, DateOnly from, DateOnly to)
    {
        var ledger = _reporting.GetPartyLedger(partyId, companyId, from, to);
        var table = new ReportTable
        {
            Title = "Party Ledger - " + (ledger.Party?.Name ?? ""),
            CompanyName = CompanyName(companyId),
            Subtitle = Period(from, to),
            Landscape = true
        };

        table.Column("Date", 62).Column("Vch No", 65).Column("Type", 55);
        if (companyId is null) table.Column("Company", 110);
        table.Column("Particulars", 170)
             .Column("Debit", 80, ReportAlign.Right, money: true)
             .Column("Credit", 80, ReportAlign.Right, money: true)
             .Column("Balance", 90, ReportAlign.Right)
             .Column("Narration", 150);

        var opening = new List<string> { "", "", "" };
        if (companyId is null) opening.Add("");
        opening.AddRange(new[] { "Opening Balance", "", "", Money.FormatDrCr(ledger.Opening), "" });
        table.Rows.Add(new ReportRow { Cells = opening });

        foreach (var line in ledger.Lines)
        {
            var cells = new List<string> { D(line.Date), line.VoucherNo, line.Type.ToString() };
            if (companyId is null) cells.Add(line.CompanyName);
            cells.AddRange(new[]
            {
                line.Particulars,
                line.Debit > 0 ? M(line.Debit) : "-",
                line.Credit > 0 ? M(line.Credit) : "-",
                Money.FormatDrCr(line.Balance),
                line.Narration
            });
            table.Rows.Add(new ReportRow { Cells = cells });
        }

        var totals = new List<string> { "", "", "" };
        if (companyId is null) totals.Add("");
        totals.AddRange(new[]
        {
            "Closing Balance", M(ledger.TotalDebit), M(ledger.TotalCredit),
            Money.FormatDrCr(ledger.Closing), ""
        });
        table.Rows.Add(new ReportRow { Cells = totals, IsTotal = true });

        table.AddSummary("Opening Balance", Money.FormatDrCr(ledger.Opening))
             .AddSummary("Closing Balance", Money.FormatDrCr(ledger.Closing))
             .AddSummary("Pending Bills", ledger.PendingBills.Count.ToString());
        return table;
    }

    // 8. Bill-Wise Outstanding --------------------------------------------
    public ReportTable BillWiseOutstanding(string companyId, DateOnly asOn,
                                           BillKind kind = BillKind.Receivable,
                                           string? partyId = null)
    {
        var table = new ReportTable
        {
            Title = kind == BillKind.Receivable
                ? "Bill-Wise Outstanding (Receivable)"
                : "Bill-Wise Outstanding (Payable)",
            CompanyName = CompanyName(companyId),
            Subtitle = "As on " + D(asOn),
            Landscape = true
        };

        table.Column("Party", 150).Column("Bill Date", 65).Column("Bill No", 80)
             .Column("Due Date", 65)
             .Column("Bill Amount", 85, ReportAlign.Right, money: true)
             .Column("Received", 80, ReportAlign.Right, money: true)
             .Column("Discount", 75, ReportAlign.Right, money: true)
             .Column("Outstanding", 85, ReportAlign.Right, money: true)
             .Column("Days", 45, ReportAlign.Right)
             .Column("Status", 75);

        decimal billed = 0m, settled = 0m, discount = 0m, outstanding = 0m;
        var links = _store.GetPartyLinks(companyId, partyId);

        foreach (var link in links.OrderBy(l => _store.GetParty(l.PartyId)?.Name))
        {
            var party = _store.GetParty(link.PartyId);
            if (party is null) continue;

            var bills = _engine.GetPartyBills(companyId, link.PartyId, kind, asOn, onlyPending: false)
                               .Where(b => b.Outstanding > 0m).ToList();
            if (bills.Count == 0) continue;

            foreach (var bill in bills)
            {
                billed += bill.Bill.Amount;
                settled += bill.Settled;
                discount += bill.DiscountGiven;
                outstanding += bill.Outstanding;

                table.Row(party.Name, D(bill.Bill.BillDate), bill.Bill.BillNo,
                          bill.Bill.DueDate is null ? "-" : D(bill.Bill.DueDate.Value),
                          M(bill.Bill.Amount),
                          bill.Settled > 0 ? M(bill.Settled) : "-",
                          bill.DiscountGiven > 0 ? M(bill.DiscountGiven) : "-",
                          M(bill.Outstanding),
                          bill.DaysPending.ToString(),
                          Describe(bill.Status));
            }
        }

        table.TotalRow("Total", "", "", "", M(billed), M(settled), M(discount),
                       M(outstanding), "", "");

        table.AddSummary("Total Billed", billed)
             .AddSummary("Total Received", settled)
             .AddSummary("Discount Allowed", discount)
             .AddSummary("Total Outstanding", outstanding);
        return table;
    }

    private static string Describe(BillStatus status) => status switch
    {
        BillStatus.FullyPaid => "Fully Paid",
        BillStatus.PartiallyPaid => "Partly Paid",
        _ => "Unpaid"
    };

    // 9. Sundry Debtors / Creditors ---------------------------------------
    public ReportTable SundryLedgerSummary(string? companyId, BillKind kind, DateOnly asOn)
    {
        var rows = _reporting.GetOutstandingSummary(companyId, kind, asOn);
        var table = new ReportTable
        {
            Title = kind == BillKind.Receivable ? "Sundry Debtors" : "Sundry Creditors",
            CompanyName = CompanyName(companyId),
            Subtitle = "As on " + D(asOn),
            Landscape = true
        };

        table.Column("Party", 170).Column("Company", 130)
             .Column("Opening", 85, ReportAlign.Right, money: true)
             .Column("Total Billed", 90, ReportAlign.Right, money: true)
             .Column("Received", 85, ReportAlign.Right, money: true)
             .Column("Discount", 80, ReportAlign.Right, money: true)
             .Column("Closing", 90, ReportAlign.Right, money: true)
             .Column("Bills", 45, ReportAlign.Right)
             .Column("Oldest", 50, ReportAlign.Right);

        foreach (var row in rows)
            table.Row(row.PartyName, row.CompanyName, M(row.Opening), M(row.TotalBilled),
                      M(row.TotalSettled), M(row.DiscountAllowed), M(row.Closing),
                      row.PendingBillCount.ToString(),
                      row.OldestDaysPending > 0 ? row.OldestDaysPending + "d" : "-");

        table.TotalRow("Total", $"{rows.Count} parties", M(rows.Sum(r => r.Opening)),
                       M(rows.Sum(r => r.TotalBilled)), M(rows.Sum(r => r.TotalSettled)),
                       M(rows.Sum(r => r.DiscountAllowed)), M(rows.Sum(r => r.Closing)),
                       rows.Sum(r => r.PendingBillCount).ToString(), "");

        table.AddSummary(kind == BillKind.Receivable ? "Total Receivable" : "Total Payable",
                         rows.Sum(r => r.Closing));
        return table;
    }

    // 10. Discount Allowed -------------------------------------------------
    public ReportTable DiscountAllowed(string? companyId, DateOnly from, DateOnly to)
    {
        var table = new ReportTable
        {
            Title = "Discount Allowed",
            CompanyName = CompanyName(companyId),
            Subtitle = Period(from, to),
            Landscape = true
        };

        table.Column("Date", 65).Column("Vch No", 70).Column("Company", 120)
             .Column("Party", 160).Column("Type", 65)
             .Column("Discount", 90, ReportAlign.Right, money: true)
             .Column("Narration", 180);

        var rows = _store.GetPostingRows(new PostingQuery
        {
            CompanyId = companyId, Group = LedgerGroup.DiscountAllowed, From = from, To = to
        });

        decimal total = 0m;
        foreach (var row in rows.OrderBy(r => r.Date))
        {
            total += row.Debit;
            table.Row(D(row.Date), row.VoucherNo, row.CompanyName, row.PartyName,
                      row.Type.ToString(), M(row.Debit), row.Narration);
        }

        table.TotalRow("", "", "", $"{rows.Count} entries", "Total", M(total), "");
        table.AddSummary("Total Discount Allowed", total);
        return table;
    }

    // 11. Company Summary --------------------------------------------------
    public ReportTable CompanySummary(DateOnly from, DateOnly to)
    {
        var rows = _reporting.GetCompanySummary(from, to);
        var table = new ReportTable
        {
            Title = "Company-Wise Summary",
            CompanyName = "All Companies",
            Subtitle = Period(from, to),
            Landscape = true
        };

        table.Column("Company", 170)
             .Column("Cash", 90, ReportAlign.Right, money: true)
             .Column("Bank", 90, ReportAlign.Right, money: true)
             .Column("Liquidity", 95, ReportAlign.Right, money: true)
             .Column("Sales", 90, ReportAlign.Right, money: true)
             .Column("Purchases", 90, ReportAlign.Right, money: true)
             .Column("Debtors", 90, ReportAlign.Right, money: true)
             .Column("Creditors", 90, ReportAlign.Right, money: true)
             .Column("Disc. Allowed", 85, ReportAlign.Right, money: true);

        foreach (var row in rows)
            table.Row(row.CompanyName, M(row.Cash), M(row.Bank), M(row.Liquidity),
                      M(row.Sales), M(row.Purchases), M(row.Debtors), M(row.Creditors),
                      M(row.DiscountAllowed));

        table.TotalRow("Group Total", M(rows.Sum(r => r.Cash)), M(rows.Sum(r => r.Bank)),
                       M(rows.Sum(r => r.Liquidity)), M(rows.Sum(r => r.Sales)),
                       M(rows.Sum(r => r.Purchases)), M(rows.Sum(r => r.Debtors)),
                       M(rows.Sum(r => r.Creditors)), M(rows.Sum(r => r.DiscountAllowed)));
        return table;
    }

    // 12. Combined Group Summary -------------------------------------------
    public ReportTable GroupSummary(DateOnly from, DateOnly to)
    {
        var rows = _reporting.GetCompanySummary(from, to);
        var table = new ReportTable
        {
            Title = "Combined Group Summary",
            CompanyName = "All Companies (Consolidated)",
            Subtitle = Period(from, to)
        };

        table.Column("Particulars", 230)
             .Column("Amount", 120, ReportAlign.Right, money: true);

        table.SectionRow("Liquidity");
        table.Row("Total Cash in Hand", M(rows.Sum(r => r.Cash)));
        table.Row("Total Bank Balance", M(rows.Sum(r => r.Bank)));
        table.TotalRow("Total Liquidity", M(rows.Sum(r => r.Liquidity)));

        table.SectionRow("Trading");
        table.Row("Total Sales", M(rows.Sum(r => r.Sales)));
        table.Row("Total Purchases", M(rows.Sum(r => r.Purchases)));

        table.SectionRow("Outstanding");
        table.Row("Total Sundry Debtors", M(rows.Sum(r => r.Debtors)));
        table.Row("Total Sundry Creditors", M(rows.Sum(r => r.Creditors)));

        table.SectionRow("Discount");
        table.Row("Discount Allowed", M(rows.Sum(r => r.DiscountAllowed)));
        table.Row("Discount Received", M(rows.Sum(r => r.DiscountReceived)));

        table.SectionRow("By Company");
        foreach (var row in rows)
            table.Row($"{row.CompanyName} - liquidity", M(row.Liquidity));

        // Section 20: a consolidated figure must never hide which company it came
        // from, so the per-company breakdown is printed with the group total.
        table.AddSummary("Companies Consolidated", rows.Count.ToString());
        return table;
    }

    // 13. Daily Rokad ------------------------------------------------------
    /// <summary>
    /// The traditional two-sided daily cash sheet (section 19). JAMA on the left,
    /// NAAM on the right, opening carried in and closing carried out.
    /// </summary>
    public ReportTable DailyRokad(string companyId, DateOnly date)
    {
        var rokad = _reporting.GetRokad(companyId, date);
        var table = new ReportTable
        {
            Title = "Daily Rokad (Jama / Naam)",
            CompanyName = CompanyName(companyId),
            Subtitle = D(date),
            Landscape = true
        };

        table.Column("JAMA - Particulars", 180).Column("Vch", 55)
             .Column("Receipt", 85, ReportAlign.Right, money: true)
             .Column("NAAM - Particulars", 180).Column("Vch", 55)
             .Column("Payment", 85, ReportAlign.Right, money: true);

        var jama = rokad.Jama.ToList();
        var naam = rokad.Naam.ToList();
        var lineCount = Math.Max(jama.Count, naam.Count);

        table.Row("Opening Balance b/f", "", M(rokad.Opening), "", "", "");

        for (var i = 0; i < lineCount; i++)
        {
            var left = i < jama.Count ? jama[i] : null;
            var right = i < naam.Count ? naam[i] : null;
            table.Row(
                left?.Particulars ?? "", left?.VoucherNo ?? "",
                left is null ? "" : M(left.Receipt),
                right?.Particulars ?? "", right?.VoucherNo ?? "",
                right is null ? "" : M(right.Payment));
        }

        // Both sides must foot to the same figure, which is the traditional proof
        // that the day's cash is accounted for.
        table.Row("", "", "", "Closing Balance c/f", "", M(rokad.Closing));
        table.TotalRow("Total JAMA", "", M(rokad.JamaSideTotal),
                       "Total NAAM", "", M(rokad.TotalNaam + rokad.Closing));

        table.AddSummary("Opening Cash", rokad.Opening)
             .AddSummary("Total Receipts (Jama)", rokad.TotalJama)
             .AddSummary("Total Payments (Naam)", rokad.TotalNaam)
             .AddSummary("Closing Cash", rokad.Closing);
        return table;
    }

    // 14. Daily Closing Report ---------------------------------------------
    public ReportTable DailyClosing(DateOnly date)
    {
        var table = new ReportTable
        {
            Title = "Daily Closing Report",
            CompanyName = "All Companies",
            Subtitle = D(date),
            Landscape = true
        };

        table.Column("Company", 160)
             .Column("Opening Cash", 90, ReportAlign.Right, money: true)
             .Column("Receipts", 85, ReportAlign.Right, money: true)
             .Column("Payments", 85, ReportAlign.Right, money: true)
             .Column("Closing Cash", 90, ReportAlign.Right, money: true)
             .Column("Closing Bank", 90, ReportAlign.Right, money: true)
             .Column("Sales", 85, ReportAlign.Right, money: true)
             .Column("Outstanding", 90, ReportAlign.Right, money: true);

        decimal totalClosingCash = 0m, totalClosingBank = 0m;

        foreach (var company in _store.GetCompanies())
        {
            var cash = _reporting.GetCashBook(company.Id, date, date);
            var bank = _reporting.GetBankBook(company.Id, date, date);
            var summary = _reporting.GetCompanySummary(date, date)
                .First(s => s.CompanyId == company.Id);
            var debtors = _reporting.GetOutstandingSummary(company.Id, BillKind.Receivable, date);

            totalClosingCash += cash.Closing;
            totalClosingBank += bank.Closing;

            table.Row(company.Name, M(cash.Opening), M(cash.TotalReceipts),
                      M(cash.TotalPayments), M(cash.Closing), M(bank.Closing),
                      M(summary.Sales), M(debtors.Sum(d => d.Closing)));
        }

        table.TotalRow("Group Total", "", "", "", M(totalClosingCash), M(totalClosingBank), "", "");

        // The trial balance is printed on the daily closing so a books-out-of-balance
        // condition is caught the day it happens, not at year end.
        table.SectionRow("Trial Balance Check");
        foreach (var company in _store.GetCompanies())
        {
            var trial = _reporting.GetTrialBalance(company.Id, date);
            table.Row(company.Name, M(trial.TotalDebit), M(trial.TotalCredit), "",
                      trial.IsBalanced ? "BALANCED" : "OUT BY " + M(trial.Difference),
                      "", "", "");
        }

        table.AddSummary("Group Closing Cash", totalClosingCash)
             .AddSummary("Group Closing Bank", totalClosingBank)
             .AddSummary("Group Total Liquidity", totalClosingCash + totalClosingBank);
        return table;
    }

    // Trial Balance --------------------------------------------------------
    public ReportTable TrialBalance(string companyId, DateOnly asOn)
    {
        var trial = _reporting.GetTrialBalance(companyId, asOn);
        var table = new ReportTable
        {
            Title = "Trial Balance",
            CompanyName = CompanyName(companyId),
            Subtitle = "As on " + D(asOn)
        };

        table.Column("Ledger", 200).Column("Group", 120)
             .Column("Debit", 100, ReportAlign.Right, money: true)
             .Column("Credit", 100, ReportAlign.Right, money: true);

        foreach (var line in trial.Lines)
            table.Row(line.LedgerName, ChartOfAccounts.DisplayName(line.Group),
                      line.Debit > 0 ? M(line.Debit) : "-",
                      line.Credit > 0 ? M(line.Credit) : "-");

        table.TotalRow("Total", "", M(trial.TotalDebit), M(trial.TotalCredit));
        table.AddSummary("Status", trial.IsBalanced
            ? "Balanced"
            : "OUT OF BALANCE by " + M(trial.Difference));
        return table;
    }

    /// <summary>Every report for one company and day, as the day-end folder needs them.</summary>
    public IReadOnlyList<ReportTable> DayEndSet(string companyId, DateOnly date) => new[]
    {
        DailyRokad(companyId, date),
        CashBook(companyId, date, date),
        BankBook(companyId, date, date),
        DayBook(companyId, date, date),
        SundryLedgerSummary(companyId, BillKind.Receivable, date),
        SundryLedgerSummary(companyId, BillKind.Payable, date),
        BillWiseOutstanding(companyId, date),
        TrialBalance(companyId, date)
    };
}
