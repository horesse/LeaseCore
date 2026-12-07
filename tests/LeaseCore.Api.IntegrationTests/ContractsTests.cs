using System.Net;
using System.Text.RegularExpressions;
using LeaseCore.Contracts.Conclusion;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Contracts;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>CTR-1, CTR-2, CTR-7, PER-6, FRM-8 and E4 through the API, on real PostgreSQL and the Wolverine outbox.</summary>
public sealed partial class ContractsTests(ApiFixture api)
{
    [Fact]
    public async Task Contract_is_concluded_after_compliance_with_a_snapshot_formulas_and_a_schedule()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api, age => new Pricing(PricingKind.Formula, 10, Expression: $"if([item.chr.{age}] > 5, 30, 10)"));
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");

        // PER-6: the client is not checked yet, so the contract waits for compliance.
        var early = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null));
        var preview = await manager.GetJson<ConclusionPreview>($"/api/contracts/conclusion-preview?applicationId={application.Id}");
        await setup.ApproveClientAsync(api);
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, early.StatusCode);
        Assert.Contains(preview.Problems, p => p.Contains("не проверен", StringComparison.Ordinal));
        Assert.Equal($"{setup.ProductCode.ToUpperInvariant()}-{api.Clock.Today.Year}-······", preview.NumberPattern);

        // CTR-2: the product's default mask; CTR-7: signed, with the client's compliance as a field of its own.
        Assert.Equal($"{setup.ProductCode.ToUpperInvariant()}-{api.Clock.Today.Year}-000001", contract.Number);
        Assert.Equal((ContractStatus.Signed, ClientComplianceStatus.Approved, application.Number), (contract.Status, contract.Compliance, contract.ApplicationNumber));

        // CTR-1: the snapshot names the client, the guarantor and the supplier, and every characteristic with its dictionary name.
        var snapshot = contract.Snapshot;
        Assert.Equal(setup.Client.DisplayName, snapshot.Client.Party.DisplayName);
        Assert.Equal("Поручитель", Assert.Single(snapshot.Participants).RoleName);
        Assert.Equal(setup.Supplier.DisplayName, Assert.Single(snapshot.Suppliers).Party.DisplayName);
        Assert.Equal(["Возраст", "Цвет"], snapshot.Items[0].Characteristics.Select(c => c.Name));
        Assert.Equal("Зелёный", snapshot.Items[1].Characteristics.Single(c => c.Code == setup.Color).Display);
        Assert.Contains(snapshot.Dictionaries, d => d.DictionaryCode == setup.ColorDictionary && d.Code == "green" && d.Name == "Зелёный");
        Assert.Contains(snapshot.Dictionaries, d => d.DictionaryCode == "legal-forms" && d.Name != null);

        // FRM-8: the expression next to its result, per item.
        Assert.Equal((12m, (string?)null), (snapshot.Items[0].Rate.Value, snapshot.Items[0].Rate.Expression));
        Assert.Equal((10m, 30m), (snapshot.Items[0].MinAdvance.Value, snapshot.Items[1].MinAdvance.Value));
        Assert.Contains("> 5, 30, 10)", snapshot.Items[1].MinAdvance.Expression, StringComparison.Ordinal);

        // SCH-1–3: the schedule is built from the signing date; the financed amount is 170 000 less 30%.
        Assert.Equal((170_000m, 119_000m), (contract.Cost, contract.Financed));
        Assert.Equal(119_000m, contract.Schedule.Totals.Principal);
        Assert.Equal(contract.SignedOn, contract.Schedule.Lines[0].PlannedDate);

        // APP-5 through the outbox: the application follows the contract.
        var contracted = await EventuallyAsync(
            () => manager.GetJson<ApplicationDto>($"/api/applications/{application.Id}"), a => a.Status == ApplicationStatus.Contracted);
        Assert.Contains(contract.Number, contracted.History[^1].Comment, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Numbers_have_no_gaps_when_contracts_are_concluded_at_once()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var applications = new List<ApplicationDto>();
        for (var i = 0; i < 6; i++)
        {
            applications.Add(await setup.ApproveApplicationAsync(api));
        }

        // Seven requests at once, the first application twice: one of those two fails and must not take a number.
        var requests = applications.Prepend(applications[0]).Select(async application =>
        {
            using var manager = await api.CreateClientAsync("minsk1.manager");
            return await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null));
        });
        var responses = await Task.WhenAll(requests);
        var contracts = new List<ContractDto>();
        foreach (var response in responses.Where(r => r.IsSuccessStatusCode))
        {
            contracts.Add(await response.Read<ContractDto>());
        }

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(Enumerable.Range(1, 6), contracts.Select(c => int.Parse(c.Number[^6..], System.Globalization.CultureInfo.InvariantCulture)).Order());
    }

    [Fact]
    public async Task A_fleet_is_signed_once_with_separate_numbered_contracts_and_schedules()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var single = setup.Document();
        var fleet = single with
        {
            Items = Enumerable.Range(0, 20).Select(i => single.ItemList[i % 2] with { Cost = 20_000 + i * 100 }).ToList(),
        };
        var application = await setup.ApproveApplicationAsync(api, fleet);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var groups = Enumerable.Range(0, 20).Select(i => new ContractGroup([i], i + 1)).ToArray();
        var request = new ConcludeContractBatchRequest(application.Id, null, groups);
        using var invalid = await manager.PostJson("/api/contracts/conclusion-batch", request with { Groups = [.. groups.Take(19), groups[0]] });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);

        var preview = await manager.PostJson("/api/contracts/conclusion-batch-preview", request).Read<ContractBatchPreview>();
        Assert.Equal(20, preview.Schedules.Count);
        Assert.Equal(fleet.TotalCost, preview.Schedules.Sum(s => s.Cost));
        Assert.Equal(20, preview.Schedules.Select(s => s.Lines.First(l => l.Kind == ScheduleLineKind.Lease).PlannedDate).Distinct().Count());

        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => manager.PostJson("/api/contracts/conclusion-batch", request)));
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var signed = await Assert.Single(results, r => r.IsSuccessStatusCode).Read<ContractBatchResult>();
        Assert.Equal(20, signed.Contracts.Select(c => c.Number).Distinct().Count());
        var first = await manager.GetJson<ContractDto>($"/api/contracts/{signed.Contracts[0].Id}");
        Assert.Single(first.Snapshot.Items);
        Assert.Equal(TestJson.Serialize(preview.Schedules[0]), TestJson.Serialize(first.Schedule));
        var last = await manager.GetJson<ContractDto>($"/api/contracts/{signed.Contracts[^1].Id}");
        Assert.Single(last.Snapshot.Items);
        Assert.Equal(TestJson.Serialize(preview.Schedules[^1]), TestJson.Serialize(last.Schedule));
        var contracted = await EventuallyAsync(
            () => manager.GetJson<ApplicationDto>($"/api/applications/{application.Id}"), a => a.Status == ApplicationStatus.Contracted);
        Assert.Equal(ApplicationStatus.Contracted, contracted.Status);
        var list = await manager.GetJson<LeaseCore.Contracts.Endpoints.PagedResult<ContractListItem>>($"/api/contracts?applicationId={application.Id}");
        Assert.Equal(20, list.Total);
    }

    [Fact]
    public async Task Signed_revision_does_not_change_when_the_client_dictionary_and_product_change()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var admin = await api.CreateClientAsync("hq.admin");
        var concluded = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();

        // E4: the client is renamed, the dictionary value is renamed, the product gets version 2 with another rate.
        var client = setup.Client;
        var renamed = $"{client.Organization!.Name} Групп";
        (await manager.PutJson($"/api/parties/{client.Id}", new SavePartyRequest(
            client.Kind, null, client.Organization with { Name = renamed }, client.Unp, client.Roles, client.Contacts, client.Addresses, client.BankAccounts)))
            .EnsureSuccessStatusCode();
        (await admin.PutJson($"/api/dictionaries/{setup.ColorDictionary}/entries/{setup.GreenEntryId}", new UpdateEntryRequest("Тёмно-зелёный", 1)))
            .EnsureSuccessStatusCode();
        var v1 = await admin.GetJson<ProductVersionDto>($"/api/products/{setup.ProductId}/versions/1");
        await admin.PostJson($"/api/products/{setup.ProductId}/draft", new { }).Read<ProductVersionDto>();
        (await admin.PutJson($"/api/products/{setup.ProductId}/draft", new SaveProductDraftRequest(v1.Terms with { Rate = Pricing.Fixed(11.5m) }, v1.Form, v1.Rules)))
            .EnsureSuccessStatusCode();
        (await admin.PostJson($"/api/products/{setup.ProductId}/draft/publish", new PublishProductRequest(api.Clock.Today, null)))
            .EnsureSuccessStatusCode();

        var contract = await manager.GetJson<ContractDto>($"/api/contracts/{concluded.Id}");
        var changes = await manager.GetJson<List<ContractChange>>($"/api/contracts/{concluded.Id}/changes");

        Assert.Equal(TestJson.Serialize(concluded.Snapshot), TestJson.Serialize(contract.Snapshot));
        Assert.Equal(TestJson.Serialize(concluded.Schedule), TestJson.Serialize(contract.Schedule));
        Assert.Equal((client.DisplayName, "Зелёный", 1), (contract.ClientName, contract.Snapshot.Items[0].Characteristics.Single(c => c.Code == setup.Color).Display, contract.ProductVersionNumber));
        Assert.Contains(changes, c => c.Path == "client" && c.Now == renamed);
        Assert.Contains(changes, c => c.Path == $"dictionary:{setup.ColorDictionary}:green" && c.Then == "Зелёный" && c.Now == "Тёмно-зелёный");
        Assert.Contains(changes, c => c.Path == "product" && c.Now.Contains("версия 2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Lifecycle_goes_from_signed_through_handover_to_buyout()
    {
        var (contract, manager) = await ConcludeAsync();
        using var _ = manager;

        var complete = await manager.PostJson($"/api/contracts/{contract.Id}/complete", new ContractActionRequest(null, null));
        var active = await manager.PostJson($"/api/contracts/{contract.Id}/activate", new ContractActionRequest(contract.SignedOn, "Акт передачи №1"))
            .Read<ContractDto>();
        var terminate = await manager.PostJson($"/api/contracts/{contract.Id}/terminate", new ContractActionRequest(null, null));
        var bought = await manager.PostJson($"/api/contracts/{contract.Id}/buyout", new ContractActionRequest(null, null)).Read<ContractDto>();
        var again = await manager.PostJson($"/api/contracts/{contract.Id}/activate", new ContractActionRequest(null, null));

        Assert.Equal(HttpStatusCode.Conflict, complete.StatusCode);
        Assert.Equal((ContractStatus.Active, contract.SignedOn), (active.Status, active.ActivatedOn));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, terminate.StatusCode);
        Assert.Equal(ContractStatus.BoughtOut, bought.Status);
        Assert.Equal(
            [ContractStatus.Signed, ContractStatus.Active, ContractStatus.BoughtOut], bought.History.Select(h => h.Status));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Compliance_decisions_keep_their_history_and_reach_the_contract()
    {
        var (contract, manager) = await ConcludeAsync();
        using var _ = manager;
        using var officer = await api.CreateClientAsync("compliance");

        var forbidden = await manager.PostJson($"/api/parties/{contract.ClientId}/compliance", new DecideComplianceRequest(ComplianceStatus.Approved, null));
        var noReason = await officer.PostJson($"/api/parties/{contract.ClientId}/compliance", new DecideComplianceRequest(ComplianceStatus.ManualReview, " "));
        var review = await officer.PostJson($"/api/parties/{contract.ClientId}/compliance", new DecideComplianceRequest(ComplianceStatus.ManualReview, "Нужны документы бенефициара"))
            .Read<ComplianceDto>();
        var followed = await EventuallyAsync(
            () => manager.GetJson<ContractDto>($"/api/contracts/{contract.Id}"), c => c.Compliance == ClientComplianceStatus.ManualReview);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, noReason.StatusCode);
        Assert.Equal(ComplianceStatus.ManualReview, review.Status);
        Assert.Equal([ComplianceStatus.ManualReview, ComplianceStatus.Approved], review.Decisions.Select(d => d.Status));
        Assert.Equal(ContractStatus.Signed, followed.Status);
    }

    [Fact]
    public async Task Contract_of_another_branch_is_not_found()
    {
        var (contract, manager) = await ConcludeAsync();
        using var _ = manager;
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        using var head = await api.CreateClientAsync("minsk.region.head");

        var read = await gomel.GetAsync($"/api/contracts/{contract.Id}", TestContext.Current.CancellationToken);
        var list = await gomel.GetJson<LeaseCore.Contracts.Endpoints.PagedResult<ContractListItem>>($"/api/contracts?number={contract.Number}");
        var activate = await gomel.PostJson($"/api/contracts/{contract.Id}/activate", new ContractActionRequest(null, null));
        var regional = await head.GetJson<ContractDto>($"/api/contracts/{contract.Id}");

        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Empty(list.Items);
        Assert.Equal(HttpStatusCode.NotFound, activate.StatusCode);
        Assert.Equal(contract.Number, regional.Number);
    }

    private async Task<(ContractDto Contract, HttpClient Manager)> ConcludeAsync()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        var manager = await api.CreateClientAsync("minsk1.manager");
        return (await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>(), manager);
    }

    /// <summary>Outbox events are handled after the request returns: waits until <paramref name="done"/> holds.</summary>
    private static async Task<T> EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (true)
        {
            var value = await read();
            if (done(value) || DateTime.UtcNow > deadline)
            {
                return value;
            }

            await Task.Delay(200, TestContext.Current.CancellationToken);
        }
    }
}
