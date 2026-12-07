using System.Net;
using LeaseCore.Api.IntegrationTests.E2E;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Contracts.Assets;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Contracts.Payments;
using LeaseCore.DemoSeed;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Endpoints.Access;
using LeaseCore.Products.Endpoints;
using Microsoft.Playwright;
using static Microsoft.Playwright.Assertions;
using ApplicationPage = LeaseCore.Origination.Endpoints.PagedResult<LeaseCore.Origination.Endpoints.ApplicationListItem>;
using ContractPage = LeaseCore.Contracts.Endpoints.PagedResult<LeaseCore.Contracts.Endpoints.ContractListItem>;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>Day 13 demo seed: it fills the stand through the API as the scenario users would, and only once.</summary>
public sealed class DemoSeedTests(ApiFixture api, Browser browser)
{
    // The tests share the same seeded stand regardless of execution order.
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static bool? _firstRun;

    private async Task<bool> SeedOnceAsync(DemoSeeder seeder)
    {
        await Gate.WaitAsync(TestContext.Current.CancellationToken);
        try
        {
            return _firstRun ??= await seeder.RunAsync(TestContext.Current.CancellationToken);
        }
        finally
        {
            Gate.Release();
        }
    }

    [Fact]
    public async Task Demo_seed_fills_the_stand_once_with_contracts_in_both_branches()
    {
        var seeder = new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null);

        var first = await SeedOnceAsync(seeder);
        var second = await seeder.RunAsync(TestContext.Current.CancellationToken);

        using var minsk = await api.CreateClientAsync("minsk1.manager");
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        using var partner = await api.CreateClientAsync("agent.partner");
        var mine = await minsk.GetJson<ContractPage>("/api/contracts?number=AGRO-");
        var theirs = await gomel.GetJson<ContractPage>("/api/contracts?number=AGRO-");
        var alfa = Assert.Single(mine.Items);
        var history = await minsk.GetJson<List<AuditEntryDto>>($"/api/contracts/{alfa.Id}/audit");
        var gomelPayment = await gomel.GetJson<ContractPaymentMethods>($"/api/contracts/{theirs.Items[0].Id}/payment-methods");

        Assert.True(first);
        Assert.False(second);
        Assert.Contains("Альфа Агро", alfa.ClientName, StringComparison.Ordinal);
        Assert.Contains("Гомельагро", Assert.Single(theirs.Items).ClientName, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await partner.GetAsync($"/api/contracts/{alfa.Id}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Contains(history, e => e.Entity == "contracts.Contract" && e.UserName == "Менеджер Минск-1");
        // ORG-16: Гомель-1 has no settings of its own and takes the region's.
        Assert.Equal(("Гомельский регион", 3), (gomelPayment.SourceUnitName, gomelPayment.Methods.Count(m => m.Excluded is null)));
    }

    [Fact]
    public async Task Demo_seed_adds_the_formula_products_with_versions_and_a_contract_each()
    {
        await SeedOnceAsync(new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null));

        using var admin = await api.CreateClientAsync("hq.admin");
        using var minsk = await api.CreateClientAsync("minsk1.manager");
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        var products = await admin.GetJson<List<ProductDto>>("/api/products");
        var auto = products.Single(p => p.Code == DemoSeeder.AutoProductCode);
        var versions = await admin.GetJson<List<ProductVersionDto>>($"/api/products/{auto.Id}/versions");
        var cars = await minsk.GetJson<ContractPage>("/api/contracts?number=AUTO-");
        var trucks = await minsk.GetJson<ContractPage>("/api/contracts?number=TRK-");
        var equipment = await gomel.GetJson<ContractPage>("/api/contracts?number=EQ-");

        Assert.All(DemoSeeder.ProductCodes, code => Assert.Contains(products, p => p.Code == code));
        Assert.Equal(2, auto.ActiveVersion);
        Assert.Equal(3, versions.Count);
        Assert.Contains("Петрова", Assert.Single(cars.Items).ClientName, StringComparison.Ordinal);
        Assert.Contains("Транзит Логистик", Assert.Single(trucks.Items).ClientName, StringComparison.Ordinal);
        Assert.Contains("Медтехника Гомель", Assert.Single(equipment.Items).ClientName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Demo_seed_keeps_the_leasing_scenarios_and_their_history_on_repeat_runs()
    {
        var ct = TestContext.Current.CancellationToken;
        var seeder = new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null);
        await SeedOnceAsync(seeder);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var accountant = await api.CreateClientAsync("accountant");
        var page = await manager.GetJson<ContractPage>("/api/contracts?number=OPS-");
        Assert.Equal(3, page.Total);
        var contracts = await Task.WhenAll(page.Items.Select(c => manager.GetJson<ContractDto>($"/api/contracts/{c.Id}")));
        var active = Assert.Single(contracts, c => c.Snapshot.Terms.BynSettlement);
        var leaseback = Assert.Single(contracts, c => c.Snapshot.Leaseback is not null);
        Assert.Single(leaseback.Snapshot.Collateral!);
        Assert.Equal(4, leaseback.Snapshot.Files.Count);
        Assert.Equal(62.50m, active.Snapshot.Terms.MonthlyInsurancePremium);
        Assert.Equal(4800m, active.Snapshot.Items.Single().ManufacturerSubsidy);
        var draft = await manager.GetJson<DraftDto>($"/api/contracts/{active.Id}/draft");
        Assert.Equal(3, draft.Versions.Count);
        var pendingSupply = Assert.Single(contracts, c => c.Snapshot.Leaseback is null && c.Id != active.Id);
        Assert.Equal(2, pendingSupply.Revisions.Count);
        var account = await Eventually.Async(() => accountant.GetJson<AccountView>($"/api/billing/contracts/{pendingSupply.Id}"),
            a => a.Replays.Any(r => r.Cause == ReplayCause.Revision && r.RevisionNumber == 2));
        Assert.Contains(account.Replays, r => r.Cause == ReplayCause.Revision && r.AllocationsReversed > 0);
        var assets = await manager.GetJson<LeasedAssetPage>("/api/leasing-assets?q=OPS-");
        Assert.Equal(4, assets.Total);
        Assert.Equal(
            new[] { AssetStatus.AwaitingDelivery, AssetStatus.OnLease, AssetStatus.Stored, AssetStatus.Sold },
            assets.Items.Select(item => item.Status).Order().ToArray());
        var registered = Assert.Single(assets.Items, a => a.Status == AssetStatus.OnLease);
        Assert.Equal("ДЕМО-ГАИ-01", registered.RegistrationNumber);
        var assetPath = $"/api/leasing-assets/{registered.ContractId}/{registered.Index}";
        var asset = await manager.GetJson<LeasedAssetView>(assetPath);
        var inspection = Assert.Single(asset.History, entry => entry.Details.Operation == AssetOperation.Inspection);
        Assert.Equal(4, inspection.Photos.Count);
        var photo = await manager.GetByteArrayAsync($"{assetPath}/photos/{inspection.Photos[0].Id}", ct);
        Assert.True(photo.Length > 1000);
        var queue = await manager.GetJson<CreditQueue>("/api/credit/queue?q=Демо%20Новый%20Цех");
        Assert.Equal(1, Assert.Single(queue.Items).Votes);
        Assert.Contains((await manager.GetJson<CreditQueue>("/api/credit/queue?resolved=true")).Items, i => i.Protocol == "ДЕМО-КК-01");
        var payments = await accountant.GetJson<PaymentPage>("/api/payments?q=ДЕМО-ОПС-ВЫПИСКА");
        Assert.Equal(5, payments.Total);
        Assert.Single(payments.Items, p => p.State == PaymentState.Split);
        Assert.Single(payments.Items, p => p.State == PaymentState.Unmatched);
        var contacts = $"/api/billing/contracts/{active.Id}/contacts";
        var entry = Assert.Single(await accountant.GetJson<List<CollectionContactView>>(contacts));
        Assert.NotNull(entry.PromiseOn);
        await accountant.PostJson(contacts, new RecordContactRequest(ContactMethod.Call, "Проверка сохранности введённого результата", null, null, null, "Ожидаем выписку"))
            .Read<CollectionContactView>();

        Assert.False(await seeder.RunAsync(ct));
        Assert.Equal(5, (await accountant.GetJson<PaymentPage>("/api/payments?q=ДЕМО-ОПС-ВЫПИСКА")).Total);
        Assert.Equal(asset.History.Count, (await manager.GetJson<LeasedAssetView>(assetPath)).History.Count);
        var saved = await accountant.GetJson<List<CollectionContactView>>(contacts);
        Assert.Equal(2, saved.Count);
        Assert.Equal("Ожидаем выписку", saved[0].NextStep);
    }

    [Fact]
    public async Task Demo_seed_creates_editable_and_signed_fleets_without_duplicates()
    {
        var ct = TestContext.Current.CancellationToken;
        var seeder = new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null);
        await SeedOnceAsync(seeder);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var products = await manager.GetJson<List<ProductDto>>("/api/products");
        var product = Assert.Single(products, p => p.Code == DemoSeeder.FleetProductCode);
        var path = $"/api/applications?productId={product.Id}";
        var applications = await manager.GetJson<ApplicationPage>(path);
        Assert.Equal(7, applications.Total);

        var draft = await ApplicationAsync("Демо Городской Автопарк");
        Assert.Equal(ApplicationStatus.Draft, draft.Status);
        Assert.Equal(20, draft.Document.ItemList.Count);
        Assert.Equal(4, draft.Document.ItemList.Count(i => i.Characteristics?["vin"] is not null));
        Assert.Equal(3, draft.Document.ItemList.Select(i => i.Characteristics?["demo_body_color"]?.GetValue<string>()).Distinct().Count());
        var ready = await ApplicationAsync("Демо Курьерский Парк");
        Assert.Equal(ApplicationStatus.Approved, ready.Status);
        Assert.Equal(6, ready.Document.ItemList.Count);
        Assert.Empty(await ContractsAsync(ready.Id));

        var individual = await ContractsAsync((await ApplicationAsync("Демо Сервисный Парк")).Id);
        Assert.Equal([5, 12, 19, 26], individual.Select(c => c.Snapshot.Terms.PaymentDay).Order());
        Assert.All(individual, c => Assert.Single(c.Snapshot.Items));
        var mixed = await ContractsAsync((await ApplicationAsync("Демо Региональная Сеть")).Id);
        Assert.Equal([(7, 2), (14, 2), (24, 3)], mixed.OrderBy(c => c.Snapshot.Terms.PaymentDay)
            .Select(c => (c.Snapshot.Terms.PaymentDay, c.Snapshot.Items.Count)));
        Assert.Equal(2, mixed.SelectMany(c => c.Snapshot.Items).Select(i => i.AssetTypeId).Distinct().Count());
        var single = Assert.Single(await ContractsAsync((await ApplicationAsync("Демо Мобильная Служба")).Id));
        Assert.Equal(3, single.Snapshot.Items.Count);

        var mixedDraft = await ApplicationAsync("Демо Многопрофильный Парк");
        Assert.Equal(ApplicationStatus.Draft, mixedDraft.Status);
        Assert.Equal([8, 12], mixedDraft.Document.ItemList.GroupBy(i => i.AssetTypeId).Select(i => i.Count()).Order());
        Assert.Equal(4, mixedDraft.Document.ItemList.Count(i => i.Characteristics?["vin"] is not null));
        Assert.Equal(2, mixedDraft.Document.ItemList.Count(i => i.Characteristics?["serial_number"] is not null));

        var overLimit = await ApplicationAsync("Демо Расширение Парка");
        Assert.Equal(ApplicationStatus.Draft, overLimit.Status);
        Assert.Equal(21, overLimit.Document.ItemList.Count);
        var check = await manager.PostJson($"/api/applications/{overLimit.Id}/check", new { }).Read<ApplicationCheckDto>();
        Assert.Equal("В заявлении должно быть от 2 до 20 предметов.", Assert.Single(Assert.Single(check.Errors).Value));

        Assert.False(await seeder.RunAsync(ct));
        Assert.Equal(applications.Items.Select(a => a.Id), (await manager.GetJson<ApplicationPage>(path)).Items.Select(a => a.Id));
        Assert.Equal(8, (await manager.GetJson<ContractPage>("/api/contracts?number=PARK-")).Total);

        Task<ApplicationDto> ApplicationAsync(string name)
        {
            var application = Assert.Single(applications.Items, a => a.ClientName?.Contains(name, StringComparison.Ordinal) == true);
            return manager.GetJson<ApplicationDto>($"/api/applications/{application.Id}");
        }

        async Task<ContractDto[]> ContractsAsync(long id)
        {
            var contracts = await manager.GetJson<ContractPage>($"/api/contracts?applicationId={id}");
            return await Task.WhenAll(contracts.Items.Select(c => manager.GetJson<ContractDto>($"/api/contracts/{c.Id}")));
        }
    }

    [Fact]
    public async Task Demo_seed_creates_two_real_estate_contracts_from_one_application()
    {
        var ct = TestContext.Current.CancellationToken;
        var seeder = new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null);
        await SeedOnceAsync(seeder);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var products = await manager.GetJson<List<ProductDto>>("/api/products");
        var product = Assert.Single(products, p => p.Code == DemoSeeder.RealEstateProductCode);
        var applicationsPath = $"/api/applications?productId={product.Id}";
        var application = Assert.Single((await manager.GetJson<ApplicationPage>(applicationsPath)).Items);
        var path = $"/applications/{application.Id}";
        var detail = await manager.GetJson<ApplicationDto>($"/api{path}");
        Assert.Equal(ApplicationStatus.Contracted, detail.Status);
        Assert.Equal(5, detail.Document.ItemList.Count);
        Assert.Equal(5, detail.Document.ItemList.Select(i => i.Characteristics!["demo_cadastral_number"]!.GetValue<string>()).Distinct().Count());

        var contractsPath = $"/api/contracts?applicationId={application.Id}";
        var contracts = await manager.GetJson<ContractPage>(contractsPath);
        Assert.Equal(2, contracts.Total);
        var details = await Task.WhenAll(contracts.Items.Select(c => manager.GetJson<ContractDto>($"/api/contracts/{c.Id}")));
        var office = Assert.Single(details, c => c.Snapshot.Terms.PaymentDay == 10);
        var warehouse = Assert.Single(details, c => c.Snapshot.Terms.PaymentDay == 22);
        Assert.Equal(3, office.Snapshot.Items.Count);
        Assert.Equal(2, warehouse.Snapshot.Items.Count);
        Assert.All(details, contract =>
        {
            Assert.StartsWith("ESTATE-", contract.Number);
            Assert.Equal(("BYN", 60), (contract.Currency, contract.TermMonths));
            Assert.Single(contract.Snapshot.Items.Select(i => i.AssetTypeId).Distinct());
        });

        var page = await browser.SignInAsync(api, "minsk1.manager");
        await page.SetViewportSizeAsync(1440, 1000);
        await page.GotoAsync(path);
        await page.GetByRole(AriaRole.Button, new() { Name = "Предметы" }).ClickAsync();
        var groups = page.GetByRole(AriaRole.Group, new() { Name = "Виды имущества" });
        var items = page.GetByRole(AriaRole.Table, new() { Name = "Список предметов лизинга" });
        await Expect(items.GetByRole(AriaRole.Columnheader, new() { Name = "Этаж" })).ToBeVisibleAsync();
        await Expect(items.GetByRole(AriaRole.Columnheader, new() { Name = "Рабочая высота" })).ToHaveCountAsync(0);
        await PasswordResetScenario.ScreenshotAsync(page, "real-estate-offices.png");
        await groups.GetByRole(AriaRole.Button, new() { Name = "Складское помещение" }).ClickAsync();
        await Expect(items.GetByRole(AriaRole.Columnheader, new() { Name = "Рабочая высота" })).ToBeVisibleAsync();
        await Expect(items.GetByRole(AriaRole.Columnheader, new() { Name = "Этаж" })).ToHaveCountAsync(0);
        await PasswordResetScenario.ScreenshotAsync(page, "real-estate-warehouses.png");
        await page.GotoAsync($"/contracts/{warehouse.Id}?tab=schedule");
        await Expect(page.GetByText("день платежа 22", new() { Exact = false })).ToBeVisibleAsync();
        await PasswordResetScenario.ScreenshotAsync(page, "real-estate-warehouse-schedule.png");

        var catalog = await browser.SignInAsync(api, "hq.admin");
        await catalog.SetViewportSizeAsync(1440, 1000);
        await catalog.GotoAsync($"/catalog/asset-types/{office.Snapshot.Items[0].AssetTypeId}");
        var identifier = catalog.GetByLabel("Идентификационная характеристика");
        await Expect(identifier).ToBeVisibleAsync();
        await identifier.ScrollIntoViewIfNeededAsync();
        await PasswordResetScenario.ScreenshotAsync(catalog, "identifier-configuration.png");

        Assert.False(await seeder.RunAsync(ct));
        Assert.Equal(application.Id, Assert.Single((await manager.GetJson<ApplicationPage>(applicationsPath)).Items).Id);
        Assert.Equal(contracts.Items.Select(c => c.Id), (await manager.GetJson<ContractPage>(contractsPath)).Items.Select(c => c.Id));
    }

    [Fact]
    public async Task Demo_policy_can_be_replaced_by_a_draft_that_only_becomes_public_after_publication()
    {
        const string settingsPath = "/api/access/privacy-policy";
        const string publicPath = "/privacy.html";
        const string operatorName = "ООО «Пример <Лизинг>»";
        const string edition = "2.0-demo";
        var ct = TestContext.Current.CancellationToken;
        var seeder = new DemoSeeder(user => api.CreateClientAsync(user), api.Clock.Today, TextWriter.Null);
        await SeedOnceAsync(seeder);

        using var anonymous = await api.CreateClientAsync();
        using var admin = await api.CreateClientAsync("hq.admin");
        using var employee = await api.CreateClientAsync("minsk1.manager");
        var demo = await admin.GetJson<PrivacyPolicySettings>(settingsPath);
        Assert.Equal("1.0-demo", demo.PublishedEdition);
        Assert.Contains("1.0-demo", await anonymous.GetStringAsync(publicPath, ct));
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(settingsPath, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PutJson(settingsPath, new SavePrivacyPolicyDraft(demo.Revision, demo.Draft))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await employee.PostJson($"{settingsPath}/publish", new PublishPrivacyPolicy(demo.Revision))).StatusCode);

        var page = await browser.SignInAsync(api, "hq.admin");
        await page.SetViewportSizeAsync(1440, 1100);
        await page.GotoAsync("/admin");
        await page.GetByRole(AriaRole.Link, new() { Name = "Политика конфиденциальности" }).ClickAsync();
        await Expect(page.GetByRole(AriaRole.Heading, new() { Name = "Политика конфиденциальности" })).ToBeVisibleAsync();
        await Expect(page.GetByLabel("Номер редакции")).ToHaveValueAsync("1.0-demo");
        await PasswordResetScenario.ScreenshotAsync(page, "privacy-settings.png");
        var demoPage = await browser.NewPageAsync(api);
        await demoPage.GotoAsync(publicPath);
        await Expect(demoPage.GetByText("Редакция 1.0-demo", new() { Exact = false })).ToBeVisibleAsync();
        await PasswordResetScenario.ScreenshotAsync(demoPage, "privacy-published.png");
        await page.GetByLabel("Номер редакции").FillAsync(edition);
        await page.GetByLabel("Дата вступления в силу").FillAsync("2026-12-06");
        await page.GetByLabel("Наименование оператора").FillAsync(operatorName);
        await page.GetByLabel("Место нахождения").FillAsync("Республика Беларусь, г. Минск · учебный адрес");
        await page.GetByLabel("Контакт для обращений").FillAsync("privacy@example.invalid");
        await page.GetByLabel("Правовые основания").FillAsync("Учебная редакция для демонстрационных данных.");
        await page.GetByLabel("Сроки хранения").FillAsync("До сброса демонстрационного стенда.");
        await page.GetByLabel("Получатели и уполномоченные лица").FillAsync("Пользователи учебного стенда в пределах своих ролей.");
        await page.GetByLabel("Места размещения и трансграничная передача").FillAsync("Хранилища демонстрационного стенда.");
        await page.GetByRole(AriaRole.Button, new() { Name = "Сохранить черновик" }).ClickAsync();
        await Expect(page.GetByText("Черновик сохранён.")).ToBeVisibleAsync();
        Assert.DoesNotContain(edition, await anonymous.GetStringAsync(publicPath, ct));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutJson(settingsPath, new SavePrivacyPolicyDraft(demo.Revision, demo.Draft))).StatusCode);

        await page.GetByRole(AriaRole.Button, new() { Name = "Опубликовать", Exact = true }).ClickAsync();
        await Expect(page.GetByText($"Редакция {edition} опубликована.")).ToBeVisibleAsync();
        var publicHtml = await anonymous.GetStringAsync(publicPath, ct);
        Assert.Contains(WebUtility.HtmlEncode(operatorName), publicHtml);
        Assert.DoesNotContain("<Лизинг>", publicHtml);
        Assert.DoesNotContain("class=\"notice\"", publicHtml);

        var login = await browser.NewPageAsync(api);
        await login.GotoAsync("/");
        var notice = await login.RunAndWaitForPopupAsync(() => login.GetByRole(AriaRole.Link, new() { Name = "Политика конфиденциальности" }).ClickAsync());
        await Expect(notice.GetByText(operatorName, new() { Exact = true })).ToBeVisibleAsync();
        Assert.False(await seeder.RunAsync(ct));
        Assert.Equal(edition, (await admin.GetJson<PrivacyPolicySettings>(settingsPath)).PublishedEdition);
    }
}
