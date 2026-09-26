using CsCheck;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Contracts.Schedules;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Contracts;

/// <summary>
/// SCH-4 invariants over random schedules and agreements (CsCheck): the lines before the effective date are the
/// previous revision's, the new ones start on it, and a restructuring or an early buyout still reimburses exactly
/// the financed amount (SCH-3).
/// </summary>
public sealed class RevisionSchedulePropertyTests
{
    private static readonly DateOnly Epoch = new(2025, 1, 1);

    private static readonly Gen<ScheduleItem> Item =
        from cents in Gen.Long[100_000, 2_000_000_000]
        from rate in Gen.Int[0, 4_000]
        select new ScheduleItem(cents / 100m, rate / 100m);

    private static readonly Gen<CalculateSchedule> Original =
        from type in Gen.OneOfConst(ScheduleType.Annuity, ScheduleType.Differentiated)
        from start in Gen.Int[0, 3_650]
        from months in Gen.Int[2, 72]
        from day in Gen.Int[1, 31]
        from advance in Gen.Int[0, 5_000]
        from buyout in Gen.Int[0, 1_000]
        from items in Item.List[1, 3]
        select new CalculateSchedule("EUR", type, Epoch.AddDays(start), months, day, advance / 100m, buyout / 100m, 20m, null, items);

    /// <summary>An original schedule, an effective date inside it, and new terms for the rest.</summary>
    private static readonly Gen<(CalculateSchedule Request, PaymentSchedule Previous, DateOnly EffectiveFrom, RestructuringTerms Terms)> Case =
        from request in Original
        let previous = ScheduleCalculator.Calculate(request, WorkingCalendar.Weekends)
        from offset in Gen.Int[0, (request.TermMonths - 1) * 30]
        from type in Gen.OneOfConst(ScheduleType.Annuity, ScheduleType.Differentiated, ScheduleType.Seasonal)
        from extra in Gen.Int[1, 36]
        from day in Gen.Int[1, 31]
        from buyout in Gen.Int[0, 1_000]
        from seasonal in Gen.Int[1, 300].Array[12]
        from rates in Gen.Int[0, 4_000].Array[request.Items.Count]
        select (request, previous, request.StartDate.AddDays(offset),
            new RestructuringTerms(type, request.TermMonths + extra, day, buyout / 100m, seasonal.Select(c => c / 100m).ToList(), rates.Select(r => r / 100m).ToList()));

    private static PaymentSchedule Rebuild((CalculateSchedule Request, PaymentSchedule Previous, DateOnly EffectiveFrom, RestructuringTerms Terms) c, RevisionKind kind) =>
        RevisionSchedule.Rebuild(c.Previous, kind, c.EffectiveFrom, c.Request.Items.Select(i => i.Cost).ToList(), c.Terms, c.Request.VatPercent, WorkingCalendar.Weekends);

    /// <summary>Whether the previous schedule still has something to reimburse on the effective date.</summary>
    private static bool Open((CalculateSchedule Request, PaymentSchedule Previous, DateOnly EffectiveFrom, RestructuringTerms Terms) c) =>
        c.Previous.Lines.Any(l => l.Kind != ScheduleLineKind.Advance && l.Date >= c.EffectiveFrom);

    [Fact]
    public void Lines_before_the_effective_date_are_inherited_unchanged()
    {
        Case.Where(Open).Sample(c =>
        {
            foreach (var kind in new[] { RevisionKind.Restructuring, RevisionKind.EarlyBuyout, RevisionKind.Termination })
            {
                var schedule = Rebuild(c, kind);
                var inherited = RevisionSchedule.Inherited(c.Previous, c.EffectiveFrom);

                Assert.Equal(inherited, schedule.Lines.Take(inherited.Count));
                Assert.All(schedule.Lines.Skip(inherited.Count), l => Assert.True(l.Date >= c.EffectiveFrom, $"{l} due before {c.EffectiveFrom}"));
            }
        });
    }

    [Fact]
    public void Restructuring_and_early_buyout_still_reimburse_exactly_the_financed_amount()
    {
        Case.Where(Open).Sample(c =>
        {
            foreach (var kind in new[] { RevisionKind.Restructuring, RevisionKind.EarlyBuyout })
            {
                var schedule = Rebuild(c, kind);

                Assert.Equal(c.Previous.Financed, schedule.Lines.Where(l => l.Kind != ScheduleLineKind.Advance).Sum(l => l.Principal));
                Assert.Equal(c.Previous.Financed, schedule.Totals.Principal);
                Assert.Equal(0m, schedule.Lines[^1].Balance);
                Assert.All(schedule.Lines, l => Assert.True(l.Principal >= 0 && l.Principal == decimal.Round(l.Principal, 2), $"{l}"));
            }
        });
    }

    [Fact]
    public void Restructured_lease_payments_keep_counting_up_to_the_new_term()
    {
        Case.Where(Open).Sample(c =>
        {
            var lease = Rebuild(c, RevisionKind.Restructuring).Lines.Where(l => l.Kind == ScheduleLineKind.Lease).ToList();

            Assert.Equal(Enumerable.Range(1, c.Terms.TermMonths), lease.Select(l => l.Number));
            Assert.All(lease.Skip(1).Zip(lease), p => Assert.True(p.First.PlannedDate > p.Second.PlannedDate));
        });
    }

    [Fact]
    public void Termination_leaves_nothing_due_after_the_effective_date()
    {
        Case.Sample(c =>
        {
            var schedule = Rebuild(c, RevisionKind.Termination);

            Assert.Equal(RevisionSchedule.Inherited(c.Previous, c.EffectiveFrom), schedule.Lines);
            Assert.Equal(0m, schedule.Buyout);
        });
    }

    [Fact]
    public void Kinds_that_do_not_touch_the_schedule_keep_it()
    {
        Case.Sample(c =>
        {
            foreach (var kind in new[] { RevisionKind.Details, RevisionKind.ItemReplacement, RevisionKind.Participants })
            {
                Assert.Same(c.Previous, Rebuild(c, kind));
            }
        });
    }

    [Fact]
    public void Early_buyout_is_one_line_with_the_whole_remaining_cost_on_the_effective_date()
    {
        Case.Where(Open).Sample(c =>
        {
            var schedule = Rebuild(c, RevisionKind.EarlyBuyout);
            var last = schedule.Lines[^1];
            var inherited = RevisionSchedule.Inherited(c.Previous, c.EffectiveFrom);

            Assert.Equal(inherited.Count + 1, schedule.Lines.Count);
            Assert.Equal(ScheduleLineKind.Buyout, last.Kind);
            Assert.Equal(c.EffectiveFrom, last.PlannedDate);
            Assert.Equal(c.Previous.Financed - inherited.Where(l => l.Kind != ScheduleLineKind.Advance).Sum(l => l.Principal), last.Principal);
        });
    }

    [Fact]
    public void Restructuring_after_the_schedule_ended_is_refused()
    {
        var request = new CalculateSchedule("EUR", ScheduleType.Annuity, new DateOnly(2026, 1, 15), 3, 15, 10, 0, 20, null, [new ScheduleItem(10_000, 12)]);
        var previous = ScheduleCalculator.Calculate(request, WorkingCalendar.Weekends);

        var error = Assert.Throws<DomainException>(() => RevisionSchedule.Rebuild(
            previous, RevisionKind.Restructuring, new DateOnly(2026, 6, 1), [10_000], new RestructuringTerms(ScheduleType.Annuity, 6, 15, 0, null, [12]), 20, WorkingCalendar.Weekends));

        Assert.Contains("закончился", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Restructuring_term_must_exceed_the_payments_already_made()
    {
        var request = new CalculateSchedule("EUR", ScheduleType.Annuity, new DateOnly(2026, 1, 15), 12, 15, 10, 0, 20, null, [new ScheduleItem(10_000, 12)]);
        var previous = ScheduleCalculator.Calculate(request, WorkingCalendar.Weekends);

        var error = Assert.Throws<DomainValidationException>(() => RevisionSchedule.Rebuild(
            previous, RevisionKind.Restructuring, new DateOnly(2026, 6, 1), [10_000], new RestructuringTerms(ScheduleType.Annuity, 4, 15, 0, null, [12]), 20, WorkingCalendar.Weekends));

        Assert.Contains("terms.termMonths", error.Errors.Keys);
    }

    [Fact]
    public void Restructuring_skips_no_month_of_the_new_payment_day()
    {
        Case.Where(Open).Sample(c =>
        {
            var schedule = Rebuild(c, RevisionKind.Restructuring);
            var inherited = RevisionSchedule.Inherited(c.Previous, c.EffectiveFrom).Count;
            var first = schedule.Lines.Skip(inherited).First(l => l.Kind == ScheduleLineKind.Lease);
            var month = first.PlannedDate.AddMonths(-1);
            var before = new DateOnly(month.Year, month.Month, Math.Min(c.Terms.PaymentDay, DateTime.DaysInMonth(month.Year, month.Month)));

            Assert.True(WorkingCalendar.Weekends.NextWorkingDay(before) < c.EffectiveFrom, $"{before} is due from {c.EffectiveFrom} but has no payment");
        });
    }

    [Theory]
    [InlineData("2026-09-01", 15, "2026-09-15")]
    [InlineData("2026-09-20", 15, "2026-10-15")]
    [InlineData("2026-02-10", 31, "2026-02-28")]
    [InlineData("2026-09-15", 15, "2026-09-15")]
    [InlineData("2026-11-16", 15, "2026-11-15")] // Sunday the 15th is due on Monday the 16th, from the effective date.
    [InlineData("2026-11-17", 15, "2026-12-15")]
    [InlineData("2026-06-01", 31, "2026-05-31")] // From the previous month: Sunday the 31st is due on Monday the 1st.
    public void First_payment_is_the_first_payment_day_due_on_or_after_the_effective_date(string from, int day, string expected)
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        Assert.Equal(DateOnly.Parse(expected, invariant), RevisionSchedule.FirstPayment(DateOnly.Parse(from, invariant), day, WorkingCalendar.Weekends));
    }
}
