# Production Release Checklist

Written for: whoever signs off the handover. Required by section 30.

Nothing is ticked here that has not actually been done. Items marked
**NOT DONE** are the honest current state.

## A. Build

- [x] Solution compiles with no errors — CI, all six projects
- [x] Compiles with no new warnings
- [x] `AccountingSoftware.exe` published self-contained, single file (66.7 MB)
- [ ] **NOT DONE** — Runs on a Windows PC that has never had .NET installed (T18)
- [ ] **NOT DONE** — Runs with networking disabled

## B. Accounting correctness

- [x] Reference implementation: **64 of 64 assertions pass**
- [x] Section 26 tests 1–11 and 14 pass in the reference implementation
- [x] xUnit suite executed and passing — 22 of 22, CI
- [ ] **NOT DONE** — Section 26 figures re-derived independently by a reviewer
      who has not read the assertions
- [ ] **NOT DONE** — Trial balance verified after a full day of realistic entry
- [ ] **NOT DONE** — Test 12 (backup and restore)
- [ ] **NOT DONE** — Test 13 (pendrive protection)

## C. Security

- [x] Passwords hashed with PBKDF2-SHA256, 210,000 iterations, per-user salt
- [x] Database encrypted with SQLCipher AES-256
- [x] No master password or back door anywhere in the source
- [x] Device validated before the database is opened
- [x] Limitations of USB identification documented and shown to the client
- [ ] **NOT DONE** — Recovery-key flow exercised end to end on real hardware
- [ ] **NOT DONE** — Confirmed no business data is written outside the pendrive
      (watch the filesystem during a full session)
- [ ] **NOT DONE** — USB removal during a save, ten times, database still sound

## D. Backup

- [x] Five-minute automatic backup implemented via SQLite's backup API
- [x] Each backup checksummed; a corrupt source refuses to back up
- [x] Failures surfaced to the operator and audited
- [x] Same-drive limitation shown on screen, in the manual and in START HERE.txt
- [ ] **NOT DONE** — Six-minute observation confirming a backup appears
- [ ] **NOT DONE** — Restore verified to reproduce balances exactly
- [ ] **NOT DONE** — Day-end folder contents verified

## E. Reports

- [x] All seventeen reports implemented
- [x] Excel writes real numbers in cells, not text
- [x] PDF structure validated against an independent parser
- [ ] **NOT DONE** — Every report opened in Excel and a PDF reader
- [ ] **NOT DONE** — Pagination, headers and page numbers checked on a long report
- [ ] **NOT DONE** — Report figures reconciled against the on-screen grids

## F. UI

- [x] Design system implemented from one resource dictionary
- [x] Clickable prototype produced for approval
- [x] Keyboard shortcuts implemented
- [ ] **NOT DONE** — **Client approval of the design (section 22.5)**
- [ ] **NOT DONE** — Every screen opened and every button pressed
- [ ] **NOT DONE** — Tab order checked on the entry screens
- [ ] **NOT DONE** — Checked at 1366×768

## G. Documentation

- [x] Functional specification and scope checklist
- [x] Technology decision document
- [x] Accounting engine specification
- [x] Database schema
- [x] Security design, including disclosed weaknesses
- [x] Backup and day-end design
- [x] UI/UX specification
- [x] Multi-agent validation plan, honestly describing how this was produced
- [x] QA test plan with manual procedures
- [x] Defect register
- [x] User manual
- [x] Administrator guide
- [x] Installation instructions
- [x] This checklist

## H. Handover

- [ ] **NOT DONE** — Pendrive prepared and first run completed
- [ ] **NOT DONE** — Recovery key written down by the client and stored off the drive
- [ ] **NOT DONE** — Client shown: the recovery-key consequence, the same-drive
      backup limitation, and the spoofability of device binding
- [ ] **NOT DONE** — Operator walked through a day's entry and day-end closing
- [ ] **NOT DONE** — Off-drive backup routine agreed and diarised

---

## Sign-off

Release is permitted only when every Critical and High defect is closed and
sections A, B and C are fully ticked.

| Role | Name | Date | Signature |
|---|---|---|---|
| Developer | | | |
| QA | | | |
| Accounting validator | | | |
| Client | | | |

**As at 19 December 2026 this build is NOT releasable, but the remaining work
is now all hardware testing.**

Proven by CI: the solution compiles, all 22 accounting tests pass, the C# engine
agrees with the independent reference implementation on every section 26
scenario, and a self-contained executable is produced.

Not proven, and only provable with a Windows PC and two pendrives: that the
application starts, that any screen works, that the pendrive lock behaves, that
backup and restore round-trips, and that pulling the drive out mid-save leaves
the books intact. Until someone does that, nothing is known about how this
behaves as a running program.
