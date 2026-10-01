using System.Globalization;
using LeaseCore.Billing.Contracts;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Informing.Contracts;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Handlers;
using LeaseCore.Informing.Letters;
using LeaseCore.Informing.Persistence;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace LeaseCore.Informing.Planning;

/// <summary>
/// The dated events: a charge of the schedule falls due, the contract ends. Every run looks at the charges whose letters
/// fall on today (<see cref="SendCalendar.SendDate"/>) and queues those not queued yet. Idempotent: a letter is unique per
/// subscription, charge and repeat, so a missed or repeated run changes nothing. A letter whose day passed while the job
/// was down still goes within <see cref="GraceDays"/>; a subscription never writes about days before it was created.
/// </summary>
[SystemHandler("Dated letters are planned on a schedule, with no caller, for every contract.")]
public sealed class LetterPlanner(IServiceScopeFactory scopes, TimeProvider clock, ILogger<LetterPlanner> logger)
{
    /// <summary>How late a dated letter may still go when the job missed its day.</summary>
    public const int GraceDays = 3;

    /// <summary>A dated letter in the urgent mode goes when the working day starts, not at midnight.</summary>
    public static readonly TimeOnly DayStart = new(9, 0);

    private static readonly InformingEvent[] Dated = [.. EventCatalog.Events.Where(e => e.Timing == EventTiming.Dated).Select(e => e.Event)];

    /// <summary>Queues the dated letters due today; returns how many.</summary>
    public async Task<int> PlanAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InformingDbContext>();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        var subscriptions = await db.Subscriptions.AsNoTracking().Where(s => s.Enabled && Dated.Contains(s.Event)).ToListAsync(ct);
        if (subscriptions.Count == 0)
        {
            return 0;
        }

        var settings = await LetterReader.SettingsAsync(db, clock, ct);
        var zone = SendCalendar.Zone(settings.TimeZone);
        var now = clock.GetUtcNow();
        var today = LetterReader.Today(now, zone);

        // A send date moves back off days off by a few days at most; look a little further ahead for it.
        var from = subscriptions.Min(s => today.AddDays(-s.OffsetDays - Span(s) - GraceDays));
        var to = subscriptions.Max(s => today.AddDays(-s.OffsetDays + 14));
        var isWorking = await LetterReader.CalendarAsync(bus, from.AddDays(-31), to.AddDays(31), ct);
        var charges = (await bus.InvokeAsync<ScheduledCharges>(new GetScheduledCharges(from, to), ct)).Charges;
        if (charges.Count == 0)
        {
            return 0;
        }

        var candidates = new List<(Subscription Subscription, ScheduledCharge Charge, int Repeat)>();
        foreach (var subscription in subscriptions)
        {
            var created = LetterReader.Today(subscription.CreatedAt, zone);
            foreach (var charge in charges.Where(c => subscription.Event != InformingEvent.ContractEnds || c.IsLast))
            {
                for (var repeat = 0; repeat <= (subscription.RepeatEveryDays is null ? 0 : subscription.RepeatTimes ?? 0); repeat++)
                {
                    var day = SendCalendar.SendDate(charge.Due, subscription.OffsetDays, repeat, subscription.RepeatEveryDays, subscription.WorkingDaysOnly, isWorking);
                    if (day <= today && day >= today.AddDays(-GraceDays) && day >= created)
                    {
                        candidates.Add((subscription, charge, repeat));
                    }
                }
            }
        }

        if (candidates.Count == 0)
        {
            return 0;
        }

        var keys = candidates.Select(c => Key(c.Subscription.Event, c.Charge.ChargeId)).Distinct().ToList();
        var subscriptionIds = candidates.Select(c => c.Subscription.Id).Distinct().ToList();
        var letters = await db.Letters.IgnoreQueryFilters().AsNoTracking()
            .Where(l => subscriptionIds.Contains(l.SubscriptionId) && keys.Contains(l.OccurrenceKey))
            .Select(l => new { l.SubscriptionId, l.OccurrenceKey, l.Repeat, l.Status })
            .ToListAsync(ct);
        var written = letters.ToDictionary(l => (l.SubscriptionId, l.OccurrenceKey, l.Repeat), l => l.Status);
        var contractIds = candidates.Select(c => c.Charge.ContractId).Distinct().ToList();
        var contracts = (await bus.InvokeAsync<InformingContracts>(new GetInformingContracts(contractIds), ct)).Contracts.ToDictionary(c => c.Id);

        var queued = 0;
        foreach (var (subscription, charge, repeat) in candidates)
        {
            var key = Key(subscription.Event, charge.ChargeId);
            if (written.ContainsKey((subscription.Id, key, repeat))
                || !contracts.TryGetValue(charge.ContractId, out var contract)
                || !subscription.CoversProduct(contract.ProductId))
            {
                continue;
            }

            // A repeat goes only after the letter before it went: a reminder that was skipped (paid) is not repeated.
            if (repeat > 0 && written.GetValueOrDefault((subscription.Id, key, repeat - 1)) != LetterStatus.Sent)
            {
                continue;
            }

            var notBefore = subscription.Mode == DeliveryMode.Urgent ? Max(now, At(today, DayStart, zone)) : now;
            var sendAt = await LetterReader.SendAtAsync(bus, settings, subscription.Mode, notBefore, ct);
            var data = new Dictionary<string, string> { [OccurrenceData.ChargeId] = charge.ChargeId.ToString(CultureInfo.InvariantCulture) };
            db.Letters.Add(Letter.Queue(subscription, key, repeat, LetterOccurrenceHandler.Of(contract), charge.Due, data, sendAt, zone, now));
            written[(subscription.Id, key, repeat)] = LetterStatus.Queued;
            queued++;
        }

        if (queued > 0)
        {
            await db.SaveChangesAsync(ct);
            InformingLog.Planned(logger, queued, today);
        }

        return queued;
    }

    public static string Key(InformingEvent @event, long chargeId) =>
        @event == InformingEvent.ContractEnds ? $"end:{chargeId}" : $"charge:{chargeId}";

    private static int Span(Subscription subscription) => (subscription.RepeatEveryDays ?? 0) * (subscription.RepeatTimes ?? 0);

    private static DateTimeOffset At(DateOnly day, TimeOnly time, TimeZoneInfo zone)
    {
        var local = day.ToDateTime(time, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}
