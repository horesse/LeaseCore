using System.Net;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>REF-5: the production calendar of Belarus and SCH-5 payment dates moved by it.</summary>
public sealed class CalendarTests(ApiFixture api)
{
    [Fact]
    public async Task Weekday_holidays_of_the_year_are_seeded_and_a_weekend_cannot_be_a_holiday()
    {
        using var admin = await api.CreateClientAsync("hq.admin");

        var days = await admin.GetJson<List<CalendarDayDto>>("/api/calendar?year=2026");
        var weekendHoliday = await admin.PutJson("/api/calendar/2026-11-07", new SetCalendarDayRequest(CalendarDayKind.Holiday, "День Октябрьской революции"));
        var weekdayWorking = await admin.PutJson("/api/calendar/2026-11-09", new SetCalendarDayRequest(CalendarDayKind.WorkingDay, "Перенос"));

        Assert.Contains(days, d => d.Date == new DateOnly(2026, 4, 21) && d.Name == "Радуница" && d.Kind == CalendarDayKind.Holiday);
        Assert.Contains(days, d => d.Date == new DateOnly(2026, 1, 7));
        Assert.DoesNotContain(days, d => d.Date == new DateOnly(2026, 11, 7)); // Saturday: a day off anyway.
        Assert.Equal(HttpStatusCode.UnprocessableEntity, weekendHoliday.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, weekdayWorking.StatusCode);
    }

    [Fact]
    public async Task Payment_due_on_a_marked_holiday_moves_to_the_next_working_day()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var admin = await api.CreateClientAsync("hq.admin");
        using var accountant = await api.CreateClientAsync("accountant");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();
        var preview = () => manager.PostJson($"/api/applications/{created.Id}/schedule", new SaveApplicationRequest(setup.Document())).Read<SchedulePreviewDto>();

        // A payment far ahead, due on a plain Tuesday–Thursday, so that the next day is a working one too.
        var line = (await preview()).Schedule.Lines.Last(l => l.Kind == ScheduleLineKind.Lease
                                                               && l.Date == l.PlannedDate
                                                               && l.Date.DayOfWeek is DayOfWeek.Tuesday or DayOfWeek.Wednesday or DayOfWeek.Thursday);
        var date = line.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var denied = await accountant.PutJson($"/api/calendar/{date}", new SetCalendarDayRequest(CalendarDayKind.Holiday, "Нерабочий день"));
        (await admin.PutJson($"/api/calendar/{date}", new SetCalendarDayRequest(CalendarDayKind.Holiday, "Нерабочий день"))).EnsureSuccessStatusCode();
        try
        {
            var moved = Assert.Single((await preview()).Schedule.Lines, l => l.Number == line.Number);

            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
            Assert.Equal(line.PlannedDate, moved.PlannedDate);
            Assert.Equal(line.Date.AddDays(1), moved.Date);
            Assert.Equal(line.Total, moved.Total);
        }
        finally
        {
            (await admin.DeleteAsync($"/api/calendar/{date}", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        }
    }
}
