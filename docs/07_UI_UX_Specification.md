# 7. UI / UX Specification

Written for: the client approving the design (section 22.5) and the developer
maintaining it.

**Open `prototype/ui-prototype.html` in a browser to see all of this working.**

## 7.1 Design system

Defined once in `src/Accounting.Desktop/Styles/Theme.xaml`.

| Token | Value | Used for |
|---|---|---|
| Navy | `#0F2742` | Navigation, headings, primary buttons |
| Navy dark / light | `#091A2D` / `#1B3B5F` | Rail footer, hover, F-key bar |
| Accent | `#C8921A` | Active nav marker, brand line |
| Paper / Surface | `#F6F7F9` / `#FFFFFF` | Page background, cards |
| Positive | `#0F7A4A` | Receipts, inflow, debtors |
| Negative | `#B3261E` | Payments, outflow, creditors |
| Warning | `#9A6400` | Discount, advances, cautions |
| UI font | Segoe UI | All text |
| Numeric font | Consolas | **Every figure** |

Figures are set in a monospaced font and right-aligned so columns of digits line
up — the single most important readability decision for someone reading ledgers
all day.

Deliberately absent, per section 22.1: gradients, animations, shadows beyond a
hairline border, and colour used decoratively. Green and red mean money in and
money out, nowhere else.

## 7.2 Navigation

A fixed 208px navy rail, grouped:

- **(main)** Dashboard · Voucher Entry · Day Book · Cash Book · Bank Book · Daily Rokad
- **RECEIVABLES** Party Ledger · Outstanding Bills · Sundry Debtors · Sundry Creditors
- **SYSTEM** Reports · Masters · Backup & Restore · Day-End Closing · Settings

Top bar: company selector, today's date, Backup Now, Lock, Exit.
Rail footer: last and next backup time — gold when a backup has failed.
Bottom bar: F-key shortcuts, as a Tally operator expects.

## 7.3 Keyboard first (section 22.3)

| Key | Action |
|---|---|
| F4 / F5 / F6 / F7 / F8 / F9 | Contra / Payment / Receipt / Journal / Sales / Purchase |
| Ctrl+S | Save the voucher |
| Ctrl+P | Print the current screen |
| Tab | Move through fields in entry order |

Voucher numbers are generated automatically. Party dropdowns are type-to-search.
Amount fields are taller, monospaced and right-aligned. The entered amount is
echoed in words beneath the narration.

## 7.4 Screens

| Screen | What it does |
|---|---|
| **Login / First-run** | Device check before the database opens; first-run creates the administrator and shows the recovery key once, behind a confirmation tick |
| **Dashboard** | Ten tiles, a 7-day inflow/outflow chart drawn without any chart library, company-wise outstanding, recent transactions, quick actions |
| **Voucher Entry** | Changes shape with the voucher type rather than greying out fields. Receipt and Payment show the bill-allocation grid |
| **Day Book** | Every posting line, filterable by date, type, party and free text; double-click opens the voucher |
| **Cash Book / Bank Book** | Opening, running balance, closing; one screen serves both so their arithmetic cannot drift |
| **Daily Rokad** | Two-sided JAMA / NAAM, both sides footing to the same figure |
| **Party Ledger** | Running balance plus pending bills; across the group it keeps the company on every row |
| **Outstanding Bills** | Every unsettled bill with received, discount, days pending, ageing filter |
| **Sundry Debtors / Creditors** | Party-wise summary, on separate screens, never netted |
| **Reports** | Seventeen report cards, each View / Excel / PDF, plus Export All to one workbook |
| **Masters** | Companies, Parties, Ledger Heads, Bank Accounts in four tabs |
| **Backup & Restore** | Status, the same-drive warning, list with checksums, verify, restore, export elsewhere |
| **Day-End Closing** | Preview with trial-balance check, close, reopen with a reason, archive history |
| **Settings** | Device info, change password, rotate recovery key, audit trail, administrator data controls |

## 7.5 The bill-allocation grid — the screen that matters most

Section 10 calls this one of the most important features. For the selected
party it lists every outstanding bill with: bill date, bill number, bill amount,
already received, outstanding, days pending, **amount to apply**, **discount**,
and status.

- Typing an amount ticks the row automatically.
- **Auto-Allocate (Oldest First)** fills the grid the way an accounts office
  does by default.
- A live summary strip shows voucher amount, allocated, discount applied and
  unallocated.
- Unallocated turns gold and says, in words, that the remainder will be held as
  an advance. Over-allocation turns red and blocks the save.

## 7.6 Error messages

Written for the operator at the counter, not the developer. They say what is
wrong and what to do:

> "Bill INV-00897 has only 2,00,000.00 outstanding, but 2,50,000.00 is being
> applied to it."

> "A journal cannot post to 'Cash in Hand'. Use Receipt, Payment or Contra so
> the movement shows in the cash book."

> "19-12-2026 has been closed. Reopen the day from Day-End Closing before
> entering or correcting anything on it."

## 7.7 Accessibility and screen size

Designed for 1366×768 upward; the shell is maximised by default. Body text is
12.5px with a minimum 11px, well above the "tiny fonts" section 22.1 warns
against. Every control is reachable by keyboard. Colour is never the only signal
— status pills carry words as well as colour.
