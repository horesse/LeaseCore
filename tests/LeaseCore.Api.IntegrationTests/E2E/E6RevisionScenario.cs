using System.Globalization;
using LeaseCore.Contracts.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Acceptance scenario E6 in the browser, the revision half (design «Договор: правка на отдельной странице»): a
/// restructuring agreement is signed on the 40th day of the contract and applies from the 20th. The manager drafts it
/// in versions, compares two of them, rolls back, signs; the schedule is rebuilt from the effective date, and «the
/// contract on day 25» differs from «what we knew on day 25». Re-allocation of the payments (PAY-6) comes on day 12.
/// </summary>
[Collection(nameof(ClockCollection))]
public sealed class E6RevisionScenario(ApiFixture api, Browser browser)
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [Fact]
    public async Task Restructuring_signed_later_applies_from_the_past_and_the_contract_on_a_date_depends_on_what_we_knew()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
        api.Clock.MoveTo(contract.SignedOn.AddDays(40));
        var effectiveFrom = contract.SignedOn.AddDays(20);
        var day = effectiveFrom.AddDays(5);

        var page = await browser.SignInAsync(api, "minsk1.manager");
        await page.GotoAsync($"/contracts/{contract.Id}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Новое допсоглашение" }).ClickAsync();
        await page.GetByRole(AriaRole.Radio, new() { Name = "Изменение графика" }).CheckAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Создать черновик" }).ClickAsync();

        // CTR-3: a restructuring changes the terms; the parties and the items stay locked.
        await Expect(page.GetByTestId("draft-badge")).ToHaveTextAsync("Черновик редакции 2");
        await Expect(page.GetByRole(AriaRole.Region, new() { Name = "Стороны" })).ToContainTextAsync("этот вид допсоглашения не меняет");
        await Expect(page.GetByTestId("save-state")).ToContainTextAsync("Сохранено: версия 1");

        // CTR-4: signed today, effective from the 20th day; CTR-6: every save is a version.
        await page.GetByLabel("Срок, мес.").FillAsync("48");
        await page.GetByLabel("Действует с").FillAsync(effectiveFrom.ToString("dd.MM.yyyy", Invariant));
        await page.GetByLabel("Основание").FillAsync("Письмо клиента о реструктуризации");
        await Expect(page.GetByTestId("retro-note")).ToContainTextAsync($"График пересчитывается с {effectiveFrom:dd.MM.yyyy}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить черновик" }).ClickAsync();
        await Expect(page.GetByTestId("save-state")).ToContainTextAsync("Сохранено: версия 2");
        await Expect(page.GetByTestId("base-diff").GetByTestId("change").Filter(new() { HasText = "Срок, мес." })).ToContainTextAsync("36 → 48");

        await page.GetByLabel("Срок, мес.").FillAsync("60");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить черновик" }).ClickAsync();
        await Expect(page.GetByTestId("save-state")).ToContainTextAsync("Сохранено: версия 3");
        await Expect(page.GetByTestId("versions-diff").GetByTestId("change")).ToHaveTextAsync("Срок, мес.48 → 60");

        // CTR-6: a rollback saves version 2 as version 4.
        await page.GetByRole(AriaRole.Button, new() { Name = "Вернуть версию 2" }).ClickAsync();
        await Expect(page.GetByTestId("save-state")).ToContainTextAsync("Сохранено: версия 4");
        await Expect(page.GetByLabel("Срок, мес.")).ToHaveValueAsync("48");
        await Expect(page.GetByTestId("versions")).ToContainTextAsync("откат к версии 2");
        await page.GetByRole(AriaRole.Button, new() { Name = "Открыть график" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Region, new() { Name = "График редакции" })).ToBeVisibleAsync();
        await ScreenshotAsync(page, "draft.png");

        await page.GetByRole(AriaRole.Button, new() { Name = "Подписать редакцию" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Подписать" }).ClickAsync();

        // The revisions tab: revision 2 is in force, effective before it was signed.
        var revision = page.GetByTestId("revision-2");
        await Expect(revision).ToContainTextAsync("Изменение графика");
        await Expect(revision).ToContainTextAsync("задним числом");
        await Expect(revision).ToContainTextAsync("действует");

        // CTR-5, E6: the contract on day 25 is revision 2; as we knew it on day 25, revision 1.
        await page.GetByLabel("На дату", new() { Exact = true }).FillAsync(day.ToString("dd.MM.yyyy", Invariant));
        await Expect(page.GetByTestId("as-of-revision")).ToHaveTextAsync("редакция 2");
        await Expect(page.GetByTestId("as-of-result")).ToContainTextAsync("48 мес.");
        await page.GetByRole(AriaRole.Switch, new() { Name = "Как мы знали на дату" }).ClickAsync();
        await page.GetByLabel("Знали на", new() { Exact = true }).FillAsync(day.ToString("dd.MM.yyyy", Invariant));
        await Expect(page.GetByTestId("as-of-revision")).ToHaveTextAsync("редакция 1");
        await Expect(page.GetByTestId("as-of-result")).ToContainTextAsync("36 мес.");
        await ScreenshotAsync(page, "revisions.png");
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
