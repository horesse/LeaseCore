using CsCheck;
using LeaseCore.Informing.Letters;

namespace LeaseCore.UnitTests.Informing;

/// <summary>
/// INF-1: when letters go. A dated letter moves to the working day before a day off; a batched letter waits for the next
/// of 12:00 and 18:00 Minsk time, skipping days off; with no batch times it goes at once.
/// </summary>
public sealed class SendCalendarTests
{
    private static readonly TimeZoneInfo Minsk = SendCalendar.Zone("Europe/Minsk");
    private static readonly IReadOnlyList<TimeOnly> Batches = SendCalendar.Times(["18:00", "12:00"]);
    private static readonly DateOnly Epoch = new(2026, 1, 1);

    private static readonly HashSet<DateOnly> Holidays = [new(2026, 11, 7)];
    private static readonly HashSet<DateOnly> WorkingWeekends = [new(2026, 11, 14)];

    private static bool Working(DateOnly day) => SendCalendar.IsWorkingDay(day, Holidays, WorkingWeekends);

    [Fact]
    public void Working_day_is_a_weekday_that_is_no_holiday_or_a_weekend_made_working()
    {
        Assert.True(Working(new DateOnly(2026, 11, 6)));    // Friday
        Assert.False(Working(new DateOnly(2026, 11, 7)));   // Saturday, holiday
        Assert.False(Working(new DateOnly(2026, 11, 8)));   // Sunday
        Assert.True(Working(new DateOnly(2026, 11, 14)));   // Saturday made working
        Assert.False(SendCalendar.IsWorkingDay(new DateOnly(2026, 11, 9), new HashSet<DateOnly> { new(2026, 11, 9) }, WorkingWeekends));
    }

    [Fact]
    public void Reminder_one_day_before_a_Monday_due_date_goes_on_Friday_when_only_working_days()
    {
        var monday = new DateOnly(2026, 11, 9);

        Assert.Equal(new DateOnly(2026, 11, 6), SendCalendar.SendDate(monday, -1, 0, null, true, Working));
        Assert.Equal(new DateOnly(2026, 11, 8), SendCalendar.SendDate(monday, -1, 0, null, false, Working));
    }

    [Fact]
    public void Repeat_adds_its_interval_to_the_offset()
    {
        var due = new DateOnly(2026, 11, 2);

        Assert.Equal(new DateOnly(2026, 11, 5), SendCalendar.SendDate(due, 3, 0, 7, false, Working));
        Assert.Equal(new DateOnly(2026, 11, 19), SendCalendar.SendDate(due, 3, 2, 7, false, Working));
    }

    [Fact]
    public void Batched_letter_at_ten_waits_for_noon_and_one_after_six_waits_for_the_next_working_noon()
    {
        var friday10 = new DateTimeOffset(2026, 11, 6, 10, 0, 0, TimeSpan.FromHours(3));
        var friday19 = new DateTimeOffset(2026, 11, 6, 19, 0, 0, TimeSpan.FromHours(3));

        Assert.Equal(new DateTimeOffset(2026, 11, 6, 12, 0, 0, TimeSpan.FromHours(3)), SendCalendar.NextBatch(friday10, Batches, Minsk, true, Working));
        Assert.Equal(new DateTimeOffset(2026, 11, 9, 12, 0, 0, TimeSpan.FromHours(3)), SendCalendar.NextBatch(friday19, Batches, Minsk, true, Working));
        Assert.Equal(new DateTimeOffset(2026, 11, 7, 12, 0, 0, TimeSpan.FromHours(3)), SendCalendar.NextBatch(friday19, Batches, Minsk, false, Working));
    }

    [Fact]
    public void Letter_with_no_batch_times_goes_at_once()
    {
        var at = new DateTimeOffset(2026, 11, 7, 3, 14, 0, TimeSpan.Zero);

        Assert.Equal(at, SendCalendar.NextBatch(at, [], Minsk, true, Working));
    }

    [Fact]
    public void Next_batch_is_the_earliest_batch_time_not_before_the_moment_on_a_working_day()
    {
        var gen =
            from minutes in Gen.Int[0, 60 * 24 * 400]
            from holidays in Gen.Int[0, 420].HashSet[0, 40]
            from skip in Gen.Bool
            select (At: new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddMinutes(minutes), Holidays: holidays.Select(d => Epoch.AddDays(d)).ToHashSet(), Skip: skip);

        gen.Sample(c =>
        {
            bool IsWorking(DateOnly d) => SendCalendar.IsWorkingDay(d, c.Holidays, new HashSet<DateOnly>());
            var next = SendCalendar.NextBatch(c.At, Batches, Minsk, c.Skip, IsWorking);
            var local = TimeZoneInfo.ConvertTime(next, Minsk);

            Assert.True(next >= c.At);
            Assert.Contains(TimeOnly.FromDateTime(local.DateTime), Batches);
            Assert.True(!c.Skip || IsWorking(DateOnly.FromDateTime(local.DateTime)));

            // No batch slot fits between the moment and the answer.
            for (var slot = c.At; slot < next; slot = slot.AddMinutes(30))
            {
                var l = TimeZoneInfo.ConvertTime(slot, Minsk);
                var day = DateOnly.FromDateTime(l.DateTime);
                foreach (var time in Batches)
                {
                    var candidate = new DateTimeOffset(day.ToDateTime(time), Minsk.GetUtcOffset(day.ToDateTime(time)));
                    Assert.False(candidate >= c.At && candidate < next && (!c.Skip || IsWorking(day)));
                }
            }
        });
    }

    [Fact]
    public void Send_date_on_working_days_only_is_a_working_day_no_later_than_the_plain_date_and_nothing_working_between()
    {
        var gen =
            from due in Gen.Int[0, 400]
            from offset in Gen.Int[-30, 30]
            from repeat in Gen.Int[0, 5]
            from every in Gen.Int[1, 30]
            from holidays in Gen.Int[0, 460].HashSet[0, 60]
            select (Due: Epoch.AddDays(due), Offset: offset, Repeat: repeat, Every: every, Holidays: holidays.Select(d => Epoch.AddDays(d)).ToHashSet());

        gen.Sample(c =>
        {
            bool IsWorking(DateOnly d) => SendCalendar.IsWorkingDay(d, c.Holidays, new HashSet<DateOnly>());
            var plain = SendCalendar.SendDate(c.Due, c.Offset, c.Repeat, c.Every, false, IsWorking);
            var shifted = SendCalendar.SendDate(c.Due, c.Offset, c.Repeat, c.Every, true, IsWorking);

            Assert.Equal(c.Due.AddDays(c.Offset + (c.Repeat * c.Every)), plain);
            Assert.True(shifted <= plain);
            Assert.True(IsWorking(shifted));
            for (var d = shifted.AddDays(1); d <= plain; d = d.AddDays(1))
            {
                Assert.False(IsWorking(d));
            }
        });
    }

    [Fact]
    public void Quiet_hours_across_midnight_hold_an_urgent_letter_until_the_morning_and_let_a_day_letter_go()
    {
        var from = new TimeOnly(21, 0);
        var to = new TimeOnly(8, 0);
        DateTimeOffset At(int day, int hour, int minute = 0) => new(2026, 11, day, hour, minute, 0, TimeSpan.FromHours(3));

        Assert.Equal(At(6, 8), SendCalendar.AfterQuietHours(At(5, 22, 30), from, to, Minsk));
        Assert.Equal(At(6, 8), SendCalendar.AfterQuietHours(At(6, 3), from, to, Minsk));
        Assert.Equal(At(6, 8), SendCalendar.AfterQuietHours(At(6, 8), from, to, Minsk));
        Assert.Equal(At(6, 14), SendCalendar.AfterQuietHours(At(6, 14), from, to, Minsk));
        Assert.Equal(At(6, 13), SendCalendar.AfterQuietHours(At(6, 12, 15), new TimeOnly(12, 0), new TimeOnly(13, 0), Minsk));
        Assert.Equal(At(6, 3), SendCalendar.AfterQuietHours(At(6, 3), to, to, Minsk));
    }
}
