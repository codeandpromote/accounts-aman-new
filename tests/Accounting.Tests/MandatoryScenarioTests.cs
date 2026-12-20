using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Core.Services;
using Xunit;

namespace Accounting.Tests;

/// <summary>
/// MASTER DEVELOPMENT PROMPT section 26, as executable tests against the real
/// engine and the real encrypted database.
///
/// These mirror tests/reference/validate_scenarios.py, which has been run and
/// passes. If a test here fails but the reference passes, the C# engine has
/// drifted from the specification and release is blocked (section 25).
/// </summary>
[Collection("Sequential")]
public sealed class MandatoryScenarioTests : IDisposable
{
    private readonly TestBook _book = new();

    public void Dispose() => _book.Dispose();

    // =====================================================================
    // Tests 1-4: a credit sale and its progressive settlement
    // =====================================================================
    [Fact]
    public void Test1_CreditSales_RaisesBillAndMovesNoCash()
    {
        var company = _book.AddCompany("Company A");
        var party = _book.AddDebtor(company, "Party X");

        _book.Post(e => e.BuildSales(company, Day(1), "SAL/001",
            _book.Ledger(company, LedgerGroup.Sales), 1_000_000m, TradeMode.Credit,
            partyLedgerId: party.LedgerId, billNo: "INV-001"));

        // By hand: sales credited 10,00,000; debtor debited 10,00,000; no cash.
        Assert.Equal(1_000_000m, -_book.Balance(company, LedgerGroup.Sales));
        Assert.Equal(1_000_000m, _book.PartyBalance(party));
        Assert.Equal(0m, _book.Balance(company, LedgerGroup.Cash));

        var bill = Assert.Single(_book.Store.GetBills(company));
        Assert.Equal(1_000_000m, _book.Engine.GetOutstanding(bill.Id));
    }

    [Fact]
    public void Test2_PartialReceipt_LeavesSixLakhOutstanding()
    {
        var (company, party, bill) = ArrangeCreditSale();

        _book.Post(e => e.BuildReceipt(company, Day(10), "RCP/001", party.LedgerId,
            _book.Ledger(company, LedgerGroup.Cash), 400_000m,
            allocations: Allocate(bill, 400_000m)));

        // By hand: 10,00,000 - 4,00,000 = 6,00,000.
        Assert.Equal(400_000m, _book.Balance(company, LedgerGroup.Cash));
        Assert.Equal(600_000m, _book.Engine.GetOutstanding(bill));
        Assert.Equal(600_000m, _book.PartyBalance(party));
        Assert.Equal(BillStatus.PartiallyPaid, _book.StatusOf(company, party, bill));
    }

    [Fact]
    public void Test3_FurtherReceipt_LeavesFourLakhOutstanding()
    {
        var (company, party, bill) = ArrangeCreditSale();
        var cash = _book.Ledger(company, LedgerGroup.Cash);

        _book.Post(e => e.BuildReceipt(company, Day(10), "RCP/001", party.LedgerId, cash,
            400_000m, allocations: Allocate(bill, 400_000m)));
        _book.Post(e => e.BuildReceipt(company, Day(20), "RCP/002", party.LedgerId, cash,
            200_000m, allocations: Allocate(bill, 200_000m)));

        // By hand: 4,00,000 + 2,00,000 received, 4,00,000 left.
        Assert.Equal(600_000m, _book.Balance(company, LedgerGroup.Cash));
        Assert.Equal(400_000m, _book.Engine.GetOutstanding(bill));
    }

    [Fact]
    public void Test4_FinalSettlement_ClosesTheBill()
    {
        var (company, party, bill) = ArrangeCreditSale();
        var cash = _book.Ledger(company, LedgerGroup.Cash);

        _book.Post(e => e.BuildReceipt(company, Day(10), "RCP/001", party.LedgerId, cash,
            400_000m, allocations: Allocate(bill, 400_000m)));
        _book.Post(e => e.BuildReceipt(company, Day(20), "RCP/002", party.LedgerId, cash,
            200_000m, allocations: Allocate(bill, 200_000m)));
        _book.Post(e => e.BuildReceipt(company, Day(30), "RCP/003", party.LedgerId, cash,
            400_000m, allocations: Allocate(bill, 400_000m)));

        Assert.Equal(1_000_000m, _book.Balance(company, LedgerGroup.Cash));
        Assert.Equal(0m, _book.Engine.GetOutstanding(bill));
        Assert.Equal(0m, _book.PartyBalance(party));
        _book.AssertTrialBalances(company);
    }

    // =====================================================================
    // Test 5: discount at settlement is never cash
    // =====================================================================
    [Fact]
    public void Test5_SettlementDiscount_IsNotCountedAsCashReceived()
    {
        var company = _book.AddCompany("Company A");
        var party = _book.AddDebtor(company, "Party X");

        _book.Post(e => e.BuildSales(company, Day(1), "SAL/001",
            _book.Ledger(company, LedgerGroup.Sales), 100_000m, TradeMode.Credit,
            partyLedgerId: party.LedgerId, billNo: "INV-001"));
        var bill = _book.Store.GetBills(company).Single().Id;

        // Pays 95,000 and is allowed 5,000 discount.
        // By hand: Dr Cash 95,000 + Dr Discount 5,000 = Cr Debtor 1,00,000.
        _book.Post(e => e.BuildReceipt(company, Day(30), "RCP/001", party.LedgerId,
            _book.Ledger(company, LedgerGroup.Cash), 95_000m,
            discount: 5_000m,
            discountLedgerId: _book.Ledger(company, LedgerGroup.DiscountAllowed),
            allocations: new[]
            {
                new AllocationRequest { BillId = bill, Amount = 95_000m, Discount = 5_000m }
            }));

        Assert.Equal(95_000m, _book.Balance(company, LedgerGroup.Cash));
        Assert.Equal(5_000m, _book.Balance(company, LedgerGroup.DiscountAllowed));
        Assert.Equal(0m, _book.Engine.GetOutstanding(bill));
        Assert.Equal(0m, _book.PartyBalance(party));

        // The explicit requirement from section 11: the cash book shows 95,000,
        // not 1,00,000.
        var cashBook = _book.Reporting.GetCashBook(company, Day(30), Day(30));
        Assert.Equal(95_000m, cashBook.TotalReceipts);

        _book.AssertTrialBalances(company);
    }

    // =====================================================================
    // Test 6: one receipt across several bills
    // =====================================================================
    [Fact]
    public void Test6_OneReceipt_SettlesSeveralBillsCorrectly()
    {
        var company = _book.AddCompany("Company A");
        var party = _book.AddDebtor(company, "Party X");
        var sales = _book.Ledger(company, LedgerGroup.Sales);

        foreach (var (no, amount) in new[]
                 { ("INV-001", 200_000m), ("INV-002", 300_000m), ("INV-003", 150_000m) })
        {
            _book.Post(e => e.BuildSales(company, Day(1), "SAL/" + no, sales, amount,
                TradeMode.Credit, partyLedgerId: party.LedgerId, billNo: no));
        }

        var bills = _book.Store.GetBills(company).OrderBy(b => b.BillNo).ToList();

        // 3,00,000 split: 2,00,000 to INV-001, 1,00,000 to INV-002.
        _book.Post(e => e.BuildReceipt(company, Day(30), "RCP/001", party.LedgerId,
            _book.Ledger(company, LedgerGroup.Bank), 300_000m,
            allocations: new[]
            {
                new AllocationRequest { BillId = bills[0].Id, Amount = 200_000m },
                new AllocationRequest { BillId = bills[1].Id, Amount = 100_000m }
            }));

        Assert.Equal(0m, _book.Engine.GetOutstanding(bills[0].Id));
        Assert.Equal(200_000m, _book.Engine.GetOutstanding(bills[1].Id));
        Assert.Equal(150_000m, _book.Engine.GetOutstanding(bills[2].Id));
        // 6,50,000 billed less 3,00,000 received.
        Assert.Equal(350_000m, _book.PartyBalance(party));
    }

    // =====================================================================
    // Test 7: advance receipt
    // =====================================================================
    [Fact]
    public void Test7_AdvanceReceipt_DoesNotTouchAnyOtherInvoice()
    {
        var company = _book.AddCompany("Company A");
        var partyX = _book.AddDebtor(company, "Party X");
        var partyY = _book.AddDebtor(company, "Party Y");
        var sales = _book.Ledger(company, LedgerGroup.Sales);

        _book.Post(e => e.BuildSales(company, Day(1), "SAL/001", sales, 500_000m,
            TradeMode.Credit, partyLedgerId: partyY.LedgerId, billNo: "INV-Y1"));
        var otherBill = _book.Store.GetBills(company).Single().Id;

        // 2,00,000 from Party X before any bill exists for them.
        _book.Post(e => e.BuildReceipt(company, Day(5), "RCP/001", partyX.LedgerId,
            _book.Ledger(company, LedgerGroup.Cash), 200_000m));

        Assert.Equal(200_000m, _book.Balance(company, LedgerGroup.Cash));
        // A credit balance on the party is the advance.
        Assert.Equal(-200_000m, _book.PartyBalance(partyX));
        Assert.Equal(500_000m, _book.Engine.GetOutstanding(otherBill));

        // When the bill finally arrives the advance absorbs it.
        _book.Post(e => e.BuildSales(company, Day(40), "SAL/002", sales, 200_000m,
            TradeMode.Credit, partyLedgerId: partyX.LedgerId, billNo: "INV-X1"));
        Assert.Equal(0m, _book.PartyBalance(partyX));
    }

    // =====================================================================
    // Test 8: cash book arithmetic
    // =====================================================================
    [Fact]
    public void Test8_CashBook_OpeningPlusReceiptsMinusPayments()
    {
        var company = _book.AddCompany("Company A", openingCash: 100_000m);
        var party = _book.AddDebtor(company, "Party X");

        _book.Post(e => e.BuildReceipt(company, Day(1), "RCP/001", party.LedgerId,
            _book.Ledger(company, LedgerGroup.Cash), 500_000m));
        _book.Post(e => e.BuildPayment(company, Day(1), "PMT/001",
            _book.Ledger(company, LedgerGroup.Cash), 300_000m,
            expenseLedgerId: _book.Ledger(company, LedgerGroup.GeneralExpenses)));

        var book = _book.Reporting.GetCashBook(company, Day(1), Day(1));

        // 1,00,000 + 5,00,000 - 3,00,000 = 3,00,000.
        Assert.Equal(100_000m, book.Opening);
        Assert.Equal(500_000m, book.TotalReceipts);
        Assert.Equal(300_000m, book.TotalPayments);
        Assert.Equal(300_000m, book.Closing);
        Assert.Equal(300_000m, _book.Balance(company, LedgerGroup.Cash));
    }

    // =====================================================================
    // Test 9: transfers create no income or expense
    // =====================================================================
    [Fact]
    public void Test9_BankTransfer_LeavesCombinedBalanceUnchanged()
    {
        var company = _book.AddCompany("Company A", openingBank: 500_000m);
        var bankB = _book.AddLedger(company, "Bank Account 2", LedgerGroup.Bank, 200_000m);
        var bankA = _book.Ledger(company, LedgerGroup.Bank);

        var before = _book.Balance(company, LedgerGroup.Bank);

        _book.Post(e => e.BuildContra(company, Day(10), "CNT/001", bankA, bankB, 100_000m));

        Assert.Equal(400_000m, _book.Store.GetLedgerBalance(bankA));
        Assert.Equal(300_000m, _book.Store.GetLedgerBalance(bankB));
        Assert.Equal(before, _book.Balance(company, LedgerGroup.Bank));
        Assert.Equal(0m, _book.Balance(company, LedgerGroup.Sales));
        Assert.Equal(0m, _book.Balance(company, LedgerGroup.GeneralExpenses));
    }

    [Fact]
    public void Test9b_ContraIntoRevenueLedger_IsRefused()
    {
        var company = _book.AddCompany("Company A", openingBank: 100_000m);

        var error = Assert.Throws<AccountingException>(() =>
            _book.Engine.BuildContra(company, Day(10), "CNT/002",
                _book.Ledger(company, LedgerGroup.Bank),
                _book.Ledger(company, LedgerGroup.Sales), 1_000m));

        Assert.Contains("cash or bank", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    // =====================================================================
    // Test 10: company separation
    // =====================================================================
    [Fact]
    public void Test10_CompaniesStaySeparate_AndCombineCorrectly()
    {
        var a = _book.AddCompany("Company A", openingCash: 100_000m);
        var b = _book.AddCompany("Company B", openingCash: 50_000m);
        var partyA = _book.AddDebtor(a, "Party A");
        var partyB = _book.AddDebtor(b, "Party B");

        _book.Post(e => e.BuildSales(a, Day(1), "SAL/001", _book.Ledger(a, LedgerGroup.Sales),
            300_000m, TradeMode.Credit, partyLedgerId: partyA.LedgerId));
        _book.Post(e => e.BuildSales(b, Day(1), "SAL/001", _book.Ledger(b, LedgerGroup.Sales),
            700_000m, TradeMode.Credit, partyLedgerId: partyB.LedgerId));
        _book.Post(e => e.BuildReceipt(a, Day(2), "RCP/001", partyA.LedgerId,
            _book.Ledger(a, LedgerGroup.Cash), 100_000m));

        Assert.Equal(300_000m, -_book.Balance(a, LedgerGroup.Sales));
        Assert.Equal(700_000m, -_book.Balance(b, LedgerGroup.Sales));
        Assert.Equal(200_000m, _book.Balance(a, LedgerGroup.Cash));
        Assert.Equal(50_000m, _book.Balance(b, LedgerGroup.Cash));

        var summary = _book.Reporting.GetCompanySummary(Day(1), Day(2));
        Assert.Equal(250_000m, summary.Sum(s => s.Cash));
    }

    [Fact]
    public void Test10b_CrossCompanyPosting_IsRefused()
    {
        var a = _book.AddCompany("Company A", openingCash: 100_000m);
        var b = _book.AddCompany("Company B", openingCash: 50_000m);

        Assert.Throws<AccountingException>(() =>
            _book.Engine.BuildContra(a, Day(3), "CNT/001",
                _book.Ledger(a, LedgerGroup.Cash),
                _book.Ledger(b, LedgerGroup.Cash), 1_000m));
    }

    // =====================================================================
    // Test 11: one party, two companies
    // =====================================================================
    [Fact]
    public void Test11_SamePartyAcrossCompanies_KeepsSeparateAndCombinedViews()
    {
        var a = _book.AddCompany("Company A");
        var b = _book.AddCompany("Company B");
        var party = _book.AddParty("Party X");
        var linkA = _book.LinkParty(party, a, LedgerGroup.SundryDebtors);
        var linkB = _book.LinkParty(party, b, LedgerGroup.SundryDebtors);

        _book.Post(e => e.BuildSales(a, Day(1), "SAL/001", _book.Ledger(a, LedgerGroup.Sales),
            400_000m, TradeMode.Credit, partyLedgerId: linkA.LedgerId));
        _book.Post(e => e.BuildSales(b, Day(1), "SAL/001", _book.Ledger(b, LedgerGroup.Sales),
            250_000m, TradeMode.Credit, partyLedgerId: linkB.LedgerId));
        _book.Post(e => e.BuildReceipt(a, Day(5), "RCP/001", linkA.LedgerId,
            _book.Ledger(a, LedgerGroup.Bank), 150_000m));

        // 4,00,000 - 1,50,000 = 2,50,000 in A; 2,50,000 in B; 5,00,000 in the group.
        Assert.Equal(250_000m, _book.Store.GetLedgerBalance(linkA.LedgerId));
        Assert.Equal(250_000m, _book.Store.GetLedgerBalance(linkB.LedgerId));

        var combined = _book.Reporting.GetPartyLedger(party, null, Day(1), Day(5));
        Assert.Equal(500_000m, combined.Closing);
        // Section 18: the combined view must keep the originating company.
        Assert.Equal(2, combined.Lines.Select(l => l.CompanyId).Distinct().Count());
    }

    // =====================================================================
    // Test 14: day-end closing rolls forward
    // =====================================================================
    [Fact]
    public void Test14_NextDayOpening_EqualsPreviousDayClosing()
    {
        var company = _book.AddCompany("Company A", openingCash: 250_000m);
        var party = _book.AddDebtor(company, "Party X");
        var cash = _book.Ledger(company, LedgerGroup.Cash);
        var expense = _book.Ledger(company, LedgerGroup.GeneralExpenses);

        _book.Post(e => e.BuildReceipt(company, Day(1), "RCP/001", party.LedgerId, cash, 175_000m));
        _book.Post(e => e.BuildPayment(company, Day(1), "PMT/001", cash, 60_000m,
            expenseLedgerId: expense));

        var day1 = _book.Reporting.GetCashBook(company, Day(1), Day(1));
        // 2,50,000 + 1,75,000 - 60,000 = 3,65,000.
        Assert.Equal(365_000m, day1.Closing);

        _book.Post(e => e.BuildPayment(company, Day(2), "PMT/002", cash, 25_000m,
            expenseLedgerId: expense));

        var day2 = _book.Reporting.GetCashBook(company, Day(2), Day(2));
        Assert.Equal(day1.Closing, day2.Opening);
        Assert.Equal(340_000m, day2.Closing);

        var rokad = _book.Reporting.GetRokad(company, Day(1));
        Assert.Equal(175_000m, rokad.TotalJama);
        Assert.Equal(60_000m, rokad.TotalNaam);
        Assert.Equal(365_000m, rokad.Closing);
    }

    // =====================================================================
    // Guard rails the prompt requires but does not number
    // =====================================================================
    [Fact]
    public void UnbalancedJournal_IsRefused()
    {
        var company = _book.AddCompany("Company A");

        Assert.Throws<AccountingException>(() =>
            _book.Engine.BuildJournal(company, Day(1), "JRN/001", new[]
            {
                (_book.Ledger(company, LedgerGroup.GeneralExpenses), 1_000m, 0m),
                (_book.Ledger(company, LedgerGroup.Sales), 0m, 900m)
            }));
    }

    [Fact]
    public void JournalTouchingCash_IsRefused()
    {
        var company = _book.AddCompany("Company A");

        var error = Assert.Throws<AccountingException>(() =>
            _book.Engine.BuildJournal(company, Day(1), "JRN/002", new[]
            {
                (_book.Ledger(company, LedgerGroup.Cash), 1_000m, 0m),
                (_book.Ledger(company, LedgerGroup.Sales), 0m, 1_000m)
            }));

        Assert.Contains("cash book", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void OverAllocatingABill_IsRefused()
    {
        var (company, party, bill) = ArrangeCreditSale(50_000m);

        Assert.Throws<AccountingException>(() =>
            _book.Engine.BuildReceipt(company, Day(2), "RCP/001", party.LedgerId,
                _book.Ledger(company, LedgerGroup.Cash), 60_000m,
                allocations: Allocate(bill, 60_000m)));
    }

    /// <summary>
    /// The regression test for the atomicity defect the reference suite caught:
    /// a receipt whose allocation is rejected must not move any cash at all.
    /// </summary>
    [Fact]
    public void RejectedAllocation_LeavesNoCashBehind()
    {
        var (company, party, bill) = ArrangeCreditSale(50_000m);
        var cashBefore = _book.Balance(company, LedgerGroup.Cash);

        Assert.Throws<AccountingException>(() =>
            _book.Post(e => e.BuildReceipt(company, Day(2), "RCP/001", party.LedgerId,
                _book.Ledger(company, LedgerGroup.Cash), 60_000m,
                allocations: Allocate(bill, 60_000m))));

        Assert.Equal(cashBefore, _book.Balance(company, LedgerGroup.Cash));
        Assert.Equal(50_000m, _book.Engine.GetOutstanding(bill));
    }

    [Fact]
    public void SettlingAnotherPartysBill_IsRefused()
    {
        var (company, _, bill) = ArrangeCreditSale(50_000m);
        var other = _book.AddDebtor(company, "Party Y");

        Assert.Throws<AccountingException>(() =>
            _book.Engine.BuildReceipt(company, Day(2), "RCP/002", other.LedgerId,
                _book.Ledger(company, LedgerGroup.Cash), 1_000m,
                allocations: Allocate(bill, 1_000m)));
    }

    [Fact]
    public void Overpayment_BecomesAnAdvance_NotANegativeBill()
    {
        var (company, party, bill) = ArrangeCreditSale(50_000m);

        _book.Post(e => e.BuildReceipt(company, Day(3), "RCP/003", party.LedgerId,
            _book.Ledger(company, LedgerGroup.Cash), 70_000m,
            allocations: Allocate(bill, 50_000m)));

        Assert.Equal(0m, _book.Engine.GetOutstanding(bill));
        Assert.Equal(-20_000m, _book.PartyBalance(party));
    }

    [Fact]
    public void CancelledVoucher_StopsCountingButStaysOnRecord()
    {
        var company = _book.AddCompany("Company A", openingCash: 100_000m);
        var party = _book.AddDebtor(company, "Party X");

        var posted = _book.Post(e => e.BuildReceipt(company, Day(1), "RCP/001", party.LedgerId,
            _book.Ledger(company, LedgerGroup.Cash), 50_000m));

        Assert.Equal(150_000m, _book.Balance(company, LedgerGroup.Cash));

        _book.Store.CancelVoucher(posted.Voucher.Id, "tester", "Entered twice by mistake");

        Assert.Equal(100_000m, _book.Balance(company, LedgerGroup.Cash));
        // Section 23: nothing is deleted.
        var kept = _book.Store.GetVoucher(posted.Voucher.Id);
        Assert.NotNull(kept);
        Assert.Equal(VoucherStatus.Cancelled, kept!.Status);
    }

    [Fact]
    public void VoucherNumbering_DoesNotRepeatAfterACancellation()
    {
        var company = _book.AddCompany("Company A", openingCash: 100_000m);
        var party = _book.AddDebtor(company, "Party X");
        var cash = _book.Ledger(company, LedgerGroup.Cash);

        var first = _book.Post(e => e.BuildReceipt(company, Day(1),
            _book.Store.NextVoucherNumber(company, VoucherType.Receipt),
            party.LedgerId, cash, 10_000m));
        var second = _book.Post(e => e.BuildReceipt(company, Day(1),
            _book.Store.NextVoucherNumber(company, VoucherType.Receipt),
            party.LedgerId, cash, 20_000m));

        _book.Store.CancelVoucher(second.Voucher.Id, "tester", "Mistake");

        // Counting live vouchers would hand out RCP/002 again and collide.
        var next = _book.Store.NextVoucherNumber(company, VoucherType.Receipt);
        Assert.NotEqual(first.Voucher.VoucherNo, next);
        Assert.NotEqual(second.Voucher.VoucherNo, next);
        Assert.Equal("RCP/003", next);
    }

/// <summary>
    /// Regression for the first bug found by actually running the application.
    ///
    /// The Masters screen built a party's sub-ledgers and saved them before the
    /// party itself, so ledger.party_id pointed at a row that did not exist yet
    /// and every attempt to add a party failed on the foreign key.
    ///
    /// The existing tests missed it because TestBook.LinkParty creates the party
    /// first - it happened to use the correct order. This test uses the order the
    /// screen uses: build everything, then save it in one call.
    /// </summary>
    [Fact]
    public void PartyWithSubLedgers_SavesInDependencyOrder()
    {
        var company = _book.AddCompany("Company A");

        var party = new Party { Name = "Brand New Party", Classification = PartyClassification.Both };

        // Both sides, as the Masters screen creates for a party that buys and sells.
        var receivable = new Ledger
        {
            CompanyId = company, Name = party.Name,
            Group = LedgerGroup.SundryDebtors, OpeningBalance = 100_000m, PartyId = party.Id
        };
        var payable = new Ledger
        {
            CompanyId = company, Name = party.Name + " (Payable)",
            Group = LedgerGroup.SundryCreditors, OpeningBalance = -100_000m, PartyId = party.Id
        };

        var links = new[]
        {
            new PartyCompanyLink { PartyId = party.Id, CompanyId = company,
                                   LedgerId = receivable.Id, OpeningBalance = 100_000m },
            new PartyCompanyLink { PartyId = party.Id, CompanyId = company,
                                   LedgerId = payable.Id, OpeningBalance = -100_000m }
        };

        // Before the fix this threw: FOREIGN KEY constraint failed.
        _book.Store.SavePartyWithLedgers(party, new[] { receivable, payable }, links, "tester");

        Assert.NotNull(_book.Store.GetParty(party.Id));
        Assert.Equal(2, _book.Store.GetPartyLinks(company, party.Id).Count);

        // Receivable and payable are kept apart, never netted (section 8).
        Assert.Equal(100_000m, _book.Store.GetLedgerBalance(receivable.Id));
        Assert.Equal(-100_000m, _book.Store.GetLedgerBalance(payable.Id));
    }

    /// <summary>
    /// A failed party save must leave nothing behind - no orphan sub-ledgers.
    /// </summary>
    [Fact]
    public void FailedPartySave_LeavesNoOrphanLedgers()
    {
        var company = _book.AddCompany("Company A");
        _book.AddDebtor(company, "Existing Party");

        var ledgersBefore = _book.Store.GetLedgers(company, includeInactive: true).Count;

        // A duplicate party name violates ix_party_name, so the whole save must
        // roll back - including the sub-ledger written earlier in the transaction.
        var clash = new Party { Name = "Existing Party" };
        var ledger = new Ledger
        {
            CompanyId = company, Name = "Existing Party",
            Group = LedgerGroup.SundryDebtors, PartyId = clash.Id
        };

        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() =>
            _book.Store.SavePartyWithLedgers(clash, new[] { ledger },
                Array.Empty<PartyCompanyLink>(), "tester"));

        Assert.Equal(ledgersBefore, _book.Store.GetLedgers(company, includeInactive: true).Count);
    }

    // =====================================================================
    // Helpers
    // =====================================================================
    private static DateOnly Day(int day) => new DateOnly(2026, 4, 1).AddDays(day - 1);

    private static AllocationRequest[] Allocate(string billId, decimal amount) =>
        new[] { new AllocationRequest { BillId = billId, Amount = amount } };

    private (string Company, TestBook.PartyRef Party, string Bill) ArrangeCreditSale(
        decimal amount = 1_000_000m)
    {
        var company = _book.AddCompany("Company A");
        var party = _book.AddDebtor(company, "Party X");

        _book.Post(e => e.BuildSales(company, Day(1), "SAL/001",
            _book.Ledger(company, LedgerGroup.Sales), amount, TradeMode.Credit,
            partyLedgerId: party.LedgerId, billNo: "INV-001"));

        return (company, party, _book.Store.GetBills(company).Single().Id);
    }
}
