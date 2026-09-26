using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Schedules;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.UnitTests.Contracts;

/// <summary>SCH-1–3, SCH-5 on hand-checked examples; the invariants over random terms are in <see cref="SchedulePropertyTests"/>.</summary>
public sealed class ScheduleCalculatorTests
{
    private static readonly DateOnly Start = new(2026, 10, 15);

    private static readonly decimal[] Agro = [0.5m, 0.5m, 1, 1, 1, 1, 1, 1, 2, 2, 2, 0.5m];

    private static CalculateSchedule Request(
        ScheduleType type, decimal cost, decimal rate, int months, decimal advance = 0, decimal buyout = 0, decimal vat = 20,
        int? paymentDay = 15, IReadOnlyList<decimal>? seasonal = null) =>
        new("EUR", type, Start, months, paymentDay, advance, buyout, vat, seasonal, [new ScheduleItem(cost, rate)]);

    private static PaymentSchedule Calculate(CalculateSchedule request) => ScheduleCalculator.Calculate(request, WorkingCalendar.Weekends);

    private static List<ScheduleLine> Lease(PaymentSchedule schedule) => schedule.Lines.Where(l => l.Kind == ScheduleLineKind.Lease).ToList();

    [Fact]
    public void Annuity_pays_the_same_amount_every_month()
    {
        var schedule = Calculate(Request(ScheduleType.Annuity, 100_000, 12, 12, vat: 0));
        var lease = Lease(schedule);

        Assert.Equal(12, lease.Count);
        Assert.Equal(1_000.00m, lease[0].Income);
        Assert.Equal(7_884.88m, lease[0].Principal);
        Assert.All(lease.SkipLast(1), l => Assert.Equal(8_884.88m, l.Principal + l.Income));
        Assert.Equal(100_000m, lease.Sum(l => l.Principal));
        Assert.Equal(0m, lease[^1].Balance);
    }

    [Fact]
    public void Differentiated_reimburses_equal_shares_and_the_last_payment_takes_the_rounding()
    {
        var schedule = Calculate(Request(ScheduleType.Differentiated, 170_000, 12, 36, advance: 30));
        var lease = Lease(schedule);

        Assert.Equal(51_000m, schedule.Advance);
        Assert.Equal(119_000m, schedule.Financed);
        Assert.All(lease.SkipLast(1), l => Assert.Equal(3_305.56m, l.Principal));
        Assert.Equal(3_305.40m, lease[^1].Principal);
        Assert.Equal(-0.16m, schedule.RoundingAdjustment);
        Assert.Equal(119_000m, schedule.Totals.Principal);
        Assert.Equal(1_190.00m, lease[0].Income);
    }

    [Fact]
    public void Seasonal_reimburses_by_the_coefficient_of_the_month()
    {
        var schedule = Calculate(Request(ScheduleType.Seasonal, 120_000, 12, 12, seasonal: [0, 0, 1, 1, 1, 1, 1, 1, 2, 2, 2, 0]));
        var byMonth = Lease(schedule).ToDictionary(l => l.PlannedDate.Month);

        Assert.Equal(0m, byMonth[1].Principal);
        Assert.Equal(0m, byMonth[2].Principal);
        Assert.Equal(10_000m, byMonth[3].Principal);
        Assert.Equal(20_000m, byMonth[9].Principal);
        Assert.True(byMonth[1].Income > 0, "Income accrues in a month without reimbursement.");
        Assert.Equal(120_000m, schedule.Totals.Principal);
    }

    [Fact]
    public void Seasonal_with_zero_coefficients_in_every_payment_month_is_refused()
    {
        var zeroInWinter = Request(ScheduleType.Seasonal, 100_000, 12, 2, seasonal: [0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0]);

        var error = Assert.Throws<DomainException>(() => Calculate(zeroInWinter));

        Assert.Contains("все коэффициенты нулевые", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Advance_and_buyout_are_lines_of_their_own()
    {
        var schedule = Calculate(Request(ScheduleType.Annuity, 100_000, 10, 24, advance: 20, buyout: 1));

        var advance = schedule.Lines[0];
        var buyout = schedule.Lines[^1];
        Assert.Equal(ScheduleLineKind.Advance, advance.Kind);
        Assert.Equal(20_000m, advance.Principal);
        Assert.Equal(4_000m, advance.Vat);
        Assert.Equal(80_000m, advance.Balance);
        Assert.Equal(ScheduleLineKind.Buyout, buyout.Kind);
        Assert.Equal(1_000m, buyout.Principal);
        Assert.Equal(0m, buyout.Balance);
        Assert.Equal(Lease(schedule)[^1].Date, buyout.Date);
        Assert.Equal(1_000m, Lease(schedule)[^1].Balance);
        Assert.Equal(80_000m, schedule.Totals.Principal);
    }

    [Fact]
    public void Vat_is_charged_on_reimbursement_plus_income()
    {
        var line = Lease(Calculate(Request(ScheduleType.Differentiated, 120_000, 12, 12)))[0];

        Assert.Equal(10_000m, line.Principal);
        Assert.Equal(1_200m, line.Income);
        Assert.Equal(2_240m, line.Vat);
        Assert.Equal(13_440m, line.Total);
    }

    [Fact]
    public void Payment_on_a_day_off_moves_to_the_next_working_day()
    {
        var first = Lease(Calculate(Request(ScheduleType.Annuity, 100_000, 12, 12)))[0];

        Assert.Equal(new DateOnly(2026, 11, 15), first.PlannedDate);
        Assert.Equal(new DateOnly(2026, 11, 16), first.Date);
    }

    [Fact]
    public void Holidays_of_the_calendar_are_days_off_and_working_weekends_are_not()
    {
        var calendar = new WorkingCalendar([new DateOnly(2026, 11, 16)], [new DateOnly(2027, 2, 13)]);

        Assert.Equal(new DateOnly(2026, 11, 17), calendar.NextWorkingDay(new DateOnly(2026, 11, 15)));
        Assert.Equal(new DateOnly(2027, 2, 13), calendar.NextWorkingDay(new DateOnly(2027, 2, 13)));
    }

    [Fact]
    public void Payment_day_past_the_end_of_a_month_falls_on_its_last_day()
    {
        var dates = ScheduleCalculator.PlannedDates(new DateOnly(2027, 1, 10), 31, 3);

        Assert.Equal([new DateOnly(2027, 2, 28), new DateOnly(2027, 3, 31), new DateOnly(2027, 4, 30)], dates);
    }

    [Fact]
    public void Without_a_payment_day_the_day_of_the_start_is_used()
    {
        var dates = ScheduleCalculator.PlannedDates(Start, null, 2);

        Assert.Equal([new DateOnly(2026, 11, 15), new DateOnly(2026, 12, 15)], dates);
    }

    [Fact]
    public void Items_with_different_rates_add_up_into_one_schedule()
    {
        var request = Request(ScheduleType.Annuity, 0, 0, 12, vat: 0) with
        {
            Items = [new ScheduleItem(60_000, 12), new ScheduleItem(40_000, 6)],
        };

        var schedule = Calculate(request);
        var lease = Lease(schedule);

        Assert.Equal(100_000m, schedule.Financed);
        Assert.Equal(800.00m, lease[0].Income);
        Assert.Equal(100_000m, lease.Sum(l => l.Principal));
        Assert.Single(lease.SkipLast(1).Select(l => l.Principal + l.Income).Distinct());
    }

    [Fact]
    public void Zero_rate_annuity_is_the_financed_amount_in_equal_parts()
    {
        var lease = Lease(Calculate(Request(ScheduleType.Annuity, 100_000, 0, 12, vat: 0)));

        Assert.All(lease.SkipLast(1), l => Assert.Equal(8_333.33m, l.Principal));
        Assert.Equal(8_333.37m, lease[^1].Principal);
        Assert.All(lease, l => Assert.Equal(0m, l.Income));
    }

    [Theory]
    [InlineData(0, 12, 0, "Срок")]
    [InlineData(12, 12, 100, "Аванс")]
    [InlineData(12, 120, 0, "ставка")]
    public void Invalid_terms_are_refused_with_the_reason(int months, decimal rate, decimal advance, string reason)
    {
        var error = Assert.Throws<DomainException>(() => Calculate(Request(ScheduleType.Annuity, 100_000, rate, months, advance)));

        Assert.Contains(reason, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Cost_with_fractions_of_a_cent_is_refused()
    {
        Assert.Throws<DomainException>(() => Calculate(Request(ScheduleType.Annuity, 100_000.005m, 12, 12)));
    }

    [Fact]
    public void Design_example_of_the_agro_product_adds_up_to_the_financing()
    {
        var schedule = Calculate(Request(ScheduleType.Seasonal, 170_000, 12, 36, advance: 30, seasonal: Agro));

        Assert.Equal(37, schedule.Lines.Count);
        Assert.Equal(119_000m, schedule.Totals.Principal);
        Assert.Equal(schedule.Cost, schedule.Advance + schedule.Totals.Principal);
    }
}
