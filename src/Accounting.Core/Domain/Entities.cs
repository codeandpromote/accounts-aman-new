namespace Accounting.Core.Domain;

/// <summary>
/// A company in the group. Each one keeps independent books; consolidation happens
/// only in reporting, never by mixing postings.
/// </summary>
public sealed class Company
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public string Address { get; set; } = "";
    public string Contact { get; set; } = "";
    public string Gstin { get; set; } = "";
    public DateOnly FinancialYearStart { get; set; }
    public DateOnly FinancialYearEnd { get; set; }
    public RecordStatus Status { get; set; } = RecordStatus.Active;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public string FinancialYearLabel =>
        $"FY {FinancialYearStart:yyyy}-{FinancialYearEnd:yy}";
}

/// <summary>
/// An account head. Party sub-ledgers carry a PartyId; everything else leaves it null.
/// Opening balance is signed: positive is debit, negative is credit.
/// </summary>
public sealed class Ledger
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CompanyId { get; set; } = "";
    public string Name { get; set; } = "";
    public LedgerGroup Group { get; set; }
    public decimal OpeningBalance { get; set; }
    public string? PartyId { get; set; }
    public bool IsSystem { get; set; }
    public RecordStatus Status { get; set; } = RecordStatus.Active;

    public bool IsCashOrBank => Group is LedgerGroup.Cash or LedgerGroup.Bank;

    /// <summary>True when a debit increases this account.</summary>
    public bool IsDebitNature => Group is
        LedgerGroup.Cash or LedgerGroup.Bank or LedgerGroup.SundryDebtors or
        LedgerGroup.Purchase or LedgerGroup.DiscountAllowed or
        LedgerGroup.GeneralExpenses or LedgerGroup.FixedAssets;
}

/// <summary>
/// One party master for the whole group. A party trading with three companies is
/// entered once here and linked to three sub-ledgers, so its name, phone and GSTIN
/// are never duplicated while its balances stay separable by company.
/// </summary>
public sealed class Party
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public string Address { get; set; } = "";
    public string Mobile { get; set; } = "";
    public string Email { get; set; } = "";
    public string Gstin { get; set; } = "";
    public PartyClassification Classification { get; set; } = PartyClassification.Debtor;
    public string GroupName { get; set; } = "";
    public RecordStatus Status { get; set; } = RecordStatus.Active;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Links a party master to one company, through that company's sub-ledger.</summary>
public sealed class PartyCompanyLink
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string PartyId { get; set; } = "";
    public string CompanyId { get; set; } = "";
    public string LedgerId { get; set; } = "";
    public decimal OpeningBalance { get; set; }   // signed: +Dr receivable, -Cr payable
    public RecordStatus Status { get; set; } = RecordStatus.Active;
}

public sealed class BankAccount
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CompanyId { get; set; } = "";
    public string LedgerId { get; set; } = "";
    public string BankName { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string AccountNumber { get; set; } = "";
    public string Ifsc { get; set; } = "";
    public RecordStatus Status { get; set; } = RecordStatus.Active;

    /// <summary>Account numbers are shown masked everywhere except the master screen.</summary>
    public string MaskedAccountNumber =>
        string.IsNullOrWhiteSpace(AccountNumber) || AccountNumber.Length <= 4
            ? AccountNumber
            : new string('X', AccountNumber.Length - 4) + AccountNumber[^4..];
}

/// <summary>One side of a double entry. Exactly one of Debit and Credit is non-zero.</summary>
public sealed class Posting
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string VoucherId { get; set; } = "";
    public string LedgerId { get; set; } = "";
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public int LineOrder { get; set; }

    public decimal Signed => Debit - Credit;
}

public sealed class Voucher
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CompanyId { get; set; } = "";
    public VoucherType Type { get; set; }
    public string VoucherNo { get; set; } = "";
    public DateOnly Date { get; set; }
    public string? PartyId { get; set; }
    public string Narration { get; set; } = "";
    public string Reference { get; set; } = "";
    public VoucherStatus Status { get; set; } = VoucherStatus.Active;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string CreatedBy { get; set; } = "";
    public DateTime? ModifiedUtc { get; set; }
    public string? ModifiedBy { get; set; }

    public List<Posting> Postings { get; set; } = new();

    public decimal TotalDebit => Postings.Sum(p => p.Debit);
    public decimal TotalCredit => Postings.Sum(p => p.Credit);
    public bool IsBalanced => TotalDebit == TotalCredit;
    public bool IsActive => Status == VoucherStatus.Active;
}

/// <summary>A bill-wise outstanding record, raised by a credit Sales or Purchase.</summary>
public sealed class Bill
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CompanyId { get; set; } = "";
    public string PartyId { get; set; } = "";
    public string VoucherId { get; set; } = "";
    public string BillNo { get; set; } = "";
    public DateOnly BillDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public decimal Amount { get; set; }
    public BillKind Kind { get; set; }
}

/// <summary>
/// Settlement of part of a bill by a Receipt or Payment. Discount is recorded
/// alongside the money so a bill can close at its full value while the cash
/// column shows only what actually arrived.
/// </summary>
public sealed class BillAllocation
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string VoucherId { get; set; } = "";
    public string BillId { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal Discount { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    public decimal Applied => Amount + Discount;
}

public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTime TimestampUtc { get; set; } = DateTime.UtcNow;
    public string UserName { get; set; } = "";
    public AuditAction Action { get; set; }
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string Summary { get; set; } = "";
    public string? Detail { get; set; }
}

public sealed class DayClosing
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public DateOnly Date { get; set; }
    public string? CompanyId { get; set; }          // null = whole group
    public DateTime ClosedUtc { get; set; } = DateTime.UtcNow;
    public string ClosedBy { get; set; } = "";
    public decimal ClosingCash { get; set; }
    public decimal ClosingBank { get; set; }
    public decimal DayReceipts { get; set; }
    public decimal DayPayments { get; set; }
    public decimal DaySales { get; set; }
    public decimal PartyOutstanding { get; set; }
    public decimal DiscountAllowed { get; set; }
    public string FolderPath { get; set; } = "";
    public bool Reopened { get; set; }
    public string? ReopenReason { get; set; }
}

public sealed class AppUser
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string UserName { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string PasswordSalt { get; set; } = "";
    public int Iterations { get; set; }
    public UserRole Role { get; set; } = UserRole.Operator;
    public RecordStatus Status { get; set; } = RecordStatus.Active;
    public DateTime? LastLoginUtc { get; set; }
    public int FailedAttempts { get; set; }
    public DateTime? LockedUntilUtc { get; set; }
}

/// <summary>A bill with its settlement worked out, as the outstanding screens show it.</summary>
public sealed class BillOutstanding
{
    public Bill Bill { get; init; } = null!;
    public decimal Settled { get; init; }
    public decimal DiscountGiven { get; init; }
    public decimal Outstanding { get; init; }
    public int DaysPending { get; init; }

    public BillStatus Status => Outstanding <= 0m
        ? BillStatus.FullyPaid
        : Outstanding < Bill.Amount ? BillStatus.PartiallyPaid : BillStatus.Unpaid;
}

/// <summary>An allocation requested by the user, before the engine has accepted it.</summary>
public sealed class AllocationRequest
{
    public string BillId { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal Discount { get; set; }
}
