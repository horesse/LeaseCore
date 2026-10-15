using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// PER-1–5 in the party design (canvas P1–P10): a manager creates an organization on its own page while the UNP is
/// checked for a duplicate on the fly, a second attempt with the same UNP leads to the existing card, the edit on the
/// edit page shows up in the history as «было / стало», the card opens as of its creation, the party becomes a client
/// through «Новый клиент», and the clients register keeps its kind tab and filter chip in the address.
/// </summary>
public sealed class PartiesScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Manager_creates_a_party_after_the_duplicate_check_and_reads_its_history()
    {
        var unp = "19" + TestJson.Unique(7);
        var name = $"ООО «Лес {unp}»";
        var page = await browser.SignInAsync(api, "minsk1.manager");
        var sections = page.GetByRole(AriaRole.Tablist, new() { Name = "Разделы формы" });

        // Организация: УНП проверяется на дубль сам, как только введён целиком.
        await page.GotoAsync("/parties/new");
        await Expect(page.GetByRole(AriaRole.Radio, new() { Name = "Организация" })).ToHaveAttributeAsync("aria-checked", "true");
        await page.GetByLabel("УНП", new() { Exact = true }).FillAsync(unp);
        await Expect(page.GetByText("В базе такого лица нет, дубля не будет.")).ToBeVisibleAsync();
        await page.Locator("#org-name").FillAsync(name);
        await sections.GetByRole(AriaRole.Tab, new() { Name = "Руководитель" }).ClickAsync();
        await page.Locator("#org-head").FillAsync("Сосна П. П.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Создать лицо" }).ClickAsync();
        await Expect(page.GetByTestId("party-name")).ToHaveTextAsync(name);

        // Тот же УНП второй раз: карточка уже есть, создать нельзя, её можно открыть.
        await page.GotoAsync("/parties/new");
        await page.GetByLabel("УНП", new() { Exact = true }).FillAsync(unp);
        var duplicate = page.GetByRole(AriaRole.Alert).Filter(new() { HasText = "Это лицо уже есть" });
        await Expect(duplicate).ToContainTextAsync(name);
        await Expect(page.GetByRole(AriaRole.Button, new() { Name = "Создать лицо" })).ToBeDisabledAsync();
        await duplicate.GetByRole(AriaRole.Link, new() { Name = "Открыть карточку" }).ClickAsync();
        await Expect(page.GetByTestId("party-name")).ToHaveTextAsync(name);

        // Правка руководителя на своей странице попадает в историю как «было / стало».
        await page.GetByRole(AriaRole.Link, new() { Name = "Изменить" }).ClickAsync();
        await sections.GetByRole(AriaRole.Tab, new() { Name = "Руководитель" }).ClickAsync();
        await page.Locator("#org-head").FillAsync("Дуб Д. Д.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить изменения" }).ClickAsync();
        await Expect(page.GetByTestId("party-name")).ToHaveTextAsync(name);
        await page.GetByRole(AriaRole.Tablist, new() { Name = "Разделы лица" }).GetByRole(AriaRole.Tab, new() { Name = "История" }).ClickAsync();
        var diff = page.GetByTestId("history-diff");
        await Expect(diff.GetByRole(AriaRole.Row).Filter(new() { HasText = "Руководитель" })).ToContainTextAsync("Сосна П. П.");
        await Expect(diff.GetByRole(AriaRole.Row).Filter(new() { HasText = "Руководитель" })).ToContainTextAsync("Дуб Д. Д.");

        // Карточка на момент создания: прежний руководитель.
        var versions = page.GetByRole(AriaRole.List, new() { Name = "Версии" });
        await versions.GetByRole(AriaRole.Button).Last.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Открыть карточку на этот момент" }).ClickAsync();
        await Expect(page.GetByText("так она выглядела в этот момент")).ToBeVisibleAsync();
        await Expect(page.GetByText("Сосна П. П.").First).ToBeVisibleAsync();
        await Expect(page.GetByText("Дуб Д. Д.")).ToHaveCountAsync(0);

        // «Новый клиент»: лицо находится по УНП и становится клиентом.
        await page.GotoAsync("/clients/new");
        await page.GetByLabel("Поиск лица").FillAsync(unp);
        var found = page.GetByRole(AriaRole.Radiogroup, new() { Name = "Найденные лица" }).GetByRole(AriaRole.Radio);
        await Expect(found).ToHaveCountAsync(1);
        await Expect(found).ToContainTextAsync("пока не клиент");
        await found.ClickAsync();
        await page.GetByRole(AriaRole.Button, new() { Name = "Сделать клиентом" }).ClickAsync();
        await Expect(page.GetByTestId("party-name")).ToHaveTextAsync(name);
        await Expect(page.GetByTestId("compliance-status")).ToBeVisibleAsync();

        // Реестр клиентов: вкладка типа и чип «Проверка» попадают в адрес страницы.
        await page.GotoAsync("/clients");
        var kinds = page.GetByRole(AriaRole.Tablist, new() { Name = "Тип клиента" });
        await kinds.GetByRole(AriaRole.Tab, new() { Name = "Организации" }).ClickAsync();
        await Expect(kinds.GetByRole(AriaRole.Tab, new() { Name = "Организации" })).ToHaveAttributeAsync("aria-selected", "true");
        await page.GetByRole(AriaRole.Button, new() { Name = "Проверка" }).ClickAsync();
        await page.GetByRole(AriaRole.Dialog, new() { Name = "Проверка" }).GetByRole(AriaRole.Menuitemradio).First.ClickAsync();
        await Expect(page.GetByTestId("filter-chip")).ToContainTextAsync("Проверка:");
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("/clients\\?.*kind=Organization"));
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("compliance="));
    }
}
