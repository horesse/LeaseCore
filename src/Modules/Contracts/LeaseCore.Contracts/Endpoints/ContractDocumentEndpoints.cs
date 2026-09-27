using System.Security.Claims;
using LeaseCore.Contracts.Persistence;
using LeaseCore.Contracts.Printing;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Infrastructure.Pdf;
using LeaseCore.Infrastructure.Security;
using LeaseCore.Products.Contracts;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace LeaseCore.Contracts.Endpoints;

/// <param name="Type">Договор, допсоглашение или график платежей.</param>
public sealed record PrintDocumentRequest(DocumentType Type);

/// <summary>
/// DOC-1–3: printing a contract. The documents are as visible as their contract (ORG-4, ORG-8): an invisible contract is
/// a 404. A partner prints only templates approved for partners and sees only such documents (ORG-10).
/// </summary>
internal static class ContractDocumentEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/contracts/{id:long}/documents").WithTags("Contracts");

        group.MapGet("/", async Task<Results<Ok<ContractDocumentsDto>, NotFound>> (
                long id, ContractsDbContext db, ContractPrinting printing, HttpContext http, CancellationToken ct) =>
            {
                var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
                return contract is null ? TypedResults.NotFound() : TypedResults.Ok(await printing.ListAsync(contract, Caller(http), ct));
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapPost("/", async Task<Results<Created<PrintedDocumentDto>, NotFound>> (
                long id, PrintDocumentRequest request, ContractsDbContext db, ContractPrinting printing, HttpContext http, CancellationToken ct) =>
            {
                var contract = await db.Contracts.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct);
                if (contract is null)
                {
                    return TypedResults.NotFound();
                }

                var printed = await printing.PrintAsync(contract, request.Type, Caller(http), ct);
                return TypedResults.Created($"/api/contracts/{id}/documents/{printed.Id}/file", PrintedDocumentDto.From(printed));
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapGet("/{documentId:long}/file", async Task<Results<FileStreamHttpResult, NotFound>> (
                long id, long documentId, ContractsDbContext db, IFileStorage storage, HttpContext http, CancellationToken ct) =>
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
            })
            .RequireAuthorization(Policies.Workspace);

        // DOC-4: the same document as PDF, converted from the stored docx on request; the docx stays the original.
        group.MapGet("/{documentId:long}/pdf", async Task<Results<FileContentHttpResult, NotFound>> (
                long id, long documentId, ContractsDbContext db, IFileStorage storage, IPdfConverter pdf, HttpContext http, CancellationToken ct) =>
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
            })
            .RequireAuthorization(Policies.Workspace);
    }

    private static PrintingCaller Caller(HttpContext http) => new(
        http.User.FindFirst("sub")?.Value,
        http.User.FindFirst("name")?.Value ?? http.User.Identity?.Name,
        SensitiveDataMasking.CanReadSensitive(http),
        http.User.IsInRole(Roles.Partner));
}
