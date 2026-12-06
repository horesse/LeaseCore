using JasperFx.Events;
using JasperFx.Events.Projections;
using LeaseCore.Contracts.Assets;
using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Domain.Events;
using LeaseCore.Contracts.Payments;
using LeaseCore.Contracts.Printing;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Jobs;
using LeaseCore.Infrastructure.Locks;
using LeaseCore.Infrastructure.Messaging;
using LeaseCore.Infrastructure.Pdf;
using Marten;
using Marten.Events.Projections;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Weasel.Postgresql;
using Weasel.Postgresql.Tables;
using Wolverine;

namespace LeaseCore.Contracts;

/// <summary>
/// The event store of contracts, schema <c>contracts</c> (docs/marten.md): a stream per contract, its inline snapshot
/// <see cref="Contract"/>, and the revisions, draft versions and printed documents projected from it.
/// </summary>
public interface IContractsStore : IDocumentStore;

/// <summary>Договоры, редакции, версии черновиков, графики, печать (CTR-*, SCH-*, DOC-*).</summary>
public static class ContractsModule
{
    /// <summary>PostgreSQL schema owned by this module.</summary>
    public const string Schema = "contracts";

    internal const string ContractIds = "contract_ids";

    internal const string RevisionIds = "revision_ids";

    internal const string DraftIds = "draft_ids";

    internal const string DocumentIds = "printed_document_ids";

    /// <summary>CTR-2: the gapless counters of contract numbers, one row per counter key.</summary>
    internal const string NumberCounters = "contract_number_counters";

    public static IHostApplicationBuilder AddContractsModule(this IHostApplicationBuilder builder)
    {
        builder.AddEditLocks();
        builder.AddModuleEventStore<IContractsStore>(Schema, options =>
            {
                foreach (var sequence in new[] { ContractIds, RevisionIds, DraftIds, DocumentIds })
                {
                    options.AddIdSequence(sequence);
                }

                var counters = new Table(new PostgresqlObjectName(Schema, NumberCounters, SchemaUtils.IdentifierUsage.General));
                counters.AddColumn<string>("key").AsPrimaryKey();
                counters.AddColumn<long>("last_value").NotNull();
                options.Storage.ExtendedSchemaObjects.Add(counters);

                options.Events.AddEventTypes([
                    typeof(Concluded), typeof(RevisionRecorded), typeof(StatusMoved), typeof(ComplianceFollowed), typeof(DraftOpened), typeof(DraftSaved),
                    typeof(DraftRenumbered), typeof(DraftDiscarded), typeof(DocumentPrinted), typeof(PrintedDocumentsExpired), typeof(OwnerMoved),
                    typeof(AssetOperationRecorded)]);
                options.Projections.Snapshot<Contract>(SnapshotLifecycle.Inline);
                options.Projections.Snapshot<LeasedAsset>(SnapshotLifecycle.Inline);
                options.Projections.Add(new ContractPartsProjection(), ProjectionLifecycle.Inline);

                // CTR-1: one contract per application, also when two managers conclude it at the same moment.
                options.Schema.For<Contract>()
                    .UniqueIndex(c => c.Number)
                    .UniqueIndex(c => c.ApplicationId)
                    .Index(c => c.ClientId)
                    .Index(c => c.Status)
                    .GinIndexJsonData();
                options.Schema.For<Revision>().Index(r => r.ContractId);
                options.Schema.For<DraftVersion>().Index(v => v.DraftId);
                options.Schema.For<PrintedDocument>().Index(d => d.ContractId);
            })
            .FollowUnitMoves<IContractsStore, Contract>(c => c.StreamKey, (c, path) => new OwnerMoved(path, DateTimeOffset.UtcNow));
        builder.AddIntegrationTopic("contracts", partitions: 6, topic => topic
            .Event<ContractConcluded>(e => e.ContractId)
            .Event<ContractChanged>(e => e.ContractId)
            .Event<RevisionSigned>(e => e.ContractId)
            .Event<ContractStatusChanged>(e => e.ContractId));
        builder.Services.AddScoped<ContractConclusion>();
        builder.Services.AddScoped<ContractChanges>();
        builder.Services.AddScoped<ContractPrinting>();
        builder.AddPdfConverter();
        builder.Services.AddScoped<RevisionDrafting>();
        builder.Services.AddScoped<ContractPaymentResolver>();
        var retention = builder.Configuration.GetSection(PrintedDocumentRetentionOptions.Section);
        if (retention["Months"] is not null)
        {
            builder.Services.AddOptions<PrintedDocumentRetentionOptions>().Bind(retention)
                .Validate(o => o.Months is >= 1 and <= 1200 && (!o.Apply || !string.IsNullOrWhiteSpace(o.ApprovalReference)),
                    "Configure a valid retention period and reference the operator's approved schedule before applying it.")
                .ValidateOnStart();
            builder.AddRecurringJob<RunPrintedDocumentRetention>("contracts-print-retention", retention["Cron"] ?? "47 * * * *");
        }

        builder.Services.AddWolverineExtension<PrintedDocumentsQueue>();
        return builder;
    }
}

/// <summary>
/// The documents a contract's stream projects besides its snapshot, in the transaction of the event: a revision per
/// signed revision, a payload per draft version, a record per printed document.
/// </summary>
internal sealed partial class ContractPartsProjection : EventProjection
{
    public ContractPartsProjection()
    {
        IncludeType<RevisionRecorded>();
        IncludeType<DraftSaved>();
        IncludeType<DocumentPrinted>();
        IncludeType<PrintedDocumentsExpired>();
        RegisterPublishedType(typeof(Revision));
        RegisterPublishedType(typeof(DraftVersion));
        RegisterPublishedType(typeof(PrintedDocument));
    }

    public override ValueTask ApplyAsync(IDocumentOperations operations, IEvent e, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(e);
        long ContractId() => long.Parse(e.StreamKey!, System.Globalization.CultureInfo.InvariantCulture);
        switch (e.Data)
        {
            case RevisionRecorded revision:
                operations.Store(Revision.From(ContractId(), revision));
                break;
            case DraftSaved version:
                operations.Store(DraftVersion.From(ContractId(), version));
                break;
            case DocumentPrinted printed:
                operations.Store(PrintedDocument.From(ContractId(), printed));
                break;
            case PrintedDocumentsExpired expired:
                foreach (var id in expired.DocumentIds)
                {
                    operations.Delete<PrintedDocument>(id);
                }
                break;
        }

        return ValueTask.CompletedTask;
    }
}

internal sealed class PrintedDocumentsQueue : IWolverineExtension
{
    public void Configure(WolverineOptions options) =>
        options.PublishMessage<DeleteExpiredPrintedDocument>().ToLocalQueue("contracts-expired-print-files");
}
