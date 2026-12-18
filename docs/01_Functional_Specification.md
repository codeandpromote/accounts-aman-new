# 1. Functional Specification & Scope Checklist

Written for: the client's reviewer and any developer picking this project up.

Every module required by section 3 of the master prompt, with where it is
implemented and whether it is complete.

## 1.1 Included modules

| # | Module | Where | Status |
|---|---|---|---|
| 1 | Dashboard | `Views/DashboardPage` | Complete |
| 2 | Company Management | `Views/MastersPage` (Companies tab) | Complete |
| 3 | Party Management | `Views/MastersPage` (Parties tab) | Complete |
| 4 | Ledger Management | `Views/MastersPage` (Ledger Heads tab) | Complete |
| 5 | Cash Book | `Views/BookPage` (Cash mode) | Complete |
| 6 | Bank Book | `Views/BookPage` (Bank mode) | Complete |
| 7 | Sales Entry | `Views/VoucherEntryPage` (F8) | Complete |
| 8 | Money Received / Receipt | `Views/VoucherEntryPage` (F6) | Complete |
| 9 | Payment Entry | `Views/VoucherEntryPage` (F5) | Complete |
| 10 | Journal Entry | `Views/VoucherEntryPage` (F7) | Complete |
| 11 | Contra / Cash-Bank Transfer | `Views/VoucherEntryPage` (F4) | Complete |
| 12 | Bill-Wise Outstanding | `Views/OutstandingPage`, allocation grid in voucher entry | Complete |
| 13 | Discount Allowed | Engine posting rules + `ReportBuilder.DiscountAllowed` | Complete |
| 14 | Sundry Debtors | `Views/SundrySummaryPage` (Receivable) | Complete |
| 15 | Party Ledger | `Views/PartyLedgerPage` | Complete |
| 16 | Company-Wise Reports | `ReportBuilder.CompanySummary` | Complete |
| 17 | Combined Group Reports | `ReportBuilder.GroupSummary` | Complete |
| 18 | Day Book | `Views/DayBookPage` | Complete |
| 19 | Backup and Restore | `Views/BackupPage`, `BackupService` | Complete |
| 20 | Security and Application Locking | `LoginWindow`, `DeviceBinding`, `ApplicationGate` | Complete |
| 21 | Excel, PDF and Print Reports | `Accounting.Reports` | Complete |

Added beyond the numbered list, because section 8 requires payable balances and
section 15's five voucher types could not produce them:

| Module | Rationale |
|---|---|
| Purchase Entry (F9) | Section 8 requires payables shown separately from receivables. Confirmed in scope by the client on 2026-12-18. |
| Sundry Creditors | The payable mirror of Sundry Debtors. |
| Daily Rokad | Section 19, listed there but not in the section 3 module list. |
| Day-End Closing | Section 5.2. |
| Trial Balance | Not requested. Included because sections 23 and 25 require proof the books balance, and that proof has to be visible somewhere. |

## 1.2 Explicit exclusions — confirmed absent

Verified by searching the source: no inventory, stock, warehouse, production,
payroll, employee, HR, loan or loan-repayment module exists. No CRM. No GST
computation or return filing: GSTIN is captured as a data field on companies and
parties only, as section 3 permits and section 9 implies.

## 1.3 The questions the software is designed to answer

Section 2 frames the product around nine questions. Each maps to a screen:

| Question | Answered by |
|---|---|
| How much money came in? | Dashboard tiles, Cash Book, Day Book |
| How much money went out? | Dashboard tiles, Cash Book, Day Book |
| Which party purchased goods? | Sales Register, Party Ledger |
| How much has been received from each party? | Party Ledger, Sundry Debtors |
| Which bills are still outstanding? | Outstanding Bills, Bill-Wise Outstanding report |
| How much discount has been allowed? | Dashboard tile, Discount Allowed report |
| What is the cash and bank balance? | Dashboard, Cash Book, Bank Book |
| What is each company's position? | Company Summary |
| What is the group's position? | Combined Group Summary |

## 1.4 Business rules the prompt left open, and the decision taken

| Gap | Decision | Why |
|---|---|---|
| Party belongs to one company, or many? | One group-wide party master, one sub-ledger per company per side | Section 8 demands both "not recreated for every company" and "separately identifiable" balances. A master plus sub-ledgers is the only shape that satisfies both. |
| Can a journal touch cash or bank? | No, refused by default | Traditional practice. A cash movement hidden in a journal never reaches the cash book, which breaks section 12. |
| What happens to an overpayment? | Held as a credit (advance) on the party | Section 10.6 requires it. A negative bill would be meaningless. |
| Editing a posted voucher? | The original is cancelled and a replacement posted; both stay | Section 23 forbids silently rewriting history. |
| Cancelling a bill that is part-settled? | Refused until its receipts are cancelled first | Otherwise an allocation would point at a bill that no longer counts. |
| Year-end rollover? | **Not built.** Only day-end closing is specified. | Section 5.2 defines day-end only. Opening balances derive from postings, so a new financial year needs no rollover posting — but if the client wants closing stock / P&L transfer at year end, that is a separate piece of work to be scoped. |
| Intercompany eliminations? | Transactions keep their company; no automatic elimination | Section 20 says apply elimination "only in consolidated reports where applicable". No intercompany trading was described, so nothing is eliminated. Flag this if the group trades internally. |
