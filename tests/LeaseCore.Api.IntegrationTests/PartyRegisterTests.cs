using System.Net;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Payments;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using ApplicationPage = LeaseCore.Origination.Endpoints.PagedResult<LeaseCore.Origination.Endpoints.ApplicationListItem>;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// PER-1 redesign (вне ТЗ): the party register's role tabs and filter chips, the duplicate check that opens a visible
/// card, the applications of one client and the masked history (ORG-9).
/// </summary>
public sealed class PartyRegisterTests(ApiFixture api)
{
    [Fact]
    public async Task Register_answers_400_to_a_query_value_it_cannot_parse()
    {
        using var hq = await api.CreateClientAsync("hq.admin");

        var page = await hq.GetAsync(new Uri("/api/parties?page=abc", UriKind.Relative), TestContext.Current.CancellationToken);
        var unit = await hq.GetAsync(new Uri("/api/parties?unitId=minsk", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, page.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unit.StatusCode);
        Assert.Equal("application/problem+json", page.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Register_counts_roles_and_filters_by_kind_compliance_and_unit_with_subunits()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        using var hq = await api.CreateClientAsync("hq.admin");
        var unp = "19" + TestJson.Unique(7);
        var company = PartyVisibilityTests.NewCompany(unp) with
        {
            Roles = [new PartyRole(PartyRoleKind.Client), new PartyRole(PartyRoleKind.Partner, PartnerKind.Supplier)],
        };
        var party = await minsk1.PostJson("/api/parties", company).Read<PartyDto>();
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        long Unit(string code) => units.Single(u => u.Code == code).Id;

        Task<PartyPage> List(string query) => hq.GetJson<PartyPage>($"/api/parties?search={unp}&{query}");

        var all = await List("");
        Assert.Equal(party.Id, Assert.Single(all.Items).Id);
        Assert.Equal(new PartyRoleCounts(1, 1, 1, 0), all.Counts);
        Assert.Equal(("Сидоров С. С.", 0, 0), (all.Items[0].HeadName, all.Items[0].Contracts, all.Items[0].OverdueContracts));
        Assert.Single((await List("role=Partner")).Items);
        var employees = await List("role=Employee");
        Assert.Empty(employees.Items);
        Assert.Equal(new PartyRoleCounts(1, 1, 1, 0), employees.Counts);
        Assert.Empty((await List("kind=Individual")).Items);
        Assert.Single((await List("kind=Organization&kind=Entrepreneur")).Items);
        Assert.Empty((await List("compliance=Approved")).Items);
        Assert.Single((await List("compliance=NotChecked")).Items);
        Assert.Single((await List($"unitId={Unit("minsk")}")).Items);
        Assert.Single((await List($"unitId={Unit("minsk1")}")).Items);
        Assert.Empty((await List($"unitId={Unit("gomel")}")).Items);
    }

    [Fact]
    public async Task Kind_tabs_count_within_the_role_and_partners_filter_by_their_kind()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        var unp = "19" + TestJson.Unique(7);
        var supplier = PartyVisibilityTests.NewCompany(unp) with
        {
            Roles = [new PartyRole(PartyRoleKind.Partner, PartnerKind.Supplier)],
        };
        await minsk1.PostJson("/api/parties", supplier).Read<PartyDto>();

        Task<PartyPage> List(string query) => minsk1.GetJson<PartyPage>($"/api/parties?search={unp}&{query}");

        var organizations = await List("role=Partner&kind=Organization");
        Assert.Single(organizations.Items);
        Assert.Equal(new PartyKindCounts(1, 0, 0, 1), organizations.Kinds);
        var individuals = await List("role=Partner&kind=Individual");
        Assert.Empty(individuals.Items);
        Assert.Equal(new PartyKindCounts(1, 0, 0, 1), individuals.Kinds);
        Assert.Equal(new PartyKindCounts(0, 0, 0, 0), (await List("role=Client")).Kinds);
        Assert.Single((await List("role=Partner&partnerKind=Supplier")).Items);
        var agents = await List("role=Partner&partnerKind=Agent");
        Assert.Empty(agents.Items);
        Assert.Equal(new PartyRoleCounts(1, 0, 1, 0), agents.Counts);
    }

    [Fact]
    public async Task Duplicate_check_opens_the_card_only_for_those_who_see_it()
    {
        var unp = "19" + TestJson.Unique(7);
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        using var gomel1 = await api.CreateClientAsync("gomel1.manager");
        var party = await minsk1.PostJson("/api/parties", PartyVisibilityTests.NewCompany(unp)).Read<PartyDto>();

        var own = await minsk1.PostJson("/api/parties/check-duplicate", new CheckDuplicateRequest(unp, null, null)).Read<DuplicateCheckResult>();
        var other = await gomel1.PostJson("/api/parties/check-duplicate", new CheckDuplicateRequest(unp, null, null)).Read<DuplicateCheckResult>();
        var none = await minsk1.PostJson("/api/parties/check-duplicate", new CheckDuplicateRequest("19" + TestJson.Unique(7), null, null))
            .Read<DuplicateCheckResult>();

        Assert.Equal((true, party.Id, party.DisplayName), (own.Exists, own.PartyId, own.DisplayName));
        Assert.Equal(PartyRoleKind.Client, Assert.Single(own.Roles!).Kind);
        Assert.Equal((true, "Филиал «Минск-1»", (long?)null, (string?)null), (other.Exists, other.ServingUnitName, other.PartyId, other.DisplayName));
        Assert.Null(other.Roles);
        Assert.False(none.Exists);
    }

    [Fact]
    public async Task History_masks_the_document_without_pii_read()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        using var productOwner = await api.CreateClientAsync("product.owner");
        var request = PartyVisibilityTests.NewPerson(out _);
        var party = await minsk1.PostJson("/api/parties", request).Read<PartyDto>();
        var number = "MP" + TestJson.Unique(7);
        (await minsk1.PutJson($"/api/parties/{party.Id}", request with { Person = request.Person! with { DocumentNumber = number } })).EnsureSuccessStatusCode();

        var plain = (await minsk1.GetJson<List<PartyVersionDto>>($"/api/parties/{party.Id}/history"))[0].Changes.Single(c => c.Path == "Person.DocumentNumber");
        var masked = (await productOwner.GetJson<List<PartyVersionDto>>($"/api/parties/{party.Id}/history"))[0].Changes.Single(c => c.Path == "Person.DocumentNumber");

        Assert.Equal((request.Person!.DocumentNumber, number), (plain.OldValue?.ToString(), plain.NewValue?.ToString()));
        Assert.Equal($"MP *****{number[^2..]}", masked.NewValue?.ToString());
        Assert.DoesNotContain(number, await (await productOwner.GetAsync($"/api/parties/{party.Id}/history", Ct)).Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Applications_are_listed_by_client()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");

        var own = await manager.GetJson<ApplicationPage>($"/api/applications?clientId={setup.ClientId}");
        var other = await manager.GetJson<ApplicationPage>($"/api/applications?clientId={setup.GuarantorId}");

        Assert.Equal(application.Id, Assert.Single(own.Items).Id);
        Assert.DoesNotContain(other.Items, a => a.Id == application.Id);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;
}

/// <summary>PER-1 redesign: «Договоры» and «Есть просрочка» need days to pass, so they run with the clock scenarios.</summary>
[Collection(nameof(ClockCollection))]
public sealed class PartyRegisterOverdueTests(ApiFixture api)
{
    [Fact]
    public async Task Register_shows_contracts_and_filters_clients_with_overdue_but_not_for_a_partner()
    {
        var billing = new BillingTests(api);
        var (contract, setup) = await billing.ConcludeAsync();
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var accountant = await api.CreateClientAsync("accountant");
        using var partner = await api.CreateClientAsync("agent.partner");
        var unp = setup.Client.Unp!;

        // The contract count follows the contract's events, which arrive through Kafka after the request returns.
        var before = Assert.Single((await Eventually.Async(
            () => manager.GetJson<PartyPage>($"/api/parties?search={unp}"),
            page => page.Items.Count == 1 && page.Items[0].Contracts == 1)).Items);
        Assert.Equal((1, 0), (before.Contracts, before.OverdueContracts));
        Assert.Empty((await manager.GetJson<PartyPage>($"/api/parties?search={unp}&overdue=true")).Items);

        // Three days after the advance fell due nothing is paid; a small payment runs the ledger.
        var advance = (await BillingTests.AccountAsync(accountant, contract.Id)).Charges.Single(c => c.Kind == ChargeKind.Advance);
        var day = advance.DueDate.AddDays(3);
        api.Clock.MoveTo(day);
        await billing.SetRateAsync(day);
        (await accountant.PostJson("/api/payments", new ManualPayment(contract.Id, day, 10m, "BYN", setup.Client.DisplayName, null, null, null)))
            .EnsureSuccessStatusCode();

        var overdue = await Eventually.Async(() => manager.GetJson<PartyPage>($"/api/parties?search={unp}&overdue=true"), p => p.Items.Count == 1);
        Assert.Equal((1, 1), (overdue.Items[0].Contracts, overdue.Items[0].OverdueContracts));
        Assert.Equal(HttpStatusCode.Forbidden, (await partner.GetAsync("/api/parties?overdue=true", TestContext.Current.CancellationToken)).StatusCode);
    }
}
