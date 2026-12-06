using LeaseCore.Parties.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Design S1–S6: the HR officer hires a person on the hire page (no account there), fixes a typo in the employee's
/// card, the administrator creates a Keycloak account for the employee in «Учётные записи» (the temporary password is shown
/// once, then the account's card),
/// and a unit of the tree is closed by «Действует по» in its modal and shows up in its history.
/// </summary>
public sealed class EmployeesScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Hire_on_the_page_correct_the_card_bind_an_account_and_close_a_unit()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var minsk1 = units.Single(u => u.Code == "minsk1");
        var code = "e2e" + TestJson.Unique(6);
        var closing = await hq.PostJson("/api/org-units", new CreateOrgUnitRequest(minsk1.Id, code, $"Сектор {code}", new DateOnly(2025, 1, 1))).Read<OrgUnitDto>();
        var person = PartyVisibilityTests.NewPerson(out var lastName).Person!;
        var number = "E" + TestJson.Unique(7);
        var login = "e2e." + TestJson.Unique(8);
        var page = await browser.SignInAsync(api, "hq.admin");

        // Приём страницей: новое физлицо и назначение, без учётной записи.
        await page.GotoAsync($"/structure/hire?unit={minsk1.Id}");
        await page.GetByRole(AriaRole.Radio, new() { Name = "Новое физлицо" }).ClickAsync();
        await page.Locator("#hire-last").FillAsync(lastName);
        await page.Locator("#hire-first").FillAsync(person.FirstName);
        await page.Locator("#hire-birth").FillAsync("15.03.1980");
        await page.Locator("#hire-doc-number").FillAsync(Assert.IsType<string>(person.DocumentNumber));
        await page.GetByRole(AriaRole.Tab, new() { Name = "Назначение" }).ClickAsync();
        await page.Locator("#hire-number").FillAsync(number);
        await page.Locator("#hire-position").FillAsync("Менеджр");
        await Expect(page.Locator(".ant-select").Filter(new() { Has = page.Locator("#hire-unit") })).ToContainTextAsync(minsk1.Name);
        await ScreenshotAsync(page, "hire.png");
        await page.GetByRole(AriaRole.Button, new() { Name = "Принять", Exact = true }).ClickAsync();

        // Карточка сотрудника: опечатка в должности исправляется, подразделение меняется только переводом.
        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToContainTextAsync(lastName);
        await Expect(page.Locator("#employee-unit")).ToHaveValueAsync(new System.Text.RegularExpressions.Regex(System.Text.RegularExpressions.Regex.Escape(minsk1.Name) + "$"));
        await page.Locator("#employee-position").FillAsync("Менеджер");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(page.GetByTestId("employee-subtitle")).ToContainTextAsync("Менеджер ·");
        await page.GetByRole(AriaRole.Tab, new() { Name = "История" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Table, new() { Name = "История назначений" })).ToContainTextAsync(minsk1.Name);
        await ScreenshotAsync(page, "employee.png");

        // Учётная запись (A4): сотрудник без записи выбирается в окне, временный пароль показывается один раз, дальше карточка (A2).
        await page.GetByRole(AriaRole.Link, new() { Name = "Администрирование", Exact = true }).ClickAsync();
        await Expect(page.Locator("a[href='/admin/roles']")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Создать учётную запись" }).ClickAsync();
        await page.GetByRole(AriaRole.Radio, new() { Name = number }).ClickAsync();
        await page.Locator("#new-account-login").FillAsync(login);
        await page.GetByRole(AriaRole.Radio, new() { Name = "Временный пароль" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Создать", Exact = true }).ClickAsync();
        await Expect(page.GetByTestId("temporary-password")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^[A-Za-z0-9]{12}$"));
        await ScreenshotAsync(page, "temporary-password.png");
        await page.GetByRole(AriaRole.Button, new() { Name = "Готово" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToContainTextAsync(login);
        await Expect(page.GetByText("Базовый доступ").First).ToBeVisibleAsync();

        // Подразделение закрывается датой «Действует по» и попадает в историю.
        await page.GotoAsync($"/structure?unit={closing.Id}");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = closing.Name })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Изменить", Exact = true }).ClickAsync();
        await page.Locator("#unit-to").FillAsync("01.01.2026");
        await ScreenshotAsync(page, "org-unit.png");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(page.GetByTestId("unit-summary")).ToContainTextAsync("по 01.01.2026");
        await Expect(page.GetByText("закрыто", new() { Exact = true })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Tab, new() { Name = "История" }).ClickAsync();
        await Expect(page.GetByLabel("История подразделения")).ToContainTextAsync("Закрыто");
        await ScreenshotAsync(page, "org-unit-history.png");
    }

    /// <summary>Screenshots for the pull request, when the shared folder is there.</summary>
    private static async Task ScreenshotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("LEASECORE_SCREENSHOTS") is { Length: > 0 } folder)
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, name), FullPage = true });
        }
    }
}
