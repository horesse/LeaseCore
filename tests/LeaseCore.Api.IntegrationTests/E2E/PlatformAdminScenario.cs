extern alias platform;

using Microsoft.Playwright;
using platform::LeaseCore.Platform.Api.Endpoints;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// The platform's admin SPA (docs/platform.md) in the browser: the tenant manager creates a company (T9), watches it
/// being prepared, buys it a function (W8) and suspends it (W4); finance changes a plan (B2) and creates no companies;
/// support changes a PostgreSQL setting of a cluster (C2, «Параметры»).
/// </summary>
public sealed class PlatformAdminScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Tenant_manager_creates_a_company_buys_it_a_function_and_suspends_it()
    {
        var code = $"e{Guid.NewGuid():N}"[..12];
        var page = await browser.SignInPlatformAsync(api, "tenants.manager");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Обзор платформы" })).ToBeVisibleAsync();
        await Expect(page.GetByText("Активные арендаторы")).ToBeVisibleAsync();
        await ScreenshotAsync(page, "t1-overview.png");

        // T9: the company, its address, the plan and the first administrator.
        await page.GetByRole(AriaRole.Banner).GetByRole(AriaRole.Link, new() { Name = "Арендатор" }).ClickAsync();
        await page.Locator("#name").FillAsync($"Лизинг {code}");
        await page.Locator("#code").FillAsync(code);
        await page.GetByRole(AriaRole.Radio, new() { Name = "Старт" }).ClickAsync();
        await page.Locator("#last-name").FillAsync("Ковалёв");
        await page.Locator("#first-name").FillAsync("Игорь");
        await page.Locator("#email").FillAsync($"{code}.admin@leasecore.local");
        await ScreenshotAsync(page, "t9-new-tenant.png");
        await page.GetByRole(AriaRole.Button, new() { Name = "Создать и подготовить" }).ClickAsync();

        // The card follows the saga until the company works; LeaseCore runs a fresh database through every migration.
        await page.WaitForURLAsync(url => url.Contains($"/tenants/{code}", StringComparison.Ordinal));
        await Expect(page.Locator("[data-status='Trial']")).ToBeVisibleAsync(new() { Timeout = 120_000 });
        await Expect(page.Locator("li[data-state='done']")).ToHaveCountAsync(3);
        await ScreenshotAsync(page, "t3-provisioning.png");

        // W8: the org structure bought on top of «Старт».
        var tabs = page.GetByRole(AriaRole.Navigation, new() { Name = "Разделы арендатора" });
        await tabs.GetByRole(AriaRole.Link, new() { Name = "Функции" }).ClickAsync();
        var orgStructure = page.Locator("tr[data-feature='org-structure']");
        await orgStructure.GetByRole(AriaRole.Button, new() { Name = "Подключить" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Подключить" }).ClickAsync();
        await Expect(orgStructure).ToContainTextAsync("Докуплена");
        await ScreenshotAsync(page, "t3-features.png");

        // W4: suspended for a reason its staff will read.
        await page.GetByRole(AriaRole.Button, new() { Name = "Ещё действия" }).ClickAsync();
        await page.GetByRole(AriaRole.Menuitem, new() { Name = "Приостановить" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Неоплата" }).ClickAsync();
        await ScreenshotAsync(page, "w4-suspend.png");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Приостановить" }).ClickAsync();
        await Expect(page.Locator("[data-status='Suspended']")).ToBeVisibleAsync();
        await Expect(page.GetByText("Причина: Неоплата")).ToBeVisibleAsync();

        await tabs.GetByRole(AriaRole.Link, new() { Name = "Журнал" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Cell, new() { Name = "Сменил статус" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Cell, new() { Name = "Изменил функции" })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Finance_changes_the_price_of_a_function_and_creates_no_companies()
    {
        var price = 400 + Random.Shared.Next(1, 99);
        var page = await browser.SignInPlatformAsync(api, "finance.officer");
        await Expect(page.GetByRole(AriaRole.Banner).GetByRole(AriaRole.Link, new() { Name = "Арендатор" })).ToHaveCountAsync(0);

        // B1 → B2: the add-on price of analytics in «Бизнес».
        var menu = page.GetByRole(AriaRole.Navigation, new() { Name = "Разделы платформы" });
        await menu.GetByRole(AriaRole.Link, new() { Name = "Тарифы" }).ClickAsync();
        await ScreenshotAsync(page, "b1-plans.png");
        await page.GetByRole(AriaRole.Link, new() { Name = "Бизнес" }).First.ClickAsync();
        await page.GetByLabel("Аналитика: цена докупки").FillAsync(price.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить тариф" }).ClickAsync();
        await Expect(page.GetByText("Тариф «Бизнес» сохранён")).ToBeVisibleAsync();

        using var platform = await api.CreatePlatformClientAsync("finance.officer");
        var plans = await platform.GetJson<List<PlanDto>>("/api/plans");
        Assert.Equal(price, plans.Single(p => p.Code == "business").Features.Single(f => f.Feature == "analytics").AddOnPrice);

        await menu.GetByRole(AriaRole.Link, new() { Name = "Функции" }).ClickAsync();
        await Expect(page.Locator("tr[data-feature='analytics']")).ToContainTextAsync($"{price},00");
        await ScreenshotAsync(page, "f1-features.png");
    }

    [Fact]
    public async Task Support_reads_the_recommendations_of_a_cluster_and_changes_a_setting()
    {
        var page = await browser.SignInPlatformAsync(api, "support.engineer");
        await page.GotoAsync(new Uri(new Uri(page.Url), $"/clusters/{ApiFixture.SecondCluster}?tab=settings").ToString());

        // C2 «Параметры»: what to change first, then the settings of the server by group.
        var advice = page.GetByRole(AriaRole.Region, new() { Name = "Рекомендации" });
        await Expect(advice.Locator("[data-advice='statements']")).ToBeVisibleAsync();
        var workMem = page.Locator("tr[data-setting='work_mem']");
        await Expect(workMem).ToContainTextAsync("4 MB");
        await ScreenshotAsync(page, "c2-settings.png");

        await workMem.GetByRole(AriaRole.Button, new() { Name = "Изменить work_mem" }).ClickAsync();
        await page.Locator("#setting-value").FillAsync("8MB");
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(workMem).ToContainTextAsync("8 MB");

        // Back to the server's default: the test's server is the next tests' too.
        await workMem.GetByRole(AriaRole.Button, new() { Name = "Изменить work_mem" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Сбросить к умолчанию" }).ClickAsync();
        await Expect(workMem).ToContainTextAsync("4 MB");
    }

    private static async Task ScreenshotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("LEASECORE_SCREENSHOTS") is { Length: > 0 } folder)
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, "platform-" + name), FullPage = true });
        }
    }
}
