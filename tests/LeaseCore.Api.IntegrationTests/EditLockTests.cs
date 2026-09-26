using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LeaseCore.Contracts.Domain;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Contracts.Revisions;
using LeaseCore.Infrastructure.Persistence;
using LeaseCore.Origination.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>APP-7, CTR-8: one editor of an application or a contract draft at a time; the others see who and can take it over.</summary>
public sealed class EditLockTests(ApiFixture api)
{
    [Fact]
    public async Task Second_manager_sees_who_edits_the_application_cannot_save_until_taking_the_lock_over()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var first = await api.CreateClientAsync("minsk1.manager");
        using var second = await api.CreateClientAsync("hq.admin");
        var application = await first.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, setup.Document())).Read<ApplicationDto>();
        var url = $"/api/applications/{application.Id}/lock";

        var free = await second.GetAsync(url, TestContext.Current.CancellationToken);
        var mine = await first.PostJson(url, new { }).Read<EditLockState>();
        var extended = await first.PostJson(url, new { }).Read<EditLockState>();
        var held = await second.PostJson(url, new { }).Read<EditLockState>();
        var refused = await Send(second, HttpMethod.Put, $"/api/applications/{application.Id}", new SaveApplicationRequest(setup.Document(40)), application.Version);

        Assert.Equal(HttpStatusCode.NoContent, free.StatusCode);
        Assert.True(mine.Mine);
        Assert.True(extended.Mine);
        Assert.Equal(mine.AcquiredAt, extended.AcquiredAt);
        Assert.False(held.Mine);
        Assert.Equal(mine.HolderName, held.HolderName);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("Сейчас редактирует", await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);

        // «Снять блокировку»: the second manager takes it over and saves; the first now sees the second.
        var taken = await second.PostJson($"{url}?force=true", new { }).Read<EditLockState>();
        var saved = await Send(second, HttpMethod.Put, $"/api/applications/{application.Id}", new SaveApplicationRequest(setup.Document(40)), application.Version);
        var seen = await first.GetJson<EditLockState>(url);

        Assert.True(taken.Mine);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.False(seen.Mine);

        // Leaving the form releases it; releasing someone else's lock changes nothing.
        (await first.DeleteAsync(url, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        Assert.False((await first.GetJson<EditLockState>(url)).Mine);
        (await second.DeleteAsync(url, TestContext.Current.CancellationToken)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NoContent, (await first.GetAsync(url, TestContext.Current.CancellationToken)).StatusCode);
    }

    [Fact]
    public async Task Draft_of_a_supplementary_agreement_is_saved_only_by_the_lock_holder()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        var application = await setup.ApproveApplicationAsync(api);
        using var first = await api.CreateClientAsync("minsk1.manager");
        using var second = await api.CreateClientAsync("hq.admin");
        var contract = await first.PostJson("/api/contracts", new ConcludeContractRequest(application.Id, null)).Read<ContractDto>();
        var draft = await first.PostJson($"/api/contracts/{contract.Id}/draft", new OpenDraftRequest(RevisionKind.Details)).Read<DraftDto>();
        var url = $"/api/contracts/{contract.Id}/draft/lock";
        var input = new DraftInput(contract.SignedOn, contract.SignedOn, "Письмо клиента");

        Assert.True((await first.PostJson(url, new { }).Read<EditLockState>()).Mine);
        var held = await second.PostJson(url, new { }).Read<EditLockState>();
        var refused = await Send(second, HttpMethod.Put, $"/api/contracts/{contract.Id}/draft", input, draft.Version);
        var byHolder = await Send(first, HttpMethod.Put, $"/api/contracts/{contract.Id}/draft", input, draft.Version);

        Assert.False(held.Mine);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("Сейчас редактирует", await refused.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, byHolder.StatusCode);
    }

    private static Task<HttpResponseMessage> Send<T>(HttpClient client, HttpMethod method, string url, T body, int version)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, options: TestJson.Options) };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }
}
