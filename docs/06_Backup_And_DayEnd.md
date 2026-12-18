# 6. Backup, Restore & Day-End Closing

Written for: the administrator and the QA reviewer. Required by section 5.

## 6.1 Automatic five-minute backup

A timer fires every five minutes while the application is running. Each run:

1. Checks the drive is connected and has at least 50 MB free.
2. Runs `PRAGMA integrity_check` on the live database. **If it fails, no backup
   is taken** — a backup of a corrupt database would overwrite good ones with a
   broken copy.
3. Takes the backup through SQLite's online backup API, never a file copy.
4. Confirms the file exists and is not empty.
5. Computes SHA-256 and writes it alongside as `<file>.sha256`.
6. Prunes to the most recent 288 automatic backups (24 hours' worth).
7. Writes an audit entry.

A failure never interrupts data entry. It is surfaced in the navigation footer
(which turns gold), on the Backup screen, and in the audit log. Silent backup
failure is how people discover at the worst possible moment that they have no
backups.

`Backups/Automatic`, `Backups/Manual` and `Backups/RestorePoints` are separate
so routine pruning can never remove a manual backup or a pre-restore snapshot.

## 6.2 The same-drive limitation

The client asked for backups on the same pendrive. That is what is built. The
exact wording shown on the Backup screen:

> Automatic backups are stored on this same pendrive, as requested. They protect
> you against a wrong entry, an accidental deletion or a damaged database file.
> They do NOT protect you if the pendrive is lost, stolen, physically broken or
> stops working, because the backups would be lost with it. Export a manual
> backup to another location regularly.

*Backup & Restore → Export a Backup to Another Location* writes an encrypted
copy anywhere the user chooses. It is still encrypted with the same key, so the
password or recovery key is needed to open it.

## 6.3 Restore

1. Administrator only.
2. The backup's checksum is verified first. A mismatch warns and requires
   explicit confirmation.
3. The user must type `RESTORE` — a Yes/No box is too easy to click through.
4. **A restore point of the current data is taken first**, so a restore is never
   a one-way door.
5. The database is closed, the backup copied over it, and the application exits.
   It must be restarted, so nothing is left holding a stale handle.

## 6.4 Day-end closing

Creates `Daily_Closing/<yyyy-MM-dd>/` containing, per company:

```
Daily_Closing/2026-12-19/
├── Closing_Metadata.json          group and per-company figures, trial balances
├── Database_Snapshot.db           a real SQLite backup, not a copy
├── Tricon Polyfabs Pvt. Ltd./
│   ├── Daily_Rokad.xlsx / .pdf
│   ├── Cash_Book.xlsx / .pdf
│   ├── Bank_Book.xlsx / .pdf
│   ├── Day_Book.xlsx / .pdf
│   ├── Sundry_Debtors.xlsx / .pdf
│   ├── Sundry_Creditors.xlsx / .pdf
│   ├── Bill-Wise_Outstanding.xlsx / .pdf
│   └── Trial_Balance.xlsx / .pdf
└── Sarvah Polyfab Pvt. Ltd./  ...
```

**What closing a day does not do:** it posts nothing, and it does not freeze the
ledger. Opening balances are always derived from postings, exactly as the cash
book derives them. That is why closing a day cannot duplicate a transaction and
reopening one cannot lose a figure. The closing record is an archive and an
audit marker, not a source of numbers.

Before closing, the trial balance is checked for every company. If any is out,
the operator is told by how much and must confirm deliberately — a day that does
not balance should not be archived as though it did.

Entries dated to a closed day are refused at save time, with a message telling
the operator to reopen the day first.

## 6.5 Reopening a closed day

Administrator only, and a written reason is required. The original closing
record is kept and marked reopened with that reason, so the position as first
closed stays on record. The archive folder is untouched. Both the reopening and
the reason go to the audit log (section 5.2: "a controlled correction/reopening
process with an audit record").

## 6.6 Exit

Closing the application takes a final backup and closes the database cleanly
before the process ends.
