using CsCheck;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Contracts.Schedules;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Contracts;

/// <summary>SCH-7: an individual schedule keeps SCH-3 whatever the manager types, and refuses a total that does not add up.</summary>
public sealed class IndividualScheduleTests
{
    private static readonly DateOnly Epoch = new(2025, 1, 1);

    private static readonly Gen<CalculateSchedule> Request =
        from type in Gen.OneOfConst(ScheduleType.Annuity, ScheduleType.Differentiated)
        from start in Gen.Int[0, 3_650]
        from months in Gen.Int[2, 60]
        from day in Gen.Int[1, 31]
        from advance in Gen.Int[0, 5_000]
        from buyout in Gen.Int[0, 1_000]
        from cents in Gen.Long[100_000, 2_000_000_000]
        from rate in Gen.Int[0, 4_000]
        select new CalculateSchedule("EUR", type, Epoch.AddDays(start), months, day, advance / 100m, buyout / 100m, 20m, null, [new ScheduleItem(cents / 100m, rate / 100m)]);

    /// <summary>A schedule, an effective date inside it, and the editable payments' reimbursement moved around in cents, the sum kept.</summary>
    private static readonly Gen<(PaymentSchedule Schedule, DateOnly From, IReadOnlyList<ManualPrincipal> Manual)> Case =
        from request in Request
        let schedule = ScheduleCalculator.Calculate(request, WorkingCalendar.Weekends)
        from offset in Gen.Int[0, (request.TermMonths - 1) * 30]
        let effectiveFrom = request.StartDate.AddDays(offset)
        let editable = IndividualSchedule.Editable(schedule, effectiveFrom)
        where editable.Count > 0
        from moves in Gen.Select(Gen.Int[0, editable.Count - 1], Gen.Int[0, editable.Count - 1], Gen.Double[0, 1]).List[0, 10]
        select (schedule, effectiveFrom, Shuffle(editable, moves));

    private static IReadOnlyList<ManualPrincipal> Shuffle(IReadOnlyList<ScheduleLine> editable, List<(int From, int To, double Share)> moves)
    {
        var amounts = editable.Select(l => l.Principal).ToArray();
        foreach (var (from, to, share) in moves)
        {
            var moved = Math.Round(amounts[from] * (decimal)share, 2, MidpointRounding.ToZero);
            amounts[from] -= moved;
            amounts[to] += moved;
        }

        return editable.Select((l, i) => new ManualPrincipal(l.Number, amounts[i])).ToList();
    }

    [Fact]
    public void Any_redistribution_with_the_same_total_keeps_the_past_the_buyout_and_SCH_3()
    {
        Case.Sample(c =>
        {
            var result = IndividualSchedule.Apply(c.Schedule, c.From, c.Manual, 20m);
            var editable = IndividualSchedule.Editable(result, c.From);
            var kept = c.Schedule.Lines.Except(IndividualSchedule.Editable(c.Schedule, c.From)).ToList();
            var lastLease = result.Lines.Where(l => l.Kind == ScheduleLineKind.Lease).MaxBy(l => l.Number)!;

            return result.Totals.Principal == c.Schedule.Financed
                   && kept.All(result.Lines.Contains)
                   && editable.Select(l => (l.Number, l.Principal)).SequenceEqual(c.Manual.Select(m => (m.Number, m.Principal)))
                   && editable.All(l => l.Balance >= 0 && l.Income >= 0 && l.Total == l.Principal + l.Income + l.Vat)
                   && lastLease.Balance == c.Schedule.Buyout;
        });
    }

    [Fact]
    public void Same_amounts_as_calculated_change_nothing_in_the_principal_and_little_in_the_income()
    {
        Case.Sample(c =>
        {
            var same = IndividualSchedule.Editable(c.Schedule, c.From).Select(l => new ManualPrincipal(l.Number, l.Principal)).ToList();
            var result = IndividualSchedule.Apply(c.Schedule, c.From, same, 20m);
            return result.Lines.Zip(c.Schedule.Lines).All(p => p.First.Principal == p.Second.Principal && Math.Abs(p.First.Income - p.Second.Income) <= 0.01m);
        });
    }

    [Fact]
    public void Total_that_does_not_add_up_is_refused_with_the_gap()
    {
        var schedule = ScheduleCalculator.Calculate(
            new CalculateSchedule("EUR", ScheduleType.Differentiated, new DateOnly(2026, 1, 15), 4, 15, 0, 0, 20m, null, [new ScheduleItem(1000m, 12m)]), WorkingCalendar.Weekends);
        var manual = new[] { new ManualPrincipal(1, 400m), new ManualPrincipal(2, 300m), new ManualPrincipal(3, 200m), new ManualPrincipal(4, 50m) };

        var error = Assert.Throws<DomainValidationException>(() => IndividualSchedule.Apply(schedule, new DateOnly(2026, 1, 15), manual, 20m));
        var shifted = IndividualSchedule.Apply(schedule, new DateOnly(2026, 1, 15), manual[..3].Append(new ManualPrincipal(4, 100m)).ToList(), 20m);

        Assert.Equal("Сумма возмещения 950,00 EUR, а осталось возместить 1 000,00: не хватает 50,00.", Assert.Single(error.Errors[IndividualSchedule.ErrorKey]).Replace(' ', ' '));
        Assert.Equal([400m, 300m, 200m, 100m], shifted.Lines.Select(l => l.Principal));
        Assert.Equal(10m, shifted.Lines[0].Income);
        Assert.Equal(6m, shifted.Lines[1].Income);
    }

    [Fact]
    public void Missing_payment_and_negative_amount_are_refused()
    {
        var schedule = ScheduleCalculator.Calculate(
            new CalculateSchedule("EUR", ScheduleType.Differentiated, new DateOnly(2026, 1, 15), 2, 15, 0, 0, 20m, null, [new ScheduleItem(1000m, 12m)]), WorkingCalendar.Weekends);

        var missing = Assert.Throws<DomainValidationException>(() => IndividualSchedule.Apply(schedule, new DateOnly(2026, 1, 15), [new ManualPrincipal(1, 1000m)], 20m));
        var negative = Assert.Throws<DomainValidationException>(() =>
            IndividualSchedule.Apply(schedule, new DateOnly(2026, 1, 15), [new ManualPrincipal(1, 1100m), new ManualPrincipal(2, -100m)], 20m));

        Assert.Contains("нет платежей № 2", missing.Errors[IndividualSchedule.ErrorKey][0], StringComparison.Ordinal);
        Assert.Contains("не меньше нуля", negative.Errors[IndividualSchedule.ErrorKey][0], StringComparison.Ordinal);
    }
}
