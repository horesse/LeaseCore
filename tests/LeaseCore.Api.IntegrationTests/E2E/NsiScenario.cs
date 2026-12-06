using LeaseCore.Reference.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Design R1, R2, R4 in the browser: a rate entered by hand shows its source and who entered it; a new index value is
/// saved with its basis; a dictionary created with a field «Страна» from «Страны» takes an entry with a country, and the
/// entry goes to the archive from its row.
/// </summary>
public sealed class NsiScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Admin_enters_a_rate_an_index_value_and_a_dictionary_with_a_field()
    {
        var suffix = TestJson.Unique(6);
        var page = await browser.SignInAsync(api, "hq.admin");
        var dialog = page.GetByRole(AriaRole.Dialog);

        // R1: курс вручную на дату без курсов, с основанием.
        await page.GotoAsync("/reference");
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Курсы валют", Level = 1 })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Ввести курс" }).ClickAsync();
        await page.Locator("#rate-currency").ChooseAsync("CHF");
        await page.Locator("#rate-date").FillAsync("02.06.2032");
        await page.Locator("#rate-value").FillAsync("3,6702");
        await page.Locator("#rate-note").FillAsync($"Курс по договору {suffix}");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Сохранить курс" }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
        await page.GotoAsync("/reference/rates?date=2032-06-02&q=CHF");
        var row = page.GetByTestId("rate-row").Filter(new() { HasText = "CHF" });
        await Expect(row).ToContainTextAsync("3,6702");
        await Expect(row).ToContainTextAsync("Вручную");

        // R2: новое значение индекса с основанием.
        var code = $"idx{suffix}";
        using (var client = await api.CreateClientAsync("hq.admin"))
        {
            (await client.PostJson("/api/rate-indexes", new CreateRateIndexRequest(code, $"Индекс {suffix}", "EUR", new DateOnly(2030, 1, 1), 2.5m))).EnsureSuccessStatusCode();
        }

        await page.GotoAsync($"/reference/indexes?index={code}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Внести значение" }).ClickAsync();
        await Expect(dialog).ToContainTextAsync("Договоров с этим индексом нет");
        await page.Locator("#index-date").FillAsync("01.02.2030");
        await page.Locator("#index-value").FillAsync("2,25");
        await page.Locator("#index-basis").FillAsync("Решение ЕЦБ");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Сохранить значение" }).ClickAsync();
        var values = page.GetByRole(AriaRole.Table, new() { Name = "Значения индекса" });
        await Expect(values.GetByRole(AriaRole.Row).Filter(new() { HasText = "01.02.2030" })).ToContainTextAsync("▼ −0,25");

        // R4: справочник с полем «Страна» из справочника «Страны».
        await page.GetByRole(AriaRole.Button, new() { Name = "Новый справочник" }).ClickAsync();
        await page.Locator("#dict-code").FillAsync($"makers-{suffix}");
        await page.Locator("#dict-name").FillAsync($"Производители {suffix}");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Добавить поле" }).ClickAsync();
        await dialog.GetByLabel("Название поля 1").FillAsync("Страна");
        await dialog.GetByRole(AriaRole.Combobox, new() { Name = "Тип поля 1", Exact = true }).ChooseAsync("Dictionary");
        await dialog.GetByRole(AriaRole.Combobox, new() { Name = "Справочник поля 1", Exact = true }).ChooseAsync("countries");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Создать справочник" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = $"Производители {suffix}", Level = 1 })).ToBeVisibleAsync();
        await Expect(page.GetByRole(AriaRole.Complementary, new() { Name = "Разделы НСИ" }).GetByRole(AriaRole.Link, new() { Name = $"Производители {suffix}" })).ToBeVisibleAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Добавить запись" }).ClickAsync();
        await page.Locator("#entry-code").FillAsync("SHACMAN");
        await page.Locator("#entry-name").FillAsync("Shacman");
        await page.Locator("#entry-field-f1").ChooseAsync("CN");
        await page.Locator("#entry-synonyms").FillAsync("Шакман, Shaanxi");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Добавить", Exact = true }).ClickAsync();
        var entry = page.GetByTestId("entry-row").Filter(new() { HasText = "SHACMAN" });
        await Expect(entry).ToContainTextAsync("Китай");
        await Expect(entry).ToContainTextAsync("Действует");

        // Поиск по синониму, затем запись в архив из меню строки.
        await page.GetByLabel("Поиск записи").FillAsync("шакман");
        await Expect(entry).ToHaveCountAsync(1);
        await page.GetByRole(AriaRole.Button, new() { Name = "Действия с записью Shacman" }).ClickAsync();
        await page.GetByRole(AriaRole.Menuitem, new() { Name = "В архив" }).ClickAsync();
        await Expect(entry).ToContainTextAsync("В архиве");
    }
}
