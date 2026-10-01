using System.Security.Claims;
using LeaseCore.Contracts.Persistence;
using LeaseCore.Contracts.Printing;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Pdf;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Wolverine.Attributes;
using Wolverine.Http;

namespace LeaseCore.Contracts.Endpoints;

/// <param name="Type">Договор, допсоглашение или график платежей.</param>
public sealed record PrintDocumentRequest(DocumentType Type);

/// <summary>
/// DOC-1–3: printing a contract. The documents are as visible as their contract (ORG-4, ORG-8): an invisible contract is
/// a 404. A partner prints only templates approved for partners and sees only such documents (ORG-10).
/// </summary>
[Tags("Contracts")]
[NonTransactional]
public static class ContractDocumentEndpoints
{
    [WolverineGet("/api/contracts/{id:long}/documents")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Ok<ContractDocumentsDto>, NotFound>> List(
        long id, ContractsDbContext db, ContractPrinting printing, HttpContext http, CancellationToken ct)
    {
        var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        return contract is null ? TypedResults.NotFound() : TypedResults.Ok(await printing.ListAsync(contract, Caller(http), ct));
    }

    [WolverinePost("/api/contracts/{id:long}/documents")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<Created<PrintedDocumentDto>, NotFound>> Generate(
        long id, PrintDocumentRequest request, ContractsDbContext db, ContractPrinting printing, HttpContext http, CancellationToken ct)
    {
        var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
        if (contract is null)
        {
            return TypedResults.NotFound();
        }

        var printed = await printing.PrintAsync(contract, request.Type, Caller(http), ct);
        return TypedResults.Created($"/api/contracts/{id}/documents/{printed.Id}/file", PrintedDocumentDto.From(printed));
    }

    [WolverineGet("/api/contracts/{id:long}/documents/{documentId:long}/file")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<FileStreamHttpResult, NotFound>> DownloadFile(
        long id, long documentId, ContractsDbContext db, IFileStorage storage, HttpContext http, CancellationToken ct)
    {
        if (!await db.Contracts.AnyAsync(c => c.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var document = await db.PrintedDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId && d.ContractId == id, ct);
        if (document is null || (Caller(http).IsPartner && !document.VisibleToPartner))
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Stream(await storage.OpenAsync(document.StorageKey, ct), FileKinds.ContentType(FileKind.Docx), document.FileName);
    }

    // DOC-4: the same document as PDF, converted from the stored docx on request; the docx stays the original.
    [WolverineGet("/api/contracts/{id:long}/documents/{documentId:long}/pdf")]
    [Authorize(Policy = Policies.Workspace)]
    public static async Task<Results<FileContentHttpResult, NotFound>> DownloadPdf(
        long id, long documentId, ContractsDbContext db, IFileStorage storage, IPdfConverter pdf, HttpContext http, CancellationToken ct)
    {
        if (!await db.Contracts.AnyAsync(c => c.Id == id, ct))
        {
            return TypedResults.NotFound();
        }

        var document = await db.PrintedDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.Id == documentId && d.ContractId == id, ct);
        if (document is null || (Caller(http).IsPartner && !document.VisibleToPartner))
        {
            return TypedResults.NotFound();
        }

        using var docx = new MemoryStream();
        await using (var stored = await storage.OpenAsync(document.StorageKey, ct))
        {
            await stored.CopyToAsync(docx, ct);
        }

        return TypedResults.File(await pdf.ConvertDocxAsync(docx.ToArray(), document.FileName, ct), "application/pdf", Path.ChangeExtension(document.FileName, ".pdf"));
    }

    private static PrintingCaller Caller(HttpContext http) => new(
        http.User.FindFirst("sub")?.Value,
        http.User.FindFirst("name")?.Value ?? http.User.Identity?.Name,
        SensitiveDataMasking.CanReadSensitive(http),
        http.User.IsInRole(Roles.Partner));
}
