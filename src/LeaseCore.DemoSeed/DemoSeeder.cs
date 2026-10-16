using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LeaseCore.Billing.Payments;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.DemoSeed;

/// <summary>
/// Fills an empty stand with the world of scenarios E1–E7, through the API and as the users of the scenarios: the
/// reference data administrator builds «Спецтехника», the product owner the product «Спецтехника для агро» with its
/// contract template, the managers of Минск-1 and Гомель-1 their clients, applications and contracts, the compliance
/// officer checks the clients and the accountant enters payments. Nothing bypasses validation, visibility or the audit.
/// Runs once: a stand that already has the product is left as it is.
/// </summary>
/// <param name="login">An API client signed in as the given user of the dev realm.</param>
/// <param name="today">The stand's business date: contracts are signed and payments arrive on it.</param>
public sealed partial class DemoSeeder(Func<string, Task<HttpClient>> login, DateOnly today, TextWriter log)
{
    public const string ProductCode = "agro";

    /// <summary>The agent partner of the dev realm (seeded party 1001, user agent.partner).</summary>
    public const long AgentPartnerId = 1001;

    /// <summary>NBRB rate of the euro on the demo days.</summary>
    public const decimal EurRate = 3.4512m;

    /// <summary>NBRB rate of the US dollar on the demo days.</summary>
    public const decimal UsdRate = 2.9687m;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static readonly DateOnly Opened = new(2025, 1, 1);

    /// <summary>Codes of every demo product: the seed adds the ones a stand does not have yet.</summary>
    public static readonly IReadOnlyList<string> ProductCodes = [ProductCode, AutoProductCode, EquipmentProductCode, TruckProductCode];

    /// <returns><c>false</c> when the stand already had all the demo data.</returns>
    public async Task<bool> RunAsync(CancellationToken ct)
    {
        using var admin = await login("hq.admin");
        var existing = (await GetAsync<List<ProductDto>>(admin, "/api/products", ct)).Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
        if (ProductCodes.All(existing.Contains))
        {
            log.WriteLine($"Демо-продукты ({string.Join(", ", ProductCodes)}) уже есть: демо-данные на стенде, ничего не меняю.");
            return false;
        }

        await SeedRatesAsync(admin, ct);
        await SeedIndexesAsync(admin, ct);
        await SeedPaymentMethodsAsync(admin, ct);
        if (!existing.Contains(ProductCode))
        {
            await SeedStaffAsync(admin, ct);
            await SeedAgroAsync(admin, ct);
        }

        await SeedShowcaseAsync(admin, existing, ct);
        log.WriteLine("Готово.");
        return true;
    }

    /// <summary>The world of scenarios E1–E7: the product «Спецтехника для агро», its clients, applications and contracts.</summary>
    private async Task SeedAgroAsync(HttpClient admin, CancellationToken ct)
    {
        var (productId, catalog) = await SeedProductAsync(await SeedCatalogAsync(admin, ct), ct);

        using var minsk = await login("minsk1.manager");
        using var gomel = await login("gomel1.manager");
        using var officer = await login("compliance");
        using var accountant = await login("accountant");

        log.WriteLine("Лица: клиенты, поставщик и поручитель в Минск-1, клиент в Гомель-1.");
        var alfa = await PartyAsync(minsk, Organization("ООО «Альфа Агро»", "190000011", "Сидоров С. С.", PartyRoleKind.Client), ct);
        var sigma = await PartyAsync(minsk, Organization("ООО «Сигма Техника»", "190000022", "Петров П. П.", PartyRoleKind.Partner, PartnerKind.Supplier), ct);
        var omega = await PartyAsync(minsk, Organization("ООО «Омега Холдинг»", "190000033", "Козлов К. К.", PartyRoleKind.Client), ct);
        var ivanov = await PartyAsync(minsk, Person("Иванов", "Иван", "Иванович", "MP1234512"), ct);
        var gomelAgro = await PartyAsync(gomel, Organization("ОАО «Гомельагро»", "490000044", "Гомельский Г. Г.", PartyRoleKind.Client), ct);
        await ApproveComplianceAsync(officer, [alfa, omega, gomelAgro], ct);

        log.WriteLine("Сотрудник организации: бухгалтер Альфа Агро подписывает по доверенности.");
        await SendAsync(minsk.PostAsJsonAsync($"/api/parties/{alfa.Id}/employees", new SaveOrgEmployeeRequest(
            null, new PersonDto("Ольхова", "Анна", "Сергеевна", new DateOnly(1986, 3, 14), "passport", "MP7654321"), "Главный бухгалтер", "Бухгалтерия",
            new DateOnly(2019, 2, 1), "+375 17 200-00-01", "buh@alfa-agro.by", ["contracts"], SigningAuthority.PowerOfAttorney,
            new PowerOfAttorney("12/2026", today.AddDays(-335), today.AddDays(30), "договоры лизинга, акты"), null), Json, ct), ct);

        log.WriteLine("Заявления: черновик, на рассмотрении и два одобренных.");
        var tractors = new[] { Tractor(catalog, 85_000, 1, "green", sigma.Id), Tractor(catalog, 85_000, 7, "red", sigma.Id) };
        var alfaApplication = await ApproveAsync(minsk, productId, Document(alfa.Id, tractors, 30, [new(ParticipantRole.Guarantor, omega.Id), new(ParticipantRole.Agent, AgentPartnerId)]), ct);
        var gomelApplication = await ApproveAsync(gomel, productId, Document(gomelAgro.Id, [Tractor(catalog, 120_000, 2, "yellow", null)], 20, []), ct);
        await CreateAsync(minsk, productId, Document(ivanov.Id, [Tractor(catalog, 60_000, 3, "green", sigma.Id)], 20, []), submit: true, ct);
        await CreateAsync(minsk, productId, new ApplicationDocument(new ClientRef(ivanov.Id), [], null, [], [], null), submit: false, ct);

        log.WriteLine("Договоры: Минск-1 и Гомель-1.");
        var alfaContract = await ConcludeAsync(minsk, alfaApplication, ct);
        var gomelContract = await ConcludeAsync(gomel, gomelApplication, ct);
        log.WriteLine($"  {alfaContract.Number} (ООО «Альфа Агро», Минск-1), {gomelContract.Number} (ОАО «Гомельагро», Гомель-1)");

        log.WriteLine("Платежи: аванс по договору Альфа Агро в BYN частями и неопознанный платёж.");
        await PayAsync(accountant, alfaContract, 100_000m, "BYN", "ООО «Альфа Агро»", "190000011", ct);
        await SendAsync(accountant.PostAsJsonAsync("/api/payments", new ManualPayment(
            null, today, 2_450.50m, "BYN", "ИП Неизвестный", null, "Оплата по счёту 17", null), Json, ct), ct);
    }

    private sealed record Catalog(long TypeId, long SchemaVersionId, string Age, string Color, string Owned);

    private async Task<Catalog> SeedCatalogAsync(HttpClient admin, CancellationToken ct)
    {
        log.WriteLine("E1: справочник «Цвет», характеристики и вид «Спецтехника».");
        if ((await admin.GetAsync("/api/dictionaries/color", ct)).StatusCode == HttpStatusCode.NotFound)
        {
            await SendAsync(admin.PostAsJsonAsync("/api/dictionaries", new CreateDictionaryRequest("color", "Цвет", false), Json, ct), ct);
            var order = 1;
            foreach (var (code, name) in new[] { ("green", "Зелёный"), ("red", "Красный"), ("yellow", "Жёлтый") })
            {
                await SendAsync(admin.PostAsJsonAsync("/api/dictionaries/color/entries", new CreateEntryRequest(code, name, order++, Opened, null, null), Json, ct), ct);
            }
        }

        var age = await CharacteristicAsync(admin, new SaveCharacteristicRequest("age", "Возраст", CharacteristicType.Integer, null, "лет", null, false, new CharacteristicRules { Min = 0 }), ct);
        var color = await CharacteristicAsync(admin, new SaveCharacteristicRequest("color", "Цвет", CharacteristicType.Dictionary, "color", null, null, false, null), ct);
        var owned = await CharacteristicAsync(admin, new SaveCharacteristicRequest("owned", "В собственности", CharacteristicType.Boolean, null, null, null, false, null), ct);

        var type = await ReadAsync<AssetTypeDto>(await admin.PostAsJsonAsync("/api/asset-types", new CreateAssetTypeRequest("special", "Спецтехника", null), Json, ct), ct);
        await SendAsync(admin.PutAsJsonAsync($"/api/asset-types/{type.Id}/draft", new SaveDraftRequest(
            [new DraftItemRequest(age.Id, true, null), new DraftItemRequest(color.Id, true, null), new DraftItemRequest(owned.Id, false, null)]), Json, ct), ct);
        await SendAsync(admin.PostAsJsonAsync($"/api/asset-types/{type.Id}/draft/publish", new { }, Json, ct), ct);
        return new Catalog(type.Id, 0, age.Code, color.Code, owned.Code);
    }

    private async Task<CharacteristicDto> CharacteristicAsync(HttpClient admin, SaveCharacteristicRequest request, CancellationToken ct)
    {
        var existing = (await GetAsync<List<CharacteristicDto>>(admin, "/api/characteristics", ct)).FirstOrDefault(c => c.Code == request.Code);
        return existing ?? await ReadAsync<CharacteristicDto>(await admin.PostAsJsonAsync("/api/characteristics", request, Json, ct), ct);
    }

    private async Task<(long Id, Catalog Catalog)> SeedProductAsync(Catalog catalog, CancellationToken ct)
    {
        log.WriteLine("E2: продукт «Спецтехника для агро» с правилом «возраст > 5 → аванс ≥ 30%» и шаблон договора.");
        using var owner = await login("product.owner");
        var product = await ReadAsync<ProductDto>(await owner.PostAsJsonAsync("/api/products", new CreateProductRequest(ProductCode, "Спецтехника для агро"), Json, ct), ct);
        var terms = new ProductTerms
        {
            AssetTypeIds = [catalog.TypeId],
            Currencies = ["EUR"],
            ScheduleTypes = [ScheduleType.Seasonal, ScheduleType.Annuity],
            SeasonalCoefficients = [0.5m, 0.5m, 1, 1, 1, 1, 1, 1, 2, 2, 2, 0.5m],
            BuyoutPercent = 1,
            AdvancePercent = new NumberRange(10, 50),
            Rate = Pricing.Fixed(12),
            Advance = new Pricing(PricingKind.Formula, 10, Expression: $"if([item.chr.{catalog.Age}] > 5, 30, 10)"),
        };
        var rule = new EligibilityRule("old_advance", "Старая техника", $"[item.chr.{catalog.Age}] > 5", "[app.advance] >= 30", "Для техники старше 5 лет аванс не меньше 30%.");
        await SendAsync(owner.PutAsJsonAsync($"/api/products/{product.Id}/draft", new SaveProductDraftRequest(terms, new ApplicationForm(), [rule]), Json, ct), ct);
        var version = await ReadAsync<ProductVersionDto>(await owner.PostAsJsonAsync($"/api/products/{product.Id}/draft/publish", new PublishProductRequest(Opened, null), Json, ct), ct);

        // The form fills the characteristics by the latest published schema and sends its version (CHR-3).
        var form = await GetAsync<JsonObject>(owner, $"/api/product-versions/{version.Id}/form-schema", ct);
        var schemaVersionId = (long)form["ui"]!["assetTypes"]![0]!["schemaVersionId"]!;

        await UploadTemplateAsync(owner, product.Id, "Договор лизинга", [("Возраст, лет", catalog.Age), ("Цвет", catalog.Color)], ct);
        return (product.Id, catalog with { SchemaVersionId = schemaVersionId });
    }

    private static async Task UploadTemplateAsync(
        HttpClient owner, long productId, string name, IReadOnlyList<(string Header, string Code)> columns, CancellationToken ct)
    {
        using var template = new MultipartFormDataContent();
        var file = new ByteArrayContent(ContractTemplate.Create(columns));
        file.Headers.ContentType = new("application/vnd.openxmlformats-officedocument.wordprocessingml.document");
        template.Add(file, "file", $"{name}.docx");
        await SendAsync(owner.PostAsync($"/api/document-templates?name={Uri.EscapeDataString(name)}&documentType=Contract&productId={productId}&validFrom={Opened:yyyy-MM-dd}", template, ct), ct);
    }

    /// <summary>REF-4: demo values of the seeded indexes, so a product rate «index + margin» has something to follow.</summary>
    private async Task SeedIndexesAsync(HttpClient admin, CancellationToken ct)
    {
        log.WriteLine("Индексы ставок: демо-значения ставки рефинансирования и EURIBOR с начала года.");
        var from = new DateOnly(today.Year, 1, 1);
        foreach (var (code, value) in new[] { ("refinancing", 9.5m), ("euribor-3m", 2.1m), ("euribor-6m", 2.2m) })
        {
            var values = await admin.GetFromJsonAsync<List<RateIndexValueDto>>($"/api/rate-indexes/{code}/values", Json, ct) ?? [];
            if (values.Count == 0)
            {
                await SendAsync(admin.PutAsJsonAsync($"/api/rate-indexes/{code}/values", new SetRateIndexValueRequest(from, value), Json, ct), ct);
            }
        }
    }

    private async Task SeedRatesAsync(HttpClient admin, CancellationToken ct)
    {
        // Working days only, and never over a rate already set (an import or a hand-entered one): on days off the
        // last established rate applies (REF-3).
        log.WriteLine("Курсы НБ РБ: евро и доллар на рабочие дни последних двух недель.");
        var from = today.AddDays(-13);
        var set = await admin.GetFromJsonAsync<List<ExchangeRateRow>>($"/api/exchange-rates?from={from:yyyy-MM-dd}&to={today:yyyy-MM-dd}", Json, ct) ?? [];
        for (var day = from; day <= today; day = day.AddDays(1))
        {
            if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
            {
                continue;
            }

            foreach (var (currency, rate) in new[] { ("EUR", EurRate), ("USD", UsdRate) })
            {
                if (!set.Exists(r => r.CurrencyCode == currency && r.Date == day))
                {
                    await SendAsync(admin.PutAsJsonAsync("/api/exchange-rates", new SetExchangeRateRequest(currency, day, rate, 1), Json, ct), ct);
                }
            }
        }
    }

    private static SavePartyRequest Organization(
        string name, string unp, string head, PartyRoleKind role, PartnerKind? partner = null, string city = "Минск", string street = "ул. Демонстрационная, 1") => new(
        PartyKind.Organization,
        null,
        new OrganizationDto(name, "ooo", head, HeadPosition: "Директор", HeadBasis: HeadBases.Charter, RegisteredOn: new DateOnly(2015, 6, 1),
            Registrar: city == "Минск" ? "Мингорисполком" : "Гомельский облисполком"),
        unp,
        [new PartyRole(role, partner)],
        [new Contact(ContactKind.Phone, "+375 17 200-00-00")],
        [new Address(AddressKind.Legal, "BY", city, street)],
        [new BankAccount(DemoIban, "BYN", "NBRBBY2X", Primary: true)],
        Client: role == PartyRoleKind.Client ? new ClientProfile("medium", ClientSource.Direct) : null,
        Partner: role == PartyRoleKind.Partner
            ? new PartnerProfile(AgreementNumber: $"П-{unp[^3..]}", AgreementDate: new DateOnly(2026, 1, 15), CommissionPercent: 1.5m,
                CommissionBase: CommissionBase.AssetCost, CommissionPayout: CommissionPayout.AfterSigning, PayoutIban: DemoIban)
            : null);

    private const string DemoIban = "BY13NBRB3600900000002Z00AB00";

    private static SavePartyRequest Person(string lastName, string firstName, string middleName, string document, string? unp = null) => new(
        unp is null ? PartyKind.Individual : PartyKind.Entrepreneur,
        new PersonDto(lastName, firstName, middleName, new DateOnly(1980, 3, 15), "passport", document),
        null,
        unp,
        [new PartyRole(PartyRoleKind.Client)],
        [new Contact(ContactKind.Phone, "+375 29 123-45-67")],
        [new Address(AddressKind.Residence, "BY", "Минск", "пр. Независимости, 1")],
        []);

    private static async Task<PartyDto> PartyAsync(HttpClient manager, SavePartyRequest request, CancellationToken ct) =>
        await ReadAsync<PartyDto>(await manager.PostAsJsonAsync("/api/parties", request, Json, ct), ct);

    private static async Task ApproveComplianceAsync(HttpClient officer, IEnumerable<PartyDto> clients, CancellationToken ct)
    {
        foreach (var client in clients)
        {
            await SendAsync(officer.PostAsJsonAsync($"/api/parties/{client.Id}/compliance", new DecideComplianceRequest(ComplianceStatus.Approved, "Проверка по спискам пройдена"), Json, ct), ct);
        }
    }

    private async Task<ContractDto> ConcludeAsync(HttpClient manager, ApplicationDto application, CancellationToken ct) =>
        await ReadAsync<ContractDto>(await manager.PostAsJsonAsync("/api/contracts", new ConcludeContractRequest(application.Id, today), Json, ct), ct);

    private async Task PayAsync(HttpClient accountant, ContractDto contract, decimal amount, string currency, string payer, string? unp, CancellationToken ct)
    {
        await WaitForAccountAsync(accountant, contract.Id, ct);
        await SendAsync(accountant.PostAsJsonAsync("/api/payments", new ManualPayment(
            contract.Id, today, amount, currency, payer, unp, $"Аванс по договору {contract.Number}", null), Json, ct), ct);
    }

    private static LeaseItem Tractor(Catalog catalog, decimal cost, int age, string color, long? supplierId) =>
        new(catalog.TypeId, catalog.SchemaVersionId, cost, supplierId, new JsonObject { [catalog.Age] = age, [catalog.Color] = color, [catalog.Owned] = true });

    private static ApplicationDocument Document(long clientId, IReadOnlyList<LeaseItem> items, decimal advance, IReadOnlyList<Participant> participants) => new(
        new ClientRef(clientId), items, new LeaseTerms("EUR", 36, advance, ScheduleType.Seasonal, 15), participants, [], null);

    private static async Task<ApplicationDto> CreateAsync(HttpClient manager, long productId, ApplicationDocument document, bool submit, CancellationToken ct)
    {
        var created = await ReadAsync<ApplicationDto>(await manager.PostAsJsonAsync("/api/applications", new CreateApplicationRequest(productId, document), Json, ct), ct);
        return submit
            ? await ReadAsync<ApplicationDto>(await manager.PostAsJsonAsync($"/api/applications/{created.Id}/submit", new StatusActionRequest(null), Json, ct), ct)
            : created;
    }

    /// <summary>ORG-21: the manager prepares and submits, another manager (the head office) approves.</summary>
    private async Task<ApplicationDto> ApproveAsync(HttpClient manager, long productId, ApplicationDocument document, CancellationToken ct)
    {
        var submitted = await CreateAsync(manager, productId, document, submit: true, ct);
        using var approver = await login("hq.admin");
        return await ReadAsync<ApplicationDto>(await approver.PostAsJsonAsync($"/api/applications/{submitted.Id}/approve", new StatusActionRequest("Одобрено для демо"), Json, ct), ct);
    }

    /// <summary>The account is opened through the outbox once the contract is signed.</summary>
    private static async Task WaitForAccountAsync(HttpClient client, long contractId, CancellationToken ct)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if ((await client.GetAsync($"/api/billing/contracts/{contractId}", ct)).IsSuccessStatusCode)
            {
                return;
            }

            await Task.Delay(200, ct);
        }

        throw new InvalidOperationException($"Лицевой счёт договора {contractId} не открылся.");
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string url, CancellationToken ct) => await ReadAsync<T>(await client.GetAsync(url, ct), ct);

    private static async Task SendAsync(Task<HttpResponseMessage> request, CancellationToken ct)
    {
        using var response = await request;
        await EnsureAsync(response, ct);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        using (response)
        {
            await EnsureAsync(response, ct);
            return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
        }
    }

    private static async Task EnsureAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(ct)}");
        }
    }
}
