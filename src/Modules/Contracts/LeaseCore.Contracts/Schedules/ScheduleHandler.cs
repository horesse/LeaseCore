using LeaseCore.Contracts.Contracts;

namespace LeaseCore.Contracts.Schedules;

/// <summary>Wolverine handler of the schedule query: no I/O, the calculation is <see cref="ScheduleCalculator"/>.</summary>
public static class ScheduleHandler
{
    /// <summary>SCH-5: until the production calendar (REF-5) exists, only weekends are days off.</summary>
    public static PaymentSchedule Handle(CalculateSchedule query) => ScheduleCalculator.Calculate(query, WorkingCalendar.Weekends);
}
