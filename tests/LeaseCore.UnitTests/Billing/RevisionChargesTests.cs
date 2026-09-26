using CsCheck;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Ledger;
using LeaseCore.Contracts.Contracts;

namespace LeaseCore.UnitTests.Billing;

/// <summary>
/// PAY-6: a later revision replaces the scheduled charges from its effective date, and the ledger replayed on the new
/// charges keeps everything before that date: that is why only the allocations from the date are reversed.
/// </summary>
public sealed class RevisionChargesTests
{
    private static readonly DateOnly Epoch = new(2026, 1, 1);

    [Fact]
    public void Charges_due_from_the_effective_date_are_annulled_and_the_new_lines_from_it_added()
    {
        var effectiveFrom = Epoch.AddDays(20);
        var live = new List<StoredCharge>
        {
            new(1, ChargeKind.Advance, Epoch),
            new(2, ChargeKind.Commission, Epoch),
            new(3, ChargeKind.Lease, Epoch.AddDays(15)),
            new(4, ChargeKind.Lease, effectiveFrom),
            new(5, ChargeKind.Lease, Epoch.AddDays(45)),
            new(6, ChargeKind.Buyout, Epoch.AddDays(45)),
        };
        var schedule = new List<ScheduleLine>
        {
            Line(0, ScheduleLineKind.Advance, Epoch, 1_000m),
            Line(1, ScheduleLineKind.Lease, Epoch.AddDays(15), 300m),
            Line(2, ScheduleLineKind.Lease, Epoch.AddDays(25), 250m),
            Line(3, ScheduleLineKind.Lease, Epoch.AddDays(55), 250m),
            Line(4, ScheduleLineKind.Buyout, Epoch.AddDays(55), 0m),
        };

        var plan = RevisionCharges.Plan(live, schedule, effectiveFrom);

        Assert.Equal([4, 5, 6], plan.Annul);
        Assert.Equal([(2, Epoch.AddDays(25), 250m), (3, Epoch.AddDays(55), 250m)], plan.Add.Select(c => (c.Number, c.Due, c.Amount)));
    }

    [Fact]
    public void Replacing_the_charges_from_a_date_leaves_the_ledger_before_that_date_as_it_was()
    {
        var charges =
            from list in Gen.Select(Gen.OneOfConst(ChargeKind.Advance, ChargeKind.Lease, ChargeKind.Commission), Gen.Int[0, 300], Gen.Long[1, 500_000]).List[0, 20]
            select list.Select((c, i) => new LedgerCharge(i + 1, c.Item1, i, Epoch.AddDays(c.Item2), c.Item3 / 100m)).ToList();
        var payments =
            from list in Gen.Select(Gen.Int[0, 320], Gen.Long[1, 800_000]).List[0, 10]
            select list.Select((p, i) => new LedgerPayment(100 + i, Epoch.AddDays(p.Item1), p.Item2 / 100m, p.Item2 / 100m)).ToList();

        Gen.Select(charges, charges, payments, Gen.Int[0, 300], Gen.Int[0, 100]).Sample((before, after, paid, from, rate) =>
        {
            var effectiveFrom = Epoch.AddDays(from);
            var terms = new LedgerTerms(rate / 100m, AllocationStrategy.PenaltiesOverdueCurrent);
            var through = Epoch.AddDays(330);

            // The revision: what fell due before the date stays, the rest comes from another schedule (new ids).
            var kept = before.Where(c => c.Due < effectiveFrom).ToList();
            var replaced = kept.Concat(after.Where(c => c.Due >= effectiveFrom).Select(c => c with { Id = 1_000 + c.Id })).ToList();

            var old = AllocationEngine.Run(terms, before, paid, through);
            var @new = AllocationEngine.Run(terms, replaced, paid, through);

            Assert.Equal(old.Penalties.Where(p => p.Day < effectiveFrom), @new.Penalties.Where(p => p.Day < effectiveFrom));
            Assert.Equal(old.Allocations.Where(a => a.Date < effectiveFrom), @new.Allocations.Where(a => a.Date < effectiveFrom));
        });
    }

    private static ScheduleLine Line(int number, ScheduleLineKind kind, DateOnly date, decimal total) =>
        new(number, kind, date, date, total, 0m, 0m, total, 0m);
}
