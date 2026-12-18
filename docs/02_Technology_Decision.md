# 2. Technology Decision Document

Written for: the client's technical reviewer. Required by section 28.

## 2.1 Desktop framework — C# / .NET 8 / WPF

**Chosen because** it is the only mainstream stack that satisfies all of
section 4.1 at once: a single self-contained executable with no installer and no
runtime prerequisite, full local file system access for the pendrive layout, and
a dense keyboard-driven grid UI of the kind an accounts operator uses all day.

Alternatives weighed:

| Option | Why not |
|---|---|
| WinForms | Simpler, but the styling in section 22.1 would fight the framework the whole way. |
| Electron / Tauri | Would have reused the existing HTML prototypes, but a 150 MB+ binary on a pendrive, weaker fit for device binding, and a slower grid at the row counts a ledger reaches. |
| Keep the HTML apps in a browser | Cannot write the section 4.2 folder structure, cannot encrypt, cannot take consistent backups, cannot detect USB removal. Rejected. |
| MAUI | Cross-platform is not a requirement; WPF has the better desktop data grid. |

Section 28 warns against choosing a technology merely because it is familiar.
The deciding factor here was `PublishSingleFile` + `--self-contained`: the client
gets one file that runs on a PC that has never had .NET installed.

## 2.2 Database — SQLite with SQLCipher

`Microsoft.Data.Sqlite.Core` + `SQLitePCLRaw.bundle_e_sqlcipher`.

- **Embedded**, single file, no server — section 4.1.
- **Encrypted at rest** with AES-256 — section 4.4.
- **Transactional**, so a voucher is saved completely or not at all — section 23.
- **Online backup API**, so a backup is consistent even while the database is
  being written — section 5.1 explicitly forbids copying a changing file.

Two settings are deliberately non-default:

- `journal_mode = DELETE`, **not** WAL. WAL keeps a side file that must be
  checkpointed before the main file is consistent — exactly wrong on a drive the
  user can pull out without warning.
- `synchronous = FULL`. Slower, and it means a committed transaction is really
  on the drive.

**Amounts are stored as TEXT holding an invariant decimal string, never REAL.**
SQLite's REAL is a double and cannot represent 0.01 exactly. Sums are done in
C# `decimal`. An accounting ledger that drifts by a paisa per thousand rows is
worthless.

## 2.3 Encryption and key management

A random 256-bit Data Encryption Key encrypts the database. The DEK itself is
never stored — it is kept twice, wrapped with AES-GCM under keys derived by
PBKDF2-SHA256 (310,000 iterations) from (a) the administrator password and
(b) a printed 25-character recovery key.

Consequences, both intentional:

- Changing the password is instant and does not re-encrypt the database.
- Losing both secrets is unrecoverable. Section 4.4 forbids a back door.

## 2.4 Pendrive validation

Volume serial + physical device serial (via WMI), hashed together, then signed
with an HMAC keyed from the administrator password and stored on the drive.

**Limitations, as section 4.3 requires them to be stated:** both serials can be
changed or emulated. A reformat changes the volume serial; freely available
tools change the reported hardware serial; a programmable USB device can present
whatever it likes. This stops a casual folder copy. It does not stop a determined
attacker, and must not be described to the client as copy-proof. The encryption
is the real protection.

Drive letters are never used for identity — Windows assigns a different letter
on a different machine.

## 2.5 Backup implementation

SQLite's `BackupDatabase` API every five minutes, into `Backups/Automatic` on the
same pendrive. Each backup is verified non-empty, SHA-256'd, and the checksum
written alongside. A backup of a database that fails `PRAGMA integrity_check` is
refused rather than written. Failures are surfaced in the status bar and the
audit log; they never interrupt data entry.

Retention: the most recent 288 automatic backups (24 hours at five-minute
intervals), then the oldest is pruned.

## 2.6 Report generation

- **Excel**: ClosedXML (MIT). Real numbers in real cells with an Indian
  accounting number format, so the client can sort and total — section 21
  requires usable rows, not a picture of a table.
- **PDF**: written by hand (`Accounting.Reports/PdfWriter.cs`) using only the
  base-14 Type 1 fonts. No library, no font embedding, no font resolver to
  configure, identical output on a bare Windows machine. Helvetica has no rupee
  glyph, so printed amounts read `Rs.` — standard on Indian accounting
  stationery. The writer's object graph and xref table have been validated
  against an independent PDF parser.

## 2.7 Packaging

`dotnet publish -r win-x64 --self-contained -p:PublishSingleFile=true`. One
executable, runtime bundled, no installer, no admin rights.

## 2.8 Error logging

Unhandled exceptions are written to `Logs/error_<date>.log` on the pendrive and
shown to the operator in plain words. The application stays running where it is
safe to; it never dies silently mid-entry.

## 2.9 Database migration strategy

Numbered migrations in `Accounting.Data/Migrations/Schema.cs`, applied in a
transaction and recorded in `schema_version`. A build that meets a database
written by a *newer* version refuses to open it rather than corrupting it.
