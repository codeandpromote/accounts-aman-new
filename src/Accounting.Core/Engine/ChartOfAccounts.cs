using Accounting.Core.Domain;

namespace Accounting.Core.Engine;

/// <summary>
/// The ledger heads every new company starts with. Section 14 lists them; they are
/// created as system accounts so an operator cannot delete the ones the engine
/// depends on, while still being free to add their own heads.
/// </summary>
public static class ChartOfAccounts
{
    public const string CashInHand = "Cash in Hand";
    public const string SalesAccount = "Sales";
    public const string PurchaseAccount = "Purchase";
    public const string DiscountAllowed = "Discount Allowed";
    public const string DiscountReceived = "Discount Received";
    public const string GeneralExpenses = "General Expenses";
    public const string OtherIncome = "Other Income";
    public const string OpeningBalanceEquity = "Capital / Opening Balances";

    public static IReadOnlyList<Ledger> CreateDefaults(string companyId, decimal openingCash = 0m)
    {
        return new List<Ledger>
        {
            New(companyId, CashInHand, LedgerGroup.Cash, openingCash, system: true),
            New(companyId, SalesAccount, LedgerGroup.Sales, system: true),
            New(companyId, PurchaseAccount, LedgerGroup.Purchase, system: true),
            New(companyId, DiscountAllowed, LedgerGroup.DiscountAllowed, system: true),
            New(companyId, DiscountReceived, LedgerGroup.DiscountReceived, system: true),
            New(companyId, GeneralExpenses, LedgerGroup.GeneralExpenses, system: false),
            New(companyId, OtherIncome, LedgerGroup.OtherIncome, system: false),
            New(companyId, OpeningBalanceEquity, LedgerGroup.Capital, system: true)
        };
    }

    private static Ledger New(string companyId, string name, LedgerGroup group,
                              decimal opening = 0m, bool system = false) => new()
    {
        CompanyId = companyId,
        Name = name,
        Group = group,
        OpeningBalance = opening,
        IsSystem = system
    };

    /// <summary>Voucher number prefixes, matching the familiar Tally abbreviations.</summary>
    public static string PrefixFor(VoucherType type) => type switch
    {
        VoucherType.Sales => "SAL",
        VoucherType.Purchase => "PUR",
        VoucherType.Receipt => "RCP",
        VoucherType.Payment => "PMT",
        VoucherType.Contra => "CNT",
        VoucherType.Journal => "JRN",
        _ => "VCH"
    };

    /// <summary>
    /// The sub-ledger group a party needs in a given company. A party that both buys
    /// and sells gets one account on each side, so a receivable is never quietly
    /// netted against a payable (section 8).
    /// </summary>
    public static LedgerGroup GroupFor(PartyClassification classification, BillKind side) =>
        side == BillKind.Receivable ? LedgerGroup.SundryDebtors : LedgerGroup.SundryCreditors;

    public static string DisplayName(LedgerGroup group) => group switch
    {
        LedgerGroup.Cash => "Cash",
        LedgerGroup.Bank => "Bank Accounts",
        LedgerGroup.SundryDebtors => "Sundry Debtors",
        LedgerGroup.SundryCreditors => "Sundry Creditors",
        LedgerGroup.Sales => "Sales Accounts",
        LedgerGroup.Purchase => "Purchase Accounts",
        LedgerGroup.DiscountAllowed => "Discount Allowed",
        LedgerGroup.DiscountReceived => "Discount Received",
        LedgerGroup.GeneralExpenses => "Indirect Expenses",
        LedgerGroup.OtherIncome => "Indirect Income",
        LedgerGroup.Capital => "Capital Account",
        LedgerGroup.FixedAssets => "Fixed Assets",
        LedgerGroup.Loans => "Loans & Liabilities",
        _ => group.ToString()
    };
}
