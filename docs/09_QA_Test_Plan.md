# 9. QA Test Plan

Written for: whoever tests this on Windows. Required by sections 25 and 26.

## 9.1 Automated — section 26 scenarios

| ID | Scenario | Reference suite (Python) | xUnit suite (C#) |
|---|---|---|---|
| T1 | Credit sales 10,00,000 | **PASS** | written, not run |
| T2 | Partial receipt 4,00,000 → 6,00,000 outstanding | **PASS** | written, not run |
| T3 | Further 2,00,000 → 4,00,000 outstanding | **PASS** | written, not run |
| T4 | Final 4,00,000 → fully paid, trial balance agrees | **PASS** | written, not run |
| T5 | 95,000 received + 5,000 discount → bill nil, cash 95,000 | **PASS** | written, not run |
| T6 | One receipt across three bills | **PASS** | written, not run |
| T7 | Advance receipt, no invoice touched | **PASS** | written, not run |
| T8 | Cash book 1,00,000 + 5,00,000 − 3,00,000 = 3,00,000 | **PASS** | written, not run |
| T9 | Bank-to-bank transfer, combined unchanged, no income | **PASS** | written, not run |
| T10 | Two companies stay separate, combine correctly | **PASS** | written, not run |
| T11 | One party across two companies | **PASS** | written, not run |
| T12 | Backup and restore | **NOT RUN** — manual, see 9.3 | n/a |
| T13 | Pendrive protection | **NOT RUN** — manual, see 9.3 | n/a |
| T14 | Day-end closing, next day's opening | **PASS** | written, not run |

Plus guard rails: unbalanced journal refused, journal-to-cash refused,
over-allocation refused, settling another party's bill refused, overpayment
becomes an advance, cancelled voucher stops counting but stays, voucher
numbering does not repeat after a cancellation, and rejected allocation leaves
no cash behind.

**Reference suite total: 64 of 64 assertions pass.** Run it yourself:

```
cd tests/reference && python3 validate_scenarios.py
```

## 9.2 Static checks already run

| Check | Result |
|---|---|
| Every XAML file is well-formed XML | 15/15 pass |
| Every `x:Name` used in code-behind exists in its XAML | pass |
| Every event handler named in XAML exists in code-behind | pass |
| Every colour literal is valid hex | pass (one typo found and fixed) |
| PDF writer: xref offsets, stream lengths, object graph, page count | pass, verified by an independent parser |
| Prototype HTML: section/nav wiring, tag balance, no external refs | pass (one CSS collision found and fixed) |

## 9.3 Manual tests — require Windows and a real pendrive

### T12 — Backup and restore
1. Create a company, a party and three vouchers. Note the trial balance.
2. Wait six minutes. Confirm an automatic backup appears with a `.sha256` file.
3. Enter two more vouchers.
4. Backup & Restore → select the earlier backup → Verify. Expect "matches".
5. Restore it. Type `RESTORE` when asked. The application closes.
6. Reopen. **Expect:** the two later vouchers are gone, the first three are
   intact, the trial balance matches step 1, and a RestorePoint backup of the
   newer state exists.

### T13 — Pendrive protection
1. Start the application from the authorised drive. Expect normal sign-in.
2. Copy the whole `Accounting_USB` folder to a second pendrive and run it there.
   **Expect:** refused, with a message about the data having been copied.
3. Run from the authorised drive but enter the wrong password.
   **Expect:** refused. Confirm the message does not reveal whether the drive or
   the password was wrong.
4. Five wrong passwords in a row. **Expect:** account locked for five minutes.
5. Plug the authorised drive into a different PC so it gets a different drive
   letter. **Expect:** opens normally — identity must not depend on the letter.

### T15 — USB removal (section 4.5)
1. With the application open, pull the pendrive out.
   **Expect:** red banner within ~2 seconds; saving is refused.
2. Reconnect the same drive. **Expect:** banner clears, integrity check passes.
3. Reconnect a *different* drive. **Expect:** stays blocked, wrong-drive message.
4. Pull the drive out **during** a save, ten times.
   **Expect:** the database still opens, integrity check passes, and the trial
   balance still agrees. A part-written voucher must be absent, not half there.

### T16 — Day-end closing
1. Enter vouchers for a day. Close the day.
2. **Expect:** `Daily_Closing/<date>/` with metadata, snapshot and per-company
   reports in both formats.
3. Try to enter a voucher dated to that day. **Expect:** refused with a message.
4. Reopen the day with a reason. Enter the voucher. **Expect:** allowed, reason
   in the audit trail, original archive folder unchanged.
5. **Expect:** the next day's opening cash equals the closed day's closing cash.

### T16b — Navigation (regression for DEF-017)
Open every screen in the left-hand menu in turn, then go back through them in
reverse order, with a company selected and again with "All Companies".
**Expect:** no crash, and each screen shows data for the selected company.
Pay particular attention to Cash Book then Bank Book, which is where the
recursion crash occurred.

A crash with **no error dialog and nothing written to `Logs/`** is almost
certainly a `StackOverflowException` from this class of recursion; .NET cannot
catch it, so nothing is recorded. Confirm it in Windows Event Viewer
(Windows Logs -> Application) and report which screen you were opening.

### T17 — Reports
For each of the seventeen reports: View, Excel, PDF.
**Expect:** the PDF opens in a reader, is paginated with repeated headers and
page numbers; the Excel has real numbers in cells (not text), sortable, with
totals; the figures match the on-screen grid exactly.

### T18 — Clean machine
Run the EXE on a Windows PC that has never had .NET installed, with networking
disabled. **Expect:** it starts and works. If it demands a runtime, the publish
was not self-contained.

## 9.4 Defect reporting

Record: ID, test, expected, actual, severity, steps to reproduce, screenshot or
log. Add to `10_Defect_Register.md`. Critical and High block release.
