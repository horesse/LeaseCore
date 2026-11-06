using LeaseCore.Reference.Domain;
using LeaseCore.Reference.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Design R3 in the browser (REF-5): a click on a marked day, in the year or in the list of marked days, opens it in a
/// modal, where the day is renamed or taken out of the calendar; a click on a plain day marks it.
/// </summary>
public sealed class CalendarScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Admin_marks_renames_and_removes_a_day_in_the_year_view()
    {
        var suffix = TestJson.Unique(6);
        using var client = await api.CreateClientAsync("hq.admin");
        (await client.PutJson("/api/calendar/2029-03-14", new SetCalendarDayRequest(CalendarDayKind.Holiday, $"Праздник {suffix}"))).EnsureSuccessStatusCode();
        await client.DeleteAsync("/api/calendar/2029-03-15", TestContext.Current.CancellationToken);
        var page = await browser.SignInAsync(api, "hq.admin");
        var marked = page.GetByRole(AriaRole.List, new() { Name = "Отмеченные дни" });
        var dialog = page.GetByRole(AriaRole.Dialog);

        await page.GotoAsync("/reference/calendar?year=2029");
        await Expect(page.GetByTestId("calendar-year")).ToHaveTextAsync("2029");
        await marked.GetByText($"Праздник {suffix}").ClickAsync();
        await page.Locator("#day-name").FillAsync($"Выходной {suffix}");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(marked.GetByText($"Выходной {suffix}")).ToBeVisibleAsync();

        // Четверг 15.03.2029 по обычной неделе рабочий: отмечаем его выходным прямо в сетке года.
        await page.GetByRole(AriaRole.Button, new() { Name = "15.03.2029", Exact = true }).ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Radio).First).ToBeCheckedAsync();
        await page.Locator("#day-name").FillAsync($"Перенос {suffix}");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(marked.GetByText($"Перенос {suffix}")).ToBeVisibleAsync();

        await marked.GetByText($"Выходной {suffix}").ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Убрать из календаря" }).ClickAsync();
        await Expect(marked.GetByText($"Выходной {suffix}")).ToHaveCountAsync(0);
        (await client.DeleteAsync("/api/calendar/2029-03-15", TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
    }
}
