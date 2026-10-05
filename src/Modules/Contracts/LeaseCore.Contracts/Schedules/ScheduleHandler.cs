using LeaseCore.Contracts.Contracts;
using LeaseCore.Reference.Contracts;
using Wolverine;
using Wolverine.Attributes;

namespace LeaseCore.Contracts.Schedules;

/// <summary>Wolverine handler of the schedule query: the calendar comes from Reference, the calculation is <see cref="ScheduleCalculator"/>.</summary>
[NonTransactional]
public static class ScheduleHandler
{
    public static async Task<PaymentSchedule> Handle(CalculateSchedule query, IMessageBus bus, CancellationToken ct) =>
        ScheduleCalculator.Calculate(query, await WorkingCalendar.LoadAsync(bus, query.StartDate, query.TermMonths, ct));
}
