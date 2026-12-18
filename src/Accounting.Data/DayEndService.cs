using System.Text.Json;
using Accounting.Core.Abstractions;
using Accounting.Core.Domain;
using Accounting.Core.Engine;
using Accounting.Core.Services;

namespace Accounting.Data;

/// <summary>
/// Day-end closing (section 5.2). Writes a dated folder holding the database
/// snapshot, the day's reports and a metadata file.
///
/// What closing a day does NOT do, deliberately: it does not post anything, and
/// it does not freeze the ledger. The next day's opening balance is derived from
/// the postings up to that date, exactly as the cash book derives it, so closing
/// a day cannot duplicate a transaction and reopening one cannot lose it. The
/// closing record is an archive and an audit marker, not a source of figures.
/// </summary>
public sealed class DayEndService
{
    private readonly IAccountingStore _store;
    private readonly ReportingService _reporting;
    private readonly BackupService _backups;
    private readonly PendriveLayout _layout;

    public DayEndService(IAccountingStore store, ReportingService reporting,
                         BackupService backups, PendriveLayout layout)
    {
        _store = store;
        _reporting = reporting;
        _backups = backups;
        _layout = layout;
    }

    public delegate void ReportWriter(string folder, string companyId, DateOnly date);

    /// <summary>
    /// Closes a day. The report writer is supplied by the Reports layer so this
    /// class stays free of any dependency on Excel or PDF generation.
    /// </summary>
    public DayEndResult CloseDay(DateOnly date, string userName, ReportWriter? writeReports = null)
    {
        var existing = _store.GetDayClosings(date, date);
        if (existing.Any(c => !c.Reopened))
            throw new InvalidOperationException(
                $"{date:dd-MM-yyyy} has already been closed. Reopen it first if it needs correcting.");

        var folder = _layout.DayFolder(date);
        Directory.CreateDirectory(folder);

        var closings = new List<DayClosing>();
        decimal groupCash = 0m, groupBank = 0m, groupReceipts = 0m;
        decimal groupPayments = 0m, groupSales = 0m, groupOutstanding = 0m, groupDiscount = 0m;

        foreach (var company in _store.GetCompanies())
        {
            var cashBook = _reporting.GetCashBook(company.Id, date, date);
            var bankBook = _reporting.GetBankBook(company.Id, date, date);
            var summary = _reporting.GetCompanySummary(date, date)
                .First(s => s.CompanyId == company.Id);
            var debtors = _reporting.GetOutstandingSummary(company.Id, BillKind.Receivable, date);

            var closing = new DayClosing
            {
                Date = date,
                CompanyId = company.Id,
                ClosedBy = userName,
                ClosingCash = cashBook.Closing,
                ClosingBank = bankBook.Closing,
                DayReceipts = cashBook.TotalReceipts + bankBook.TotalReceipts,
                DayPayments = cashBook.TotalPayments + bankBook.TotalPayments,
                DaySales = summary.Sales,
                PartyOutstanding = Money.Round(debtors.Sum(d => d.Closing)),
                DiscountAllowed = summary.DiscountAllowed,
                FolderPath = folder
            };

            _store.SaveDayClosing(closing, userName);
            closings.Add(closing);

            groupCash += closing.ClosingCash;
            groupBank += closing.ClosingBank;
            groupReceipts += closing.DayReceipts;
            groupPayments += closing.DayPayments;
            groupSales += closing.DaySales;
            groupOutstanding += closing.PartyOutstanding;
            groupDiscount += closing.DiscountAllowed;

            var companyFolder = Path.Combine(folder, Sanitise(company.Name));
            Directory.CreateDirectory(companyFolder);
            writeReports?.Invoke(companyFolder, company.Id, date);
        }

        // The snapshot is a real SQLite backup, not a file copy, so it is a
        // consistent database even if an entry was being saved at that moment.
        var snapshot = Path.Combine(folder, "Database_Snapshot.db");
        _backups.Create(BackupKind.RestorePoint, $"Day-end snapshot for {date:yyyy-MM-dd}", userName);
        try
        {
            var latest = _backups.List(BackupKind.RestorePoint)
                .OrderByDescending(b => b.CreatedLocal).FirstOrDefault();
            if (latest is not null) File.Copy(latest.FullPath, snapshot, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The closing itself has been recorded; the snapshot copy is reported
            // as missing rather than failing the whole close.
        }

        // The trial balance is written into every day-end folder. If the books
        // ever stop balancing, the archive shows which day it started.
        var trialBalances = _store.GetCompanies().ToDictionary(
            c => c.Name,
            c =>
            {
                var tb = _reporting.GetTrialBalance(c.Id, date);
                return new { tb.TotalDebit, tb.TotalCredit, tb.IsBalanced, tb.Difference };
            });

        var metadata = new
        {
            Date = date.ToString("yyyy-MM-dd"),
            ClosedUtc = DateTime.UtcNow,
            ClosedBy = userName,
            Group = new
            {
                ClosingCash = groupCash,
                ClosingBank = groupBank,
                TotalLiquidity = groupCash + groupBank,
                Receipts = groupReceipts,
                Payments = groupPayments,
                Sales = groupSales,
                PartyOutstanding = groupOutstanding,
                DiscountAllowed = groupDiscount
            },
            Companies = closings.Select(c => new
            {
                c.CompanyId,
                CompanyName = _store.GetCompany(c.CompanyId!)?.Name,
                c.ClosingCash,
                c.ClosingBank,
                c.DayReceipts,
                c.DayPayments,
                c.DaySales,
                c.PartyOutstanding,
                c.DiscountAllowed
            }),
            TrialBalances = trialBalances,
            SnapshotPresent = File.Exists(snapshot)
        };

        File.WriteAllText(
            Path.Combine(folder, "Closing_Metadata.json"),
            JsonSerializer.Serialize(metadata, new JsonSerializerOptions { WriteIndented = true }));

        return new DayEndResult(date, folder, closings,
            groupCash, groupBank, File.Exists(snapshot));
    }

    /// <summary>
    /// Reopens a closed day so an authorised correction can be made (section 5.2).
    /// The original closing record is kept and marked reopened, with a reason, so
    /// the archive still shows what the day looked like when it was first closed.
    /// </summary>
    public void ReopenDay(DateOnly date, string userName, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ArgumentException("A reason is required to reopen a closed day.", nameof(reason));

        var closings = _store.GetDayClosings(date, date);
        if (closings.Count == 0)
            throw new InvalidOperationException($"{date:dd-MM-yyyy} has not been closed.");

        foreach (var closing in closings)
        {
            closing.Reopened = true;
            closing.ReopenReason = reason;
            _store.SaveDayClosing(closing, userName);
        }
    }

    public bool IsClosed(DateOnly date) =>
        _store.GetDayClosings(date, date).Any(c => !c.Reopened);

    /// <summary>
    /// The opening balance for a day, derived from the ledger rather than read from
    /// a closing record. This is what makes "next day's opening equals previous
    /// day's closing" true by construction instead of by bookkeeping discipline.
    /// </summary>
    public decimal GetOpeningCash(string companyId, DateOnly date) =>
        _reporting.GetCashBook(companyId, date, date).Opening;

    private static string Sanitise(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return cleaned.Length == 0 ? "Company" : cleaned;
    }
}

public sealed record DayEndResult(
    DateOnly Date,
    string FolderPath,
    IReadOnlyList<DayClosing> Closings,
    decimal GroupClosingCash,
    decimal GroupClosingBank,
    bool SnapshotWritten);
