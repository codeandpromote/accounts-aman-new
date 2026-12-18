"""
Executable specification of the accounting engine.

This is NOT the shipping product. It is an independent reference implementation of the
double-entry posting rules, bill-wise allocation and balance derivation described in
docs/03_Accounting_Engine_Specification.md.

Its purpose is to satisfy MASTER DEVELOPMENT PROMPT section 26, which requires the
mandatory accounting scenarios to be checked against *independently calculated* expected
results, and section 24 Agent 6, which requires the validating party to recalculate
sample transactions rather than trust the implementation.

The C# engine in src/Accounting.Core/Engine is a port of these rules. Any divergence
between this file and the C# engine is a defect in one of the two, and must be resolved
before release.

Run:  python3 validate_scenarios.py
"""

from decimal import Decimal, ROUND_HALF_UP
from dataclasses import dataclass, field
from typing import Dict, List, Optional

# ---------------------------------------------------------------------------
# Money
# ---------------------------------------------------------------------------
# Currency is handled as exact decimal paise. Never float: binary floating point
# cannot represent 0.01 and accounting totals must reconcile to the paisa.

TWO_PLACES = Decimal("0.01")


def money(value) -> Decimal:
    return Decimal(str(value)).quantize(TWO_PLACES, rounding=ROUND_HALF_UP)


ZERO = money(0)


# ---------------------------------------------------------------------------
# Ledger groups and their natural balance
# ---------------------------------------------------------------------------

DEBIT_NATURE = {
    "Cash", "Bank", "SundryDebtors", "Purchase",
    "DiscountAllowed", "GeneralExpenses", "FixedAssets",
}
CREDIT_NATURE = {
    "SundryCreditors", "Sales", "OtherIncome",
    "DiscountReceived", "Capital", "Loans",
}

CASH_GROUPS = {"Cash"}
BANK_GROUPS = {"Bank"}
CASH_OR_BANK = CASH_GROUPS | BANK_GROUPS


@dataclass
class Ledger:
    id: str
    company_id: str
    name: str
    group: str
    opening_balance: Decimal = ZERO      # signed: +Dr, -Cr
    party_id: Optional[str] = None       # set for debtor/creditor sub-ledgers

    @property
    def is_cash_or_bank(self) -> bool:
        return self.group in CASH_OR_BANK


@dataclass
class Posting:
    """One side of a double entry. Exactly one of debit/credit is non-zero."""
    ledger_id: str
    debit: Decimal = ZERO
    credit: Decimal = ZERO

    @property
    def signed(self) -> Decimal:
        return self.debit - self.credit


@dataclass
class Bill:
    """A bill-wise outstanding record raised by a credit Sales or Purchase voucher."""
    id: str
    company_id: str
    party_id: str
    voucher_id: str
    bill_no: str
    bill_date: str
    amount: Decimal
    kind: str                     # "Receivable" | "Payable"


@dataclass
class Allocation:
    """Settlement of part (or all) of a bill by a Receipt or Payment voucher."""
    voucher_id: str
    bill_id: str
    amount: Decimal = ZERO        # money actually applied
    discount: Decimal = ZERO      # discount applied at settlement


@dataclass
class Voucher:
    id: str
    company_id: str
    type: str                     # Sales|Purchase|Receipt|Payment|Contra|Journal
    voucher_no: str
    date: str
    narration: str = ""
    party_id: Optional[str] = None
    postings: List[Posting] = field(default_factory=list)
    cancelled: bool = False

    def total_debit(self) -> Decimal:
        return money(sum((p.debit for p in self.postings), ZERO))

    def total_credit(self) -> Decimal:
        return money(sum((p.credit for p in self.postings), ZERO))

    def is_balanced(self) -> bool:
        return self.total_debit() == self.total_credit()


class AccountingError(Exception):
    pass


# ---------------------------------------------------------------------------
# The book
# ---------------------------------------------------------------------------

class Book:
    """Holds ledgers, vouchers, bills and allocations for one business group."""

    def __init__(self):
        self.ledgers: Dict[str, Ledger] = {}
        self.vouchers: Dict[str, Voucher] = {}
        self.bills: Dict[str, Bill] = {}
        self.allocations: List[Allocation] = []
        self._seq = 0

    # -- masters ----------------------------------------------------------
    def add_ledger(self, ledger: Ledger) -> Ledger:
        if ledger.group not in DEBIT_NATURE | CREDIT_NATURE:
            raise AccountingError(f"Unknown ledger group: {ledger.group}")
        self.ledgers[ledger.id] = ledger
        return ledger

    def ledger(self, ledger_id: str) -> Ledger:
        if ledger_id not in self.ledgers:
            raise AccountingError(f"No such ledger: {ledger_id}")
        return self.ledgers[ledger_id]

    def _next_id(self, prefix: str) -> str:
        self._seq += 1
        return f"{prefix}{self._seq:04d}"

    # -- posting ----------------------------------------------------------
    def _commit(self, voucher: Voucher) -> Voucher:
        """Validate and record a voucher. Either it posts completely or not at all."""
        if not voucher.postings:
            raise AccountingError(f"{voucher.voucher_no}: voucher has no postings")
        if not voucher.is_balanced():
            raise AccountingError(
                f"{voucher.voucher_no}: unbalanced voucher, "
                f"Dr {voucher.total_debit()} != Cr {voucher.total_credit()}"
            )
        for p in voucher.postings:
            if p.debit < ZERO or p.credit < ZERO:
                raise AccountingError(f"{voucher.voucher_no}: negative posting amount")
            if p.debit > ZERO and p.credit > ZERO:
                raise AccountingError(
                    f"{voucher.voucher_no}: a posting may not be both debit and credit"
                )
            led = self.ledger(p.ledger_id)
            if led.company_id != voucher.company_id:
                raise AccountingError(
                    f"{voucher.voucher_no}: ledger {led.name} belongs to another company"
                )
        self.vouchers[voucher.id] = voucher
        return voucher

    # -- voucher constructors --------------------------------------------
    def sales(self, company_id, date, voucher_no, party_ledger_id, sales_ledger_id,
              gross, discount=0, mode="Credit", cash_bank_ledger_id=None,
              discount_ledger_id=None, bill_no=None, narration=""):
        """
        Credit sales : Dr Debtor(net) + Dr DiscountAllowed(disc) = Cr Sales(gross)
        Cash sales   : Dr Cash/Bank(net) + Dr DiscountAllowed(disc) = Cr Sales(gross)

        A credit sale raises a Receivable bill for the NET amount, because the
        invoice discount has already reduced what the party owes.
        """
        gross, discount = money(gross), money(discount)
        if discount > gross:
            raise AccountingError("Invoice discount exceeds gross amount")
        net = money(gross - discount)
        vid = self._next_id("V")
        postings = [Posting(sales_ledger_id, credit=gross)]
        if discount > ZERO:
            if not discount_ledger_id:
                raise AccountingError("Discount given but no Discount Allowed ledger")
            postings.append(Posting(discount_ledger_id, debit=discount))

        if mode == "Credit":
            postings.append(Posting(party_ledger_id, debit=net))
        else:
            if not cash_bank_ledger_id:
                raise AccountingError("Cash sale needs a cash or bank ledger")
            if not self.ledger(cash_bank_ledger_id).is_cash_or_bank:
                raise AccountingError("Cash sale target is not a cash or bank ledger")
            postings.append(Posting(cash_bank_ledger_id, debit=net))

        v = Voucher(vid, company_id, "Sales", voucher_no, date,
                    narration, party_id=self.ledger(party_ledger_id).party_id
                    if mode == "Credit" else None, postings=postings)
        self._commit(v)

        if mode == "Credit":
            party_id = self.ledger(party_ledger_id).party_id
            bid = self._next_id("B")
            self.bills[bid] = Bill(bid, company_id, party_id, vid,
                                   bill_no or voucher_no, date, net, "Receivable")
        return v

    def purchase(self, company_id, date, voucher_no, party_ledger_id, purchase_ledger_id,
                 gross, discount=0, mode="Credit", cash_bank_ledger_id=None,
                 discount_ledger_id=None, bill_no=None, narration=""):
        """
        Credit purchase: Dr Purchase(gross) = Cr Creditor(net) + Cr DiscountReceived(disc)
        """
        gross, discount = money(gross), money(discount)
        if discount > gross:
            raise AccountingError("Invoice discount exceeds gross amount")
        net = money(gross - discount)
        vid = self._next_id("V")
        postings = [Posting(purchase_ledger_id, debit=gross)]
        if discount > ZERO:
            if not discount_ledger_id:
                raise AccountingError("Discount given but no Discount Received ledger")
            postings.append(Posting(discount_ledger_id, credit=discount))

        if mode == "Credit":
            postings.append(Posting(party_ledger_id, credit=net))
        else:
            if not cash_bank_ledger_id:
                raise AccountingError("Cash purchase needs a cash or bank ledger")
            postings.append(Posting(cash_bank_ledger_id, credit=net))

        v = Voucher(vid, company_id, "Purchase", voucher_no, date, narration,
                    party_id=self.ledger(party_ledger_id).party_id
                    if mode == "Credit" else None, postings=postings)
        self._commit(v)

        if mode == "Credit":
            party_id = self.ledger(party_ledger_id).party_id
            bid = self._next_id("B")
            self.bills[bid] = Bill(bid, company_id, party_id, vid,
                                   bill_no or voucher_no, date, net, "Payable")
        return v

    def receipt(self, company_id, date, voucher_no, party_ledger_id,
                cash_bank_ledger_id, amount, discount=0, discount_ledger_id=None,
                allocations=None, narration=""):
        """
        Dr Cash/Bank(amount) + Dr DiscountAllowed(disc) = Cr Debtor(amount + disc)

        The discount NEVER touches a cash or bank ledger, so it can never appear as
        cash inflow. Allocations settle specific Receivable bills; anything not
        allocated remains on the party ledger as an advance.
        """
        amount, discount = money(amount), money(discount)
        if amount <= ZERO and discount <= ZERO:
            raise AccountingError("Receipt must have a non-zero amount or discount")
        if not self.ledger(cash_bank_ledger_id).is_cash_or_bank:
            raise AccountingError("Receipt target is not a cash or bank ledger")

        vid = self._next_id("V")
        postings = []
        if amount > ZERO:
            postings.append(Posting(cash_bank_ledger_id, debit=amount))
        if discount > ZERO:
            if not discount_ledger_id:
                raise AccountingError("Discount given but no Discount Allowed ledger")
            postings.append(Posting(discount_ledger_id, debit=discount))
        postings.append(Posting(party_ledger_id, credit=money(amount + discount)))

        v = Voucher(vid, company_id, "Receipt", voucher_no, date, narration,
                    party_id=self.ledger(party_ledger_id).party_id, postings=postings)
        # Allocations are validated BEFORE the voucher is committed, so a receipt that
        # fails allocation never moves cash. Section 23: all of it, or none of it.
        pending = self._build_allocations(v, allocations, amount, discount, "Receivable")
        self._commit(v)
        self.allocations.extend(pending)
        return v

    def payment(self, company_id, date, voucher_no, cash_bank_ledger_id, amount,
                party_ledger_id=None, expense_ledger_id=None, discount=0,
                discount_ledger_id=None, allocations=None, narration=""):
        """
        Against a party : Dr Creditor(amount + disc) = Cr Cash/Bank(amount) + Cr DiscountReceived(disc)
        Direct expense  : Dr Expense(amount)         = Cr Cash/Bank(amount)
        """
        amount, discount = money(amount), money(discount)
        if not self.ledger(cash_bank_ledger_id).is_cash_or_bank:
            raise AccountingError("Payment source is not a cash or bank ledger")
        if bool(party_ledger_id) == bool(expense_ledger_id):
            raise AccountingError("Payment must target exactly one of party or expense")

        vid = self._next_id("V")
        postings = []
        if party_ledger_id:
            postings.append(Posting(party_ledger_id, debit=money(amount + discount)))
            postings.append(Posting(cash_bank_ledger_id, credit=amount))
            if discount > ZERO:
                if not discount_ledger_id:
                    raise AccountingError("Discount given but no Discount Received ledger")
                postings.append(Posting(discount_ledger_id, credit=discount))
            party_id = self.ledger(party_ledger_id).party_id
        else:
            if discount > ZERO:
                raise AccountingError("A direct expense payment cannot carry a bill discount")
            postings.append(Posting(expense_ledger_id, debit=amount))
            postings.append(Posting(cash_bank_ledger_id, credit=amount))
            party_id = None

        v = Voucher(vid, company_id, "Payment", voucher_no, date, narration,
                    party_id=party_id, postings=postings)
        pending = (self._build_allocations(v, allocations, amount, discount, "Payable")
                   if party_ledger_id else [])
        self._commit(v)
        self.allocations.extend(pending)
        return v

    def contra(self, company_id, date, voucher_no, from_ledger_id, to_ledger_id,
               amount, narration=""):
        """
        Dr destination = Cr source. Both sides must be cash or bank, so a transfer
        can never create income or expense.
        """
        amount = money(amount)
        src, dst = self.ledger(from_ledger_id), self.ledger(to_ledger_id)
        if not (src.is_cash_or_bank and dst.is_cash_or_bank):
            raise AccountingError("Contra may only move money between cash and bank ledgers")
        if from_ledger_id == to_ledger_id:
            raise AccountingError("Contra source and destination must differ")
        v = Voucher(self._next_id("V"), company_id, "Contra", voucher_no, date, narration,
                    postings=[Posting(to_ledger_id, debit=amount),
                              Posting(from_ledger_id, credit=amount)])
        return self._commit(v)

    def journal(self, company_id, date, voucher_no, lines, narration="",
                allow_cash_bank=False):
        """
        lines: [(ledger_id, debit, credit), ...]. Must balance. By default a journal
        may not touch cash or bank, matching traditional practice: money movements
        belong in Receipt, Payment or Contra where they stay auditable.
        """
        postings = []
        for ledger_id, dr, cr in lines:
            if not allow_cash_bank and self.ledger(ledger_id).is_cash_or_bank:
                raise AccountingError(
                    "Journal may not post to cash or bank; use Receipt, Payment or Contra"
                )
            postings.append(Posting(ledger_id, debit=money(dr), credit=money(cr)))
        v = Voucher(self._next_id("V"), company_id, "Journal", voucher_no, date,
                    narration, postings=postings)
        return self._commit(v)

    # -- allocation -------------------------------------------------------
    def _build_allocations(self, voucher, allocations, amount, discount, expected_kind):
        """
        Validate every allocation and return them. Nothing is recorded here: the caller
        commits the voucher first and only then stores what this returns, so a voucher
        and its allocations are all-or-nothing.
        """
        if not allocations:
            return []
        built = []
        # Tracks settlement applied within this voucher, so two lines against the same
        # bill cannot together exceed what the bill has outstanding.
        within_voucher = {}
        total_alloc = money(sum((money(a[1]) for a in allocations), ZERO))
        total_disc = money(sum((money(a[2]) if len(a) > 2 else ZERO
                                for a in allocations), ZERO))
        if total_alloc > amount:
            raise AccountingError(
                f"{voucher.voucher_no}: allocated {total_alloc} exceeds voucher amount {amount}"
            )
        if total_disc > discount:
            raise AccountingError(
                f"{voucher.voucher_no}: allocated discount {total_disc} exceeds {discount}"
            )
        for entry in allocations:
            bill_id, alloc_amt = entry[0], money(entry[1])
            alloc_disc = money(entry[2]) if len(entry) > 2 else ZERO
            bill = self.bills.get(bill_id)
            if bill is None:
                raise AccountingError(f"No such bill: {bill_id}")
            if bill.kind != expected_kind:
                raise AccountingError(
                    f"{voucher.voucher_no}: cannot settle a {bill.kind} bill here"
                )
            if bill.company_id != voucher.company_id:
                raise AccountingError("Cannot settle a bill belonging to another company")
            if bill.party_id != voucher.party_id:
                raise AccountingError("Cannot settle another party's bill")
            already = within_voucher.get(bill_id, ZERO)
            outstanding = money(self.bill_outstanding(bill_id) - already)
            applied = money(alloc_amt + alloc_disc)
            if applied > outstanding:
                raise AccountingError(
                    f"{voucher.voucher_no}: allocating {applied} to bill "
                    f"{bill.bill_no} which has only {outstanding} outstanding"
                )
            within_voucher[bill_id] = money(already + applied)
            built.append(Allocation(voucher.id, bill_id, alloc_amt, alloc_disc))
        return built

    # -- derived figures --------------------------------------------------
    # Every figure below is derived from postings. Nothing is cached or stored
    # separately, so no report can disagree with the ledger underneath it.

    def _active_vouchers(self, company_id=None, upto=None, since=None):
        for v in self.vouchers.values():
            if v.cancelled:
                continue
            if company_id and v.company_id != company_id:
                continue
            if upto and v.date > upto:
                continue
            if since and v.date < since:
                continue
            yield v

    def ledger_balance(self, ledger_id, upto=None) -> Decimal:
        """Signed balance: positive is debit, negative is credit."""
        led = self.ledger(ledger_id)
        total = led.opening_balance
        for v in self._active_vouchers(upto=upto):
            for p in v.postings:
                if p.ledger_id == ledger_id:
                    total += p.signed
        return money(total)

    def bill_outstanding(self, bill_id) -> Decimal:
        bill = self.bills[bill_id]
        settled = ZERO
        for a in self.allocations:
            if a.bill_id != bill_id:
                continue
            if self.vouchers[a.voucher_id].cancelled:
                continue
            settled += a.amount + a.discount
        return money(bill.amount - settled)

    def bill_status(self, bill_id) -> str:
        out = self.bill_outstanding(bill_id)
        if out <= ZERO:
            return "Fully Paid"
        if out < self.bills[bill_id].amount:
            return "Partially Paid"
        return "Unpaid"

    def party_allocated_total(self, voucher_id) -> Decimal:
        return money(sum((a.amount for a in self.allocations
                          if a.voucher_id == voucher_id), ZERO))

    def unallocated_amount(self, voucher_id) -> Decimal:
        """The advance / on-account portion of a receipt or payment."""
        v = self.vouchers[voucher_id]
        cash_moved = ZERO
        for p in v.postings:
            if self.ledger(p.ledger_id).is_cash_or_bank:
                cash_moved += abs(p.signed)
        return money(cash_moved - self.party_allocated_total(voucher_id))

    def group_balance(self, company_id, group, upto=None) -> Decimal:
        total = ZERO
        for led in self.ledgers.values():
            if led.company_id == company_id and led.group == group:
                total += self.ledger_balance(led.id, upto)
        return money(total)

    def cash_balance(self, company_id, upto=None) -> Decimal:
        return self.group_balance(company_id, "Cash", upto)

    def bank_balance(self, company_id, upto=None) -> Decimal:
        return self.group_balance(company_id, "Bank", upto)

    def combined_cash(self, upto=None) -> Decimal:
        return money(sum((self.cash_balance(c, upto)
                          for c in self.company_ids()), ZERO))

    def combined_bank(self, upto=None) -> Decimal:
        return money(sum((self.bank_balance(c, upto)
                          for c in self.company_ids()), ZERO))

    def company_ids(self):
        return sorted({l.company_id for l in self.ledgers.values()})

    def sundry_debtors(self, company_id, upto=None) -> Decimal:
        return self.group_balance(company_id, "SundryDebtors", upto)

    def sundry_creditors(self, company_id, upto=None) -> Decimal:
        """Returned as a positive number when money is owed to suppliers."""
        return money(-self.group_balance(company_id, "SundryCreditors", upto))

    def party_balance(self, party_id, company_id=None, upto=None) -> Decimal:
        total = ZERO
        for led in self.ledgers.values():
            if led.party_id != party_id:
                continue
            if company_id and led.company_id != company_id:
                continue
            total += self.ledger_balance(led.id, upto)
        return money(total)

    def cash_book(self, company_id, date_from, date_to):
        """Rows for the cash book, with a running balance, plus the period totals."""
        opening = ZERO
        for led in self.ledgers.values():
            if led.company_id == company_id and led.group == "Cash":
                opening += led.opening_balance
        for v in self._active_vouchers(company_id=company_id, upto=date_from):
            if v.date >= date_from:
                continue
            for p in v.postings:
                if self.ledger(p.ledger_id).group == "Cash":
                    opening += p.signed
        opening = money(opening)

        rows, running = [], opening
        receipts = payments = ZERO
        for v in sorted(self._active_vouchers(company_id=company_id,
                                              since=date_from, upto=date_to),
                        key=lambda x: (x.date, x.voucher_no)):
            for p in v.postings:
                if self.ledger(p.ledger_id).group != "Cash":
                    continue
                running = money(running + p.signed)
                receipts += p.debit
                payments += p.credit
                rows.append({
                    "date": v.date, "voucher_no": v.voucher_no, "type": v.type,
                    "narration": v.narration,
                    "receipt": p.debit, "payment": p.credit, "balance": running,
                })
        return {
            "opening": opening,
            "rows": rows,
            "total_receipts": money(receipts),
            "total_payments": money(payments),
            "closing": money(opening + receipts - payments),
        }

    def rokad(self, company_id, date):
        """Traditional one-day two-sided cash statement: JAMA in, NAAM out."""
        book = self.cash_book(company_id, date, date)
        return {
            "opening": book["opening"],
            "jama": [r for r in book["rows"] if r["receipt"] > ZERO],
            "naam": [r for r in book["rows"] if r["payment"] > ZERO],
            "total_jama": book["total_receipts"],
            "total_naam": book["total_payments"],
            "closing": book["closing"],
        }

    def trial_balance(self, company_id, upto=None):
        """The integrity check: total debits must equal total credits."""
        dr = cr = ZERO
        for led in self.ledgers.values():
            if led.company_id != company_id:
                continue
            bal = self.ledger_balance(led.id, upto)
            if bal > ZERO:
                dr += bal
            else:
                cr += -bal
        return money(dr), money(cr)
