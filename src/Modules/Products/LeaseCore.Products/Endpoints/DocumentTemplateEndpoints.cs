using System.Security.Claims;
using LeaseCore.Contracts.Contracts;
using LeaseCore.Documents;
using LeaseCore.Infrastructure.Files;
using LeaseCore.Products.Contracts;
using LeaseCore.Products.Documents;
using LeaseCore.Products.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace LeaseCore.Products.Endpoints;

/// <param name="InForce">In force today.</param>
public sealed record DocumentTemplateDto(
    long Id,
    string Name,
    DocumentType Type,
    long? ProductId,
    string? ProductName,
    DateOnly ValidFrom,
    DateOnly? ValidTo,
    bool ForPartner,
    string FileName,
    long Size,
    IReadOnlyList<string> Tags,
    bool InForce,
    DateTimeOffset UploadedAt,
    string? UploadedByName);

/// <summary>DOC-3: the tags of an uploaded file and what is wrong with them; an empty list of problems means it may be saved.</summary>
public sealed record TemplateCheckDto(IReadOnlyList<TemplateTagDto> Tags, IReadOnlyList<TagProblem> Problems);

/// <param name="Known">The tag is in the catalog of the document type.</param>
public sealed record TemplateTagDto(string Code, string? Name, string Where, bool Known);

public sealed record UpdateDocumentTemplateRequest(string Name, bool ForPartner);

/// <summary>DOC-1 templates of printed documents and DOC-3 their check against the tag catalog. Managed by the product owner.</summary>
internal static class DocumentTemplateEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/document-templates").WithTags("Document templates");

        group.MapGet("/", async (DocumentType? type, long? productId, ProductsDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var query = db.DocumentTemplates.AsNoTracking();
                if (type is { } t)
                {
                    query = query.Where(x => x.Type == t);
                }

                if (productId is { } p)
                {
                    query = query.Where(x => x.ProductId == p || x.ProductId == null);
                }

                var templates = await query.OrderBy(x => x.Type).ThenBy(x => x.ProductId).ThenByDescending(x => x.ValidFrom).ToListAsync(ct);
                var products = await db.Products.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
                var today = Today(clock);
                return templates.Select(x => ToDto(x, products, today));
            })
            .RequireAuthorization(Policies.ProductOwner);

        // DOC-3: the check the upload panel shows before saving; nothing is stored.
        group.MapPost("/check", async (DocumentType documentType, HttpRequest http, IMessageBus bus, CancellationToken ct) =>
            {
                await using var upload = await ReadTemplateAsync(http, ct);
                var catalog = await CatalogAsync(bus, documentType, ct);
                return await CheckAsync(upload, catalog, ct);
            })
            .RequireAuthorization(Policies.ProductOwner)
            .DisableAntiforgery();

        // DOC-1: a new template closes the previous one of the same product and type on the day it comes into force.
        group.MapPost("/", async (
                string name, DocumentType documentType, long? productId, DateOnly validFrom, bool? forPartner, HttpRequest http, ProductsDbContext db,
                IMessageBus bus, IFileStorage storage, TimeProvider clock, CancellationToken ct) =>
            {
                if (productId is { } p && !await db.Products.AnyAsync(x => x.Id == p, ct))
                {
                    throw new NotFoundException($"Продукт {p} не найден.");
                }

                await using var upload = await ReadTemplateAsync(http, ct);
                var catalog = await CatalogAsync(bus, documentType, ct);
                var check = await CheckAsync(upload, catalog, ct);
                if (check.Problems.Count > 0)
                {
                    throw new DomainException(
                        "Шаблон не прошёл проверку: " + string.Join("; ", check.Problems.Take(5).Select(x => x.Message)) + ".");
                }

                var siblings = await db.DocumentTemplates
                    .Where(x => x.Type == documentType && x.ProductId == productId)
                    .ToListAsync(ct);
                if (siblings.FirstOrDefault(x => x.ValidFrom >= validFrom) is { } later)
                {
                    throw new ConflictException(
                        $"Шаблон «{later.Name}» уже действует с {later.ValidFrom:dd.MM.yyyy}: новый шаблон должен начинать действовать позже.");
                }

                var open = siblings.SingleOrDefault(x => x.IsInForceOn(validFrom) || (x.ValidTo is null && x.ValidFrom < validFrom));
                open?.CloseOn(validFrom);

                var user = http.HttpContext.User;
                var template = DocumentTemplate.Create(
                    name, documentType, productId, validFrom, forPartner ?? false, upload.Name, upload.Size, check.Tags.Select(x => x.Code),
                    user.FindFirst("sub")?.Value, UserName(user), clock.GetUtcNow());
                await using (var content = upload.OpenRead())
                {
                    await storage.PutAsync(template.StorageKey, content, FileKinds.ContentType(FileKind.Docx), ct);
                }

                db.DocumentTemplates.Add(template);
                await db.SaveChangesAsync(ct);
                var products = await db.Products.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
                return TypedResults.Created($"/api/document-templates/{template.Id}", ToDto(template, products, Today(clock)));
            })
            .RequireAuthorization(Policies.ProductOwner)
            .DisableAntiforgery();

        group.MapPut("/{id:long}", async Task<Results<Ok<DocumentTemplateDto>, NotFound>> (
                long id, UpdateDocumentTemplateRequest request, ProductsDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var template = await db.DocumentTemplates.SingleOrDefaultAsync(x => x.Id == id, ct);
                if (template is null)
                {
                    return TypedResults.NotFound();
                }

                template.Update(request.Name, request.ForPartner);
                await db.SaveChangesAsync(ct);
                var products = await db.Products.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);
                return TypedResults.Ok(ToDto(template, products, Today(clock)));
            })
            .RequireAuthorization(Policies.ProductOwner);

        group.MapGet("/{id:long}/file", async Task<Results<FileStreamHttpResult, NotFound>> (
                long id, ProductsDbContext db, IFileStorage storage, CancellationToken ct) =>
            {
                var template = await db.DocumentTemplates.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
                if (template is null)
                {
                    return TypedResults.NotFound();
                }

                var content = await storage.OpenAsync(template.StorageKey, ct);
                return TypedResults.Stream(content, FileKinds.ContentType(FileKind.Docx), template.FileName);
            })
            .RequireAuthorization(Policies.ProductOwner);

        // DOC-2: the catalog the template author picks tags from.
        app.MapGet("/api/document-tags", async (DocumentType documentType, IMessageBus bus, CancellationToken ct) =>
                (await bus.InvokeAsync<DocumentTagCatalog>(new GetDocumentTagCatalog(documentType), ct)).Tags)
            .WithTags("Document templates")
            .RequireAuthorization(Policies.ProductOwner);
    }

    private static async Task<FileUpload> ReadTemplateAsync(HttpRequest http, CancellationToken ct)
    {
        var upload = await FileUpload.ReadAsync(http, FileLimits.MaxTemplateBytes, ct);
        if (upload.Kind != FileKind.Docx)
        {
            await upload.DisposeAsync();
            throw new DomainException("Шаблон документа загружается файлом docx.");
        }

        return upload;
    }

    private static async Task<IReadOnlyList<TagDefinition>> CatalogAsync(IMessageBus bus, DocumentType type, CancellationToken ct)
    {
        if (!Enum.IsDefined(type))
        {
            throw new DomainException("Неизвестный тип документа.");
        }

        var catalog = await bus.InvokeAsync<DocumentTagCatalog>(new GetDocumentTagCatalog(type), ct);
        return catalog.Tags
            .Select(t => new TagDefinition(t.Code, t.Name, (TagKind)(int)t.Kind, t.Group, t.Array, t.ElementPrefix, t.Sensitive))
            .ToList();
    }

    private static async Task<TemplateCheckDto> CheckAsync(FileUpload upload, IReadOnlyList<TagDefinition> catalog, CancellationToken ct)
    {
        TemplateScan scan;
        await using (var content = upload.OpenRead())
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            try
            {
                scan = DocxTemplate.Scan(buffer);
            }
            catch (InvalidDataException)
            {
                throw new DomainException("Файл не открывается как документ Word (docx).");
            }
        }

        var names = catalog.ToDictionary(t => t.Code, t => t.Name, StringComparer.Ordinal);
        var tags = scan.Tags
            .GroupBy(t => t.Code, StringComparer.Ordinal)
            .Select(g => new TemplateTagDto(g.Key, names.GetValueOrDefault(g.Key), g.First().Where, names.ContainsKey(g.Key)))
            .OrderBy(t => t.Code, StringComparer.Ordinal)
            .ToList();
        return new TemplateCheckDto(tags, TagCheck.Check(scan, catalog));
    }

    private static DocumentTemplateDto ToDto(DocumentTemplate x, IReadOnlyDictionary<long, string> products, DateOnly today) =>
        new(
            x.Id,
            x.Name,
            x.Type,
            x.ProductId,
            x.ProductId is { } p ? products.GetValueOrDefault(p) : null,
            x.ValidFrom,
            x.ValidTo,
            x.ForPartner,
            x.FileName,
            x.Size,
            x.Tags,
            x.IsInForceOn(today),
            x.UploadedAt,
            x.UploadedByName);

    private static string? UserName(ClaimsPrincipal user) => user.FindFirst("name")?.Value ?? user.Identity?.Name;

    private static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetLocalNow().Date);
}
