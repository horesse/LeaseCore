using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// REF-5 in the browser (вне ТЗ: общий flow): a click on a calendar day opens its side panel, where the day is renamed or
/// removed; the table has no per-row buttons.
/// </summary>
public sealed class CalendarScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Admin_edits_and_removes_a_day_from_its_side_panel()
    {
        var suffix = TestJson.Unique(6);
        using var client = await api.CreateClientAsync("hq.admin");
        (await client.PutJson("/api/calendar/2029-03-14", new SetCalendarDayRequest(CalendarDayKind.Holiday, $"Праздник {suffix}"))).EnsureSuccessStatusCode();
        var page = await browser.SignInAsync(api, "hq.admin");
        var days = page.GetByRole(AriaRole.Table, new() { Name = "Дни календаря" });

        await page.GotoAsync("/reference/calendar?year=2029");
        await Expect(days.GetByRole(AriaRole.Button)).ToHaveCountAsync(0);
        await days.GetByText($"Праздник {suffix}").ClickAsync();
        await page.Locator("#day-name").FillAsync($"Выходной {suffix}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(days.GetByText($"Выходной {suffix}")).ToBeVisibleAsync();

        await days.GetByText($"Выходной {suffix}").ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Убрать из календаря" }).ClickAsync();
        await Expect(days.GetByText($"Выходной {suffix}")).ToHaveCountAsync(0);
    }
}
