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
        var browser = await GetAsync();
        var context = await browser.NewContextAsync(new BrowserNewContextOptions
        {
            BaseURL = api.WebAddress,
            Locale = "ru-RU",
            ViewportSize = new ViewportSize { Width = 1440, Height = 900 },
        });
        context.SetDefaultTimeout(15_000);
        var page = await context.NewPageAsync();

        await page.GotoAsync("/");
        await page.WaitForURLAsync(url => url.StartsWith(api.Authority, StringComparison.Ordinal));
        await page.Locator("#username").FillAsync(userName);
        await page.Locator("#password").FillAsync(ApiFixture.DevPassword);
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForURLAsync(url => url.StartsWith(api.WebAddress, StringComparison.Ordinal) && !url.Contains("code=", StringComparison.Ordinal));
        await Assertions.Expect(page.GetByTestId("user-menu")).ToBeVisibleAsync();
        return page;
    }

    /// <summary>A context of its own on the shared Chromium, for a scenario that needs other options (the demo video records one).</summary>
    public async Task<IBrowserContext> NewContextAsync(BrowserNewContextOptions options) => await (await GetAsync()).NewContextAsync(options);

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
