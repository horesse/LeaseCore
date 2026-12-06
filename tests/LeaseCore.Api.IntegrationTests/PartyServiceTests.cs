using System.Net;
using LeaseCore.Infrastructure.Notifications;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Egr;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Parties.Endpoints.Access;
using LeaseCore.Parties.Handlers;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// The party design (canvas P4–P10): who serves a party, the client's and the partner's own data, the date a change
/// takes effect from, the people of an organization with their powers of attorney, the party's files and the lookup in
/// the state register.
/// </summary>
public sealed class PartyServiceTests(ApiFixture api)
{
    [Fact]
    public async Task Minimal_party_can_be_registered_and_its_consent_withdrawn()
    {
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var admin = await api.CreateClientAsync("hq.admin");
        var request = PartyVisibilityTests.NewPerson(out _);
        var party = await manager.PostJson("/api/parties", request with
        {
            Person = request.Person! with { DocumentType = null, DocumentNumber = null, BirthDate = null },
            Addresses = [], Contacts = [],
        }).Read<PartyDto>();
        Assert.Null(party.Person!.DocumentNumber);
        Assert.Null(party.Person.BirthDate);

        var today = api.Clock.Today;
        var url = $"/api/access/privacy-consents/{party.Id}";
        var consent = await admin.PostJson(url, new RecordPrivacyConsent("Обратная связь", "notice-01", "signed-01", today, today.AddMonths(1)))
            .Read<ConsentResult>();
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.GetAsync(url, TestContext.Current.CancellationToken)).StatusCode);
        var withdrawal = await admin.PostJson($"{url}/{consent.Id}/withdraw", new WithdrawPrivacyConsent("withdrawal-01")).Read<ConsentResult>();
        Assert.NotNull(withdrawal.WithdrawnAt);
        Assert.Equal("withdrawal-01", withdrawal.WithdrawalReference);
    }

    private sealed record ConsentResult(long Id, DateTimeOffset? WithdrawnAt, string? WithdrawalReference);

    [Fact]
    public async Task Privacy_request_requires_a_verified_reply_and_all_storage_reviews()
    {
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var admin = await api.CreateClientAsync("hq.admin");
        var party = await manager.PostJson("/api/parties", PartyVisibilityTests.NewPerson(out _)).Read<PartyDto>();
        var url = $"/api/access/privacy-requests/{party.Id}";
        var received = api.Clock.Today;
        var request = await admin.PostJson(url, new RegisterPrivacyRequest(PrivacyRequestKind.Information, "intake-01", "verified-01", received))
            .Read<PrivacyRequestResult>();
        Assert.InRange(request.DueOn, received.AddDays(5), received.AddDays(12));
        var completion = new CompletePrivacyRequest(PrivacyRequestOutcome.Provided, "decision-01", "reply-01", []);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostJson($"{url}/{request.Id}/complete", completion)).StatusCode);
        var locations = Enum.GetValues<PrivacyDataLocation>().Select(type => new PrivacyLocationReview(type, $"evidence-{type}")).ToArray();
        var closed = await admin.PostJson($"{url}/{request.Id}/complete", completion with { Locations = locations }).Read<PrivacyRequestResult>();
        Assert.NotNull(closed.ClosedAt);
    }

    [Fact]
    public async Task Approved_erasure_removes_profile_history_without_removing_the_current_card()
    {
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var admin = await api.CreateClientAsync("hq.admin");
        var input = PartyVisibilityTests.NewPerson(out _);
        var party = await manager.PostJson("/api/parties", input).Read<PartyDto>();
        var updated = input with { Person = input.Person! with { FirstName = "Пётр" } };
        (await manager.PutJson($"/api/parties/{party.Id}", updated)).EnsureSuccessStatusCode();
        var historyUrl = $"/api/parties/{party.Id}/history";
        Assert.True((await admin.GetJson<List<PartyVersionDto>>(historyUrl)).Count > 1);
        var url = $"/api/access/privacy-requests/{party.Id}";
        var request = await admin.PostJson(url, new RegisterPrivacyRequest(PrivacyRequestKind.Erasure, "intake-02", "verified-02", api.Clock.Today))
            .Read<PrivacyRequestResult>();

        var erased = await admin.PostJson($"{url}/{request.Id}/erase-profile-copies", new ErasePrivacyCopies("approved-02")).Read<PrivacyRequestResult>();
        Assert.NotNull(erased.CopiesErasedAt);
        Assert.Single(await admin.GetJson<List<PartyVersionDto>>(historyUrl));
        Assert.Equal("Пётр", (await admin.GetJson<PartyDto>($"/api/parties/{party.Id}")).Person!.FirstName);
    }

    private sealed record PrivacyRequestResult(long Id, DateOnly DueOn, DateTimeOffset? ClosedAt, DateTimeOffset? CopiesErasedAt);

    [Fact]
    public async Task Manager_client_and_partner_data_are_saved_and_the_change_keeps_its_effective_date_in_the_history()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        var card = await minsk1.GetJson<CurrentEmployeeDto>("/api/employees/me");
        var me = (await minsk1.GetJson<List<EmployeeDto>>("/api/employees")).Single(e => e.PersonnelNumber == card.PersonnelNumber);
        var unp = "19" + TestJson.Unique(7);
        var company = PartyVisibilityTests.NewCompany(unp) with
        {
            Roles = [new PartyRole(PartyRoleKind.Client), new PartyRole(PartyRoleKind.Partner, PartnerKind.Agent)],
            Addresses = [new Address(AddressKind.Legal, "BY", "Брест", "ул. Советская, 1")],
            ManagerId = me.Id,
            Client = new ClientProfile("small", ClientSource.Direct),
            Partner = new PartnerProfile(
                [], "А-11", api.Clock.Today, null, null, 1.5m, CommissionBase.AssetCost, CommissionPayout.AfterFirstPayment,
                "BY13NBRB3600900000002Z00AB00"),
        };

        var created = await minsk1.PostJson("/api/parties", company).Read<PartyDto>();
        var row = Assert.Single((await minsk1.GetJson<PartyPage>($"/api/parties?search={unp}")).Items);

        Assert.Equal(me.Id, created.ManagerId);
        Assert.Equal(me.FullName, created.Names?.Manager);
        Assert.Equal((me.FullName, "Брест"), (row.ManagerName, row.City));
        Assert.Equal(new ClientProfile("small", ClientSource.Direct, null, api.Clock.Today), created.Client);
        Assert.Equal(1.5m, created.Partner?.CommissionPercent);
        Assert.Equal(api.Clock.Today, created.EffectiveFrom);

        var from = api.Clock.Today.AddDays(-3);
        var renamed = company with
        {
            Organization = company.Organization! with { HeadName = "Орлов Е. В." },
            EffectiveFrom = from,
            ChangeReason = "Новый устав",
        };
        (await minsk1.PutJson($"/api/parties/{created.Id}", renamed)).EnsureSuccessStatusCode();
        var latest = (await minsk1.GetJson<List<PartyVersionDto>>($"/api/parties/{created.Id}/history"))[0];

        Assert.Equal((from, "Новый устав"), (latest.EffectiveFrom, latest.ChangeReason));
        Assert.Equal(["Organization.HeadName"], latest.Changes.Select(c => c.Path));
    }

    [Fact]
    public async Task Partner_data_is_checked_against_the_party()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        var company = PartyVisibilityTests.NewCompany("19" + TestJson.Unique(7)) with
        {
            Roles = [new PartyRole(PartyRoleKind.Partner, PartnerKind.Supplier)],
        };

        var foreignIban = await minsk1.PostJson("/api/parties", company with { Partner = new PartnerProfile(PayoutIban: "BY00ALFA0000000000000000000") });
        var tooMuch = await minsk1.PostJson("/api/parties", company with { Partner = new PartnerProfile(CommissionPercent: 120) });
        var lost = await minsk1.PostJson("/api/parties", company with { ManagerId = 999_999 });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, foreignIban.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooMuch.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, lost.StatusCode);
    }

    [Fact]
    public async Task Organization_employee_signs_on_a_power_of_attorney_with_its_scan_until_it_expires()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        var organization = await minsk1.PostJson("/api/parties", PartyVisibilityTests.NewCompany("19" + TestJson.Unique(7))).Read<PartyDto>();
        var scan = await Upload(minsk1, organization.Id, "doverennost.pdf").Read<PartyFileDto>();
        var person = PartyVisibilityTests.NewPerson(out var lastName).Person!;
        var poa = new PowerOfAttorney("14/2026", api.Clock.Today.AddDays(-10), api.Clock.Today.AddDays(30), "договоры лизинга, акты", scan.Id);

        var signer = await minsk1.PostJson(
            $"/api/parties/{organization.Id}/employees",
            Employee(null, person, "Главный бухгалтер", SigningAuthority.PowerOfAttorney, poa)).Read<OrgEmployeeDto>();
        var head = await minsk1.PostJson(
            $"/api/parties/{organization.Id}/employees",
            Employee(null, PartyVisibilityTests.NewPerson(out _).Person, "Директор", SigningAuthority.Charter, null)).Read<OrgEmployeeDto>();
        var again = await minsk1.PostJson($"/api/parties/{organization.Id}/employees", Employee(signer.PersonId, null, "Бухгалтер", SigningAuthority.None, null));
        var sameDocument = await minsk1.PostJson($"/api/parties/{organization.Id}/employees", Employee(null, person, "Бухгалтер", SigningAuthority.None, null));
        var linkedScan = await minsk1.DeleteAsync($"/api/parties/{organization.Id}/files/{scan.Id}", TestContext.Current.CancellationToken);
        var people = await minsk1.GetJson<List<OrgEmployeeDto>>($"/api/parties/{organization.Id}/employees");

        Assert.StartsWith(lastName, signer.Name, StringComparison.Ordinal);
        Assert.True(signer.CanSign);
        Assert.Equal(poa, signer.PowerOfAttorney);
        Assert.True(head.CanSign);
        Assert.Equal(2, people.Count);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, sameDocument.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, linkedScan.StatusCode);
        Assert.Equal(PartyKind.Individual, (await minsk1.GetJson<PartyDto>($"/api/parties/{signer.PersonId}")).Kind);

        // A month later the power of attorney has expired: the person still works there but no longer signs.
        var expired = await minsk1.PutJson(
            $"/api/parties/{organization.Id}/employees/{signer.Id}",
            Employee(null, null, "Главный бухгалтер", SigningAuthority.PowerOfAttorney, poa with { ValidUntil = api.Clock.Today.AddDays(-1) })).Read<OrgEmployeeDto>();
        Assert.False(expired.CanSign);
    }

    [Fact]
    public async Task Employees_of_an_organization_are_as_visible_as_the_organization()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        using var gomel1 = await api.CreateClientAsync("gomel1.manager");
        var organization = await minsk1.PostJson("/api/parties", PartyVisibilityTests.NewCompany("19" + TestJson.Unique(7))).Read<PartyDto>();
        var request = Employee(null, PartyVisibilityTests.NewPerson(out _).Person, "Директор", SigningAuthority.Charter, null);

        var foreignWrite = await gomel1.PostJson($"/api/parties/{organization.Id}/employees", request);
        var foreignRead = await gomel1.GetAsync($"/api/parties/{organization.Id}/employees", TestContext.Current.CancellationToken);
        var ofPerson = await minsk1.PostJson($"/api/parties/{organization.Id}/employees", request);
        var person = await ofPerson.Read<OrgEmployeeDto>();
        var ofIndividual = await minsk1.PostJson($"/api/parties/{person.PersonId}/employees", request);

        Assert.Equal(HttpStatusCode.NotFound, foreignWrite.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignRead.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, ofIndividual.StatusCode);
    }

    [Fact]
    public async Task Powers_of_attorney_that_expire_in_30_days_are_announced_to_the_deal_managers_of_the_unit()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        var organization = await minsk1.PostJson("/api/parties", PartyVisibilityTests.NewCompany("19" + TestJson.Unique(7))).Read<PartyDto>();
        var poa = new PowerOfAttorney("7/2026", api.Clock.Today.AddDays(-100), api.Clock.Today.AddDays(30));
        var signer = await minsk1.PostJson(
            $"/api/parties/{organization.Id}/employees",
            Employee(null, PartyVisibilityTests.NewPerson(out _).Person, "Бухгалтер", SigningAuthority.PowerOfAttorney, poa)).Read<OrgEmployeeDto>();

        {
            await using var scope = api.Factory.Services.CreateAsyncScope();
            var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
            await bus.InvokeAsync(new RemindPowersOfAttorney(), TestContext.Current.CancellationToken);
            await bus.InvokeAsync(new RemindPowersOfAttorney(), TestContext.Current.CancellationToken);
        }

        var link = $"/parties/{organization.Id}/employees/{signer.Id}";
        var page = await Eventually.Async(() => NotificationTests.ListAsync(minsk1), p => p.Items.Any(n => n.Link == link));
        var notice = Assert.Single(page.Items, n => n.Link == link);
        Assert.Equal(NotificationKind.PowerOfAttorneyExpiring, notice.Kind);
        Assert.Contains(organization.DisplayName, notice.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_new_client_sent_to_compliance_is_announced_to_the_officers()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        using var officer = await api.CreateClientAsync("compliance");
        var client = await minsk1.PostJson(
            "/api/parties", PartyVisibilityTests.NewCompany("19" + TestJson.Unique(7)) with { RequestCompliance = true }).Read<PartyDto>();

        var link = $"/parties/{client.Id}";
        var page = await Eventually.Async(() => NotificationTests.ListAsync(officer), p => p.Items.Any(n => n.Link == link));
        var notice = Assert.Single(page.Items, n => n.Link == link);
        Assert.Equal((NotificationKind.ComplianceRequested, client.DisplayName), (notice.Kind, notice.Text));
    }

    [Fact]
    public async Task State_register_fills_an_organization_by_its_unp()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");

        var found = await minsk1.GetJson<EgrRecord>("/api/parties/egr/191998001");
        var unknown = await minsk1.GetAsync("/api/parties/egr/291998001", TestContext.Current.CancellationToken);
        var invalid = await minsk1.GetAsync("/api/parties/egr/12", TestContext.Current.CancellationToken);

        Assert.Equal(("ООО «ЕГР 191998001»", "Минск", "Действующий"), (found.ShortName, found.City, found.Status));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
    }

    [Fact]
    public async Task Files_of_a_party_are_uploaded_listed_downloaded_and_deleted()
    {
        using var minsk1 = await api.CreateClientAsync("minsk1.manager");
        using var gomel1 = await api.CreateClientAsync("gomel1.manager");
        using var masked = await api.CreateClientAsync("product.owner");
        var party = await minsk1.PostJson("/api/parties", PartyVisibilityTests.NewCompany("19" + TestJson.Unique(7))).Read<PartyDto>();

        var file = await Upload(minsk1, party.Id, "ustav.pdf").Read<PartyFileDto>();
        var listed = await minsk1.GetJson<List<PartyFileDto>>($"/api/parties/{party.Id}/files");
        var content = await minsk1.GetByteArrayAsync($"/api/parties/{party.Id}/files/{file.Id}", TestContext.Current.CancellationToken);
        var foreign = await gomel1.GetAsync($"/api/parties/{party.Id}/files/{file.Id}", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, (await masked.GetAsync($"/api/parties/{party.Id}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await masked.GetAsync($"/api/parties/{party.Id}/files", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await masked.GetAsync($"/api/parties/{party.Id}/files/{file.Id}", TestContext.Current.CancellationToken)).StatusCode);
        var deleted = await minsk1.DeleteAsync($"/api/parties/{party.Id}/files/{file.Id}", TestContext.Current.CancellationToken);

        Assert.Equal(("ustav.pdf", LeaseCore.Infrastructure.Files.FileKind.Pdf), (Assert.Single(listed).Name, file.Kind));
        Assert.Equal(Pdf, content);
        Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Empty(await minsk1.GetJson<List<PartyFileDto>>($"/api/parties/{party.Id}/files"));
    }

    private static readonly byte[] Pdf = "%PDF-1.4\n%%EOF\n"u8.ToArray();

    private static Task<HttpResponseMessage> Upload(HttpClient client, long partyId, string name)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(Pdf), "file", name } };
        return client.PostAsync($"/api/parties/{partyId}/files", form, TestContext.Current.CancellationToken);
    }

    private static SaveOrgEmployeeRequest Employee(long? personId, PersonDto? person, string position, SigningAuthority authority, PowerOfAttorney? poa) =>
        new(personId, person, position, null, null, "+375291112233", "work@example.by", ["contracts"], authority, poa, null);
}
