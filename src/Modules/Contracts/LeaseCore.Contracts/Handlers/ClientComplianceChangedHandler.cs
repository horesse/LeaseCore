using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Persistence;
using LeaseCore.Parties.Contracts;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace LeaseCore.Contracts.Handlers;

/// <summary>
/// CTR-7, PER-6: a contract keeps the client's compliance status as a field of its own. It follows the client's
/// decisions from the outbox; the lifecycle of the contract does not change with it.
/// </summary>
[SystemHandler("An outbox event has no caller: every contract of the client follows its status, whatever unit owns it.")]
public static class ClientComplianceChangedHandler
{
    /// <returns>SRC-1: a <see cref="ContractChanged"/> per changed contract, sent through the outbox with the change.</returns>
    public static async Task<OutgoingMessages> Handle(ClientComplianceChanged message, ContractsDbContext db, CancellationToken ct)
    {
        var contracts = await db.Contracts.IgnoreQueryFilters().Where(c => c.ClientId == message.PartyId).ToListAsync(ct);
        var changed = contracts.Where(c => c.FollowCompliance(message.Status, message.DecidedAt)).ToList();
        if (changed.Count > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        var messages = new OutgoingMessages();
        messages.AddRange(changed.Select(c => new ContractChanged(c.Id)));
        return messages;
    }
}
