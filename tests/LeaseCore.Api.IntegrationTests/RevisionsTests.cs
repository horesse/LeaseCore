using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LeaseCore.Billing.Domain;
using LeaseCore.Billing.Endpoints;
using LeaseCore.Billing.Ledger;
using LeaseCore.Billing.Payments;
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
/// kinds, signing with a past effective date and the contract on a date as we knew it; PAY-6: the charges from the
/// effective date replaced and the payments re-allocated. The clock moves, so these run alone.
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
    public async Task Restructuring_from_the_past_replaces_the_charges_and_reallocates_the_payments()
    {
        var (contract, _) = await ConcludeAsync();
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var accountant = await api.CreateClientAsync("accountant");
        var billing = new BillingTests(api);
        var before = await BillingTests.AccountAsync(accountant, contract.Id);
        var first = before.Charges.Where(c => c.Kind == ChargeKind.Lease).MinBy(c => c.DueDate)!;
        var atSigning = before.Charges.Where(c => c.Kind != ChargeKind.Lease && c.DueDate < first.DueDate).ToList();
        var advanceDue = atSigning.Max(c => c.DueDate);

        // The advance and the commission are paid when due, lease payment 1 in full on its date.
        api.Clock.MoveTo(first.DueDate);
        await billing.SetRateAsync(advanceDue);
        await billing.SetRateAsync(first.DueDate);
        (await accountant.PostJson("/api/payments", new ManualPayment(contract.Id, advanceDue, atSigning.Sum(c => c.Amount), "EUR", "Клиент", null, null, null)))
            .EnsureSuccessStatusCode();
        var paid = await accountant.PostJson("/api/payments", new ManualPayment(contract.Id, first.DueDate, first.Amount, "EUR", "Клиент", null, null, null))
            .Read<PaymentRow>();
        Assert.Equal((PaymentState.Allocated, first.Amount), (paid.State, paid.Allocated));

        // CTR-4: ten days later a restructuring to 48 months is signed, in force from the day before payment 1.
        api.Clock.MoveTo(first.DueDate.AddDays(10));
        var today = api.Clock.Today;
        var effectiveFrom = first.DueDate.AddDays(-1);
        var draft = await manager.PostJson($"/api/contracts/{contract.Id}/draft", new OpenDraftRequest(RevisionKind.Restructuring)).Read<DraftDto>();
        var saved = await SaveAsync(manager, contract.Id, draft.Version, new DraftInput(today, effectiveFrom, "Письмо клиента", SameShape(contract, termMonths: 48)))
            .Read<DraftDto>();
        var signed = await PostAsync(manager, $"/api/contracts/{contract.Id}/draft/sign", saved.Version, new { }).Read<ContractDto>();
        var newFirst = signed.Schedule.Lines.Single(l => l.Kind == ScheduleLineKind.Lease && l.Number == first.Number);
        Assert.True(newFirst.Total < first.Amount);

        // PAY-6: the old charges from the effective date are annulled, the revision's own come instead, and the payment
        // of the old amount closes the new payment 1 and leaves the difference as an advance.
        var after = await Eventually.Async(() => accountant.GetJson<AccountView>($"/api/billing/contracts/{contract.Id}"), a => a.Replays.Count > 0);
        var replay = Assert.Single(after.Replays);
        var oldFromEffective = before.Charges.Where(c => c.Kind != ChargeKind.Commission && c.DueDate >= effectiveFrom).ToList();
        Assert.Equal((ReplayCause.Revision, (int?)2, effectiveFrom), (replay.Cause, replay.RevisionNumber, replay.From));
        Assert.Equal((oldFromEffective.Count, signed.Schedule.Lines.Count(l => l.Total > 0 && l.Date >= effectiveFrom)), (replay.ChargesAnnulled, replay.ChargesAdded));
        Assert.Equal((1, first.Amount, 1, newFirst.Total), (replay.AllocationsReversed, replay.AmountReversed, replay.AllocationsMade, replay.AmountAllocated));
        Assert.Equal((0m, first.Amount - newFirst.Total), (replay.AdvanceBefore, replay.AdvanceAfter));
        Assert.Equal(oldFromEffective.Select(c => c.Id).Order(), after.Annulled.Select(c => c.Id).Order());
        Assert.All(after.Annulled, c => Assert.Equal(2, c.RevisionNumber));

        var charge = after.Charges.Single(c => c.Kind == ChargeKind.Lease && c.Number == first.Number);
        var payment = after.Payments.Single(p => p.Id == paid.Id);
        Assert.Equal((newFirst.Total, ChargeState.Paid), (charge.Amount, charge.State));
        Assert.Equal((PaymentState.Advance, newFirst.Total, 1), (payment.State, payment.Allocated, payment.Reversals));
        Assert.Equal((0m, first.Amount - newFirst.Total), (after.Balance.Overdue, after.Balance.Advance));

        // E6: the account on the day after payment 1 as it stands now and as we knew it that day.
        var day = first.DueDate.AddDays(1);
        var now = await accountant.GetJson<AccountView>($"/api/billing/contracts/{contract.Id}?on={day:yyyy-MM-dd}");
        var knew = await accountant.GetJson<AccountView>($"/api/billing/contracts/{contract.Id}?on={day:yyyy-MM-dd}&known={day:yyyy-MM-dd}");
        Assert.Equal(first.Amount - newFirst.Total, now.Balance.Advance);
        Assert.Equal((day, 0m, first.Amount), (knew.KnownOn, knew.Balance.Advance, knew.Charges.Single(c => c.Kind == ChargeKind.Lease && c.Number == first.Number).Amount));
        Assert.Equal((PaymentState.Allocated, 0), (knew.Payments.Single(p => p.Id == paid.Id).State, knew.Payments.Single(p => p.Id == paid.Id).Reversals));
        Assert.Empty(knew.Annulled);
        Assert.Empty(knew.Replays);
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

    /// <summary>The contract's own schedule type and coefficients over a longer term: every payment gets smaller.</summary>
    private static DraftTermsInput SameShape(ContractDto contract, int termMonths) =>
        Terms(contract, termMonths) with { ScheduleType = contract.Snapshot.Terms.ScheduleType, SeasonalCoefficients = contract.Snapshot.Terms.SeasonalCoefficients };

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
