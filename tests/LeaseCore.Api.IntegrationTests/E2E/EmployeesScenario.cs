using LeaseCore.Parties.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Вне ТЗ: the administrator hires a person with a Keycloak account created on the spot (the temporary password is
/// shown once), fixes a typo in the card by editing it, and closes a unit of the org tree by setting «Действует по».
/// </summary>
public sealed class EmployeesScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Administrator_hires_with_a_new_account_corrects_the_card_and_closes_a_unit()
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

        // Приём с новой учётной записью: пароль показывается один раз.
        await page.GotoAsync("/admin/employees");
        await page.GetByRole(AriaRole.Button, new() { Name = "Принять сотрудника" }).ClickAsync();
        await page.Locator("#hire-last").FillAsync(lastName);
        await page.Locator("#hire-first").FillAsync(person.FirstName);
        await page.Locator("#hire-birth").FillAsync("15.03.1980");
        await page.Locator("#hire-doc-number").FillAsync(person.DocumentNumber);
        await page.Locator("#hire-number").FillAsync(number);
        await page.Locator("#hire-position").FillAsync("Менеджр");
        await page.Locator("#hire-unit").SelectOptionAsync(minsk1.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await page.Locator("#account-login").FillAsync("hq.admin");
        await Expect(page.GetByText("Уже привязана к сотруднику")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Radio, new() { Name = "Создать новую" }).ClickAsync();
        await page.Locator("#new-login").FillAsync(login);
        await ScreenshotAsync(page, "hire.png");
        await page.GetByRole(AriaRole.Button, new() { Name = "Принять", Exact = true }).ClickAsync();
        await Expect(page.GetByTestId("temporary-password")).ToHaveTextAsync(new System.Text.RegularExpressions.Regex("^[A-Za-z0-9]{12}$"));
        await ScreenshotAsync(page, "temporary-password.png");
        await page.GetByRole(AriaRole.Button, new() { Name = "Готово" }).ClickAsync();

        // Опечатка в должности исправляется в карточке, учётная запись остаётся той же.
        await page.GetByLabel("Поиск сотрудника").FillAsync(number);
        await page.GetByRole(AriaRole.Row).Filter(new() { HasText = number }).ClickAsync();
        await Expect(page.GetByText(login)).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Изменить" }).ClickAsync();
        await Expect(page.GetByText("Найдена:")).ToBeVisibleAsync();
        await page.Locator("#edit-position").FillAsync("Менеджер");
        await ScreenshotAsync(page, "edit.png");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Row).Filter(new() { HasText = number })).ToContainTextAsync("Менеджер");

        // Подразделение закрывается датой «Действует по».
        await page.GotoAsync("/admin/org-units");
        var tree = page.GetByRole(AriaRole.Navigation, new() { Name = "Дерево подразделений" });
        await tree.GetByLabel("Поиск подразделения").FillAsync(code);
        await tree.GetByRole(AriaRole.Button).Filter(new() { HasText = closing.Name }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = closing.Name })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Изменить", Exact = true }).ClickAsync();
        await page.Locator("#edit-unit-to").FillAsync("01.01.2026");
        await ScreenshotAsync(page, "org-unit.png");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(page.GetByTestId("unit-summary")).ToContainTextAsync("по 01.01.2026");
        await Expect(page.GetByText("закрыто", new() { Exact = true })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Tab, new() { Name = "История" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Table, new() { Name = "Журнал изменений" })).ToContainTextAsync("2026-01-01");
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
