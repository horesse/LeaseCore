using System.Text;
using System.Text.RegularExpressions;
using LeaseCore.Origination.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// The application half of acceptance scenario E3 in the browser: the manager fills an application for two tractors
/// with a partner supplier and a guarantor, attaches a file, looks at the preliminary schedule (APP-6), meets the
/// errors of the full check on submit, fixes them and the application is approved; the compliance officer approves the
/// client (PER-6) and the manager concludes the contract with its schedule (CTR-1). The product owner uploads the
/// contract template with a tag check (DOC-1, DOC-3) and the manager prints the contract to docx.
/// </summary>
public sealed partial class E3ApplicationScenario(ApiFixture api, Browser browser)
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj << >> endobj\ntrailer << >>\n%%EOF\n");

    [Fact]
    public async Task Manager_fills_an_application_for_two_tractors_fixes_the_check_errors_and_it_is_approved()
    {
        var catalog = await ApplicationCatalog.ArrangeAsync(api);
        var page = await browser.SignInAsync(api, "minsk1.manager");

        // Новое заявление: продукт с действующей версией и клиент.
        await page.GotoAsync("/applications");
        await page.GetByRole(AriaRole.Link, new() { Name = "Новое заявление" }).ClickAsync();
        await page.Locator("#new-product").ChooseAsync(catalog.ProductName, byLabel: true);
        await PickPartyAsync(page, "new-client", catalog.Client.Unp!, catalog.Client.DisplayName);
        await page.GetByRole(AriaRole.Button, new() { Name = "Создать заявление" }).ClickAsync();
        await page.WaitForURLAsync(ApplicationUrl());
        await Expect(page.GetByRole(AriaRole.Heading, new() { Level = 1 })).ToContainTextAsync("Заявление З-");
        await Expect(page.GetByText("версия 1", new() { Exact = true })).ToBeVisibleAsync();

        await page.Locator("#terms-currency").ChooseAsync("EUR");
        // Два трактора у одного поставщика; у второго не указан цвет.
        await AddTractorAsync(page, 0, catalog, age: "1", color: "green");
        await AddTractorAsync(page, 1, catalog, age: "7", color: null);
        await page.GetByRole(AriaRole.Button, new() { Name = "Всё заявление" }).ClickAsync();

        // Условия: аванс 20% при технике старше 5 лет нарушает правило продукта.
        await FillNumberAsync(page, "terms-termMonths", "36");
        await FillNumberAsync(page, "terms-advancePercent", "20");
        await page.Locator("#terms-scheduleType").ChooseAsync("Seasonal");
        await FillNumberAsync(page, "terms-paymentDay", "15");

        // Поручитель и файл.
        await page.GetByRole(AriaRole.Button, new() { Name = "Добавить участника" }).ClickAsync();
        await page.Locator("#participants0-role").ChooseAsync("Guarantor");
        await PickPartyAsync(page, "participants0-partyId", catalog.Guarantor.Unp!, catalog.Guarantor.DisplayName);
        await page.GetByLabel("Файл для загрузки").SetInputFilesAsync(new FilePayload { Name = "Анкета.pdf", MimeType = "application/pdf", Buffer = Pdf });
        await Expect(page.GetByRole(AriaRole.List, new() { Name = "Файлы заявления" })).ToContainTextAsync("Анкета.pdf");

        // Черновик сохраняется неполным.
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить", Exact = true }).ClickAsync();
        await Expect(page.GetByTestId("save-state")).ToContainTextAsync("Сохранено");

        // APP-6: предварительный график по форме, без сохранения. Возмещение равно финансированию 170 000 − 20%.
        await page.GetByRole(AriaRole.Button, new() { Name = "Показать график" }).ClickAsync();
        var schedule = page.GetByRole(AriaRole.Region, new() { Name = "Предварительный график" });
        await Expect(schedule).ToContainTextAsync("Предварительный график, EUR");
        await Expect(schedule.GetByTestId("schedule-total-principal")).ToHaveTextAsync("136 000,00");
        await Expect(schedule).ToContainTextAsync("Для техники старше 5 лет аванс не меньше 30%.");
        await Expect(schedule.GetByRole(AriaRole.Table, new() { Name = "Строки графика" }).GetByRole(AriaRole.Row)).ToHaveCountAsync(14);
        await Expect(page.GetByTestId("save-state")).ToContainTextAsync("Сохранено");

        // Полная проверка при передаче: ошибки по полям второго трактора и правилу продукта.
        await page.GetByRole(AriaRole.Button, new() { Name = "Передать на рассмотрение" }).ClickAsync();
        var errors = page.Locator("#application-errors");
        await Expect(errors).ToContainTextAsync("Нельзя передать на рассмотрение");
        await Expect(errors).ToContainTextAsync("Цвет");
        await Expect(errors).ToContainTextAsync("Для техники старше 5 лет аванс не меньше 30%.");
        // Исправляем: цвет и аванс 30%. Ошибки уходят, заявление на рассмотрении, затем одобрено.
        await page.GetByRole(AriaRole.Button, new() { Name = "Открыть предмет 2" }).ClickAsync();
        await page.Locator($"#item1-{catalog.Color}").ChooseAsync("green");
        await page.GetByRole(AriaRole.Button, new() { Name = "Готово", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Всё заявление" }).ClickAsync();
        await FillNumberAsync(page, "terms-advancePercent", "30");
        await page.GetByRole(AriaRole.Button, new() { Name = "Передать на рассмотрение" }).ClickAsync();
        await Expect(page.GetByText("На рассмотрении").First).ToBeVisibleAsync();
        await Expect(errors).ToHaveCountAsync(0);

        // ORG-21: своё заявление менеджер не одобряет, кнопки у него нет (ORG-20); одобряет руководитель региона.
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Отклонить" })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Одобрить" })).ToHaveCountAsync(0);
        await Expect(page.GetByTestId("approval-hint")).ToContainTextAsync("одобряет другой менеджер");
        using (var region = await api.CreateClientAsync("minsk.region.head"))
        {
            var id = page.Url.Split('/')[^1].Split('?')[0];
            (await region.PostJson($"/api/applications/{id}/approve", new StatusActionRequest(null))).EnsureSuccessStatusCode();
        }

        await page.ReloadAsync();
        await Expect(page.GetByText("Одобрено").First).ToBeVisibleAsync();
        await Expect(page.GetByTestId("application-history")).ToContainTextAsync("Одобрено");

        // В реестре заявление с клиентом, статусом и суммой двух тракторов.
        var applicationUrl = page.Url;
        await page.GotoAsync("/applications");
        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = catalog.Client.DisplayName });
        await Expect(row).ToContainTextAsync("Одобрено");
        await Expect(row).ToContainTextAsync("170");

        // PER-6: без комплаенса договор не заключается.
        await page.GotoAsync(applicationUrl);
        await Expect(page.GetByTestId("compliance-status")).ToHaveTextAsync("Комплаенс: не проверен");
        await page.GetByRole(AriaRole.Button, new() { Name = "Оформить договоры" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByRole(AriaRole.Radio, new() { Name = "Один договор" }).CheckAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Рассчитать графики" }).ClickAsync();
        await Expect(dialog).ToContainTextAsync("Комплаенс клиента");
        await Expect(dialog.GetByRole(AriaRole.Button, new() { Name = "Заключить · 1" })).ToHaveCountAsync(0);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Отмена" }).ClickAsync();

        // Комплаенс-офицер одобряет клиента в боковой панели заявления; статус клиента, не заявления.
        var officer = await browser.SignInAsync(api, "compliance");
        await officer.GotoAsync(applicationUrl);
        await officer.GetByRole(AriaRole.Button, new() { Name = "Комплаенс-проверка" }).ClickAsync();
        var panel = officer.GetByRole(AriaRole.Dialog, new() { Name = "Комплаенс-проверка" });
        await panel.GetByText("Одобрен", new() { Exact = true }).ClickAsync();
        await panel.GetByLabel("Комментарий").FillAsync("Проверка по спискам пройдена, бенефициары раскрыты.");
        await panel.GetByRole(AriaRole.Button, new() { Name = "Сохранить решение" }).ClickAsync();
        await Expect(officer.GetByTestId("compliance-status")).ToHaveTextAsync("Комплаенс: одобрен");

        // CTR-1, CTR-2: менеджер заключает договор; номер по маске продукта, график от даты подписания.
        await page.ReloadAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Оформить договоры" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Radio, new() { Name = "Один договор" }).CheckAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Рассчитать графики" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "График · с" }).ClickAsync();
        await Expect(dialog).ToContainTextAsync($"{catalog.ProductCode.ToUpperInvariant()}-{api.Clock.Today.Year}-······");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Заключить · 1" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Link, new() { Name = "Открыть график" }).ClickAsync();
        await page.WaitForURLAsync(ContractUrl());
        await Expect(page.GetByTestId("contract-number")).ToHaveTextAsync(new Regex($"^{Regex.Escape(catalog.ProductCode.ToUpperInvariant())}-{api.Clock.Today.Year}-\\d{{6}}$"));
        await Expect(page.GetByTestId("contract-status")).ToHaveTextAsync("Подписан");
        await Expect(page.GetByTestId("schedule-total-principal")).ToHaveTextAsync("119 000,00");

        // Документы заявления скачиваются прямо из условий договора (вне ТЗ).
        await page.GetByRole(AriaRole.Tablist, new() { Name = "Разделы договора" }).GetByRole(AriaRole.Tab, new() { Name = "Условия" }).ClickAsync();
        var attachment = await page.RunAndWaitForDownloadAsync(() => page.GetByRole(AriaRole.Button, new() { Name = "Скачать Анкета.pdf" }).ClickAsync());
        Assert.Equal(Pdf, await File.ReadAllBytesAsync(await attachment.PathAsync(), TestContext.Current.CancellationToken));

        // Заявление получает статус «Договор заключён» и ссылку на договор (через outbox).
        var number = await page.GetByTestId("contract-number").TextContentAsync();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        do
        {
            await page.GotoAsync(applicationUrl);
            await Expect(page.GetByTestId("application-status")).ToBeVisibleAsync();
        }
        while (await page.GetByTestId("application-status").TextContentAsync() != "Договор заключён" && DateTime.UtcNow < deadline);
        await Expect(page.GetByTestId("application-status")).ToHaveTextAsync("Договор заключён");
        await Expect(page.GetByTestId("contract-link")).ToContainTextAsync(number!);

        // Продуктолог загружает шаблон договора: проверка находит опечатку в теге и подсказывает правильный.
        var owner = await browser.SignInAsync(api, "product.owner");
        await owner.GotoAsync("/catalog/templates");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Загрузить шаблон" }).ClickAsync();
        await owner.Locator("#template-product").ChooseAsync(catalog.ProductName, byLabel: true);
        await owner.GetByTestId("template-file").SetInputFilesAsync(Docx("contract-typo.docx", "{{contract.numbr}}", catalog));
        await Expect(owner.GetByTestId("template-check")).ToContainTextAsync("{{contract.number}}");
        await Expect(owner.GetByRole(AriaRole.Button, new() { Name = "Сохранить" })).ToBeDisabledAsync();
        await owner.GetByTestId("template-file").SetInputFilesAsync(Docx("contract.docx", "{{contract.number}}", catalog));
        await Expect(owner.GetByTestId("template-check")).ToContainTextAsync("найдены");
        await owner.Locator("#template-from").FillAsync("01.01.2020");
        await owner.Locator("#template-name").FillAsync("Договор агро");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(owner.GetByRole(AriaRole.Row).Filter(new() { HasText = "Договор агро" })).ToContainTextAsync(catalog.ProductName);

        // Менеджер печатает договор из вкладки «Документы» и скачивает docx и PDF.
        await page.GetByTestId("contract-link").ClickAsync();
        await page.GetByRole(AriaRole.Tablist, new() { Name = "Разделы договора" }).GetByRole(AriaRole.Tab, new() { Name = "Документы" }).ClickAsync();
        await Expect(page.GetByTestId("print-Contract")).ToContainTextAsync("Договор агро");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сформировать: Договор лизинга" }).ClickAsync();
        var printed = page.GetByRole(AriaRole.Table, new() { Name = "Сформированные документы" }).GetByRole(AriaRole.Row).Nth(1);
        await Expect(printed).ToContainTextAsync("Договор лизинга");
        var download = await page.RunAndWaitForDownloadAsync(() => printed.GetByRole(AriaRole.Button, new() { Name = "DOCX" }).ClickAsync());
        var file = await File.ReadAllBytesAsync(await download.PathAsync(), TestContext.Current.CancellationToken);
        Assert.Contains($"Договор {number}", TestDocx.Text(file), StringComparison.Ordinal);

        // DOC-4: the same document as PDF.
        var pdf = await page.RunAndWaitForDownloadAsync(() => printed.GetByRole(AriaRole.Button, new() { Name = "PDF" }).ClickAsync());
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString((await File.ReadAllBytesAsync(await pdf.PathAsync(), TestContext.Current.CancellationToken))[..4]));
    }

    private static FilePayload Docx(string name, string numberTag, ApplicationCatalog catalog) => new()
    {
        Name = name,
        MimeType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        Buffer = TestDocx.Create(
            [$"Договор {numberTag} от {{{{contract.date}}}}", "Лизингополучатель: {{client.name}}"],
            ["{{item.number}}", "{{item.assetType}}", $"{{{{item.chr.{catalog.Color}}}}}", "{{item.cost}}"]),
    };

    private static async Task AddTractorAsync(IPage page, int index, ApplicationCatalog catalog, string age, string? color)
    {
        var prefix = $"item{index}";
        await page.GetByRole(AriaRole.Button, new() { Name = "Добавить предмет", Exact = true }).ClickAsync();
        await page.WaitForURLAsync($"**/items/{index + 1}");

        await page.Locator($"#{prefix}-type").ChooseAsync(catalog.TypeId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        await FillNumberAsync(page, $"{prefix}-cost", "85000");
        await PickPartyAsync(page, $"{prefix}-supplier", catalog.Supplier.Unp!, catalog.Supplier.DisplayName);
        var supplierHeight = await page.GetByTestId($"{prefix}-supplier-selected").EvaluateAsync<int>("field => field.offsetHeight");
        Assert.Equal(await page.Locator($"#{prefix}-type").EvaluateAsync<int>("field => field.closest('.ant-select').offsetHeight"), supplierHeight);
        Assert.Equal(await page.Locator($"#{prefix}-cost").EvaluateAsync<int>("field => field.offsetHeight"), supplierHeight);
        await FillNumberAsync(page, $"{prefix}-{catalog.Age}", age);
        if (color is not null)
        {
            await page.Locator($"#{prefix}-{catalog.Color}").ChooseAsync(color);
        }
        await page.GetByRole(AriaRole.Button, new() { Name = "Готово", Exact = true }).ClickAsync();
    }

    private static async Task PickPartyAsync(IPage page, string id, string search, string name)
    {
        await page.Locator($"[id=\"{id}\"]").FillAsync(search);
        // Names repeat across tests (a short random suffix), the UNP searched for does not.
        await page.GetByRole(AriaRole.Option).Filter(new() { HasText = name }).Filter(new() { HasText = search }).ClickAsync();
        await Expect(page.GetByTestId($"{id}-selected")).ToContainTextAsync(name);
    }

    private static async Task FillNumberAsync(IPage page, string id, string value)
    {
        var input = page.Locator($"[id=\"{id}\"]");
        await input.FillAsync(value);
        await input.PressAsync("Tab");
    }

    [GeneratedRegex(@"/applications/\d+$")]
    private static partial Regex ApplicationUrl();

    [GeneratedRegex(@"/contracts/\d+\?tab=schedule$")]
    private static partial Regex ContractUrl();
}
