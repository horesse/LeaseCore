using LeaseCore.Contracts.Contracts;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Origination.Contracts;
using LeaseCore.Origination.Domain;
using LeaseCore.SharedKernel.Scoping;
using Marten;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Marten;

namespace LeaseCore.Origination.Handlers;

/// <summary>
/// What other modules make of an application: Contracts concludes a contract from it (APP-5), the deal closes it when
/// it gives up (DEAL-2, DEAL-3). The message comes after the sender's commit, so the application follows the decision,
/// never the other way round; a step the application has already left behind is a no-op, so a late or repeated message
/// does no harm.
/// </summary>
[SystemHandler("A message from another module has no caller: the application is found by id whatever unit owns it.")]
[MartenStore(typeof(IOriginationStore))]
public static class ApplicationClosingHandler
{
    public static async Task Handle(ContractConcluded message, IDocumentSession session, ILogger<Application> logger, CancellationToken ct)
    {
        if (message.IsAdditionalContract)
        {
            return;
        }

        var stream = await session.Events.FetchForWriting<Application>(ModuleEventStore.StreamKey(message.ApplicationId), ct);
        if (stream.Aggregate is not { } application || application.Status == ApplicationStatus.Contracted)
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

        var actor = new Actor(message.By, message.ByName);
        var change = message.Batch is { Count: > 1 } batch
            ? (object)new Domain.Events.ContractBatchRegistered(batch, actor, message.ConcludedAt)
            : application.MarkContracted(message.ContractId, message.Number, actor, message.ConcludedAt);
        stream.AppendOne(change);
        OriginationLog.StatusChanged(logger, application.Number, application.Id, nameof(ApplicationStatus.Approved), nameof(ApplicationStatus.Contracted));
    }

    public static async Task<OutgoingMessages> Handle(
        CloseApplication command, IDocumentSession session, TimeProvider clock, ILogger<Application> logger, CancellationToken ct)
    {
        var stream = await session.Events.FetchForWriting<Application>(ModuleEventStore.StreamKey(command.ApplicationId), ct);
        if (stream.Aggregate is not { } application || (ApplicationState)application.Status != command.ExpectedStatus)
        {
            // The application moved on after the deal decided: a person acted in time.
            return [];
        }

        var now = clock.GetUtcNow();
        var (change, message) = command.Closure switch
        {
            ApplicationClosure.Reject => application.Reject(Actor.System, command.Reason, now, automatic: true) is var rejected
                ? ((object)rejected, (object)new ApplicationRejected(application.Id, application.Number, rejected.Reason, true, null, Actor.System.Name, now))
                : default,
            ApplicationClosure.Abandon => application.Withdraw(Actor.System, command.Reason, now, automatic: true) is var withdrawn
                ? (withdrawn, new ApplicationWithdrawn(application.Id, application.Number, withdrawn.Reason, true, null, Actor.System.Name, now))
                : default,
            ApplicationClosure.Expire => application.Expire(command.Reason, now) is var expired
                ? (expired, new ApplicationExpired(application.Id, application.Number, expired.Reason, now))
                : default,
            _ => throw new ArgumentOutOfRangeException(nameof(command), command.Closure, "Unknown closure."),
        };

        stream.AppendOne(change);
        var next = application.After(change);
        OriginationLog.StatusChanged(logger, application.Number, application.Id, application.Status.ToString(), next.Status.ToString());
        return [message];
    }
}
