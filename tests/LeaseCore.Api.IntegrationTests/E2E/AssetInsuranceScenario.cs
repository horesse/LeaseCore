using System.Globalization;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Reference.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;

namespace LeaseCore.Api.IntegrationTests.E2E;

public sealed class AssetInsuranceScenario(ApiFixture api, Browser browser)
{
    [Fact]
    public async Task Manager_corrects_and_voids_a_policy_using_the_asset_types_fields()
    {
        var configuration = AssetOperationsConfiguration.General with
        {
            PolicyFields = [new("endorsement", "Номер приложения", PolicyFieldKind.Text, true)],
        };
        var catalog = await ApplicationCatalog.ArrangeAsync(api, operations: configuration);
        await catalog.ApproveClientAsync(api);
        var application = await catalog.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var admin = await api.CreateClientAsync("hq.admin");
        var insurer = $"insurer_{TestJson.Unique(8)}";
        (await admin.PostJson("/api/dictionaries/insurers/entries",
            new CreateEntryRequest(insurer, "Демо страховщик " + insurer, 10, new DateOnly(2020, 1, 1), null, null))).EnsureSuccessStatusCode();
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();

        var page = await browser.SignInAsync(api, "minsk1.manager");
        await page.GotoAsync($"/leasing-assets/{contract.Id}/0");
        await page.GetByRole(AriaRole.Tab, new() { Name = "Страхование", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Tab, new() { Name = "Регистрация", Exact = true })).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Button, new() { Name = "Добавить полис", Exact = true }).ClickAsync();
        var dialog = page.GetByRole(AriaRole.Dialog);
        await dialog.GetByLabel("Действует с").FillAsync(Date(contract.SignedOn));
        await dialog.GetByLabel("Действует до").FillAsync(Date(contract.SignedOn.AddMonths(6)));
        await dialog.GetByLabel("Номер полиса").FillAsync("Полис 137");
        await dialog.GetByLabel("Страховщик", new() { Exact = true }).ChooseAsync(insurer);
        await dialog.GetByLabel("Вид страхования").ChooseAsync("property");
        await dialog.GetByLabel("Кто оплачивает полис").ChooseAsync("Lessee");
        await dialog.GetByLabel("Номер приложения").FillAsync("Приложение 1");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Сохранить", Exact = true }).ClickAsync();

        var policy = page.GetByRole(AriaRole.Row).Filter(new() { HasText = "Полис 137" });
        await Expect(policy).ToContainTextAsync("Приложение 1");
        await policy.GetByRole(AriaRole.Button, new() { Name = "Исправить полис Полис 137" }).ClickAsync();
        await dialog.GetByLabel("Номер приложения").FillAsync("Приложение 2");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Сохранить", Exact = true }).ClickAsync();
        await Expect(policy).ToContainTextAsync("Приложение 2");
        await policy.GetByRole(AriaRole.Button, new() { Name = "Аннулировать полис Полис 137" }).ClickAsync();
        await dialog.GetByLabel("Причина аннулирования").FillAsync("Дублирующая запись");
        await dialog.GetByRole(AriaRole.Button, new() { Name = "Аннулировать полис", Exact = true }).ClickAsync();
        await Expect(policy).ToHaveCountAsync(0);
        await page.GetByRole(AriaRole.Tab, new() { Name = "История", Exact = true }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Table)).ToContainTextAsync("Дублирующая запись");
        await Expect(page.GetByRole(AriaRole.Table)).ToContainTextAsync("Приложение 1");
    }

    private static string Date(DateOnly value) => value.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
}
