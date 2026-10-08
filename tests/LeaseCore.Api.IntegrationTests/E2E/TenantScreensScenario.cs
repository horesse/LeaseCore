using LeaseCore.Api.IntegrationTests.E2E;
using LeaseCore.Infrastructure.Tenancy;
using LeaseCore.SharedKernel.Tenancy;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// The screens of a company that is not simply working (design row «Основное приложение · арендатор недоступен»), in the
/// browser: they are a part of <see cref="TenantStatusTests"/>, which owns lida's state. The SPA's address is localhost,
/// the company comes in the X-Tenant header of its API requests, as a host would name it.
/// </summary>
public sealed partial class TenantStatusTests
{
    [Fact]
    public async Task An_address_of_no_company_shows_X4_without_the_login_page()
    {
        var page = await browser.NewPageAsync(api);
        await InCompanyAsync(page, "nowhere");

        await page.GotoAsync("/");

        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Такого адреса нет" })).ToBeVisibleAsync();
        await Expect(page.GetByText("код TENANT_NOT_FOUND")).ToBeVisibleAsync();
        await ScreenshotAsync(page, "x4-not-found.png");
    }

    [Fact]
    public async Task A_closed_company_shows_X1_and_one_being_prepared_shows_X5_until_it_is_ready()
    {
        var page = await browser.NewPageAsync(api);
        await InCompanyAsync(page, ApiFixture.LidaTenant);

        using (Set(new TenantState(TenantStatus.Disabled, "Не оплачена подписка", DateTimeOffset.Parse("2026-10-08T09:00:00+03:00", System.Globalization.CultureInfo.InvariantCulture), new DateOnly(2027, 1, 6))))
        {
            await page.GotoAsync("/");
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Доступ к LeaseCore закрыт" })).ToBeVisibleAsync();
            await Expect(page.GetByText("Данные не удалены и хранятся до 06.01.2027.", new() { Exact = false })).ToBeVisibleAsync();
            await Expect(page.GetByText("Не оплачена подписка")).ToBeVisibleAsync();
            await ScreenshotAsync(page, "x1-disabled.png");
        }

        using (Set(new TenantState(TenantStatus.Provisioning)))
        {
            await page.GotoAsync("/");
            await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Готовим ваш LeaseCore" })).ToBeVisibleAsync();
            await ScreenshotAsync(page, "x5-provisioning.png");
            Catalog.SetState(ApiFixture.LidaTenant, TenantState.Working);

            // The page asks again on its own and goes on to the login page once the company is ready.
            await page.WaitForURLAsync(url => url.StartsWith(api.Authority, StringComparison.Ordinal), new() { Timeout = 20_000 });
        }
    }

    [Fact]
    public async Task A_suspended_company_reads_only_and_an_unbought_function_offers_itself()
    {
        var page = await browser.NewPageAsync(api);
        await InCompanyAsync(page, ApiFixture.LidaTenant);
        using var state = Set(new TenantState(TenantStatus.Suspended, "Счёт за сентябрь не оплачен", Features: new HashSet<string>([Features.Informing])));

        await SignInAsync(page, "hq.admin");
        await page.GotoAsync("/admin/org-units");

        await Expect(page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Работа приостановлена, доступен только просмотр." })).ToBeVisibleAsync();
        await Expect(page.GetByTitle("Только просмотр")).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Оргструктура не подключена" })).ToBeVisibleAsync();
        await ScreenshotAsync(page, "x3-x7-read-only-feature-off.png");
    }

    /// <summary>The company of every API request of the page, as the host would name it.</summary>
    private static Task InCompanyAsync(IPage page, string tenantId) =>
        page.RouteAsync("**/api/**", route => route.ContinueAsync(new()
        {
            Headers = new Dictionary<string, string>(route.Request.Headers) { [TenancySettings.HeaderName] = tenantId },
        }));

    /// <summary>The login of <see cref="Browser.SignInAsync"/> on a page that already routes its requests to a company.</summary>
    private async Task SignInAsync(IPage page, string userName)
    {
        await page.GotoAsync("/");
        await page.WaitForURLAsync(url => url.StartsWith(api.Authority, StringComparison.Ordinal));
        await page.Locator("#username").FillAsync(userName);
        await page.Locator("#password").FillAsync(ApiFixture.DevPassword);
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForURLAsync(url => url.StartsWith(api.WebAddress, StringComparison.Ordinal) && !url.Contains("code=", StringComparison.Ordinal));
        await Expect(page.GetByTestId("user-menu")).ToBeVisibleAsync();
    }

    private static async Task ScreenshotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("LEASECORE_SCREENSHOTS") is { Length: > 0 } folder)
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, name), FullPage = true });
        }
    }
}
