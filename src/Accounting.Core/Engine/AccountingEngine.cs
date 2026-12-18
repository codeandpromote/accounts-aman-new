using Accounting.Core.Abstractions;
using Accounting.Core.Domain;

namespace Accounting.Core.Engine;

/// <summary>
/// The single accounting engine. Every voucher in the application is built here and
/// nowhere else, so the dashboard, the cash book, the party ledger and the exports
/// can never disagree about what a transaction did (section 23).
///
/// The posting rules below are a port of tests/reference/reference_engine.py, which
/// is validated against the section 26 scenarios by tests/reference/validate_scenarios.py.
/// If this file and that one ever disagree, one of them is wrong and release is blocked.
/// </summary>
public sealed class AccountingEngine
{
    private readonly IAccountingStore _store;

    public AccountingEngine(IAccountingStore store) => _store = store;

    // =====================================================================
    // Sales
    // =====================================================================
    /// <summary>
    /// Credit sale : Dr Debtor(net) + Dr DiscountAllowed(disc) = Cr Sales(gross)
    /// Cash sale   : Dr Cash/Bank(net) + Dr DiscountAllowed(disc) = Cr Sales(gross)
    ///
    /// A credit sale raises a Receivable bill for the NET amount, because an invoice
    /// discount has already reduced what the party owes.
    /// </summary>
    public PostedVoucher BuildSales(
        string companyId, DateOnly date, string voucherNo,
        string salesLedgerId, decimal gross, TradeMode mode,
        string? partyLedgerId = null, string? cashBankLedgerId = null,
        decimal discount = 0m, string? discountLedgerId = null,
        string? billNo = null, DateOnly? dueDate = null,
        string narration = "", string reference = "")
    {
        gross = Money.Round(gross);
        discount = Money.Round(discount);

        if (gross <= 0m)
            throw new AccountingException("Invoice amount must be greater than zero.");
        if (discount < 0m)
            throw new AccountingException("Discount cannot be negative.");
        if (discount > gross)
            throw new AccountingException(
                "Discount cannot be more than the invoice amount.");

        var net = Money.Round(gross - discount);
        var voucher = NewVoucher(companyId, VoucherType.Sales, voucherNo, date, narration, reference);
        var postings = new List<Posting> { Credit(salesLedgerId, gross) };

        if (discount > 0m)
            postings.Add(Debit(RequireDiscountLedger(discountLedgerId, LedgerGroup.DiscountAllowed), discount));

        Bill? bill = null;
        if (mode == TradeMode.Credit)
        {
            var partyLedger = RequireLedger(partyLedgerId, companyId, "party");
            if (partyLedger.Group != LedgerGroup.SundryDebtors)
                throw new AccountingException(
                    $"'{partyLedger.Name}' is not a customer account, so a credit sale cannot be booked against it.");
            postings.Add(Debit(partyLedger.Id, net));
            voucher.PartyId = partyLedger.PartyId;

            bill = new Bill
            {
                CompanyId = companyId,
                PartyId = partyLedger.PartyId
                          ?? throw new AccountingException("The customer account is not linked to a party."),
                VoucherId = voucher.Id,
                BillNo = string.IsNullOrWhiteSpace(billNo) ? voucherNo : billNo,
                BillDate = date,
                DueDate = dueDate,
                Amount = net,
                Kind = BillKind.Receivable
            };
        }
        else
        {
            var target = RequireCashOrBank(cashBankLedgerId, companyId);
            postings.Add(Debit(target.Id, net));
            if (partyLedgerId is not null)
                voucher.PartyId = _store.GetLedger(partyLedgerId)?.PartyId;
        }

        return Finalise(voucher, postings, bill, Array.Empty<BillAllocation>());
    }

    // =====================================================================
    // Purchase
    // =====================================================================
    /// <summary>
    /// Credit purchase: Dr Purchase(gross) = Cr Creditor(net) + Cr DiscountReceived(disc)
    /// Cash purchase  : Dr Purchase(gross) = Cr Cash/Bank(net) + Cr DiscountReceived(disc)
    /// </summary>
    public PostedVoucher BuildPurchase(
        string companyId, DateOnly date, string voucherNo,
        string purchaseLedgerId, decimal gross, TradeMode mode,
        string? partyLedgerId = null, string? cashBankLedgerId = null,
        decimal discount = 0m, string? discountLedgerId = null,
        string? billNo = null, DateOnly? dueDate = null,
        string narration = "", string reference = "")
    {
        gross = Money.Round(gross);
        discount = Money.Round(discount);

        if (gross <= 0m)
            throw new AccountingException("Purchase amount must be greater than zero.");
        if (discount > gross)
            throw new AccountingException("Discount cannot be more than the purchase amount.");

        var net = Money.Round(gross - discount);
        var voucher = NewVoucher(companyId, VoucherType.Purchase, voucherNo, date, narration, reference);
        var postings = new List<Posting> { Debit(purchaseLedgerId, gross) };

        if (discount > 0m)
            postings.Add(Credit(RequireDiscountLedger(discountLedgerId, LedgerGroup.DiscountReceived), discount));

        Bill? bill = null;
        if (mode == TradeMode.Credit)
        {
            var partyLedger = RequireLedger(partyLedgerId, companyId, "supplier");
            if (partyLedger.Group != LedgerGroup.SundryCreditors)
                throw new AccountingException(
                    $"'{partyLedger.Name}' is not a supplier account, so a credit purchase cannot be booked against it.");
            postings.Add(Credit(partyLedger.Id, net));
            voucher.PartyId = partyLedger.PartyId;

            bill = new Bill
            {
                CompanyId = companyId,
                PartyId = partyLedger.PartyId
                          ?? throw new AccountingException("The supplier account is not linked to a party."),
                VoucherId = voucher.Id,
                BillNo = string.IsNullOrWhiteSpace(billNo) ? voucherNo : billNo,
                BillDate = date,
                DueDate = dueDate,
                Amount = net,
                Kind = BillKind.Payable
            };
        }
        else
        {
            var target = RequireCashOrBank(cashBankLedgerId, companyId);
            postings.Add(Credit(target.Id, net));
        }

        return Finalise(voucher, postings, bill, Array.Empty<BillAllocation>());
    }

    // =====================================================================
    // Receipt
    // =====================================================================
    /// <summary>
    /// Dr Cash/Bank(amount) + Dr DiscountAllowed(disc) = Cr Debtor(amount + disc)
    ///
    /// The discount never touches a cash or bank ledger, so it can never be counted
    /// as money received (section 11). Whatever is not allocated to a bill stays on
    /// the party ledger as an advance (section 10.5).
    /// </summary>
    public PostedVoucher BuildReceipt(
        string companyId, DateOnly date, string voucherNo,
        string partyLedgerId, string cashBankLedgerId, decimal amount,
        decimal discount = 0m, string? discountLedgerId = null,
        IEnumerable<AllocationRequest>? allocations = null,
        string narration = "", string reference = "")
    {
        amount = Money.Round(amount);
        discount = Money.Round(discount);

        if (amount < 0m || discount < 0m)
            throw new AccountingException("Receipt amounts cannot be negative.");
        if (amount == 0m && discount == 0m)
            throw new AccountingException("Enter a receipt amount or a discount.");

        var target = RequireCashOrBank(cashBankLedgerId, companyId);
        var partyLedger = RequireLedger(partyLedgerId, companyId, "party");

        var voucher = NewVoucher(companyId, VoucherType.Receipt, voucherNo, date, narration, reference);
        voucher.PartyId = partyLedger.PartyId;

        var postings = new List<Posting>();
        if (amount > 0m) postings.Add(Debit(target.Id, amount));
        if (discount > 0m)
            postings.Add(Debit(RequireDiscountLedger(discountLedgerId, LedgerGroup.DiscountAllowed), discount));
        postings.Add(Credit(partyLedger.Id, Money.Round(amount + discount)));

        var built = BuildAllocations(voucher, allocations, amount, discount, BillKind.Receivable);
        return Finalise(voucher, postings, null, built);
    }

    // =====================================================================
    // Payment
    // =====================================================================
    /// <summary>
    /// Against a supplier: Dr Creditor(amount + disc) = Cr Cash/Bank(amount) + Cr DiscountReceived(disc)
    /// Direct expense    : Dr Expense(amount)        = Cr Cash/Bank(amount)
    /// </summary>
    public PostedVoucher BuildPayment(
        string companyId, DateOnly date, string voucherNo,
        string cashBankLedgerId, decimal amount,
        string? partyLedgerId = null, string? expenseLedgerId = null,
        decimal discount = 0m, string? discountLedgerId = null,
        IEnumerable<AllocationRequest>? allocations = null,
        string narration = "", string reference = "")
    {
        amount = Money.Round(amount);
        discount = Money.Round(discount);

        if (amount <= 0m)
            throw new AccountingException("Payment amount must be greater than zero.");

        var source = RequireCashOrBank(cashBankLedgerId, companyId);
        var hasParty = !string.IsNullOrWhiteSpace(partyLedgerId);
        var hasExpense = !string.IsNullOrWhiteSpace(expenseLedgerId);
        if (hasParty == hasExpense)
            throw new AccountingException(
                "A payment must be made either to a party or to an expense head, not both and not neither.");

        var voucher = NewVoucher(companyId, VoucherType.Payment, voucherNo, date, narration, reference);
        var postings = new List<Posting>();
        IReadOnlyList<BillAllocation> built = Array.Empty<BillAllocation>();

        if (hasParty)
        {
            var partyLedger = RequireLedger(partyLedgerId, companyId, "party");
            voucher.PartyId = partyLedger.PartyId;
            postings.Add(Debit(partyLedger.Id, Money.Round(amount + discount)));
            postings.Add(Credit(source.Id, amount));
            if (discount > 0m)
                postings.Add(Credit(RequireDiscountLedger(discountLedgerId, LedgerGroup.DiscountReceived), discount));

            built = BuildAllocations(voucher, allocations, amount, discount, BillKind.Payable);
        }
        else
        {
            if (discount > 0m)
                throw new AccountingException(
                    "A direct expense payment cannot carry a bill discount. Record it against the party instead.");
            var expense = RequireLedger(expenseLedgerId, companyId, "expense");
            if (expense.IsCashOrBank)
                throw new AccountingException(
                    "Use a Contra voucher to move money between cash and bank.");
            postings.Add(Debit(expense.Id, amount));
            postings.Add(Credit(source.Id, amount));
        }

        return Finalise(voucher, postings, null, built);
    }

    // =====================================================================
    // Contra
    // =====================================================================
    /// <summary>
    /// Dr destination = Cr source, both of them cash or bank. Because neither side
    /// can be a revenue or expense head, moving money between accounts can never
    /// invent income or expenditure (section 13).
    /// </summary>
    public PostedVoucher BuildContra(
        string companyId, DateOnly date, string voucherNo,
        string fromLedgerId, string toLedgerId, decimal amount,
        string narration = "", string reference = "")
    {
        amount = Money.Round(amount);
        if (amount <= 0m)
            throw new AccountingException("Transfer amount must be greater than zero.");
        if (fromLedgerId == toLedgerId)
            throw new AccountingException("Choose two different accounts for a transfer.");

        var source = RequireCashOrBank(fromLedgerId, companyId);
        var destination = RequireCashOrBank(toLedgerId, companyId);

        var voucher = NewVoucher(companyId, VoucherType.Contra, voucherNo, date, narration, reference);
        var postings = new List<Posting>
        {
            Debit(destination.Id, amount),
            Credit(source.Id, amount)
        };
        return Finalise(voucher, postings, null, Array.Empty<BillAllocation>());
    }

    // =====================================================================
    // Journal
    // =====================================================================
    /// <summary>
    /// Free-form debits and credits that must balance. Cash and bank are refused by
    /// default: money movements belong in Receipt, Payment or Contra, where they stay
    /// visible in the cash book instead of hiding inside an adjustment.
    /// </summary>
    public PostedVoucher BuildJournal(
        string companyId, DateOnly date, string voucherNo,
        IEnumerable<(string LedgerId, decimal Debit, decimal Credit)> lines,
        string narration = "", string reference = "", bool allowCashBank = false)
    {
        var postings = new List<Posting>();
        foreach (var (ledgerId, dr, cr) in lines)
        {
            var ledger = RequireLedger(ledgerId, companyId, "ledger");
            if (!allowCashBank && ledger.IsCashOrBank)
                throw new AccountingException(
                    $"A journal cannot post to '{ledger.Name}'. Use Receipt, Payment or Contra so the movement shows in the cash book.");

            var debit = Money.Round(dr);
            var credit = Money.Round(cr);
            if (debit > 0m && credit > 0m)
                throw new AccountingException(
                    $"Line for '{ledger.Name}' has both a debit and a credit. Enter one or the other.");
            if (debit == 0m && credit == 0m) continue;
            postings.Add(new Posting { LedgerId = ledger.Id, Debit = debit, Credit = credit });
        }

        if (postings.Count < 2)
            throw new AccountingException("A journal needs at least one debit and one credit.");

        var voucher = NewVoucher(companyId, VoucherType.Journal, voucherNo, date, narration, reference);
        return Finalise(voucher, postings, null, Array.Empty<BillAllocation>());
    }

    // =====================================================================
    // Bill allocation
    // =====================================================================
    /// <summary>
    /// Validates every allocation and returns them, recording nothing. The caller
    /// commits the voucher and these allocations in one transaction, so a receipt
    /// that fails allocation never moves cash.
    ///
    /// This ordering is deliberate: an earlier draft validated after posting, and a
    /// rejected allocation left the cash behind. The reference test suite caught it.
    /// </summary>
    private IReadOnlyList<BillAllocation> BuildAllocations(
        Voucher voucher, IEnumerable<AllocationRequest>? requests,
        decimal amount, decimal discount, BillKind expectedKind)
    {
        if (requests is null) return Array.Empty<BillAllocation>();
        var list = requests.Where(r => r.Amount != 0m || r.Discount != 0m).ToList();
        if (list.Count == 0) return Array.Empty<BillAllocation>();

        var totalAllocated = Money.Round(list.Sum(r => r.Amount));
        var totalDiscount = Money.Round(list.Sum(r => r.Discount));

        if (totalAllocated > amount)
            throw new AccountingException(
                $"You have allocated {Money.Format(totalAllocated)} but the voucher is only {Money.Format(amount)}. " +
                "Reduce the allocation or increase the amount.");
        if (totalDiscount > discount)
            throw new AccountingException(
                $"You have allocated {Money.Format(totalDiscount)} of discount but only {Money.Format(discount)} was entered.");

        var built = new List<BillAllocation>();
        // Two lines against the same bill must not together exceed what it has left.
        var withinVoucher = new Dictionary<string, decimal>(StringComparer.Ordinal);

        foreach (var request in list)
        {
            if (request.Amount < 0m || request.Discount < 0m)
                throw new AccountingException("Allocation amounts cannot be negative.");

            var bill = _store.GetBill(request.BillId)
                       ?? throw new AccountingException("That bill no longer exists.");

            if (bill.Kind != expectedKind)
                throw new AccountingException(
                    $"Bill {bill.BillNo} is a {bill.Kind.ToString().ToLowerInvariant()} bill and cannot be settled here.");
            if (bill.CompanyId != voucher.CompanyId)
                throw new AccountingException(
                    $"Bill {bill.BillNo} belongs to another company.");
            if (bill.PartyId != voucher.PartyId)
                throw new AccountingException(
                    $"Bill {bill.BillNo} belongs to another party.");

            withinVoucher.TryGetValue(bill.Id, out var already);
            var outstanding = Money.Round(GetOutstanding(bill.Id) - already);
            var applied = Money.Round(request.Amount + request.Discount);

            if (applied > outstanding)
                throw new AccountingException(
                    $"Bill {bill.BillNo} has only {Money.Format(outstanding)} outstanding, " +
                    $"but {Money.Format(applied)} is being applied to it.");

            withinVoucher[bill.Id] = Money.Round(already + applied);
            built.Add(new BillAllocation
            {
                VoucherId = voucher.Id,
                BillId = bill.Id,
                Amount = Money.Round(request.Amount),
                Discount = Money.Round(request.Discount)
            });
        }

        return built;
    }

    /// <summary>What is still owed on a bill, after every live allocation against it.</summary>
    public decimal GetOutstanding(string billId)
    {
        var bill = _store.GetBill(billId)
                   ?? throw new AccountingException("That bill no longer exists.");
        var settled = _store.GetAllocations(billId: billId).Sum(a => a.Applied);
        return Money.Round(bill.Amount - settled);
    }

    /// <summary>Bills for a party with their settlement worked out, newest commitment first.</summary>
    public IReadOnlyList<BillOutstanding> GetPartyBills(
        string companyId, string partyId, BillKind kind,
        DateOnly asOn, bool onlyPending = true, string? excludeVoucherId = null)
    {
        var result = new List<BillOutstanding>();
        foreach (var bill in _store.GetBills(companyId, partyId, kind))
        {
            var allocations = _store.GetAllocations(billId: bill.Id)
                .Where(a => excludeVoucherId is null || a.VoucherId != excludeVoucherId)
                .ToList();

            var settled = Money.Round(allocations.Sum(a => a.Amount));
            var discount = Money.Round(allocations.Sum(a => a.Discount));
            var outstanding = Money.Round(bill.Amount - settled - discount);
            if (onlyPending && outstanding <= 0m) continue;

            result.Add(new BillOutstanding
            {
                Bill = bill,
                Settled = settled,
                DiscountGiven = discount,
                Outstanding = outstanding,
                DaysPending = Math.Max(0, asOn.DayNumber - bill.BillDate.DayNumber)
            });
        }
        return result.OrderBy(b => b.Bill.BillDate).ThenBy(b => b.Bill.BillNo).ToList();
    }

    // =====================================================================
    // Helpers
    // =====================================================================
    private Voucher NewVoucher(string companyId, VoucherType type, string voucherNo,
                               DateOnly date, string narration, string reference)
    {
        var company = _store.GetCompany(companyId)
                      ?? throw new AccountingException("Select a company before saving.");
        if (company.Status != RecordStatus.Active)
            throw new AccountingException($"{company.Name} is inactive and cannot take new entries.");
        if (string.IsNullOrWhiteSpace(voucherNo))
            voucherNo = _store.NextVoucherNumber(companyId, type);

        return new Voucher
        {
            CompanyId = companyId,
            Type = type,
            VoucherNo = voucherNo.Trim(),
            Date = date,
            Narration = narration?.Trim() ?? "",
            Reference = reference?.Trim() ?? ""
        };
    }

    private PostedVoucher Finalise(Voucher voucher, List<Posting> postings,
                                   Bill? bill, IReadOnlyList<BillAllocation> allocations)
    {
        var order = 0;
        foreach (var p in postings)
        {
            p.VoucherId = voucher.Id;
            p.LineOrder = order++;
            p.Debit = Money.Round(p.Debit);
            p.Credit = Money.Round(p.Credit);
        }
        voucher.Postings = postings;

        Validate(voucher);
        return new PostedVoucher
        {
            Voucher = voucher,
            RaisedBill = bill,
            Allocations = allocations
        };
    }

    /// <summary>
    /// The last gate before anything is written. An unbalanced or malformed voucher
    /// must never reach the database (section 23).
    /// </summary>
    public void Validate(Voucher voucher)
    {
        if (voucher.Postings.Count == 0)
            throw new AccountingException("This voucher has nothing to post.");

        foreach (var p in voucher.Postings)
        {
            if (p.Debit < 0m || p.Credit < 0m)
                throw new AccountingException("A posting cannot be negative.");
            if (p.Debit > 0m && p.Credit > 0m)
                throw new AccountingException("A posting cannot be both a debit and a credit.");
            if (p.Debit == 0m && p.Credit == 0m)
                throw new AccountingException("A posting cannot be zero.");

            var ledger = _store.GetLedger(p.LedgerId)
                         ?? throw new AccountingException("A selected account no longer exists.");
            if (ledger.CompanyId != voucher.CompanyId)
                throw new AccountingException(
                    $"'{ledger.Name}' belongs to another company. A voucher cannot cross company books.");
        }

        if (Money.Round(voucher.TotalDebit) != Money.Round(voucher.TotalCredit))
            throw new AccountingException(
                $"This voucher does not balance. Debit {Money.Format(voucher.TotalDebit)}, " +
                $"credit {Money.Format(voucher.TotalCredit)}, difference " +
                $"{Money.Format(Math.Abs(voucher.TotalDebit - voucher.TotalCredit))}.");
    }

    private Ledger RequireLedger(string? ledgerId, string companyId, string what)
    {
        if (string.IsNullOrWhiteSpace(ledgerId))
            throw new AccountingException($"Select {(what == "expense" ? "an" : "a")} {what} account.");
        var ledger = _store.GetLedger(ledgerId)
                     ?? throw new AccountingException($"That {what} account no longer exists.");
        if (ledger.CompanyId != companyId)
            throw new AccountingException($"'{ledger.Name}' belongs to another company.");
        if (ledger.Status != RecordStatus.Active)
            throw new AccountingException($"'{ledger.Name}' is inactive.");
        return ledger;
    }

    private Ledger RequireCashOrBank(string? ledgerId, string companyId)
    {
        var ledger = RequireLedger(ledgerId, companyId, "cash or bank");
        if (!ledger.IsCashOrBank)
            throw new AccountingException($"'{ledger.Name}' is not a cash or bank account.");
        return ledger;
    }

    private string RequireDiscountLedger(string? ledgerId, LedgerGroup expected)
    {
        if (string.IsNullOrWhiteSpace(ledgerId))
            throw new AccountingException(
                $"A discount was entered but no {(expected == LedgerGroup.DiscountAllowed ? "Discount Allowed" : "Discount Received")} account is configured.");
        var ledger = _store.GetLedger(ledgerId)
                     ?? throw new AccountingException("The discount account no longer exists.");
        if (ledger.Group != expected)
            throw new AccountingException(
                $"'{ledger.Name}' is not a {(expected == LedgerGroup.DiscountAllowed ? "Discount Allowed" : "Discount Received")} account.");
        return ledger.Id;
    }

    private static Posting Debit(string ledgerId, decimal amount) =>
        new() { LedgerId = ledgerId, Debit = Money.Round(amount) };

    private static Posting Credit(string ledgerId, decimal amount) =>
        new() { LedgerId = ledgerId, Credit = Money.Round(amount) };
}
