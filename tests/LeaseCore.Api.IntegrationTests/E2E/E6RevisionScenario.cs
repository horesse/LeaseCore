using System.Globalization;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Billing.Payments;
using LeaseCore.Contracts.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Acceptance scenario E6 in the browser (design «Договор: правка на отдельной странице»): the client pays the advance
/// and lease payment 1; ten days after payment 1 a restructuring agreement is signed that applies from the day before
/// it. The manager drafts it in versions, compares two of them, rolls back, signs; the schedule is rebuilt from the
/// effective date, the charges from it are replaced and the payments re-allocated (PAY-6): the old payment 1 now
/// overpays the new one. «The contract on a date» differs from «what we knew on that date», and so does the account.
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

        // The advance and the commission are paid when due, lease payment 1 in full on its date.
        using var accountant = await api.CreateClientAsync("accountant");
        var billing = new BillingTests(api);
        var opened = await BillingTests.AccountAsync(accountant, contract.Id);
        var first = opened.Charges.Where(c => c.Kind == ChargeKind.Lease).MinBy(c => c.DueDate)!;
        var atSigning = opened.Charges.Where(c => c.Kind != ChargeKind.Lease && c.DueDate < first.DueDate).ToList();
        api.Clock.MoveTo(first.DueDate);
        await billing.SetRateAsync(atSigning.Max(c => c.DueDate));
        await billing.SetRateAsync(first.DueDate);
        (await accountant.PostJson("/api/payments", new ManualPayment(contract.Id, atSigning.Max(c => c.DueDate), atSigning.Sum(c => c.Amount), "EUR", "Клиент", null, null, null)))
            .EnsureSuccessStatusCode();
        var paid = await accountant.PostJson("/api/payments", new ManualPayment(contract.Id, first.DueDate, first.Amount, "EUR", "Клиент", null, null, null))
            .Read<PaymentRow>();

        // Signed ten days after payment 1, in force from the day before it.
        api.Clock.MoveTo(first.DueDate.AddDays(10));
        var effectiveFrom = first.DueDate.AddDays(-1);
        var day = first.DueDate.AddDays(2);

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

        // CTR-5, E6: the contract on the day after payment 1 is revision 2; as we knew it that day, revision 1.
        await page.GetByLabel("На дату", new() { Exact = true }).FillAsync(day.ToString("dd.MM.yyyy", Invariant));
        await Expect(page.GetByTestId("as-of-revision")).ToHaveTextAsync("редакция 2");
        await Expect(page.GetByTestId("as-of-result")).ToContainTextAsync("48 мес.");
        await page.GetByRole(AriaRole.Switch, new() { Name = "Как мы знали на дату" }).ClickAsync();
        await page.GetByLabel("Знали на", new() { Exact = true }).FillAsync(day.ToString("dd.MM.yyyy", Invariant));
        await Expect(page.GetByTestId("as-of-revision")).ToHaveTextAsync("редакция 1");
        await Expect(page.GetByTestId("as-of-result")).ToContainTextAsync("36 мес.");
        await ScreenshotAsync(page, "revisions.png");

        // CTR-9: on the timeline revision 2 reaches back over the dates it rewrote; below it, what we knew before.
        var timeline = page.GetByTestId("revision-timeline");
        await Expect(timeline.Locator("tbody tr")).ToHaveCountAsync(2);
        await Expect(timeline.Locator("tbody tr").First.Locator("button").Last).ToHaveTextAsync("Редакция 2");
        await Expect(timeline.Locator("tbody tr").Last.Locator("button").Last).ToHaveTextAsync("Редакция 1");
        await timeline.Locator("tbody tr").Last.Locator("button").Last.ClickAsync();
        await Expect(page.GetByTestId("as-of-revision")).ToHaveTextAsync("редакция 1");
        await Expect(page.GetByLabel("На дату", new() { Exact = true })).ToHaveValueAsync(effectiveFrom.ToString("dd.MM.yyyy", Invariant));
        await timeline.ScrollIntoViewIfNeededAsync();
        await ScreenshotAsync(page, "timeline.png");

        // PAY-6: Billing replaces the charges from the effective date and re-allocates through the outbox.
        var account = await Eventually.Async(() => accountant.GetJson<AccountView>($"/api/billing/contracts/{contract.Id}"), a => a.Replays.Count > 0);
        var newFirst = account.Charges.Single(c => c.Kind == ChargeKind.Lease && c.Number == first.Number);
        var over = first.Amount - newFirst.Amount;
        Assert.True(over > 0);

        await page.GotoAsync($"/contracts/{contract.Id}?tab=payments");
        var replay = page.GetByTestId("replay");
        await Expect(replay).ToHaveCountAsync(1);
        await Expect(replay.GetByTestId("replay-cause")).ToHaveTextAsync("Допсоглашение задним числом: редакция 2");
        await Expect(replay).ToContainTextAsync(effectiveFrom.ToString("dd.MM.yyyy", Invariant));
        await Expect(replay.GetByTestId("replay-changes")).ToContainTextAsync($"сторнировано 1 на {Money(first.Amount)}, заново 1 на {Money(newFirst.Amount)}");
        await Expect(replay.GetByTestId("replay-advance")).ToHaveTextAsync($"0,00 → {Money(over)}");

        // The old payment 1 closes the new, smaller one; the rest lies on the account as an advance.
        var payment = page.GetByTestId("account-payment").Filter(new() { HasText = Money(first.Amount) });
        await Expect(payment.GetByTestId("payment-kind")).ToHaveTextAsync("Переплата");
        await payment.GetByTestId("payment-toggle").ClickAsync();
        await Expect(payment.GetByTestId("allocation-line").First).ToContainTextAsync($"Платёж № {first.Number} от {first.DueDate:dd.MM.yyyy}");
        await Expect(payment.GetByTestId("allocation-line").First).ToContainTextAsync(Money(newFirst.Amount));
        await Expect(page.GetByTestId("balance-advance").GetByTestId("amount")).ToHaveTextAsync(Money(over));
        await page.GetByRole(AriaRole.Button, new() { Name = "Аннулированные начисления" }).ClickAsync();
        var annulled = page.GetByTestId("annulled-charge").First;
        await Expect(annulled).ToContainTextAsync($"Платёж № {first.Number}");
        await Expect(annulled).ToContainTextAsync($"{first.DueDate:dd.MM.yyyy}");
        await Expect(annulled).ToContainTextAsync("заменено редакцией 2");
        await page.GetByRole(AriaRole.Region, new() { Name = "Переразнесения" }).ScrollIntoViewIfNeededAsync();
        await ScreenshotAsync(page, "replay.png");

        // E6: the account on the day after payment 1, now and as we knew it then.
        await page.GetByLabel("Сальдо на дату").FillAsync(day.ToString("dd.MM.yyyy", Invariant));
        await Expect(page.GetByTestId("balance-advance").GetByTestId("amount")).ToHaveTextAsync(Money(over));
        await page.GetByRole(AriaRole.Switch, new() { Name = "Как мы знали на дату" }).ClickAsync();
        await Expect(page.GetByTestId("known-note")).ToContainTextAsync($"в конце дня {day:dd.MM.yyyy}");
        await Expect(page.GetByTestId("balance-advance").GetByTestId("amount")).ToHaveTextAsync("0,00");
        await Expect(page.GetByTestId("replay")).ToHaveCountAsync(0);
        await Expect(page.GetByTestId("account-payment").Filter(new() { HasText = Money(first.Amount) }).GetByTestId("payment-kind")).ToHaveTextAsync("Полный");
        await ScreenshotAsync(page, "payments-known.png");
        Assert.Equal(paid.Id, account.Payments.Single(p => p.Amount == first.Amount).Id);
    }

    /// <summary>As the SPA shows money: «10 483,80».</summary>
    private static string Money(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("#,0.00", Invariant).Replace(',', ' ').Replace('.', ',');

    /// <summary>Screenshots for the pull request, when the shared folder is there.</summary>
    private static async Task ScreenshotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("LEASECORE_SCREENSHOTS") is { Length: > 0 } folder)
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, name), FullPage = true });
        }
    }
}
