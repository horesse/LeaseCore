using System.Globalization;
using System.Text;
using LeaseCore.Billing.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Reference.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Acceptance scenario E5 in the browser (design G5Import, G5Pay): three BYN payments come for a EUR contract, a partial
/// one on the due date, a full one 30-odd days late with the next payment, and an overpayment. The accountant imports the
/// statement; the system converts at the NBRB rates of the payment dates, accrues daily penalties on what is overdue,
/// allocates penalties → overdue → current and leaves the overpayment as an advance.
/// </summary>
[Collection(nameof(ClockCollection))]
public sealed class E5PaymentsScenario(ApiFixture api, Browser browser)
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [Fact]
    public async Task Three_BYN_payments_on_a_EUR_contract_accrue_penalties_are_allocated_at_NBRB_rates_and_leave_an_advance()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
        using var accountant = await api.CreateClientAsync("accountant");
        var account = await BillingTests.AccountAsync(accountant, contract.Id);

        // The ledger of the design: the advance is paid at signing (set off when due), then payments 1–3 of the schedule.
        var lease = account.Charges.Where(c => c.Kind == ChargeKind.Lease).OrderBy(c => c.DueDate).Take(3).ToList();
        var (first, second, third) = (lease[0], lease[1], lease[2]);
        var signing = account.Charges.Where(c => c.Kind != ChargeKind.Lease && c.DueDate < first.DueDate).Sum(c => c.Amount);
        var late = second.DueDate.AddDays(-2);
        var partial = Math.Round(first.Amount / 2, 2, MidpointRounding.AwayFromZero);
        var overdue = first.Amount - partial;
        var days = late.DayNumber - first.DueDate.DayNumber;
        var penalty = Math.Round(overdue * 0.1m / 100, 2, MidpointRounding.AwayFromZero);
        var full = days * penalty + overdue + second.Amount;
        var over = third.Amount + 500;

        using (var admin = await api.CreateClientAsync("hq.admin"))
        {
            foreach (var (date, rate) in new[] { (contract.SignedOn, 3.45m), (first.DueDate, 3.45m), (late, 3.46m), (third.DueDate, 3.44m) })
            {
                (await admin.PutJson("/api/exchange-rates", new SetExchangeRateRequest("EUR", date, rate, 1))).EnsureSuccessStatusCode();
            }
        }

        var stranger = TestJson.Unique(9);
        var client = setup.Client;
        var statement = new StringBuilder("Дата;Сумма;Валюта;Плательщик;УНП;Назначение;Номер\n")
            .Append(Line(contract.SignedOn, signing * 3.45m, client.DisplayName, client.Unp, $"Аванс и комиссия по дог. {contract.Number}", 1))
            .Append(Line(first.DueDate, partial * 3.45m, client.DisplayName, client.Unp, $"Оплата по дог. {contract.Number}", 2))
            .Append(Line(late, full * 3.46m, client.DisplayName, client.Unp, "Лизинговый платёж, пеня", 3))
            .Append(Line(third.DueDate, over * 3.44m, client.DisplayName, client.Unp, $"Оплата по дог. {contract.Number} за {third.DueDate:MM.yyyy}", 4))
            .Append(Line(third.DueDate, 1_200m, "ИП Мельник О. В.", stranger, "Оплата по счёту 15", 5))
            .ToString();

        // The statement comes on the day of the third payment.
        api.Clock.MoveTo(third.DueDate);
        var page = await browser.SignInAsync(api, "accountant");
        await page.GotoAsync("/payments");
        await page.GetByTestId("statement-file").SetInputFilesAsync(new FilePayload
        {
            Name = $"vypiska-{third.DueDate:yyyy-MM-dd}.csv",
            MimeType = "text/csv",
            Buffer = Encoding.UTF8.GetBytes(statement),
        });

        // PAY-2: four matched (by the number in the purpose or by the client's UNP), one waits for manual binding.
        await page.GetByRole(AriaRole.Button, new() { Name = "Проверить строки" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Dialog)).ToContainTextAsync("В очередь");
        await page.GetByTestId("confirm-statement").ClickAsync();
        await Expect(page.GetByTestId("import-result")).ToContainTextAsync("5 платежей.");
        await Expect(page.GetByTestId("import-result")).ToContainTextAsync("разнесено: 4, ждёт ручной привязки: 1");
        await page.Locator("[aria-label='Фильтры']").GetByRole(AriaRole.Button, new() { Name = "Дата" }).ClickAsync();
        await page.GetByLabel("Дата с").FillAsync(first.DueDate.ToString("dd.MM.yyyy", Invariant));
        await page.GetByLabel("Дата по").FillAsync(third.DueDate.ToString("dd.MM.yyyy", Invariant));
        await page.GetByRole(AriaRole.Button, new() { Name = "Применить" }).ClickAsync();
        await Expect(page.GetByTestId("filter-chip")).ToContainTextAsync($"{first.DueDate:dd.MM.yyyy}");
        var rows = page.GetByTestId("payment-row");
        await Expect(rows.Filter(new() { HasText = client.Unp! })).ToHaveCountAsync(3);
        await Expect(rows.Filter(new() { HasText = Money(partial * 3.45m) }).GetByTestId("payment-state")).ToHaveTextAsync("Частично");
        await Expect(rows.Filter(new() { HasText = Money(full * 3.46m) }).GetByTestId("payment-state")).ToHaveTextAsync("Разнесён");
        await Expect(rows.Filter(new() { HasText = Money(over * 3.44m) }).GetByTestId("payment-state")).ToHaveTextAsync("С авансом");
        await Expect(rows.Filter(new() { HasText = stranger }).GetByTestId("payment-state")).ToHaveTextAsync("Ожидает");
        await page.GetByRole(AriaRole.Button, new() { Name = "Неопознанные" }).ClickAsync();
        await Expect(rows.Filter(new() { HasText = client.Unp! })).ToHaveCountAsync(0);
        await Expect(rows.Filter(new() { HasText = stranger }).GetByRole(AriaRole.Button, new() { Name = "Привязать к договору" })).ToBeVisibleAsync();

        // SRC-4: the queue as it is on screen, in Excel.
        var export = await page.RunAndWaitForDownloadAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "Выгрузить в Excel" }).ClickAsync());
        var queue = TestXlsx.Rows(await File.ReadAllBytesAsync(await export.PathAsync(), TestContext.Current.CancellationToken)).Skip(1).ToList();
        Assert.Contains(queue, r => r.Contains(stranger));
        Assert.DoesNotContain(queue, r => r.Contains(client.Unp!));

        // PAY-8 on the day of the third payment: nothing overdue, the overpayment of 500 EUR lies on the account.
        await page.GotoAsync($"/contracts/{contract.Id}?tab=payments");
        await Expect(page.GetByTestId("balance-paid").GetByTestId("amount")).ToHaveTextAsync(Money(signing + partial + full + over));
        await Expect(page.GetByTestId("balance-overdue").GetByTestId("amount")).ToHaveTextAsync("0,00");
        await Expect(page.GetByTestId("balance-advance").GetByTestId("amount")).ToHaveTextAsync("500,00");
        await Expect(page.GetByTestId("balance-paid")).ToContainTextAsync($"поступило {Money(Byn(signing, 3.45m) + Byn(partial, 3.45m) + Byn(full, 3.46m) + Byn(over, 3.44m))} BYN");

        // PAY-3, PAY-4, PAY-5: the late payment at 3,46 pays the penalties first, then the overdue rest; the next payment is
        // set off from it when due.
        var payments = page.GetByTestId("account-payment");
        await Expect(payments).ToHaveCountAsync(4);
        var latePayment = payments.Filter(new() { HasText = Money(full * 3.46m) });
        await Expect(latePayment).ToContainTextAsync($"курс 3,4600 → {Money(full)} EUR");
        await Expect(latePayment.GetByTestId("payment-kind")).ToHaveTextAsync("Полный с просрочкой");
        await Expect(payments.Filter(new() { HasText = Money(partial * 3.45m) }).GetByTestId("payment-kind")).ToHaveTextAsync("Частичный");
        // A picked payment unfolds its allocations and lights up the charges it closed (вне ТЗ).
        await latePayment.GetByTestId("payment-toggle").ClickAsync();
        await Expect(page.GetByTestId("charges-hint")).ToHaveTextAsync($"Подсвечено, что закрыл платёж {late:dd.MM.yyyy}");
        await Expect(page.Locator("[data-testid=charge-row][data-covered]").First).ToContainTextAsync("из платежа");
        var lines = latePayment.GetByTestId("allocation-line");
        await Expect(lines).ToHaveCountAsync(3);
        var from = first.DueDate.AddDays(1);
        await Expect(lines.Nth(0)).ToContainTextAsync($"Пеня {from.ToString(from.Year == late.Year ? "dd.MM" : "dd.MM.yyyy", Invariant)}–{late:dd.MM.yyyy}");
        await Expect(lines.Nth(0)).ToContainTextAsync($"0,1 % в день × {Money(overdue)} × {days} дн.");
        await Expect(lines.Nth(0)).ToContainTextAsync(Money(days * penalty));
        await Expect(lines.Nth(1)).ToContainTextAsync($"Платёж № {first.Number}, просроченный остаток");
        await Expect(lines.Nth(1)).ToContainTextAsync($"просрочка {days} дн.");
        await Expect(lines.Nth(1)).ToContainTextAsync(Money(overdue));
        await Expect(lines.Nth(2)).ToContainTextAsync($"Платёж № {second.Number} от {second.DueDate:dd.MM.yyyy}");
        await Expect(lines.Nth(2)).ToContainTextAsync($"зачтено из аванса {second.DueDate:dd.MM.yyyy}");
        var overpayment = payments.Filter(new() { HasText = Money(over * 3.44m) });
        await Expect(overpayment.GetByTestId("payment-kind")).ToHaveTextAsync("Переплата");
        await overpayment.GetByTestId("payment-toggle").ClickAsync();
        await Expect(overpayment.GetByTestId("allocation-line").Last).ToContainTextAsync("Аванс на лицевой счёт");
        await Expect(overpayment.GetByTestId("allocation-line").Last).ToContainTextAsync("500,00");

        // PAY-9: the overdue rest of payment 1 was recognised at 3,45 and paid at 3,46: a positive FX difference on its own line.
        var fx = page.GetByRole(AriaRole.Region, new() { Name = "Курсовые разницы" }).GetByTestId("fx-line").Filter(new() { HasText = $"Платёж № {first.Number}" });
        await Expect(fx).ToHaveCountAsync(1);
        await Expect(fx).ToContainTextAsync($"{Money(overdue)}3,45003,4600+{Money(Byn(overdue, 3.46m) - Byn(overdue, 3.45m))}");

        // A balance on a past date: after the partial payment the rest of payment 1 is overdue since its due date.
        await page.GetByLabel("Сальдо на дату").FillAsync(first.DueDate.AddDays(10).ToString("dd.MM.yyyy", Invariant));
        await Expect(page.GetByTestId("balance-overdue").GetByTestId("amount")).ToHaveTextAsync(Money(overdue));
        await Expect(page.GetByTestId("balance-overdue")).ToContainTextAsync($"с {first.DueDate:dd.MM.yyyy}");
        await Expect(page.GetByTestId("balance-advance").GetByTestId("amount")).ToHaveTextAsync("0,00");
    }

    private static decimal Byn(decimal eur, decimal rate) => Math.Round(eur * rate, 2, MidpointRounding.AwayFromZero);

    private static string Line(DateOnly date, decimal byn, string payer, string? unp, string purpose, int number) =>
        string.Create(Invariant, $"{date:dd.MM.yyyy};{Math.Round(byn, 2, MidpointRounding.AwayFromZero):0.00};BYN;\"{payer}\";{unp};{purpose};{number}\n");

    /// <summary>As the SPA shows money: «10 483,80».</summary>
    private static string Money(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("#,0.00", Invariant).Replace(',', ' ').Replace('.', ',');
}
