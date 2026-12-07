using System.Globalization;
using System.Text.Json.Nodes;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Search.Endpoints;
using LeaseCore.Search.Index;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using SearchPage = LeaseCore.Search.Endpoints.PagedResult<LeaseCore.Search.Endpoints.ContractHit>;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// Acceptance scenario E7 in the browser. A contract of «Гомель-1» is not seen from «Минск-1» in the register, in the
/// Ctrl+K search or by a direct link; the head of the Minsk region sees the Minsk branch and not Gomel, the head office
/// sees both; a Gomel client opens from Minsk as a card only (ORG-13). The agent partner makes its application in the form, sees it and its contract, the client's document as
/// a mask and no payments at all (ORG-4, ORG-6, ORG-8, ORG-9). The same through the API: <see cref="E7VisibilityTests"/>.
/// </summary>
public sealed class E7VisibilityScenario(ApiFixture api, Browser browser)
{
    private const string NotFound = "Запись не найдена или недоступна.";

    [Fact]
    public async Task Branch_region_head_office_and_agent_each_see_exactly_their_contracts()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var partner = await api.CreateClientAsync("agent.partner");
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        using var gomel1 = await api.CreateClientAsync("gomel1.manager");
        using var officer = await api.CreateClientAsync("compliance");
        using var hqApi = await api.CreateClientAsync("hq.admin");

        // «Гомель-1» has its own client and contract on the same product.
        var gomelClient = await gomel1.PostJson("/api/parties", PartyVisibilityTests.NewCompany("19" + TestJson.Unique(7))).Read<PartyDto>();
        var gomelDocument = setup.Document() with
        {
            Client = new ClientRef(gomelClient.Id),
            Items = [.. setup.Document().ItemList.Select(i => i with { SupplierId = null })],
            Participants = [],
        };
        var gomelContract = await ConcludeAsync(gomel1, hqApi, officer, gomelClient.Id, await gomel1.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, gomelDocument)).Read<ApplicationDto>());

        // The agent brings an individual client and fills the application in the form itself.
        var person = PartyVisibilityTests.NewPerson(out var lastName);
        var client = await partner.PostJson("/api/parties", person).Read<JsonObject>();
        var clientId = (long)client["id"]!;
        var document = Assert.IsType<string>(person.Person!.DocumentNumber);
        var agent = await browser.SignInAsync(api, "agent.partner");
        await Expect(agent.GetByRole(AriaRole.Navigation).GetByRole(AriaRole.Link, new() { Name = "Платежи" })).ToHaveCountAsync(0);
        await agent.GotoAsync("/applications/new");
        await agent.Locator("#new-product").ChooseAsync(setup.ProductName, byLabel: true);
        await agent.Locator("#new-client").FillAsync(lastName);
        await agent.GetByRole(AriaRole.Option).Filter(new() { HasText = lastName }).ClickAsync();
        await agent.GetByRole(AriaRole.Button, new() { Name = "Создать заявление" }).ClickAsync();
        await agent.WaitForURLAsync(url => url.Contains("/applications/", StringComparison.Ordinal) && !url.EndsWith("/new", StringComparison.Ordinal));
        await agent.Locator("#terms-currency").ChooseAsync("EUR");
        await agent.GetByRole(AriaRole.Button, new() { Name = "Добавить предмет", Exact = true }).ClickAsync();
        await agent.WaitForURLAsync("**/items/1");
        await agent.Locator("#item0-type").ChooseAsync(setup.TypeId.ToString(CultureInfo.InvariantCulture));
        await FillNumberAsync(agent, "item0-cost", "85000");
        await FillNumberAsync(agent, $"item0-{setup.Age}", "3");
        await agent.Locator($"#item0-{setup.Color}").ChooseAsync("green");
        await agent.GetByRole(AriaRole.Button, new() { Name = "Готово", Exact = true }).ClickAsync();
        await agent.GetByRole(AriaRole.Button, new() { Name = "Всё заявление" }).ClickAsync();
        await FillNumberAsync(agent, "terms-termMonths", "36");
        await FillNumberAsync(agent, "terms-advancePercent", "30");
        await agent.Locator("#terms-scheduleType").ChooseAsync("Seasonal");
        await FillNumberAsync(agent, "terms-paymentDay", "15");
        await agent.GetByRole(AriaRole.Button, new() { Name = "Сохранить", Exact = true }).ClickAsync();
        await Expect(agent.GetByTestId("save-state")).ToContainTextAsync("Сохранено");
        var applicationId = long.Parse(agent.Url.Split('/')[^1].Split('?')[0], CultureInfo.InvariantCulture);

        // The branch that serves the agent reviews it, compliance approves the client, the contract is concluded.
        (await minsk1.PostJson($"/api/applications/{applicationId}/submit", new StatusActionRequest(null))).EnsureSuccessStatusCode();
        (await hqApi.PostJson($"/api/applications/{applicationId}/approve", new StatusActionRequest(null))).EnsureSuccessStatusCode();
        var agentContract = await ConcludeAsync(minsk1, hqApi, officer, clientId, await minsk1.GetJson<ApplicationDto>($"/api/applications/{applicationId}"));
        await Eventually.Async(() => SearchAsync(hqApi, setup.ProductId), r => r.Total == 2);

        // «Минск-1»: its contract in the register; the Gomel one is not in the register, not in Ctrl+K, and 404 by link. The
        // Gomel client opens by link as a card only (ORG-13): who it is and who serves it, nothing of the full card.
        var branch = await browser.SignInAsync(api, "minsk1.manager");
        await ExpectRegisterAsync(branch, setup.ProductId, sees: [agentContract], doesNotSee: [gomelContract]);
        await ExpectSearchFindsNothingAsync(branch, gomelContract.Number);
        await branch.GotoAsync($"/contracts/{gomelContract.Id}");
        await Expect(branch.GetByRole(AriaRole.Alert)).ToHaveTextAsync(NotFound);
        await branch.GotoAsync($"/parties/{gomelClient.Id}");
        await Expect(branch.GetByText("Это визитка клиента", new() { Exact = false })).ToBeVisibleAsync();
        await Expect(branch.GetByRole(AriaRole.Tablist, new() { Name = "Разделы лица" })).ToHaveCountAsync(0);

        // The head of the Minsk region: the Minsk branch, not Gomel. The head office: both.
        var region = await browser.SignInAsync(api, "minsk.region.head");
        await ExpectRegisterAsync(region, setup.ProductId, sees: [agentContract], doesNotSee: [gomelContract]);
        await ExpectSearchFindsNothingAsync(region, gomelContract.Number);
        var hq = await browser.SignInAsync(api, "hq.admin");
        await ExpectRegisterAsync(hq, setup.ProductId, sees: [agentContract, gomelContract], doesNotSee: []);
        await hq.GetByTestId("global-search").ClickAsync();
        await hq.GetByRole(AriaRole.Combobox, new() { Name = "Номер договора или заявления, клиент, УНП, VIN", Exact = true }).FillAsync(gomelContract.Number);
        await Expect(hq.GetByRole(AriaRole.Option).Filter(new() { HasText = gomelContract.Number })).ToHaveCountAsync(1);
        await hq.Keyboard.PressAsync("Escape");
        await hq.GotoAsync($"/contracts/{gomelContract.Id}");
        await Expect(hq.GetByTestId("contract-number")).ToHaveTextAsync(gomelContract.Number);

        // The agent: its application and contract; the client's document masked; no payments tab, even by URL.
        await agent.GotoAsync("/applications");
        await agent.GetByRole(AriaRole.Tab, new() { Name = "Договор заключён" }).ClickAsync();
        await Expect(agent.GetByRole(AriaRole.Row).Filter(new() { HasText = lastName })).ToContainTextAsync("Договор заключён");
        await ExpectRegisterAsync(agent, setup.ProductId, sees: [agentContract], doesNotSee: [gomelContract]);
        await agent.GotoAsync($"/contracts/{agentContract.Id}?tab=payments");
        await Expect(agent.GetByTestId("contract-number")).ToHaveTextAsync(agentContract.Number);
        var tabs = agent.GetByRole(AriaRole.Tablist, new() { Name = "Разделы договора" });
        await Expect(tabs.GetByRole(AriaRole.Tab, new() { Name = "Обзор" })).ToHaveAttributeAsync("aria-selected", "true");
        await Expect(tabs.GetByRole(AriaRole.Tab, new() { Name = "Платежи" })).ToHaveCountAsync(0);
        await agent.GotoAsync($"/parties/{clientId}");
        var masked = $"{document[..2]} *****{document[^2..]}";
        await Expect(agent.GetByText(masked).First).ToBeVisibleAsync();
        Assert.DoesNotContain(document, await agent.ContentAsync(), StringComparison.Ordinal);
        await agent.GotoAsync($"/contracts/{gomelContract.Id}");
        await Expect(agent.GetByRole(AriaRole.Alert)).ToHaveTextAsync(NotFound);
    }

    /// <summary>The manager submits, <paramref name="approver"/> approves (ORG-21), compliance clears the client, the manager concludes.</summary>
    private static async Task<ContractDto> ConcludeAsync(HttpClient manager, HttpClient approver, HttpClient officer, long clientId, ApplicationDto application)
    {
        if (application.Status == ApplicationStatus.Draft)
        {
            (await manager.PostJson($"/api/applications/{application.Id}/submit", new StatusActionRequest(null))).EnsureSuccessStatusCode();
            (await approver.PostJson($"/api/applications/{application.Id}/approve", new StatusActionRequest(null))).EnsureSuccessStatusCode();
        }

        (await officer.PostJson($"/api/parties/{clientId}/compliance", new DecideComplianceRequest(ComplianceStatus.Approved, null))).EnsureSuccessStatusCode();
        return await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
    }

    private static async Task ExpectRegisterAsync(IPage page, long productId, ContractDto[] sees, ContractDto[] doesNotSee)
    {
        await page.GotoAsync($"/contracts?product={productId}");
        var rows = page.GetByRole(AriaRole.Table).GetByRole(AriaRole.Row);
        foreach (var contract in sees)
        {
            await Expect(rows.Filter(new() { HasText = contract.Number })).ToHaveCountAsync(1);
        }

        await Expect(rows.Filter(new() { HasText = sees[0].Number })).ToBeVisibleAsync();
        foreach (var contract in doesNotSee)
        {
            await Expect(rows.Filter(new() { HasText = contract.Number })).ToHaveCountAsync(0);
        }
    }

    private static async Task ExpectSearchFindsNothingAsync(IPage page, string number)
    {
        await page.GetByTestId("global-search").ClickAsync();
        await page.GetByRole(AriaRole.Combobox, new() { Name = "Номер договора или заявления, клиент, УНП, VIN", Exact = true }).FillAsync(number);
        await Expect(page.GetByRole(AriaRole.Listbox, new() { Name = "Результаты поиска" })).ToContainTextAsync("Ничего не нашлось.");
        await page.Keyboard.PressAsync("Escape");
    }

    private static async Task FillNumberAsync(IPage page, string id, string value)
    {
        var input = page.Locator($"[id=\"{id}\"]");
        await input.FillAsync(value);
        await input.PressAsync("Tab");
    }

    private static Task<SearchPage> SearchAsync(HttpClient client, long productId) =>
        client.PostJson("/api/search/contracts", new ContractSearchRequest(ProductIds: [productId])).Read<SearchPage>();
}
