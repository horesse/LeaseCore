using LeaseCore.Contracts.Endpoints;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Reference.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Acceptance scenario E4 in the browser: after the contract is signed the client is renamed and the dictionary value
/// of an item is renamed. The contract keeps what it was signed with; the toggle «Показывать, что изменилось с тех
/// пор» shows what the card and the dictionary say today next to the values of the revision.
/// </summary>
public sealed class E4SnapshotScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Signed_contract_keeps_its_parties_and_dictionary_names_and_shows_what_changed_since()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api, age => new Pricing(PricingKind.Formula, 10, Expression: $"if([item.chr.{age}] > 5, 30, 10)"));
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var admin = await api.CreateClientAsync("hq.admin");
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();

        var client = setup.Client;
        var renamed = $"{client.Organization!.Name} Групп";
        (await manager.PutJson($"/api/parties/{client.Id}", new SavePartyRequest(
            client.Kind, null, client.Organization with { Name = renamed }, client.Unp, client.Roles, client.Contacts, client.Addresses, client.BankAccounts)))
            .EnsureSuccessStatusCode();
        (await admin.PutJson($"/api/dictionaries/{setup.ColorDictionary}/entries/{setup.GreenEntryId}", new UpdateEntryRequest("Тёмно-зелёный", 1)))
            .EnsureSuccessStatusCode();

        var page = await browser.SignInAsync(api, "minsk1.manager");
        await page.GotoAsync($"/contracts/{contract.Id}");

        // The revision: the client and the colour as they were at signing, the formula next to its result (FRM-8).
        await Expect(page.GetByTestId("contract-number")).ToHaveTextAsync(contract.Number);
        await page.GetByRole(AriaRole.Navigation, new() { Name = "Разделы договора" }).GetByRole(AriaRole.Button, new() { Name = "Условия" }).ClickAsync();
        await Expect(page.GetByTestId("snapshot-note")).ToContainTextAsync("Данные зафиксированы в редакции 1");
        var parties = page.GetByRole(AriaRole.Region, new() { Name = "Стороны" });
        await Expect(parties).ToContainTextAsync(client.DisplayName);
        await Expect(parties).Not.ToContainTextAsync(renamed);
        var items = page.GetByRole(AriaRole.Table, new() { Name = "Предметы лизинга" });
        await Expect(items).ToContainTextAsync("Зелёный");
        await Expect(items).Not.ToContainTextAsync("Тёмно-зелёный");
        await Expect(page.GetByTestId("formula-minAdvance").Last).ToContainTextAsync("> 5, 30, 10)");
        await Expect(page.GetByTestId("formula-minAdvance").Last).ToContainTextAsync("30");
        await Expect(page.GetByTestId("snapshot-change")).ToHaveCountAsync(0);

        // What changed since: shown next to the values, which stay as signed.
        await page.GetByRole(AriaRole.Switch, new() { Name = "Показывать, что изменилось с тех пор" }).ClickAsync();
        await Expect(parties.GetByTestId("snapshot-change")).ToHaveTextAsync($"Сейчас в карточке: {renamed}");
        await Expect(items.GetByTestId("snapshot-change").First).ToHaveTextAsync("В справочнике сейчас: «Тёмно-зелёный»");
        await Expect(parties).ToContainTextAsync(client.DisplayName);

        // The client's card has the new name; the contract register keeps the name of the contract.
        await page.GotoAsync("/contracts");
        var row = page.GetByRole(AriaRole.Row).Filter(new() { HasText = contract.Number });
        await Expect(row).ToContainTextAsync(client.DisplayName);
        await Expect(row).ToContainTextAsync("Подписан");
    }
}
