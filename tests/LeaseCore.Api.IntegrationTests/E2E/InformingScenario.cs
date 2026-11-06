using LeaseCore.Contracts.Endpoints;
using LeaseCore.Informing.Domain;
using LeaseCore.Informing.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Informing in the browser (design I2 subscription, I4 template, I5 journal, I6 letter): the administrator writes a
/// template with tags, subscribes the product's clients to «Договор заключён», checks the subscription on a contract, and
/// finds the letter that went in the journal, in its modal and on the contract's «Письма» tab.
/// </summary>
public sealed class InformingScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Administrator_subscribes_a_product_to_a_concluded_contract_and_reads_the_letter_in_the_journal()
    {
        var suffix = TestJson.Unique(6);
        var email = $"client{TestJson.Unique(8)}@example.by";
        var setup = await ApplicationCatalog.ArrangeAsync(api, clientEmail: email);
        var page = await browser.SignInAsync(api, "hq.admin");

        // The template: subject and text with tags; the tag check lists what the event knows.
        await page.GotoAsync("/informing/templates/new");
        await page.Locator("#name").FillAsync($"Договор заключён {suffix}");
        await page.Locator("#subject").FillAsync("Договор {{contract.number}} заключён");
        await page.Locator("#body").FillAsync("Здравствуйте, {{client.contactName}}!\n\nДоговор {{contract.number}} от {{contract.date}} заключён.");
        await page.GetByRole(AriaRole.Combobox, new() { Name = "Событие" }).SelectOptionAsync("ContractConcluded");
        await Expect(page.GetByRole(AriaRole.Region, new() { Name = "Проверка тегов" })).ToContainTextAsync("3 из 3");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await page.WaitForURLAsync(url => System.Text.RegularExpressions.Regex.IsMatch(url, @"/informing/templates/\d+$"));

        // The subscription, opened from the product's «Информирование» tab, so it is bound to the product.
        await page.GotoAsync($"/catalog/products/{setup.ProductId}?tab=informing");
        await page.GetByRole(AriaRole.Link, new() { Name = "Новая подписка для продукта" }).ClickAsync();
        await page.Locator("#name").FillAsync($"Договор заключён {suffix}");
        await page.Locator("#event").SelectOptionAsync("ContractConcluded");
        await page.Locator("#template").SelectOptionAsync(new SelectOptionValue { Label = $"Договор заключён {suffix}" });
        await page.Locator("#mode").SelectOptionAsync("Urgent");
        var readout = page.GetByTestId("readout");
        await Expect(readout).ToContainTextAsync($"Сразу при событии, по договорам продуктов «{setup.ProductName}»");
        await Expect(readout).ToContainTextAsync($"сразу отправить письмо клиенту «Договор заключён {suffix}»");
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Сохранить" }).ClickAsync();
        await Expect(dialog).ToBeHiddenAsync();
        var subscription = page.GetByTestId("subscription-row").Filter(new() { HasText = $"Договор заключён {suffix}" });
        await Expect(subscription).ToContainTextAsync("Срочно");

        // A contract of the product: the letter goes at once.
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();

        // «Проверить на договоре»: the letter as it would go now.
        await subscription.GetByRole(AriaRole.Link, new() { Name = $"Договор заключён {suffix}" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Проверить на договоре" }).ClickAsync();
        await dialog.GetByRole(AriaRole.Textbox, new() { Name = "Номер договора" }).FillAsync(contract.Number);
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Проверить", Exact = true }).ClickAsync();
        var preview = page.GetByTestId("preview");
        await Expect(preview).ToContainTextAsync("Условие выполняется: письмо уйдёт.");
        await Expect(preview).ToContainTextAsync($"Договор {contract.Number} заключён");

        using var admin = await api.CreateClientAsync("hq.admin");
        var letters = await Eventually.Async(
            () => admin.GetJson<LetterPage>($"/api/informing/letters?contractId={contract.Id}"),
            p => p.Items.Any(l => l.Status == LetterStatus.Sent));
        Assert.Equal(LetterStatus.Sent, Assert.Single(letters.Items).Status);

        await page.GotoAsync($"/informing/letters?q={contract.Number}");
        var row = page.GetByTestId("letter-row");
        await Expect(row).ToHaveCountAsync(1);
        await Expect(row).ToContainTextAsync("Доставлено");
        await Expect(row).ToContainTextAsync($"Договор {contract.Number} заключён");
        await row.ClickAsync();
        await Expect(page.GetByRole(AriaRole.Article, new() { Name = "Письмо" })).ToContainTextAsync($"Здравствуйте, {setup.Client.DisplayName}!");
        await Expect(page.GetByRole(AriaRole.Region, new() { Name = "Ход письма" })).ToContainTextAsync("Принято почтовым сервером");

        await page.GotoAsync($"/contracts/{contract.Id}?tab=letters");
        await Expect(page.GetByTestId("letter-row")).ToContainTextAsync("Доставлено");
    }
}
