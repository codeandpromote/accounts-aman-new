namespace Accounting.Data.Migrations;

/// <summary>
/// The database schema, applied as numbered migrations. Every release records the
/// schema version it expects, so an older build refuses to open a newer database
/// instead of corrupting it.
/// </summary>
public static class Schema
{
    public const int CurrentVersion = 1;

    public static readonly IReadOnlyList<Migration> All = new List<Migration>
    {
        new(1, "Initial schema", Version1)
    };

    private const string Version1 = """
        -- Connection pragmas (foreign_keys, journal_mode, synchronous) are applied
        -- in SqliteAccountingStore.OpenConnection, not here: journal_mode cannot be
        -- changed inside the transaction a migration runs in.

        CREATE TABLE schema_version (
            version      INTEGER NOT NULL,
            applied_utc  TEXT    NOT NULL,
            description  TEXT    NOT NULL
        );

        CREATE TABLE app_user (
            id               TEXT PRIMARY KEY,
            user_name        TEXT NOT NULL UNIQUE COLLATE NOCASE,
            password_hash    TEXT NOT NULL,
            password_salt    TEXT NOT NULL,
            iterations       INTEGER NOT NULL,
            role             TEXT NOT NULL,
            status           TEXT NOT NULL,
            last_login_utc   TEXT,
            failed_attempts  INTEGER NOT NULL DEFAULT 0,
            locked_until_utc TEXT
        );

        CREATE TABLE company (
            id             TEXT PRIMARY KEY,
            name           TEXT NOT NULL,
            code           TEXT NOT NULL,
            address        TEXT NOT NULL DEFAULT '',
            contact        TEXT NOT NULL DEFAULT '',
            gstin          TEXT NOT NULL DEFAULT '',
            fy_start       TEXT NOT NULL,
            fy_end         TEXT NOT NULL,
            status         TEXT NOT NULL,
            created_utc    TEXT NOT NULL
        );
        CREATE UNIQUE INDEX ix_company_code ON company(code COLLATE NOCASE);

        -- One party master for the whole group (section 8). Company-specific
        -- balances live in party_company_link, not here, so a party is entered once.
        CREATE TABLE party (
            id             TEXT PRIMARY KEY,
            name           TEXT NOT NULL,
            code           TEXT NOT NULL DEFAULT '',
            address        TEXT NOT NULL DEFAULT '',
            mobile         TEXT NOT NULL DEFAULT '',
            email          TEXT NOT NULL DEFAULT '',
            gstin          TEXT NOT NULL DEFAULT '',
            classification TEXT NOT NULL,
            group_name     TEXT NOT NULL DEFAULT '',
            status         TEXT NOT NULL,
            created_utc    TEXT NOT NULL
        );
        CREATE UNIQUE INDEX ix_party_name ON party(name COLLATE NOCASE);

        CREATE TABLE ledger (
            id              TEXT PRIMARY KEY,
            company_id      TEXT NOT NULL REFERENCES company(id),
            name            TEXT NOT NULL,
            ledger_group    TEXT NOT NULL,
            opening_balance TEXT NOT NULL DEFAULT '0',
            party_id        TEXT REFERENCES party(id),
            is_system       INTEGER NOT NULL DEFAULT 0,
            status          TEXT NOT NULL
        );
        CREATE INDEX ix_ledger_company ON ledger(company_id);
        CREATE INDEX ix_ledger_party   ON ledger(party_id);
        CREATE UNIQUE INDEX ix_ledger_name ON ledger(company_id, name COLLATE NOCASE);

        CREATE TABLE party_company_link (
            id              TEXT PRIMARY KEY,
            party_id        TEXT NOT NULL REFERENCES party(id),
            company_id      TEXT NOT NULL REFERENCES company(id),
            ledger_id       TEXT NOT NULL REFERENCES ledger(id),
            opening_balance TEXT NOT NULL DEFAULT '0',
            status          TEXT NOT NULL
        );
        CREATE UNIQUE INDEX ix_link_unique ON party_company_link(party_id, ledger_id);
        CREATE INDEX ix_link_company ON party_company_link(company_id);

        CREATE TABLE bank_account (
            id             TEXT PRIMARY KEY,
            company_id     TEXT NOT NULL REFERENCES company(id),
            ledger_id      TEXT NOT NULL REFERENCES ledger(id),
            bank_name      TEXT NOT NULL,
            display_name   TEXT NOT NULL,
            account_number TEXT NOT NULL DEFAULT '',
            ifsc           TEXT NOT NULL DEFAULT '',
            status         TEXT NOT NULL
        );
        CREATE INDEX ix_bank_company ON bank_account(company_id);

        CREATE TABLE voucher (
            id           TEXT PRIMARY KEY,
            company_id   TEXT NOT NULL REFERENCES company(id),
            type         TEXT NOT NULL,
            voucher_no   TEXT NOT NULL,
            date         TEXT NOT NULL,
            party_id     TEXT REFERENCES party(id),
            narration    TEXT NOT NULL DEFAULT '',
            reference    TEXT NOT NULL DEFAULT '',
            status       TEXT NOT NULL,
            created_utc  TEXT NOT NULL,
            created_by   TEXT NOT NULL,
            modified_utc TEXT,
            modified_by  TEXT
        );
        CREATE INDEX ix_voucher_company_date ON voucher(company_id, date);
        CREATE INDEX ix_voucher_party ON voucher(party_id);
        CREATE INDEX ix_voucher_type ON voucher(company_id, type);
        -- Prevents the same voucher number being posted twice in one company,
        -- which is how duplicate entries creep in (section 23).
        CREATE UNIQUE INDEX ix_voucher_no ON voucher(company_id, type, voucher_no);

        CREATE TABLE posting (
            id         TEXT PRIMARY KEY,
            voucher_id TEXT NOT NULL REFERENCES voucher(id) ON DELETE CASCADE,
            ledger_id  TEXT NOT NULL REFERENCES ledger(id),
            debit      TEXT NOT NULL DEFAULT '0',
            credit     TEXT NOT NULL DEFAULT '0',
            line_order INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX ix_posting_voucher ON posting(voucher_id);
        CREATE INDEX ix_posting_ledger  ON posting(ledger_id);

        CREATE TABLE bill (
            id         TEXT PRIMARY KEY,
            company_id TEXT NOT NULL REFERENCES company(id),
            party_id   TEXT NOT NULL REFERENCES party(id),
            voucher_id TEXT NOT NULL REFERENCES voucher(id),
            bill_no    TEXT NOT NULL,
            bill_date  TEXT NOT NULL,
            due_date   TEXT,
            amount     TEXT NOT NULL,
            kind       TEXT NOT NULL
        );
        CREATE INDEX ix_bill_party ON bill(company_id, party_id, kind);
        CREATE INDEX ix_bill_voucher ON bill(voucher_id);

        CREATE TABLE bill_allocation (
            id          TEXT PRIMARY KEY,
            voucher_id  TEXT NOT NULL REFERENCES voucher(id) ON DELETE CASCADE,
            bill_id     TEXT NOT NULL REFERENCES bill(id),
            amount      TEXT NOT NULL DEFAULT '0',
            discount    TEXT NOT NULL DEFAULT '0',
            created_utc TEXT NOT NULL
        );
        CREATE INDEX ix_alloc_bill ON bill_allocation(bill_id);
        CREATE INDEX ix_alloc_voucher ON bill_allocation(voucher_id);

        -- Append only. Nothing in the application deletes from this table
        -- (section 23: never silently erase accounting history).
        CREATE TABLE audit_log (
            id            INTEGER PRIMARY KEY AUTOINCREMENT,
            timestamp_utc TEXT NOT NULL,
            user_name     TEXT NOT NULL,
            action        TEXT NOT NULL,
            entity_type   TEXT NOT NULL DEFAULT '',
            entity_id     TEXT NOT NULL DEFAULT '',
            summary       TEXT NOT NULL DEFAULT '',
            detail        TEXT
        );
        CREATE INDEX ix_audit_time ON audit_log(timestamp_utc);

        CREATE TABLE day_closing (
            id                TEXT PRIMARY KEY,
            date              TEXT NOT NULL,
            company_id        TEXT REFERENCES company(id),
            closed_utc        TEXT NOT NULL,
            closed_by         TEXT NOT NULL,
            closing_cash      TEXT NOT NULL DEFAULT '0',
            closing_bank      TEXT NOT NULL DEFAULT '0',
            day_receipts      TEXT NOT NULL DEFAULT '0',
            day_payments      TEXT NOT NULL DEFAULT '0',
            day_sales         TEXT NOT NULL DEFAULT '0',
            party_outstanding TEXT NOT NULL DEFAULT '0',
            discount_allowed  TEXT NOT NULL DEFAULT '0',
            folder_path       TEXT NOT NULL DEFAULT '',
            reopened          INTEGER NOT NULL DEFAULT 0,
            reopen_reason     TEXT
        );
        CREATE UNIQUE INDEX ix_closing_date ON day_closing(date, IFNULL(company_id, ''));

        CREATE TABLE app_setting (
            key   TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        """;
}

public sealed record Migration(int Version, string Description, string Sql);
