using LeaseCore.Billing.Domain;
using LeaseCore.Contracts.Contracts;

namespace LeaseCore.Billing.Ledger;

/// <summary>A scheduled charge as the revision plan sees it.</summary>
public sealed record PlannedCharge(ChargeKind Kind, int Number, DateOnly Due, decimal Amount, decimal? Principal, decimal? Income, decimal? Vat);

/// <summary>PAY-6: the stored charges a revision annuls and the ones it adds.</summary>
public sealed record RevisionChargePlan(IReadOnlyList<long> Annul, IReadOnlyList<PlannedCharge> Add);

/// <summary>A live stored charge: its id, kind and due date.</summary>
public sealed record StoredCharge(long Id, ChargeKind Kind, DateOnly Due);

/// <summary>
/// PAY-6 as a pure function: a revision owns the schedule from its effective date (SCH-4), so the scheduled charges due
/// on or after that date are annulled and the lines of the revision's schedule from that date become the new charges.
/// What fell due before stays as it was: the revision inherits those lines. Penalties are the ledger's to replay, the
/// commission was charged once at signing; neither is touched here.
/// </summary>
public static class RevisionCharges
{
    public static RevisionChargePlan Plan(IReadOnlyList<StoredCharge> live, IReadOnlyList<ScheduleLine> schedule, DateOnly effectiveFrom)
    {
        ArgumentNullException.ThrowIfNull(live);
        ArgumentNullException.ThrowIfNull(schedule);
        var annul = live
            .Where(c => c.Kind is ChargeKind.Advance or ChargeKind.Lease or ChargeKind.Buyout && c.Due >= effectiveFrom)
            .Select(c => c.Id)
            .ToList();
        var add = schedule
            .Where(l => l.Total > 0 && l.Date >= effectiveFrom)
            .Select(l => new PlannedCharge(Kind(l.Kind), l.Number, l.Date, l.Total, l.Principal, l.Income, l.Vat))
            .ToList();
        return new RevisionChargePlan(annul, add);
    }

    /// <summary>PAY-1: the charge kind of a schedule line.</summary>
    public static ChargeKind Kind(ScheduleLineKind kind) => kind switch
    {
        ScheduleLineKind.Advance => ChargeKind.Advance,
        ScheduleLineKind.Buyout => ChargeKind.Buyout,
        _ => ChargeKind.Lease,
    };
}
