namespace LeaseCore.Reference.Contracts;

/// <summary>
/// Query (Wolverine mediator), REF-5: the production calendar of Belarus between two dates, inclusive. Days not listed
/// follow the week: Saturday and Sunday off, the rest working.
/// </summary>
public sealed record GetWorkingCalendar(DateOnly From, DateOnly To);

/// <param name="Holidays">Days off that fall on a weekday: public holidays and days off moved by a transfer.</param>
/// <param name="WorkingWeekends">Saturdays and Sundays that are working days by a transfer.</param>
public sealed record WorkingCalendarDto(IReadOnlyList<DateOnly> Holidays, IReadOnlyList<DateOnly> WorkingWeekends);
