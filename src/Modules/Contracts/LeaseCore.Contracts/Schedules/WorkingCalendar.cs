using LeaseCore.Reference.Contracts;
using Wolverine;

namespace LeaseCore.Contracts.Schedules;

/// <summary>
/// SCH-5: which days are working days. Saturdays and Sundays are days off; <paramref name="holidays"/> adds days
/// off and <paramref name="workingWeekends"/> turns weekend days into working ones. Both lists come from the production
/// calendar of Belarus in Reference (REF-5); <see cref="Weekends"/> is the plain week for pure tests.
/// </summary>
public sealed class WorkingCalendar(IEnumerable<DateOnly> holidays, IEnumerable<DateOnly> workingWeekends)
{
    private readonly HashSet<DateOnly> _holidays = [.. holidays];
    private readonly HashSet<DateOnly> _workingWeekends = [.. workingWeekends];

    /// <summary>Only Saturdays and Sundays are days off.</summary>
    public static WorkingCalendar Weekends { get; } = new([], []);

    /// <summary>
    /// REF-5: the production calendar for a schedule from <paramref name="start"/> over <paramref name="termMonths"/>,
    /// with a margin for the last payment moved past the end of its month.
    /// </summary>
    public static async Task<WorkingCalendar> LoadAsync(IMessageBus bus, DateOnly start, int termMonths, CancellationToken ct)
    {
        var calendar = await bus.InvokeAsync<WorkingCalendarDto>(new GetWorkingCalendar(start.AddDays(-31), start.AddMonths(termMonths + 2)), ct);
        return new WorkingCalendar(calendar.Holidays, calendar.WorkingWeekends);
    }

    public bool IsWorkingDay(DateOnly date) =>
        _workingWeekends.Contains(date) || (!_holidays.Contains(date) && date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));

    /// <summary>The date itself when it is a working day, otherwise the next working day.</summary>
    public DateOnly NextWorkingDay(DateOnly date)
    {
        // A calendar without a working day in a month is broken data; fail rather than loop.
        for (var i = 0; i < 31; i++, date = date.AddDays(1))
        {
            if (IsWorkingDay(date))
            {
                return date;
            }
        }

        throw new InvalidOperationException($"No working day in the 31 days from {date.AddDays(-31):yyyy-MM-dd}.");
    }
}
