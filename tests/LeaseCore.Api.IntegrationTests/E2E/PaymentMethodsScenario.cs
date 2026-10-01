using LeaseCore.Parties.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// ORG-16, PRD-8 in the browser (design O1UnitPayment, K9ProductPayment): the administrator gives a new branch its own
/// account instead of the inherited ones, the product owner turns off conversion for the product and checks it on a
/// contract, and the manager sees «Как оплатить» on the contract.
/// </summary>
public sealed class PaymentMethodsScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Branch_gets_its_own_account_product_turns_off_conversion_and_the_contract_shows_how_to_pay()
    {
        var (contract, setup) = await new BillingTests(api).ConcludeAsync();
        using var hq = await api.CreateClientAsync("hq.admin");
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        (await hq.PutJson($"/api/org-units/{units.Single(u => u.Code == "minsk1").Id}/payment", PaymentMethodsTests.Minsk1)).EnsureSuccessStatusCode();
        var code = "e2epay" + TestJson.Unique(6);
        var branch = await hq.PostJson("/api/org-units", new CreateOrgUnitRequest(units.Single(u => u.ParentId == null).Id, code, $"Филиал {code}", new DateOnly(2025, 1, 1)))
            .Read<OrgUnitDto>();

        // Оргструктура: свои способы вместо унаследованных.
        var admin = await browser.SignInAsync(api, "hq.admin");
        await admin.GotoAsync("/admin/org-units");
        await admin.GetByLabel("Поиск подразделения").FillAsync(code);
        var row = admin.GetByRole(AriaRole.Row).Filter(new() { HasText = branch.Name });
        await Expect(row).ToContainTextAsync("наследует");
        await admin.GetByRole(AriaRole.Button, new() { Name = $"Действия с {branch.Name}" }).ClickAsync();
        await admin.GetByRole(AriaRole.Menuitem, new() { Name = "Способы оплаты" }).ClickAsync();
        await Expect(admin.GetByRole(AriaRole.Radio, new() { Name = "Как у вышестоящего" })).ToHaveAttributeAsync("aria-checked", "true");
        await admin.GetByRole(AriaRole.Radio, new() { Name = "Свои способы оплаты" }).ClickAsync();
        await admin.Locator("#pay-recipient").FillAsync("ООО «Демо Лизинг»");
        await admin.Locator("#pay-unp").FillAsync("190000099");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Банковский перевод" }).ClickAsync();
        var added = admin.GetByRole(AriaRole.Group).Last;
        await added.GetByLabel("Счёт (IBAN)").FillAsync("BY48 DEMO 3012 0000 0000 0000 0201");
        await added.GetByLabel("Банк").FillAsync("ОАО «Демо Банк»");
        await added.GetByLabel("БИК").FillAsync("DEMOBY2X");
        await ScreenshotAsync(admin, "unit-payment.png");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(row).ToContainTextAsync("свои");

        // Продукт: без пересчёта, проверка на договоре.
        var owner = await browser.SignInAsync(api, "product.owner");
        await owner.GotoAsync($"/catalog/products/{setup.ProductId}?tab=payment");
        await owner.GetByRole(AriaRole.Checkbox, new() { Name = "Банковский перевод с пересчётом" }).ClickAsync();
        await owner.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await owner.Locator("#check-contract").SelectOptionAsync(contract.Id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var check = owner.GetByRole(AriaRole.List, new() { Name = "Способы на договоре" });
        await Expect(check).ToContainTextAsync("выключен продуктом");
        await Expect(owner.GetByRole(AriaRole.Region, new() { Name = "Как оплатить" })).ToContainTextAsync("Договор в EUR");
        await ScreenshotAsync(owner, "product-payment.png");

        // Договор: «Как оплатить» с переводом в EUR и назначением с номером договора.
        var manager = await browser.SignInAsync(api, "minsk1.manager");
        await manager.GotoAsync($"/contracts/{contract.Id}");
        var howToPay = manager.GetByRole(AriaRole.Region, new() { Name = "Как оплатить" });
        await howToPay.GetByRole(AriaRole.Tab, new() { Name = "Перевод в EUR" }).ClickAsync();
        await Expect(howToPay).ToContainTextAsync("BY05 DEMO 3012 0000 0000 0000 0102");
        await Expect(howToPay).ToContainTextAsync($"Лизинговый платёж по договору {contract.Number}");
        await Expect(howToPay.GetByRole(AriaRole.Tab)).ToHaveCountAsync(2);
        await ScreenshotAsync(manager, "contract-how-to-pay.png");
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
