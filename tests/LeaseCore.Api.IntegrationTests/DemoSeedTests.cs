using System.Net;
using LeaseCore.Api.IntegrationTests.E2E;
using LeaseCore.Contracts.Payments;
using LeaseCore.DemoSeed;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Parties.Endpoints.Access;
using LeaseCore.Products.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using ContractPage = LeaseCore.Contracts.Endpoints.PagedResult<LeaseCore.Contracts.Endpoints.ContractListItem>;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Day 13 demo seed: it fills the stand through the API as the scenario users would, and only once.</summary>
public sealed class DemoSeedTests(ApiFixture api, Browser browser)
{
    // The tests share the same seeded stand regardless of execution order.
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static bool? _firstRun;

    private async Task<bool> SeedOnceAsync(DemoSeeder seeder)
    {
        await Gate.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            return _firstRun ??= await seeder.RunAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    [Fact]
    public async Task Demo_seed_fills_the_stand_once_with_contracts_in_both_branches()
    {
        var seeder = new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null);

        var first = await SeedOnceAsync(seeder);
        var second = await seeder.RunAsync(TestContext.Current.CancellationToken);

        using var minsk = await api.CreateClientAsync("minsk1.manager");
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        using var partner = await api.CreateClientAsync("agent.partner");
        var mine = await minsk.GetJson<ContractPage>("/api/contracts?number=AGRO-");
        var theirs = await gomel.GetJson<ContractPage>("/api/contracts?number=AGRO-");
        var alfa = Assert.Single(mine.Items);
        var history = await minsk.GetJson<List<AuditEntryDto>>($"/api/contracts/{alfa.Id}/audit");
        var gomelPayment = await gomel.GetJson<ContractPaymentMethods>($"/api/contracts/{theirs.Items[0].Id}/payment-methods");

        Assert.True(first);
        Assert.False(second);
        Assert.Contains("Альфа Агро", alfa.ClientName, StringComparison.Ordinal);
        Assert.Contains("Гомельагро", Assert.Single(theirs.Items).ClientName, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await partner.GetAsync($"/api/contracts/{alfa.Id}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Contains(history, e => e.Entity == "contracts.Contract" && e.UserName == "Менеджер Минск-1");
        // ORG-16: Гомель-1 has no settings of its own and takes the region's.
        Assert.Equal(("Гомельский регион", 3), (gomelPayment.SourceUnitName, gomelPayment.Methods.Count(m => m.Excluded is null)));
    }

    [Fact]
    public async Task Demo_seed_adds_the_formula_products_with_versions_and_a_contract_each()
    {
        await SeedOnceAsync(new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null));

        using var admin = await api.CreateClientAsync("hq.admin");
        using var minsk = await api.CreateClientAsync("minsk1.manager");
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        var products = await admin.GetJson<List<ProductDto>>("/api/products");
        var auto = products.Single(p => p.Code == DemoSeeder.AutoProductCode);
        var versions = await admin.GetJson<List<ProductVersionDto>>($"/api/products/{auto.Id}/versions");
        var cars = await minsk.GetJson<ContractPage>("/api/contracts?number=AUTO-");
        var trucks = await minsk.GetJson<ContractPage>("/api/contracts?number=TRK-");
        var equipment = await gomel.GetJson<ContractPage>("/api/contracts?number=EQ-");

        Assert.All(DemoSeeder.ProductCodes, code => Assert.Contains(products, p => p.Code == code));
        Assert.Equal(2, auto.ActiveVersion);
        Assert.Equal(3, versions.Count);
        Assert.Contains("Петрова", Assert.Single(cars.Items).ClientName, StringComparison.Ordinal);
        Assert.Contains("Транзит Логистик", Assert.Single(trucks.Items).ClientName, StringComparison.Ordinal);
        Assert.Contains("Медтехника Гомель", Assert.Single(equipment.Items).ClientName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Demo_policy_can_be_replaced_by_a_draft_that_only_becomes_public_after_publication()
    {
        const string settingsPath = "/api/access/privacy-policy";
        const string publicPath = "/privacy.html";
        const string operatorName = "ООО «Пример <Лизинг>»";
        const string edition = "2.0-demo";
        var ct = TestContext.Current.CancellationToken;
        var seeder = new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null);
        await SeedOnceAsync(seeder);

        using var anonymous = await api.CreateClientAsync();
        using var admin = await api.CreateClientAsync("hq.admin");
        using var employee = await api.CreateClientAsync("minsk1.manager");
        var demo = await admin.GetJson<PrivacyPolicySettings>(settingsPath);
        Assert.Equal("1.0-demo", demo.PublishedEdition);
        Assert.Contains("1.0-demo", await anonymous.GetStringAsync(publicPath, ct));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(settingsPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PutJson(settingsPath, new SavePrivacyPolicyDraft(demo.Revision, demo.Draft))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PostJson($"{settingsPath}/publish", new PublishPrivacyPolicy(demo.Revision))).StatusCode);

        var page = await browser.SignInAsync(api, "hq.admin");
        await page.SetViewportSizeAsync(1440, 1100);
        await page.GotoAsync("/admin");
        await page.GetByRole(AriaRole.Link, new() { Name = "Политика конфиденциальности" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Политика конфиденциальности" })).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Номер редакции")).ToHaveValueAsync("1.0-demo");
        await PasswordResetScenario.ScreenshotAsync(page, "privacy-settings.png");
        var demoPage = await browser.NewPageAsync(api);
        await demoPage.GotoAsync(publicPath);
        await Expect(demoPage.GetByText("Редакция 1.0-demo", new() { Exact = false })).ToBeVisibleAsync();
        await PasswordResetScenario.ScreenshotAsync(demoPage, "privacy-published.png");
        await page.GetByLabel("Номер редакции").FillAsync(edition);
        await page.GetByLabel("Дата вступления в силу").FillAsync("2026-12-06");
        await page.GetByLabel("Наименование оператора").FillAsync(operatorName);
        await page.GetByLabel("Место нахождения").FillAsync("Республика Беларусь, г. Минск · учебный адрес");
        await page.GetByLabel("Контакт для обращений").FillAsync("privacy@example.invalid");
        await page.GetByLabel("Правовые основания").FillAsync("Учебная редакция для демонстрационных данных.");
        await page.GetByLabel("Сроки хранения").FillAsync("До сброса демонстрационного стенда.");
        await page.GetByLabel("Получатели и уполномоченные лица").FillAsync("Пользователи учебного стенда в пределах своих ролей.");
        await page.GetByLabel("Места размещения и трансграничная передача").FillAsync("Хранилища демонстрационного стенда.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить черновик" }).ClickAsync();
        await Expect(page.GetByText("Черновик сохранён.")).ToBeVisibleAsync();
        Assert.DoesNotContain(edition, await anonymous.GetStringAsync(publicPath, ct));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutJson(settingsPath, new SavePrivacyPolicyDraft(demo.Revision, demo.Draft))).StatusCode);

        await page.GetByRole(AriaRole.Button, new() { Name = "Опубликовать", Exact = true }).ClickAsync();
        await Expect(page.GetByText($"Редакция {edition} опубликована.")).ToBeVisibleAsync();
        var publicHtml = await anonymous.GetStringAsync(publicPath, ct);
        Assert.Contains(WebUtility.HtmlEncode(operatorName), publicHtml);
        Assert.DoesNotContain("<Лизинг>", publicHtml);
        Assert.DoesNotContain("class=\"notice\"", publicHtml);

        var login = await browser.NewPageAsync(api);
        await login.GotoAsync("/");
        var notice = await login.RunAndWaitForPopupAsync(() => login.GetByRole(AriaRole.Link, new() { Name = "Политика конфиденциальности" }).ClickAsync());
        await Expect(notice.GetByText(operatorName, new() { Exact = true })).ToBeVisibleAsync();
        Assert.False(await seeder.RunAsync(ct));
        Assert.Equal(edition, (await admin.GetJson<PrivacyPolicySettings>(settingsPath)).PublishedEdition);
    }
}
