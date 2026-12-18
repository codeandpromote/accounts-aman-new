"""
MASTER DEVELOPMENT PROMPT section 26 - mandatory accounting test scenarios.

Every expected value below is calculated by hand in the comment above the assertion,
independently of the engine, as section 26 requires. The engine is then asked for the
same figure and the two are compared.

Tests 12 and 13 (backup/restore, pendrive protection) are infrastructure scenarios that
cannot be exercised without Windows and a physical device; they are specified as manual
test procedures in docs/09_QA_Test_Plan.md and are reported here as NOT RUN rather than
silently skipped.

Run:  python3 validate_scenarios.py
Exit code 0 = every runnable scenario passed.
"""

import sys
from decimal import Decimal
from reference_engine import Book, Ledger, money, ZERO, AccountingError

RESULTS = []
FAILED = 0


def check(scenario, description, expected, actual):
    global FAILED
    expected, actual = money(expected), money(actual)
    ok = expected == actual
    if not ok:
        FAILED += 1
    RESULTS.append((scenario, description, expected, actual, ok))
    return ok


def note(scenario, description, text):
    RESULTS.append((scenario, description, text, text, True))


def build_company(book, cid, opening_cash=0, opening_bank=0):
    """Standard chart of accounts for one company."""
    book.add_ledger(Ledger(f"{cid}_CASH", cid, "Cash in Hand", "Cash",
                           money(opening_cash)))
    book.add_ledger(Ledger(f"{cid}_BANK", cid, "Bank Account", "Bank",
                           money(opening_bank)))
    book.add_ledger(Ledger(f"{cid}_BANK2", cid, "Bank Account 2", "Bank", ZERO))
    book.add_ledger(Ledger(f"{cid}_SALES", cid, "Sales", "Sales"))
    book.add_ledger(Ledger(f"{cid}_PURCH", cid, "Purchase", "Purchase"))
    book.add_ledger(Ledger(f"{cid}_DISCALL", cid, "Discount Allowed", "DiscountAllowed"))
    book.add_ledger(Ledger(f"{cid}_DISCREC", cid, "Discount Received", "DiscountReceived"))
    book.add_ledger(Ledger(f"{cid}_EXP", cid, "General Expenses", "GeneralExpenses"))


def party_ledger(book, cid, party_id, name, group="SundryDebtors", opening=0):
    lid = f"{cid}_{party_id}"
    book.add_ledger(Ledger(lid, cid, name, group, money(opening), party_id=party_id))
    return lid


# ===========================================================================
# Tests 1-4: the credit sale and its progressive settlement
# ===========================================================================
def tests_1_to_4():
    book = Book()
    build_company(book, "CA")
    px = party_ledger(book, "CA", "PX", "Party X")

    # Test 1 - credit sales invoice of 10,00,000
    book.sales("CA", "2026-04-01", "SAL/001", px, "CA_SALES",
               gross=1000000, mode="Credit", bill_no="INV-001")
    bill = next(iter(book.bills))

    # By hand: sales credited 10,00,000; debtor debited 10,00,000; no cash moved.
    check(1, "Sales ledger credit balance", 1000000, -book.ledger_balance("CA_SALES"))
    check(1, "Party outstanding", 1000000, book.party_balance("PX"))
    check(1, "Cash received", 0, book.cash_balance("CA"))
    check(1, "Bill outstanding", 1000000, book.bill_outstanding(bill))

    # Test 2 - party pays 4,00,000 against the invoice
    # By hand: 10,00,000 - 4,00,000 = 6,00,000 still outstanding.
    book.receipt("CA", "2026-04-10", "RCP/001", px, "CA_CASH",
                 amount=400000, allocations=[(bill, 400000)])
    check(2, "Cash received", 400000, book.cash_balance("CA"))
    check(2, "Bill outstanding", 600000, book.bill_outstanding(bill))
    check(2, "Party balance", 600000, book.party_balance("PX"))
    ok = book.bill_status(bill) == "Partially Paid"
    check(2, "Bill status is Partially Paid", 1, 1 if ok else 0)

    # Test 3 - a further 2,00,000
    # By hand: received 4,00,000 + 2,00,000 = 6,00,000; outstanding 4,00,000.
    book.receipt("CA", "2026-04-20", "RCP/002", px, "CA_CASH",
                 amount=200000, allocations=[(bill, 200000)])
    check(3, "Total cash received", 600000, book.cash_balance("CA"))
    check(3, "Bill outstanding", 400000, book.bill_outstanding(bill))

    # Test 4 - final 4,00,000 settles the bill
    # By hand: 10,00,000 received in full; outstanding nil; party square.
    book.receipt("CA", "2026-04-30", "RCP/003", px, "CA_CASH",
                 amount=400000, allocations=[(bill, 400000)])
    check(4, "Total cash received", 1000000, book.cash_balance("CA"))
    check(4, "Bill outstanding", 0, book.bill_outstanding(bill))
    check(4, "Party balance", 0, book.party_balance("PX"))
    ok = book.bill_status(bill) == "Fully Paid"
    check(4, "Bill status is Fully Paid", 1, 1 if ok else 0)

    dr, cr = book.trial_balance("CA")
    check(4, "Trial balance agrees", dr, cr)


# ===========================================================================
# Test 5: settlement discount must not be counted as cash
# ===========================================================================
def test_5():
    book = Book()
    build_company(book, "CA")
    px = party_ledger(book, "CA", "PX", "Party X")
    book.sales("CA", "2026-04-01", "SAL/001", px, "CA_SALES",
               gross=100000, mode="Credit", bill_no="INV-001")
    bill = next(iter(book.bills))

    # Party pays 95,000 and is allowed 5,000 discount.
    # By hand: Dr Cash 95,000 + Dr Discount Allowed 5,000 = Cr Debtor 1,00,000.
    #          Outstanding 1,00,000 - 95,000 - 5,000 = 0.
    book.receipt("CA", "2026-05-01", "RCP/001", px, "CA_CASH",
                 amount=95000, discount=5000, discount_ledger_id="CA_DISCALL",
                 allocations=[(bill, 95000, 5000)])

    check(5, "Cash actually received", 95000, book.cash_balance("CA"))
    check(5, "Discount Allowed ledger", 5000, book.ledger_balance("CA_DISCALL"))
    check(5, "Bill outstanding", 0, book.bill_outstanding(bill))
    check(5, "Party balance", 0, book.party_balance("PX"))
    # The explicit requirement: discount is not cash inflow.
    check(5, "Discount excluded from cash", 95000, book.cash_book(
        "CA", "2026-05-01", "2026-05-01")["total_receipts"])
    dr, cr = book.trial_balance("CA")
    check(5, "Trial balance agrees", dr, cr)


# ===========================================================================
# Test 6: one receipt allocated across several bills
# ===========================================================================
def test_6():
    book = Book()
    build_company(book, "CA")
    px = party_ledger(book, "CA", "PX", "Party X")
    for no, amt in (("INV-001", 200000), ("INV-002", 300000), ("INV-003", 150000)):
        book.sales("CA", "2026-04-01", f"SAL/{no}", px, "CA_SALES",
                   gross=amt, mode="Credit", bill_no=no)
    b1, b2, b3 = list(book.bills)

    # Receipt of 3,00,000 split 2,00,000 to INV-001 and 1,00,000 to INV-002.
    # By hand: INV-001 nil, INV-002 3,00,000-1,00,000 = 2,00,000, INV-003 untouched.
    book.receipt("CA", "2026-05-01", "RCP/001", px, "CA_BANK",
                 amount=300000, allocations=[(b1, 200000), (b2, 100000)])

    check(6, "INV-001 outstanding", 0, book.bill_outstanding(b1))
    check(6, "INV-002 outstanding", 200000, book.bill_outstanding(b2))
    check(6, "INV-003 outstanding", 150000, book.bill_outstanding(b3))
    # Total allocation must equal the receipt.
    check(6, "Total allocated equals receipt", 300000,
          book.party_allocated_total(book.vouchers[list(book.vouchers)[-1]].id))
    # Party balance: 6,50,000 billed less 3,00,000 received.
    check(6, "Party balance", 350000, book.party_balance("PX"))


# ===========================================================================
# Test 7: advance receipt with no invoice behind it
# ===========================================================================
def test_7():
    book = Book()
    build_company(book, "CA")
    px = party_ledger(book, "CA", "PX", "Party X")
    # An unrelated invoice exists for another party, to prove it is left alone.
    py = party_ledger(book, "CA", "PY", "Party Y")
    book.sales("CA", "2026-04-01", "SAL/001", py, "CA_SALES",
               gross=500000, mode="Credit", bill_no="INV-Y1")
    other_bill = next(iter(book.bills))

    # 2,00,000 received from Party X before any bill is raised.
    # By hand: cash up 2,00,000; Party X shows 2,00,000 credit (an advance).
    v = book.receipt("CA", "2026-04-05", "RCP/001", px, "CA_CASH", amount=200000)

    check(7, "Cash received", 200000, book.cash_balance("CA"))
    check(7, "Party X balance is a credit advance", -200000, book.party_balance("PX"))
    check(7, "Unallocated advance", 200000, book.unallocated_amount(v.id))
    check(7, "Unrelated invoice untouched", 500000, book.bill_outstanding(other_bill))

    # Later the bill arrives and the advance is applied.
    book.sales("CA", "2026-05-01", "SAL/002", px, "CA_SALES",
               gross=200000, mode="Credit", bill_no="INV-X1")
    check(7, "Party X square after bill raised", 0, book.party_balance("PX"))


# ===========================================================================
# Test 8: cash book arithmetic
# ===========================================================================
def test_8():
    book = Book()
    build_company(book, "CA", opening_cash=100000)
    px = party_ledger(book, "CA", "PX", "Party X")

    # Opening 1,00,000 + receipts 5,00,000 - payments 3,00,000 = closing 3,00,000.
    book.receipt("CA", "2026-06-01", "RCP/001", px, "CA_CASH", amount=500000)
    book.payment("CA", "2026-06-01", "PMT/001", "CA_CASH", amount=300000,
                 expense_ledger_id="CA_EXP")

    cb = book.cash_book("CA", "2026-06-01", "2026-06-01")
    check(8, "Opening cash", 100000, cb["opening"])
    check(8, "Total receipts", 500000, cb["total_receipts"])
    check(8, "Total payments", 300000, cb["total_payments"])
    check(8, "Closing cash", 300000, cb["closing"])
    check(8, "Closing matches ledger", 300000, book.cash_balance("CA"))


# ===========================================================================
# Test 9: bank to bank transfer creates no income or expense
# ===========================================================================
def test_9():
    book = Book()
    build_company(book, "CA", opening_bank=500000)
    book.ledgers["CA_BANK2"].opening_balance = money(200000)
    before_total = book.bank_balance("CA")

    # Move 1,00,000 from Bank A to Bank B.
    # By hand: A 5,00,000-1,00,000 = 4,00,000; B 2,00,000+1,00,000 = 3,00,000;
    #          combined unchanged at 7,00,000.
    book.contra("CA", "2026-06-10", "CNT/001", "CA_BANK", "CA_BANK2", 100000)

    check(9, "Bank A decreases", 400000, book.ledger_balance("CA_BANK"))
    check(9, "Bank B increases", 300000, book.ledger_balance("CA_BANK2"))
    check(9, "Combined bank unchanged", before_total, book.bank_balance("CA"))
    check(9, "No sales recorded", 0, -book.ledger_balance("CA_SALES"))
    check(9, "No expense recorded", 0, book.ledger_balance("CA_EXP"))

    # A contra into a revenue ledger must be refused outright.
    try:
        book.contra("CA", "2026-06-11", "CNT/002", "CA_BANK", "CA_SALES", 1000)
        check(9, "Contra to a sales ledger refused", 1, 0)
    except AccountingError:
        check(9, "Contra to a sales ledger refused", 1, 1)


# ===========================================================================
# Test 10: company separation
# ===========================================================================
def test_10():
    book = Book()
    build_company(book, "CA", opening_cash=100000)
    build_company(book, "CB", opening_cash=50000)
    pa = party_ledger(book, "CA", "PA", "Party A")
    pb = party_ledger(book, "CB", "PB", "Party B")

    book.sales("CA", "2026-07-01", "SAL/001", pa, "CA_SALES", gross=300000, mode="Credit")
    book.sales("CB", "2026-07-01", "SAL/001", pb, "CB_SALES", gross=700000, mode="Credit")
    book.receipt("CA", "2026-07-02", "RCP/001", pa, "CA_CASH", amount=100000)

    # By hand: A sales 3,00,000, B sales 7,00,000, combined 10,00,000.
    #          A cash 1,00,000+1,00,000 = 2,00,000; B cash 50,000; combined 2,50,000.
    check(10, "Company A sales", 300000, -book.ledger_balance("CA_SALES"))
    check(10, "Company B sales", 700000, -book.ledger_balance("CB_SALES"))
    check(10, "Company A cash", 200000, book.cash_balance("CA"))
    check(10, "Company B cash", 50000, book.cash_balance("CB"))
    check(10, "Combined cash", 250000, book.combined_cash())

    # A posting that crosses companies must be impossible.
    try:
        book.contra("CA", "2026-07-03", "CNT/001", "CA_CASH", "CB_CASH", 1000)
        check(10, "Cross-company posting refused", 1, 0)
    except AccountingError:
        check(10, "Cross-company posting refused", 1, 1)


# ===========================================================================
# Test 11: one party trading with two companies
# ===========================================================================
def test_11():
    book = Book()
    build_company(book, "CA")
    build_company(book, "CB")
    # One party master, one sub-ledger per company.
    pxa = party_ledger(book, "CA", "PX", "Party X")
    pxb = party_ledger(book, "CB", "PX", "Party X")

    book.sales("CA", "2026-08-01", "SAL/001", pxa, "CA_SALES", gross=400000, mode="Credit")
    book.sales("CB", "2026-08-01", "SAL/001", pxb, "CB_SALES", gross=250000, mode="Credit")
    book.receipt("CA", "2026-08-05", "RCP/001", pxa, "CA_BANK", amount=150000)

    # By hand: A 4,00,000-1,50,000 = 2,50,000; B 2,50,000; group total 5,00,000.
    check(11, "Party X in Company A", 250000, book.party_balance("PX", "CA"))
    check(11, "Party X in Company B", 250000, book.party_balance("PX", "CB"))
    check(11, "Party X across the group", 500000, book.party_balance("PX"))
    # Each transaction keeps its originating company.
    companies = {v.company_id for v in book.vouchers.values()}
    check(11, "Both companies represented", 2, len(companies))


# ===========================================================================
# Test 14: day-end closing rolls into the next day's opening
# ===========================================================================
def test_14():
    book = Book()
    build_company(book, "CA", opening_cash=250000)
    px = party_ledger(book, "CA", "PX", "Party X")

    book.receipt("CA", "2026-09-01", "RCP/001", px, "CA_CASH", amount=175000)
    book.payment("CA", "2026-09-01", "PMT/001", "CA_CASH", amount=60000,
                 expense_ledger_id="CA_EXP")

    day1 = book.cash_book("CA", "2026-09-01", "2026-09-01")
    # By hand: 2,50,000 + 1,75,000 - 60,000 = 3,65,000 closing on day one.
    check(14, "Day 1 closing cash", 365000, day1["closing"])

    book.payment("CA", "2026-09-02", "PMT/002", "CA_CASH", amount=25000,
                 expense_ledger_id="CA_EXP")
    day2 = book.cash_book("CA", "2026-09-02", "2026-09-02")
    # Day two must open exactly where day one closed.
    check(14, "Day 2 opening equals day 1 closing", day1["closing"], day2["opening"])
    check(14, "Day 2 closing cash", 340000, day2["closing"])

    rokad = book.rokad("CA", "2026-09-01")
    check(14, "Rokad JAMA total", 175000, rokad["total_jama"])
    check(14, "Rokad NAAM total", 60000, rokad["total_naam"])
    check(14, "Rokad closing", 365000, rokad["closing"])


# ===========================================================================
# Guard rails that the prompt demands but does not number
# ===========================================================================
def guard_rails():
    book = Book()
    build_company(book, "CA")
    px = party_ledger(book, "CA", "PX", "Party X")

    # An unbalanced journal must be refused (section 23).
    try:
        book.journal("CA", "2026-10-01", "JRN/001",
                     [("CA_EXP", 1000, 0), ("CA_SALES", 0, 900)])
        check("G", "Unbalanced journal refused", 1, 0)
    except AccountingError:
        check("G", "Unbalanced journal refused", 1, 1)

    # A journal may not quietly move cash (section 15).
    try:
        book.journal("CA", "2026-10-01", "JRN/002",
                     [("CA_CASH", 1000, 0), ("CA_SALES", 0, 1000)])
        check("G", "Journal to cash refused", 1, 0)
    except AccountingError:
        check("G", "Journal to cash refused", 1, 1)

    # Over-allocating a bill must be refused (section 10.6).
    book.sales("CA", "2026-10-01", "SAL/001", px, "CA_SALES", gross=50000, mode="Credit")
    bill = next(iter(book.bills))
    try:
        book.receipt("CA", "2026-10-02", "RCP/001", px, "CA_CASH",
                     amount=60000, allocations=[(bill, 60000)])
        check("G", "Over-allocation refused", 1, 0)
    except AccountingError:
        check("G", "Over-allocation refused", 1, 1)

    # Settling another party's bill must be refused.
    py = party_ledger(book, "CA", "PY", "Party Y")
    try:
        book.receipt("CA", "2026-10-02", "RCP/002", py, "CA_CASH",
                     amount=1000, allocations=[(bill, 1000)])
        check("G", "Settling another party's bill refused", 1, 0)
    except AccountingError:
        check("G", "Settling another party's bill refused", 1, 1)

    # Overpayment beyond the bill becomes an advance, not a negative bill.
    book.receipt("CA", "2026-10-03", "RCP/003", px, "CA_CASH",
                 amount=70000, allocations=[(bill, 50000)])
    check("G", "Bill fully settled", 0, book.bill_outstanding(bill))
    check("G", "Overpayment held as advance", -20000, book.party_balance("PX"))


def main():
    tests_1_to_4()
    test_5()
    test_6()
    test_7()
    test_8()
    test_9()
    test_10()
    test_11()
    test_14()
    guard_rails()

    width = 62
    print("=" * 96)
    print("MASTER PROMPT SECTION 26 - ACCOUNTING VALIDATION (reference implementation)")
    print("=" * 96)
    current = None
    for scenario, desc, expected, actual, ok in RESULTS:
        if scenario != current:
            current = scenario
            label = f"Test {scenario}" if scenario != "G" else "Guard rails"
            print(f"\n{label}")
        status = "PASS" if ok else "FAIL"
        line = f"  [{status}] {desc:<{width}}"
        if not ok:
            line += f" expected {expected}, got {actual}"
        print(line)

    print("\n" + "-" * 96)
    print("Test 12 (backup and restore)    NOT RUN - needs Windows; see docs/09_QA_Test_Plan.md")
    print("Test 13 (pendrive protection)   NOT RUN - needs Windows and a device; see docs/09_QA_Test_Plan.md")
    print("-" * 96)
    total = len(RESULTS)
    print(f"\n{total - FAILED} of {total} assertions passed, {FAILED} failed.")
    return 1 if FAILED else 0


if __name__ == "__main__":
    sys.exit(main())
