using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Locks;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Origination.Checking;
using LeaseCore.Origination.Credit;
using LeaseCore.Origination.Contracts;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Domain.Events;
using LeaseCore.Origination.Files;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wolverine;

namespace LeaseCore.Origination;

/// <summary>
/// The event store of applications, schema <c>origination</c> (docs/marten.md): a stream per application, its inline
/// snapshot <see cref="Application"/> for the register and the card.
/// </summary>
public interface IOriginationStore : IDocumentStore;

/// <summary>Заявления (APP-*), файлы заявлений (CMN-2).</summary>
public static class OriginationModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "origination";

    /// <summary>Origination's durable local queue: the commands other modules send it (<see cref="CloseApplication"/>) and its own after-commit work.</summary>
    public const string Queue = "origination";

    /// <summary>Application ids. Numbers have a sequence of their own: gaps are fine for applications (unlike contracts, CTR-2).</summary>
    internal const string IdSequence = "application_ids";

    internal const string NumberSequence = "application_numbers";

    internal const string FileIdSequence = "application_file_ids";
    internal const string CreditRouteIds = "credit_route_ids";

    public static IHostApplicationBuilder AddOriginationModule(this IHostApplicationBuilder builder)
    {
        builder.AddEditLocks();
        builder.AddModuleEventStore<IOriginationStore>(Schema, options =>
            {
                options.AddIdSequence(IdSequence);
                options.AddIdSequence(NumberSequence);
                options.AddIdSequence(FileIdSequence);
                options.AddIdSequence(CreditRouteIds);
                options.Events.AddEventTypes([
                    typeof(Opened), typeof(DocumentSaved), typeof(FileAttached), typeof(FilesRemoved), typeof(SentToReview), typeof(Approved),
                    typeof(Rejected), typeof(Withdrawn), typeof(Expired), typeof(Contracted), typeof(ContractBatchRegistered), typeof(OwnerMoved),
                    typeof(CreditAssessed), typeof(CreditVotingOpened), typeof(CreditVoteCast), typeof(CreditResolved)]);
                options.Projections.Snapshot<Application>(JasperFx.Events.Projections.SnapshotLifecycle.Inline);
                options.Schema.For<Application>()
                    .UniqueIndex(a => a.Number)
                    .Index(a => a.Status)
                    .Index(a => a.ClientId)
                    .Index(a => a.UpdatedAt)
                    .GinIndexJsonData();
                options.Schema.For<CreditRoute>().UniqueIndex(r => r.ProductId, r => r.Currency, r => r.EffectiveFrom);
            })
            .FollowUnitMoves<IOriginationStore, Application>(a => a.StreamKey, (a, path) => new OwnerMoved(path, DateTimeOffset.UtcNow));
        builder.AddIntegrationTopic("origination", partitions: 3, topic => topic
            .Event<ApplicationStarted>(e => e.ApplicationId)
            .Event<ApplicationDraftSaved>(e => e.ApplicationId)
            .Event<ApplicationSubmitted>(e => e.ApplicationId)
            .Event<ApplicationApproved>(e => e.ApplicationId)
            .Event<ApplicationRejected>(e => e.ApplicationId)
            .Event<ApplicationWithdrawn>(e => e.ApplicationId)
            .Event<ApplicationExpired>(e => e.ApplicationId));
        builder.AddFileStorage();
        builder.Services.AddScoped<ApplicationReview>();
        builder.Services.AddWolverineExtension<OriginationQueue>();
        return builder;
    }
}

/// <summary>
/// Commands to Origination stay in process on a durable local queue (PostgreSQL inbox): a command has one receiver and
/// is not an integration event, and local routing by convention is off (docs/kafka.md).
/// </summary>
internal sealed class OriginationQueue : IWolverineExtension
{
    public void Configure(WolverineOptions options)
    {
        options.PublishMessage<CloseApplication>().ToLocalQueue(OriginationModule.Queue);
        options.PublishMessage<DeleteStoredFiles>().ToLocalQueue(OriginationModule.Queue);
    }
}
