using Microsoft.Data.Sqlite;

namespace Accounting.Data;

/// <summary>
/// Turns database constraint violations into something an accounts operator can
/// act on.
///
/// Without this the unique indexes - which are a deliberate safety feature -
/// surface as "SQLite Error 19: 'UNIQUE constraint failed: company.code'".
/// That tells the operator nothing about what to do, and it is exactly the kind
/// of message section 29 means by "provide clear success and error messages".
/// </summary>
public static class FriendlyErrors
{
    /// <summary>SQLite's constraint-violation result code.</summary>
    private const int Constraint = 19;

    /// <summary>
    /// A plain-English message for the operator, or the original message when
    /// the error is not one we recognise.
    /// </summary>
    public static string Describe(SqliteException exception)
    {
        if (exception.SqliteErrorCode != Constraint) return exception.Message;

        var detail = exception.Message;

        if (Mentions(detail, "company.code"))
            return "A company with that short code already exists. " +
                   "Every company needs its own code, so choose a different one.";

        if (Mentions(detail, "party.name"))
            return "A party with that name already exists. Party names are shared across " +
                   "the whole group, so check whether this party has already been created " +
                   "for another company before adding it again.";

        if (Mentions(detail, "ledger.company_id") || Mentions(detail, "ledger.name"))
            return "This company already has a ledger with that name. Choose a different name.";

        if (Mentions(detail, "voucher.voucher_no") || Mentions(detail, "voucher.company_id"))
            return "A voucher with this number already exists for this company and voucher " +
                   "type. Change the voucher number and save again.";

        if (Mentions(detail, "app_user.user_name"))
            return "That user name is already in use.";

        if (Mentions(detail, "day_closing.date"))
            return "This day has already been closed. Reopen it first if it needs correcting.";

        if (Mentions(detail, "party_company_link"))
            return "This party is already linked to that company.";

        if (detail.Contains("FOREIGN KEY", StringComparison.OrdinalIgnoreCase))
            return "That record is still being used by other entries, so it cannot be " +
                   "changed or removed. Cancel the entries that use it first.";

        if (detail.Contains("NOT NULL", StringComparison.OrdinalIgnoreCase))
            return "A required field was left blank. Fill in every field marked on the form.";

        return "The record could not be saved because it would duplicate an existing one.";
    }

    /// <summary>
    /// Describes any exception a save can raise, so a screen has one call to make.
    /// </summary>
    public static string Describe(Exception exception) => exception switch
    {
        SqliteException sqlite => Describe(sqlite),
        UnauthorizedAccessException => "The pendrive is write-protected, or Windows refused " +
                                       "access to it. Check the drive and try again.",
        IOException io => "The pendrive could not be written to: " + io.Message,
        _ => exception.Message
    };

    /// <summary>True when the message names this table and column.</summary>
    private static bool Mentions(string message, string columnPath) =>
        message.Contains(columnPath, StringComparison.OrdinalIgnoreCase);
}
