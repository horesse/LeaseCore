using LeaseCore.Deals.Contracts;
using LeaseCore.Deals.Endpoints;
using LeaseCore.Origination.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

/// <summary>
/// DEAL-1–DEAL-2 in the browser: an application under review stands in the «Рассмотрение» column of the deal board, the
/// application page shows when the deal will close it by itself, and the card leads back to the application.
/// </summary>
public sealed class DealBoardScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Manager_sees_the_application_on_the_board_and_its_deadline_on_the_page()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, setup.Document())).Read<ApplicationDto>();
        (await manager.PostJson($"/api/applications/{created.Id}/submit", new StatusActionRequest(null))).EnsureSuccessStatusCode();
        await Eventually.Async(async () =>
        {
            using var response = await manager.GetAsync($"/api/deals/{created.Id}", TestContext.Current.CancellationToken);
            return response.IsSuccessStatusCode ? (await response.Read<DealDto>()).Deal.Stage : (DealStage?)null;
        }, stage => stage == DealStage.Review);

        var page = await browser.SignInAsync(api, "minsk1.manager");
        await page.GetByRole(AriaRole.Navigation).GetByRole(AriaRole.Link, new() { Name = "Сделки" }).ClickAsync();
        await page.GetByLabel("Поиск сделки").FillAsync(created.Number);

        var card = page.GetByTestId("deal-column-Review").GetByTestId("deal-card").Filter(new() { HasText = created.Number });
        await Expect(card).ToBeVisibleAsync();
        await Expect(card).ToContainTextAsync(setup.Client.DisplayName);
        await Expect(page.GetByTestId("deal-column-Draft").GetByTestId("deal-card")).ToHaveCountAsync(0);

        await card.ClickAsync();
        await page.WaitForURLAsync(url => url.EndsWith($"/applications/{created.Id}", StringComparison.Ordinal));
        await Expect(page.GetByTestId("deal-strip")).ToContainTextAsync("заявление будет отклонено");
    }
}
