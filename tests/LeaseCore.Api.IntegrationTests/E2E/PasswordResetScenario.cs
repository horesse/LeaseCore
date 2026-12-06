using System.Net.Http.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LeaseCore.Parties.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// A new employee lost the temporary password: «Забыли пароль?» on the login page mails a one-time link through the realm's
/// SMTP server (Mailpit), the link opens the new-password page, and the employee signs in with the new password.
/// </summary>
public sealed partial class PasswordResetScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Employee_resets_the_password_by_a_link_from_the_letter_and_signs_in()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var minsk1 = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.Code == "minsk1");
        var login = "reset." + TestJson.Unique(8);
        var email = $"{login}@leasecore.local";
        (await hq.PostJson("/api/employees", new
        {
            PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = "R" + TestJson.Unique(8),
            NewAccount = new NewAccountRequest(login, email),
            Position = "Менеджер",
            UnitId = minsk1.Id,
            From = new DateOnly(2025, 1, 1),
        })).EnsureSuccessStatusCode();
        var page = await browser.NewPageAsync(api);

        // Ссылка на восстановление со страницы входа.
        await page.GotoAsync("/");
        await page.WaitForURLAsync(url => url.StartsWith(api.Authority, StringComparison.Ordinal));
        var languages = page.GetByRole(AriaRole.Navigation, new() { Name = "Язык входа" });
        await languages.GetByRole(AriaRole.Link, new() { Name = "EN", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Sign in to LeaseCore", Exact = true })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Sign-in language" }).GetByRole(AriaRole.Link, new() { Name = "RU", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Вход в LeaseCore", Exact = true })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Checkbox, new() { Name = "Запомнить логин" })).Not.ToBeCheckedAsync();
        var footer = page.GetByRole(AriaRole.Contentinfo, new() { Name = "Информация о LeaseCore" });
        using var web = await api.CreateClientAsync();
        var config = await web.GetFromJsonAsync<JsonObject>("/config.json", TestContext.Current.CancellationToken);
        await Expect(footer.GetByText($"Версия {(string?)config!["version"]}", new() { Exact = true })).ToBeVisibleAsync();
        if (ApiFixture.BuildVersion.Split('+', 2) is [_, var build])
        {
            await Expect(footer.GetByTitle(build, new() { Exact = true })).ToHaveTextAsync($"Сборка {build[..Math.Min(7, build.Length)]}");
        }

        await Expect(footer.GetByRole(AriaRole.Link, new() { Name = "Сведения об операторе" })).ToHaveAttributeAsync("href", new Regex(@"/privacy\.html#operator$"));
        await Expect(footer.GetByRole(AriaRole.Link, new() { Name = "Служба поддержки" })).ToHaveAttributeAsync("href", $"mailto:{ApiFixture.SupportEmail}");
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Политика конфиденциальности" })).ToBeVisibleAsync();
        var privacy = await page.RunAndWaitForPopupAsync(() => page.GetByRole(AriaRole.Link, new() { Name = "Политика конфиденциальности" }).ClickAsync());
        await Expect(privacy.GetByRole(AriaRole.Heading, new() { Name = "Политика обработки персональных данных" })).ToBeVisibleAsync();
        await ScreenshotAsync(privacy, "privacy.png");
        await privacy.CloseAsync();
        await ScreenshotAsync(page, "sign-in.png");
        await page.GetByRole(AriaRole.Link, new() { Name = "Забыли пароль?" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Восстановление пароля" })).ToBeVisibleAsync();
        await page.Locator("#username").FillAsync(email);
        await ScreenshotAsync(page, "reset.png");
        await page.GetByRole(AriaRole.Button, new() { Name = "Отправить ссылку" }).ClickAsync();
        await Expect(page.GetByText("Если такая учётная запись есть, на её почту ушло письмо со ссылкой.")).ToBeVisibleAsync();

        // Письмо в Mailpit: оформленное темой, со ссылкой на новый пароль.
        var letter = await LetterToAsync(email);
        Assert.Equal("Восстановление пароля в LeaseCore", (string?)letter["Subject"]);
        Assert.Contains("Задать новый пароль", (string?)letter["HTML"]);
        var link = System.Net.WebUtility.HtmlDecode(ResetLink().Match((string)letter["HTML"]!).Groups["link"].Value);
        await page.GotoAsync(link);

        // Ссылка сбрасывает пароль, а для доступа нужно заново пройти вход.
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Новый пароль" })).ToBeVisibleAsync();
        await page.Locator("#password-new").FillAsync(NewPassword);
        await page.Locator("#password-confirm").FillAsync(NewPassword);
        await ScreenshotAsync(page, "new-password.png");
        await page.GetByRole(AriaRole.Button, new() { Name = "Подтвердить" }).ClickAsync();
        await Expect(page.Locator("#kc-passwd-update-form")).ToBeHiddenAsync();
        await page.GotoAsync(api.WebAddress);
        await Expect(page.Locator("#password")).ToBeVisibleAsync();
        await page.Locator("#username").FillAsync(login);
        await page.Locator("#password").FillAsync(NewPassword);
        await page.Keyboard.PressAsync("Enter");
        await page.WaitForURLAsync(url => url.StartsWith(api.WebAddress, StringComparison.Ordinal) && !url.Contains("code=", StringComparison.Ordinal));
        await Expect(page.GetByTestId("user-menu")).ToBeVisibleAsync();
    }

    private const string NewPassword = "Reset-pass-2026";

    [GeneratedRegex("href=\"(?<link>[^\"]+/login-actions/action-token\\?[^\"]+)\"")]
    private static partial Regex ResetLink();

    private async Task<JsonNode> LetterToAsync(string email)
    {
        using var http = new HttpClient { BaseAddress = api.MailpitAddress };
        var found = await Eventually.Async(
            async () => JsonNode.Parse(await http.GetStringAsync($"api/v1/search?query=to:{Uri.EscapeDataString(email)}", TestContext.Current.CancellationToken))!,
            r => r["messages"]!.AsArray().Count > 0);
        var id = (string)found["messages"]![0]!["ID"]!;
        return (await http.GetFromJsonAsync<JsonNode>($"api/v1/message/{id}", TestContext.Current.CancellationToken))!;
    }

    internal static async Task ScreenshotAsync(IPage page, string name, params ILocator[] mask)
    {
        if (Environment.GetEnvironmentVariable("LEASECORE_SCREENSHOTS") is { Length: > 0 } folder)
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, name), FullPage = true, Mask = mask, MaskColor = "#d9dfe8" });
        }
    }
}
