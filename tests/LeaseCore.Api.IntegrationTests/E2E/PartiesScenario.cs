using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// PER-1–5 in the new party design (вне ТЗ): a manager creates an organization after the duplicate check, a second
/// attempt with the same UNP leads to the existing card, the edit shows up in the history as «было / стало», the card
/// opens as of its creation, and the register finds the party through its role tab and a filter chip.
/// </summary>
public sealed class PartiesScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Manager_creates_a_party_after_the_duplicate_check_and_reads_its_history()
    {
        var unp = "19" + TestJson.Unique(7);
        var name = $"ООО «Лес {unp}»";
        var page = await browser.SignInAsync(api, "minsk1.manager");

        // Юрлицо: сначала УНП и проверка на дубль, потом реквизиты.
        await page.GotoAsync("/parties/new");
        await page.GetByRole(AriaRole.Radio, new() { Name = "Юрлицо" }).ClickAsync();
        await page.GetByLabel("УНП", new() { Exact = true }).FillAsync(unp);
        await page.GetByRole(AriaRole.Button, new() { Name = "Проверить" }).ClickAsync();
        await Expect(page.GetByText("Такого лица нет, можно заполнять")).ToBeVisibleAsync();
        await page.Locator("#org-name").FillAsync(name);
        await page.Locator("#org-head").FillAsync("Сосна П. П.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Создать лицо" }).ClickAsync();
        await Expect(page.GetByTestId("party-name")).ToHaveTextAsync(name);

        // Тот же УНП второй раз: карточка уже есть, её можно открыть.
        await page.GotoAsync("/parties/new");
        await page.GetByRole(AriaRole.Radio, new() { Name = "Юрлицо" }).ClickAsync();
        await page.GetByLabel("УНП", new() { Exact = true }).FillAsync(unp);
        await page.GetByRole(AriaRole.Button, new() { Name = "Проверить" }).ClickAsync();
        var duplicate = page.GetByRole(AriaRole.Alert);
        await Expect(duplicate).ToContainTextAsync("Это лицо уже есть");
        await Expect(duplicate).ToContainTextAsync(name);
        await duplicate.GetByRole(AriaRole.Link, new() { Name = "Открыть карточку" }).ClickAsync();
        await Expect(page.GetByTestId("party-name")).ToHaveTextAsync(name);

        // Правка руководителя попадает в историю как «было / стало».
        await page.GetByRole(AriaRole.Button, new() { Name = "Изменить" }).ClickAsync();
        await page.Locator("#org-head").FillAsync("Дуб Д. Д.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Изменить" })).ToBeVisibleAsync();
        var tabs = page.GetByRole(AriaRole.Navigation, new() { Name = "Разделы лица" });
        await tabs.GetByRole(AriaRole.Button, new() { Name = "История" }).ClickAsync();
        var diff = page.GetByTestId("history-diff");
        await Expect(diff.GetByRole(AriaRole.Row).Filter(new() { HasText = "Руководитель" })).ToContainTextAsync("Сосна П. П.");
        await Expect(diff.GetByRole(AriaRole.Row).Filter(new() { HasText = "Руководитель" })).ToContainTextAsync("Дуб Д. Д.");

        // Карточка на момент создания: прежний руководитель.
        var versions = page.GetByRole(AriaRole.List, new() { Name = "Версии" });
        await versions.GetByRole(AriaRole.Button).Last.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Открыть карточку на этот момент" }).ClickAsync();
        await Expect(page.GetByText("так она выглядела в этот момент")).ToBeVisibleAsync();
        await Expect(page.GetByText("Сосна П. П.")).ToBeVisibleAsync();
        await Expect(page.GetByText("Дуб Д. Д.")).ToHaveCountAsync(0);

        // Реестр: вкладка ролей и чип «Тип» попадают в адрес страницы.
        await page.GotoAsync("/parties");
        var roles = page.GetByRole(AriaRole.Navigation, new() { Name = "Роли" });
        await roles.GetByRole(AriaRole.Button, new() { Name = "Клиенты" }).ClickAsync();
        await Expect(roles.GetByRole(AriaRole.Button, new() { Name = "Клиенты" })).ToHaveAttributeAsync("aria-current", "page");
        await page.GetByRole(AriaRole.Button, new() { Name = "Тип" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = "Тип" }).GetByText("Юрлицо").ClickAsync();
        await page.Keyboard.PressAsync("Escape");
        await Expect(page.GetByTestId("filter-chip")).ToContainTextAsync("Тип:Юрлицо");
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("role=Client.*kind=Organization|kind=Organization.*role=Client"));
    }
}
