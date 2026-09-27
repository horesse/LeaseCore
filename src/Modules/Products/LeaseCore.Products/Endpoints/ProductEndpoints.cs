using FluentValidation;
using LeaseCore.Formulas;
using LeaseCore.Infrastructure.Web;
using LeaseCore.Products.Domain;
using LeaseCore.Products.Formulas;
using LeaseCore.Products.Persistence;
using LeaseCore.SharedKernel.Errors;
using LeaseCore.SharedKernel.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LeaseCore.Products.Endpoints;

/// <param name="ActiveFrom">Start of the active version's period.</param>
/// <param name="DraftVersion">Number of the draft, if the product has one.</param>
/// <param name="Terms">Terms of the active version, else of the latest one, for the register (вне ТЗ): what the product finances, to whom, on what terms.</param>
public sealed record ProductDto(
    long Id,
    string Code,
    string Name,
    int? ActiveVersion,
    long? ActiveVersionId,
    bool HasDraft,
    DateOnly? ActiveFrom = null,
    int? DraftVersion = null,
    ProductTerms? Terms = null);

public sealed record FormulaDto(string Path, string Code, string Name, string Expression, FormulaType ResultType, string Scope);

/// <param name="Problems">FRM-4: for a draft, what blocks publishing, keyed by field path; empty otherwise.</param>
public sealed record ProductVersionDto(
    long Id,
    long ProductId,
    int Number,
    ProductVersionStatus Status,
    DateOnly? ValidFrom,
    DateOnly? ValidTo,
    DateTimeOffset? PublishedAt,
    ProductTerms Terms,
    ApplicationForm Form,
    IReadOnlyList<EligibilityRule> Rules,
    IReadOnlyList<FormulaDto> Formulas,
    IReadOnlyDictionary<string, string[]> Problems);

public sealed record CreateProductRequest(string Code, string Name);

public sealed record RenameProductRequest(string Name);

/// <param name="FromVersion">PRD-6: the version to copy; the latest one when omitted.</param>
public sealed record CopyProductRequest(string Code, string Name, int? FromVersion);

public sealed record SaveProductDraftRequest(ProductTerms Terms, ApplicationForm Form, IReadOnlyList<EligibilityRule> Rules);

/// <param name="ValidTo">Exclusive end of the period; usually empty, the next version closes it.</param>
public sealed record PublishProductRequest(DateOnly ValidFrom, DateOnly? ValidTo);

public sealed class CreateProductRequestValidator : AbstractValidator<CreateProductRequest>
{
    public CreateProductRequestValidator()
    {
        RuleFor(r => r.Code).NotEmpty().MaximumLength(64);
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
    }
}

public sealed class SaveProductDraftRequestValidator : AbstractValidator<SaveProductDraftRequest>
{
    public SaveProductDraftRequestValidator()
    {
        RuleFor(r => r.Terms).NotNull();
        RuleFor(r => r.Form).NotNull();
        RuleFor(r => r.Rules).NotNull();
        RuleForEach(r => r.Rules).ChildRules(rule =>
        {
            rule.RuleFor(x => x.Code).MaximumLength(64);
            rule.RuleFor(x => x.Name).MaximumLength(200);
            rule.RuleFor(x => x.Message).MaximumLength(500);
            rule.RuleFor(x => x.Condition).MaximumLength(2000);
            rule.RuleFor(x => x.Constraint).MaximumLength(2000);
        });
    }
}

/// <summary>PRD-1 products, PRD-2 form, PRD-3 rules, PRD-4 versions. Managed by the product owner.</summary>
internal static class ProductEndpoints
{
    public static void Map(IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/products").WithTags("Products");

        group.MapGet("/", async (ProductsDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var today = Today(clock);
                var products = await db.Products.AsNoTracking().OrderBy(p => p.Name).ToListAsync(ct);
                var versions = await db.Versions.AsNoTracking().ToListAsync(ct);
                return products.Select(p =>
                {
                    var own = versions.Where(v => v.ProductId == p.Id).ToList();
                    var active = own.SingleOrDefault(v => v.IsActiveOn(today));
                    var draft = own.SingleOrDefault(v => v.Status == ProductVersionStatus.Draft);
                    var shown = active ?? own.MaxBy(v => v.Number);
                    return new ProductDto(p.Id, p.Code, p.Name, active?.Number, active?.Id, draft is not null, active?.ValidFrom, draft?.Number, shown?.Terms);
                });
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapPost("/", async (CreateProductRequest request, ProductsDbContext db, CancellationToken ct) =>
            {
                var product = Product.Create(request.Code, request.Name);
                if (await db.Products.AnyAsync(p => p.Code == product.Code, ct))
                {
                    throw new ConflictException($"Продукт с кодом «{product.Code}» уже есть.");
                }

                // The product and its first draft are one unit of work; the draft needs the product's id.
                var strategy = db.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(async () =>
                {
                    await using var transaction = await db.Database.BeginTransactionAsync(ct);
                    db.Products.Add(product);
                    await db.SaveChangesAsync(ct);
                    db.Versions.Add(ProductVersion.Draft(product, 1, null));
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                });

                return TypedResults.Created($"/api/products/{product.Id}", new ProductDto(product.Id, product.Code, product.Name, null, null, true));
            })
            .Validate<CreateProductRequest>()
            .RequireAuthorization(Policies.ProductOwner);

        // PRD-6: a new product starts as a draft copy of a version of another one.
        group.MapPost("/{id:long}/copy", async (long id, CopyProductRequest request, ProductsDbContext db, CancellationToken ct) =>
            {
                var versions = await db.Versions.AsNoTracking().Where(v => v.ProductId == id).ToListAsync(ct);
                var source = (request.FromVersion is { } number ? versions.SingleOrDefault(v => v.Number == number) : versions.MaxBy(v => v.Number))
                    ?? throw new NotFoundException($"Версия продукта {id} для копирования не найдена.");
                var product = Product.Create(request.Code, request.Name);
                if (await db.Products.AnyAsync(p => p.Code == product.Code, ct))
                {
                    throw new ConflictException($"Продукт с кодом «{product.Code}» уже есть.");
                }

                var strategy = db.Database.CreateExecutionStrategy();
                await strategy.ExecuteAsync(async () =>
                {
                    await using var transaction = await db.Database.BeginTransactionAsync(ct);
                    db.Products.Add(product);
                    await db.SaveChangesAsync(ct);
                    db.Versions.Add(ProductVersion.Draft(product, 1, source));
                    await db.SaveChangesAsync(ct);
                    await transaction.CommitAsync(ct);
                });

                return TypedResults.Created($"/api/products/{product.Id}", new ProductDto(product.Id, product.Code, product.Name, null, null, true));
            })
            .RequireAuthorization(Policies.ProductOwner);

        // PRD-6: what changed between two versions.
        group.MapGet("/{id:long}/diff", async (long id, int from, int to, ProductsDbContext db, CancellationToken ct) =>
            {
                var versions = await db.Versions.AsNoTracking().Where(v => v.ProductId == id && (v.Number == from || v.Number == to)).ToListAsync(ct);
                var before = versions.SingleOrDefault(v => v.Number == from) ?? throw new NotFoundException($"Версии {from} нет.");
                var after = versions.SingleOrDefault(v => v.Number == to) ?? throw new NotFoundException($"Версии {to} нет.");
                return ProductDiff.Compare(before, after);
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapPut("/{id:long}", async (long id, RenameProductRequest request, ProductsDbContext db, CancellationToken ct) =>
            {
                var product = await FindProductAsync(db, id, ct);
                product.Rename(request.Name);
                await db.SaveChangesAsync(ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Policies.ProductOwner);

        group.MapGet("/{id:long}/versions", async (long id, ProductsDbContext db, CancellationToken ct) =>
            {
                var versions = await db.Versions.AsNoTracking().Where(v => v.ProductId == id).OrderBy(v => v.Number).ToListAsync(ct);
                return versions.Select(v => ToDto(v, new Dictionary<string, string[]>()));
            })
            .RequireAuthorization(Policies.Workspace);

        group.MapGet("/{id:long}/versions/{number:int}", async Task<Results<Ok<ProductVersionDto>, NotFound>> (
                long id, int number, ProductsDbContext db, ProductReferencesLoader loader, TimeProvider clock, CancellationToken ct) =>
            {
                var version = await db.Versions.AsNoTracking().SingleOrDefaultAsync(v => v.ProductId == id && v.Number == number, ct);
                return version is null ? TypedResults.NotFound() : TypedResults.Ok(await WithProblemsAsync(version, loader, clock, ct));
            })
            .RequireAuthorization(Policies.Workspace);

        // APP-1: the version an application created on the date is bound to.
        group.MapGet("/{id:long}/versions/active", async Task<Results<Ok<ProductVersionDto>, NotFound>> (
                long id, DateOnly? date, ProductsDbContext db, TimeProvider clock, CancellationToken ct) =>
            {
                var day = date ?? Today(clock);
                var versions = await db.Versions.AsNoTracking().Where(v => v.ProductId == id).ToListAsync(ct);
                var active = versions.SingleOrDefault(v => v.IsActiveOn(day));
                return active is null ? TypedResults.NotFound() : TypedResults.Ok(ToDto(active, new Dictionary<string, string[]>()));
            })
            .RequireAuthorization(Policies.Workspace);

        // PRD-4: a new draft starts from the latest version.
        group.MapPost("/{id:long}/draft", async (long id, ProductsDbContext db, ProductReferencesLoader loader, TimeProvider clock, CancellationToken ct) =>
            {
                var product = await FindProductAsync(db, id, ct);
                var versions = await db.Versions.Where(v => v.ProductId == id).ToListAsync(ct);
                if (versions.Any(v => v.Status == ProductVersionStatus.Draft))
                {
                    throw new ConflictException($"У продукта «{product.Name}» уже есть черновик.");
                }

                var latest = versions.MaxBy(v => v.Number);
                var draft = ProductVersion.Draft(product, (latest?.Number ?? 0) + 1, latest);
                db.Versions.Add(draft);
                await db.SaveChangesAsync(ct);
                return TypedResults.Created($"/api/products/{id}/versions/{draft.Number}", await WithProblemsAsync(draft, loader, clock, ct));
            })
            .RequireAuthorization(Policies.ProductOwner);

        // вне ТЗ: a draft nobody wants is deleted; published versions are closed by the next one or archived instead.
        group.MapDelete("/{id:long}/draft", async (long id, ProductsDbContext db, CancellationToken ct) =>
            {
                var draft = await FindDraftAsync(db, id, ct);
                draft.EnsureDeletable();
                db.Versions.Remove(draft);
                await db.SaveChangesAsync(ct);
                return TypedResults.NoContent();
            })
            .RequireAuthorization(Policies.ProductOwner);

        // FRM-4: the draft is saved even with problems; the answer lists them and publishing refuses them.
        group.MapPut("/{id:long}/draft", async (
                long id, SaveProductDraftRequest request, ProductsDbContext db, ProductReferencesLoader loader, TimeProvider clock, CancellationToken ct) =>
            {
                var draft = await FindDraftAsync(db, id, ct);
                draft.Save(request.Terms, request.Form, request.Rules);
                var references = await loader.LoadAsync(draft, Today(clock), ct);

                // The code of an additional field is the characteristic's code.
                var codes = references.ExtraFields.ToDictionary(c => c.Id, c => c.Code);
                draft.Save(draft.Terms, draft.Form with
                {
                    ExtraFields = [.. draft.Form.ExtraFields.Select(f => f with { Code = codes.GetValueOrDefault(f.CharacteristicId, f.Code ?? string.Empty) })],
                }, draft.Rules);
                await db.SaveChangesAsync(ct);
                return ToDto(draft, ProductCheck.Run(draft.Terms, draft.Form, draft.Rules, references));
            })
            .Validate<SaveProductDraftRequest>()
            .RequireAuthorization(Policies.ProductOwner);

        group.MapPost("/{id:long}/draft/publish", async (
                long id, PublishProductRequest request, ProductsDbContext db, ProductReferencesLoader loader, TimeProvider clock, ILogger<ProductVersion> logger,
                CancellationToken ct) =>
            {
                var draft = await FindDraftAsync(db, id, ct);
                var references = await loader.LoadAsync(draft, request.ValidFrom, ct);
                var problems = ProductCheck.Run(draft.Terms, draft.Form, draft.Rules, references);
                if (problems.Count > 0)
                {
                    throw new DomainValidationException("Версию нельзя опубликовать: исправьте ошибки.", problems);
                }

                var published = await db.Versions.Where(v => v.ProductId == id && v.Status == ProductVersionStatus.Published).ToListAsync(ct);
                draft.Publish(request.ValidFrom, request.ValidTo, published, clock.GetUtcNow());
                await db.SaveChangesAsync(ct);
                ProductsLog.Published(logger, id, draft.Number, request.ValidFrom, request.ValidTo);
                return ToDto(draft, problems);
            })
            .RequireAuthorization(Policies.ProductOwner);

        group.MapPost("/{id:long}/versions/{number:int}/archive", async (long id, int number, ProductsDbContext db, ILogger<ProductVersion> logger, CancellationToken ct) =>
            {
                var version = await db.Versions.SingleOrDefaultAsync(v => v.ProductId == id && v.Number == number, ct)
                    ?? throw new NotFoundException($"Версия {number} не найдена.");
                version.Archive();
                await db.SaveChangesAsync(ct);
                ProductsLog.Archived(logger, id, number);
                return ToDto(version, new Dictionary<string, string[]>());
            })
            .RequireAuthorization(Policies.ProductOwner);
    }

    internal static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetLocalNow().Date);

    internal static ProductVersionDto ToDto(ProductVersion v, IReadOnlyDictionary<string, string[]> problems) => new(
        v.Id,
        v.ProductId,
        v.Number,
        v.Status,
        v.ValidFrom,
        v.ValidTo,
        v.PublishedAt,
        v.Terms,
        v.Form,
        v.Rules,
        ProductCheck.Formulas(v.Terms, v.Rules).Select(f => new FormulaDto(f.Path, f.Code, f.Name, f.Expression, f.ResultType, f.Scope)).ToList(),
        problems);

    private static async Task<ProductVersionDto> WithProblemsAsync(ProductVersion version, ProductReferencesLoader loader, TimeProvider clock, CancellationToken ct)
    {
        if (version.Status != ProductVersionStatus.Draft)
        {
            return ToDto(version, new Dictionary<string, string[]>());
        }

        var references = await loader.LoadAsync(version, Today(clock), ct);
        return ToDto(version, ProductCheck.Run(version.Terms, version.Form, version.Rules, references));
    }

    private static async Task<Product> FindProductAsync(ProductsDbContext db, long id, CancellationToken ct) =>
        await db.Products.SingleOrDefaultAsync(p => p.Id == id, ct) ?? throw new NotFoundException($"Продукт {id} не найден.");

    private static async Task<ProductVersion> FindDraftAsync(ProductsDbContext db, long productId, CancellationToken ct) =>
        await db.Versions.SingleOrDefaultAsync(v => v.ProductId == productId && v.Status == ProductVersionStatus.Draft, ct)
            ?? throw new NotFoundException("У продукта нет черновика: создайте новую версию.");
}
