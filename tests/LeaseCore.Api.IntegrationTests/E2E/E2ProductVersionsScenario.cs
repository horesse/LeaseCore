using System.Globalization;
using System.Text.RegularExpressions;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Products.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Acceptance scenario E2 in the browser (gate 1): the product owner builds «Спецтехника для агро, EUR, сезонный график»
/// with the rule «Возраст > 5 лет → аванс ≥ 30%», publishes version 1, then version 2 with another rate.
/// Applications dated before version 2 stay on version 1. A spare draft is deleted (вне ТЗ).
/// </summary>
public sealed partial class E2ProductVersionsScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Product_owner_publishes_two_versions_and_earlier_dates_stay_on_the_first()
    {
        var (typeName, age) = await CreateMachineryAsync();
        var suffix = TestJson.Unique(6);
        var today = api.Clock.Today;
        var v2From = today.AddDays(30);
        var page = await browser.SignInAsync(api, "product.owner");

        // Продукт: вид «Спецтехника», валюта EUR, сезонный график, ставка 14%.
        await page.GotoAsync("/catalog/products");
        await page.GetByRole(AriaRole.Link, new() { Name = "Новый продукт" }).ClickAsync();
        await page.Locator("#product-name").FillAsync("Спецтехника для агро, EUR, сезонный график");
        await page.Locator("#product-code").FillAsync($"agro_{suffix}");
        await page.GetByRole(AriaRole.Button, new() { Name = "Создать", Exact = true }).ClickAsync();
        await page.WaitForURLAsync(ProductUrl());
        var productId = long.Parse(ProductUrl().Match(page.Url).Groups[1].Value, CultureInfo.InvariantCulture);

        // Что финансируем: вид выбирается на вкладке «Имущество», его характеристики видны там же с именами для формул.
        await page.GetByRole(AriaRole.Tab, new() { Name = "Имущество" }).ClickAsync();
        var assetTypes = page.GetByRole(AriaRole.Combobox, new() { Name = "Добавить вид имущества" });
        await assetTypes.ChooseAsync(typeName, byLabel: true);
        await Expect(page.GetByTestId("product-characteristics")).ToContainTextAsync("Возраст");

        // Цена и условия: валюта, график, ставка.
        await page.GetByRole(AriaRole.Tab, new() { Name = "Цена и условия" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Кому и в какой валюте" }).ClickAsync();
        await page.GetByRole(AriaRole.Checkbox, new() { Name = "BYN", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Checkbox, new() { Name = "EUR", Exact = true }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "График и платежи" }).ClickAsync();
        await SetCheckedAsync(page, "Аннуитетный", false);
        await SetCheckedAsync(page, "Дифференцированный", false);
        await SetCheckedAsync(page, "Сезонный", true);
        await page.GetByRole(AriaRole.Button, new() { Name = "Ставка" }).ClickAsync();
        await FillNumberAsync(page, "Ставка, % годовых", "14");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить черновик" }).ClickAsync();
        await Expect(page.GetByText("Есть несохранённые изменения")).ToHaveCountAsync(0);

        // Форма заявления: видимость и обязательность секции задаются одним выбором.
        await page.GetByRole(AriaRole.Tab, new() { Name = "Форма заявления" }).ClickAsync();
        var files = page.GetByRole(AriaRole.Radiogroup, new() { Name = "Секция «Файлы»" });
        await files.GetByRole(AriaRole.Radio, new() { Name = "Обязательна", Exact = true }).ClickAsync();
        await Expect(files.GetByRole(AriaRole.Radio, new() { Name = "Обязательна", Exact = true })).ToHaveAttributeAsync("aria-checked", "true");
        await Expect(page.GetByRole(AriaRole.Radiogroup, new() { Name = "Секция «Клиент»" }).GetByRole(AriaRole.Radio, new() { Name = "Скрыта" })).ToBeDisabledAsync();

        // Правило «Возраст > 5 лет → аванс ≥ 30%», проверенное в песочнице.
        await page.GetByRole(AriaRole.Tab, new() { Name = "Правила допустимости" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Добавить", Exact = true }).ClickAsync();
        await page.Locator("#rule-name").FillAsync("Возраст > 5 лет → аванс ≥ 30%");
        await page.Locator("#rule-code").FillAsync("old_asset_advance");
        await page.Locator("#rule-condition").FillAsync($"[item.chr.{age}] > 5");
        await page.Keyboard.PressAsync("Escape");
        await page.Locator("#rule-constraint").FillAsync("[app.advance] >= 30");
        await page.Keyboard.PressAsync("Escape");
        await page.Locator("#rule-message").FillAsync("Для техники старше 5 лет аванс не меньше 30%");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить черновик" }).ClickAsync();
        await Expect(page.GetByText("Есть несохранённые изменения")).ToHaveCountAsync(0);

        var result = page.GetByTestId("sandbox-result");
        await FillNumberAsync(page, $"sandbox-item.chr.{age}", "7", byId: true);
        await FillNumberAsync(page, "sandbox-app.advance", "20", byId: true);
        await Expect(result).ToContainTextAsync("Правило нарушено");
        await FillNumberAsync(page, "sandbox-app.advance", "35", byId: true);
        await Expect(result).ToContainTextAsync("Правило выполнено");
        await FillNumberAsync(page, $"sandbox-item.chr.{age}", "3", byId: true);
        await FillNumberAsync(page, "sandbox-app.advance", "10", byId: true);
        await Expect(result).ToContainTextAsync("Правило не применяется");

        // Версия 1 с сегодняшнего дня.
        await PublishAsync(page, 1, today);

        // На опубликованной версии формула только для чтения, но переключается между названиями и кодом.
        await page.GetByRole(AriaRole.Radio, new() { Name = "Названия", Exact = true }).First.ClickAsync();
        await Expect(page.Locator("#rule-condition")).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Radio, new() { Name = "Код", Exact = true }).First.ClickAsync();
        await Expect(page.Locator("#rule-condition")).ToHaveValueAsync($"[item.chr.{age}] > 5");

        // Версия 2 со ставкой 12,5% через 30 дней.
        await page.GetByRole(AriaRole.Button, new() { Name = "Новая версия" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Опубликовать версию 2" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Tab, new() { Name = "Цена и условия" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Ставка" }).ClickAsync();
        await FillNumberAsync(page, "Ставка, % годовых", "12,5");
        await Expect(page.GetByText("в версии 1: 14")).ToBeVisibleAsync();
        await PublishAsync(page, 2, v2From);

        // История версий: версия 1 действует до дня перед версией 2.
        await page.GetByRole(AriaRole.Tab, new() { Name = "Версии" }).ClickAsync();
        var versions = page.GetByTestId("versions-table");
        await Expect(versions.GetByRole(AriaRole.Row).Nth(1).GetByRole(AriaRole.Cell))
            .ToContainTextAsync(["Версия 2", "вступит в силу", Format(v2From), "бессрочно"]);
        await Expect(versions.GetByRole(AriaRole.Row).Nth(2).GetByRole(AriaRole.Cell))
            .ToContainTextAsync(["Версия 1", "действует", Format(today), Format(v2From.AddDays(-1))]);

        // Лишний черновик версии 3 удаляется, опубликованные версии остаются (вне ТЗ).
        await page.GetByRole(AriaRole.Button, new() { Name = "Новая версия" }).First.ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Опубликовать версию 3" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Ещё действия с продуктом" }).ClickAsync();
        var copyItem = page.GetByRole(AriaRole.Menuitem, new() { Name = "Копировать в новый продукт" });
        var deleteItem = page.GetByRole(AriaRole.Menuitem, new() { Name = "Удалить черновик версии 3" });
        await Expect(deleteItem).ToBeVisibleAsync();
        Assert.Equal(await copyItem.EvaluateAsync<int>("item => item.offsetHeight"),
            await deleteItem.EvaluateAsync<int>("item => item.offsetHeight"));
        await page.GetByRole(AriaRole.Tab, new() { Name = "Версии" }).ClickAsync();
        await versions.GetByRole(AriaRole.Button, new() { Name = "Удалить черновик" }).ClickAsync();
        var confirm = page.GetByRole(AriaRole.Dialog, new() { NameRegex = new Regex("Удалить черновик") });
        await confirm.GetByRole(AriaRole.Button, new() { Name = "Удалить черновик" }).ClickAsync();
        await Expect(confirm).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Radio, new() { Name = "Версия 3 · черновик" })).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Новая версия" }).First).ToBeVisibleAsync();

        // Заявление на дату до версии 2 получает версию 1 со старой ставкой, после — версию 2.
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var before = await manager.GetJson<ProductVersionDto>($"/api/products/{productId}/versions/active?date={v2From.AddDays(-1):yyyy-MM-dd}");
        var after = await manager.GetJson<ProductVersionDto>($"/api/products/{productId}/versions/active?date={v2From:yyyy-MM-dd}");

        Assert.Equal((1, 14m), (before.Number, before.Terms.Rate.Value));
        Assert.Equal((2, 12.5m), (after.Number, after.Terms.Rate.Value));
        Assert.Equal(["EUR"], after.Terms.Currencies);
        Assert.Equal("old_asset_advance", Assert.Single(after.Rules).Code);
    }

    private static async Task PublishAsync(IPage page, int number, DateOnly from)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = $"Опубликовать версию {number}" }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await page.Locator("#publish-from").FillAsync(Format(from));
        await page.Locator("#publish-from").PressAsync("Tab");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Опубликовать", Exact = true }).ClickAsync();
        await Expect(dialog).ToHaveCountAsync(0);
        await Expect(page.GetByRole(AriaRole.Radio, new() { Name = $"Версия {number} · с {Format(from)}" })).ToBeVisibleAsync();
    }

    private static async Task SetCheckedAsync(IPage page, string name, bool value)
    {
        var box = page.GetByRole(AriaRole.Checkbox, new() { Name = name, Exact = true });
        if (await box.IsCheckedAsync() != value)
        {
            await box.ClickAsync();
        }
    }

    private static async Task FillNumberAsync(IPage page, string label, string value, bool byId = false)
    {
        var input = byId ? page.Locator($"[id=\"{label}\"]") : page.GetByLabel(label, new() { Exact = true });
        await input.FillAsync(value);
        await input.PressAsync("Tab");
    }

    private static string Format(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>A published asset type with the «Возраст» characteristic, arranged through the API as E1 leaves it.</summary>
    private async Task<(string TypeName, string AgeCode)> CreateMachineryAsync()
    {
        using var admin = await api.CreateClientAsync("hq.admin");
        var suffix = TestJson.Unique(6);
        var age = await admin.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"age_{suffix}", "Возраст", CharacteristicType.Integer, null, "лет", null, false, new CharacteristicRules { Min = 0 })).Read<CharacteristicDto>();
        var type = await admin.PostJson("/api/asset-types", new CreateAssetTypeRequest($"special_{suffix}", $"Спецтехника {suffix}", null)).Read<AssetTypeDto>();
        (await admin.PutJson($"/api/asset-types/{type.Id}/draft", new SaveDraftRequest([new DraftItemRequest(age.Id, true, null)]))).EnsureSuccessStatusCode();
        (await admin.PostJson($"/api/asset-types/{type.Id}/draft/publish", new { })).EnsureSuccessStatusCode();
        return (type.Name, age.Code);
    }

    [GeneratedRegex(@"/catalog/products/(\d+)")]
    private static partial Regex ProductUrl();
}
