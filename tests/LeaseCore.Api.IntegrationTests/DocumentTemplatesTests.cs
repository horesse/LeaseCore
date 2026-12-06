using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using LeaseCore.Contracts.Endpoints;
using LeaseCore.Contracts.Printing;
using LeaseCore.Documents;
using LeaseCore.Origination.Domain;
using LeaseCore.Origination.Endpoints;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Endpoints;

namespace LeaseCore.Api.IntegrationTests;

/// <summary>DOC-1 templates assigned to a product, DOC-2 the tag catalog, DOC-3 the check and the printed documents.</summary>
public sealed class DocumentTemplatesTests(ApiFixture api)
{
    [Fact]
    public async Task Check_finds_unknown_tags_with_a_suggestion_and_misplaced_table_tags()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var owner = await api.CreateClientAsync("hq.admin");
        var docx = TestDocx.Create(["Договор {{contract.numbr}} от {{contract.date}}", "Стоимость {{item.cost}}"]);

        var check = await owner.PostAsync("/api/document-templates/check?documentType=Contract", TestDocx.Form(docx), TestContext.Current.CancellationToken)
            .Read<TemplateCheckDto>();
        var upload = await owner.PostAsync(
            $"/api/document-templates?name=Договор&documentType=Contract&productId={setup.ProductId}&validFrom=2020-01-01", TestDocx.Form(docx),
            TestContext.Current.CancellationToken);

        Assert.Contains(check.Problems, p => p.Tag == "contract.numbr" && p.Suggestion == "contract.number");
        Assert.Contains(check.Problems, p => p.Tag == "item.cost");
        Assert.Contains(check.Tags, t => t.Code == "contract.date" && t.Known);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, upload.StatusCode);
    }

    [Fact]
    public async Task Tag_catalog_has_every_characteristic_of_the_catalog()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var owner = await api.CreateClientAsync("hq.admin");

        var tags = await owner.GetJson<List<LeaseCore.Contracts.Contracts.DocumentTag>>("/api/document-tags?documentType=Schedule");

        Assert.Contains(tags, t => t.Code == $"item.chr.{setup.Color}" && t.Array == "items");
        Assert.Contains(tags, t => t.Code == "schedule" && t.ElementPrefix == "payment");
        Assert.Contains(tags, t => t.Code == "client.document" && t.Sensitive);
    }

    [Fact]
    public async Task Contract_prints_with_the_product_template_and_a_row_per_item()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        using var owner = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var masked = await api.CreateClientAsync("product.owner");
        var template = await UploadAsync(owner, setup, "Договор лизинга 2020", new DateOnly(2020, 1, 1));
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest((await setup.ApproveApplicationAsync(api)).Id, null))
            .Read<ContractDto>();

        var documents = await manager.GetJson<ContractDocumentsDto>($"/api/contracts/{contract.Id}/documents");
        var printed = await manager.PostJson($"/api/contracts/{contract.Id}/documents", new PrintDocumentRequest(DocumentType.Contract))
            .Read<PrintedDocumentDto>();
        var file = await manager.GetByteArrayAsync($"/api/contracts/{contract.Id}/documents/{printed.Id}/file", TestContext.Current.CancellationToken);
        var text = TestDocx.Text(file);
        var pdf = await manager.GetAsync($"/api/contracts/{contract.Id}/documents/{printed.Id}/pdf", TestContext.Current.CancellationToken);
        var pdfBytes = await pdf.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);

        // DOC-4: the same document as PDF.
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdfBytes, 0, 4));
        Assert.EndsWith(".pdf", pdf.Content.Headers.ContentDisposition?.FileNameStar ?? pdf.Content.Headers.ContentDisposition?.FileName, StringComparison.Ordinal);
        Assert.Equal(template.Id, documents.Available.Single(d => d.Type == DocumentType.Contract).Template!.Id);
        Assert.Contains(documents.Available, d => d.Type == DocumentType.SupplementaryAgreement && d.Reason != null);
        Assert.Contains($"Договор {contract.Number}", text, StringComparison.Ordinal);
        Assert.Contains(setup.Client.DisplayName, text, StringComparison.Ordinal);
        Assert.Equal(2, text.Split('\n').Count(l => l.Contains("Зелёный", StringComparison.Ordinal)));
        Assert.Contains(printed.Id, (await manager.GetJson<ContractDocumentsDto>($"/api/contracts/{contract.Id}/documents")).Printed.Select(p => p.Id));
        var maskedList = await masked.GetJson<ContractDocumentsDto>($"/api/contracts/{contract.Id}/documents");
        Assert.DoesNotContain(maskedList.Printed, d => d.Id == printed.Id);
        foreach (var format in new[] { "file", "pdf" })
        {
            var response = await masked.GetAsync($"/api/contracts/{contract.Id}/documents/{printed.Id}/{format}", TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }
    }

    [Fact]
    public async Task A_new_template_closes_the_previous_one_and_old_contracts_keep_it()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var owner = await api.CreateClientAsync("hq.admin");

        var first = await UploadAsync(owner, setup, "Договор 2020", new DateOnly(2020, 1, 1));
        var second = await UploadAsync(owner, setup, "Договор 2024", new DateOnly(2024, 1, 1));
        var earlier = await owner.PostAsync(
            $"/api/document-templates?name=Поздно&documentType=Contract&productId={setup.ProductId}&validFrom=2022-01-01", TestDocx.Form(ValidTemplate(setup)),
            TestContext.Current.CancellationToken);
        var list = await owner.GetJson<List<DocumentTemplateDto>>($"/api/document-templates?productId={setup.ProductId}&type=Contract");

        Assert.Equal(new DateOnly(2024, 1, 1), list.Single(t => t.Id == first.Id).ValidTo);
        Assert.True(list.Single(t => t.Id == second.Id).InForce);
        Assert.Equal(HttpStatusCode.Conflict, earlier.StatusCode);
    }

    [Fact]
    public async Task Partner_prints_only_approved_templates_and_always_masked()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        await setup.ApproveClientAsync(api);
        using var owner = await api.CreateClientAsync("hq.admin");
        using var manager = await api.CreateClientAsync("minsk1.manager");
        using var partner = await api.CreateClientAsync("agent.partner");
        var document = setup.Document();
        document = document with { Participants = [.. document.Participants!, new Participant(ParticipantRole.Agent, 1001)] };
        var created = await manager.PostJson("/api/applications", new CreateApplicationRequest(setup.ProductId, document)).Read<ApplicationDto>();
        await manager.PostJson($"/api/applications/{created.Id}/submit", new StatusActionRequest(null)).Read<ApplicationDto>();
        await owner.PostJson($"/api/applications/{created.Id}/approve", new StatusActionRequest(null)).Read<ApplicationDto>();
        var contract = await manager.PostJson("/api/contracts", new ConcludeContractRequest(created.Id, null)).Read<ContractDto>();
        var template = await UploadAsync(owner, setup, "Договор", new DateOnly(2020, 1, 1));
        var staffCopy = await manager.PostJson($"/api/contracts/{contract.Id}/documents", new PrintDocumentRequest(DocumentType.Contract))
            .Read<PrintedDocumentDto>();

        var refused = await partner.PostJson($"/api/contracts/{contract.Id}/documents", new PrintDocumentRequest(DocumentType.Contract));
        (await owner.PutJson($"/api/document-templates/{template.Id}", new UpdateDocumentTemplateRequest(template.Name, true))).EnsureSuccessStatusCode();
        var printed = await partner.PostJson($"/api/contracts/{contract.Id}/documents", new PrintDocumentRequest(DocumentType.Contract))
            .Read<PrintedDocumentDto>();
        var staffFile = await partner.GetAsync($"/api/contracts/{contract.Id}/documents/{staffCopy.Id}/file", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.True(printed.Masked);
        Assert.False(staffCopy.Masked);
        Assert.Equal(HttpStatusCode.NotFound, staffFile.StatusCode);
    }

    [Fact]
    public async Task Template_over_5_MB_is_rejected()
    {
        var setup = await ApplicationCatalog.ArrangeAsync(api);
        using var owner = await api.CreateClientAsync("product.owner");
        var valid = ValidTemplate(setup);
        var big = new byte[(5 * 1024 * 1024) + 1];
        valid.CopyTo(big, 0);

        var response = await owner.PostAsync(
            $"/api/document-templates?name=Big&documentType=Contract&productId={setup.ProductId}&validFrom=2020-01-01", TestDocx.Form(big),
            TestContext.Current.CancellationToken);
        var problem = await response.Content.ReadFromJsonAsync<JsonObject>(TestJson.Options, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Contains("5 МБ", (string?)problem!["detail"], StringComparison.Ordinal);
    }

    private static byte[] ValidTemplate(ApplicationCatalog setup) => TestDocx.Create(
        ["Договор {{contract.number}} от {{contract.date}}", "Лизингополучатель: {{client.name}}, УНП {{client.unp}}", "{{qr.contract}}"],
        ["{{item.number}}", "{{item.assetType}}", "{{item.cost}}", $"{{{{item.chr.{setup.Color}}}}}"]);

    private static async Task<DocumentTemplateDto> UploadAsync(HttpClient owner, ApplicationCatalog setup, string name, DateOnly validFrom) =>
        await owner.PostAsync(
            $"/api/document-templates?name={Uri.EscapeDataString(name)}&documentType=Contract&productId={setup.ProductId}&validFrom={validFrom:yyyy-MM-dd}",
            TestDocx.Form(ValidTemplate(setup)),
            TestContext.Current.CancellationToken).Read<DocumentTemplateDto>();
}
