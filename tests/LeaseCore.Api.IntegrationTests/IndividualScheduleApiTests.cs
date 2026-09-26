using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Contracts.Revisions;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>SCH-7: a restructuring with the reimbursement of each payment typed by hand, the total controlled.</summary>
public sealed class IndividualScheduleApiTests(ApiFixture api)
{
    [Fact]
    public async Task Manual_reimbursement_is_saved_when_the_total_matches_and_refused_with_the_gap_otherwise()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
        var draft = await manager.PostJson($"/api/contracts/{contract.Id}/draft", new OpenDraftRequest(RevisionKind.Restructuring)).Read<DraftDto>();
        var editable = IndividualSchedule.Editable(draft.Schedule, draft.EffectiveFrom);
        var terms = contract.Snapshot.Terms;
        DraftTermsInput Terms(IReadOnlyList<ManualPrincipal>? manual) => new(
            terms.TermMonths, terms.ScheduleType, terms.PaymentDay, terms.BuyoutPercent, terms.SeasonalCoefficients,
            contract.Snapshot.Items.Select(i => i.Rate.Value ?? 0m).ToList(), manual);

        // The first payment takes 1 000 more, the last one 1 000 less: the total stays.
        var manual = editable.Select(l => new ManualPrincipal(l.Number, l.Principal)).ToList();
        manual[0] = manual[0] with { Principal = manual[0].Principal + 1000m };
        manual[^1] = manual[^1] with { Principal = manual[^1].Principal - 1000m };
        var wrong = manual.Select((m, i) => i == 1 ? m with { Principal = m.Principal - 5m } : m).ToList();
        var refused = await Save(manager, contract.Id, draft.Version, new DraftInput(draft.SignedOn, draft.EffectiveFrom, "Письмо клиента", Terms(wrong)));
        var saved = await Save(manager, contract.Id, draft.Version, new DraftInput(draft.SignedOn, draft.EffectiveFrom, "Письмо клиента", Terms(manual))).Read<DraftDto>();

        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Contains("не хватает 5,00", await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        var lines = IndividualSchedule.Editable(saved.Schedule, saved.EffectiveFrom);
        Assert.Equal(manual.Select(m => m.Principal), lines.Select(l => l.Principal));
        Assert.Equal(contract.Schedule.Totals.Principal, saved.Schedule.Totals.Principal);
        Assert.True(lines[0].Income == editable[0].Income && lines[1].Income < editable[1].Income);
        Assert.Contains(saved.Changes, c => c.Path == "terms.manualPrincipal");
        Assert.Empty(saved.Problems);
    }

    private static Task<HttpResponseMessage> Save(HttpClient client, long contractId, int version, DraftInput input)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/contracts/{contractId}/draft") { Content = JsonContent.Create(input, options: TestJson.Options) };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
