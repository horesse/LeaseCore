using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>ORG-7, ORG-8, ORG-9, ORG-10: what a partner sees and does, and how sensitive data is masked for staff without <c>pii.read</c>.</summary>
public sealed class PartnerAccessTests(ApiFixture api)
{
    private const long AgentPartnerId = 1001;

    [Fact]
    public async Task Partner_sees_only_applications_it_takes_part_in()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var partner = await api.CreateClientAsync("agent.partner");
        var withAgent = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, WithAgent(setup))).Read<ApplicationDto>();
        var without = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, setup.Document())).Read<ApplicationDto>();

        var seen = await partner.GetAsync($"/api/applications/{withAgent.Id}", TestContext.Current.CancellationToken);
        var hidden = await partner.GetAsync($"/api/applications/{without.Id}", TestContext.Current.CancellationToken);
        var edit = await partner.PutJson($"/api/applications/{withAgent.Id}", new SaveApplicationRequest(WithAgent(setup)));

        Assert.Equal(HttpStatusCode.OK, seen.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);

        // ORG-10: an application of the bank's manager is read-only for the partner.
        Assert.Equal(HttpStatusCode.Forbidden, edit.StatusCode);
    }

    [Fact]
    public async Task Partner_creates_a_client_and_an_application_the_branch_sees()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var partner = await api.CreateClientAsync("agent.partner");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var gomel = await api.CreateClientAsync("gomel1.manager");

        // ORG-9: the partner has no pii.read, so even its own client comes back masked.
        var created = await partner.PostJson("/api/parties", PartyVisibilityTests.NewPerson(out _)).Read<JsonObject>();
        var client = new { Id = (long)created["id"]! };
        Assert.Equal("***", (string?)created["person"]!["birthDate"]);
        var document = setup.Document() with { Client = new ClientRef(client.Id) };
        var application = await partner.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, document)).Read<ApplicationDto>();
        var parties = (await partner.GetJson<JsonObject>("/api/parties?pageSize=200"))["items"]!.AsArray().Select(p => (long)p!["id"]!).ToList();

        // ORG-8: the partner's work lands in the unit that serves the partner (Минск-1), not in Гомель.
        Assert.Equal(client.Id, (await manager.GetJson<PartyDto>($"/api/parties/{client.Id}")).Id);
        Assert.Equal(application.Id, (await manager.GetJson<ApplicationDto>($"/api/applications/{application.Id}")).Id);
        Assert.Equal(HttpStatusCode.NotFound, (await gomel.GetAsync($"/api/applications/{application.Id}", TestContext.Current.CancellationToken)).StatusCode);

        // The partner's register holds the clients it brought, not the branch's other clients.
        Assert.Contains(client.Id, parties);
        Assert.DoesNotContain(setup.ClientId, parties);
    }

    [Fact]
    public async Task Partner_duplicate_names_only_the_serving_unit()
    {
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var partner = await api.CreateClientAsync("agent.partner");
        var existing = await manager.PostJson("/api/parties", PartyVisibilityTests.NewPerson(out _)).Read<PartyDto>();
        var copy = PartyVisibilityTests.NewPerson(out _);
        copy = copy with { Person = copy.Person! with { DocumentNumber = existing.Person!.DocumentNumber } };

        var response = await partner.PostJson("/api/parties", copy);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        // ORG-7: the answer names the unit, never the party.
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("Минск-1", body, StringComparison.Ordinal);
        Assert.DoesNotContain(existing.Person.LastName, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Internal_files_are_hidden_from_the_partner()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var partner = await api.CreateClientAsync("agent.partner");
        var application = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, WithAgent(setup))).Read<ApplicationDto>();

        var inner = await Upload(manager, application.Id, "scoring.pdf", isInternal: true);
        var shared = await Upload(manager, application.Id, "passport.pdf", isInternal: false);
        var staffView = await manager.GetJson<ApplicationDto>($"/api/applications/{application.Id}");
        var partnerView = await partner.GetJson<ApplicationDto>($"/api/applications/{application.Id}");
        var download = await partner.GetAsync($"/api/applications/{application.Id}/files/{inner.Id}", TestContext.Current.CancellationToken);

        Assert.True(inner.Internal);
        Assert.Equal(["scoring.pdf", "passport.pdf"], staffView.Files.Select(f => f.Name));
        Assert.Equal([shared.Id], partnerView.Files.Select(f => f.Id));
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
    }

    [Fact]
    public async Task Partner_has_no_access_to_the_catalog_products_and_compliance()
    {
        using var partner = await api.CreateClientAsync("agent.partner");

        foreach (var url in new[] { "/api/document-templates", "/api/org-units", "/api/contracts/conclusion-preview?applicationId=1" })
        {
            var response = await partner.GetAsync(url, TestContext.Current.CancellationToken);
            Assert.True(response.StatusCode == HttpStatusCode.Forbidden, $"{url}: {response.StatusCode}");
        }

        var decide = await partner.PostJson($"/api/parties/{AgentPartnerId}/compliance", new DecideComplianceRequest(ComplianceStatus.Approved, null));
        Assert.Equal(HttpStatusCode.Forbidden, decide.StatusCode);
    }

    [Fact]
    public async Task Sensitive_party_data_is_masked_without_pii_read()
    {
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var owner = await api.CreateClientAsync("product.owner");
        var person = await manager.PostJson("/api/parties", PartyVisibilityTests.NewPerson(out _)).Read<PartyDto>();

        var full = await manager.GetJson<JsonObject>($"/api/parties/{person.Id}");
        var masked = await owner.GetJson<JsonObject>($"/api/parties/{person.Id}");
        var number = Assert.IsType<string>(person.Person!.DocumentNumber);

        Assert.Equal(number, (string?)full["person"]!["documentNumber"]);
        Assert.Equal($"{number[..2]} *****{number[^2..]}", (string?)masked["person"]!["documentNumber"]);
        Assert.Equal("***", (string?)masked["person"]!["birthDate"]);
        Assert.Equal("***", (string?)masked["addresses"]![0]!["line"]);
        Assert.DoesNotContain(number, masked.ToJsonString(), StringComparison.Ordinal);

        // A user who sees masks cannot save them back over the real data.
        var save = await owner.PutJson($"/api/parties/{person.Id}", new SavePartyRequest(
            person.Kind, person.Person, null, null, person.Roles, person.Contacts, person.Addresses, person.BankAccounts));
        Assert.Equal(HttpStatusCode.Forbidden, save.StatusCode);
    }

    [Fact]
    public async Task Contract_card_masks_the_client_compliance_without_pii_read()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var owner = await api.CreateClientAsync("product.owner");
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();

        var masked = await owner.GetAsync($"/api/contracts/{contract.Id}", TestContext.Current.CancellationToken);
        var json = JsonNode.Parse(await masked.Content.ReadAsStringAsync(TestContext.Current.CancellationToken))!;

        // The product owner works in the head office and sees every branch, but has no pii.read (ORG-9).
        Assert.Equal(HttpStatusCode.OK, masked.StatusCode);
        Assert.Equal("***", (string?)json["compliance"]);
    }

    private static ApplicationDocument WithAgent(ApplicationCatalog setup)
    {
        var document = setup.Document();
        return document with { Participants = [.. document.Participants!, new Participant(ParticipantRole.Agent, AgentPartnerId)] };
    }

    private static async Task<ApplicationFileDto> Upload(HttpClient client, long applicationId, string name, bool isInternal)
    {
        var content = new ByteArrayContent("%PDF-1.4\n%test\n"u8.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        using var form = new MultipartFormDataContent { { content, "file", name } };
        var response = await client.PostAsync(
            $"/api/applications/{applicationId}/files?internal={isInternal.ToString().ToLowerInvariant()}", form, TestContext.Current.CancellationToken);
        return await response.Read<ApplicationFileDto>();
    }
}
