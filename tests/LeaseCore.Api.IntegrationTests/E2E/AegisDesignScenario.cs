using System.Text.Json.Nodes;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

public sealed class AegisDesignScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Header_register_filters_form_guard_and_configured_winter_theme_use_aegis()
    {
        var page = await browser.SignInAsync(api, "hq.admin");
        await page.GotoAsync("/contracts");

        await Expect(page.GetByRole(AriaRole.Group, new() { Name = "Фильтры договоров" })).ToBeVisibleAsync();
        await Expect(page.Locator("thead input, thead select")).ToHaveCountAsync(0);
        await Expect(page.Locator(".aegis-global-search input")).ToHaveCSSAsync("background-color", "rgba(0, 0, 0, 0)");
        await Expect(page.Locator(".aegis-header .lucide-bell")).ToHaveCSSAsync("color", "rgb(230, 233, 238)");

        var winterTheme = page.Locator("[data-season='winter']");
        var header = page.Locator(".aegis-header");
        await Expect(winterTheme).ToHaveCountAsync(0);
        await Expect(header).ToHaveCSSAsync("height", "48px");
        await page.GetByTestId("user-menu").ClickAsync();
        await Expect(page.GetByRole(AriaRole.Menuitem, new() { Name = "Безопасность учётной записи" })).ToBeVisibleAsync();
        await Expect(page.GetByText("Новогоднее оформление", new() { Exact = true })).ToHaveCountAsync(0);

        await page.RouteAsync("**/config.json", async route =>
        {
            var response = await route.FetchAsync();
            var config = JsonNode.Parse(await response.TextAsync())!.AsObject();
            config["winterThemeEnabled"] = true;
            await route.FulfillAsync(new() { Response = response, Json = config });
        });
        await page.ReloadAsync();
        await Expect(winterTheme).ToBeVisibleAsync();
        await Expect(header.Locator(".winter-garland")).ToBeVisibleAsync();
        await Expect(header).ToHaveCSSAsync("height", "48px");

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
