using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Acceptance scenario E1 in the browser (gate 1): the admin creates the dictionary «Цвет», the characteristics
/// «Цвет», «Возраст», «В собственности» and the asset type «Спецтехника» with them; the type is at once offered in a product.
/// </summary>
public sealed class E1NewAssetTypeScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Admin_creates_an_asset_type_without_a_release_and_it_is_available_in_a_product()
    {
        var suffix = TestJson.Unique(6);
        var page = await browser.SignInAsync(api, "hq.admin");

        // Справочник «Цвет» со значением.
        await page.GotoAsync("/reference/dictionaries");
        await page.GetByRole(AriaRole.Button, new() { Name = "Новый справочник" }).ClickAsync();
        var sheet = page.GetByRole(AriaRole.Dialog);
        await page.Locator("#dict-name").FillAsync("Цвет");
        await page.Locator("#dict-code").FillAsync($"color-{suffix}");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Создать справочник" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Цвет", Level = 1 })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Добавить запись" }).ClickAsync();
        await page.Locator("#entry-code").FillAsync("yellow");
        await page.Locator("#entry-name").FillAsync("Жёлтый");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Добавить", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Cell, new() { Name = "Жёлтый", Exact = true })).ToBeVisibleAsync();

        // Характеристики «Цвет» (справочник), «Возраст» (число), «В собственности» (галочка).
        await page.GotoAsync("/catalog/characteristics");
        await CreateCharacteristicAsync(page, "Цвет", $"color_{suffix}", "Справочник", () => page.Locator("#chr-dictionary").ChooseAsync($"color-{suffix}"));
        await CreateCharacteristicAsync(page, "Возраст", $"age_{suffix}", "Целое", async () =>
        {
            await page.Locator("#chr-min").FillAsync("0");
            await page.Locator("#chr-unit").FillAsync("лет");
        });
        await CreateCharacteristicAsync(page, "В собственности", $"owned_{suffix}", "Да / нет");

        // Вид «Спецтехника» с ними; «Возраст» обязателен; схема опубликована.
        await page.GotoAsync("/catalog/asset-types");
        await page.GetByRole(AriaRole.Button, new() { Name = "Создать", Exact = true }).ClickAsync();
        await page.Locator("#type-name").FillAsync($"Спецтехника {suffix}");
        await page.Locator("#type-code").FillAsync($"special_{suffix}");
        await sheet.GetByRole(AriaRole.Button, new() { Name = "Создать", Exact = true }).ClickAsync();
        await Expect(page.GetByTestId("schema-status")).ToContainTextAsync("черновик");
        foreach (var code in new[] { $"color_{suffix}", $"age_{suffix}", $"owned_{suffix}" })
        {
            await page.GetByRole(AriaRole.Button, new() { Name = "Добавить характеристику" }).ClickAsync();
            await page.GetByLabel("Найти характеристику").FillAsync(code);
            await page.GetByRole(AriaRole.Option).First.ClickAsync();
            await Expect(page.GetByTestId($"schema-row-{code}")).ToBeVisibleAsync();
        }

        await page.GetByRole(AriaRole.Switch, new() { Name = "Обязательна: Возраст" }).ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Опубликовать схему" }).ClickAsync();
        await Expect(page.GetByTestId("schema-status")).ToContainTextAsync("опубликована");

        var owner = await browser.SignInAsync(api, "product.owner");
        await owner.GotoAsync(new Uri(page.Url).PathAndQuery);
        await owner.GetByRole(AriaRole.Button, new() { Name = "Изменить схему", Exact = true }).ClickAsync();
        await owner.GetByRole(AriaRole.Switch, new() { Name = "Регистрация", Exact = true }).ClickAsync();
        await owner.GetByRole(AriaRole.Button, new() { Name = "Опубликовать схему" }).ClickAsync();
        await Expect(owner.GetByTestId("schema-status")).ToContainTextAsync("v2 · опубликована");
        await Expect(owner.GetByRole(AriaRole.Switch, new() { Name = "Регистрация", Exact = true })).ToBeCheckedAsync();

        // Вид сразу доступен в продукте: продуктолог видит его в списке видов имущества черновика.
        await owner.GotoAsync("/catalog/products");
        await owner.GetByRole(AriaRole.Link, new() { Name = "Новый продукт" }).ClickAsync();
        await owner.Locator("#product-name").FillAsync($"Проверка вида {suffix}");
        await owner.Locator("#product-code").FillAsync($"check_{suffix}");
        await owner.GetByRole(AriaRole.Button, new() { Name = "Создать", Exact = true }).ClickAsync();
        await owner.GetByRole(AriaRole.Tab, new() { Name = "Имущество" }).ClickAsync();
        var assetTypes = owner.GetByRole(AriaRole.Combobox, new() { Name = "Добавить вид имущества" });
        await assetTypes.PressAsync("ArrowDown");
        await Expect(owner.GetByRole(AriaRole.Option, new() { Name = $"Спецтехника {suffix}", Exact = true })).ToHaveCountAsync(1);
    }

    private static async Task CreateCharacteristicAsync(IPage page, string name, string code, string type, Func<Task>? details = null)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = "Новая характеристика" }).ClickAsync();
        await page.Locator("#chr-name").FillAsync(name);
        await page.Locator("#chr-code").FillAsync(code);
        await page.GetByRole(AriaRole.Radio, new() { Name = type }).ClickAsync();
        if (details is not null)
        {
            await details();
        }

        await page.GetByRole(AriaRole.Button, new() { Name = "Создать", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Характеристики", Exact = true })).ToBeVisibleAsync();

        // The register is shared with the other tests (and the demo seed), so the new row may be past the first page.
        await page.GetByRole(AriaRole.Searchbox, new() { Name = "Поиск" }).FillAsync(code);
        await Expect(page.GetByRole(AriaRole.Cell, new() { Name = code, Exact = true })).ToBeVisibleAsync();
    }
}
