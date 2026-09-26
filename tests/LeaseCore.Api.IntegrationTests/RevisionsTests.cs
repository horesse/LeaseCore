using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Errors;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>
/// CTR-3–6 and SCH-4 through the API: drafts of supplementary agreements with versions, diff and rollback, the
/// kinds, signing with a past effective date and the contract on a date as we knew it (E6 without the payments,
/// which PAY-6 re-allocates on day 12). The clock moves, so these run alone.
/// </summary>
[Collection(nameof(ClockCollection))]
public sealed class RevisionsTests(ApiFixture api)
{
    [Fact]
    public async Task Restructuring_is_drafted_in_versions_and_signed_effective_from_the_past()
    {
        var (contract, _) = await ConcludeAsync();
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var concludedOn = contract.SignedOn;
        api.Clock.MoveTo(concludedOn.AddDays(40));
        var today = api.Clock.Today;
        var effectiveFrom = concludedOn.AddDays(20);

        // CTR-6: the first version is the revision in force with today's dates.
        var opened = await manager.PostJson($"/api/contracts/{contract.Id}/draft", new OpenDraftRequest(RevisionKind.Restructuring)).Read<DraftDto>();
        Assert.Equal((2, 1, "Изменение графика"), (opened.Number, opened.Version, opened.KindName));
        Assert.Equal([FieldGroup.Terms], opened.Editable);
        Assert.Contains(opened.Problems, p => p.Contains("ничего не меняет", StringComparison.Ordinal));

        var terms = Terms(contract, termMonths: 48);
        var v2 = await SaveAsync(manager, contract.Id, 1, new DraftInput(today, effectiveFrom, "Письмо клиента", terms)).Read<DraftDto>();
        var stale = await SaveAsync(manager, contract.Id, 1, new DraftInput(today, effectiveFrom, null, terms));
        var v3 = await SaveAsync(manager, contract.Id, 2, new DraftInput(today, effectiveFrom, "Письмо клиента", terms with { TermMonths = 60 })).Read<DraftDto>();

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Contains(v2.Changes, c => c is { Path: "terms.termMonths", Label: "Срок, мес.", Old: "36", New: "48" });
        Assert.Empty(v2.Problems);

        // CTR-6: two versions compared with human names; a rollback is a new version with the old payload.
        var diff = await manager.GetJson<List<FieldChange>>($"/api/contracts/{contract.Id}/draft/diff?from=2&to=3");
        Assert.Equal(("Срок, мес.", "48", "60"), (Assert.Single(diff).Label, diff[0].Old, diff[0].New));
        var rolledBack = await PostAsync(manager, $"/api/contracts/{contract.Id}/draft/rollback", v3.Version, new RollbackDraftRequest(2)).Read<DraftDto>();
        Assert.Equal((4, 48), (rolledBack.Version, rolledBack.Snapshot.Terms.TermMonths));
        Assert.Equal([4, 3, 2, 1], rolledBack.Versions.Select(v => v.Number));
        Assert.Equal(2, rolledBack.Versions[0].RestoredFrom);

        // SCH-4: the lines before the effective date are the first revision's; the rest runs to month 48.
        var inherited = contract.Schedule.Lines.Where(l => l.Kind == ScheduleLineKind.Advance || l.Date < effectiveFrom).ToList();
        Assert.Equal(inherited, rolledBack.Schedule.Lines.Take(inherited.Count));
        Assert.Equal(48, rolledBack.Schedule.Lines.Where(l => l.Kind == ScheduleLineKind.Lease).Max(l => l.Number));
        Assert.Equal(contract.Financed, rolledBack.Schedule.Totals.Principal);

        // CTR-3, CTR-4: signed today, in force from the past.
        var signed = await PostAsync(manager, $"/api/contracts/{contract.Id}/draft/sign", 4, new { }).Read<ContractDto>();
        Assert.Equal([1, 2], signed.Revisions.Select(r => r.Number));
        Assert.Equal((2, RevisionKind.Restructuring, effectiveFrom, "Письмо клиента"), (signed.Revision.Number, signed.Revision.Kind, signed.Revision.EffectiveFrom, signed.Revision.Basis));
        Assert.Equal(48, signed.TermMonths);
        Assert.Null(signed.Draft);
        Assert.Equal(HttpStatusCode.NoContent, (await manager.GetAsync($"/api/contracts/{contract.Id}/draft", TestContext.Current.CancellationToken)).StatusCode);

        // CTR-5, E6: on a day after the effective date the contract is revision 2, but that day we knew only revision 1.
        var day = effectiveFrom.AddDays(5);
        var now = await manager.GetJson<ContractAsOfDto>($"/api/contracts/{contract.Id}/as-of?on={day:yyyy-MM-dd}");
        var knew = await manager.GetJson<ContractAsOfDto>($"/api/contracts/{contract.Id}/as-of?on={day:yyyy-MM-dd}&known={day:yyyy-MM-dd}");
        var before = await manager.GetJson<ContractAsOfDto>($"/api/contracts/{contract.Id}/as-of?on={concludedOn.AddDays(-1):yyyy-MM-dd}");
        Assert.Equal((2, 48), (now.Revision!.Number, now.Snapshot!.Terms.TermMonths));
        Assert.Equal((1, 36), (knew.Revision!.Number, knew.Snapshot!.Terms.TermMonths));
        Assert.Null(before.Revision);
    }

    [Fact]
    public async Task A_contract_has_one_draft_and_its_kind_limits_what_changes()
    {
        var (contract, setup) = await ConcludeAsync();
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var accountant = await api.CreateClientAsync("accountant");
        var today = api.Clock.Today;

        var denied = await accountant.PostJson($"/api/contracts/{contract.Id}/draft", new OpenDraftRequest(RevisionKind.Details));
        var draft = await manager.PostJson($"/api/contracts/{contract.Id}/draft", new OpenDraftRequest(RevisionKind.Details)).Read<DraftDto>();
        var second = await manager.PostJson($"/api/contracts/{contract.Id}/draft", new OpenDraftRequest(RevisionKind.Restructuring));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);

        // CTR-3: a change of details may not touch the term.
        var refused = await SaveAsync(manager, contract.Id, draft.Version, new DraftInput(today, today, null, Terms(contract, termMonths: 48)));
        var problem = await refused.Content.ReadFromJsonAsync<ValidationProblem>(TestJson.Options, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Contains("terms.termMonths", problem!.Errors.Keys);

        // Unchanged details are not worth signing; the client renamed in its card is.
        var unchanged = await PostAsync(manager, $"/api/contracts/{contract.Id}/draft/sign", draft.Version, new { });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unchanged.StatusCode);
        var client = setup.Client;
        var renamed = $"{client.Organization!.Name} Групп";
        (await manager.PutJson($"/api/parties/{client.Id}", new SavePartyRequest(
            client.Kind, null, client.Organization with { Name = renamed }, client.Unp, client.Roles, client.Contacts, client.Addresses, client.BankAccounts)))
            .EnsureSuccessStatusCode();
        var refreshed = await SaveAsync(manager, contract.Id, draft.Version, new DraftInput(today, today, "Смена наименования", RefreshClient: true)).Read<DraftDto>();
        Assert.Contains(refreshed.Changes, c => c.Path == "client.name" && c.New!.EndsWith("Групп", StringComparison.Ordinal));
        Assert.Equal(contract.Schedule.Lines, refreshed.Schedule.Lines);

        var signed = await PostAsync(manager, $"/api/contracts/{contract.Id}/draft/sign", refreshed.Version, new { }).Read<ContractDto>();
        Assert.EndsWith("Групп", signed.ClientName, StringComparison.Ordinal);
        Assert.Equal(RevisionKind.Details, signed.Revision.Kind);
        Assert.EndsWith("Групп", signed.Snapshot.Client.Party.DisplayName, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Termination_cuts_the_schedule_and_terminates_the_contract()
    {
        var (contract, _) = await ConcludeAsync();
        using var manager = await api.CreateClientAsync("minsk1.manager");
        api.Clock.MoveTo(contract.SignedOn.AddDays(45));
        var today = api.Clock.Today;

        var draft = await manager.PostJson($"/api/contracts/{contract.Id}/draft", new OpenDraftRequest(RevisionKind.Termination)).Read<DraftDto>();
        Assert.Contains(draft.Problems, p => p.Contains("причину", StringComparison.Ordinal));
        var saved = await SaveAsync(manager, contract.Id, draft.Version, new DraftInput(today, today, "Клиент вернул предмет")).Read<DraftDto>();
        var signed = await PostAsync(manager, $"/api/contracts/{contract.Id}/draft/sign", saved.Version, new { }).Read<ContractDto>();

        Assert.Equal((ContractStatus.Terminated, (DateOnly?)today), (signed.Status, signed.ClosedOn));
        Assert.All(signed.Schedule.Lines, l => Assert.True(l.Kind == ScheduleLineKind.Advance || l.Date < today));
        var closed = await manager.PostJson($"/api/contracts/{contract.Id}/draft", new OpenDraftRequest(RevisionKind.Details));
        Assert.Equal(HttpStatusCode.Conflict, closed.StatusCode);
    }

    private async Task<(ContractDto Contract, ApplicationCatalog Setup)> ConcludeAsync()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        return (await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>(), setup);
    }

    private static DraftTermsInput Terms(ContractDto contract, int termMonths) => new(
        termMonths, ScheduleType.Annuity, contract.Snapshot.Terms.PaymentDay, contract.Snapshot.Terms.BuyoutPercent, null,
        contract.Snapshot.Items.Select(i => i.Rate.Value ?? 0m).ToList());

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, long contractId, int version, DraftInput input) =>
        SendAsync(client, HttpMethod.Put, $"/api/contracts/{contractId}/draft", version, input);

    private static Task<HttpResponseMessage> PostAsync<T>(HttpClient client, string url, int version, T body) => SendAsync(client, HttpMethod.Post, url, version, body);

    private static Task<HttpResponseMessage> SendAsync<T>(HttpClient client, HttpMethod method, string url, int version, T body)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, options: TestJson.Options) };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private sealed record ValidationProblem(Dictionary<string, string[]> Errors);
}
