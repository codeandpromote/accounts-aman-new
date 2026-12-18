# Installation & Build Instructions

Written for: the developer producing the pendrive.

## 1. What you need

- A **Windows 10 or 11** PC (WPF does not build anywhere else).
- The **.NET 8 SDK** — https://dotnet.microsoft.com/download
- An internet connection **for the build only**, to download NuGet packages.
  The finished pendrive never needs one.
- A pendrive, 4 GB or more. USB 3.0 is noticeably faster in use.

## 2. Build

```
cd Accounting_USB_Software
build\Build_Windows_EXE.bat
```

The script restores packages, **runs the accounting tests, and stops if any
fail**, then publishes a self-contained single-file executable to
`build\output\AccountingSoftware.exe`.

If it stops on test failures, do not work around it. Section 30 forbids shipping
a build whose accounting tests have not passed.

### Expect compile errors on the very first build

This code has never been compiled — it was written on macOS, where the .NET SDK
could not be installed and WPF does not build. Fix what the compiler reports,
rebuild, and record anything substantive in `10_Defect_Register.md`.

## 3. Prepare the pendrive

```
build\Make_Pendrive.bat E:
```

Use the actual drive letter. The script creates the folder structure from
section 4.2 and copies the application and the manual onto it.

It deliberately does **not** create the administrator account or register the
drive. That happens on first run, so the password and the recovery key are only
ever known to the client.

## 4. First run, on the client's machine

1. Plug in the pendrive.
2. Run `Accounting_USB\Application\AccountingSoftware.exe`.
3. Create the administrator user name and password.
4. **Write down the recovery key shown on the next screen.** It is shown once.
   Store it somewhere other than the pendrive.
5. Create the first company in **Masters**. The standard ledger heads are
   created automatically.
6. Add bank accounts and parties.

## 5. Verify the installation

Work through `09_QA_Test_Plan.md` section 9.3 — at minimum T12 (backup and
restore), T13 (pendrive protection), T15 (USB removal) and T18 (clean machine).

T18 matters most for deployment: run the EXE on a Windows PC that has never had
.NET installed, with networking off. If it asks for a runtime, the publish was
not self-contained and the pendrive is not portable.

## 6. Folder layout created on the drive

```
Accounting_USB/
├── Application/          AccountingSoftware.exe, Configuration/
├── Database/             Accounts.db  (encrypted)
├── Backups/              Automatic/, Manual/, RestorePoints/
├── Daily_Closing/        one dated folder per closed day
├── Reports/              Excel/, PDF/
├── Security/             database.keys, device.registration
├── Logs/                 error_<date>.log
└── START HERE.txt
```

## 7. Updating later

Replace `Application\AccountingSoftware.exe`. Leave everything else alone. The
database migrates itself on first open. A build that meets a database written by
a **newer** version refuses to open it rather than corrupting it — so never move
a drive back to an older build.

**Take an exported backup before any update.**

## 8. Troubleshooting

| Symptom | Cause and fix |
|---|---|
| "This drive has not been set up yet" | First run, or `Security\database.keys` is missing. Restore it from a backup or re-register. |
| "This is not the authorised pendrive" | Running from a copy, or the drive was reformatted. Use the original. |
| "The database failed its integrity check" | Restore the latest verified backup from the Backup screen. |
| Asks for a .NET runtime | The publish was not self-contained. Rebuild with the script. |
| Backup status gone gold | Drive full, drive removed, or database damaged. Check Settings for free space. |
| PDF amounts show "Rs." not "₹" | Expected. The standard PDF fonts have no rupee glyph; Excel exports show it correctly. |
