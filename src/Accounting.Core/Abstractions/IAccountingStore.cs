using Accounting.Core.Domain;

namespace Accounting.Core.Abstractions;

/// <summary>
/// Everything the accounting engine and the reports read. One interface, one engine:
/// the dashboard, the cash book, the party ledger and every export all come through
/// here, so no screen can show a figure the ledger does not support (section 23).
/// </summary>
public interface IAccountingStore
{
    // --- masters ---
    IReadOnlyList<Company> GetCompanies(bool includeInactive = false);
    Company? GetCompany(string companyId);
    IReadOnlyList<Ledger> GetLedgers(string companyId, bool includeInactive = false);
    Ledger? GetLedger(string ledgerId);
    IReadOnlyList<Party> GetParties(bool includeInactive = false);
    Party? GetParty(string partyId);
    IReadOnlyList<PartyCompanyLink> GetPartyLinks(string? companyId = null, string? partyId = null);
    IReadOnlyList<BankAccount> GetBankAccounts(string companyId, bool includeInactive = false);

    // --- vouchers ---
    IReadOnlyList<Voucher> GetVouchers(VoucherQuery query);
    Voucher? GetVoucher(string voucherId);
    string NextVoucherNumber(string companyId, VoucherType type);

    // --- bills ---
    IReadOnlyList<Bill> GetBills(string companyId, string? partyId = null, BillKind? kind = null);
    Bill? GetBill(string billId);
    IReadOnlyList<BillAllocation> GetAllocations(string? billId = null, string? voucherId = null);

    // --- balances, derived from postings only ---
    decimal GetLedgerBalance(string ledgerId, DateOnly? upto = null);
    decimal GetGroupBalance(string companyId, LedgerGroup group, DateOnly? upto = null);
    IReadOnlyList<PostingRow> GetPostingRows(PostingQuery query);

    // --- writes, each atomic ---
    void SaveVoucher(PostedVoucher posted, string userName);
    void CancelVoucher(string voucherId, string userName, string reason);
    void SaveCompany(Company company, string userName);
    void SaveParty(Party party, IEnumerable<PartyCompanyLink> links, string userName);
    void SaveLedger(Ledger ledger, string userName);
    void SaveBankAccount(BankAccount account, string userName);
    void SaveDayClosing(DayClosing closing, string userName);
    IReadOnlyList<DayClosing> GetDayClosings(DateOnly? from = null, DateOnly? to = null);

    // --- audit ---
    void WriteAudit(AuditEntry entry);
    IReadOnlyList<AuditEntry> GetAudit(DateTime? fromUtc = null, DateTime? toUtc = null, int limit = 500);
}

public sealed class VoucherQuery
{
    public string? CompanyId { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public VoucherType? Type { get; set; }
    public string? PartyId { get; set; }
    public string? SearchText { get; set; }
    public bool IncludeCancelled { get; set; }
    public int? Limit { get; set; }
}

public sealed class PostingQuery
{
    public string? CompanyId { get; set; }
    public string? LedgerId { get; set; }
    public LedgerGroup? Group { get; set; }
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public string? PartyId { get; set; }
    public bool IncludeCancelled { get; set; }
}

/// <summary>A posting joined to its voucher: the row shape every book and ledger needs.</summary>
public sealed class PostingRow
{
    public string VoucherId { get; init; } = "";
    public string CompanyId { get; init; } = "";
    public string CompanyName { get; init; } = "";
    public VoucherType Type { get; init; }
    public string VoucherNo { get; init; } = "";
    public DateOnly Date { get; init; }
    public string LedgerId { get; init; } = "";
    public string LedgerName { get; init; } = "";
    public LedgerGroup Group { get; init; }
    public string? PartyId { get; init; }
    public string PartyName { get; init; } = "";
    public string Narration { get; init; } = "";
    public decimal Debit { get; init; }
    public decimal Credit { get; init; }

    public decimal Signed => Debit - Credit;
}

/// <summary>
/// A voucher the engine has validated, together with any bill it raises and the
/// allocations it settles. The store writes all three in one database transaction
/// or writes none of them.
/// </summary>
public sealed class PostedVoucher
{
    public Voucher Voucher { get; init; } = null!;
    public Bill? RaisedBill { get; init; }
    public IReadOnlyList<BillAllocation> Allocations { get; init; } = Array.Empty<BillAllocation>();
    public bool IsEdit { get; init; }
    public string? ReplacesVoucherId { get; init; }
}
