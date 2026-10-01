using System.Net;
using System.Text.Json.Nodes;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Billing.Payments;
using LeaseCore.Contracts.Payments;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Products.Endpoints;
using LeaseCore.SharedKernel.Payments;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// ORG-16: a unit has payment methods of its own or inherits those of its nearest ancestor. PRD-8: the product turns
/// a use off, adds its own account and decides whether a payment in another currency is matched by itself.
/// </summary>
public sealed class PaymentMethodsTests(ApiFixture api)
{
    public static readonly PaymentMethod Erip = new(PaymentMethodKind.Erip, "BYN", ["BYN", "EUR", "USD"], "Финансовые услуги › Лизинг › Минск-1", "4440631");

    public static readonly PaymentMethod BynAccount = new(
        PaymentMethodKind.BankTransfer, "BYN", ["BYN", "EUR", "USD"], Account: "BY32DEMO30120000000000000101", BankName: "ОАО «Демо Банк»", Bic: "DEMOBY2X");

    public static readonly PaymentMethod EurAccount = new(
        PaymentMethodKind.BankTransfer, "EUR", ["EUR"], Account: "BY05DEMO30120000000000000102", BankName: "ОАО «Демо Банк»", Bic: "DEMOBY2X");

    /// <summary>Минск-1 gets the same settings in every test that needs them: the tests share the database.</summary>
    internal static SaveUnitPaymentRequest Minsk1 { get; } =
        new("ООО «Демо Лизинг»", "190000099", PaymentPurpose.Default, [Erip, BynAccount, EurAccount]);

    [Fact]
    public async Task A_unit_inherits_the_nearest_ancestors_methods_until_it_sets_its_own()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var root = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.ParentId == null);
        var code = "pay" + TestJson.Unique(6);
        var region = await hq.PostJson("/api/org-units", new CreateOrgUnitRequest(root.Id, code, "Брестский регион", new DateOnly(2025, 1, 1))).Read<OrgUnitDto>();
        var branch = await hq.PostJson("/api/org-units", new CreateOrgUnitRequest(region.Id, code + "_1", "Филиал «Брест-1»", new DateOnly(2025, 1, 1))).Read<OrgUnitDto>();
        var regional = new SaveUnitPaymentRequest("ООО «Демо Лизинг»", "190000099", PaymentPurpose.Default, [Erip, BynAccount]);
        var own = new SaveUnitPaymentRequest("Филиал «Брест-1» ООО «Демо Лизинг»", "190000099", "Платёж по договору {{договор.номер}}", [EurAccount]);

        (await hq.PutJson($"/api/org-units/{region.Id}/payment", regional)).EnsureSuccessStatusCode();
        var inherited = await manager.GetJson<UnitPaymentDto>($"/api/org-units/{branch.Id}/payment");
        var set = await hq.PutJson($"/api/org-units/{branch.Id}/payment", own).Read<UnitPaymentDto>();
        var tree = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var back = await hq.DeleteAsync($"/api/org-units/{branch.Id}/payment", TestContext.Current.CancellationToken).Read<UnitPaymentDto>();

        Assert.Equal((false, region.Id, "Брестский регион", 2), (inherited.Own, inherited.SourceUnitId, inherited.SourceUnitName, inherited.Methods.Count));
        Assert.Equal((true, branch.Id, "BY05DEMO30120000000000000102"), (set.Own, set.SourceUnitId, Assert.Single(set.Methods).Account));
        Assert.Equal([true, true], tree.Where(u => u.Id == region.Id || u.Id == branch.Id).Select(u => u.OwnPayment));
        Assert.Equal((false, region.Id), (back.Own, back.SourceUnitId));
    }

    [Fact]
    public async Task Settings_are_checked_and_changed_by_the_reference_data_administrator_only()
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var unit = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.Code == "minsk1_d3");
        var invalid = new SaveUnitPaymentRequest(
            "ООО «Демо Лизинг»", "190000099", "Лизинговый платёж", [BynAccount with { Account = "BY33DEMO30120000000000000101" }, Erip with { Currency = "EUR" }]);

        var denied = await manager.PutJson($"/api/org-units/{unit.Id}/payment", Minsk1);
        var rejected = await hq.PutJson($"/api/org-units/{unit.Id}/payment", invalid);
        var errors = JsonNode.Parse(await rejected.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!["errors"]!.AsObject().Select(e => e.Key).Order(StringComparer.Ordinal);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        Assert.Equal(["methods[0].account", "methods[1].currency", "purposeTemplate"], errors);
    }

    [Fact]
    public async Task The_contract_offers_its_units_methods_with_what_the_product_changes()
    {
        var (contract, setup) = await new BillingTests(api).ConcludeAsync();
        using var hq = await api.CreateClientAsync("hq.admin");
        using var owner = await api.CreateClientAsync("product.owner");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var minsk1 = (await hq.GetJson<List<OrgUnitDto>>("/api/org-units")).Single(u => u.Code == "minsk1");
        (await hq.PutJson($"/api/org-units/{minsk1.Id}/payment", Minsk1)).EnsureSuccessStatusCode();
        var subsidy = new PaymentMethod(
            PaymentMethodKind.BankTransfer, "BYN", ["BYN"], Account: "BY90DEMO30120000000000000900", BankName: "ОАО «Демо Банк»", Bic: "DEMOBY2X", Title: "Субсидия");

        var plain = await manager.GetJson<ContractPaymentMethods>($"/api/contracts/{contract.Id}/payment-methods");
        var denied = await manager.PutJson($"/api/products/{setup.ProductId}/payment", new SaveProductPaymentRequest([], [], ForeignCurrencyRule.Convert));
        (await owner.PutJson($"/api/products/{setup.ProductId}/payment", new SaveProductPaymentRequest([PaymentUse.ConvertedTransfer], [subsidy], ForeignCurrencyRule.Convert)))
            .EnsureSuccessStatusCode();
        var supplemented = await manager.GetJson<ContractPaymentMethods>($"/api/contracts/{contract.Id}/payment-methods");
        (await owner.PutJson($"/api/products/{setup.ProductId}/payment", new SaveProductPaymentRequest([], [], ForeignCurrencyRule.ContractCurrencyOnly)))
            .EnsureSuccessStatusCode();
        var strict = await manager.GetJson<ContractPaymentMethods>($"/api/contracts/{contract.Id}/payment-methods");

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal((minsk1.Id, "EUR", $"Лизинговый платёж по договору {contract.Number} от {contract.SignedOn:dd.MM.yyyy}"), (plain.SourceUnitId, plain.Currency, plain.Purpose));
        Assert.All(plain.Methods, m => Assert.Null(m.Excluded));
        Assert.Equal(
            [null, PaymentExclusion.DisabledByProduct, null, PaymentExclusion.OtherContractCurrency],
            supplemented.Methods.Select(m => m.Excluded));
        Assert.Equal(PaymentMethodOrigin.Product, supplemented.Methods[^1].Origin);
        Assert.Equal(
            [PaymentExclusion.ForeignCurrencyNotAccepted, PaymentExclusion.ForeignCurrencyNotAccepted, null],
            strict.Methods.Select(m => m.Excluded));
    }

    [Fact]
    public async Task A_payment_in_another_currency_waits_for_an_accountant_when_the_product_accepts_the_contract_currency_only()
    {
        var billing = new BillingTests(api);
        var (contract, setup) = await billing.ConcludeAsync();
        await billing.SetRateAsync(contract.SignedOn);
        using var owner = await api.CreateClientAsync("product.owner");
        using var accountant = await api.CreateClientAsync("accountant");
        await BillingTests.AccountAsync(accountant, contract.Id);
        ManualPayment Payment(decimal amount) =>
            new(null, contract.SignedOn, amount, "BYN", setup.Client.DisplayName, null, $"Лизинговый платёж по договору {contract.Number}", null);

        (await owner.PutJson($"/api/products/{setup.ProductId}/payment", new SaveProductPaymentRequest([], [], ForeignCurrencyRule.ContractCurrencyOnly)))
            .EnsureSuccessStatusCode();
        var waiting = await accountant.PostJson("/api/payments", Payment(345m)).Read<PaymentRow>();
        var inEuro = await accountant.PostJson("/api/payments", Payment(100m) with { Currency = "EUR" }).Read<PaymentRow>();
        var bound = await accountant.PostJson($"/api/payments/{waiting.Id}/bind", new BindPaymentRequest(contract.Id, null)).Read<PaymentRow>();
        (await owner.PutJson($"/api/products/{setup.ProductId}/payment", new SaveProductPaymentRequest([], [], ForeignCurrencyRule.Convert)))
            .EnsureSuccessStatusCode();
        var converted = await accountant.PostJson("/api/payments", Payment(690m)).Read<PaymentRow>();

        Assert.Equal((PaymentState.Unmatched, (long?)null), (waiting.State, waiting.ContractId));
        Assert.Equal(contract.Id, inEuro.ContractId);
        Assert.Equal((contract.Id, PaymentMatch.Manual), (bound.ContractId, bound.MatchedBy!.Value));
        Assert.Equal((contract.Id, PaymentMatch.ContractNumber), (converted.ContractId, converted.MatchedBy!.Value));
    }
}
