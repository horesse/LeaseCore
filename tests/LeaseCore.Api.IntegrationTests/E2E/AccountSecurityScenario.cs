using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using LeaseCore.Parties.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

public sealed class AccountSecurityScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Employee_changes_password_and_signs_in_with_a_recovery_code_after_enrolling_totp()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        var unit = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.Code == "minsk1");
        var login = $"security.{TestJson.Unique(8)}";
        var employee = await hq.PostJson("/api/employees", new
        {
            PartyVisibilityTests.NewPerson(out _).Person,
            PersonnelNumber = "S" + TestJson.Unique(8),
            NewAccount = new NewAccountRequest(login, $"{login}@leasecore.local"),
            Position = "Менеджер",
            UnitId = unit.Id,
            From = new DateOnly(2025, 1, 1),
        }).Read<EmployeeDto>();
        await api.ActivateAccountAsync(employee.AccountSubject!);

        var page = await browser.SignInAsync(api, login);
        await page.GetByTestId("user-menu").ClickAsync();
        await page.GetByRole(AriaRole.Link, new() { Name = "Безопасность учётной записи" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Настроить 2FA" })).ToBeVisibleAsync();
        await PasswordResetScenario.ScreenshotAsync(page, "account-security.png");

        const string newPassword = "LeaseCore-Secure-2026";
        await page.GetByRole(AriaRole.Button, new() { Name = "Сменить пароль" }).ClickAsync();
        await EnterPasswordAsync(page, login, ApiFixture.DevPassword);
        await Expect(page.Locator("#password-new")).ToBeVisibleAsync();
        await PasswordResetScenario.ScreenshotAsync(page, "change-password.png");
        await page.Locator("#password-new").FillAsync(newPassword);
        await page.Locator("#password-confirm").FillAsync(newPassword);
        await page.GetByRole(AriaRole.Button, new() { Name = "Подтвердить" }).ClickAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Настроить 2FA" }).ClickAsync();
        await EnterPasswordAsync(page, login, newPassword);
        var qr = page.Locator("#kc-totp-secret-qr-code");
        await Expect(qr).ToBeVisibleAsync();
        await PasswordResetScenario.ScreenshotAsync(page, "two-factor-setup.png", qr);
        await page.Locator("#mode-manual").ClickAsync();
        var secret = await page.Locator("#kc-totp-secret-key").InnerTextAsync();
        await page.Locator("#totp").FillAsync(Totp(secret));
        await page.Locator("#userLabel").FillAsync("Рабочий телефон");
        await page.GetByRole(AriaRole.Button, new() { Name = "Подтвердить" }).ClickAsync();

        var codes = page.Locator("#kc-recovery-codes-list");
        await Expect(codes).ToBeVisibleAsync();
        var recoveryCode = (await codes.Locator("li").First.InnerTextAsync()).Split(':', 2)[1].Trim();
        await PasswordResetScenario.ScreenshotAsync(page, "recovery-codes.png", codes);
        await page.Locator("#kcRecoveryCodesConfirmationCheck").CheckAsync();
        await page.Locator("#saveRecoveryAuthnCodesBtn").ClickAsync();
        await Expect(page.GetByText("Подключён", new() { Exact = true })).ToBeVisibleAsync();
        await PasswordResetScenario.ScreenshotAsync(page, "account-security-enabled.png");

        var freshPage = await browser.NewPageAsync(api);
        await freshPage.GotoAsync("/");
        await EnterPasswordAsync(freshPage, login, newPassword);
        await Expect(freshPage.GetByRole(AriaRole.Heading, new() { Name = "Двухфакторный вход" })).ToBeVisibleAsync();
        await PasswordResetScenario.ScreenshotAsync(freshPage, "two-factor-challenge.png");
        await freshPage.Locator("#try-another-way").ClickAsync();
        await Expect(freshPage.GetByRole(AriaRole.Heading, new() { Name = "Выберите способ подтверждения" })).ToBeVisibleAsync();
        await PasswordResetScenario.ScreenshotAsync(freshPage, "two-factor-method.png");
        await freshPage.GetByRole(AriaRole.Button, new() { NameRegex = new("^Резервный код") }).ClickAsync();
        var recoveryInput = freshPage.Locator("input[name=recoveryCodeInput]");
        await Expect(recoveryInput).ToBeVisibleAsync();
        await PasswordResetScenario.ScreenshotAsync(freshPage, "recovery-code-sign-in.png");
        await recoveryInput.FillAsync(recoveryCode);
        await freshPage.Locator("#kc-login").ClickAsync();
        await Expect(freshPage.GetByTestId("user-menu")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Administrator_can_open_the_directory_settings()
    {
        var page = await browser.SignInAsync(api, "hq.admin");
        await page.SetViewportSizeAsync(1440, 1050);
        await page.GotoAsync("/admin/directory");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Active Directory" })).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Адрес сервера LDAPS")).ToBeVisibleAsync();
        await PasswordResetScenario.ScreenshotAsync(page, "active-directory.png");
    }

    private static async Task EnterPasswordAsync(IPage page, string login, string password)
    {
        var passwordInput = page.Locator("#password");
        await Expect(passwordInput).ToBeVisibleAsync();
        var username = page.Locator("#username");
        if (await username.IsVisibleAsync())
        {
            await username.FillAsync(login);
        }

        await passwordInput.FillAsync(password);
        await page.Keyboard.PressAsync("Enter");
    }

    private static string Totp(string base32)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var key = new List<byte>();
        var buffer = 0;
        var bits = 0;
        foreach (var character in base32.Where(char.IsLetterOrDigit))
        {
            buffer = (buffer << 5) | alphabet.IndexOf(char.ToUpperInvariant(character));
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                key.Add((byte)(buffer >> bits));
            }
        }

        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 30);
        var hash = HMACSHA1.HashData(key.ToArray(), counter);
        var offset = hash[^1] & 15;
        var code = (BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(offset)) & int.MaxValue) % 1_000_000;
        return code.ToString("D6", CultureInfo.InvariantCulture);
    }
}
