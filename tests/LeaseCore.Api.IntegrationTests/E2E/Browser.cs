using LeaseCore.Api.IntegrationTests.E2E;
using Microsoft.Playwright;

[assembly: AssemblyFixture(typeof(Browser))]

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// One headless Chromium for the Playwright scenarios, started on first use so API-only runs never need it.
/// CI installs it with <c>playwright.ps1 install chromium</c>; locally <c>LEASECORE_E2E_CHROMIUM</c> can point at
/// an already installed Chromium instead.
/// </summary>
public sealed class Browser : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    /// <summary>A fresh desktop-sized page signed in to the SPA as <paramref name="userName"/> through the Keycloak login form.</summary>
    public async Task<IPage> SignInAsync(ApiFixture api, string userName)
    {
        var page = await NewPageAsync(api);

        await page.GotoAsync("/");
        await page.WaitForURLAsync(url => url.StartsWith(api.Authority, StringComparison.Ordinal));
        await page.Locator("#username").FillAsync(userName);
        await page.Locator("#password").FillAsync(ApiFixture.DevPassword);
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForURLAsync(url => url.StartsWith(api.WebAddress, StringComparison.Ordinal) && !url.Contains("code=", StringComparison.Ordinal));
        // The shell waits for /api/me, whose first call after sign-in checks access in OpenFGA: slow on a busy CI runner.
        await Assertions.Expect(page.GetByTestId("user-menu")).ToBeVisibleAsync(new() { Timeout = 20_000 });
        return page;
    }

    /// <summary>A fresh desktop-sized page of the SPA's origin (the back-office unless another is given) that is not signed in yet.</summary>
    public async Task<IPage> NewPageAsync(ApiFixture api, string? origin = null)
    {
        var browser = await GetAsync();
        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = origin ?? api.WebAddress,
            Locale = "ru-RU",

            // The users work in the company's zone: the SPA's «today» is the API's (BusinessTimeProvider).
            TimezoneId = LeaseCore.Infrastructure.Time.BusinessTimeProvider.DefaultTimeZone,
            ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
        });
        context.SetDefaultTimeout(15_000);
        // An answer that does not match openapi.json fails the request, as in development (src/api/client.ts).
        await context.AddInitScriptAsync("globalThis.leaseCoreStrictAnswers = true;");
        return await context.NewPageAsync();
    }

    private async Task<IBrowser> GetAsync()
    {
        await _lock.WaitAsync();
        try
        {
            if (_browser is null)
            {
                _playwright = await Playwright.CreateAsync();
                var executable = Environment.GetEnvironmentVariable("LEASECORE_E2E_CHROMIUM");
                _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
                {
                    ExecutablePath = string.IsNullOrEmpty(executable) ? null : executable,
                });
            }

            return _browser;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_browser is not null)
        {
            await _browser.DisposeAsync();
        }

        _playwright?.Dispose();
        _lock.Dispose();
    }
}

internal static class DropdownChoice
{
    internal static async Task ChooseAsync(this ILocator control, string value, bool byLabel = false)
    {
        if (await control.EvaluateAsync<bool>("element => element.tagName === 'SELECT'"))
        {
            await control.SelectOptionAsync(byLabel ? new SelectOptionValue { Label = value } : new SelectOptionValue { Value = value });
            return;
        }

        await control.ScrollIntoViewIfNeededAsync();
        await control.PressAsync("ArrowDown");
        var listId = await control.GetAttributeAsync("aria-controls")
            ?? throw new InvalidOperationException("The select has no accessible listbox.");
        var list = control.Page.Locator($"[id={System.Text.Json.JsonSerializer.Serialize(listId)}]");
        var option = byLabel
            ? list.GetByRole(AriaRole.Option, new() { Name = value, Exact = true })
            : list.GetByRole(AriaRole.Option).Filter(new()
            {
                Has = control.Page.Locator($"[data-option-value={System.Text.Json.JsonSerializer.Serialize(value)}]"),
            });
        if (await option.GetAttributeAsync("aria-selected") == "true")
        {
            await control.PressAsync("Escape");
            return;
        }

        await option.ClickAsync();
    }
}
