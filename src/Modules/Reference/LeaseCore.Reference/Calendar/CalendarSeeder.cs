using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LeaseCore.Reference.Calendar;

/// <summary>
/// REF-5: public holidays of Belarus that fall on a weekday, 2025–2027. Transfers of working days are set each year by
/// the Council of Ministers and are entered by the reference data administrator. Idempotent: adds only missing dates.
/// </summary>
internal sealed class CalendarSeeder : IModuleSeeder
{
    private static readonly (int Month, int Day, string Name)[] Fixed =
    [
        (1, 1, "Новый год"), (1, 2, "Новый год"), (1, 7, "Рождество Христово (православное)"), (3, 8, "День женщин"),
        (5, 1, "Праздник труда"), (5, 9, "День Победы"), (7, 3, "День Независимости"), (11, 7, "День Октябрьской революции"),
        (12, 25, "Рождество Христово (католическое)"),
    ];

    /// <summary>Радуница: the ninth day after Orthodox Easter.</summary>
    private static readonly DateOnly[] Radunitsa = [new(2025, 4, 29), new(2026, 4, 21), new(2027, 5, 11)];

    public int Order => 0;

    public static IEnumerable<(DateOnly Date, string Name)> Holidays() =>
        Enumerable.Range(2025, 3)
            .SelectMany(year => Fixed.Select(f => (Date: new DateOnly(year, f.Month, f.Day), f.Name)))
            .Concat(Radunitsa.Select(d => (Date: d, Name: "Радуница")))
            .Where(h => h.Date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday));

    public async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var db = services.GetRequiredService<ReferenceDbContext>();
        var existing = (await db.CalendarDays.Select(d => d.Date).ToListAsync(ct)).ToHashSet();
        foreach (var (date, name) in Holidays().Where(h => !existing.Contains(h.Date)))
        {
            db.CalendarDays.Add(CalendarDay.Create(date, CalendarDayKind.Holiday, name));
        }

        await db.SaveChangesAsync(ct);
    }
}
