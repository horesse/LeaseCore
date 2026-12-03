using System.Net;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Infrastructure.Auditing;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Parties.Endpoints.Access;
using LeaseCore.SharedKernel.Masking;
using LeaseCore.SharedKernel.Security;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>CMN-3: who, when, what and the correlation id of every change, in the transaction of the change.</summary>
public sealed class AuditTests(ApiFixture api)
{
    [Fact]
    public async Task Contract_history_names_who_changed_what_and_the_request_it_came_from()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();

        var activate = await manager.PostJson($"/api/contracts/{contract.Id}/activate", new ContractActionRequest(contract.SignedOn, "Акт №1"));
        var trace = Assert.Single(activate.EnsureSuccessStatusCode().Headers.GetValues(Correlation.Header));

        var history = await manager.GetJson<List<AuditEntryDto>>($"/api/contracts/{contract.Id}/audit");
        var hidden = await gomel.GetAsync($"/api/contracts/{contract.Id}/audit", TestContext.Current.CancellationToken);

        // Every event of the contract's stream is an entry: its name first, then its fields (docs/marten.md).
        var concluded = Assert.Single(history, e => e.Action == AuditAction.Recorded && Event(e) == "Договор заключён");
        Assert.Equal("Менеджер Минск-1", concluded.UserName);
        Assert.Contains(concluded.Changes, c => c.Field == "Number" && c.New == contract.Number);
        Assert.Contains(history, e => e.Action == AuditAction.Recorded && Event(e) == "Подписана редакция" && e.RootId == contract.Id);
        Assert.All(history, e => Assert.Equal(("contracts.Contract", (long?)contract.Id), (e.Entity, e.EntityId)));

        var activated = Assert.Single(history, e => e.Action == AuditAction.Recorded && e.CorrelationId == trace);
        Assert.Equal("Изменён статус", Event(activated));
        var status = Assert.Single(activated.Changes, c => c.Field == nameof(Contract.Status));
        Assert.Equal(nameof(ContractStatus.Active), status.New);
        Assert.True(activated.OccurredAt > concluded.OccurredAt);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    private static string? Event(AuditEntryDto entry) => entry.Changes.FirstOrDefault(c => c.Field == "Событие")?.New;

    /// <summary>
    /// The journal needs <c>audit.read</c> (design A10): the users get a role with it for the whole company, once. What
    /// they see of it is still limited by what they may read, and masked without <c>party.pii</c>.
    /// </summary>
    private async Task ReadTheJournalAsync(params string[] logins)
    {
        using var hq = await api.CreateClientAsync("hq.admin");
        const string name = "Чтение журнала (тесты)";
        var role = (await hq.GetJson<List<AccessRoleRow>>("/api/access/roles")).FirstOrDefault(r => r.Name == name)?.Id
            ?? (await hq.PostJson("/api/access/roles", new SaveAccessRoleRequest(name, null, [Permissions.AuditRead])).Read<AccessRoleDto>()).Id;
        foreach (var login in logins)
        {
            var account = (await hq.GetJson<AccountPage>($"/api/access/accounts?search={login}")).Items.Single(a => a.Login == login);
            var held = await hq.GetJson<AssignmentPage>($"/api/access/assignments?employeeId={account.EmployeeId}&roleId={role}");
            if (held.Items.Count == 0)
            {
                (await hq.PostJson("/api/access/assignments", new AssignRoleRequest(account.EmployeeId!.Value, role, null, true, api.Clock.Today, null, "Тесты журнала")))
                    .EnsureSuccessStatusCode();
            }

            using var user = await api.CreateClientAsync(login);
            // The assignment is delivered through the outbox. A concurrent read can cache the old permissions for a minute.
            var status = await Eventually.Async(async () =>
            {
                using var response = await user.GetAsync("/api/audit?pageSize=1", TestContext.Current.CancellationToken);
                return response.StatusCode;
            }, status => status != HttpStatusCode.Forbidden, TimeSpan.FromSeconds(75));
            Assert.True(status == HttpStatusCode.OK, $"Expected {login} to have {Permissions.AuditRead}, got {(int)status}.");
        }
    }

    [Fact]
    public async Task Journal_hides_other_branches_and_masks_sensitive_fields_without_pii_read()
    {
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var owner = await api.CreateClientAsync("product.owner");
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        var request = PartyVisibilityTests.NewPerson(out _);
        await ReadTheJournalAsync("minsk1.manager", "product.owner", "gomel1.manager");
        var party = await manager.PostJson("/api/parties", request).Read<PartyDto>();
        var document = "MP" + TestJson.Unique(7);
        (await manager.PutJson($"/api/parties/{party.Id}", request with { Person = request.Person! with { DocumentNumber = document } }))
            .EnsureSuccessStatusCode();

        var url = $"/api/audit?entity=parties.Party&entityId={party.Id}";
        var readable = await manager.GetJson<AuditPage>(url);
        var masked = await owner.GetJson<AuditPage>(url);
        var otherBranch = await gomel.GetJson<AuditPage>(url);

        var change = Assert.Single(readable.Items.Single(e => e.Action == AuditAction.Modified).Changes, c => c.Field == "Person.DocumentNumber");
        Assert.Equal((request.Person!.DocumentNumber, document), (change.Old, change.New));
        var hiddenChange = Assert.Single(masked.Items.Single(e => e.Action == AuditAction.Modified).Changes, c => c.Field == "Person.DocumentNumber");
        Assert.Equal(Mask.Apply(document, MaskMode.Partial), hiddenChange.New);
        Assert.Equal(2, readable.Total);
        Assert.Empty(otherBranch.Items);
    }

    [Fact]
    public async Task A_rejected_change_leaves_nothing_in_the_journal()
    {
        using var manager = await api.CreateClientAsync("minsk1.manager");
        await ReadTheJournalAsync("minsk1.manager");
        var person = PartyVisibilityTests.NewPerson(out _);
        var created = (await manager.PostJson("/api/parties", person)).EnsureSuccessStatusCode();
        var saved = await manager.GetJson<AuditPage>($"/api/audit?correlationId={Assert.Single(created.Headers.GetValues(Correlation.Header))}");

        // The same document again: the unique index refuses the insert, so the audit row of that save must roll back too.
        var response = await manager.PostJson("/api/parties", person);
        var trace = Assert.Single(response.Headers.GetValues(Correlation.Header));
        var journal = await manager.GetJson<AuditPage>($"/api/audit?correlationId={trace}");

        Assert.Equal(AuditAction.Added, Assert.Single(saved.Items, e => e.Entity == "parties.Party").Action);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(journal.Items);
    }

    [Fact]
    public async Task Partner_has_no_access_to_the_journal()
    {
        using var partner = await api.CreateClientAsync("agent.partner");

        var response = await partner.GetAsync("/api/audit", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
