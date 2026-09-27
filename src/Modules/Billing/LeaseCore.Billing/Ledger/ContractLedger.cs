using System.Globalization;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Persistence;
using LeaseCore.Reference.Contracts;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Scoping;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wolverine;

namespace LeaseCore.Billing.Ledger;

/// <summary>
/// PAY-3–5, PAY-7: keeps the stored ledger of an account equal to <see cref="AllocationEngine"/>'s replay. It replays
/// the account through a date, finds the first date where the stored penalties or allocations differ from the replay,
/// reverses the stored allocations from that date on (new rows, never deletes), annuls the penalties the replay no
/// longer yields and appends what it yields instead. Usually the difference starts today: a new payment is
/// allocated and nothing is reversed. A payment dated in the past, or a reversed one, moves everything after it.
/// </summary>
[SystemHandler("The ledger replays an account the caller has already reached, or every account for the penalty job: all its payments count.")]
public sealed class ContractLedger(IMessageBus bus, ILogger<ContractLedger> logger)
{
    /// <summary>
    /// Replays the account through <paramref name="through"/> and stores the difference. Call it inside a transaction:
    /// the account is locked until it ends. Returns <c>true</c> when the summary the registers show changed. PAY-6: when
    /// stored rows had to be undone (or <paramref name="reason"/> is a revision), a <see cref="LedgerReplay"/> records it.
    /// </summary>
    public async Task<bool> ReconcileAsync(BillingDbContext db, Account account, DateOnly through, DateTimeOffset now, ReplayReason reason, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(reason);
        await db.LockAccountAsync(account.Id, ct);
        var (overdueBefore, advanceBefore) = (account.Overdue, account.Advance);
        var counts = (Reversed: 0, AmountReversed: 0m, Made: 0, AmountMade: 0m, PenaltiesAnnulled: 0, PenaltiesAccrued: 0);

        var payments = await db.Payments.IgnoreQueryFilters().Where(p => p.AccountId == account.Id).OrderBy(p => p.Id).ToListAsync(ct);
        foreach (var payment in payments.Where(p => !p.IsReversed && p.ContractAmount is null))
        {
            await TryConvertAsync(account, payment, ct);
        }

        var charges = await db.Charges.Where(c => c.AccountId == account.Id).ToListAsync(ct);
        var allocations = await db.Allocations.Where(a => a.AccountId == account.Id).OrderBy(a => a.Id).ToListAsync(ct);
        // PAY-10: a refund takes its part of the payment out of the ledger.
        var live = payments.Where(p => !p.IsReversed && p.NetContractAmount > 0).ToList();

        var result = AllocationEngine.Run(
            new LedgerTerms(account.PenaltyRatePerDay, account.Strategy),
            charges.Where(c => c.Kind != ChargeKind.Penalty && c.CancelledAt is null)
                .Select(c => new LedgerCharge(c.Id, c.Kind, c.Number, c.DueDate, c.Amount))
                .ToList(),
            live.Select(p => new LedgerPayment(p.Id, p.ValueDate, p.NetContractAmount!.Value, NetAmount(p), p.TargetChargeId)).ToList(),
            through);

        var chargeById = charges.ToDictionary(c => c.Id);
        var livePenalties = charges.Where(c => c.Kind == ChargeKind.Penalty && c.CancelledAt is null).OrderBy(c => c.DueDate).ToList();
        var reversedIds = allocations.Where(a => a.Reverses is not null).Select(a => a.Reverses!.Value).ToHashSet();
        var active = allocations
            .Where(a => a.Reverses is null && !reversedIds.Contains(a.Id))
            .OrderBy(a => (a.Date, a.PaymentId, Key(chargeById[a.ChargeId])))
            .ToList();
        var replayed = result.Allocations.OrderBy(a => (a.Date, a.PaymentId, a.Charge)).ToList();

        var from = FirstDifference(livePenalties, result.Penalties, active, replayed, chargeById);
        if (from is { } date)
        {
            var reversing = active.Where(a => a.Date >= date).ToList();
            var penaltyIds = Rewrite(db, date, livePenalties, result, active, now);
            counts.Reversed = reversing.Count;
            counts.AmountReversed = reversing.Sum(a => a.Amount);
            counts.PenaltiesAnnulled = livePenalties.Count(p => p.CancelledAt is not null);
            await db.SaveChangesAsync(ct);

            // Added after the annulled ones are saved: one live penalty per day is a unique index.
            foreach (var penalty in result.Penalties.Where(p => p.Day >= date && !penaltyIds.ContainsKey(p.Day)))
            {
                var charge = Charge.Penalty(account.Id, penalty.Day, penalty.Base, account.PenaltyRatePerDay, penalty.Amount, now);
                db.Charges.Add(charge);
                penaltyIds[penalty.Day] = charge;
                counts.PenaltiesAccrued++;
            }

            await db.SaveChangesAsync(ct);

            var paymentsById = live.ToDictionary(p => p.Id);
            foreach (var allocation in result.Allocations.Where(a => a.Date >= date))
            {
                var payment = paymentsById[allocation.PaymentId];
                var chargeId = allocation.Charge.PenaltyDay is { } day ? penaltyIds[day].Id : allocation.Charge.Id;
                db.Allocations.Add(Allocation.Create(
                    account.Id, payment.Id, chargeId, allocation.Date, allocation.Amount, allocation.PaymentAmount, payment.Currency, payment.Rate!.Value,
                    allocation.FromAdvance, now));
                counts.Made++;
                counts.AmountMade += allocation.Amount;
            }

            logger.LogInformation("Ledger of {Contract} replayed from {From} through {Through}", account.ContractNumber, date, through);
        }

        // What the payments register and the contracts register show.
        var (outstanding, leftOpen) = OutstandingAfter(charges, result);
        foreach (var payment in live)
        {
            payment.Allocate(result.Allocations.Where(a => a.PaymentId == payment.Id).Sum(a => a.Amount), !leftOpen.Contains(payment.Id));
        }

        // PAY-8: overdue are scheduled charges; unpaid penalties are debt, not overdue.
        var liveCharges = charges.Where(c => c.Kind != ChargeKind.Penalty && c.CancelledAt is null)
            .Select(c => (Key: ChargeKey.Stored(c.Id), c.DueDate, c.Amount))
            .ToList();
        var overdue = liveCharges.Where(c => c.DueDate < through && outstanding.GetValueOrDefault(c.Key, c.Amount) > 0).ToList();
        var advance = live.Where(p => p.ValueDate <= through).Sum(p => p.NetContractAmount!.Value) - result.Allocations.Sum(a => a.Amount);
        var summaryChanged = account.Summarize(
            through,
            overdue.Sum(c => outstanding.GetValueOrDefault(c.Key, c.Amount)),
            overdue.Count > 0 ? overdue.Min(c => c.DueDate) : null,
            advance);

        var undone = counts.Reversed > 0 || counts.PenaltiesAnnulled > 0;
        if (undone || reason.Cause == ReplayCause.Revision)
        {
            db.Replays.Add(LedgerReplay.Record(
                account.Id,
                reason,
                Min(from, reason.From) ?? through,
                through,
                new ReplayCounts(
                    counts.Reversed, counts.AmountReversed, counts.Made, counts.AmountMade, counts.PenaltiesAnnulled, counts.PenaltiesAccrued, overdueBefore,
                    account.Overdue, advanceBefore, account.Advance),
                now));
        }

        await db.SaveChangesAsync(ct);
        return summaryChanged;
    }

    /// <summary>PAY-3: converts a bound payment at the NBRB rates of its date; without a rate it waits for the next replay.</summary>
    public async Task<bool> TryConvertAsync(Account account, Payment payment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(payment);
        try
        {
            var paymentRate = await bus.InvokeAsync<ExchangeRateDto>(new GetExchangeRate(payment.Currency, payment.ValueDate), ct);
            var contractRate = await bus.InvokeAsync<ExchangeRateDto>(new GetExchangeRate(account.Currency, payment.ValueDate), ct);
            var rateDate = new[] { paymentRate.RateDate, contractRate.RateDate }.Min();
            payment.Convert(rateDate, paymentRate.PerUnit, contractRate.PerUnit, account.ExchangeRateMarkupPercent);
            return true;
        }
        catch (NotFoundException e)
        {
            logger.LogWarning("Payment {Payment} waits for a rate: {Reason}", payment.Id, e.Message);
            return false;
        }
    }

    /// <summary>The first date where the stored ledger and the replay part ways; <c>null</c> when they agree.</summary>
    private static DateOnly? FirstDifference(
        List<Charge> penalties, IReadOnlyList<PenaltyAccrual> accrued, List<Allocation> active, List<LedgerAllocation> replayed,
        Dictionary<long, Charge> charges)
    {
        DateOnly? from = null;
        for (var i = 0; i < Math.Max(penalties.Count, accrued.Count); i++)
        {
            var stored = i < penalties.Count ? penalties[i] : null;
            var computed = i < accrued.Count ? accrued[i] : null;
            if (stored is not null && computed is not null && stored.DueDate == computed.Day && stored.Amount == computed.Amount)
            {
                continue;
            }

            from = Min(stored?.DueDate, computed?.Day);
            break;
        }

        for (var i = 0; i < Math.Max(active.Count, replayed.Count); i++)
        {
            var stored = i < active.Count ? active[i] : null;
            var computed = i < replayed.Count ? replayed[i] : null;
            if (stored is not null && computed is not null && Same(stored, computed, charges))
            {
                continue;
            }

            from = Min(from, Min(stored?.Date, computed?.Date));
            break;
        }

        return from;
    }

    /// <summary>A stored charge as the replay names it. Within a day a payment goes to a charge once, so date, payment and key order both sides alike.</summary>
    private static ChargeKey Key(Charge charge) => charge.Kind == ChargeKind.Penalty ? ChargeKey.Penalty(charge.DueDate) : ChargeKey.Stored(charge.Id);

    private static bool Same(Allocation stored, LedgerAllocation computed, Dictionary<long, Charge> charges) =>
        stored.Date == computed.Date
            && stored.PaymentId == computed.PaymentId
            && Key(charges[stored.ChargeId]) == computed.Charge
            && stored.Amount == computed.Amount
            && stored.PaymentAmount == computed.PaymentAmount
            && stored.FromAdvance == computed.FromAdvance;

    /// <summary>
    /// Reverses the stored allocations dated <paramref name="from"/> or later and annuls the penalties from that date the
    /// replay does not yield with the same amount; returns the penalties that stay, by day.
    /// </summary>
    private static Dictionary<DateOnly, Charge> Rewrite(
        BillingDbContext db, DateOnly from, List<Charge> livePenalties, LedgerResult result, List<Allocation> active, DateTimeOffset now)
    {
        var reason = string.Create(CultureInfo.InvariantCulture, $"Переразнесение с {from:dd.MM.yyyy}");
        foreach (var allocation in active.Where(a => a.Date >= from))
        {
            db.Allocations.Add(allocation.Reverse(reason, now));
        }

        var kept = livePenalties.ToDictionary(c => c.DueDate);
        var accrued = result.Penalties.Where(p => p.Day >= from).ToDictionary(p => p.Day);
        foreach (var stored in livePenalties.Where(c => c.DueDate >= from))
        {
            if (accrued.TryGetValue(stored.DueDate, out var same) && same.Amount == stored.Amount)
            {
                continue;
            }

            stored.Cancel(now);
            kept.Remove(stored.DueDate);
        }

        return kept;
    }

    /// <summary>What is left to pay on each charge after the replay.</summary>
    /// <summary>
    /// What is left of each charge after the replay, and the payments that left a charge they touched open (a partial
    /// payment stays partial after a later payment closes the charge). The engine emits allocations in date order.
    /// </summary>
    private static (Dictionary<ChargeKey, decimal> Outstanding, HashSet<long> LeftOpen) OutstandingAfter(List<Charge> charges, LedgerResult result)
    {
        var outstanding = charges.Where(c => c.Kind != ChargeKind.Penalty && c.CancelledAt is null).ToDictionary(c => ChargeKey.Stored(c.Id), c => c.Amount);
        foreach (var penalty in result.Penalties)
        {
            outstanding[ChargeKey.Penalty(penalty.Day)] = penalty.Amount;
        }

        var left = new Dictionary<(long Payment, ChargeKey Charge), decimal>();
        foreach (var allocation in result.Allocations)
        {
            outstanding[allocation.Charge] -= allocation.Amount;
            left[(allocation.PaymentId, allocation.Charge)] = outstanding[allocation.Charge];
        }

        return (outstanding, left.Where(l => l.Value > 0).Select(l => l.Key.Payment).ToHashSet());
    }

    /// <summary>The payment in its own currency less the refunded share.</summary>
    private static decimal NetAmount(Payment p) =>
        p.Refunded == 0 ? p.Amount : p.Amount - Math.Round(p.Amount * p.Refunded / p.ContractAmount!.Value, 2, MidpointRounding.AwayFromZero);

    private static DateOnly? Min(DateOnly? a, DateOnly? b) => a is null ? b : b is null ? a : a < b ? a : b;
}
