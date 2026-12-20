using System.Globalization;
using Accounting.Core.Abstractions;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Data.Migrations;
using Microsoft.Data.Sqlite;

namespace Accounting.Data;

/// <summary>
/// The encrypted SQLite store. One connection, opened against the pendrive, with
/// every write wrapped in a transaction so a voucher is saved completely or not at
/// all (section 23).
///
/// Amounts are stored as TEXT holding an invariant-culture decimal string, not as
/// REAL. SQLite's REAL is a double, and a double cannot hold 0.01 exactly; an
/// accounting ledger that drifts by a paisa per thousand rows is not acceptable.
/// </summary>
public sealed class SqliteAccountingStore : IAccountingStore, IDisposable
{
    private readonly string _databasePath;
    private readonly string _encryptionKey;
    private readonly Func<DateTime> _utcNow;
    private SqliteConnection? _connection;
    private readonly object _gate = new();

    // Masters are small and read on every screen; postings are not cached.
    private List<Company>? _companies;
    private List<Ledger>? _ledgers;
    private List<Party>? _parties;
    private List<PartyCompanyLink>? _links;

    public SqliteAccountingStore(string databasePath, string encryptionKey,
                                 Func<DateTime>? utcNow = null)
    {
        _databasePath = databasePath;
        _encryptionKey = encryptionKey;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    public string DatabasePath => _databasePath;

    // =====================================================================
    // Connection and migration
    // =====================================================================
    public void Open()
    {
        lock (_gate)
        {
            if (_connection is not null) return;

            SQLitePCL.Batteries_V2.Init();
            var directory = Path.GetDirectoryName(_databasePath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = _databasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
                Password = _encryptionKey
            };

            _connection = new SqliteConnection(builder.ConnectionString);
            _connection.Open();

            // Deliberately not WAL. WAL keeps a side file that must be checkpointed
            // before the main file is consistent, which is precisely wrong on a drive
            // the user can pull out mid-write. DELETE plus synchronous FULL is slower
            // and survives the yank.
            Execute("PRAGMA foreign_keys = ON;");
            Execute("PRAGMA journal_mode = DELETE;");
            Execute("PRAGMA synchronous = FULL;");
            Execute("PRAGMA busy_timeout = 5000;");

            Migrate();
        }
    }

    private void Migrate()
    {
        var hasSchema = ScalarLong(
            "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='schema_version';") > 0;
        var current = hasSchema ? (int)ScalarLong("SELECT IFNULL(MAX(version), 0) FROM schema_version;") : 0;

        if (current > Schema.CurrentVersion)
            throw new InvalidOperationException(
                $"This data was written by a newer version of the software (schema {current}, " +
                $"this build understands {Schema.CurrentVersion}). Update the application before opening it.");

        foreach (var migration in Schema.All.Where(m => m.Version > current).OrderBy(m => m.Version))
        {
            using var transaction = _connection!.BeginTransaction();
            using (var command = _connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = migration.Sql;
                command.ExecuteNonQuery();
            }
            using (var stamp = _connection.CreateCommand())
            {
                stamp.Transaction = transaction;
                stamp.CommandText =
                    "INSERT INTO schema_version(version, applied_utc, description) VALUES ($v, $a, $d);";
                stamp.Parameters.AddWithValue("$v", migration.Version);
                stamp.Parameters.AddWithValue("$a", Iso(_utcNow()));
                stamp.Parameters.AddWithValue("$d", migration.Description);
                stamp.ExecuteNonQuery();
            }
            transaction.Commit();
        }
    }

    /// <summary>
    /// Verifies the whole file. Run at startup, before every backup and after every
    /// restore: a backup of a corrupt database is worse than no backup, because it
    /// quietly overwrites the good ones.
    /// </summary>
    public string CheckIntegrity()
    {
        using var command = Connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check;";
        return command.ExecuteScalar()?.ToString() ?? "unknown";
    }

    public bool IsHealthy() => CheckIntegrity() == "ok";

    private SqliteConnection Connection =>
        _connection ?? throw new InvalidOperationException("The database is not open.");

    // =====================================================================
    // Masters
    // =====================================================================
    public IReadOnlyList<Company> GetCompanies(bool includeInactive = false)
    {
        _companies ??= Query("SELECT * FROM company ORDER BY name;", ReadCompany);
        return includeInactive
            ? _companies
            : _companies.Where(c => c.Status == RecordStatus.Active).ToList();
    }

    public Company? GetCompany(string companyId) =>
        GetCompanies(true).FirstOrDefault(c => c.Id == companyId);

    public IReadOnlyList<Ledger> GetLedgers(string companyId, bool includeInactive = false)
    {
        _ledgers ??= Query("SELECT * FROM ledger ORDER BY name;", ReadLedger);
        return _ledgers
            .Where(l => l.CompanyId == companyId &&
                        (includeInactive || l.Status == RecordStatus.Active))
            .ToList();
    }

    public Ledger? GetLedger(string ledgerId)
    {
        _ledgers ??= Query("SELECT * FROM ledger ORDER BY name;", ReadLedger);
        return _ledgers.FirstOrDefault(l => l.Id == ledgerId);
    }

    public IReadOnlyList<Party> GetParties(bool includeInactive = false)
    {
        _parties ??= Query("SELECT * FROM party ORDER BY name;", ReadParty);
        return includeInactive
            ? _parties
            : _parties.Where(p => p.Status == RecordStatus.Active).ToList();
    }

    public Party? GetParty(string partyId) =>
        GetParties(true).FirstOrDefault(p => p.Id == partyId);

    public IReadOnlyList<PartyCompanyLink> GetPartyLinks(string? companyId = null, string? partyId = null)
    {
        _links ??= Query("SELECT * FROM party_company_link;", ReadLink);
        return _links
            .Where(l => (companyId is null || l.CompanyId == companyId) &&
                        (partyId is null || l.PartyId == partyId) &&
                        l.Status == RecordStatus.Active)
            .ToList();
    }

    public IReadOnlyList<BankAccount> GetBankAccounts(string companyId, bool includeInactive = false)
    {
        var sql = "SELECT * FROM bank_account WHERE company_id = $c" +
                  (includeInactive ? "" : " AND status = 'Active'") + " ORDER BY display_name;";
        return Query(sql, ReadBankAccount, ("$c", companyId));
    }

    // =====================================================================
    // Vouchers
    // =====================================================================
    public IReadOnlyList<Voucher> GetVouchers(VoucherQuery query)
    {
        var sql = "SELECT * FROM voucher WHERE 1=1";
        var parameters = new List<(string, object?)>();

        if (query.CompanyId is not null) { sql += " AND company_id = $c"; parameters.Add(("$c", query.CompanyId)); }
        if (query.From is not null) { sql += " AND date >= $f"; parameters.Add(("$f", Iso(query.From.Value))); }
        if (query.To is not null) { sql += " AND date <= $t"; parameters.Add(("$t", Iso(query.To.Value))); }
        if (query.Type is not null) { sql += " AND type = $ty"; parameters.Add(("$ty", query.Type.Value.ToString())); }
        if (query.PartyId is not null) { sql += " AND party_id = $p"; parameters.Add(("$p", query.PartyId)); }
        if (!query.IncludeCancelled) sql += " AND status = 'Active'";
        if (!string.IsNullOrWhiteSpace(query.SearchText))
        {
            sql += " AND (voucher_no LIKE $s OR narration LIKE $s OR reference LIKE $s)";
            parameters.Add(("$s", "%" + query.SearchText.Trim() + "%"));
        }
        sql += " ORDER BY date, voucher_no";
        if (query.Limit is > 0) sql += $" LIMIT {query.Limit.Value}";

        var vouchers = Query(sql + ";", ReadVoucher, parameters.ToArray());
        if (vouchers.Count == 0) return vouchers;

        var postings = LoadPostings(vouchers.Select(v => v.Id).ToList());
        foreach (var voucher in vouchers)
            voucher.Postings = postings.TryGetValue(voucher.Id, out var list)
                ? list.OrderBy(p => p.LineOrder).ToList()
                : new List<Posting>();

        return vouchers;
    }

    public Voucher? GetVoucher(string voucherId)
    {
        var voucher = Query("SELECT * FROM voucher WHERE id = $id;", ReadVoucher, ("$id", voucherId))
            .FirstOrDefault();
        if (voucher is null) return null;

        voucher.Postings = Query(
            "SELECT * FROM posting WHERE voucher_id = $id ORDER BY line_order;",
            ReadPosting, ("$id", voucherId)).ToList();
        return voucher;
    }

    private Dictionary<string, List<Posting>> LoadPostings(IReadOnlyList<string> voucherIds)
    {
        var result = new Dictionary<string, List<Posting>>(StringComparer.Ordinal);
        // Chunked to stay clear of SQLite's parameter limit on a long date range.
        const int chunkSize = 400;
        for (var offset = 0; offset < voucherIds.Count; offset += chunkSize)
        {
            var chunk = voucherIds.Skip(offset).Take(chunkSize).ToList();
            var names = chunk.Select((_, i) => "$p" + i).ToList();
            var sql = $"SELECT * FROM posting WHERE voucher_id IN ({string.Join(",", names)});";
            var parameters = chunk.Select((id, i) => ("$p" + i, (object?)id)).ToArray();

            foreach (var posting in Query(sql, ReadPosting, parameters))
            {
                if (!result.TryGetValue(posting.VoucherId, out var list))
                    result[posting.VoucherId] = list = new List<Posting>();
                list.Add(posting);
            }
        }
        return result;
    }

    /// <summary>
    /// The next number for this company and type. Derived from the highest number
    /// already used, not from a count: counting breaks the moment a voucher is
    /// cancelled, and hands out a number that is already taken.
    /// </summary>
    public string NextVoucherNumber(string companyId, VoucherType type)
    {
        var prefix = ChartOfAccounts.PrefixFor(type);
        var existing = Query(
            "SELECT voucher_no FROM voucher WHERE company_id = $c AND type = $t;",
            r => r.GetString(0), ("$c", companyId), ("$t", type.ToString()));

        var highest = 0;
        foreach (var number in existing)
        {
            var slash = number.LastIndexOf('/');
            var tail = slash >= 0 ? number[(slash + 1)..] : number;
            if (int.TryParse(tail, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                highest = Math.Max(highest, value);
        }
        return $"{prefix}/{(highest + 1):D3}";
    }

    // =====================================================================
    // Bills
    // =====================================================================
    public IReadOnlyList<Bill> GetBills(string companyId, string? partyId = null, BillKind? kind = null)
    {
        var sql = "SELECT * FROM bill WHERE company_id = $c";
        var parameters = new List<(string, object?)> { ("$c", companyId) };
        if (partyId is not null) { sql += " AND party_id = $p"; parameters.Add(("$p", partyId)); }
        if (kind is not null) { sql += " AND kind = $k"; parameters.Add(("$k", kind.Value.ToString())); }
        sql += " ORDER BY bill_date, bill_no;";
        return Query(sql, ReadBill, parameters.ToArray());
    }

    public Bill? GetBill(string billId) =>
        Query("SELECT * FROM bill WHERE id = $id;", ReadBill, ("$id", billId)).FirstOrDefault();

    /// <summary>
    /// Allocations belonging to live vouchers only. A cancelled receipt must stop
    /// settling the bill it was allocated to, or the outstanding report lies.
    /// </summary>
    public IReadOnlyList<BillAllocation> GetAllocations(string? billId = null, string? voucherId = null)
    {
        var sql = """
            SELECT a.* FROM bill_allocation a
            JOIN voucher v ON v.id = a.voucher_id
            WHERE v.status = 'Active'
            """;
        var parameters = new List<(string, object?)>();
        if (billId is not null) { sql += " AND a.bill_id = $b"; parameters.Add(("$b", billId)); }
        if (voucherId is not null) { sql += " AND a.voucher_id = $v"; parameters.Add(("$v", voucherId)); }
        return Query(sql + ";", ReadAllocation, parameters.ToArray());
    }

    // =====================================================================
    // Balances
    // =====================================================================
    public decimal GetLedgerBalance(string ledgerId, DateOnly? upto = null)
    {
        var ledger = GetLedger(ledgerId);
        if (ledger is null) return 0m;

        // Debit and credit are read as strings and summed as decimal in managed code.
        // Letting SQLite add them would mean CAST to REAL, and a double cannot hold
        // 0.01 exactly; over a year of postings that drift becomes visible money.
        var sql = """
            SELECT p.debit, p.credit
            FROM posting p JOIN voucher v ON v.id = p.voucher_id
            WHERE p.ledger_id = $l AND v.status = 'Active'
            """;
        var parameters = new List<(string, object?)> { ("$l", ledgerId) };
        if (upto is not null) { sql += " AND v.date <= $d"; parameters.Add(("$d", Iso(upto.Value))); }

        var rows = Query(sql + ";", r => (Debit: Dec(r, 0), Credit: Dec(r, 1)), parameters.ToArray());

        var total = ledger.OpeningBalance;
        foreach (var (debit, credit) in rows) total += debit - credit;
        return Money.Round(total);
    }

    public decimal GetGroupBalance(string companyId, LedgerGroup group, DateOnly? upto = null)
    {
        var total = 0m;
        foreach (var ledger in GetLedgers(companyId, includeInactive: true).Where(l => l.Group == group))
            total += GetLedgerBalance(ledger.Id, upto);
        return Money.Round(total);
    }

    public IReadOnlyList<PostingRow> GetPostingRows(PostingQuery query)
    {
        var sql = """
            SELECT v.id, v.company_id, c.name, v.type, v.voucher_no, v.date,
                   p.ledger_id, l.name, l.ledger_group, v.party_id,
                   IFNULL(pt.name, ''), v.narration, p.debit, p.credit
            FROM posting p
            JOIN voucher v ON v.id = p.voucher_id
            JOIN ledger  l ON l.id = p.ledger_id
            JOIN company c ON c.id = v.company_id
            LEFT JOIN party pt ON pt.id = v.party_id
            WHERE 1=1
            """;
        var parameters = new List<(string, object?)>();

        if (!query.IncludeCancelled) sql += " AND v.status = 'Active'";
        if (query.CompanyId is not null) { sql += " AND v.company_id = $c"; parameters.Add(("$c", query.CompanyId)); }
        if (query.LedgerId is not null) { sql += " AND p.ledger_id = $l"; parameters.Add(("$l", query.LedgerId)); }
        if (query.Group is not null) { sql += " AND l.ledger_group = $g"; parameters.Add(("$g", query.Group.Value.ToString())); }
        if (query.From is not null) { sql += " AND v.date >= $f"; parameters.Add(("$f", Iso(query.From.Value))); }
        if (query.To is not null) { sql += " AND v.date <= $t"; parameters.Add(("$t", Iso(query.To.Value))); }
        if (query.PartyId is not null) { sql += " AND v.party_id = $p"; parameters.Add(("$p", query.PartyId)); }

        sql += " ORDER BY v.date, v.voucher_no, p.line_order;";

        return Query(sql, r => new PostingRow
        {
            VoucherId = r.GetString(0),
            CompanyId = r.GetString(1),
            CompanyName = r.GetString(2),
            Type = Enum.Parse<VoucherType>(r.GetString(3)),
            VoucherNo = r.GetString(4),
            Date = Date(r.GetString(5)),
            LedgerId = r.GetString(6),
            LedgerName = r.GetString(7),
            Group = Enum.Parse<LedgerGroup>(r.GetString(8)),
            PartyId = r.IsDBNull(9) ? null : r.GetString(9),
            PartyName = r.GetString(10),
            Narration = r.GetString(11),
            Debit = Dec(r, 12),
            Credit = Dec(r, 13)
        }, parameters.ToArray());
    }

    // =====================================================================
    // Writes
    // =====================================================================
    /// <summary>
    /// The voucher, the bill it raises and the allocations it settles, written in
    /// one transaction. If any part fails, none of it lands.
    /// </summary>
    public void SaveVoucher(PostedVoucher posted, string userName)
    {
        lock (_gate)
        {
            using var transaction = Connection.BeginTransaction();
            try
            {
                var voucher = posted.Voucher;

                if (posted.IsEdit && posted.ReplacesVoucherId is not null)
                {
                    // An edit supersedes rather than overwrites: the original is
                    // cancelled and kept, so history is never silently rewritten.
                    Execute(transaction,
                        "UPDATE voucher SET status='Cancelled', modified_utc=$m, modified_by=$u WHERE id=$id;",
                        ("$m", Iso(_utcNow())), ("$u", userName), ("$id", posted.ReplacesVoucherId));
                }

                Execute(transaction, """
                    INSERT INTO voucher(id, company_id, type, voucher_no, date, party_id,
                                        narration, reference, status, created_utc, created_by)
                    VALUES($id, $c, $t, $n, $d, $p, $nar, $ref, $s, $cu, $cb);
                    """,
                    ("$id", voucher.Id), ("$c", voucher.CompanyId), ("$t", voucher.Type.ToString()),
                    ("$n", voucher.VoucherNo), ("$d", Iso(voucher.Date)), ("$p", voucher.PartyId),
                    ("$nar", voucher.Narration), ("$ref", voucher.Reference),
                    ("$s", voucher.Status.ToString()), ("$cu", Iso(_utcNow())), ("$cb", userName));

                foreach (var posting in voucher.Postings)
                    Execute(transaction, """
                        INSERT INTO posting(id, voucher_id, ledger_id, debit, credit, line_order)
                        VALUES($id, $v, $l, $d, $c, $o);
                        """,
                        ("$id", posting.Id), ("$v", voucher.Id), ("$l", posting.LedgerId),
                        ("$d", Str(posting.Debit)), ("$c", Str(posting.Credit)), ("$o", posting.LineOrder));

                if (posted.RaisedBill is not null)
                {
                    var bill = posted.RaisedBill;
                    Execute(transaction, """
                        INSERT INTO bill(id, company_id, party_id, voucher_id, bill_no,
                                         bill_date, due_date, amount, kind)
                        VALUES($id, $c, $p, $v, $n, $bd, $dd, $a, $k);
                        """,
                        ("$id", bill.Id), ("$c", bill.CompanyId), ("$p", bill.PartyId),
                        ("$v", bill.VoucherId), ("$n", bill.BillNo), ("$bd", Iso(bill.BillDate)),
                        ("$dd", bill.DueDate is null ? null : Iso(bill.DueDate.Value)),
                        ("$a", Str(bill.Amount)), ("$k", bill.Kind.ToString()));
                }

                foreach (var allocation in posted.Allocations)
                    Execute(transaction, """
                        INSERT INTO bill_allocation(id, voucher_id, bill_id, amount, discount, created_utc)
                        VALUES($id, $v, $b, $a, $d, $cu);
                        """,
                        ("$id", allocation.Id), ("$v", voucher.Id), ("$b", allocation.BillId),
                        ("$a", Str(allocation.Amount)), ("$d", Str(allocation.Discount)),
                        ("$cu", Iso(_utcNow())));

                WriteAudit(transaction, new AuditEntry
                {
                    UserName = userName,
                    Action = posted.IsEdit ? AuditAction.Edit : AuditAction.Create,
                    EntityType = "Voucher",
                    EntityId = voucher.Id,
                    Summary = $"{voucher.Type} {voucher.VoucherNo} dated {voucher.Date:dd-MM-yyyy} " +
                              $"for {Money.Format(voucher.TotalDebit)}",
                    Detail = posted.Allocations.Count > 0
                        ? $"{posted.Allocations.Count} bill allocation(s)" : null
                });

                transaction.Commit();
                InvalidateCaches();
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }
    }

    /// <summary>
    /// Cancels a voucher. Nothing is deleted: the row stays, marked cancelled, and
    /// drops out of every balance because all queries filter on status (section 23).
    /// </summary>
    public void CancelVoucher(string voucherId, string userName, string reason)
    {
        lock (_gate)
        {
            var voucher = GetVoucher(voucherId)
                          ?? throw new InvalidOperationException("That voucher no longer exists.");

            using var transaction = Connection.BeginTransaction();
            try
            {
                // A sales bill that has been part-settled cannot be withdrawn without
                // unpicking the receipts that paid it; refusing is safer than leaving
                // an allocation pointing at a bill that no longer exists.
                var bills = Query("SELECT id FROM bill WHERE voucher_id = $v;",
                                  r => r.GetString(0), ("$v", voucherId));
                foreach (var billId in bills)
                {
                    var settled = GetAllocations(billId: billId)
                        .Where(a => a.VoucherId != voucherId)
                        .Sum(a => a.Applied);
                    if (settled > 0m)
                        throw new InvalidOperationException(
                            "This bill has already been part-settled. Cancel the receipts against it first.");
                }

                Execute(transaction,
                    "UPDATE voucher SET status='Cancelled', modified_utc=$m, modified_by=$u WHERE id=$id;",
                    ("$m", Iso(_utcNow())), ("$u", userName), ("$id", voucherId));

                WriteAudit(transaction, new AuditEntry
                {
                    UserName = userName,
                    Action = AuditAction.Cancel,
                    EntityType = "Voucher",
                    EntityId = voucherId,
                    Summary = $"Cancelled {voucher.Type} {voucher.VoucherNo}",
                    Detail = reason
                });

                transaction.Commit();
                InvalidateCaches();
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }
    }

    public void SaveCompany(Company company, string userName)
    {
        lock (_gate)
        {
            using var transaction = Connection.BeginTransaction();
            Execute(transaction, """
                INSERT INTO company(id, name, code, address, contact, gstin, fy_start, fy_end, status, created_utc)
                VALUES($id, $n, $c, $a, $ct, $g, $fs, $fe, $s, $cu)
                ON CONFLICT(id) DO UPDATE SET
                    name=$n, code=$c, address=$a, contact=$ct, gstin=$g,
                    fy_start=$fs, fy_end=$fe, status=$s;
                """,
                ("$id", company.Id), ("$n", company.Name), ("$c", company.Code),
                ("$a", company.Address), ("$ct", company.Contact), ("$g", company.Gstin),
                ("$fs", Iso(company.FinancialYearStart)), ("$fe", Iso(company.FinancialYearEnd)),
                ("$s", company.Status.ToString()), ("$cu", Iso(company.CreatedUtc)));

            WriteAudit(transaction, new AuditEntry
            {
                UserName = userName, Action = AuditAction.Create, EntityType = "Company",
                EntityId = company.Id, Summary = $"Saved company {company.Name}"
            });
            transaction.Commit();
            InvalidateCaches();
        }
    }

    private void WriteLedger(SqliteTransaction transaction, Ledger ledger) =>
        Execute(transaction, """
            INSERT INTO ledger(id, company_id, name, ledger_group, opening_balance,
                               party_id, is_system, status)
            VALUES($id, $c, $n, $g, $o, $p, $sys, $s)
            ON CONFLICT(id) DO UPDATE SET
                name=$n, ledger_group=$g, opening_balance=$o, status=$s;
            """,
            ("$id", ledger.Id), ("$c", ledger.CompanyId), ("$n", ledger.Name),
            ("$g", ledger.Group.ToString()), ("$o", Str(ledger.OpeningBalance)),
            ("$p", ledger.PartyId), ("$sys", ledger.IsSystem ? 1 : 0),
            ("$s", ledger.Status.ToString()));

    private void WriteParty(SqliteTransaction transaction, Party party) =>
        Execute(transaction, """
            INSERT INTO party(id, name, code, address, mobile, email, gstin,
                              classification, group_name, status, created_utc)
            VALUES($id, $n, $c, $a, $m, $e, $g, $cl, $gr, $s, $cu)
            ON CONFLICT(id) DO UPDATE SET
                name=$n, code=$c, address=$a, mobile=$m, email=$e, gstin=$g,
                classification=$cl, group_name=$gr, status=$s;
            """,
            ("$id", party.Id), ("$n", party.Name), ("$c", party.Code),
            ("$a", party.Address), ("$m", party.Mobile), ("$e", party.Email),
            ("$g", party.Gstin), ("$cl", party.Classification.ToString()),
            ("$gr", party.GroupName), ("$s", party.Status.ToString()),
            ("$cu", Iso(party.CreatedUtc)));

    private void WritePartyLink(SqliteTransaction transaction, PartyCompanyLink link) =>
        Execute(transaction, """
            INSERT INTO party_company_link(id, party_id, company_id, ledger_id, opening_balance, status)
            VALUES($id, $p, $c, $l, $o, $s)
            ON CONFLICT(id) DO UPDATE SET opening_balance=$o, status=$s;
            """,
            ("$id", link.Id), ("$p", link.PartyId), ("$c", link.CompanyId),
            ("$l", link.LedgerId), ("$o", Str(link.OpeningBalance)),
            ("$s", link.Status.ToString()));

    /// <summary>
    /// Creates or updates a party together with its sub-ledgers and company links,
    /// all in one transaction and in dependency order.
    ///
    /// The order is not cosmetic. `ledger.party_id` references `party(id)`, so a
    /// sub-ledger written before its party violates the foreign key. An earlier
    /// version of the Masters screen saved the ledgers first and every attempt to
    /// add a party failed. Doing it here, once, means no screen can get it wrong
    /// again - and a party can never be left half-created.
    /// </summary>
    public void SavePartyWithLedgers(Party party, IEnumerable<Ledger> ledgers,
                                     IEnumerable<PartyCompanyLink> links, string userName)
    {
        lock (_gate)
        {
            using var transaction = Connection.BeginTransaction();
            try
            {
                WriteParty(transaction, party);
                foreach (var ledger in ledgers) WriteLedger(transaction, ledger);
                foreach (var link in links) WritePartyLink(transaction, link);

                WriteAudit(transaction, new AuditEntry
                {
                    UserName = userName, Action = AuditAction.Create, EntityType = "Party",
                    EntityId = party.Id,
                    Summary = $"Saved party {party.Name} with {links.Count()} company link(s)"
                });

                transaction.Commit();
                InvalidateCaches();
            }
            catch
            {
                transaction.Rollback();
                throw;
            }
        }
    }

    public void SaveLedger(Ledger ledger, string userName)
    {
        lock (_gate)
        {
            using var transaction = Connection.BeginTransaction();
            WriteLedger(transaction, ledger);

            WriteAudit(transaction, new AuditEntry
            {
                UserName = userName, Action = AuditAction.Create, EntityType = "Ledger",
                EntityId = ledger.Id, Summary = $"Saved ledger {ledger.Name}"
            });
            transaction.Commit();
            InvalidateCaches();
        }
    }

    public void SaveParty(Party party, IEnumerable<PartyCompanyLink> links, string userName)
    {
        lock (_gate)
        {
            using var transaction = Connection.BeginTransaction();
            WriteParty(transaction, party);
            foreach (var link in links) WritePartyLink(transaction, link);

            WriteAudit(transaction, new AuditEntry
            {
                UserName = userName, Action = AuditAction.Create, EntityType = "Party",
                EntityId = party.Id, Summary = $"Saved party {party.Name}"
            });
            transaction.Commit();
            InvalidateCaches();
        }
    }

    public void SaveBankAccount(BankAccount account, string userName)
    {
        lock (_gate)
        {
            using var transaction = Connection.BeginTransaction();
            Execute(transaction, """
                INSERT INTO bank_account(id, company_id, ledger_id, bank_name, display_name,
                                         account_number, ifsc, status)
                VALUES($id, $c, $l, $b, $d, $a, $i, $s)
                ON CONFLICT(id) DO UPDATE SET
                    bank_name=$b, display_name=$d, account_number=$a, ifsc=$i, status=$s;
                """,
                ("$id", account.Id), ("$c", account.CompanyId), ("$l", account.LedgerId),
                ("$b", account.BankName), ("$d", account.DisplayName),
                ("$a", account.AccountNumber), ("$i", account.Ifsc),
                ("$s", account.Status.ToString()));

            WriteAudit(transaction, new AuditEntry
            {
                UserName = userName, Action = AuditAction.Create, EntityType = "BankAccount",
                EntityId = account.Id, Summary = $"Saved bank account {account.DisplayName}"
            });
            transaction.Commit();
            InvalidateCaches();
        }
    }

    public void SaveDayClosing(DayClosing closing, string userName)
    {
        lock (_gate)
        {
            using var transaction = Connection.BeginTransaction();
            Execute(transaction, """
                INSERT INTO day_closing(id, date, company_id, closed_utc, closed_by,
                                        closing_cash, closing_bank, day_receipts, day_payments,
                                        day_sales, party_outstanding, discount_allowed,
                                        folder_path, reopened, reopen_reason)
                VALUES($id, $d, $c, $cu, $cb, $cc, $ck, $dr, $dp, $ds, $po, $da, $fp, $ro, $rr)
                ON CONFLICT(id) DO UPDATE SET
                    reopened=$ro, reopen_reason=$rr;
                """,
                ("$id", closing.Id), ("$d", Iso(closing.Date)), ("$c", closing.CompanyId),
                ("$cu", Iso(closing.ClosedUtc)), ("$cb", closing.ClosedBy),
                ("$cc", Str(closing.ClosingCash)), ("$ck", Str(closing.ClosingBank)),
                ("$dr", Str(closing.DayReceipts)), ("$dp", Str(closing.DayPayments)),
                ("$ds", Str(closing.DaySales)), ("$po", Str(closing.PartyOutstanding)),
                ("$da", Str(closing.DiscountAllowed)), ("$fp", closing.FolderPath),
                ("$ro", closing.Reopened ? 1 : 0), ("$rr", closing.ReopenReason));

            WriteAudit(transaction, new AuditEntry
            {
                UserName = userName,
                Action = closing.Reopened ? AuditAction.DayReopen : AuditAction.DayEndClosing,
                EntityType = "DayClosing", EntityId = closing.Id,
                Summary = $"Day {closing.Date:dd-MM-yyyy} " +
                          (closing.Reopened ? "reopened" : "closed") +
                          $", closing cash {Money.Format(closing.ClosingCash)}",
                Detail = closing.ReopenReason
            });
            transaction.Commit();
        }
    }

    public IReadOnlyList<DayClosing> GetDayClosings(DateOnly? from = null, DateOnly? to = null)
    {
        var sql = "SELECT * FROM day_closing WHERE 1=1";
        var parameters = new List<(string, object?)>();
        if (from is not null) { sql += " AND date >= $f"; parameters.Add(("$f", Iso(from.Value))); }
        if (to is not null) { sql += " AND date <= $t"; parameters.Add(("$t", Iso(to.Value))); }
        return Query(sql + " ORDER BY date DESC;", ReadDayClosing, parameters.ToArray());
    }

    // =====================================================================
    // Audit
    // =====================================================================
    public void WriteAudit(AuditEntry entry)
    {
        lock (_gate)
        {
            using var transaction = Connection.BeginTransaction();
            WriteAudit(transaction, entry);
            transaction.Commit();
        }
    }

    private void WriteAudit(SqliteTransaction transaction, AuditEntry entry) =>
        Execute(transaction, """
            INSERT INTO audit_log(timestamp_utc, user_name, action, entity_type, entity_id, summary, detail)
            VALUES($t, $u, $a, $et, $ei, $s, $d);
            """,
            ("$t", Iso(entry.TimestampUtc)), ("$u", entry.UserName),
            ("$a", entry.Action.ToString()), ("$et", entry.EntityType),
            ("$ei", entry.EntityId), ("$s", entry.Summary), ("$d", entry.Detail));

    public IReadOnlyList<AuditEntry> GetAudit(DateTime? fromUtc = null, DateTime? toUtc = null, int limit = 500)
    {
        var sql = "SELECT id, timestamp_utc, user_name, action, entity_type, entity_id, summary, detail " +
                  "FROM audit_log WHERE 1=1";
        var parameters = new List<(string, object?)>();
        if (fromUtc is not null) { sql += " AND timestamp_utc >= $f"; parameters.Add(("$f", Iso(fromUtc.Value))); }
        if (toUtc is not null) { sql += " AND timestamp_utc <= $t"; parameters.Add(("$t", Iso(toUtc.Value))); }
        sql += $" ORDER BY id DESC LIMIT {Math.Clamp(limit, 1, 10000)};";

        return Query(sql, r => new AuditEntry
        {
            Id = r.GetInt64(0),
            TimestampUtc = DateTime.Parse(r.GetString(1), CultureInfo.InvariantCulture,
                                          DateTimeStyles.RoundtripKind),
            UserName = r.GetString(2),
            Action = Enum.Parse<AuditAction>(r.GetString(3)),
            EntityType = r.GetString(4),
            EntityId = r.GetString(5),
            Summary = r.GetString(6),
            Detail = r.IsDBNull(7) ? null : r.GetString(7)
        }, parameters.ToArray());
    }

    // =====================================================================
    // Users and settings
    // =====================================================================
    public AppUser? GetUser(string userName) =>
        Query("SELECT * FROM app_user WHERE user_name = $u;", ReadUser, ("$u", userName)).FirstOrDefault();

    public IReadOnlyList<AppUser> GetUsers() =>
        Query("SELECT * FROM app_user ORDER BY user_name;", ReadUser);

    public void SaveUser(AppUser user)
    {
        lock (_gate)
        {
            Execute("""
                INSERT INTO app_user(id, user_name, password_hash, password_salt, iterations,
                                     role, status, last_login_utc, failed_attempts, locked_until_utc)
                VALUES($id, $u, $h, $s, $i, $r, $st, $ll, $fa, $lu)
                ON CONFLICT(id) DO UPDATE SET
                    user_name=$u, password_hash=$h, password_salt=$s, iterations=$i,
                    role=$r, status=$st, last_login_utc=$ll, failed_attempts=$fa, locked_until_utc=$lu;
                """,
                ("$id", user.Id), ("$u", user.UserName), ("$h", user.PasswordHash),
                ("$s", user.PasswordSalt), ("$i", user.Iterations), ("$r", user.Role.ToString()),
                ("$st", user.Status.ToString()),
                ("$ll", user.LastLoginUtc is null ? null : Iso(user.LastLoginUtc.Value)),
                ("$fa", user.FailedAttempts),
                ("$lu", user.LockedUntilUtc is null ? null : Iso(user.LockedUntilUtc.Value)));
        }
    }

    public string? GetSetting(string key) =>
        Query("SELECT value FROM app_setting WHERE key = $k;", r => r.GetString(0), ("$k", key))
            .FirstOrDefault();

    public void SetSetting(string key, string value) =>
        Execute("INSERT INTO app_setting(key, value) VALUES($k, $v) " +
                "ON CONFLICT(key) DO UPDATE SET value=$v;", ("$k", key), ("$v", value));

    // =====================================================================
    // Plumbing
    // =====================================================================
    private void InvalidateCaches()
    {
        _companies = null;
        _ledgers = null;
        _parties = null;
        _links = null;
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map,
                             params (string Name, object? Value)[] parameters)
    {
        using var command = Connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);

        using var reader = command.ExecuteReader();
        var results = new List<T>();
        while (reader.Read()) results.Add(map(reader));
        return results;
    }

    private void Execute(string sql, params (string Name, object? Value)[] parameters) =>
        Execute(null, sql, parameters);

    private void Execute(SqliteTransaction? transaction, string sql,
                         params (string Name, object? Value)[] parameters)
    {
        using var command = Connection.CreateCommand();
        if (transaction is not null) command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    private long ScalarLong(string sql)
    {
        using var command = Connection.CreateCommand();
        command.CommandText = sql;
        var result = command.ExecuteScalar();
        return result is null or DBNull ? 0 : Convert.ToInt64(result, CultureInfo.InvariantCulture);
    }

    // --- conversions ---
    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private static string Iso(DateTime value) => value.ToString("o", CultureInfo.InvariantCulture);
    private static string Str(decimal value) => Money.Round(value).ToString(CultureInfo.InvariantCulture);

    private static DateOnly Date(string value) =>
        DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static decimal Dec(SqliteDataReader reader, int index) =>
        reader.IsDBNull(index) ? 0m
            : decimal.Parse(reader.GetString(index), NumberStyles.Any, CultureInfo.InvariantCulture);

    private static decimal DecNamed(SqliteDataReader reader, string column) =>
        Dec(reader, reader.GetOrdinal(column));

    // --- row readers ---
    private static Company ReadCompany(SqliteDataReader r) => new()
    {
        Id = r.GetString(r.GetOrdinal("id")),
        Name = r.GetString(r.GetOrdinal("name")),
        Code = r.GetString(r.GetOrdinal("code")),
        Address = r.GetString(r.GetOrdinal("address")),
        Contact = r.GetString(r.GetOrdinal("contact")),
        Gstin = r.GetString(r.GetOrdinal("gstin")),
        FinancialYearStart = Date(r.GetString(r.GetOrdinal("fy_start"))),
        FinancialYearEnd = Date(r.GetString(r.GetOrdinal("fy_end"))),
        Status = Enum.Parse<RecordStatus>(r.GetString(r.GetOrdinal("status"))),
        CreatedUtc = DateTime.Parse(r.GetString(r.GetOrdinal("created_utc")),
                                    CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
    };

    private static Ledger ReadLedger(SqliteDataReader r) => new()
    {
        Id = r.GetString(r.GetOrdinal("id")),
        CompanyId = r.GetString(r.GetOrdinal("company_id")),
        Name = r.GetString(r.GetOrdinal("name")),
        Group = Enum.Parse<LedgerGroup>(r.GetString(r.GetOrdinal("ledger_group"))),
        OpeningBalance = DecNamed(r, "opening_balance"),
        PartyId = r.IsDBNull(r.GetOrdinal("party_id")) ? null : r.GetString(r.GetOrdinal("party_id")),
        IsSystem = r.GetInt32(r.GetOrdinal("is_system")) == 1,
        Status = Enum.Parse<RecordStatus>(r.GetString(r.GetOrdinal("status")))
    };

    private static Party ReadParty(SqliteDataReader r) => new()
    {
        Id = r.GetString(r.GetOrdinal("id")),
        Name = r.GetString(r.GetOrdinal("name")),
        Code = r.GetString(r.GetOrdinal("code")),
        Address = r.GetString(r.GetOrdinal("address")),
        Mobile = r.GetString(r.GetOrdinal("mobile")),
        Email = r.GetString(r.GetOrdinal("email")),
        Gstin = r.GetString(r.GetOrdinal("gstin")),
        Classification = Enum.Parse<PartyClassification>(r.GetString(r.GetOrdinal("classification"))),
        GroupName = r.GetString(r.GetOrdinal("group_name")),
        Status = Enum.Parse<RecordStatus>(r.GetString(r.GetOrdinal("status"))),
        CreatedUtc = DateTime.Parse(r.GetString(r.GetOrdinal("created_utc")),
                                    CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
    };

    private static PartyCompanyLink ReadLink(SqliteDataReader r) => new()
    {
        Id = r.GetString(r.GetOrdinal("id")),
        PartyId = r.GetString(r.GetOrdinal("party_id")),
        CompanyId = r.GetString(r.GetOrdinal("company_id")),
        LedgerId = r.GetString(r.GetOrdinal("ledger_id")),
        OpeningBalance = DecNamed(r, "opening_balance"),
        Status = Enum.Parse<RecordStatus>(r.GetString(r.GetOrdinal("status")))
    };

    private static BankAccount ReadBankAccount(SqliteDataReader r) => new()
    {
        Id = r.GetString(r.GetOrdinal("id")),
        CompanyId = r.GetString(r.GetOrdinal("company_id")),
        LedgerId = r.GetString(r.GetOrdinal("ledger_id")),
        BankName = r.GetString(r.GetOrdinal("bank_name")),
        DisplayName = r.GetString(r.GetOrdinal("display_name")),
        AccountNumber = r.GetString(r.GetOrdinal("account_number")),
        Ifsc = r.GetString(r.GetOrdinal("ifsc")),
        Status = Enum.Parse<RecordStatus>(r.GetString(r.GetOrdinal("status")))
    };

    private static Voucher ReadVoucher(SqliteDataReader r) => new()
    {
        Id = r.GetString(r.GetOrdinal("id")),
        CompanyId = r.GetString(r.GetOrdinal("company_id")),
        Type = Enum.Parse<VoucherType>(r.GetString(r.GetOrdinal("type"))),
        VoucherNo = r.GetString(r.GetOrdinal("voucher_no")),
        Date = Date(r.GetString(r.GetOrdinal("date"))),
        PartyId = r.IsDBNull(r.GetOrdinal("party_id")) ? null : r.GetString(r.GetOrdinal("party_id")),
        Narration = r.GetString(r.GetOrdinal("narration")),
        Reference = r.GetString(r.GetOrdinal("reference")),
        Status = Enum.Parse<VoucherStatus>(r.GetString(r.GetOrdinal("status"))),
        CreatedUtc = DateTime.Parse(r.GetString(r.GetOrdinal("created_utc")),
                                    CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        CreatedBy = r.GetString(r.GetOrdinal("created_by")),
        ModifiedUtc = r.IsDBNull(r.GetOrdinal("modified_utc")) ? null
            : DateTime.Parse(r.GetString(r.GetOrdinal("modified_utc")),
                             CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        ModifiedBy = r.IsDBNull(r.GetOrdinal("modified_by")) ? null : r.GetString(r.GetOrdinal("modified_by"))
    };

    private static Posting ReadPosting(SqliteDataReader r) => new()
    {
        Id = r.GetString(r.GetOrdinal("id")),
        VoucherId = r.GetString(r.GetOrdinal("voucher_id")),
        LedgerId = r.GetString(r.GetOrdinal("ledger_id")),
        Debit = DecNamed(r, "debit"),
        Credit = DecNamed(r, "credit"),
        LineOrder = r.GetInt32(r.GetOrdinal("line_order"))
    };

    private static Bill ReadBill(SqliteDataReader r) => new()
    {
        Id = r.GetString(r.GetOrdinal("id")),
        CompanyId = r.GetString(r.GetOrdinal("company_id")),
        PartyId = r.GetString(r.GetOrdinal("party_id")),
        VoucherId = r.GetString(r.GetOrdinal("voucher_id")),
        BillNo = r.GetString(r.GetOrdinal("bill_no")),
        BillDate = Date(r.GetString(r.GetOrdinal("bill_date"))),
        DueDate = r.IsDBNull(r.GetOrdinal("due_date")) ? null
            : Date(r.GetString(r.GetOrdinal("due_date"))),
        Amount = DecNamed(r, "amount"),
        Kind = Enum.Parse<BillKind>(r.GetString(r.GetOrdinal("kind")))
    };

    private static BillAllocation ReadAllocation(SqliteDataReader r) => new()
    {
        Id = r.GetString(r.GetOrdinal("id")),
        VoucherId = r.GetString(r.GetOrdinal("voucher_id")),
        BillId = r.GetString(r.GetOrdinal("bill_id")),
        Amount = DecNamed(r, "amount"),
        Discount = DecNamed(r, "discount"),
        CreatedUtc = DateTime.Parse(r.GetString(r.GetOrdinal("created_utc")),
                                    CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
    };

    private static DayClosing ReadDayClosing(SqliteDataReader r) => new()
    {
        Id = r.GetString(r.GetOrdinal("id")),
        Date = Date(r.GetString(r.GetOrdinal("date"))),
        CompanyId = r.IsDBNull(r.GetOrdinal("company_id")) ? null : r.GetString(r.GetOrdinal("company_id")),
        ClosedUtc = DateTime.Parse(r.GetString(r.GetOrdinal("closed_utc")),
                                   CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        ClosedBy = r.GetString(r.GetOrdinal("closed_by")),
        ClosingCash = DecNamed(r, "closing_cash"),
        ClosingBank = DecNamed(r, "closing_bank"),
        DayReceipts = DecNamed(r, "day_receipts"),
        DayPayments = DecNamed(r, "day_payments"),
        DaySales = DecNamed(r, "day_sales"),
        PartyOutstanding = DecNamed(r, "party_outstanding"),
        DiscountAllowed = DecNamed(r, "discount_allowed"),
        FolderPath = r.GetString(r.GetOrdinal("folder_path")),
        Reopened = r.GetInt32(r.GetOrdinal("reopened")) == 1,
        ReopenReason = r.IsDBNull(r.GetOrdinal("reopen_reason")) ? null : r.GetString(r.GetOrdinal("reopen_reason"))
    };

    private static AppUser ReadUser(SqliteDataReader r) => new()
    {
        Id = r.GetString(r.GetOrdinal("id")),
        UserName = r.GetString(r.GetOrdinal("user_name")),
        PasswordHash = r.GetString(r.GetOrdinal("password_hash")),
        PasswordSalt = r.GetString(r.GetOrdinal("password_salt")),
        Iterations = r.GetInt32(r.GetOrdinal("iterations")),
        Role = Enum.Parse<UserRole>(r.GetString(r.GetOrdinal("role"))),
        Status = Enum.Parse<RecordStatus>(r.GetString(r.GetOrdinal("status"))),
        LastLoginUtc = r.IsDBNull(r.GetOrdinal("last_login_utc")) ? null
            : DateTime.Parse(r.GetString(r.GetOrdinal("last_login_utc")),
                             CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        FailedAttempts = r.GetInt32(r.GetOrdinal("failed_attempts")),
        LockedUntilUtc = r.IsDBNull(r.GetOrdinal("locked_until_utc")) ? null
            : DateTime.Parse(r.GetString(r.GetOrdinal("locked_until_utc")),
                             CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
    };

    /// <summary>
    /// SQLite's own online backup. Never a file copy: copying a database that is
    /// being written produces a file that opens cleanly and is internally wrong,
    /// which is the worst possible failure for a backup (section 5.1).
    /// </summary>
    public void BackupTo(string destinationPath)
    {
        lock (_gate)
        {
            var directory = Path.GetDirectoryName(destinationPath);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var builder = new SqliteConnectionStringBuilder
            {
                DataSource = destinationPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
                Password = _encryptionKey
            };

            using var destination = new SqliteConnection(builder.ConnectionString);
            destination.Open();
            Connection.BackupDatabase(destination);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _connection?.Close();
            _connection?.Dispose();
            _connection = null;
        }
    }
}
