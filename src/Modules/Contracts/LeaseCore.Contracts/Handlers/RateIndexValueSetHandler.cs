using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Contracts.Schedules;
using LeaseCore.Infrastructure.EventSourcing;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
using Marten;
using Microsoft.Extensions.Logging;
using Wolverine;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Handlers;

/// <summary>
/// SCH-6: a new index value from Reference (REF-4). Every open contract with an item at «index + margin» on that index
/// gets a system revision «Изменение ставки по индексу» effective from the value's date (not before its latest
/// revision), with the future schedule lines rebuilt at the new rate (<see cref="FloatingRate"/>). Billing follows the
/// revision like any other: charges from the date are replaced and payments re-allocated (PAY-6).
/// </summary>
[SystemHandler("An index is tenant-wide: every floating-rate contract follows it, whatever unit owns it.")]
[MartenStore(typeof(IContractsStore))]
public static class RateIndexValueSetHandler
{
    public static async Task<OutgoingMessages> Handle(
        RateIndexValueSet message, IDocumentSession session, IMessageBus bus, TimeProvider clock, ILogger<Contract> logger, CancellationToken ct)
    {
        var messages = new OutgoingMessages();
        var marker = $"[index.{message.IndexCode}]";
        var contracts = await session.Query<Contract>()
            .Where(c => c.Status != ContractStatus.Completed && c.Status != ContractStatus.Terminated && c.Status != ContractStatus.BoughtOut)
            .ToListAsync(ct);
        if (contracts.Count == 0)
        {
            return messages;
        }

        var revisions = (await session.LoadManyAsync<Revision>(ct, contracts.Select(c => RevisionTimeline.Latest(c.Revisions).Id))).ToDictionary(r => r.Id);
        var today = ContractEndpoints.Today(clock);
        var now = clock.GetUtcNow();
        foreach (var contract in contracts)
        {
            var latest = revisions[RevisionTimeline.Latest(contract.Revisions).Id];
            if (!latest.Snapshot.Items.Any(i => i.Rate.Expression?.Contains(marker, StringComparison.Ordinal) == true))
            {
                continue;
            }

            var effectiveFrom = new[] { message.Date, latest.EffectiveFrom, contract.SignedOn }.Max();
            var calendar = await WorkingCalendar.LoadAsync(bus, latest.Schedule.Lines.Min(l => l.PlannedDate), latest.Snapshot.Terms.TermMonths + 12, ct);
            RateChangeResult? change;
            try
            {
                change = FloatingRate.Apply(latest, message.IndexCode, message.Value, effectiveFrom, calendar);
            }
            catch (DomainException e)
            {
                // The schedule is over by that date: nothing is left to charge at a new rate.
                logger.LogInformation("Contract {ContractId} does not follow index {Index} from {Date}: {Reason}", contract.Id, message.IndexCode, effectiveFrom, e.Message);
                continue;
            }

            if (change is null)
            {
                continue;
            }

            // The stream's version is checked on commit: a contract changed meanwhile fails the message, which is retried.
            var stream = await session.Events.FetchForWriting<Contract>(contract.StreamKey, contract.Version, ct);
            var revisionId = await session.NextIdAsync(ContractsModule.RevisionIds, ct);
            stream.AppendMany(contract.ChangeRate(revisionId, today, effectiveFrom, change.Snapshot, change.Schedule, change.Basis, now));
            messages.Add(new RevisionSigned(contract.Id, revisionId));
            messages.Add(new ContractChanged(contract.Id));
        }

        return messages;
    }
}
