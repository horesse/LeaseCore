using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Reference.Domain;

public enum CalendarDayKind
{
    /// <summary>A day off on a weekday: a public holiday or a day moved by a transfer.</summary>
    Holiday = 1,

    /// <summary>A Saturday or Sunday that is a working day by a transfer.</summary>
    WorkingDay = 2,
}

/// <summary>
/// REF-5: a day of the production calendar that differs from the plain week. One row per date; an ordinary weekday or
/// weekend has no row.
/// </summary>
public sealed class CalendarDay
{
    private CalendarDay()
    {
    }

    public long Id { get; private set; }

    public DateOnly Date { get; private set; }

    public CalendarDayKind Kind { get; private set; }

    public string Name { get; private set; } = null!;

    public static CalendarDay Create(DateOnly date, CalendarDayKind kind, string name)
    {
        var day = new CalendarDay { Date = date };
        day.Set(kind, name);
        return day;
    }

    public void Set(CalendarDayKind kind, string name)
    {
        var weekend = Date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday;
        if (kind == CalendarDayKind.Holiday && weekend)
        {
            throw new DomainValidationException("День не сохранён.", new Dictionary<string, string[]> { ["kind"] = [$"{Date:dd.MM.yyyy} и так выходной: праздник на выходной в календарь не вносится."] });
        }

        if (kind == CalendarDayKind.WorkingDay && !weekend)
        {
            throw new DomainValidationException("День не сохранён.", new Dictionary<string, string[]> { ["kind"] = [$"{Date:dd.MM.yyyy} и так рабочий: рабочим по переносу бывает только суббота или воскресенье."] });
        }

        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 200)
        {
            throw new DomainValidationException("День не сохранён.", new Dictionary<string, string[]> { ["name"] = ["Укажите название, до 200 символов."] });
        }

        Kind = kind;
        Name = name.Trim();
    }
}
