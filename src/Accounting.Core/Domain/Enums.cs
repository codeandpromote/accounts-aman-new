namespace Accounting.Core.Domain;

/// <summary>The six voucher types the client's workflow needs. Nothing else posts.</summary>
public enum VoucherType
{
    Sales,
    Purchase,
    Receipt,
    Payment,
    Contra,
    Journal
}

/// <summary>
/// Ledger groups, and with them the natural side of each account. Everything the
/// engine knows about how an account behaves comes from its group, so adding a
/// ledger head never requires new posting code.
/// </summary>
public enum LedgerGroup
{
    Cash,
    Bank,
    SundryDebtors,
    SundryCreditors,
    Sales,
    Purchase,
    DiscountAllowed,
    DiscountReceived,
    GeneralExpenses,
    OtherIncome,
    Capital,
    FixedAssets,
    Loans
}

public enum BillKind
{
    Receivable,
    Payable
}

public enum BillStatus
{
    Unpaid,
    PartiallyPaid,
    FullyPaid
}

/// <summary>Credit sale or purchase raises a bill; cash does not.</summary>
public enum TradeMode
{
    Credit,
    Cash,
    Bank
}

public enum PartyClassification
{
    Debtor,
    Creditor,
    Both,
    General
}

public enum VoucherStatus
{
    Active,
    Cancelled
}

public enum UserRole
{
    Administrator,
    Operator
}

public enum RecordStatus
{
    Active,
    Inactive
}

public enum AuditAction
{
    Login,
    LoginFailed,
    Logout,
    Create,
    Edit,
    Cancel,
    Delete,
    BillAllocation,
    DiscountAdjustment,
    DayEndClosing,
    DayReopen,
    BackupCreated,
    BackupFailed,
    Restore,
    DataWipe,
    PasswordChange,
    DeviceRegistered,
    DeviceRejected,
    SettingChanged
}
