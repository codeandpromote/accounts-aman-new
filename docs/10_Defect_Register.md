# 10. Defect Register

Written for: the client and the reviewer. Required by section 25.

## Found and fixed during development

### DEF-001 — Receipt moved cash even when its bill allocation was rejected
- **Severity:** Critical (wrong balances)
- **Found by:** the reference suite, `guard_rails()` — not by reading the code
- **Symptom:** a receipt whose allocation failed validation had already been
  committed. Cash increased, the party was credited, and the allocation was
  rejected. The books gained money that was never received. The guard-rail
  assertion expected a party balance of −20,000 and got −80,000.
- **Cause:** `_apply_allocations` ran *after* the voucher was committed.
- **Fix:** allocations are now validated and built before the voucher is
  committed, and voucher + bill + allocations are written in one transaction.
  Same change in both the reference engine and `AccountingEngine.cs`.
- **Retest:** reference suite 64/64 pass. Regression test
  `RejectedAllocation_LeavesNoCashBehind` added to the xUnit suite.
- **Status:** Fixed, retested in the reference implementation.

### DEF-002 — Voucher numbering repeated after a cancellation
- **Severity:** High (duplicate voucher numbers)
- **Found by:** review, while writing the schema's unique index
- **Symptom:** `NextVoucherNumber` counted existing vouchers and added one. After
  a cancellation the count dropped and the next voucher was handed a number that
  was already taken, violating `ix_voucher_no`.
- **Fix:** derive from the highest number already used, not a count. A unique
  index on (company, type, voucher_no) enforces it at the database level too.
- **Retest:** `VoucherNumbering_DoesNotRepeatAfterACancellation` added.
- **Status:** Fixed, test written (not yet run).

### DEF-003 — `Encoding.GetEncoding(1252)` throws on .NET 8
- **Severity:** High (every PDF export would fail)
- **Found by:** review
- **Symptom:** code page 1252 is not registered by default on .NET Core / .NET 8.
  The PDF writer would throw on first use.
- **Fix:** use the built-in `Encoding.Latin1`; everything is escaped to ASCII
  first, so it is a faithful encoder.
- **Status:** Fixed.

### DEF-004 — XAML heading class collided with the page-switcher
- **Severity:** Medium (prototype only)
- **Symptom:** `h2.page` inherited `display:none` from the `.page` rule, hiding
  every heading in the prototype.
- **Fix:** renamed the heading class to `.ttl`.
- **Status:** Fixed, verified.

### DEF-005 — Invalid colour literal in MainWindow.xaml
- **Severity:** Medium (would fail XAML compilation)
- **Symptom:** `Foreground="#5E7burn"` — a typo. Well-formed XML, so the XML
  check passed; only a targeted scan of colour literals caught it.
- **Fix:** corrected to `#5E7B96`. A hex-validity scan added to the checks.
- **Status:** Fixed.

### DEF-006 — Dependency on Microsoft.VisualBasic for an input box
- **Severity:** Medium (would fail to compile)
- **Fix:** replaced with `PromptDialog`, built in code.
- **Status:** Fixed.

### DEF-007 — Radio buttons located by walking the visual tree before it existed
- **Severity:** Medium (voucher type would silently fail to switch)
- **Symptom:** `Prepare()` can be called before the page is rendered; a visual
  tree walk finds nothing and reports no error.
- **Fix:** named the buttons in XAML and set them directly.
- **Status:** Fixed.

### DEF-008 — Ambiguous event-handler overloads
- **Severity:** Medium (XAML hookup ambiguity)
- **Symptom:** `OnFilterChanged` existed taking `RoutedEventArgs`,
  `SelectionChangedEventArgs` and `TextChangedEventArgs`; the latter two derive
  from the first.
- **Fix:** removed the base-class overload.
- **Status:** Fixed.

### DEF-009 — Schema forward reference and pragma inside a transaction
- **Severity:** Medium
- **Symptom:** `ledger` referenced `party` before it was created, and
  `journal_mode` was set inside the migration — it cannot be changed inside a
  transaction.
- **Fix:** reordered the DDL; pragmas moved to connection open.
- **Status:** Fixed.

### DEF-010 — `System.IO` not in scope in the WPF project
- **Severity:** Blocks build (38 of 52 first-build errors) — **retested, builds clean**
- **Found by:** the first CI run on a Windows runner
- **Symptom:** `Directory`, `Path`, `File`, `IOException` and
  `FileNotFoundException` all reported as CS0103 "does not exist in the current
  context" — but **only** in `Accounting.Desktop`. The other four projects use
  the same types and compiled clean.
- **Cause:** the SDK's implicit usings cover `System.IO` for a plain
  `net8.0` library but not for the `net8.0-windows` WPF project, and no file
  imported it explicitly.
- **Fix:** explicit `using System.IO;` in the eight affected files. Checked
  first that none of them also import `System.Windows.Shapes`, which would have
  made `Path` ambiguous between `System.IO.Path` and `System.Windows.Shapes.Path`.
- **Status:** Fixed, awaiting the next CI run.

### DEF-011 — `x:Name` shadowed two domain enums
- **Severity:** Blocks build (14 of 52 first-build errors) — **retested, builds clean**
- **Found by:** the first CI run
- **Symptom:** `'StackPanel' does not contain a definition for 'SundryDebtors'`
  and `'ComboBox' does not contain a definition for 'Debtor'`.
- **Cause:** `<StackPanel x:Name="LedgerGroup">` and
  `<ComboBox x:Name="PartyClassification">` generate fields of those names in
  the partial class, which shadow the `LedgerGroup` and `PartyClassification`
  enums. Every `LedgerGroup.SundryDebtors` then resolved against the control.
- **Fix:** renamed the controls to `LedgerGroupPanel` and
  `PartyClassificationBox`, changing only the control references and leaving
  the enum references alone.
- **Note:** the pre-CI static check verified that every `x:Name` *resolved*,
  which it did — it did not check whether a name *collided with a type*. That
  check has been added and now runs over every XAML file.
- **Status:** Fixed, awaiting the next CI run.

### DEF-012 — Nullability mismatch on `CancelEventHandler`
- **Severity:** Low (warning CS8622)
- **Symptom:** `OnClosing(object sender, ...)` does not match the delegate,
  which declares a nullable sender.
- **Fix:** `object? sender`.
- **Status:** Fixed.

### DEF-013 — Test helper generated colliding company codes
- **Severity:** Blocks the test run (3 of 22 tests) — **retested, 22/22 pass**
- **Found by:** the second CI run, once the Desktop project compiled and the
  xUnit suite could execute for the first time
- **Symptom:** `SQLite Error 19: 'UNIQUE constraint failed: company.code'` in
  `Test10`, `Test10b` and `Test11` — the three tests that create two companies.
- **Cause:** **a defect in the test helper, not in the product.**
  `TestBook.AddCompany` derived the code by truncating the name to six
  characters, so `"Company A"` and `"Company B"` both became `"COMPAN"`. The
  unique index on `company.code` rejected the second insert, which is exactly
  what that index exists to do.
- **Fix:** the helper now appends a sequence number (`COMPA1`, `COMPA2`). The
  index is unchanged — it was correct.
- **Status:** Fixed, awaiting the next CI run.

### DEF-014 — Raw SQLite constraint text shown to the operator
- **Severity:** Medium (usability; section 29 requires clear error messages)
- **Found by:** reviewing what DEF-013 would have looked like to a real user
- **Symptom:** entering a duplicate company short code in Masters would show
  `SQLite Error 19: 'UNIQUE constraint failed: company.code'` — a message that
  tells an accounts operator nothing about what to do.
- **Fix:** added `Accounting.Data/FriendlyErrors.cs`, which translates every
  unique and foreign-key constraint in the schema into a plain instruction
  ("A company with that short code already exists… choose a different one"), and
  routed the four master-data save paths through it. Voucher entry already had
  equivalent handling for duplicate voucher numbers.
- **Status:** Fixed.

### DEF-015 — Could not add a party: foreign key violation
- **Severity:** Critical (a core master-data screen was unusable)
- **Found by:** running the application for the first time on Windows
- **Symptom:** saving any new party showed "That record is still being used by
  other entries, so it cannot be changed or removed." The message was wrong and
  the save always failed.
- **Cause:** `MastersPage.OnSaveParty` created each sub-ledger with
  `PartyId = party.Id` and called `SaveLedger` **before** `SaveParty` inserted
  the party row. `ledger.party_id` references `party(id)` with foreign keys on,
  so the insert was rejected. `FriendlyErrors` then translated the foreign-key
  failure with its generic "still in use" wording, which fits a delete but not
  a create.
- **Why 22 passing tests missed it:** `TestBook.LinkParty` calls `AddParty`
  first, so the helper happened to use the correct order. The defect lived
  entirely in the UI path, which nothing had exercised — exactly the risk
  recorded as OPEN-004.
- **Fix:** added `SqliteAccountingStore.SavePartyWithLedgers`, which writes the
  party, then its sub-ledgers, then its links, in one transaction in dependency
  order. The screen now collects the ledgers instead of saving them early. The
  three INSERT statements were extracted into shared private writers so the two
  paths cannot drift.
- **Retest:** two regression tests added —
  `PartyWithSubLedgers_SavesInDependencyOrder` uses the order the screen uses,
  and `FailedPartySave_LeavesNoOrphanLedgers` proves a rejected save rolls the
  sub-ledgers back. A lint fails the build if `OnSaveParty` ever calls
  `SaveLedger` directly again.
- **Status:** Fixed, awaiting CI and a re-test in the running application.

### DEF-016 — Button and navigation text was near-black on navy
- **Severity:** High (the navigation was barely legible)
- **Found by:** the same first run — visible in the screenshot of Masters
- **Symptom:** left-hand navigation labels almost invisible against the navy
  rail; text on primary buttons the same.
- **Cause:** the implicit `<Style TargetType="TextBlock">` set
  `Foreground="{StaticResource Text}"` (#13202E). A control with string content
  renders it through a `ContentPresenter`, which creates a `TextBlock` — and
  that TextBlock picks up the implicit style. In WPF a **style setter beats an
  inherited value**, so the white `Foreground` set on `PrimaryButton` and
  `NavButton` never reached the text.
- **Fix:** removed the `Foreground` setter from the implicit TextBlock style.
  Plain TextBlocks now inherit black, which is what the setter was producing
  anyway; templated content correctly inherits its control's colour.
- **Retest:** a lint now fails the build if an implicit TextBlock style sets
  Foreground. Both new lints were verified by reintroducing the bugs and
  confirming they fire.
- **Status:** Fixed, awaiting visual confirmation on the next build.

### DEF-017 — Application died instantly when opening Bank Book
- **Severity:** Critical (process termination, no error, no log)
- **Found by:** using the application — "open Cash Book, go to Bank Book, it crashed"
- **Symptom:** the window vanished. No dialog, no entry in `Logs/`, nothing in
  the audit trail.
- **Cause:** infinite recursion.
  `BookPage.Refresh()` called `LoadBankAccounts()`, which set
  `AccountFilter.ItemsSource`. That raises `SelectionChanged`, wired to
  `OnFilterChanged`, which calls `Refresh()` — straight back into
  `LoadBankAccounts()`. Each cycle also ran a database query, so it got slower
  and then died.
- **Why there was no error message:** the recursion ends in a
  `StackOverflowException`, which **cannot be caught** in .NET. `try/catch` does
  not see it and neither does `App.DispatcherUnhandledException`. The runtime
  terminates the process immediately. Any crash with no dialog and no log entry
  should be suspected as this.
- **Why Cash Book was fine:** `LoadBankAccounts` only runs in Bank mode.
- **Fix:** a `_refreshing` re-entrancy guard around `Refresh`, and the bank list
  is now rebuilt only when the company actually changes rather than on every
  refresh (which also stops it resetting the user's filter selection).
- **Retest:** a lint now follows `Refresh`'s call graph and fails the build if it
  writes to a control whose handler leads back to `Refresh`, unless the page
  carries a guard. Verified by stripping the guard and confirming it fires.
- **Status:** Fixed, awaiting confirmation in the running application.

An audit of the other twelve screens found no second instance of this pattern.

### DEF-018 — Day Book defaulted to posting-level detail
- **Severity:** Low (not a defect in the figures; a poor default)
- **Raised by:** "why is the Day Book showing the same value twice, one debit
  one credit?"
- **Assessment:** the figures were **correct**. Section 16 specifies the Day Book
  with Debit and Credit columns, which means one line per posting, and every
  voucher has at least two. The pairs in the reported screen all balanced, and
  the totals agreed at 17,10,000 on each side.
- **But the default was wrong.** Tally's Day Book shows one line per voucher and
  expands to ledger detail on request. Showing the expanded form first makes the
  common task - scanning what was entered today - harder than it should be.
- **Change:** a View selector with **Summary** (one line per voucher, single
  Amount column) as the default and **Detailed (Dr/Cr)** for the posting-level
  view. Exports follow whichever is on screen, so a printed day book matches what
  was being looked at. Day-end archives keep the detailed form, which is what an
  audit trail needs.
- **Also fixed:** within a voucher, debits now sort before credits. A sales
  voucher was listing its credit first, which reads oddly to an accountant.
- **Caught while building it:** the first version of the summary's Particulars
  column produced "General Expenses and 1 more" and "h1 and 1 more", where the
  "1 more" was the cash or bank account already named in the Mode column.
  Particulars now excludes cash, bank and the party itself, so a payment reads
  "General Expenses", a cash sale "Sales", and a plain receipt the party name.
- **Status:** Done, awaiting confirmation on screen.

### Known fragility, not currently breaking
Resolved: the six `x:Name="Grid"` DataGrids were renamed to `ResultGrid`, and
`build/check_xaml.py` now fails the build if any `x:Name` shadows a type.

## Carried into testing — known, not yet addressed

### OPEN-001 — CLOSED. The whole solution compiles.
- Second CI run (19 Dec 2026): all six projects, including
  `Accounting.Desktop`, built clean on a Windows runner. No second wave of
  errors appeared behind the CS0103 failures.

### OPEN-002 — CLOSED. xUnit suite 22 of 22 passing.
- Third CI run (19 Dec 2026): all 22 tests passed, and the publish step — which
  only runs after a green test run — produced `AccountingSoftware.exe`
  (66.7 MB, self-contained win-x64).
- The C# engine and the Python reference implementation now agree on every
  section 26 scenario, independently calculated.

### OPEN-003 — Section 26 tests 12 and 13 not run
- **Severity:** Blocks release
- Need Windows and two physical pendrives. Procedures in `09_QA_Test_Plan.md`.
- **This is now the critical path.** Everything that can be proven without
  hardware has been proven.

### OPEN-004 — UI code paths barely exercised
- **Severity:** Blocks release
- The engine is validated. The screens are not. The first five minutes of real
  use found two defects (DEF-015, DEF-016), one of them critical, in code that
  22 green tests had declared fine. Treat every screen as untested until
  somebody has clicked through it.

### OPEN-005 — No year-end rollover
- **Severity:** Low; out of specified scope
- Only day-end closing was specified. Raise with the client if closing stock or
  a profit-and-loss transfer is wanted at year end.

### OPEN-006 — No intercompany elimination
- **Severity:** Low; out of specified scope
- Section 20 asks for it "where applicable"; no intercompany trading was
  described. Raise if the group trades internally.
