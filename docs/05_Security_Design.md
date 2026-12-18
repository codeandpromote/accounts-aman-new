# 5. Security & Data Protection Design

Written for: the client's security reviewer. Required by sections 4.3, 4.4 and 4.5.

## 5.1 What is protected, and from what

| Threat | Control | Honest assessment |
|---|---|---|
| Someone finds the pendrive and plugs it in | Database encrypted; password required | **Effective.** Without the password or recovery key the data is unreadable. |
| Someone copies the folder to another stick | Device binding refuses to open | **Partly effective.** Defeats a casual copy. A determined attacker who forges the device identity gets past it — and still needs the password. |
| Someone guesses the password | PBKDF2 210,000 iterations; 5 failures locks the account 5 minutes; growing delay per failure | **Effective against scripted guessing.** A weak password is still a weak password. |
| Someone reads the database file directly | SQLCipher AES-256 | **Effective.** |
| Pendrive pulled out mid-write | `journal_mode=DELETE`, `synchronous=FULL`, watchdog blocks new entries | **Effective for committed data.** The entry being typed is lost. |
| Administrator forgets the password | Recovery key | Effective **only if the recovery key was kept.** Otherwise the data is gone. |
| Insider with the password | Audit log records every action | **Detective, not preventive.** |

## 5.2 Passwords

PBKDF2-HMAC-SHA256, 210,000 iterations, 16-byte random salt per user, 32-byte
hash. Iteration count is stored per user so existing passwords keep verifying
while new ones use a higher cost; a password verified at an old cost is
transparently re-hashed at the current one.

Comparison is fixed-time. Passwords are never stored, logged or echoed.

Minimum: 8 characters, not all digits, not on a short list of obvious choices.
Deliberately modest — an operator forced into an unmemorable password writes it
on the pendrive.

## 5.3 Database encryption and the recovery key

A random 256-bit Data Encryption Key encrypts the database. The DEK is stored
twice, wrapped with AES-GCM under PBKDF2-derived keys (310,000 iterations):
once under the administrator password, once under a 25-character recovery key.

```
password ──PBKDF2──> KEK1 ──AES-GCM──> wrapped DEK  ┐
                                                     ├──> opens the database
recovery key ──PBKDF2──> KEK2 ──AES-GCM──> wrapped DEK ┘
```

The recovery key uses a 31-character alphabet with no `0/O` or `1/I/L`, in five
groups of five, because it is written on paper and typed back by hand.

**There is no third way in.** No master password, no vendor key, no support
back door — section 4.4 forbids one, and anything that could rescue a forgetful
administrator could equally rescue a thief. The first-run screen makes the
administrator tick a box confirming they have stored the key somewhere other
than the pendrive, and the consequence is spelled out before they do.

The key file is written to a temporary file and moved into place, so an
interrupted write cannot leave a half-written key file and lock the client out.

## 5.4 Device binding — and its limits

Fingerprint = SHA-256 of (volume serial + physical device serial read over WMI),
signed with HMAC-SHA256 keyed from PBKDF2(administrator password). Stored in
`device.registration` on the drive.

Validated **before the database is opened**, so a copied folder on a different
drive is refused without anything being decrypted.

**Stated plainly, as section 4.3 requires:**

- A volume serial changes on reformat and can be set with ordinary tools.
- A hardware serial reported over WMI can be altered, and a programmable USB
  device can present any serial it likes.
- Therefore device binding raises the effort required. It does not make copying
  impossible. **Do not describe this to the client as copy-proof.**
- Some USB bridge chipsets report no hardware serial at all. The software falls
  back to the volume serial alone and *says so* on the Settings screen rather
  than quietly weakening.

Drive letters are never used: Windows assigns a different letter on a different
machine.

## 5.5 USB removal (section 4.5)

A watchdog polls every two seconds. On removal:

1. `ApplicationGate` blocks all writes immediately; a red banner appears.
2. Every save path calls `ThrowIfBlocked()` first, so nothing new is attempted.
3. On reconnection the drive identity is re-checked — a *different* stick in the
   same slot does not unlock the application — and `PRAGMA integrity_check` must
   pass before entry resumes.

The honest part: polling cannot prevent a pull mid-write. The protection is the
database configuration. With `journal_mode=DELETE` and `synchronous=FULL`,
SQLite has either committed a transaction to the drive or it has not; a voucher
interrupted halfway rolls back when the database is next opened.

## 5.6 Where data is allowed to live

Only on the pendrive, under `Accounting_USB/`. Every path the application writes
is produced by `PendriveLayout`, so there is one place to audit the rule.
Nothing is written to AppData, Documents or the Desktop. Crash logs go to
`Logs/` on the drive. Exported reports go to `Reports/` on the drive.

The one exception is deliberate and user-driven: *Backup → Export to Another
Location*, which writes an encrypted backup wherever the user chooses.

## 5.7 Audit trail

Append-only `audit_log`. Nothing in the application deletes from it. Records
sign-in and failures, voucher create / edit / cancel, bill allocation, day-end
closing and reopening (with the reason), backups and failures, restores,
password changes, recovery-key rotation, device registration and data wipes.

## 5.8 Known weaknesses, disclosed

1. **Device binding is spoofable** — see 5.4.
2. **Backups sit beside the original** — the client asked for this. It does not
   survive losing the drive. Warned on screen and in the manual.
3. **An operator with the password can read everything.** There is no per-company
   access control; the roles are Administrator and Operator, and the difference
   is destructive actions, not visibility.
4. **No protection against a compromised Windows machine.** A keylogger on the
   host defeats the password. Out of scope for a portable application.
5. **The recovery key is shown on screen once.** If the screen is being recorded
   or watched, it is compromised; it can be rotated from Settings.
