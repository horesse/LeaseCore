using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Reference.Endpoints;

public sealed record CalendarDayDto(DateOnly Date, CalendarDayKind Kind, string Name);

public sealed record SetCalendarDayRequest(CalendarDayKind Kind, string Name);

/// <summary>
/// REF-5: the production calendar. Only the days that differ from the plain week are stored: weekday holidays and
/// working Saturdays or Sundays. Schedules move payment dates by it (SCH-5).
/// </summary>
internal static class CalendarEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/calendar").WithTags("Production calendar");

        group.MapGet("/", async (int year, ReferenceDbContext db, CancellationToken ct) =>
            {
                var from = new DateOnly(year, 1, 1);
                var to = new DateOnly(year, 12, 31);
                return await db.CalendarDays.AsNoTracking()
                    .Where(d => d.Date >= from && d.Date <= to)
                    .OrderBy(d => d.Date)
                    .Select(d => new CalendarDayDto(d.Date, d.Kind, d.Name))
                    .ToListAsync(ct);
            })
            .RequireAuthorization(Policies.Staff);

        group.MapPut("/{date}", async (DateOnly date, SetCalendarDayRequest request, ReferenceDbContext db, CancellationToken ct) =>
            {
                var day = await db.CalendarDays.SingleOrDefaultAsync(d => d.Date == date, ct);
                if (day is null)
                {
                    day = CalendarDay.Create(date, request.Kind, request.Name);
                    db.CalendarDays.Add(day);
                }
                else
                {
                    day.Set(request.Kind, request.Name);
                }

                await db.SaveChangesAsync(ct);
                return new CalendarDayDto(day.Date, day.Kind, day.Name);
            })
            .RequireAuthorization(Policies.ReferenceAdmin);

        group.MapDelete("/{date}", async (DateOnly date, ReferenceDbContext db, CancellationToken ct) =>
            {
                var day = await db.CalendarDays.SingleOrDefaultAsync(d => d.Date == date, ct)
                          ?? throw new NotFoundException($"{date:dd.MM.yyyy} в календаре не отмечен.");
                db.CalendarDays.Remove(day);
                await db.SaveChangesAsync(ct);
                return Results.NoContent();
            })
            .RequireAuthorization(Policies.ReferenceAdmin);
    }
}
