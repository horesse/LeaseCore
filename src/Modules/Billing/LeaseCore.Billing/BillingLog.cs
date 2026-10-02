using Microsoft.Extensions.Logging;

namespace LeaseCore.Billing;

/// <summary>Business events of the module: one line per fact, ids, numbers and amounts only (payer details and typed reasons stay in the database).</summary>
internal static partial class BillingLog
{
    [LoggerMessage(EventId = 5001, Level = LogLevel.Information, Message = "Statement {File} imported: {Received} payments received, {Duplicates} already known, {Matched} matched, {Unmatched} left unidentified")]
    public static partial void StatementImported(ILogger logger, string file, int received, int duplicates, int matched, int unmatched);

    [LoggerMessage(EventId = 5002, Level = LogLevel.Information, Message = "Payment {PaymentId} of {Amount} {Currency} on {ValueDate} entered, contract {Contract}")]
    public static partial void Entered(ILogger logger, long paymentId, decimal amount, string currency, DateOnly valueDate, string contract);

    [LoggerMessage(EventId = 5003, Level = LogLevel.Information, Message = "Payment {PaymentId} assigned to contract {Contract}")]
    public static partial void Assigned(ILogger logger, long paymentId, string contract);

    [LoggerMessage(EventId = 5004, Level = LogLevel.Information, Message = "Payment {PaymentId} reversed")]
    public static partial void Reversed(ILogger logger, long paymentId);

    [LoggerMessage(EventId = 5005, Level = LogLevel.Information, Message = "Payment {PaymentId} split between contracts {Contracts}")]
    public static partial void Split(ILogger logger, long paymentId, string contracts);

    [LoggerMessage(EventId = 5006, Level = LogLevel.Information, Message = "Refund of {Amount} {Currency} on contract {Contract}")]
    public static partial void Refunded(ILogger logger, decimal amount, string currency, string contract);

    [LoggerMessage(EventId = 5007, Level = LogLevel.Information, Message = "Payment {PaymentId} in {Currency} left unidentified: contract {Contract} accepts its own currency only")]
    public static partial void ForeignCurrencyNotAccepted(ILogger logger, long paymentId, string currency, string contract);

    [LoggerMessage(EventId = 5008, Level = LogLevel.Information, Message = "Ledger job through {Today}: {Count} accounts queued")]
    public static partial void LedgerJobStarted(ILogger logger, DateOnly today, int count);
}
