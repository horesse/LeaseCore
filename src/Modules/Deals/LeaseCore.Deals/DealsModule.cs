using LeaseCore.Deals.Contracts;
using LeaseCore.Deals.Domain;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Messaging;
using Marten;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Wolverine;

namespace LeaseCore.Deals;

/// <summary>The store of deals, schema <c>deals</c> (docs/marten.md): the <see cref="Deal"/> sagas as documents.</summary>
public interface IDealsStore : IDocumentStore;

/// <summary>Сделки: путь от заявления до первого платежа, сроки, напоминания, автоотказ (DEAL-*).</summary>
public static class DealsModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "deals";

    /// <summary>The durable local queue of the deal's messages (<see cref="IDealMessage"/>), one at a time.</summary>
    public const string Queue = "deals";

    public static IHostApplicationBuilder AddDealsModule(this IHostApplicationBuilder builder)
    {
        builder.Services.AddOptions<DealsOptions>().BindConfiguration(DealsOptions.Section);
        builder.AddModuleEventStore<IDealsStore>(Schema, options =>
            {
                options.Schema.For<Deal>()
                    .Identity(d => d.Id)
                    .Index(d => d.Stage)
                    .Index(d => d.ContractId)
                    .Index(d => d.ClientId)
                    .Index(d => d.StageSince)
                    .GinIndexJsonData();
            })
            .FollowUnitMoves<IDealsStore, Deal>((deal, path) =>
            {
                deal.OwnerUnitPath = path;
                deal.Audience = DocumentVisibility.Keys(path, deal.PartnerId is { } partner ? [partner] : []);
            });
        builder.AddIntegrationTopic("deals", partitions: 3, topic => topic
            .Event<DealWon>(e => e.DealId)
            .Event<DealLost>(e => e.DealId));
        builder.Services.AddWolverineExtension<DealsQueue>();
        return builder;
    }
}

/// <summary>
/// The deal's messages stay in process on a durable local queue (PostgreSQL inbox), one at a time: the saga of one deal
/// is never written by two messages at once, and a scheduled deadline survives a restart.
/// </summary>
internal sealed class DealsQueue : IWolverineExtension
{
    public void Configure(WolverineOptions options)
    {
        options.Publish(rule => rule.MessagesImplementing<IDealMessage>().ToLocalQueue(DealsModule.Queue));
        options.LocalQueue(DealsModule.Queue).UseDurableInbox().Sequential();
    }
}
