using System.Security.Claims;
using LeaseCore.Contracts.Printing;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Pdf;
using LeaseCore.Infrastructure.Scoping;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Security;
using Marten;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Wolverine.Http;
using Wolverine.Marten;

namespace LeaseCore.Contracts.Endpoints;

/// <param name="Type">Договор, допсоглашение или график платежей.</param>
public sealed record PrintDocumentRequest(DocumentType Type);

/// <summary>
/// DOC-1–3: printing a contract. The documents are as visible as their contract (ORG-4, ORG-8): an invisible contract is
/// a 404. A partner prints only templates approved for partners and sees only such documents (ORG-10).
/// </summary>
[Tags("Contracts")]
[MartenStore(typeof(IContractsStore))]
public static class ContractDocumentEndpoints
{
    [WolverineGet("/api/contracts/{id:long}/documents")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<ContractDocumentsDto>, NotFound>> List(
        long id, IQuerySession session, UnitScope scope, ContractPrinting printing, HttpContext http, CancellationToken ct)
    {
        var contract = await ContractEndpoints.LoadVisibleAsync(session, scope, id, ct);
        return contract is null ? TypedResults.NotFound() : TypedResults.Ok(await printing.ListAsync(session, contract, Caller(http, contract.OwnerUnitPath), ct));
    }

    [WolverinePost("/api/contracts/{id:long}/documents")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Created<PrintedDocumentDto>, NotFound>> Generate(
        long id, PrintDocumentRequest request, IDocumentSession session, UnitScope scope, ContractPrinting printing, HttpContext http, CancellationToken ct)
    {
        var contract = await ContractEndpoints.LoadVisibleAsync(session, scope, id, ct);
        if (contract is null)
        {
            return TypedResults.NotFound();
        }

        var printed = await printing.PrintAsync(session, contract, request.Type, Caller(http, contract.OwnerUnitPath), ct);
        return TypedResults.Created($"/api/contracts/{id}/documents/{printed.Id}/file", PrintedDocumentDto.From(printed));
    }

    [WolverineGet("/api/contracts/{id:long}/documents/{documentId:long}/file")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<FileStreamHttpResult, NotFound>> DownloadFile(
        long id, long documentId, IQuerySession session, UnitScope scope, IFileStorage storage, HttpContext http, CancellationToken ct)
    {
        var contract = await ContractEndpoints.LoadVisibleAsync(session, scope, id, ct);
        if (contract is null)
        {
            return TypedResults.NotFound();
        }

        var document = await session.LoadAsync<PrintedDocument>(documentId, ct);
        if (document is null || document.ContractId != id || !Caller(http, contract.OwnerUnitPath).CanRead(document))
        {
            return TypedResults.NotFound();
        }

        var content = await storage.OpenAsync(document.StorageKey, ct);
        SecurityLog.ProtectedResponse(http, "download", "contract-docx", id, documentId);
        return TypedResults.Stream(content, FileKinds.ContentType(FileKind.Docx), document.FileName);
    }

    // DOC-4: the same document as PDF, converted from the stored docx on request; the docx stays the original.
    [WolverineGet("/api/contracts/{id:long}/documents/{documentId:long}/pdf")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<FileContentHttpResult, NotFound>> DownloadPdf(
        long id, long documentId, IQuerySession session, UnitScope scope, IFileStorage storage, IPdfConverter pdf, HttpContext http, CancellationToken ct)
    {
        var contract = await ContractEndpoints.LoadVisibleAsync(session, scope, id, ct);
        if (contract is null)
        {
            return TypedResults.NotFound();
        }

        var document = await session.LoadAsync<PrintedDocument>(documentId, ct);
        if (document is null || document.ContractId != id || !Caller(http, contract.OwnerUnitPath).CanRead(document))
        {
            return TypedResults.NotFound();
        }

        using var docx = new MemoryStream();
        await using (var stored = await storage.OpenAsync(document.StorageKey, ct))
        {
            await stored.CopyToAsync(docx, ct);
        }

        var content = await pdf.ConvertDocxAsync(docx.ToArray(), document.FileName, ct);
        SecurityLog.ProtectedResponse(http, "download", "contract-pdf", id, documentId);
        return TypedResults.File(content, "application/pdf", Path.ChangeExtension(document.FileName, ".pdf"));
    }

    private static PrintingCaller Caller(HttpContext http, string ownerPath) => new(
        http.User.FindFirst("sub")?.Value,
        http.User.FindFirst("name")?.Value ?? http.User.Identity?.Name,
        !ContractEndpoints.IsPartner(http) && SensitiveDataMasking.CanReadSensitive(http, ownerPath),
        ContractEndpoints.IsPartner(http));
}
