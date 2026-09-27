using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Contracts.Persistence;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Contracts.Schedules;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace LeaseCore.Contracts.Handlers;

/// <summary>
/// SCH-6: a new index value from Reference (REF-4). Every open contract with an item at «index + margin» on that index
/// gets a system revision «Изменение ставки по индексу» effective from the value's date (not before its latest
/// revision), with the future schedule lines rebuilt at the new rate (<see cref="FloatingRate"/>). Billing follows the
/// revision like any other: charges from the date are replaced and payments re-allocated (PAY-6).
/// </summary>
[SystemHandler("An index is tenant-wide: every floating-rate contract follows it, whatever unit owns it.")]
public static class RateIndexValueSetHandler
{
    public static async Task<OutgoingMessages> Handle(
        RateIndexValueSet message, ContractsDbContext db, IMessageBus bus, TimeProvider clock, ILogger<RateIndexValueSet> logger, CancellationToken ct)
    {
        var messages = new OutgoingMessages();
        var marker = $"[index.{message.IndexCode}]";
        var contracts = await db.Contracts.IgnoreQueryFilters()
            .Where(c => c.Status != ContractStatus.Completed && c.Status != ContractStatus.Terminated && c.Status != ContractStatus.BoughtOut)
            .ToListAsync(ct);
        if (contracts.Count == 0)
        {
            return messages;
        }

        var ids = contracts.Select(c => c.Id).ToList();
        var revisions = (await db.Revisions.IgnoreQueryFilters().AsNoTracking().Where(r => ids.Contains(r.ContractId)).ToListAsync(ct))
            .ToLookup(r => r.ContractId);
        var today = ContractEndpoints.Today(clock);
        var now = clock.GetUtcNow();
        foreach (var contract in contracts)
        {
            var own = revisions[contract.Id].ToList();
            var latest = RevisionTimeline.Latest(own);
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

            var number = own.Max(r => r.Number) + 1;
            var draft = await db.RevisionDrafts.IgnoreQueryFilters().SingleOrDefaultAsync(d => d.ContractId == contract.Id && d.Status == DraftStatus.Open, ct);
            draft?.Renumber(number + 1);
            var revision = Revision.RateChange(contract.Id, number, today, effectiveFrom, change.Snapshot, change.Schedule, change.Basis, now);
            db.Revisions.Add(revision);
            await db.SaveChangesAsync(ct);
            contract.Follow(revision, new Actor(null, "Система"), now, today);
            await db.SaveChangesAsync(ct);
            messages.Add(new RevisionSigned(contract.Id, revision.Id));
            messages.Add(new ContractChanged(contract.Id));
        }

        return messages;
    }
}
