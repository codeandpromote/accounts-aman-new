# Administrator Guide

Written for: whoever holds the administrator password and is responsible for the
data.

---

## 1. First-time setup

The first run on a new pendrive asks you to create the administrator account.
It then:

- encrypts the database with a key only your password can unlock,
- registers **this** pendrive, so the software refuses to run from a copy,
- shows you a **recovery key, once**.

### Read this before you click past it

Your data is encrypted. It can be opened with your password, or with the
recovery key. **There is no third way.** No master password, no support
override, no vendor key. That is a requirement of the specification, not an
oversight: anything that could rescue you could rescue a thief who stole the
pendrive.

**If you lose both the password and the recovery key, the data is gone
permanently.** Nobody can recover it.

Write the recovery key on paper. Keep it somewhere that is **not** the pendrive
— a safe, a locked drawer, a password manager on a different machine.

---

## 2. What the pendrive lock does and does not do

The software checks the drive's identity before opening the database, so copying
the folder to another stick does not work.

Be clear-eyed about the limit: USB serial numbers can be changed with ordinary
tools, and a programmable device can present any serial it likes. This stops
casual copying. It does not stop someone determined. **The real protection is
the encryption**, which is why the password matters more than the lock.

If Settings shows a warning that no hardware serial was reported, this drive's
controller does not provide one and the weaker check is in use. The encryption
is unaffected.

---

## 3. Backups

Automatic every five minutes into `Backups/Automatic`, the most recent 288 kept
(24 hours). Each one is checksummed. If the database fails its integrity check,
**no backup is taken** — a backup of a damaged file would be worse than none.

Watch the footer of the menu. Gold means backups are failing. Act on it.

### The limitation you must plan around

Backups sit on the same pendrive as the data. They protect against a wrong
entry, a deletion or a damaged file. **They do not protect against losing the
pendrive.** If it is lost, stolen, snapped or dies, the backups go with it.

**Do this weekly:** Backup & Restore → *Export a Backup to Another Location* →
save to a computer, a second drive or a network folder. The exported file is
still encrypted, so the password or recovery key is needed to open it.

### Restoring

1. Select the backup, press **Verify**. Only restore one that matches.
2. Press **Restore** and type `RESTORE`.
3. A restore point of the current data is taken first, so this is reversible.
4. The software closes. Start it again.

---

## 4. Day-end and corrections

Closing a day writes a dated archive folder with a snapshot and reports. Before
it closes, the trial balance is checked. **If it warns that a company is out of
balance, find out why before closing.**

To correct a closed day: Day-End Closing → select the date → **Reopen Day**, and
give a reason. The reason is recorded, the original archive is untouched, and
the day can be closed again afterwards.

---

## 5. Changing the password

Settings → Change Password. This is instant: it re-wraps the encryption key
rather than re-encrypting the data. Your existing recovery key still works.

---

## 6. Rotating the recovery key

Settings → Issue a New Recovery Key. The old one stops working immediately. Do
this if the old key may have been seen by someone who should not have it, or
after you have used it.

---

## 7. Erasing data

Two separate controls, in Settings:

**Reset One Company's Data** — cancels every voucher for the selected company.
Masters, parties and the audit trail are kept. Other companies are untouched.

**Erase All Business Data** — removes everything. It requires your password, a
typed confirmation, and it takes a backup first. If that backup fails, nothing
is erased.

Neither of these uninstalls the software, and neither deletes your existing
backups — the data can still be restored from them.

---

## 8. The audit trail

Settings shows every recorded action: sign-ins and failures, vouchers created,
edited and cancelled (with reasons), bill allocations, day-end closings and
reopenings, backups and failures, restores, password changes, and data wipes.

Nothing in the software deletes from it.

---

## 9. Routine checks

| When | Check |
|---|---|
| Daily | Backup status in the footer is not gold |
| Daily | Daily Rokad closing cash matches the cash box |
| Daily | Trial balance is balanced at day-end |
| Weekly | Export a backup off the pendrive |
| Weekly | Free space on the drive (Settings) |
| Monthly | Skim the audit trail for anything unexpected |
| Monthly | Confirm the recovery key is still where you put it |
