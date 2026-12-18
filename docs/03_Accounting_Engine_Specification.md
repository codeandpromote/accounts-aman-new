# 3. Accounting Engine Specification

Written for: the independent accounting validator and any developer changing the
engine. This is the authoritative statement of the posting rules. Both
`src/Accounting.Core/Engine/AccountingEngine.cs` and
`tests/reference/reference_engine.py` implement it; if they ever disagree, one
of them is wrong and release is blocked.

## 3.1 Principles

1. **Double entry.** Every voucher produces two or more postings whose debits
   equal their credits, within one company. An unbalanced voucher is refused.
2. **One engine.** The dashboard, cash book, party ledger and every export read
   the same postings through the same store (section 23).
3. **Nothing is cached.** Every balance is derived from postings at the moment
   it is shown. No screen can drift from the ledger.
4. **Nothing is deleted.** A cancelled voucher stays, marked cancelled, and drops
   out of balances because every query filters on status.
5. **Exact decimals.** `decimal`, rounded to two places, away from zero.

## 3.2 Ledger groups and their natural side

| Debit increases | Credit increases |
|---|---|
| Cash, Bank, SundryDebtors, Purchase, DiscountAllowed, GeneralExpenses, FixedAssets | SundryCreditors, Sales, OtherIncome, DiscountReceived, Capital, Loans |

A ledger's behaviour comes entirely from its group, so adding a ledger head
never needs new posting code.

## 3.3 Posting rules

Let `gross` be the invoice value, `disc` the discount and `net = gross - disc`.

### Sales
```
Credit sale:  Dr Debtor(net) + Dr DiscountAllowed(disc)  =  Cr Sales(gross)
Cash sale:    Dr Cash/Bank(net) + Dr DiscountAllowed(disc) = Cr Sales(gross)
```
A credit sale raises a **Receivable bill for `net`**, because the invoice
discount has already reduced what the party owes.

### Purchase
```
Credit purchase: Dr Purchase(gross) = Cr Creditor(net) + Cr DiscountReceived(disc)
Cash purchase:   Dr Purchase(gross) = Cr Cash/Bank(net) + Cr DiscountReceived(disc)
```
A credit purchase raises a **Payable bill for `net`**.

### Receipt
```
Dr Cash/Bank(amount) + Dr DiscountAllowed(disc) = Cr Debtor(amount + disc)
```
The discount never touches a cash or bank ledger, so it can never appear as
money received (section 11). Whatever is not allocated to a bill stays on the
party ledger as an advance (section 10.5).

### Payment
```
To a supplier: Dr Creditor(amount + disc) = Cr Cash/Bank(amount) + Cr DiscountReceived(disc)
Direct expense: Dr Expense(amount)        = Cr Cash/Bank(amount)
```

### Contra
```
Dr destination = Cr source
```
Both sides must be cash or bank. Because neither side can be a revenue or
expense head, a transfer can never invent income or expenditure (section 13).

### Journal
Free-form debits and credits that must balance. Cash and bank are refused:
money movements belong in Receipt, Payment or Contra where they stay visible in
the cash book.

## 3.4 Bill-wise settlement

```
outstanding(bill) = bill.amount - Σ (allocation.amount + allocation.discount)
                    over allocations whose voucher is Active
```

Rules enforced before anything is written:

- A bill can be settled by many receipts; one receipt can settle many bills.
- Total allocated may not exceed the voucher amount.
- Allocated discount may not exceed the discount entered on the voucher.
- An allocation may not exceed the bill's remaining outstanding, counting other
  lines in the same voucher.
- A bill belonging to another party or another company cannot be settled.
- Cancelling a receipt releases its allocations, and the bill becomes
  outstanding again.

**Atomicity.** Allocations are validated *before* the voucher is committed, and
the voucher, the bill it raises and its allocations are written in one database
transaction. An earlier draft validated after posting; a rejected allocation
left the cash behind. The reference suite caught it, and
`RejectedAllocation_LeavesNoCashBehind` is the regression test.

## 3.5 Balances

```
ledger balance(upto)  = ledger.openingBalance
                      + Σ (debit - credit) over Active postings on or before upto

group balance         = Σ ledger balances in that group
cash book closing     = opening + Σ cash debits - Σ cash credits
party balance         = Σ balances of that party's sub-ledgers
                        (filtered by company, or across the group)
trial balance         = Σ positive balances (Dr) vs Σ negative balances (Cr)
```

Opening balance for a period is the true carried-in balance, computed from
postings before the period — never a figure typed in. This is what makes
"tomorrow's opening equals today's closing" true by construction rather than by
bookkeeping discipline, and it is why correcting an old entry flows forward
automatically.

## 3.6 Consolidation

Company-wise figures are computed on each company's own books and then listed
side by side. Nothing is added together that does not belong together, and every
consolidated row keeps its company name (section 20). No intercompany
elimination is applied, because no intercompany trading was described; if the
group does trade internally, that must be scoped separately.
