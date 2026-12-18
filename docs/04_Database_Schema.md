# 4. Database Schema

Written for: a developer maintaining the data layer.

Schema version 1. Defined in `src/Accounting.Data/Migrations/Schema.cs`,
applied in a transaction, recorded in `schema_version`.

## 4.1 Tables

| Table | Holds |
|---|---|
| `schema_version` | Applied migrations |
| `app_user` | Login accounts, PBKDF2 hashes, lockout state |
| `company` | Companies in the group, financial year, status |
| `party` | **One master per party for the whole group** |
| `ledger` | Account heads. Party sub-ledgers carry `party_id` |
| `party_company_link` | Links a party master to one company's sub-ledger |
| `bank_account` | Bank details beside the bank ledger |
| `voucher` | Voucher header, status Active or Cancelled |
| `posting` | One side of a double entry |
| `bill` | Bill-wise outstanding raised by a credit sale or purchase |
| `bill_allocation` | Settlement of part of a bill by a receipt or payment |
| `audit_log` | Append only. Nothing deletes from it |
| `day_closing` | Day-end archive records |
| `app_setting` | Key/value application settings |

## 4.2 Decisions worth knowing

**Amounts are TEXT, not REAL.** An invariant-culture decimal string, summed in
C# `decimal`. SQLite's REAL is a double and cannot hold 0.01 exactly.

**Dates are TEXT `yyyy-MM-dd`.** Sorts and compares correctly as a string, and
is unambiguous — unlike any localised format.

**One party, many companies.** `party` holds the identity; `ledger` holds one
sub-ledger per company per side (receivable / payable); `party_company_link`
joins them. This is what lets section 8's two conflicting requirements both
hold: enter a party once, keep its balances separable by company. A party that
both buys and sells gets two sub-ledgers per company, so a receivable is never
netted against a payable.

**`ix_voucher_no` is unique on (company, type, voucher_no).** This is what stops
the same voucher being posted twice (section 23). It is also why
`NextVoucherNumber` derives from the highest number used rather than a count —
counting breaks the moment a voucher is cancelled and hands out a number that is
already taken. There is a regression test for exactly this.

**Cancellation, not deletion.** `voucher.status` goes to `Cancelled`. Every
balance query filters on it. The row, its postings and its allocations all stay.

**`GetAllocations` joins to voucher and filters on Active.** A cancelled receipt
must stop settling the bill it was allocated to, or the outstanding report lies.

## 4.3 Relationships

```
company 1──* ledger          ledger *──1 party (nullable; set for sub-ledgers)
company 1──* voucher         voucher 1──* posting ──* ledger
company 1──* bill            bill 1──* bill_allocation *──1 voucher
party   1──* party_company_link *──1 company
company 1──* bank_account ──1 ledger
```

## 4.4 Indexes

`company(code)`, `ledger(company_id)`, `ledger(party_id)`,
`ledger(company_id, name)` unique, `party(name)` unique,
`voucher(company_id, date)`, `voucher(party_id)`, `voucher(company_id, type)`,
`voucher(company_id, type, voucher_no)` unique, `posting(voucher_id)`,
`posting(ledger_id)`, `bill(company_id, party_id, kind)`,
`bill_allocation(bill_id)`, `audit_log(timestamp_utc)`,
`day_closing(date, company_id)` unique.

## 4.5 Migration strategy

Add a new `Migration` to `Schema.All` with the next version number and the DDL.
Never edit an applied migration. A build that meets a newer schema than it
understands refuses to open the database rather than corrupting it.
