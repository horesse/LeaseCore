namespace LeaseCore.Informing.Contracts;

/// <summary>What a letter to the client is about. The catalog of events is fixed in code (Informing's <c>EventCatalog</c>).</summary>
public enum InformingEvent
{
    /// <summary>CTR-1: a contract was concluded.</summary>
    ContractConcluded = 1,

    /// <summary>CTR-3: a supplementary agreement (a later revision) was signed.</summary>
    RevisionSigned,

    /// <summary>CTR-7: the contract became active, completed, bought out or terminated.</summary>
    ContractStatusChanged,

    /// <summary>PAY-2: a payment arrived on the contract.</summary>
    PaymentReceived,

    /// <summary>PAY-5: the contract went overdue.</summary>
    AccountWentOverdue,

    /// <summary>A charge of the payment schedule falls due: a dated event, letters go before or after it.</summary>
    PaymentDue,

    /// <summary>The last charge of the schedule falls due: the contract ends; a dated event.</summary>
    ContractEnds,
}

/// <summary>
/// Informing's own command on its local queue (not an integration event): something happened to a contract that letters
/// may be about. <paramref name="Key"/> names the occurrence (a payment, a revision), so a repeated event writes the
/// same letters once.
/// </summary>
/// <param name="Data">What the event says beyond the contract, as invariant strings (<c>paymentId</c>, <c>amount</c>, <c>on</c>…).</param>
public sealed record LetterOccurrence(InformingEvent Event, string Key, long ContractId, DateOnly EventDate, IReadOnlyDictionary<string, string> Data);

/// <summary>Informing's own command on its local queue: send the letters that are due now (an urgent one was just queued).</summary>
public sealed record SendDueLetters;

/// <summary>Informing's own command on its local queue: the client got an e-mail, so letters that waited for one may go.</summary>
public sealed record ClientEmailAppeared(long ClientId, DateTimeOffset At);
