using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Domain.Events;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Infrastructure.Files;
using LeaseCore.SharedKernel.Scoping;
using Marten;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Wolverine;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Printing;

public sealed class PrintedDocumentRetentionOptions
{
    public const string Section = "Privacy:PrintedDocumentRetention";

    public int Months { get; set; }

    public bool Apply { get; set; }

    public string? ApprovalReference { get; set; }
}

public sealed record RunPrintedDocumentRetention;

public sealed record DeleteExpiredPrintedDocument(string StorageKey);

[SystemHandler("The retention schedule covers printed working copies across all units.")]
[MartenStore(typeof(IContractsStore))]
public static partial class PrintedDocumentRetentionHandler
{
    private const int PageSize = 100;

    public static async Task<OutgoingMessages> Handle(
        RunPrintedDocumentRetention _, IDocumentSession session, TimeProvider clock,
        IOptions<PrintedDocumentRetentionOptions> settings, ILogger<IContractsStore> logger, CancellationToken ct)
    {
        var options = settings.Value;
        var cutoff = clock.GetLocalNow().AddMonths(-options.Months);
        var day = DateOnly.FromDateTime(cutoff.DateTime);
        var messages = new OutgoingMessages();
        var count = 0;
        long after = 0;
        while (count < PageSize)
        {
            var page = await session.Query<PrintedDocument>()
                .Where(d => d.Id > after && d.PrintedAt < cutoff).OrderBy(d => d.Id).Take(PageSize).ToListAsync(ct);
            if (page.Count == 0)
            {
                break;
            }

            var keys = page.Select(d => ModuleEventStore.StreamKey(d.ContractId)).Distinct().ToList();
            var contracts = (await session.LoadManyAsync<Contract>(ct, keys)).ToDictionary(c => c.Id);
            foreach (var group in page.GroupBy(d => d.ContractId))
            {
                if (!contracts.TryGetValue(group.Key, out var contract) || contract.ClosedOn is not { } closed || closed >= day)
                {
                    continue;
                }

                var ids = group.Select(d => d.Id).ToArray();
                count += ids.Length;
                if (options.Apply)
                {
                    // A concurrent status change invalidates this write. A subsequent run will see the new state.
                    var stream = await session.Events.FetchForWriting<Contract>(contract.StreamKey, ct);
                    if (stream.Aggregate?.ClosedOn is { } currentClosed && currentClosed < day)
                    {
                        stream.AppendOne(new PrintedDocumentsExpired(ids));
                        foreach (var document in group)
                        {
                            messages.Add(new DeleteExpiredPrintedDocument(document.StorageKey));
                        }
                    }
                }
            }

            // Commit one page with writes per tick. The next tick resumes at the oldest remaining copies.
            if (options.Apply && count > 0)
            {
                break;
            }

            after = page[^1].Id;
        }

        RetentionBatch(logger, count, options.Apply);
        return messages;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Printed document retention: {Count} records (apply: {Apply})")]
    private static partial void RetentionBatch(ILogger logger, int count, bool apply);
}

public static class DeleteExpiredPrintedDocumentHandler
{
    public static Task Handle(DeleteExpiredPrintedDocument deletion, IFileStorage storage, CancellationToken ct) =>
        storage.DeleteAsync(deletion.StorageKey, ct);
}
