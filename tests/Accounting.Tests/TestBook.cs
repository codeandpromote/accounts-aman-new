using Accounting.Core.Abstractions;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Core.Services;
using Accounting.Data;
using Xunit;

namespace Accounting.Tests;

/// <summary>
/// A real encrypted database in a temporary folder, with helpers for building a
/// chart of accounts quickly.
///
/// Deliberately not a mock. These tests exercise the SQLite store, the SQLCipher
/// key handling and the transaction boundaries, because those are exactly where
/// an accounting bug would hide.
/// </summary>
public sealed class TestBook : IDisposable
{
    private readonly string _folder;

    public TestBook()
    {
        _folder = Path.Combine(Path.GetTempPath(), "acct_tests_" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(_folder);

        // A fixed key: these are throwaway databases, and a known key keeps the
        // tests reproducible.
        Store = new SqliteAccountingStore(
            Path.Combine(_folder, "test.db"),
            "00112233445566778899AABBCCDDEEFF00112233445566778899AABBCCDDEEFF");
        Store.Open();

        Engine = new AccountingEngine(Store);
        Reporting = new ReportingService(Store, Engine);
    }

    public SqliteAccountingStore Store { get; }
    public AccountingEngine Engine { get; }
    public ReportingService Reporting { get; }

    public sealed record PartyRef(string PartyId, string LedgerId);

    // --- masters ---
    private int _companySequence;

    /// <summary>
    /// Company codes must be unique (ix_company_code). An earlier version
    /// truncated the name, so "Company A" and "Company B" both became "COMPAN"
    /// and the second insert was rejected - the index doing exactly its job.
    /// The sequence number guarantees uniqueness however the test names them.
    /// </summary>
    public string AddCompany(string name, decimal openingCash = 0m, decimal openingBank = 0m)
    {
        var stem = new string(name.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        var company = new Company
        {
            Name = name,
            Code = stem[..Math.Min(5, stem.Length)] + (++_companySequence),
            FinancialYearStart = new DateOnly(2026, 4, 1),
            FinancialYearEnd = new DateOnly(2027, 3, 31)
        };
        Store.SaveCompany(company, "tester");

        foreach (var ledger in ChartOfAccounts.CreateDefaults(company.Id, openingCash))
            Store.SaveLedger(ledger, "tester");

        AddLedger(company.Id, "Bank Account", LedgerGroup.Bank, openingBank);
        return company.Id;
    }

    public string AddLedger(string companyId, string name, LedgerGroup group, decimal opening = 0m)
    {
        var ledger = new Ledger
        {
            CompanyId = companyId,
            Name = name,
            Group = group,
            OpeningBalance = opening
        };
        Store.SaveLedger(ledger, "tester");
        return ledger.Id;
    }

    public string AddParty(string name)
    {
        var party = new Party { Name = name };
        Store.SaveParty(party, Array.Empty<PartyCompanyLink>(), "tester");
        return party.Id;
    }

    public PartyRef LinkParty(string partyId, string companyId, LedgerGroup group,
                              decimal opening = 0m)
    {
        var party = Store.GetParty(partyId)!;
        var suffix = group == LedgerGroup.SundryCreditors ? " (Payable)" : "";

        var ledger = new Ledger
        {
            CompanyId = companyId,
            Name = party.Name + suffix,
            Group = group,
            OpeningBalance = opening,
            PartyId = partyId
        };
        Store.SaveLedger(ledger, "tester");

        var link = new PartyCompanyLink
        {
            PartyId = partyId,
            CompanyId = companyId,
            LedgerId = ledger.Id,
            OpeningBalance = opening
        };
        Store.SaveParty(party, new[] { link }, "tester");

        return new PartyRef(partyId, ledger.Id);
    }

    public PartyRef AddDebtor(string companyId, string name, decimal opening = 0m) =>
        LinkParty(AddParty(name), companyId, LedgerGroup.SundryDebtors, opening);

    public PartyRef AddCreditor(string companyId, string name, decimal opening = 0m) =>
        LinkParty(AddParty(name), companyId, LedgerGroup.SundryCreditors, opening);

    /// <summary>The first ledger of a group, which in these tests is the only one.</summary>
    public string Ledger(string companyId, LedgerGroup group) =>
        Store.GetLedgers(companyId).First(l => l.Group == group && l.PartyId is null).Id;

    // --- posting ---
    public PostedVoucher Post(Func<AccountingEngine, PostedVoucher> build)
    {
        var posted = build(Engine);
        Store.SaveVoucher(posted, "tester");
        return posted;
    }

    // --- assertions ---
    public decimal Balance(string companyId, LedgerGroup group) =>
        Store.GetGroupBalance(companyId, group);

    public decimal PartyBalance(PartyRef party) => Store.GetLedgerBalance(party.LedgerId);

    public BillStatus StatusOf(string companyId, PartyRef party, string billId) =>
        Engine.GetPartyBills(companyId, party.PartyId, BillKind.Receivable,
                             new DateOnly(2026, 12, 31), onlyPending: false)
              .First(b => b.Bill.Id == billId).Status;

    /// <summary>
    /// The books must balance. Checked at the end of the settlement scenarios,
    /// because a posting rule that is subtly wrong usually shows up here first.
    /// </summary>
    public void AssertTrialBalances(string companyId)
    {
        var trial = Reporting.GetTrialBalance(companyId, new DateOnly(2027, 3, 31));
        Assert.True(trial.IsBalanced,
            $"Trial balance is out by {Money.Format(trial.Difference)}: " +
            $"debit {Money.Format(trial.TotalDebit)}, credit {Money.Format(trial.TotalCredit)}");
    }

    public void Dispose()
    {
        Store.Dispose();
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A locked file on a build agent is not worth failing a test run over.
        }
    }
}

/// <summary>
/// Keeps the suites from running concurrently. Each test owns its own database
/// file, but SQLitePCLRaw's provider initialisation is process-wide.
/// </summary>
[CollectionDefinition("Sequential", DisableParallelization = true)]
public sealed class SequentialCollection { }
