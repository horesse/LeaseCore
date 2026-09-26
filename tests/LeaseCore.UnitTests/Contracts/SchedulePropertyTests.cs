using CsCheck;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Schedules;
using LeaseCore.Products.Contracts;

namespace LeaseCore.UnitTests.Contracts;

/// <summary>
/// SCH-1–3, SCH-5 invariants over random terms (CsCheck): the schedule adds up to the financing to the cent, every
/// amount is in cents and not negative, balances follow the payments, dates are working days.
/// </summary>
public sealed class SchedulePropertyTests
{
    private static readonly DateOnly Epoch = new(2025, 1, 1);

    private static readonly Gen<ScheduleItem> Item =
        from cents in Gen.Long[100_000, 2_000_000_000]
        from rate in Gen.Int[0, 4_000]
        select new ScheduleItem(cents / 100m, rate / 100m);

    private static readonly Gen<CalculateSchedule> Request =
        from type in Gen.OneOfConst(ScheduleType.Annuity, ScheduleType.Differentiated, ScheduleType.Seasonal)
        from start in Gen.Int[0, 3_650]
        from months in Gen.Int[1, 120]
        from day in Gen.Int[0, 31]
        from advance in Gen.Int[0, 5_000]
        from buyout in Gen.Int[0, 1_000]
        from vat in Gen.OneOfConst(0m, 10m, 20m)
        from seasonal in Gen.Int[0, 300].Array[12]
        from items in Item.List[1, 3]
        select new CalculateSchedule(
            "EUR", type, Epoch.AddDays(start), months, day == 0 ? null : day, advance / 100m, buyout / 100m, vat,
            seasonal.Select(c => c / 100m).ToList(), items);

    /// <summary>Terms the calculator accepts: a seasonal schedule needs a coefficient above zero in some payment month.</summary>
    private static readonly Gen<CalculateSchedule> Valid = Request.Where(r =>
        r.Type != ScheduleType.Seasonal
        || ScheduleCalculator.PlannedDates(r.StartDate, r.PaymentDay, r.TermMonths).Sum(d => r.SeasonalCoefficients![d.Month - 1]) > 0);

    private static PaymentSchedule Calculate(CalculateSchedule request) => ScheduleCalculator.Calculate(request, WorkingCalendar.Weekends);

    private static List<ScheduleLine> Lease(PaymentSchedule schedule) => schedule.Lines.Where(l => l.Kind == ScheduleLineKind.Lease).ToList();

    private static bool InCents(decimal value) => value == decimal.Round(value, 2);

    [Fact]
    public void Lines_add_up_exactly_to_the_financing_and_the_cost()
    {
        Valid.Sample(request =>
        {
            var schedule = Calculate(request);

            Assert.Equal(request.Items.Sum(i => i.Cost), schedule.Cost);
            Assert.Equal(schedule.Cost, schedule.Advance + schedule.Financed);
            Assert.Equal(schedule.Financed, schedule.Lines.Where(l => l.Kind != ScheduleLineKind.Advance).Sum(l => l.Principal));
            Assert.Equal(schedule.Financed, schedule.Totals.Principal);
            Assert.Equal(schedule.Advance, schedule.Lines.Where(l => l.Kind == ScheduleLineKind.Advance).Sum(l => l.Principal));
        });
    }

    [Fact]
    public void Every_amount_is_in_cents_and_not_negative()
    {
        Valid.Sample(request =>
        {
            foreach (var line in Calculate(request).Lines)
            {
                Assert.All([line.Principal, line.Income, line.Vat, line.Total, line.Balance], a => Assert.True(InCents(a) && a >= 0, $"{a} in {line}"));
            }
        });
    }

    [Fact]
    public void Total_is_reimbursement_plus_income_plus_vat_on_both()
    {
        Valid.Sample(request =>
        {
            foreach (var line in Calculate(request).Lines)
            {
                Assert.Equal(Math.Round((line.Principal + line.Income) * request.VatPercent / 100m, 2, MidpointRounding.AwayFromZero), line.Vat);
                Assert.Equal(line.Principal + line.Income + line.Vat, line.Total);
            }
        });
    }

    [Fact]
    public void Balance_falls_by_each_reimbursement_down_to_the_buyout_and_then_to_zero()
    {
        Valid.Sample(request =>
        {
            var schedule = Calculate(request);
            var balance = schedule.Financed;
            foreach (var line in Lease(schedule))
            {
                balance -= line.Principal;
                Assert.Equal(balance, line.Balance);
            }

            Assert.Equal(schedule.Buyout, balance);
            Assert.Equal(0m, schedule.Lines[^1].Balance);
        });
    }

    [Fact]
    public void There_is_one_lease_payment_a_month_on_a_working_day_not_before_the_planned_one()
    {
        Valid.Sample(request =>
        {
            var schedule = Calculate(request);
            var lease = Lease(schedule);

            Assert.Equal(Enumerable.Range(1, request.TermMonths), lease.Select(l => l.Number));
            Assert.Equal(ScheduleCalculator.PlannedDates(request.StartDate, request.PaymentDay, request.TermMonths), lease.Select(l => l.PlannedDate));
            foreach (var line in schedule.Lines)
            {
                Assert.True(WorkingCalendar.Weekends.IsWorkingDay(line.Date), $"{line.Date} is a day off");
                Assert.InRange(line.Date.DayNumber - line.PlannedDate.DayNumber, 0, 2);
            }
        });
    }

    [Fact]
    public void Annuity_payments_are_equal_but_the_last()
    {
        Valid.Where(r => r.Type == ScheduleType.Annuity).Sample(request =>
        {
            var payments = Lease(Calculate(request)).SkipLast(1).Select(l => l.Principal + l.Income).Distinct().ToList();

            Assert.True(payments.Count <= 1, $"Payments differ: {string.Join(", ", payments)}");
        });
    }

    [Fact]
    public void Differentiated_reimbursements_are_equal_but_the_last()
    {
        Valid.Where(r => r.Type == ScheduleType.Differentiated).Sample(request =>
        {
            var reimbursements = Lease(Calculate(request)).SkipLast(1).Select(l => l.Principal).Distinct().ToList();

            Assert.True(reimbursements.Count <= 1, $"Reimbursements differ: {string.Join(", ", reimbursements)}");
        });
    }

    [Fact]
    public void Seasonal_reimbursement_is_zero_in_a_month_with_a_zero_coefficient()
    {
        Valid.Where(r => r.Type == ScheduleType.Seasonal).Sample(request =>
        {
            foreach (var line in Lease(Calculate(request)).SkipLast(1).Where(l => request.SeasonalCoefficients![l.PlannedDate.Month - 1] == 0))
            {
                Assert.Equal(0m, line.Principal);
            }
        });
    }

    [Fact]
    public void Income_of_the_first_month_is_the_financing_times_the_monthly_rate()
    {
        Valid.Sample(request =>
        {
            var schedule = Calculate(request);
            var expected = request.Items.Sum(i =>
            {
                var financed = i.Cost - Math.Round(i.Cost * request.AdvancePercent / 100m, 2, MidpointRounding.AwayFromZero);
                return financed * i.AnnualRatePercent / 1200m;
            });

            Assert.Equal(Math.Round(expected, 2, MidpointRounding.AwayFromZero), Lease(schedule)[0].Income);
        });
    }

    [Fact]
    public void Rounding_moves_at_most_a_cent_per_payment_into_the_last_one()
    {
        Valid.Sample(request =>
        {
            var schedule = Calculate(request);

            Assert.True(Math.Abs(schedule.RoundingAdjustment) <= 0.01m * request.TermMonths, $"Adjustment {schedule.RoundingAdjustment}");
        });
    }

    [Fact]
    public void Next_working_day_is_the_first_working_day_from_the_date()
    {
        Gen.Int[0, 3_650].Sample(offset =>
        {
            var date = Epoch.AddDays(offset);
            var next = WorkingCalendar.Weekends.NextWorkingDay(date);

            Assert.True(WorkingCalendar.Weekends.IsWorkingDay(next));
            for (var d = date; d < next; d = d.AddDays(1))
            {
                Assert.False(WorkingCalendar.Weekends.IsWorkingDay(d));
            }
        });
    }
}
