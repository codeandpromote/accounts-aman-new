# Accounting USB Software

A portable, offline, multi-company accounting application for Windows, built to
`# MASTER DEVELOPMENT PROMPT.md`. It runs from an authorised password-protected
pendrive, keeps cash and bank books, party ledgers and Tally-style bill-wise
settlement, and produces Excel and PDF reports per company and for the group.

---

## Status, stated plainly

**What has been written:** the complete application — domain model, double-entry
accounting engine, encrypted SQLite store, security and device binding, five-minute
backup service, day-end closing, Excel and PDF report generation, and fifteen WPF
screens. Plus the build scripts, the test suite and this documentation.

**What has been verified, and how:**

| Check | Result |
|---|---|
| Accounting posting rules against all runnable section 26 scenarios | **64 of 64 assertions pass** (`tests/reference/validate_scenarios.py`, actually executed) |
| PDF writer output structure — xref offsets, stream lengths, object graph | **Valid**, confirmed by an independent parser |
| Every XAML `x:Name` and event handler resolves in code-behind | **15 of 15 view pairs clean** |
| Every XAML file is well-formed | **Pass** |
| Compilation of the whole solution on Windows | **Pass** — CI, all six projects |
| xUnit suite (the section 26 scenarios in C#) | **19 of 22 pass**; the 3 failures were a test-helper bug, now fixed, awaiting re-run |

**What has NOT been verified, and why.** The project was written on macOS,
where the .NET SDK could not be installed (the organisation's network allowlist
blocks the download) and WPF does not build in any case. GitHub Actions on a
Windows runner now does the compiling. Outstanding:

- **`AccountingSoftware.exe` has not been produced yet.** CI publishes it as a
  build artifact once the test suite is fully green.
- **3 of 22 xUnit tests were failing** on the last run, all from one bug in the
  test helper (DEF-013), now fixed and awaiting re-run. Every accounting
  assertion that ran, passed.
- **Nothing has been run on real hardware.** Section 26 tests 12 (backup and
  restore) and 13 (pendrive protection), plus USB-removal and clean-machine
  testing, need Windows and two physical pendrives. Procedures are in
  `docs/09_QA_Test_Plan.md`; they are **NOT RUN**.
- **No UI code path has been exercised.** The engine is validated; the code that
  reads values off a screen and calls it is not.

Section 30 forbids claiming production readiness on untested work, so that is
not claimed here. `docs/RELEASE_CHECKLIST.md` lists precisely what still has to
pass, and `docs/10_Defect_Register.md` records every defect found so far — four
of them caught by CI, which is why it is wired up.

---

## See the design without building anything

Open **`prototype/ui-prototype.html`** in any browser. It is the section 22.5
approval gate: ten clickable screens using the exact colours, typography and
layout of the WPF application, with realistic data. No internet needed.

---

## Build it

### Option A — GitHub Actions (no Windows PC needed)

Push this folder to a repository. `.github/workflows/build.yml` compiles it on a
Windows runner, runs both test suites, and uploads a ready-to-copy pendrive
package as a build artifact. Tag a commit `v1.0.0` to get a downloadable
release. See `docs/CI_BUILD.md`.

Expect the first run to fail with compile errors — that log is the to-do list.

### Option B — locally on Windows

On a **Windows 10/11 PC with the [.NET 8 SDK](https://dotnet.microsoft.com/download)**
and an internet connection (needed once, for NuGet packages — the finished
pendrive never needs it):

```
build\Build_Windows_EXE.bat      REM restores, runs the tests, publishes the EXE
build\Make_Pendrive.bat E:       REM lays out the pendrive on drive E:
```

The build script **stops if the tests fail**, deliberately.

Then run `E:\Accounting_USB\Application\AccountingSoftware.exe` and complete
first-time setup on the machine that will use it.

---

## Layout

```
Accounting_USB_Software/
├── AccountingSuite.sln
├── src/
│   ├── Accounting.Core/        Domain, double-entry engine, reporting services
│   ├── Accounting.Data/        Encrypted SQLite, backups, day-end, drive watchdog
│   ├── Accounting.Security/    Password hashing, device binding, key management
│   ├── Accounting.Reports/     Report definitions, Excel and PDF writers
│   └── Accounting.Desktop/     WPF application (15 screens)
├── tests/
│   ├── Accounting.Tests/       xUnit suite — the section 26 scenarios
│   └── reference/              Independent Python reference engine (RUN, PASSING)
├── prototype/ui-prototype.html The UI approval prototype
├── build/                      Windows build and pendrive scripts
└── docs/                       Specification, design, QA and user documentation
```

---

## Three things the client must be told

These are requirements of the specification itself (sections 4.3, 4.4 and 5.3),
not caveats added afterwards:

1. **Losing both the password and the recovery key is final.** The database is
   encrypted. There is no master password and no back door, because section 4.4
   forbids one. Nobody can recover the data — not the developer, not Microsoft.

2. **Device binding stops copying, not a determined attacker.** USB volume and
   hardware serials can be changed or emulated. The check defeats a casual
   folder copy to another stick. The real protection for the data is the
   encryption, not the device lock.

3. **Backups on the same pendrive do not survive losing the pendrive.** They
   protect against a wrong entry, a deletion or a damaged file. If the drive is
   lost, stolen or breaks, the backups go with it. Use
   *Backup & Restore → Export to Another Location* regularly.

---

## Documentation

| Document | Covers |
|---|---|
| `docs/01_Functional_Specification.md` | Scope checklist, every module mapped to the prompt |
| `docs/02_Technology_Decision.md` | Section 28 — framework, database, encryption, packaging |
| `docs/03_Accounting_Engine_Specification.md` | The posting rules, in full |
| `docs/04_Database_Schema.md` | Tables, relationships, migration strategy |
| `docs/05_Security_Design.md` | Passwords, encryption, device binding, USB removal |
| `docs/06_Backup_And_DayEnd.md` | Five-minute backups, day-end archive, restore |
| `docs/07_UI_UX_Specification.md` | Design system and every screen |
| `docs/08_MultiAgent_Validation_Plan.md` | Sections 24 and 25 — who checks what |
| `docs/09_QA_Test_Plan.md` | Section 26 scenarios plus the manual Windows tests |
| `docs/10_Defect_Register.md` | Defects found and their resolution |
| `docs/USER_MANUAL.md` | For the accounts operator |
| `docs/ADMINISTRATOR_GUIDE.md` | For whoever holds the password |
| `docs/INSTALLATION.md` | Build, deploy, first run |
| `docs/RELEASE_CHECKLIST.md` | What must pass before this is given to the client |
| `docs/CI_BUILD.md` | Building the EXE on GitHub Actions |
