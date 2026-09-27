using LeaseCore.Contracts.Contracts;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Origination.Handlers;

/// <summary>
/// APP-5: an application becomes «договор заключён» when Contracts concludes a contract from it. The event comes from
/// the outbox after the contract is saved, so the application follows the contract, never the other way round.
/// </summary>
[SystemHandler("An outbox event has no caller: the application is found by id whatever unit owns it.")]
public static class ContractConcludedHandler
{
    public static async Task Handle(ContractConcluded message, OriginationDbContext db, ILogger<Application> logger, CancellationToken ct)
    {
        var application = await db.Applications.IgnoreQueryFilters().SingleOrDefaultAsync(a => a.Id == message.ApplicationId, ct);
        if (application is null || application.Status == ApplicationStatus.Contracted)
        {
            return;
        }

        if (application.Status != ApplicationStatus.Approved)
        {
            // Contracts concludes only from an approved application; a status changed in between is left for a person to see.
            logger.LogWarning(
                "Contract {Number} was concluded from application {ApplicationId} in status {Status}", message.Number, application.Id, application.Status);
            return;
        }

        application.MarkContracted(new Actor(message.By, message.ByName), $"Договор {message.Number}", message.ConcludedAt);
        await db.SaveChangesAsync(ct);
        OriginationLog.StatusChanged(logger, application.Number, application.Id, nameof(ApplicationStatus.Approved), application.Status.ToString());
    }
}
