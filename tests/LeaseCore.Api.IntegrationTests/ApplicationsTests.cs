using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using LeaseCore.Catalog.Domain;
using LeaseCore.Catalog.Endpoints;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Parties.Domain;
using LeaseCore.Parties.Endpoints;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Endpoints;
using LeaseCore.Reference.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>APP-1–5 and CMN-2 through the API, on real PostgreSQL and RustFS.</summary>
public sealed class ApplicationsTests(ApiFixture api)
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj << >> endobj\ntrailer << >>\n%%EOF\n");

    [Fact]
    public async Task Draft_is_saved_incomplete_and_the_full_check_runs_on_submit()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");

        // APP-1: bound to the version in force today. APP-4: an empty draft is fine.
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();

        // Two tractors: the second has no color and is 7 years old with a 20% advance (rule «age > 5 → advance ≥ 30%»).
        var document = Document(setup, advance: 20, (1, "green"), (7, null));
        var saved = await Put(manager, created, document).Read<ApplicationDto>();
        var submit = await Post(manager, $"/api/applications/{created.Id}/submit", saved.Version);
        var problem = await submit.Content.ReadFromJsonAsync<JsonObject>(TestJson.Options, TestContext.Current.CancellationToken);
        var errors = problem!["errors"]!.AsObject();

        Assert.Equal((setup.VersionId, 1, ApplicationStatus.Draft), (created.ProductVersionId, created.ProductVersionNumber, created.Status));
        Assert.Matches(@"^З-\d{4}-\d{6}$", created.Number);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, submit.StatusCode);
        Assert.Contains($"items[1].characteristics.{setup.Color}", errors.Select(e => e.Key));
        Assert.Contains("items[1]", errors.Select(e => e.Key));
        Assert.DoesNotContain(errors, e => e.Key.StartsWith("items[0]", StringComparison.Ordinal));

        // Fixed: the color is set and the advance is 30%. The application goes to review and is approved.
        var fixedDoc = Document(setup, advance: 30, (1, "green"), (7, "green"));
        saved = await Put(manager, saved, fixedDoc).Read<ApplicationDto>();
        var check = await manager.PostJson($"/api/applications/{created.Id}/check", new { }).Read<ApplicationCheckDto>();
        var underReview = await Post(manager, $"/api/applications/{created.Id}/submit", saved.Version).Read<ApplicationDto>();
        var edit = await Put(manager, underReview, fixedDoc);

        // ORG-21: the author does not approve; ORG-20: so the author is not offered the step, the region's head is.
        using var region = await api.CreateClientAsync("minsk.region.head");
        var own = await Post(manager, $"/api/applications/{created.Id}/approve", underReview.Version);
        var forRegion = await region.GetJson<ApplicationDto>($"/api/applications/{created.Id}");
        var approved = await Post(region, $"/api/applications/{created.Id}/approve", underReview.Version).Read<ApplicationDto>();

        Assert.Empty(check.Errors);
        Assert.Equal(12m, check.Terms![1].Rate.Value);
        Assert.Equal(ApplicationStatus.UnderReview, underReview.Status);
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
        Assert.Equal([ApplicationAction.Reject, ApplicationAction.Withdraw], underReview.Actions);
        Assert.Equal(HttpStatusCode.Forbidden, own.StatusCode);
        Assert.Equal([ApplicationAction.Approve, ApplicationAction.Reject, ApplicationAction.Withdraw], forRegion.Actions);
        Assert.Equal(ApplicationStatus.Approved, approved.Status);
        Assert.Equal([ApplicationAction.Withdraw, ApplicationAction.Conclude], approved.Actions);
        Assert.Equal(
            [ApplicationStatus.Draft, ApplicationStatus.UnderReview, ApplicationStatus.Approved],
            approved.History.Select(h => h.Status));
        Assert.Equal(170_000m, (await manager.GetJson<LeaseCore.Origination.Endpoints.PagedResult<ApplicationListItem>>($"/api/applications?number={created.Number}")).Items.Single().TotalCost);
    }

    [Fact]
    public async Task Register_counts_stages_and_by_default_shows_the_applications_without_a_contract()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var draft = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();
        var other = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();
        (await Post(manager, $"/api/applications/{other.Id}/withdraw", other.Version, "Клиент передумал")).EnsureSuccessStatusCode();

        var stages = await manager.GetJson<List<ApplicationStageCount>>($"/api/applications/stages?productId={setup.ProductId}");
        var open = await manager.GetJson<LeaseCore.Origination.Endpoints.PagedResult<ApplicationListItem>>($"/api/applications?productId={setup.ProductId}&stage=open");
        var closed = await manager.GetJson<LeaseCore.Origination.Endpoints.PagedResult<ApplicationListItem>>($"/api/applications?productId={setup.ProductId}&stage=closed");
        var unknown = await manager.GetAsync(new Uri("/api/applications?stage=someday", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(Enum.GetValues<ApplicationStatus>().Length, stages.Count);
        Assert.Equal((1, 1, 0), (stages.Single(s => s.Status == ApplicationStatus.Draft).Count, stages.Single(s => s.Status == ApplicationStatus.Withdrawn).Count,
            stages.Single(s => s.Status == ApplicationStatus.Approved).Count));
        Assert.Equal([draft.Id], open.Items.Select(a => a.Id));
        Assert.Equal([other.Id], closed.Items.Select(a => a.Id));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unknown.StatusCode);
    }

    [Fact]
    public async Task Formula_that_fails_on_the_data_is_a_message_not_a_500()
    {
        // Section 5: a formula valid on save may still fail on the numbers of an application (1 year old → division by zero).
        var setup = await ApplicationCatalog.ArrangeAsync(api, age => new Pricing(PricingKind.Formula, 10, Expression: $"100 / ([item.chr.{age}] - 1)"));
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();
        var saved = await Put(manager, created, Document(setup, 30, (1, "green"))).Read<ApplicationDto>();

        var check = await manager.PostJson($"/api/applications/{created.Id}/check", new { });
        var preview = await manager.PostJson($"/api/applications/{created.Id}/schedule", new SaveApplicationRequest(Document(setup, 30, (1, "green"))));
        var submit = await Post(manager, $"/api/applications/{created.Id}/submit", saved.Version);

        foreach (var response in new[] { check, preview, submit })
        {
            var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.True((int)response.StatusCode < 500, $"{response.RequestMessage!.RequestUri}: {(int)response.StatusCode} {body}");
            Assert.True(body.Contains("деление на ноль", StringComparison.Ordinal), $"{response.RequestMessage!.RequestUri}: {body}");
        }
    }

    [Fact]
    public async Task Stale_version_is_a_conflict_and_does_not_overwrite()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();

        var first = await Put(manager, created, Document(setup, advance: 25, (1, "green"))).Read<ApplicationDto>();
        var second = await Put(manager, created, Document(setup, advance: 40, (1, "green")));
        var withoutVersion = await manager.PutJson($"/api/applications/{created.Id}", new SaveApplicationRequest(Document(setup, advance: 40)));
        var current = await manager.GetJson<ApplicationDto>($"/api/applications/{created.Id}");

        Assert.Equal(created.Version + 1, first.Version);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, withoutVersion.StatusCode);
        Assert.Equal(25m, current.Document.Terms!.AdvancePercent);
    }

    [Fact]
    public async Task Application_of_another_branch_is_invisible_with_its_files()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var minsk = await api.CreateClientAsync("minsk1.manager");
        using var gomel = await api.CreateClientAsync("gomel1.manager");
        var created = await minsk.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();
        var file = await Upload(minsk, created.Id, "offer.pdf", Pdf).Read<ApplicationFileDto>();

        Assert.Equal(HttpStatusCode.NotFound, (await gomel.GetAsync($"/api/applications/{created.Id}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await gomel.GetAsync($"/api/applications/{created.Id}/files/{file.Id}", TestContext.Current.CancellationToken)).StatusCode);
        Assert.Empty((await gomel.GetJson<LeaseCore.Origination.Endpoints.PagedResult<ApplicationListItem>>($"/api/applications?number={created.Number}")).Items);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await gomel.PostJson($"/api/applications/{created.Id}/schedule", new SaveApplicationRequest(Document(setup, advance: 30, (1, "green"))))).StatusCode);
    }

    [Fact]
    public async Task Preliminary_schedule_is_built_from_the_unsaved_form_and_nothing_is_stored()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();

        // APP-6: two tractors for 85 000 EUR, a 20% advance that the rule for old machinery does not allow.
        var preview = await manager.PostJson(
            $"/api/applications/{created.Id}/schedule", new SaveApplicationRequest(Document(setup, advance: 20, (1, "green"), (7, "green")))).Read<SchedulePreviewDto>();
        var schedule = preview.Schedule;
        var lease = schedule.Lines.Where(l => l.Kind == ScheduleLineKind.Lease).ToList();
        var current = await manager.GetJson<ApplicationDto>($"/api/applications/{created.Id}");

        Assert.Equal((170_000m, 34_000m, 136_000m, 1_700m), (schedule.Cost, schedule.Advance, schedule.Financed, schedule.Buyout));
        Assert.Equal(schedule.Financed, schedule.Totals.Principal);
        Assert.Equal(36, lease.Count);
        Assert.All(lease, l => Assert.Equal(15, l.PlannedDate.Day));
        Assert.All(schedule.Lines, l => Assert.True(l.Date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday), $"{l.Date} is a weekend"));
        Assert.Equal([12m, 12m], preview.Rates);
        Assert.Equal(12, preview.SeasonalCoefficients!.Count);
        Assert.Contains("Для техники старше 5 лет аванс не меньше 30%.", preview.Warnings);
        Assert.Equal(created.Version, current.Version);
        Assert.Empty(current.Document.ItemList);
    }

    [Fact]
    public async Task Preliminary_schedule_names_the_fields_it_lacks()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();

        var response = await manager.PostJson(
            $"/api/applications/{created.Id}/schedule", new SaveApplicationRequest(Document(setup, advance: 30, (1, "green")) with { Terms = null }));
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(TestJson.Options, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(
            ["terms.advancePercent", "terms.currency", "terms.scheduleType", "terms.termMonths"],
            problem!["errors"]!.AsObject().Select(e => e.Key).Order());
    }

    [Fact]
    public async Task File_is_stored_in_RustFS_linked_on_save_and_dropped_when_unlinked()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();

        var file = await Upload(manager, created.Id, "Коммерческое предложение.pdf", Pdf).Read<ApplicationFileDto>();
        var linked = await Put(manager, created, Document(setup, 30) with { Files = [new FileLink(file.Id, "renamed-by-client.exe")] }).Read<ApplicationDto>();
        var content = await manager.GetByteArrayAsync($"/api/applications/{created.Id}/files/{file.Id}", TestContext.Current.CancellationToken);
        var unlinked = await Put(manager, linked, Document(setup, 30)).Read<ApplicationDto>();
        var afterUnlink = await manager.GetAsync($"/api/applications/{created.Id}/files/{file.Id}", TestContext.Current.CancellationToken);

        Assert.Equal((FileKind.Pdf, "Коммерческое предложение.pdf"), (file.Kind, file.Name));
        Assert.Equal("Коммерческое предложение.pdf", Assert.Single(linked.Document.Files!).Name);
        Assert.Equal(Pdf, content);
        Assert.Empty(unlinked.Files);
        Assert.Equal(HttpStatusCode.NotFound, afterUnlink.StatusCode);
    }

    [Fact]
    public async Task File_type_is_checked_by_signature_not_by_name()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();

        var fake = await Upload(manager, created.Id, "scan.pdf", Encoding.ASCII.GetBytes("MZ this is an executable"));
        var problem = await fake.Content.ReadFromJsonAsync<JsonObject>(TestJson.Options, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, fake.StatusCode);
        Assert.Contains("pdf, jpg, png, docx, xlsx", (string?)problem!["detail"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task File_over_20_MB_is_rejected()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();
        var big = new byte[(20 * 1024 * 1024) + 1];
        Pdf.CopyTo(big, 0);

        var response = await Upload(manager, created.Id, "big.pdf", big);
        var after = await manager.GetJson<ApplicationDto>($"/api/applications/{created.Id}");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Empty(after.Files);
    }

    [Fact]
    public async Task At_most_20_files_per_application_also_when_uploaded_at_once()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();

        var responses = await Task.WhenAll(Enumerable.Range(1, 24).Select(i => Upload(manager, created.Id, $"scan-{i}.pdf", Pdf)));
        var stored = (await manager.GetJson<ApplicationDto>($"/api/applications/{created.Id}")).Files;

        Assert.Equal(20, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(4, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
        Assert.Equal(20, stored.Count);
    }

    [Fact]
    public async Task Files_of_one_application_stay_within_100_MB()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();
        var twenty = new byte[20 * 1024 * 1024];
        Pdf.CopyTo(twenty, 0);

        for (var i = 0; i < 5; i++)
        {
            (await Upload(manager, created.Id, $"part-{i}.pdf", twenty)).EnsureSuccessStatusCode();
        }

        var over = await Upload(manager, created.Id, "one-more.pdf", Pdf);
        var problem = await over.Content.ReadFromJsonAsync<JsonObject>(TestJson.Options, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, over.StatusCode);
        Assert.Contains("100 МБ", (string?)problem!["detail"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Only_a_deal_manager_changes_applications()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var owner = await api.CreateClientAsync("product.owner");

        var response = await owner.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Withdrawn_application_is_final()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var manager = await api.CreateClientAsync("minsk1.manager");
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, null)).Read<ApplicationDto>();

        var withdrawn = await Post(manager, $"/api/applications/{created.Id}/withdraw", created.Version, "Клиент передумал").Read<ApplicationDto>();
        var submit = await Post(manager, $"/api/applications/{created.Id}/submit", withdrawn.Version);

        Assert.Equal((ApplicationStatus.Withdrawn, "Клиент передумал"), (withdrawn.Status, withdrawn.History[^1].Comment));
        Assert.Equal(HttpStatusCode.Conflict, submit.StatusCode);
    }

    private static ApplicationDocument Document(ApplicationCatalog setup, decimal advance, params (int Age, string? Color)[] items) => new(
        new ClientRef(setup.ClientId),
        items.Select(i =>
        {
            var values = new JsonObject { [setup.Age] = i.Age };
            if (i.Color is not null)
            {
                values[setup.Color] = i.Color;
            }

            return new LeaseItem(setup.TypeId, setup.SchemaVersionId, 85_000, setup.SupplierId, values);
        }).ToList(),
        new LeaseTerms("EUR", 36, advance, ScheduleType.Seasonal, 15),
        [new Participant(ParticipantRole.Guarantor, setup.GuarantorId)],
        [],
        null);

    private static Task<HttpResponseMessage> Put(HttpClient client, ApplicationDto application, ApplicationDocument document)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/applications/{application.Id}")
        {
            Content = JsonContent.Create(new SaveApplicationRequest(document), options: TestJson.Options),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{application.Version}\""));
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static Task<HttpResponseMessage> Post(HttpClient client, string url, int version, string? comment = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = JsonContent.Create(new StatusActionRequest(comment), options: TestJson.Options),
        };
        request.Headers.IfMatch.Add(new EntityTagHeaderValue($"\"{version}\""));
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static Task<HttpResponseMessage> Upload(HttpClient client, long applicationId, string name, byte[] content)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(content), "file", name } };
        return client.PostAsync($"/api/applications/{applicationId}/files", form, TestContext.Current.CancellationToken);
    }
}
