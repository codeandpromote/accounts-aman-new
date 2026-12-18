namespace Accounting.Core.Engine;

/// <summary>
/// Raised when a posting would break the books. The message is written for the
/// operator at the counter, not for a developer: it says what is wrong and what
/// to do about it, because the person who sees it has to fix the entry.
/// </summary>
public sealed class AccountingException : Exception
{
    public AccountingException(string message) : base(message) { }
    public AccountingException(string message, Exception inner) : base(message, inner) { }
}
