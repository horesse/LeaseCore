using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

public sealed class AegisDesignScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Header_register_filters_form_guard_and_seasonal_choice_use_aegis()
    {
        var page = await browser.SignInAsync(api, "hq.admin");
        await page.GotoAsync("/contracts");

        await Expect(page.GetByRole(AriaRole.Group, new() { Name = "Фильтры договоров" })).ToBeVisibleAsync();
        await Expect(page.Locator("thead input, thead select")).ToHaveCountAsync(0);
        await Expect(page.Locator(".aegis-global-search input")).ToHaveCSSAsync("background-color", "rgba(0, 0, 0, 0)");
        await Expect(page.Locator(".aegis-header .lucide-bell")).ToHaveCSSAsync("color", "rgb(230, 233, 238)");

        await page.GetByTestId("user-menu").ClickAsync();
        await page.GetByRole(AriaRole.Menuitem, new() { Name = "Включить", Exact = true }).ClickAsync();
        await Expect(page.Locator("[data-season='winter']")).ToBeVisibleAsync();
        await page.ReloadAsync();
        await Expect(page.Locator("[data-season='winter']")).ToBeVisibleAsync();
        await page.GetByTestId("user-menu").ClickAsync();
        await page.GetByRole(AriaRole.Menuitem, new() { Name = "Выключить", Exact = true }).ClickAsync();
        await Expect(page.Locator("[data-season='winter']")).ToHaveCountAsync(0);

        await page.GotoAsync("/catalog/products/new");
        var name = page.GetByRole(AriaRole.Textbox, new() { Name = "Наименование" });
        await name.FillAsync("Черновик");
        await page.GetByRole(AriaRole.Link, new() { Name = "Отмена", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Остаться", Exact = true }).ClickAsync();
        await Expect(name).ToHaveValueAsync("Черновик");
        await page.GetByRole(AriaRole.Link, new() { Name = "Отмена", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Уйти", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Продукты", Exact = true })).ToBeVisibleAsync();
    }
}
