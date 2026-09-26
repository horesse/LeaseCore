using LeaseCore.Contracts.Persistence;
using LeaseCore.Parties.Contracts;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Contracts.Handlers;

/// <summary>
/// CTR-7, PER-6: a contract keeps the client's compliance status as a field of its own. It follows the client's
/// decisions from the outbox; the lifecycle of the contract does not change with it.
/// </summary>
[SystemHandler("An outbox event has no caller: every contract of the client follows its status, whatever unit owns it.")]
public static class ClientComplianceChangedHandler
{
    public static async Task Handle(ClientComplianceChanged message, ContractsDbContext db, CancellationToken ct)
    {
        var contracts = await db.Contracts.IgnoreQueryFilters().Where(c => c.ClientId == message.PartyId).ToListAsync(ct);
        if (contracts.Count(c => c.FollowCompliance(message.Status, message.DecidedAt)) > 0)
        {
            await db.SaveChangesAsync(ct);
        }
    }
}
