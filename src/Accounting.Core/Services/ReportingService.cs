using Accounting.Core.Abstractions;
using Accounting.Core.Domain;
using Accounting.Core.Engine;

namespace Accounting.Core.Services;

/// <summary>
/// Every report in the application. All of them read postings through the same
/// store and derive their figures the same way, which is what section 23 means by
/// "do not build separate calculation logic for the dashboard, reports, party
/// ledger and cash book".
/// </summary>
public sealed class ReportingService
{
    private readonly IAccountingStore _store;
    private readonly AccountingEngine _engine;

    public ReportingService(IAccountingStore store, AccountingEngine engine)
    {
        _store = store;
        _engine = engine;
    }

    // =====================================================================
    // Cash book and bank book
    // =====================================================================
    public BookResult GetCashBook(string companyId, DateOnly from, DateOnly to) =>
        GetBook(companyId, LedgerGroup.Cash, null, from, to);

    public BookResult GetBankBook(string companyId, DateOnly from, DateOnly to,
                                  string? bankLedgerId = null) =>
        GetBook(companyId, LedgerGroup.Bank, bankLedgerId, from, to);

    /// <summary>
    /// Opening + receipts - payments = closing, with a running balance on every row.
    /// The opening is the true balance carried in from before the period, never a
    /// figure typed in by hand, so a correction to an old entry flows through.
    /// </summary>
    public BookResult GetBook(string companyId, LedgerGroup group, string? ledgerId,
                              DateOnly from, DateOnly to)
    {
        var ledgers = _store.GetLedgers(companyId, includeInactive: true)
            .Where(l => l.Group == group && (ledgerId is null || l.Id == ledgerId))
            .ToList();

        var opening = ledgers.Sum(l => l.OpeningBalance);
        var priorRows = _store.GetPostingRows(new PostingQuery
        {
            CompanyId = companyId,
            Group = ledgerId is null ? group : null,
            LedgerId = ledgerId,
            To = from.AddDays(-1)
        });
        opening = Money.Round(opening + priorRows.Sum(r => r.Signed));

        var rows = _store.GetPostingRows(new PostingQuery
        {
            CompanyId = companyId,
            Group = ledgerId is null ? group : null,
            LedgerId = ledgerId,
            From = from,
            To = to
        }).OrderBy(r => r.Date).ThenBy(r => r.VoucherNo).ToList();

        var running = opening;
        var lines = new List<BookLine>(rows.Count);
        foreach (var r in rows)
        {
            running = Money.Round(running + r.Signed);
            lines.Add(new BookLine
            {
                Date = r.Date,
                VoucherNo = r.VoucherNo,
                VoucherId = r.VoucherId,
                Type = r.Type,
                Particulars = DescribeCounterpart(r),
                PartyName = r.PartyName,
                LedgerName = r.LedgerName,
                Receipt = r.Debit,
                Payment = r.Credit,
                Narration = r.Narration,
                Balance = running
            });
        }

        return new BookResult
        {
            Opening = opening,
            Lines = lines,
            TotalReceipts = Money.Round(rows.Sum(r => r.Debit)),
            TotalPayments = Money.Round(rows.Sum(r => r.Credit)),
            Closing = running
        };
    }

    /// <summary>
    /// What the other side of the entry was. A cash book row saying only "Receipt"
    /// is useless; the operator needs to see who the money came from.
    /// </summary>
    private string DescribeCounterpart(PostingRow row)
    {
        var voucher = _store.GetVoucher(row.VoucherId);
        if (voucher is null) return row.LedgerName;

        var others = voucher.Postings
            .Where(p => p.LedgerId != row.LedgerId)
            .Select(p => _store.GetLedger(p.LedgerId)?.Name ?? "")
            .Where(n => n.Length > 0)
            .ToList();

        if (others.Count == 0) return row.LedgerName;
        if (others.Count == 1) return others[0];
        return others[0] + $" and {others.Count - 1} more";
    }

    // =====================================================================
    // Daily Rokad (JAMA / NAAM)
    // =====================================================================
    /// <summary>
    /// The traditional one-day two-sided cash statement (section 19). Only cash
    /// postings appear, so a bank transaction can never be mistaken for cash.
    /// </summary>
    public RokadResult GetRokad(string companyId, DateOnly date)
    {
        var book = GetCashBook(companyId, date, date);
        return new RokadResult
        {
            Date = date,
            Opening = book.Opening,
            Jama = book.Lines.Where(l => l.Receipt > 0m).ToList(),
            Naam = book.Lines.Where(l => l.Payment > 0m).ToList(),
            TotalJama = book.TotalReceipts,
            TotalNaam = book.TotalPayments,
            Closing = book.Closing
        };
    }

    // =====================================================================
    // Day book
    // =====================================================================
    public IReadOnlyList<DayBookLine> GetDayBook(
        string? companyId, DateOnly from, DateOnly to,
        VoucherType? type = null, string? partyId = null, string? search = null)
    {
        var vouchers = _store.GetVouchers(new VoucherQuery
        {
            CompanyId = companyId,
            From = from,
            To = to,
            Type = type,
            PartyId = partyId,
            SearchText = search
        });

        var lines = new List<DayBookLine>();
        foreach (var v in vouchers.OrderBy(v => v.Date).ThenBy(v => v.VoucherNo))
        {
            var company = _store.GetCompany(v.CompanyId);
            var party = v.PartyId is null ? null : _store.GetParty(v.PartyId);
            // Debits before credits within a voucher, as every ledger is read.
            foreach (var p in v.Postings
                         .OrderByDescending(p => p.Debit > 0m)
                         .ThenBy(p => p.LineOrder))
            {
                var ledger = _store.GetLedger(p.LedgerId);
                lines.Add(new DayBookLine
                {
                    Date = v.Date,
                    VoucherId = v.Id,
                    VoucherNo = v.VoucherNo,
                    Type = v.Type,
                    CompanyId = v.CompanyId,
                    CompanyName = company?.Name ?? "",
                    Particulars = ledger?.Name ?? "",
                    PartyName = party?.Name ?? "",
                    Mode = DescribeMode(v),
                    Debit = p.Debit,
                    Credit = p.Credit,
                    Narration = v.Narration
                });
            }
        }
        return lines;
    }

    /// <summary>
    /// One line per voucher instead of one per posting (section 16).
    ///
    /// This is how a day book is normally read: the operator wants to see what
    /// was entered today, not every debit and credit behind it. The detailed
    /// view remains available and is what the audit trail needs.
    ///
    /// Particulars names the ledgers on the far side of the party, which is what
    /// actually tells you what the voucher was for: "General Expenses", the bank
    /// the money landed in, or "Sales".
    /// </summary>
    public IReadOnlyList<DayBookLine> GetDayBookSummary(
        string? companyId, DateOnly from, DateOnly to,
        VoucherType? type = null, string? partyId = null, string? search = null)
    {
        var vouchers = _store.GetVouchers(new VoucherQuery
        {
            CompanyId = companyId,
            From = from,
            To = to,
            Type = type,
            PartyId = partyId,
            SearchText = search
        });

        var lines = new List<DayBookLine>();
        foreach (var v in vouchers.OrderBy(v => v.Date).ThenBy(v => v.VoucherNo))
        {
            var company = _store.GetCompany(v.CompanyId);
            var party = v.PartyId is null ? null : _store.GetParty(v.PartyId);

            // What the voucher was actually for. The party has its own column and
            // the cash or bank account is already in Mode, so naming either here
            // only repeats what is beside it: an expense payment should read
            // "General Expenses", a cash sale "Sales", a plain receipt the party.
            var subject = v.Postings
                .Select(p => _store.GetLedger(p.LedgerId))
                .Where(l => l is not null && !l.IsCashOrBank && l.PartyId != v.PartyId)
                .Select(l => l!.Name)
                .Distinct()
                .ToList();

            var particulars = subject.Count switch
            {
                0 => party?.Name
                     ?? v.Postings.Select(p => _store.GetLedger(p.LedgerId))
                                  .FirstOrDefault(l => l is not null)?.Name ?? "",
                1 => subject[0],
                _ => subject[0] + $" and {subject.Count - 1} more"
            };

            lines.Add(new DayBookLine
            {
                Date = v.Date,
                VoucherId = v.Id,
                VoucherNo = v.VoucherNo,
                Type = v.Type,
                CompanyId = v.CompanyId,
                CompanyName = company?.Name ?? "",
                Particulars = particulars,
                PartyName = party?.Name ?? "",
                Mode = DescribeMode(v),
                // The voucher total. Debit and credit are equal by definition,
                // so the screen shows this under a single Amount column.
                Debit = Money.Round(v.TotalDebit),
                Credit = 0m,
                Narration = v.Narration
            });
        }
        return lines;
    }

    private string DescribeMode(Voucher voucher)
    {
        var cashBank = voucher.Postings
            .Select(p => _store.GetLedger(p.LedgerId))
            .FirstOrDefault(l => l is not null && l.IsCashOrBank);
        if (cashBank is null) return voucher.Type == VoucherType.Journal ? "Journal" : "Credit";
        return cashBank.Group == LedgerGroup.Cash ? "Cash" : cashBank.Name;
    }

    // =====================================================================
    // Party ledger
    // =====================================================================
    /// <summary>
    /// One party's account in one company, or across the whole group. The combined
    /// view keeps the originating company on every row, as section 18 requires.
    /// </summary>
    public PartyLedgerResult GetPartyLedger(string partyId, string? companyId,
                                            DateOnly from, DateOnly to)
    {
        var links = _store.GetPartyLinks(companyId, partyId);
        var ledgerIds = links.Select(l => l.LedgerId).ToHashSet(StringComparer.Ordinal);

        var opening = links.Sum(l => _store.GetLedger(l.LedgerId)?.OpeningBalance ?? 0m);
        var prior = _store.GetPostingRows(new PostingQuery
        {
            CompanyId = companyId,
            PartyId = partyId,
            To = from.AddDays(-1)
        }).Where(r => ledgerIds.Contains(r.LedgerId)).ToList();
        opening = Money.Round(opening + prior.Sum(r => r.Signed));

        var rows = _store.GetPostingRows(new PostingQuery
        {
            CompanyId = companyId,
            PartyId = partyId,
            From = from,
            To = to
        }).Where(r => ledgerIds.Contains(r.LedgerId))
          .OrderBy(r => r.Date).ThenBy(r => r.VoucherNo).ToList();

        var running = opening;
        var lines = new List<PartyLedgerLine>();
        foreach (var r in rows)
        {
            running = Money.Round(running + r.Signed);
            lines.Add(new PartyLedgerLine
            {
                Date = r.Date,
                VoucherId = r.VoucherId,
                VoucherNo = r.VoucherNo,
                Type = r.Type,
                CompanyId = r.CompanyId,
                CompanyName = r.CompanyName,
                Particulars = DescribeCounterpart(r),
                Debit = r.Debit,
                Credit = r.Credit,
                Narration = r.Narration,
                Balance = running
            });
        }

        var party = _store.GetParty(partyId);
        var bills = new List<BillOutstanding>();
        foreach (var link in links)
            bills.AddRange(_engine.GetPartyBills(link.CompanyId, partyId, BillKind.Receivable, to));

        return new PartyLedgerResult
        {
            Party = party,
            Opening = opening,
            Lines = lines,
            TotalDebit = Money.Round(rows.Sum(r => r.Debit)),
            TotalCredit = Money.Round(rows.Sum(r => r.Credit)),
            Closing = running,
            PendingBills = bills
        };
    }

    // =====================================================================
    // Sundry debtors and creditors
    // =====================================================================
    /// <summary>
    /// Section 17. Receivables and payables are reported separately and never netted,
    /// and each row keeps its company so group totals stay explainable.
    /// </summary>
    public IReadOnlyList<OutstandingRow> GetOutstandingSummary(
        string? companyId, BillKind kind, DateOnly asOn)
    {
        var companies = companyId is null
            ? _store.GetCompanies().Select(c => c.Id).ToList()
            : new List<string> { companyId };

        var rows = new List<OutstandingRow>();
        foreach (var cid in companies)
        {
            var company = _store.GetCompany(cid);
            foreach (var link in _store.GetPartyLinks(cid))
            {
                var party = _store.GetParty(link.PartyId);
                if (party is null) continue;

                var ledger = _store.GetLedger(link.LedgerId);
                if (ledger is null) continue;
                var wanted = kind == BillKind.Receivable
                    ? LedgerGroup.SundryDebtors : LedgerGroup.SundryCreditors;
                if (ledger.Group != wanted) continue;

                var bills = _engine.GetPartyBills(cid, link.PartyId, kind, asOn, onlyPending: false);
                var closing = _store.GetLedgerBalance(link.LedgerId, asOn);
                var pending = bills.Where(b => b.Outstanding > 0m).ToList();

                var sales = _store.GetPostingRows(new PostingQuery
                {
                    CompanyId = cid, LedgerId = link.LedgerId, To = asOn
                }).ToList();

                if (closing == 0m && pending.Count == 0) continue;

                rows.Add(new OutstandingRow
                {
                    PartyId = link.PartyId,
                    PartyName = party.Name,
                    CompanyId = cid,
                    CompanyName = company?.Name ?? "",
                    Opening = ledger.OpeningBalance,
                    TotalBilled = Money.Round(bills.Sum(b => b.Bill.Amount)),
                    TotalSettled = Money.Round(bills.Sum(b => b.Settled)),
                    DiscountAllowed = Money.Round(bills.Sum(b => b.DiscountGiven)),
                    Closing = kind == BillKind.Receivable ? closing : Money.Round(-closing),
                    PendingBillCount = pending.Count,
                    OldestDaysPending = pending.Count == 0 ? 0 : pending.Max(b => b.DaysPending)
                });
            }
        }
        return rows.OrderByDescending(r => Math.Abs(r.Closing)).ToList();
    }

    // =====================================================================
    // Dashboard
    // =====================================================================
    /// <summary>
    /// Section 6. Every tile here is computed from postings at the moment it is
    /// shown; nothing is cached, so the dashboard cannot drift from the books.
    /// </summary>
    public DashboardSnapshot GetDashboard(string? companyId, DateOnly today)
    {
        var companies = companyId is null
            ? _store.GetCompanies().Select(c => c.Id).ToList()
            : new List<string> { companyId };

        decimal cash = 0m, bank = 0m, todaySales = 0m, todayReceived = 0m;
        decimal todayIn = 0m, todayOut = 0m, debtors = 0m, creditors = 0m, discount = 0m;

        foreach (var cid in companies)
        {
            cash += _store.GetGroupBalance(cid, LedgerGroup.Cash, today);
            bank += _store.GetGroupBalance(cid, LedgerGroup.Bank, today);
            debtors += _store.GetGroupBalance(cid, LedgerGroup.SundryDebtors, today);
            creditors += -_store.GetGroupBalance(cid, LedgerGroup.SundryCreditors, today);
            discount += _store.GetGroupBalance(cid, LedgerGroup.DiscountAllowed, today);
            todaySales += -SumGroupMovement(cid, LedgerGroup.Sales, today, today);

            foreach (var row in _store.GetPostingRows(new PostingQuery
                     { CompanyId = cid, From = today, To = today }))
            {
                var ledger = _store.GetLedger(row.LedgerId);
                if (ledger is null || !ledger.IsCashOrBank) continue;
                var voucher = _store.GetVoucher(row.VoucherId);
                // A contra moves money between our own accounts; counting it as
                // inflow and outflow would inflate both sides of the day.
                if (voucher?.Type == VoucherType.Contra) continue;
                todayIn += row.Debit;
                todayOut += row.Credit;
                if (voucher?.Type == VoucherType.Receipt) todayReceived += row.Debit;
            }
        }

        return new DashboardSnapshot
        {
            AsOn = today,
            CashInHand = Money.Round(cash),
            BankBalance = Money.Round(bank),
            TotalLiquidity = Money.Round(cash + bank),
            TodayInflow = Money.Round(todayIn),
            TodayOutflow = Money.Round(todayOut),
            TodayNet = Money.Round(todayIn - todayOut),
            TodaySales = Money.Round(todaySales),
            TodayMoneyReceived = Money.Round(todayReceived),
            SundryDebtors = Money.Round(debtors),
            SundryCreditors = Money.Round(creditors),
            DiscountAllowed = Money.Round(discount),
            LastSevenDays = GetTrend(companies, today, 7)
        };
    }

    private decimal SumGroupMovement(string companyId, LedgerGroup group,
                                     DateOnly from, DateOnly to)
    {
        var rows = _store.GetPostingRows(new PostingQuery
        {
            CompanyId = companyId, Group = group, From = from, To = to
        });
        return Money.Round(rows.Sum(r => r.Signed));
    }

    private IReadOnlyList<TrendPoint> GetTrend(List<string> companies, DateOnly today, int days)
    {
        var points = new List<TrendPoint>();
        for (var i = days - 1; i >= 0; i--)
        {
            var day = today.AddDays(-i);
            decimal inflow = 0m, outflow = 0m, sales = 0m, received = 0m;

            foreach (var cid in companies)
            {
                sales += -SumGroupMovement(cid, LedgerGroup.Sales, day, day);
                foreach (var row in _store.GetPostingRows(new PostingQuery
                         { CompanyId = cid, From = day, To = day }))
                {
                    var ledger = _store.GetLedger(row.LedgerId);
                    if (ledger is null || !ledger.IsCashOrBank) continue;
                    var voucher = _store.GetVoucher(row.VoucherId);
                    if (voucher?.Type == VoucherType.Contra) continue;
                    inflow += row.Debit;
                    outflow += row.Credit;
                    if (voucher?.Type == VoucherType.Receipt) received += row.Debit;
                }
            }

            points.Add(new TrendPoint
            {
                Date = day,
                Inflow = Money.Round(inflow),
                Outflow = Money.Round(outflow),
                Sales = Money.Round(sales),
                MoneyReceived = Money.Round(received)
            });
        }
        return points;
    }

    // =====================================================================
    // Company and group summary
    // =====================================================================
    /// <summary>
    /// Section 20. Each company's figures are computed on its own books and then
    /// listed side by side. Nothing is added together that does not belong together,
    /// and every row keeps its company name.
    /// </summary>
    public IReadOnlyList<CompanySummaryRow> GetCompanySummary(DateOnly from, DateOnly to)
    {
        var rows = new List<CompanySummaryRow>();
        foreach (var company in _store.GetCompanies())
        {
            rows.Add(new CompanySummaryRow
            {
                CompanyId = company.Id,
                CompanyName = company.Name,
                CompanyCode = company.Code,
                Cash = _store.GetGroupBalance(company.Id, LedgerGroup.Cash, to),
                Bank = _store.GetGroupBalance(company.Id, LedgerGroup.Bank, to),
                Sales = Money.Round(-SumGroupMovement(company.Id, LedgerGroup.Sales, from, to)),
                Purchases = Money.Round(SumGroupMovement(company.Id, LedgerGroup.Purchase, from, to)),
                Debtors = _store.GetGroupBalance(company.Id, LedgerGroup.SundryDebtors, to),
                Creditors = Money.Round(-_store.GetGroupBalance(company.Id, LedgerGroup.SundryCreditors, to)),
                DiscountAllowed = Money.Round(SumGroupMovement(company.Id, LedgerGroup.DiscountAllowed, from, to)),
                DiscountReceived = Money.Round(-SumGroupMovement(company.Id, LedgerGroup.DiscountReceived, from, to))
            });
        }
        return rows;
    }

    /// <summary>
    /// The integrity check behind every report: total debits must equal total credits.
    /// Shown in Master Control and written into each day-end folder, so a problem is
    /// visible the day it appears rather than at year end.
    /// </summary>
    public TrialBalanceResult GetTrialBalance(string companyId, DateOnly asOn)
    {
        var lines = new List<TrialBalanceLine>();
        foreach (var ledger in _store.GetLedgers(companyId, includeInactive: true))
        {
            var balance = _store.GetLedgerBalance(ledger.Id, asOn);
            if (balance == 0m) continue;
            lines.Add(new TrialBalanceLine
            {
                LedgerId = ledger.Id,
                LedgerName = ledger.Name,
                Group = ledger.Group,
                Debit = balance > 0m ? balance : 0m,
                Credit = balance < 0m ? -balance : 0m
            });
        }

        return new TrialBalanceResult
        {
            AsOn = asOn,
            Lines = lines.OrderBy(l => l.Group).ThenBy(l => l.LedgerName).ToList(),
            TotalDebit = Money.Round(lines.Sum(l => l.Debit)),
            TotalCredit = Money.Round(lines.Sum(l => l.Credit))
        };
    }
}
