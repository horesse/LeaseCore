using System.Net;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// ORG-3, ORG-4, ORG-5: a party belongs to the unit of the employee who registered it and is visible
/// to that unit and every unit above it. Seeded tree: hq → minsk → minsk1, hq → gomel → gomel1.
/// </summary>
public sealed class PartyVisibilityTests(ApiFixture api)
{
    [Fact]
    public async Task Party_is_visible_up_the_tree_and_hidden_from_siblings()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        var party = await minsk1.PostJson("/api/parties", NewPerson(out var lastName)).Read<PartyDto>();

        using var gomel1 = await api.CreateClientAsync("gomel1.manager");
        using var region = await api.CreateClientAsync("minsk.region.head");
        using var hq = await api.CreateClientAsync("hq.admin");

        Assert.Equal(HttpStatusCode.NotFound, (await gomel1.GetAsync($"/api/parties/{party.Id}", TestContext.Current.CancellationToken)).StatusCode);
        var asOfNow = Uri.EscapeDataString(DateTimeOffset.UtcNow.AddMinutes(1).ToString("O"));
        Assert.Equal(HttpStatusCode.NotFound, (await gomel1.GetAsync($"/api/parties/{party.Id}?asOf={asOfNow}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await region.GetAsync($"/api/parties/{party.Id}?asOf={asOfNow}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await gomel1.GetAsync($"/api/parties/{party.Id}/history", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await region.GetAsync($"/api/parties/{party.Id}/history", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await region.GetAsync($"/api/parties/{party.Id}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await hq.GetAsync($"/api/parties/{party.Id}", TestContext.Current.CancellationToken)).StatusCode);

        var gomelList = await gomel1.GetJson<PagedResult<PartyListItem>>($"/api/parties?search={Uri.EscapeDataString(lastName)}");
        var hqList = await hq.GetJson<PagedResult<PartyListItem>>($"/api/parties?search={Uri.EscapeDataString(lastName)}");
        Assert.Empty(gomelList.Items);
        Assert.Contains(hqList.Items, p => p.Id == party.Id);

        var update = await gomel1.PutJson($"/api/parties/{party.Id}", NewPerson(out _));
        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
    }

    [Fact]
    public async Task Duplicate_unp_names_the_serving_unit_without_revealing_the_party()
    {
        var unp = "19" + TestJson.Unique(7);
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        using var gomel1 = await api.CreateClientAsync("gomel1.manager");
        (await minsk1.PostJson("/api/parties", NewCompany(unp))).EnsureSuccessStatusCode();

        var check = await gomel1.PostJson("/api/parties/check-duplicate", new CheckDuplicateRequest(unp, null, null)).Read<DuplicateCheckResult>();
        var create = await gomel1.PostJson("/api/parties", NewCompany(unp));

        Assert.True(check.Exists);
        Assert.Equal("Филиал «Минск-1»", check.ServingUnitName);
        Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
        Assert.Contains("Филиал «Минск-1»", await create.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Duplicate_document_is_rejected()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        var person = NewPerson(out _);
        (await minsk1.PostJson("/api/parties", person)).EnsureSuccessStatusCode();

        var again = await minsk1.PostJson("/api/parties", person);

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Party_can_be_read_as_of_a_moment_and_keeps_history()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        var request = NewPerson(out var lastName);
        var party = await minsk1.PostJson("/api/parties", request).Read<PartyDto>();

        var renamed = request with { Person = request.Person! with { LastName = lastName + "а" } };
        (await minsk1.PutJson($"/api/parties/{party.Id}", renamed)).EnsureSuccessStatusCode();

        var history = await minsk1.GetJson<List<PartyVersionDto>>($"/api/parties/{party.Id}/history");
        var first = history.OrderBy(v => v.ValidFrom).First();
        var asOf = await minsk1.GetJson<PartyDto>($"/api/parties/{party.Id}?asOf={Uri.EscapeDataString(first.ValidFrom.ToString("O"))}");
        var now = await minsk1.GetJson<PartyDto>($"/api/parties/{party.Id}");

        Assert.Equal(2, history.Count);
        var edit = history.OrderBy(v => v.ValidFrom).Last();
        var lastNameChange = Assert.Single(edit.Changes, c => c.Path == "Person.LastName");
        Assert.Equal(lastName, lastNameChange.OldValue?.ToString());
        Assert.Equal(lastName + "а", lastNameChange.NewValue?.ToString());
        Assert.All(history, v => Assert.Equal("minsk1.manager", v.ChangedByName));
        Assert.Equal(lastName, asOf.Person!.LastName);
        Assert.Equal(lastName + "а", now.Person!.LastName);
    }

    [Fact]
    public async Task Client_can_be_hired_and_stays_with_the_serving_unit()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        using var hq = await api.CreateClientAsync("hq.admin");
        var client = await minsk1.PostJson("/api/parties", NewPerson(out _)).Read<PartyDto>();
        var units = await hq.GetJson<List<OrgUnitDto>>("/api/org-units");
        var gomel1 = units.Single(u => u.Code == "gomel1");

        var hired = await hq.PostJson("/api/employees", new
        {
            PartyId = client.Id,
            PersonnelNumber = "T" + TestJson.Unique(8),
            NewAccount = new NewAccountRequest("t" + TestJson.Unique(10), null),
            Position = "Кредитный эксперт",
            UnitId = gomel1.Id,
            From = new DateOnly(2026, 1, 1),
        });

        var party = await hq.GetJson<PartyDto>($"/api/parties/{client.Id}");
        Assert.Equal(HttpStatusCode.Created, hired.StatusCode);
        Assert.Contains(party.Roles, r => r.Kind == PartyRoleKind.Client);
        Assert.Contains(party.Roles, r => r.Kind == PartyRoleKind.Employee);
        Assert.Equal(client.OwnerUnitId, party.OwnerUnitId);
        Assert.Equal(HttpStatusCode.OK, (await minsk1.GetAsync($"/api/parties/{client.Id}", TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Manager_cannot_manage_the_org_tree()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");

        var response = await minsk1.PostJson("/api/org-units", new CreateOrgUnitRequest(null, "rogue", "Чужой филиал", new DateOnly(2026, 1, 1)));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    internal static SavePartyRequest NewPerson(out string lastName)
    {
        lastName = "Тестов" + TestJson.Unique(6);
        return new SavePartyRequest(
            PartyKind.Individual,
            new PersonDto(lastName, "Иван", "Петрович", new DateOnly(1980, 3, 15), "passport", "MP" + TestJson.Unique(7)),
            null,
            null,
            [new PartyRole(PartyRoleKind.Client)],
            [new Contact(ContactKind.Phone, "+375291234567")],
            [new Address(AddressKind.Residence, "BY", "Минск", "пр. Независимости, 1")],
            []);
    }

    internal static SavePartyRequest NewCompany(string unp) => new(
        PartyKind.Organization,
        null,
        new OrganizationDto("Ромашка " + unp, "ООО", "Сидоров С. С."),
        unp,
        [new PartyRole(PartyRoleKind.Client)],
        [],
        [],
        [new BankAccount("BY13NBRB3600900000002Z00AB00", "BYN", "NBRBBY2X")]);
}
