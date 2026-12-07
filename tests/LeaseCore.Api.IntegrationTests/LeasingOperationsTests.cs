using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Billing.Payments;
using LeaseCore.Catalog.Contracts;
using LeaseCore.Contracts.Assets;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Origination.Credit;
using LeaseCore.Origination.Contracts;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Products.Contracts;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

[Collection(nameof(ClockCollection))]
public sealed class LeasingOperationsTests(ApiFixture api)
{
    [Fact]
    public async Task Asset_history_is_persistent_and_limited_to_the_contracts_audience()
    {
        var (contract, _) = await new BillingTests(api).ConcludeAsync();
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var otherUnit = await api.CreateClientAsync("gomel1.manager");
        var index = contract.Snapshot.Items[0].Index;
        var url = $"/api/leasing-assets/{contract.Id}/{index}";
        var register = await manager.GetJson<LeasedAssetPage>("/api/leasing-assets?q=" + Uri.EscapeDataString(contract.Number));
        Assert.Contains(register.Items, item => item.ContractId == contract.Id && item.Index == index);
        var item = await manager.GetJson<LeasedAssetView>(url);
        Assert.Empty(item.History);
        Assert.Contains(AssetOperation.Inspection, item.Actions);
        Assert.Equal(AssetInspectionMode.General, item.Configuration.Inspection);
        Assert.DoesNotContain(AssetOperation.Registration, item.Actions);

        var request = new AssetOperationRequest(AssetOperation.SupplyOrder, contract.SignedOn, "П-1", "Поставщик", null,
            "Договор подписан", 100m, null, null, null, "BYN");
        await manager.PostJson(url + "/operations", request).Read<LeasedAssetView>();
        var inspection = new RecordInspectionRequest(contract.SignedOn, "Минск", null, "Повторный осмотр",
            new(InspectionReason.Scheduled, true, null, null, false));
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(TestJson.Serialize(inspection), Encoding.UTF8, "application/json"), "inspection");
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAACklEQVR42mMAAQAABQABDQottAAAAABJRU5ErkJggg==");
        form.Add(new ByteArrayContent(png), InspectionPhotoView.Overall.ToString(), "inspection.png");
        var reply = await manager.PostAsync(url + "/inspections", form, TestContext.Current.CancellationToken).Read<LeasedAssetView>();
        Assert.Equal(2, reply.History.Count);
        var saved = await manager.GetJson<LeasedAssetView>(url);
        Assert.Equal(2, saved.History.Count);
        Assert.Equal("Повторный осмотр", saved.History[0].Details.Note);
        Assert.Equal("Минск", saved.Asset.Location);
        Assert.Null(saved.History[0].Details.Mileage);
        Assert.False(saved.History[0].Checklist?.UsedAsIntended);
        Assert.Single(saved.History[0].Photos);
        var photoUrl = url + "/photos/" + saved.History[0].Photos[0].Id;
        using var photo = await manager.GetAsync(new Uri(photoUrl, UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        using var privatePhoto = await otherUnit.GetAsync(new Uri(photoUrl, UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, privatePhoto.StatusCode);
        using var denied = await otherUnit.GetAsync(new Uri(url, UriKind.Relative), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);

        var operationUrl = url + "/operations";
        await manager.PostJson(operationUrl, request with { Operation = AssetOperation.SupplierInvoice, Reference = "С-1" }).Read<LeasedAssetView>();
        await manager.PostJson(operationUrl, request with { Operation = AssetOperation.SupplierPaid, Reference = "ПП-1", Amount = 40m }).Read<LeasedAssetView>();
        using var duplicate = await manager.PostJson(operationUrl, request with { Operation = AssetOperation.SupplierPaid, Reference = "ПП-1", Amount = 40m });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, duplicate.StatusCode);
        Assert.Equal(40m, (await manager.GetJson<LeasedAssetView>(url)).Asset.SupplyPaid);

        using var admin = await api.CreateClientAsync("hq.admin");
        await admin.PostJson($"/api/contracts/{contract.Id}/terminate", new ContractActionRequest(contract.SignedOn, "Соглашение сторон")).Read<ContractDto>();
        await admin.PostJson(operationUrl, request with { Operation = AssetOperation.RecoveryStarted, Note = "Возврат предмета" }).Read<LeasedAssetView>();
        await admin.PostJson(operationUrl, request with { Operation = AssetOperation.Recovered, Reference = "Акт Р-1", Location = "Склад" }).Read<LeasedAssetView>();
        var valued = await admin.PostJson(operationUrl, request with { Operation = AssetOperation.Valuation, Party = "Оценщик" }).Read<LeasedAssetView>();
        Assert.Equal(AssetStatus.Stored, valued.Asset.Status);
        var sale = request with { Operation = AssetOperation.Sale, Party = "Покупатель", Reference = "Продажа № 1", Amount = 80m, Note = null };
        using var unapproved = await admin.PostJson(operationUrl, sale);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unapproved.StatusCode);
        var sold = await admin.PostJson(operationUrl, sale with { Note = "Протокол о согласовании цены № 1" }).Read<LeasedAssetView>();
        Assert.Equal(AssetStatus.Sold, sold.Asset.Status);
    }

    [Fact]
    public async Task Policy_correction_and_void_keep_history_and_update_coverage()
    {
        var operations = new AssetOperationsConfiguration(true, true, true, false, AssetInspectionMode.None, null,
            [new PolicyField("deductible", "Франшиза", PolicyFieldKind.Number, true)]);
        var setup = await ApplicationCatalog.ArrangeAsync(api, operations: operations);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var admin = await api.CreateClientAsync("hq.admin");
        using var otherUnit = await api.CreateClientAsync("gomel1.manager");
        var insurer = $"insurer_{TestJson.Unique(8)}";
        (await admin.PostJson("/api/dictionaries/insurers/entries",
            new CreateEntryRequest(insurer, "Испытательный страховщик", 10, new DateOnly(2020, 1, 1), null, null))).EnsureSuccessStatusCode();
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
        var url = $"/api/leasing-assets/{contract.Id}/0";
        var initial = await manager.GetJson<LeasedAssetView>(url);
        Assert.True(initial.Configuration.InsuranceRequired);
        Assert.Contains(AssetOperation.Registration, initial.Actions);
        Assert.DoesNotContain(AssetOperation.Inspection, initial.Actions);
        var request = new AssetOperationRequest(AssetOperation.Policy, contract.SignedOn, "П-1", "Подмена наименования", null,
            null, 20, contract.SignedOn.AddMonths(6), null, null, "BYN", InsurancePayer.Lessor, insurer, "property");
        using var incomplete = await manager.PostJson(url + "/operations", request);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, incomplete.StatusCode);
        request = request with { PolicyValues = new JsonObject { ["deductible"] = 100m } };
        var recorded = await manager.PostJson(url + "/operations", request).Read<LeasedAssetView>();
        var policy = Assert.Single(recorded.History);
        Assert.True(policy.CanChangePolicy);
        Assert.Equal("Испытательный страховщик", recorded.Asset.Insurer);
        var correction = request with { Until = contract.SignedOn.AddMonths(3) };
        using var denied = await otherUnit.PutJson($"{url}/policies/{policy.Entry}", correction);
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        var corrected = await manager.PutJson($"{url}/policies/{policy.Entry}", correction).Read<LeasedAssetView>();
        Assert.Equal(correction.Until, corrected.Asset.InsuredThrough);
        Assert.Equal(policy.Entry, corrected.History[0].ReplacesPolicyEntry);
        Assert.Equal(request.Until, corrected.History[1].Details.Until);
        using var stale = await manager.PutJson($"{url}/policies/{policy.Entry}", correction);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var cancelled = await manager.PostJson($"{url}/policies/{corrected.History[0].Entry}/void",
            new VoidAssetPolicyRequest("Записан по ошибке")).Read<LeasedAssetView>();
        Assert.Null(cancelled.Asset.InsuredThrough);
        Assert.Equal("Записан по ошибке", cancelled.History[0].VoidReason);
        Assert.All(cancelled.History, entry => Assert.False(entry.CanChangePolicy));
        var registration = new AssetOperationRequest(AssetOperation.Registration, contract.SignedOn, "1234", null, null,
            null, null, null, null, null, null, RegistrationAuthorityCode: "gai");
        var registered = await manager.PostJson(url + "/operations", registration).Read<LeasedAssetView>();
        Assert.Equal("1234", registered.Asset.RegistrationNumber);
        Assert.Contains(AssetOperation.Deregistration, registered.Actions);
    }

    [Fact]
    public async Task Separate_purchase_currency_is_converted_once_for_approval_and_contract()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api, formOptions: new ApplicationFormOptions(MonthlyInsurancePremium: false));
        await setup.ApproveClientAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var admin = await api.CreateClientAsync("hq.admin");
        using var region = await api.CreateClientAsync("minsk.region.head");
        var date = api.Clock.Today;
        (await admin.PutJson("/api/exchange-rates", new SetExchangeRateRequest("EUR", date, 3.40m, 1))).EnsureSuccessStatusCode();
        var document = setup.Document();
        document = document with
        {
            Items = [document.ItemList[0] with { Cost = 340_000m, PurchaseCurrency = "BYN", PurchaseExchangeRate = 999m }, document.ItemList[1]],
        };
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, document)).Read<ApplicationDto>();
        var url = $"/api/applications/{created.Id}";
        using var disabledPremium = await manager.PostJson(url + "/schedule", new SaveApplicationRequest(
            document with { Terms = document.Terms! with { MonthlyInsurancePremium = 15m } }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, disabledPremium.StatusCode);
        var preview = await manager.PostJson(url + "/schedule", new SaveApplicationRequest(document)).Read<SchedulePreviewDto>();
        Assert.Equal(185_000m, preview.Schedule.Cost);
        Assert.Equal(129_500m, preview.Schedule.Financed);
        var submitted = await manager.PostJson(url + "/submit", new StatusActionRequest(null)).Read<ApplicationDto>();
        var rate = submitted.Document.ItemList[0].PurchaseExchangeRate;
        Assert.Equal(1 / 3.40m, rate);
        (await admin.PutJson("/api/exchange-rates", new SetExchangeRateRequest("EUR", date, 4m, 1))).EnsureSuccessStatusCode();
        await region.PostJson(url + "/approve", new StatusActionRequest(null)).Read<ApplicationDto>();
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(created.Id, null)).Read<ContractDto>();
        Assert.Equal(preview.Schedule.Financed, contract.Schedule.Financed);
        Assert.Equal(100_000, contract.Snapshot.Items[0].Cost);
        Assert.Equal(340_000, contract.Snapshot.Items[0].PurchasePrice);
        Assert.Equal("BYN", contract.Snapshot.Items[0].PurchaseCurrency);
        Assert.Equal(rate, contract.Snapshot.Items[0].PurchaseExchangeRate);
        var asset = await manager.GetJson<LeasedAssetView>($"/api/leasing-assets/{contract.Id}/0");
        Assert.Equal("EUR", asset.Asset.Currency);
        Assert.Equal("BYN", asset.Asset.PurchaseCurrency);
        Assert.Equal(340_000, asset.Asset.Cost);
    }

    [Fact]
    public async Task Overdue_queue_shows_the_last_contact_and_keeps_history()
    {
        var (contract, _) = await new BillingTests(api).ConcludeAsync();
        using var accountant = await api.CreateClientAsync("accountant");
        var account = await BillingTests.AccountAsync(accountant, contract.Id);
        var due = account.Charges.Min(c => c.DueDate);
        api.Clock.MoveTo(due.AddDays(1));
        await new BillingTests(api).SetRateAsync(api.Clock.Today);
        await accountant.PostJson("/api/payments", new ManualPayment(contract.Id, api.Clock.Today, 1m, contract.Currency,
            "Плательщик", null, null, null)).Read<PaymentRow>();

        var queueUrl = "/api/billing/overdue?band=1&q=" + Uri.EscapeDataString(contract.Number);
        var row = Assert.Single((await accountant.GetJson<OverdueQueue>(queueUrl)).Queue.Items);
        Assert.True(row.CanRecordContact);
        var contacts = $"/api/billing/contracts/{contract.Id}/contacts";
        var request = new RecordContactRequest(ContactMethod.Call, "Договорились об оплате", due.AddDays(3), 100m, due.AddDays(4), "Проверить поступление");
        await accountant.PostJson(contacts, request).Read<CollectionContactView>();
        await accountant.PostJson(contacts, request with { Method = ContactMethod.Letter }).Read<CollectionContactView>();
        row = Assert.Single((await accountant.GetJson<OverdueQueue>(queueUrl)).Queue.Items);
        Assert.Equal(ContactMethod.Letter, row.LastContact?.Method);
        Assert.Equal(100m, row.LastContact?.PromiseAmount);
        Assert.Equal(2, (await accountant.GetJson<List<CollectionContactView>>(contacts)).Count);
        var portfolio = await accountant.GetJson<PortfolioReport>("/api/billing/portfolio");
        Assert.Contains(portfolio.Balances, r => r.Currency == contract.Currency && r.Overdue > 0);
        Assert.Contains(portfolio.Maturities, r => r.Currency == contract.Currency && r.Outstanding > 0);
    }

    [Fact]
    public async Task Currency_clause_settles_in_byn_and_revalues_the_unpaid_balance()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var region = await api.CreateClientAsync("minsk.region.head");
        using var admin = await api.CreateClientAsync("hq.admin");
        using var accountant = await api.CreateClientAsync("accountant");
        var document = setup.Document();
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId,
            document with
            {
                Terms = document.Terms! with { BynSettlement = true, MonthlyInsurancePremium = 15m },
                Items = document.ItemList.Select((item, index) => index == 0
                    ? item with { ManufacturerSubsidy = 1000m, SubsidyBasis = "Программа производителя" } : item).ToList(),
            })).Read<ApplicationDto>();
        await manager.PostJson($"/api/applications/{created.Id}/submit", new StatusActionRequest(null)).Read<ApplicationDto>();
        await region.PostJson($"/api/applications/{created.Id}/approve", new StatusActionRequest(null)).Read<ApplicationDto>();
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(created.Id, null)).Read<ContractDto>();
        Assert.True(contract.Snapshot.Terms.BynSettlement);
        Assert.Equal(document.TotalCost - 1000m, contract.Cost);
        Assert.Equal(1000m, contract.Snapshot.Items[0].ManufacturerSubsidy);
        Assert.All(contract.Schedule.Lines.Where(l => l.Kind == LeaseCore.Contracts.Contracts.ScheduleLineKind.Lease),
            line => Assert.Equal(line.Principal + line.Income + line.Vat + 15m, line.Total));
        var cashFlow = await accountant.GetJson<LeaseCashFlowReport>($"/api/contracts/{contract.Id}/lease-cash-flow?on={contract.SignedOn:yyyy-MM-dd}&rate=0&residual=0");
        Assert.True(cashFlow.ScheduledPayments > 0);
        Assert.Equal(cashFlow.ScheduledPayments, cashFlow.DiscountedTotal);
        var account = await BillingTests.AccountAsync(accountant, contract.Id);
        var first = account.Charges.Single(c => c.Kind == ChargeKind.Advance);
        var date = first.DueDate.AddDays(1);
        api.Clock.MoveTo(date);
        (await admin.PutJson("/api/exchange-rates", new SetExchangeRateRequest("EUR", first.DueDate, 3.45m, 1))).EnsureSuccessStatusCode();
        (await admin.PutJson("/api/exchange-rates", new SetExchangeRateRequest("EUR", date, 3.60m, 1))).EnsureSuccessStatusCode();
        var request = new ManualPayment(contract.Id, date, 360m, "BYN", "Плательщик", null, null, null);
        using var refused = await accountant.PostJson("/api/payments", request with { Currency = "EUR" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        var payment = await accountant.PostJson("/api/payments", request).Read<PaymentRow>();
        Assert.Equal(100m, payment.ContractAmount);
        account = await BillingTests.AccountAsync(accountant, contract.Id);
        var row = Assert.Single(account.CurrencyClause!, r => r.ChargeId == first.Id);
        Assert.Equal(first.Amount * 3.45m, row.BynAtDue);
        Assert.True(row.BynRemeasurement > 0);
    }

    [Fact]
    public async Task Versioned_limit_routes_the_application_to_a_quorate_vote()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var region = await api.CreateClientAsync("minsk.region.head");
        using var admin = await api.CreateClientAsync("hq.admin");
        var route = new CreditRouteRequest(setup.ProductId, api.Clock.Today, "EUR", 1_000m, 1_000_000m, 55, 2);
        await admin.PostJson("/api/credit/routes", route).Read<CreditRoute>();
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, setup.Document())).Read<ApplicationDto>();
        var submitted = await manager.PostJson($"/api/applications/{created.Id}/submit", new StatusActionRequest(null)).Read<ApplicationDto>();
        Assert.DoesNotContain(ApplicationAction.Approve, submitted.Actions);
        var url = $"/api/credit/applications/{created.Id}";
        await region.PostJson(url + "/assessment", new CreditAssessment(10_000m, 20, 20, 20, 20, "Оценка подтверждена документами")).Read<CreditDossier>();
        await region.PostJson(url + "/voting", new OpenCreditVoteRequest(api.Clock.GetUtcNow().AddDays(1), null, true)).Read<CreditDossier>();
        var vote = new CreditVoteRequest(CreditVoteChoice.Approve, "Риск допустим", null);
        await region.PostJson(url + "/votes", vote).Read<CreditDossier>();
        using var repeated = await region.PostJson(url + "/votes", vote);
        Assert.Equal(HttpStatusCode.Conflict, repeated.StatusCode);
        await admin.PostJson(url + "/votes", vote).Read<CreditDossier>();
        var resolved = await admin.PostJson(url + "/resolution", new CreditResolutionRequest("Протокол КК № 1", false)).Read<CreditDossier>();
        Assert.Equal(ApplicationStatus.Approved, resolved.Application.Status);
        Assert.Equal(2, resolved.Votes.Count);
    }

    [Fact]
    public async Task Leaseback_carries_evidence_and_collateral_to_the_signed_contract()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var region = await api.CreateClientAsync("minsk.region.head");
        using var admin = await api.CreateClientAsync("hq.admin");
        var document = setup.Document();
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, document)).Read<ApplicationDto>();
        var url = $"/api/applications/{created.Id}";
        var proofs = new List<FileLink>();
        foreach (var name in new[] { "owner.pdf", "encumbrances.pdf", "pledge.pdf" })
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent("%PDF-1.4"u8.ToArray()), "file", name);
            var file = await manager.PostAsync(url + "/files?internal=true", form, TestContext.Current.CancellationToken).Read<ApplicationFileDto>();
            proofs.Add(new(file.Id, file.Name, true));
        }
        var current = await manager.GetJson<ApplicationDto>(url);
        var leaseback = new LeasebackDetails(document.ItemList.Select((item, index) =>
            new LeasebackValuation(index, $"ОС-{index + 1}", item.Cost, item.Cost + 500m, "Оценщик", created.Date, LeasebackBasis.AgreedPrice, null)).ToList(),
            proofs[0].FileId, proofs[1].FileId, false, null);
        using var put = new HttpRequestMessage(HttpMethod.Put, url)
        {
            Content = JsonContent.Create(new SaveApplicationRequest(document with
            {
                Items = document.ItemList.Select(item => item with { SupplierId = null }).ToList(),
                Files = proofs,
                Leaseback = leaseback,
                Collateral = [new("Дополнительное оборудование", "С-1", 5000m, "EUR", proofs[2].FileId)],
            }), options: TestJson.Options),
        };
        put.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{current.Version}\""));
        await manager.SendAsync(put, TestContext.Current.CancellationToken).Read<ApplicationDto>();
        await manager.PostJson(url + "/submit", new StatusActionRequest(null)).Read<ApplicationDto>();
        using var bypass = await region.PostJson(url + "/approve", new StatusActionRequest(null));
        Assert.Equal(HttpStatusCode.Conflict, bypass.StatusCode);

        var dossier = $"/api/credit/applications/{created.Id}";
        await region.PostJson(dossier + "/assessment", new CreditAssessment(0m, 20, 20, 20, 20, "Документы проверены")).Read<CreditDossier>();
        await region.PostJson(dossier + "/voting", new OpenCreditVoteRequest(api.Clock.GetUtcNow().AddDays(1), 2, false)).Read<CreditDossier>();
        var vote = new CreditVoteRequest(CreditVoteChoice.Approve, "Риск допустим", null);
        await region.PostJson(dossier + "/votes", vote).Read<CreditDossier>();
        await admin.PostJson(dossier + "/votes", vote).Read<CreditDossier>();
        await admin.PostJson(dossier + "/resolution", new CreditResolutionRequest("Протокол КК № 2", false)).Read<CreditDossier>();
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(created.Id, null)).Read<ContractDto>();
        Assert.NotNull(contract.Snapshot.Leaseback);
        Assert.Single(contract.Snapshot.Collateral!);
        Assert.All(contract.Snapshot.Items, item => Assert.Equal(setup.ClientId, item.SupplierId));
    }
}
