using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Reference.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// The ⋯ menu of a user dictionary in the browser (вне ТЗ): rename keeps the code, an unused dictionary is deleted after
/// its code is typed, a used one cannot be deleted and once archived is not offered for a new characteristic.
/// </summary>
public sealed class DictionaryActionsScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Admin_renames_deletes_an_unused_dictionary_and_archives_a_used_one()
    {
        var suffix = TestJson.Unique(6);
        using var client = await api.CreateClientAsync("hq.admin");
        var unused = $"purpose-{suffix}";
        var used = $"paint-{suffix}";
        (await client.PostJson("/api/dictionaries", new CreateDictionaryRequest(unused, "Цель", false))).EnsureSuccessStatusCode();
        (await client.PostJson("/api/dictionaries", new CreateDictionaryRequest(used, $"Окраска {suffix}", false))).EnsureSuccessStatusCode();
        (await client.PostJson("/api/characteristics", new SaveCharacteristicRequest(
            $"paint_{suffix}", "Окраска", CharacteristicType.Dictionary, used, null, null, false, null))).EnsureSuccessStatusCode();
        var page = await browser.SignInAsync(api, "hq.admin");
        var menu = page.GetByRole(AriaRole.Button, new() { Name = "Действия со справочником" });

        // Переименование: код остаётся прежним.
        await page.GotoAsync($"/reference/dictionaries/{unused}");
        await menu.ClickAsync();
        await page.GetByRole(AriaRole.Menuitem, new() { Name = "Переименовать" }).ClickAsync();
        await page.Locator("#dict-rename").FillAsync($"Цель приобретения {suffix}");
        await Expect(page.GetByText("Было: «Цель»")).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = $"Цель приобретения {suffix}", Level = 1 })).ToBeVisibleAsync();

        // Удаление неиспользуемого: кнопка активна только после ввода кода.
        await menu.ClickAsync();
        await page.GetByRole(AriaRole.Menuitem, new() { Name = "Удалить" }).ClickAsync();
        var confirm = page.GetByRole(AriaRole.Button, new() { Name = "Удалить справочник" });
        await Expect(confirm).ToBeDisabledAsync();
        await page.Locator("#dict-confirm").FillAsync(unused);
        await confirm.ClickAsync();
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/reference/dictionaries$"));
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = $"Цель приобретения {suffix}" })).ToHaveCountAsync(0);

        // Используемый: удалить нельзя, «Где используется» показывает характеристику, архив убирает его из выбора.
        await page.GotoAsync($"/reference/dictionaries/{used}");
        await menu.ClickAsync();
        await Expect(page.GetByRole(AriaRole.Menuitem, new() { Name = "Удалить" })).ToBeDisabledAsync();
        await page.GetByRole(AriaRole.Menuitem, new() { Name = "Где используется" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Link, new() { Name = "Характеристика «Окраска»" })).ToBeVisibleAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "В архив" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Dialog).GetByRole(AriaRole.Button, new() { Name = "Вернуть" })).ToBeVisibleAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.GetByText("В архиве", new() { Exact = true })).ToBeVisibleAsync();

        await page.GotoAsync("/catalog/characteristics");
        await page.GetByRole(AriaRole.Button, new() { Name = "Новая характеристика" }).ClickAsync();
        await page.GetByRole(AriaRole.Radio, new() { Name = "Справочник" }).ClickAsync();
        await Expect(page.Locator("#chr-dictionary option", new() { HasText = used })).ToHaveCountAsync(0);
    }
}
