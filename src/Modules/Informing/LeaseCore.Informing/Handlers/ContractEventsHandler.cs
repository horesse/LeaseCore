using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Letters;
using LeaseCore.Parties.Contracts;

namespace LeaseCore.Informing.Handlers;

/// <summary>
/// The events of other modules letters are about, turned into an occurrence on Informing's own queue. Pure: an event
/// may have other handlers in this process (Billing opens the account on <see cref="RevisionSigned"/>), and Wolverine
/// runs them as one; the letters are written by <see cref="LetterOccurrenceHandler"/> in a transaction of their own.
/// </summary>
public static class ContractEventsHandler
{
    public static LetterOccurrence Handle(ContractConcluded message) =>
        new(InformingEvent.ContractConcluded, $"concluded:{message.ContractId}", message.ContractId, message.SignedOn, Empty());

    public static LetterOccurrence Handle(RevisionSigned message) =>
        new(InformingEvent.RevisionSigned, $"revision:{message.RevisionId}", message.ContractId, default,
            new Dictionary<string, string> { [OccurrenceData.RevisionId] = message.RevisionId.ToString(System.Globalization.CultureInfo.InvariantCulture) });

    public static LetterOccurrence Handle(ContractStatusChanged message) =>
        new(InformingEvent.ContractStatusChanged, $"status:{message.ContractId}:{message.Status}:{OccurrenceData.Date(message.On)}", message.ContractId, message.On,
            new Dictionary<string, string> { [OccurrenceData.On] = OccurrenceData.Date(message.On) });

    public static LetterOccurrence Handle(PaymentReceived message) =>
        new(InformingEvent.PaymentReceived, $"payment:{message.PaymentId}", message.ContractId, message.ValueDate,
            new Dictionary<string, string>
            {
                [OccurrenceData.On] = OccurrenceData.Date(message.ValueDate),
                [OccurrenceData.Amount] = OccurrenceData.Number(message.Amount),
                [OccurrenceData.Currency] = message.Currency,
            });

    public static LetterOccurrence Handle(AccountWentOverdue message) =>
        new(InformingEvent.AccountWentOverdue, $"overdue:{message.ContractId}:{OccurrenceData.Date(message.Since)}", message.ContractId, message.Since,
            new Dictionary<string, string> { [OccurrenceData.On] = OccurrenceData.Date(message.Since) });

    public static ClientEmailAppeared Handle(PartyEmailAdded message) => new(message.PartyId, message.At);

    private static Dictionary<string, string> Empty() => [];
}
