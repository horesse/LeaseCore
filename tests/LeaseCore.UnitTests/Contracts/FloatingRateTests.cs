using CsCheck;
using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Contracts.Schedules;
using LeaseCore.Infrastructure.Scoping;
using Microsoft.EntityFrameworkCore;
using LeaseCore.Products.Contracts;
using static LeaseCore.UnitTests.Contracts.ContractFixtures;

namespace LeaseCore.UnitTests.Contracts;

/// <summary>SCH-6: a floating rate follows its index; the schedule is rebuilt from the value's date (pure, CsCheck).</summary>
public sealed class FloatingRateTests
{
    private static readonly DateTimeOffset Now = new(2026, 9, 25, 12, 0, 0, TimeSpan.FromHours(3));

    /// <summary>The E3 contract with both tractors at the refinancing rate 9% + 3%.</summary>
    private static Revision Floating(string margin = "3")
    {
        var inputs = Inputs();
        var schedule = Schedule(inputs);
        var snapshot = SnapshotBuilder.Build(inputs, schedule, SignedOn);
        var contract = Contract.Conclude("AGRO-2026-000001", snapshot, SignedOn, 7, new LTree("hq.minsk.minsk1"), [], new Actor("m1", "Менеджер"), Now);
        var items = snapshot.Items.Select(i => i with { Rate = new EvaluatedFormula("rate", $"[index.refinancing] + {margin}", 12, null) }).ToList();
        return Revision.RateChange(contract.Id, 1, SignedOn, SignedOn, snapshot with { Items = items }, schedule, "", Now);
    }

    [Theory]
    [InlineData("[index.refinancing] + 3", "refinancing", "3")]
    [InlineData("[index.euribor-3m] + 2,75", "euribor-3m", "2.75")]
    [InlineData("[index.refinancing] + -0,5", "refinancing", "-0.5")]
    public void Margin_is_read_from_the_expression_the_product_wrote(string expression, string code, string margin)
    {
        var rate = new EvaluatedFormula("rate", expression, 10, null);

        Assert.Equal(decimal.Parse(margin, System.Globalization.CultureInfo.InvariantCulture), FloatingRate.Margin(rate, code));
        Assert.Null(FloatingRate.Margin(rate, "other"));
        Assert.Null(FloatingRate.Margin(new EvaluatedFormula("rate", null, 10, null), code));
        Assert.Null(FloatingRate.Margin(new EvaluatedFormula("rate", "if([item.chr.age] > 5, 14, 12)", 10, null), code));
    }

    [Fact]
    public void Same_rate_changes_nothing_and_another_index_is_ignored()
    {
        var revision = Floating();

        Assert.Null(FloatingRate.Apply(revision, "refinancing", 9, new DateOnly(2027, 1, 1), WorkingCalendar.Weekends));
        Assert.Null(FloatingRate.Apply(revision, "euribor-3m", 5, new DateOnly(2027, 1, 1), WorkingCalendar.Weekends));
    }

    [Fact]
    public void Higher_index_raises_the_rate_and_the_income_from_the_date_only()
    {
        var revision = Floating();
        var from = new DateOnly(2027, 3, 1);

        var change = FloatingRate.Apply(revision, "refinancing", 11, from, WorkingCalendar.Weekends)!;

        Assert.All(change.Snapshot.Items, i => Assert.Equal(14, i.Rate.Value));
        Assert.Equal(revision.Schedule.Lines.Where(l => l.Date < from), change.Schedule.Lines.Where(l => l.Date < from));
        Assert.True(change.Schedule.Totals.Income > revision.Schedule.Totals.Income);
        Assert.Contains("12% → 14%", change.Basis, StringComparison.Ordinal);
    }

    [Fact]
    public void Any_index_value_and_date_keep_the_past_lines_and_the_principal_to_the_cent()
    {
        var revision = Floating();
        var start = revision.Schedule.Lines.Min(l => l.Date);
        var end = revision.Schedule.Lines.Where(l => l.Kind == ScheduleLineKind.Lease).Max(l => l.Date);
        Gen.Select(Gen.Int[1, end.DayNumber - start.DayNumber - 1], Gen.Decimal[-2m, 40m].Select(v => Math.Round(v, 2)))
            .Sample((days, value) =>
            {
                var from = start.AddDays(days);
                var change = FloatingRate.Apply(revision, "refinancing", value, from, WorkingCalendar.Weekends);
                if (change is null)
                {
                    return value == 9m;
                }

                var schedule = change.Schedule;
                return schedule.Lines.Where(l => l.Date < from).SequenceEqual(revision.Schedule.Lines.Where(l => l.Date < from))
                       && schedule.Totals.Principal == revision.Schedule.Totals.Principal
                       && schedule.Lines.All(l => l.Principal >= 0 && WorkingCalendar.Weekends.IsWorkingDay(l.Date))
                       && change.Snapshot.Items.All(i => i.Rate.Value == value + 3);
            });
    }
}
