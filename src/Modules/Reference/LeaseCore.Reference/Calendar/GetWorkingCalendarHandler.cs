using LeaseCore.Reference.Contracts;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;

namespace LeaseCore.Reference.Calendar;

/// <summary>REF-5: the production calendar served to other modules as <see cref="GetWorkingCalendar"/>.</summary>
[NonTransactional]
public static class GetWorkingCalendarHandler
{
    public static async Task<WorkingCalendarDto> Handle(GetWorkingCalendar query, ReferenceDbContext db, CancellationToken ct)
    {
        var days = await db.CalendarDays.AsNoTracking()
            .Where(d => d.Date >= query.From && d.Date <= query.To)
            .Select(d => new { d.Date, d.Kind })
            .ToListAsync(ct);
        return new WorkingCalendarDto(
            [.. days.Where(d => d.Kind == CalendarDayKind.Holiday).Select(d => d.Date).Order()],
            [.. days.Where(d => d.Kind == CalendarDayKind.WorkingDay).Select(d => d.Date).Order()]);
    }
}
