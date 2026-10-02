using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Parties.Contracts;
using LeaseCore.SharedKernel.Scoping;
using Marten;
using Wolverine;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Handlers;

/// <summary>
/// CTR-7, PER-6: a contract keeps the client's compliance status as a field of its own. It follows the client's
/// decisions from the outbox; the lifecycle of the contract does not change with it.
/// </summary>
[SystemHandler("An outbox event has no caller: every contract of the client follows its status, whatever unit owns it.")]
[MartenStore(typeof(IContractsStore))]
public static class ClientComplianceChangedHandler
{
    /// <returns>SRC-1: a <see cref="ContractChanged"/> per changed contract, sent through the outbox with the change.</returns>
    public static async Task<OutgoingMessages> Handle(ClientComplianceChanged message, IDocumentSession session, CancellationToken ct)
    {
        var keys = await session.Query<Contract>().Where(c => c.ClientId == message.PartyId).Select(c => c.StreamKey).ToListAsync(ct);
        var messages = new OutgoingMessages();
        foreach (var key in keys)
        {
            var stream = await session.Events.FetchForWriting<Contract>(key, ct);
            if (stream.Aggregate?.FollowCompliance(message.Status, message.DecidedAt) is { } followed)
            {
                stream.AppendOne(followed);
                messages.Add(new ContractChanged(stream.Aggregate.Id));
            }
        }

        return messages;
    }
}
