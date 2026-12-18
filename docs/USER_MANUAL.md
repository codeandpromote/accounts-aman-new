# User Manual

Written for: the accounts operator using this software every day. No technical
knowledge is assumed.

---

## 1. Starting the software

Plug in the pendrive. Open the **Application** folder and double-click
**AccountingSoftware.exe**. Type your password and press Enter.

If it says this is not the authorised pendrive, you are using a copy. Use the
original drive.

**Keep the pendrive plugged in the whole time you are working.** If you pull it
out, a red bar appears and the software stops accepting entries until you plug
it back in. Anything already saved is safe.

---

## 2. The screen

- **Left:** the menu.
- **Top:** which company you are working in, and today's date. Change the
  company here — every screen follows it.
- **Bottom:** the F-key shortcuts.
- **Bottom left:** when the last backup ran. If it turns gold, something is
  wrong with backups — tell your administrator.

---

## 3. Entering transactions

Press the F-key, or click Voucher Entry.

| Key | Use it for |
|---|---|
| **F6** | Money received from a customer |
| **F5** | Money paid out |
| **F8** | A sales bill |
| **F9** | A purchase bill |
| **F4** | Moving money between cash and bank, or between banks |
| **F7** | An adjustment between ledgers |

The voucher number fills in by itself. Move between boxes with **Tab**. Save
with **Ctrl+S**.

### Entering a sales bill (F8)
Choose the customer, enter the gross amount and any discount on the invoice,
write a narration, save. Leave the cash/bank box empty for a credit sale — the
software then creates an outstanding bill for the customer. For a cash sale,
choose where the money went.

### Receiving money and clearing bills (F6)

This is the most important screen.

1. Choose the customer. Their outstanding bills appear at the bottom.
2. Choose where the money came in — cash or which bank.
3. Enter the amount received.
4. Enter a discount if you allowed one.
5. In the bill list, enter how much to put against each bill. Ticking happens
   automatically as you type. Or press **Auto-Allocate (Oldest First)** to let
   the software fill it in, oldest bill first.
6. Check the strip at the bottom: amount, allocated, discount, unallocated.
7. Save.

**Part payment:** put less than the full amount against a bill. It shows as
*Partly Paid* with the balance still outstanding.

**One payment, several bills:** spread the amount across as many bills as you
like.

**Money received before the bill exists:** just save the receipt without
allocating anything. It is held as an **advance** against that party and can be
applied later.

**Discount:** enter it in the Discount box and against the bill. The bill closes
at its full value, but only the actual money shows in the cash book. Discount is
never counted as cash received.

### Paying someone (F5)
Either choose a supplier — and clear their bills exactly as above — **or**
choose an expense head for a direct expense like freight or office costs. One
or the other, not both.

### Moving money (F4)
Choose the account the money leaves and the account it goes into. This never
counts as income or expense.

---

## 4. Looking things up

| Question | Screen |
|---|---|
| What happened today? | Day Book |
| What is in the cash box? | Cash Book |
| What is in the bank? | Bank Book |
| Today's cash sheet, Jama and Naam | Daily Rokad |
| Everything about one party | Party Ledger |
| Which bills are unpaid? | Outstanding Bills |
| Who owes us, overall? | Sundry Debtors |
| Who do we owe? | Sundry Creditors |

Double-click any row to open the voucher behind it.

---

## 5. Reports

**Reports** lists every report. Each has **View**, **Excel** and **PDF**. Set
the date range at the top first. Files are saved into the **Reports** folder on
the pendrive, and you are offered the chance to open them.

**Export All** puts every report into one Excel workbook, a sheet each.

---

## 6. Correcting a mistake

Open the voucher (double-click it in the Day Book), change it, save. The
original is kept, marked cancelled, and the corrected one is posted. Nothing is
ever quietly erased — that is deliberate, so the records can always be explained.

To remove a voucher entirely, open it and press **Cancel Voucher**. You must
give a reason, which is recorded.

If the software says a bill has already been part-settled, cancel the receipts
against it first.

If the software says the day has been closed, ask your administrator to reopen
that day.

---

## 7. End of day

1. Check the Daily Rokad: the closing cash should match the cash box.
2. Go to **Day-End Closing**, pick the date, press **Close This Day**.
3. The software saves a dated folder with a snapshot and all that day's reports.

If it warns that the books do not balance, **stop and find the problem** before
closing. Tell your administrator.

Tomorrow's opening balance is always yesterday's closing balance. You never type
it in.

---

## 8. Finishing

Press **Exit**. The software takes one last backup and closes the database
safely. Only then remove the pendrive.

---

## 9. Things to remember

- Backups happen by themselves every five minutes onto this same pendrive.
- **Those backups will not save you if the pendrive is lost or breaks.** Ask
  your administrator to export a copy elsewhere regularly.
- Never lend the pendrive. Everything is on it.
- If you forget your password, only the recovery key can open the data. If both
  are lost, nobody can get the data back.
