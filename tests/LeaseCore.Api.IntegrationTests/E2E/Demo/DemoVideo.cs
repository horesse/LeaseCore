using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using LeaseCore.Billing.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.DemoSeed;
using LeaseCore.Reference.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E.Demo;

/// <summary>
/// The demo video of LeaseCore (вне ТЗ), recorded on the demo seed: the product with formulas, the client, the application,
/// the contract with its schedule, a late BYN payment on a EUR contract allocated at the NBRB rate with a penalty, and a
/// restructuring signed later that applies from the past. Runs only on request:
/// <code>LEASECORE_DEMO_VIDEO=/path/to/folder ./LeaseCore.Api.IntegrationTests -class "*DemoVideo" -explicit only</code>
/// Needs ffmpeg with libass on PATH. The result: leasecore-demo.mp4, leasecore-demo-clean.mp4, leasecore-demo.srt.
/// </summary>
[Collection(nameof(ClockCollection))]
public sealed partial class DemoVideo(ApiFixture api, Browser browser)
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    [Fact(Explicit = true)]
    public async Task Record_the_demo_video()
    {
        var folder = Environment.GetEnvironmentVariable("LEASECORE_DEMO_VIDEO") is { Length: > 0 } path
            ? path
            : Path.Combine(AppContext.BaseDirectory, "demo");
        Directory.CreateDirectory(folder);
        await new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null).RunAsync(TestContext.Current.CancellationToken);
        var film = new DemoFilm(api, browser, folder);

        await ProductAsync(await film.TakeAsync(
            "product.owner",
            showLogin: true,
            opening: "LeaseCore — back-office лизинговой компании: продукты, клиенты, заявления, договоры, график и платежи. Вход через Keycloak."));
        var contractId = await ApplicationAndContractAsync(await film.TakeAsync("minsk1.manager"));
        var (late, due) = await PaymentsAsync(film, contractId);
        await RevisionAsync(film, contractId, late, due);

        await film.CutAsync();
        Assert.True(File.Exists(Path.Combine(folder, "leasecore-demo.mp4")));
    }

    private static async Task ProductAsync(DemoFilm.Take t)
    {
        var page = t.Page;
        await t.ChapterAsync("1 · Продукт");
        await t.SayAsync("Продуктолог настраивает продукты сам, без релиза: условия, формулы цены, правила и форму заявления.");
        await t.ClickAsync(page.GetByRole(AriaRole.Link, new() { Name = "Продукты", Exact = true }).First);
        await t.ClickAsync(page.GetByText("Автолизинг", new() { Exact = true }).First);

        var versions = page.GetByRole(AriaRole.Radiogroup, new() { Name = "Версия продукта" });
        await Expect(versions).ToBeVisibleAsync();
        await t.SayAsync("У продукта версии с датами действия: первая закрыта, вторая действует, третья пока черновик.");
        await t.HighlightAsync(versions, 3500);
        await t.PauseAsync(1500);
        await t.ClickAsync(versions.GetByRole(AriaRole.Radio).Filter(new() { HasText = "Версия 2" }));

        await t.ClickAsync(page.GetByRole(AriaRole.Tab, new() { Name = "Цена и условия" }));
        var formula = page.GetByText("Формула проверена при сохранении").Locator("..");
        await t.SayAsync("Ставка — это формула: база × коэффициент марки из таблицы, минус 3 пункта для электромобилей, плюс 1,5 пункта при сроке больше 48 месяцев.");
        await t.HighlightAsync(formula, 5500);
        await t.ReadAsync();

        await t.SayAsync("Формулу можно проверить на примере: Geely, электромобиль, 60 месяцев.");
        await t.SelectAsync(page.Locator("[id='sample-rate-item.chr.car_brand']"), new() { Label = "Geely" });
        await t.SelectAsync(page.Locator("[id='sample-rate-item.chr.fuel']"), new() { Label = "Электро" });
        await t.TypeAsync(page.Locator("[id='sample-rate-app.term']"), "60", commit: true);
        await Expect(page.GetByTestId("sample-rate")).ToContainTextAsync("%");
        await t.HighlightAsync(page.GetByRole(AriaRole.Region, new() { Name = "Проверка на примере" }), 4000);
        await t.ReadAsync();

        await t.SayAsync("Справа переменные: для каждой видно, откуда берётся её значение — из заявления, предмета, клиента или продукта.");
        await t.HighlightAsync(page.GetByRole(AriaRole.Complementary, new() { Name = "Переменные" }), 4000);
        await t.ReadAsync();

        await t.ClickAsync(page.GetByRole(AriaRole.Tab).Filter(new() { HasText = "Правила допустимости" }));
        await t.SayAsync("Правила допустимости проверяют заявление: возраст машины к концу срока, валюта для физлиц, пробег, батарея электромобиля.");
        await t.PauseAsync(2000);
        await t.EndAsync();
    }

    private async Task<long> ApplicationAndContractAsync(DemoFilm.Take t)
    {
        var page = t.Page;
        await t.ChapterAsync("2 · Клиент");
        await t.SayAsync("Менеджер филиала Минск-1 видит клиентов только своего филиала.");
        await t.ClickAsync(page.GetByRole(AriaRole.Link, new() { Name = "Лица", Exact = true }).First);
        await t.PauseAsync(1200);
        await t.SayAsync("Лицо — физлицо, ИП или организация; у одного лица может быть несколько ролей: клиент, партнёр, работник.");
        await t.ClickAsync(page.GetByText("Кузнецов Андрей Петрович").First);
        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToContainTextAsync("Кузнецов");
        await t.SayAsync("Карточка ИП: реквизиты, комплаенс, договоры, заявления и история изменений.");
        await t.HighlightAsync(page.GetByText("Комплаенс", new() { Exact = true }).Locator(".."), 3000);
        await t.ReadAsync();

        await t.ChapterAsync("3 · Заявление");
        await t.SayAsync("Его заявление: Škoda Kodiaq с пробегом за 32 000 EUR, аванс 25 %, 36 месяцев. Оно на рассмотрении.");
        await t.ClickAsync(page.GetByText(ApplicationNumber()).First);
        await page.WaitForURLAsync(ApplicationUrl());
        await t.ReadAsync();

        var estimate = page.GetByRole(AriaRole.Region, new() { Name = "Предварительный расчёт" });
        await t.SayAsync("Справа сделка в цифрах. Ставка 12,35 % посчитана формулой продукта: 13 × 0,95 за марку Škoda.");
        await t.HighlightAsync(estimate, 3500);
        await t.ClickAsync(estimate.GetByText("Как посчитано"));
        await t.ReadAsync();

        await t.SayAsync("Предварительный график строится по форме, ничего не сохраняя. Даты на выходных переносятся на рабочий день.");
        await t.ClickAsync(estimate.GetByRole(AriaRole.Button, new() { Name = "Показать график" }));
        var preview = page.GetByRole(AriaRole.Region, new() { Name = "Предварительный график" });
        await Expect(preview).ToBeVisibleAsync();
        await t.PauseAsync(1200);
        await t.HighlightAsync(preview.GetByText(new Regex("^перенесено с")).First, 2500);
        await t.ReadAsync();

        await t.SayAsync("Комплаенс клиента одобрен — менеджер одобряет заявление.");
        await t.ClickAsync(page.GetByRole(AriaRole.Button, new() { Name = "Одобрить" }));
        await Expect(page.GetByTestId("application-status")).ToHaveTextAsync("Одобрено");

        await t.ChapterAsync("4 · Договор");
        await t.ClickAsync(page.GetByRole(AriaRole.Button, new() { Name = "Заключить договор" }));
        var dialog = page.GetByRole(AriaRole.Dialog);
        await t.SayAsync("Номер договора — по маске продукта. В первую редакцию копируется снимок заявления, клиента и справочников.");
        await t.HighlightAsync(dialog, 3500);
        await t.ReadAsync();
        await t.ClickAsync(dialog.GetByRole(AriaRole.Button, new() { Name = "Заключить и построить график" }));
        await page.WaitForURLAsync(ContractUrl());
        await t.SayAsync("Договор подписан, график построен: аванс, комиссия и 36 аннуитетных платежей, остаток округления — в последнем.");
        await t.HighlightAsync(page.GetByRole(AriaRole.Region, new() { Name = "График платежей" }).GetByText(new Regex("^Итого по графику")).Locator(".."), 3500);
        await t.ReadAsync();

        await t.ClickAsync(page.GetByRole(AriaRole.Navigation, new() { Name = "Разделы договора" }).GetByRole(AriaRole.Button, new() { Name = "Обзор" }));
        await t.SayAsync("Обзор договора: следующий платёж, остаток, просрочка, путь договора и ближайшие платежи.");
        await t.PauseAsync(1500);
        var contractId = long.Parse(ContractId().Match(page.Url).Groups[1].Value, Invariant);
        await t.EndAsync();
        return contractId;
    }

    /// <summary>
    /// Payment 1 comes five days late, in BYN; the advance and the commission were paid on the day of signing. The accountant
    /// imports the bank statement on the day of the late payment.
    /// </summary>
    private async Task<(DateOnly Late, DateOnly Due)> PaymentsAsync(DemoFilm film, long contractId)
    {
        using var accountant = await api.CreateClientAsync("accountant");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var contract = await manager.GetJson<ContractDto>($"/api/contracts/{contractId}");
        var account = await BillingTests.AccountAsync(accountant, contractId);
        var first = account.Charges.Where(c => c.Kind == ChargeKind.Lease).MinBy(c => c.DueDate)!;
        var signing = account.Charges.Where(c => c.Kind != ChargeKind.Lease && c.DueDate < first.DueDate).Sum(c => c.Amount);
        var late = first.DueDate.AddDays(5);
        while (late.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
        {
            late = late.AddDays(1);
        }

        const decimal signingRate = 3.4512m;
        const decimal lateRate = 3.4620m;
        using (var admin = await api.CreateClientAsync("hq.admin"))
        {
            foreach (var (date, rate) in new[] { (contract.SignedOn, signingRate), (late, lateRate) })
            {
                (await admin.PutJson("/api/exchange-rates", new SetExchangeRateRequest("EUR", date, rate, 1))).EnsureSuccessStatusCode();
            }
        }

        var client = "ИП Кузнецов Андрей Петрович";
        var statement = new StringBuilder("Дата;Сумма;Валюта;Плательщик;УНП;Назначение;Номер\n")
            .Append(Line(contract.SignedOn, signing * signingRate, client, "190000077", $"Аванс и комиссия по дог. {contract.Number}", 101))
            .Append(Line(late, 1_000m * lateRate, client, "190000077", $"Лизинговый платёж по дог. {contract.Number}", 102))
            .Append(Line(late, 1_250m, "ООО «Ромашка»", "191234567", "Оплата по счёту 48", 103))
            .ToString();
        api.Clock.MoveTo(late);

        var t = await film.TakeAsync("accountant");
        var page = t.Page;
        await t.ChapterAsync($"5 · Платежи · {late.ToString("d MMMM", Ru)}");
        await t.SayAsync($"Прошло время. Платёж № 1 был {first.DueDate.ToString("d MMMM", Ru)}, клиент оплатил его {late.ToString("d MMMM", Ru)} и в рублях, а договор в евро.");
        await t.ClickAsync(page.GetByRole(AriaRole.Link, new() { Name = "Платежи", Exact = true }).First);
        await t.SayAsync("Бухгалтер загружает банковскую выписку.");
        var chooser = await page.RunAndWaitForFileChooserAsync(() => t.ClickAsync(page.GetByRole(AriaRole.Button, new() { Name = "Импорт выписки CSV" })));
        await chooser.SetFilesAsync(new FilePayload { Name = $"vypiska-{late:dd.MM.yyyy}.csv", MimeType = "text/csv", Buffer = Encoding.UTF8.GetBytes(statement) });
        await Expect(page.GetByTestId("import-result")).ToContainTextAsync("ждёт ручной привязки: 1");
        await t.SayAsync("Платежи клиента привязались к договору по номеру в назначении, неизвестный плательщик ждёт ручной привязки.");
        await t.HighlightAsync(page.GetByTestId("import-result"), 3000);
        await t.PauseAsync(1500);
        await t.HighlightAsync(page.GetByTestId("payment-row").Filter(new() { HasText = "Ромашка" }), 2500);
        await t.ReadAsync();

        await page.GotoAsync($"/contracts/{contractId}?tab=payments");
        var payment = page.GetByTestId("account-payment").Filter(new() { HasText = Money(1_000m * lateRate) });
        await Expect(payment).ToBeVisibleAsync();
        await t.SayAsync($"Лицевой счёт договора. Рубли пересчитаны по курсу НБ РБ на дату платежа: {Money(1_000m * lateRate)} BYN по {lateRate.ToString("0.0000", Ru)} — это 1 000 EUR.");
        await t.HighlightAsync(payment, 4000);
        await t.ReadAsync();

        await t.SayAsync("Очерёдность разнесения: сначала пеня за дни просрочки, потом сам платёж, остаток — аванс в счёт следующего.");
        await t.ClickAsync(payment.GetByTestId("payment-toggle"));
        await Expect(payment.GetByTestId("allocation-line").First).ToContainTextAsync("Пеня");
        await t.HighlightAsync(payment, 3000);
        await t.PauseAsync(1500);
        await t.HighlightAsync(page.GetByRole(AriaRole.Region, new() { Name = "Начисления" }), 3000);
        await t.ReadAsync();
        await t.EndAsync();
        return (late, first.DueDate);
    }

    private async Task RevisionAsync(DemoFilm film, long contractId, DateOnly late, DateOnly due)
    {
        var effective = due.AddDays(-1);
        var signed = late.AddDays(6);
        api.Clock.MoveTo(signed);

        var t = await film.TakeAsync("minsk1.manager");
        var page = t.Page;
        await page.GotoAsync($"/contracts/{contractId}");
        await t.ChapterAsync($"6 · Допсоглашение · {signed.ToString("d MMMM", Ru)}");
        await t.SayAsync($"Клиент просит реструктуризацию: 48 месяцев вместо 36, и с {effective.ToString("d MMMM", Ru)} — задним числом, до уже оплаченного платежа.");
        await t.ClickAsync(page.GetByRole(AriaRole.Button, new() { Name = "Новое допсоглашение" }));
        await t.ClickAsync(page.GetByRole(AriaRole.Radio, new() { Name = "Изменение графика" }));
        await t.ClickAsync(page.GetByRole(AriaRole.Button, new() { Name = "Создать черновик" }));
        await Expect(page.GetByTestId("draft-badge")).ToHaveTextAsync("Черновик редакции 2");

        await t.SayAsync("Допсоглашение правится черновиком на отдельной странице; стороны и предмет этот вид не меняет.");
        await t.TypeAsync(page.GetByLabel("Срок, мес."), "48");
        await t.TypeAsync(page.GetByLabel("Действует с"), effective.ToString("dd.MM.yyyy", Invariant));
        await t.TypeAsync(page.GetByLabel("Основание"), "Письмо клиента о реструктуризации");
        await t.HighlightAsync(page.GetByTestId("retro-note"), 3000);
        await t.ReadAsync();
        await t.SayAsync("Каждое сохранение — версия черновика, справа видно, что изменилось.");
        await t.ClickAsync(page.GetByRole(AriaRole.Button, new() { Name = "Сохранить черновик" }));
        await Expect(page.GetByTestId("save-state")).ToContainTextAsync("версия 2");
        await t.HighlightAsync(page.GetByTestId("base-diff"), 3000);
        await t.ReadAsync();

        await t.SayAsync("Подписываем редакцию 2.");
        await t.ClickAsync(page.GetByRole(AriaRole.Button, new() { Name = "Подписать редакцию" }));
        await t.ClickAsync(page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Подписать" }));
        await Expect(page.GetByTestId("revision-2")).ToContainTextAsync("задним числом");

        await t.SayAsync($"Таймлайн редакций: вторая действует с {effective.ToString("d MMMM", Ru)}, хотя записана {signed.ToString("d MMMM", Ru)}.");
        await t.HighlightAsync(page.GetByTestId("revision-timeline"), 4000);
        await t.ReadAsync();

        var day = due.AddDays(1);
        await t.SayAsync($"Договор на {day.ToString("d MMMM", Ru)} — это уже редакция 2, 48 месяцев.");
        await t.TypeAsync(page.GetByLabel("На дату", new() { Exact = true }), day.ToString("dd.MM.yyyy", Invariant));
        await Expect(page.GetByTestId("as-of-revision")).ToHaveTextAsync("редакция 2");
        await t.HighlightAsync(page.GetByTestId("as-of-result"), 3000);
        await t.ReadAsync();
        await t.SayAsync($"А как мы знали его {day.ToString("d MMMM", Ru)} — редакция 1, 36 месяцев. История не переписывается.");
        await t.ClickAsync(page.GetByRole(AriaRole.Switch, new() { Name = "Как мы знали на дату" }));
        await t.TypeAsync(page.GetByLabel("Знали на", new() { Exact = true }), day.ToString("dd.MM.yyyy", Invariant));
        await Expect(page.GetByTestId("as-of-revision")).ToHaveTextAsync("редакция 1");
        await t.HighlightAsync(page.GetByTestId("as-of-result"), 3000);
        await t.ReadAsync();

        // PAY-6 goes through the outbox: wait for the re-allocation before the camera looks at it.
        using (var accountant = await api.CreateClientAsync("accountant"))
        {
            await Eventually.Async(() => BillingTests.AccountAsync(accountant, contractId), a => a.Replays.Count > 0);
        }

        await t.ClickAsync(page.GetByRole(AriaRole.Navigation, new() { Name = "Разделы договора" }).GetByRole(AriaRole.Button, new() { Name = "Платежи" }));
        var replay = page.GetByTestId("replay");
        await Expect(replay).ToHaveCountAsync(1);
        await t.SayAsync($"Начисления с {effective.ToString("d MMMM", Ru)} заменены новым графиком, платежи переразнесены сами: старые разнесения сторнированы, переплата ушла в аванс.");
        await t.HighlightAsync(replay, 5000);
        await t.ReadAsync();
        await t.HighlightAsync(page.GetByTestId("balance-advance"), 2500);
        await t.PauseAsync(1500);
        await t.SayAsync("LeaseCore: от продукта до платежа, и любой договор — на любую дату и как мы его знали.");
        await t.PauseAsync(1500);
        await t.EndAsync();
    }

    /// <summary>The seed's application of ИП Кузнецов is the sixth one of the year.</summary>
    private static string ApplicationNumber() => $"З-{DateTime.Today.Year}-000006";

    private static string Line(DateOnly date, decimal byn, string payer, string unp, string purpose, int number) =>
        string.Create(Invariant, $"{date:dd.MM.yyyy};{Math.Round(byn, 2, MidpointRounding.AwayFromZero):0.00};BYN;\"{payer}\";{unp};{purpose};{number}\n");

    /// <summary>As the SPA shows money: «10 483,80».</summary>
    private static string Money(decimal value) =>
        Math.Round(value, 2, MidpointRounding.AwayFromZero).ToString("#,0.00", Invariant).Replace(',', ' ').Replace('.', ',');

    [GeneratedRegex(@"/applications/\d+$")]
    private static partial Regex ApplicationUrl();

    [GeneratedRegex(@"/contracts/\d+\?tab=schedule$")]
    private static partial Regex ContractUrl();

    [GeneratedRegex(@"/contracts/(\d+)")]
    private static partial Regex ContractId();
}
