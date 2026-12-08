using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Reference.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

public sealed class BulkItemUpdateScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Changing_the_color_replaces_it_only_on_selected_vehicles_and_persists_after_reload()
    {
        var catalog = await ApplicationCatalog.ArrangeAsync(api, assetTypeName: "Легковой автомобиль");
        using var admin = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        await admin.PostJson($"/api/dictionaries/{catalog.ColorDictionary}/entries",
            new CreateEntryRequest("blue", "Синий", 2, new DateOnly(2020, 1, 1), null, null)).Read<EntryDto>();
        await admin.PostJson($"/api/dictionaries/{catalog.ColorDictionary}/entries",
            new CreateEntryRequest("white", "Белый", 3, new DateOnly(2020, 1, 1), null, null)).Read<EntryDto>();
        var document = catalog.Document();
        var third = document.ItemList[0] with { Characteristics = new JsonObject { [catalog.Age] = 3 } };
        var application = await manager.PostJson("/api/applications",
            new CreateApplicationRequest(catalog.ProductId, document with { Items = [.. document.ItemList, third] })).Read<ApplicationDto>();
        var path = $"/applications/{application.Id}";

        var page = await browser.SignInAsync(api, "minsk1.manager");
        await page.GotoAsync(path);
        var itemsButton = page.GetByRole(AriaRole.Navigation, new() { Name = "Разделы заявления" })
            .GetByRole(AriaRole.Button, new() { Name = "Предметы" });
        await itemsButton.ClickAsync();
        var table = page.GetByRole(AriaRole.Table, new() { Name = "Список предметов лизинга" });
        var first = table.GetByRole(AriaRole.Row).Nth(1);
        var second = table.GetByRole(AriaRole.Row).Nth(2);
        var thirdRow = table.GetByRole(AriaRole.Row).Nth(3);
        await first.GetByRole(AriaRole.Checkbox).CheckAsync();
        await thirdRow.GetByRole(AriaRole.Checkbox).CheckAsync();

        var open = page.GetByRole(AriaRole.Button, new() { Name = "Массовое редактирование" });
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Массовое редактирование" });
        var check = dialog.GetByRole(AriaRole.Button, new() { Name = "Проверить изменения" });
        var apply = dialog.GetByRole(AriaRole.Button, new() { Name = "Применить к черновику" });
        var preview = dialog.GetByRole(AriaRole.Table, new() { Name = "Предпросмотр изменений" });
        await open.ClickAsync();
        await Expect(check).ToBeDisabledAsync();
        await Expect(NewValue(dialog, "Цвет")).ToHaveCountAsync(0);
        await AddFieldAsync(dialog, "Цвет");
        await check.ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Alert)).ToContainTextAsync("Проверьте значения");
        await Expect(dialog.GetByText("Укажите новое значение.")).ToBeVisibleAsync();
        await Expect(apply).ToHaveCountAsync(0);
        await NewValue(dialog, "Цвет").ChooseAsync("blue");
        await Action(dialog, "Цвет").ChooseAsync("fill");
        await check.ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Status)).ToContainTextAsync("Изменится 1 из 2");
        await Expect(preview.GetByRole(AriaRole.Rowheader)).ToHaveTextAsync("№ 3");
        await apply.ClickAsync();
        await Expect(first.GetByRole(AriaRole.Cell, new() { Name = "Зелёный", Exact = true })).ToBeVisibleAsync();
        await Expect(thirdRow.GetByRole(AriaRole.Cell, new() { Name = "Синий", Exact = true })).ToBeVisibleAsync();

        await open.ClickAsync();
        await AddFieldAsync(dialog, "Цвет");
        await NewValue(dialog, "Цвет").ChooseAsync("white");
        await ScreenshotAsync(dialog, "bulk-edit-fields.png");
        await check.ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Status)).ToContainTextAsync("Изменится 2 из 2");
        await Expect(preview.GetByRole(AriaRole.Row).Nth(1).GetByRole(AriaRole.Cell)).ToHaveTextAsync(["Цвет", "Зелёный", "Белый"]);
        await Expect(preview.GetByRole(AriaRole.Row).Nth(2).GetByRole(AriaRole.Cell)).ToHaveTextAsync(["Цвет", "Синий", "Белый"]);
        await Expect(apply).ToBeEnabledAsync();
        await ScreenshotAsync(dialog, "bulk-edit-preview.png");
        await apply.ClickAsync();
        await Expect(first.GetByRole(AriaRole.Cell, new() { Name = "Белый", Exact = true })).ToBeVisibleAsync();
        await Expect(second.GetByRole(AriaRole.Cell, new() { Name = "Зелёный", Exact = true })).ToBeVisibleAsync();

        await open.ClickAsync();
        await AddFieldAsync(dialog, "Цвет");
        await NewValue(dialog, "Цвет").ChooseAsync("white");
        await check.ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Alert)).ToContainTextAsync("Выбранные операции не меняют");
        await Expect(apply).ToHaveCountAsync(0);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Отмена" }).ClickAsync();

        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить", Exact = true }).ClickAsync();
        await Expect(page.GetByTestId("save-state")).ToContainTextAsync("Сохранено");
        var saved = await manager.GetJson<ApplicationDto>($"/api{path}");
        Assert.Equal(["white", "green", "white"], saved.Document.ItemList.Select(item => item.Characteristics![catalog.Color]?.GetValue<string>()));
        Assert.Equal([1, 7, 3], saved.Document.ItemList.Select(item => item.Characteristics![catalog.Age]!.GetValue<int>()));

        await page.ReloadAsync();
        await itemsButton.ClickAsync();
        await Expect(first.GetByRole(AriaRole.Cell, new() { Name = "Белый", Exact = true })).ToBeVisibleAsync();
        await Expect(second.GetByRole(AriaRole.Cell, new() { Name = "Зелёный", Exact = true })).ToBeVisibleAsync();
        await Expect(thirdRow.GetByRole(AriaRole.Cell, new() { Name = "Белый", Exact = true })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task Bulk_update_respects_dependent_choices_and_can_explicitly_write_false()
    {
        var catalog = await ApplicationCatalog.ArrangeAsync(api);
        using var admin = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var on = new DateOnly(2020, 1, 1);
        await admin.PostJson($"/api/dictionaries/{catalog.ColorDictionary}/entries",
            new CreateEntryRequest("blue", "Синий", 2, on, null, null)).Read<EntryDto>();
        var shades = $"shade_{TestJson.Unique(6)}";
        (await admin.PostJson("/api/dictionaries", new CreateDictionaryRequest(shades, "Оттенки", true))).EnsureSuccessStatusCode();
        var shadeEntries = $"/api/dictionaries/{shades}/entries";
        var blue = await admin.PostJson(shadeEntries, new CreateEntryRequest("blue", "Синий", 1, on, null, null)).Read<EntryDto>();
        var green = await admin.PostJson(shadeEntries, new CreateEntryRequest("green", "Зелёный", 2, on, null, null)).Read<EntryDto>();
        await admin.PostJson(shadeEntries, new CreateEntryRequest("ocean", "Морской", 3, on, null, blue.Id)).Read<EntryDto>();
        await admin.PostJson(shadeEntries, new CreateEntryRequest("forest", "Лесной", 4, on, null, green.Id)).Read<EntryDto>();
        var shade = await admin.PostJson("/api/characteristics",
            new SaveCharacteristicRequest(shades, "Оттенок", CharacteristicType.Dictionary, shades, null, null, false, null)).Read<CharacteristicDto>();
        var metallic = await admin.PostJson("/api/characteristics",
            new SaveCharacteristicRequest($"metallic_{TestJson.Unique(6)}", "Металлик", CharacteristicType.Boolean, null, null, null, false, null))
            .Read<CharacteristicDto>();
        var previous = await admin.GetJson<SchemaVersionDto>($"/api/asset-schemas/{catalog.SchemaVersionId}");
        var schemaPath = $"/api/asset-types/{catalog.TypeId}/draft";
        (await admin.PostJson(schemaPath, new { })).EnsureSuccessStatusCode();
        (await admin.PutJson(schemaPath, new SaveDraftRequest([
            .. previous.Items.Select(item => new DraftItemRequest(item.CharacteristicId, item.Required, item.Group)),
            new DraftItemRequest(shade.Id, false, null, RequiredWhen: $"coalesce([item.chr.{metallic.Code}], false)", DependsOn: catalog.Color),
            new DraftItemRequest(metallic.Id, false, null),
        ]))).EnsureSuccessStatusCode();
        var schema = await admin.PostJson($"{schemaPath}/publish", new { }).Read<SchemaVersionDto>();

        var document = catalog.Document();
        var first = document.ItemList[0] with
        {
            SchemaVersionId = schema.Id,
            Characteristics = new JsonObject { [catalog.Age] = 1, [catalog.Color] = "green", [shade.Code] = "forest", [metallic.Code] = true },
        };
        var second = document.ItemList[1] with { SchemaVersionId = schema.Id, Characteristics = new JsonObject { [catalog.Age] = 7 } };
        var application = await manager.PostJson("/api/applications",
            new CreateApplicationRequest(catalog.ProductId, document with { Items = [first, second, document.ItemList[0]] })).Read<ApplicationDto>();
        var path = $"/applications/{application.Id}";
        var page = await browser.SignInAsync(api, "minsk1.manager");
        await page.GotoAsync(path);
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Разделы заявления" })
            .GetByRole(AriaRole.Button, new() { Name = "Предметы" }).ClickAsync();
        var row1 = page.GetByRole(AriaRole.Checkbox, new() { Name = "Выбрать предмет 1", Exact = true });
        var row2 = page.GetByRole(AriaRole.Checkbox, new() { Name = "Выбрать предмет 2", Exact = true });
        var row3 = page.GetByRole(AriaRole.Checkbox, new() { Name = "Выбрать предмет 3", Exact = true });
        await row1.CheckAsync();
        await row2.CheckAsync();
        await row3.CheckAsync();

        var open = page.GetByRole(AriaRole.Button, new() { Name = "Массовое редактирование" });
        var dialog = page.GetByRole(AriaRole.Dialog, new() { Name = "Массовое редактирование" });
        var check = dialog.GetByRole(AriaRole.Button, new() { Name = "Проверить изменения" });
        var apply = dialog.GetByRole(AriaRole.Button, new() { Name = "Применить к черновику" });
        await open.ClickAsync();
        await AddFieldAsync(dialog, "Цвет");
        var picker = FieldPicker(dialog);
        await picker.PressAsync("ArrowDown");
        await Expect(page.GetByRole(AriaRole.Option, new() { Name = "Оттенок", Exact = true })).ToHaveCountAsync(0);
        await picker.PressAsync("Escape");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Отмена" }).ClickAsync();
        await row3.UncheckAsync();

        await open.ClickAsync();
        await AddFieldAsync(dialog, "Металлик");
        await Action(dialog, "Металлик").ChooseAsync("fill");
        await NewValue(dialog, "Металлик").ChooseAsync("false");
        await check.ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Alert)).ToContainTextAsync("Нужно исправить данные");
        await Expect(dialog.GetByRole(AriaRole.List, new() { Name = "Ошибки проверки" })).ToContainTextAsync("Предмет № 2");
        await Expect(apply).ToBeDisabledAsync();
        await ScreenshotAsync(dialog, "bulk-edit-validation.png");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Исправить цвет" }).ClickAsync();
        await Action(dialog, "Цвет").ChooseAsync("fill");
        await NewValue(dialog, "Цвет").ChooseAsync("blue");
        await AddFieldAsync(dialog, "Оттенок");
        await Action(dialog, "Оттенок").ChooseAsync("fill");
        await NewValue(dialog, "Оттенок").ChooseAsync("ocean");
        await check.ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Status)).ToContainTextAsync("Изменится 1 из 2");
        await apply.ClickAsync();
        var table = page.GetByRole(AriaRole.Table, new() { Name = "Список предметов лизинга" });
        await Expect(table.GetByRole(AriaRole.Row).Nth(1)).ToContainTextAsync("Лесной");
        await Expect(table.GetByRole(AriaRole.Row).Nth(2)).ToContainTextAsync("Морской");

        await open.ClickAsync();
        await AddFieldAsync(dialog, "Цвет");
        await NewValue(dialog, "Цвет").ChooseAsync("blue");
        await check.ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.List, new() { Name = "Ошибки проверки" })).ToContainTextAsync("«Оттенок»: обязательное значение.");
        await Expect(apply).ToBeDisabledAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Назад" }).ClickAsync();
        await AddFieldAsync(dialog, "Металлик");
        await NewValue(dialog, "Металлик").ChooseAsync("false");
        await check.ClickAsync();
        await Expect(dialog.GetByRole(AriaRole.Status)).ToContainTextAsync("Изменится 1 из 2");
        await apply.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить", Exact = true }).ClickAsync();
        await Expect(page.GetByTestId("save-state")).ToContainTextAsync("Сохранено");
        var saved = await manager.GetJson<ApplicationDto>($"/api{path}");
        var updated = saved.Document.ItemList.Take(2).Select(item => item.Characteristics!).ToArray();
        Assert.All(updated, values =>
        {
            Assert.Equal("blue", values[catalog.Color]!.GetValue<string>());
            Assert.False(values[metallic.Code]!.GetValue<bool>());
        });
        Assert.Null(updated[0][shade.Code]);
        Assert.Equal("ocean", updated[1][shade.Code]!.GetValue<string>());
        Assert.Equal("green", saved.Document.ItemList[2].Characteristics![catalog.Color]!.GetValue<string>());
        Assert.Equal(catalog.SchemaVersionId, saved.Document.ItemList[2].SchemaVersionId);
    }

    private static ILocator FieldPicker(ILocator dialog) => dialog.GetByRole(AriaRole.Combobox, new() { Name = "Добавить поле", Exact = true });

    private static Task AddFieldAsync(ILocator dialog, string title) => FieldPicker(dialog).ChooseAsync(title, byLabel: true);

    private static ILocator Action(ILocator dialog, string title) =>
        dialog.GetByRole(AriaRole.Combobox, new() { Name = $"Действие — {title}", Exact = true });

    private static ILocator NewValue(ILocator dialog, string title) =>
        dialog.GetByRole(AriaRole.Combobox, new() { NameRegex = new Regex($"Новое значение.*{Regex.Escape(title)}$") });

    private static async Task ScreenshotAsync(ILocator dialog, string name)
    {
        if (Environment.GetEnvironmentVariable("LEASECORE_SCREENSHOTS") is { Length: > 0 } folder)
        {
            await dialog.ScreenshotAsync(new() { Path = Path.Combine(folder, name), Animations = ScreenshotAnimations.Disabled });
        }
    }
}
